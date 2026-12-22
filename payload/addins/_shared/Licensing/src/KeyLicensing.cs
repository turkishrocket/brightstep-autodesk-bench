// License-key route (built ahead, NOT wired: not in Licensing.props until the board approves).
// Contract: companies/autodesk/research/specs/license-lease-FORMAT.md. Spec: license-key-SPEC.md s.2, 3, 5, 6.
// Compiles on netstandard2.0 / net48 / net8 with no package dependencies (same rule as Licensing.cs).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Brightstep.Licensing
{
    public sealed partial class LicenseOptions
    {
        /// <summary>One shared endpoint base for every add-in. Activate URL = base + "/v1/activate".</summary>
        public const string DefaultEndpoint = "https://brightsteptech.com/api/license";

        /// <summary>Product code the server knows (Stripe metadata product=...), the add-in's "code" in addins/_shared/products.json (= live site slug), e.g. "schedules-to-excel". Required in Key
        /// mode (lower-case a-z, 0-9, '-'); never taken from <see cref="Product"/>, which is a storage name.</summary>
        public string ProductCode { get; set; } = "";
        /// <summary>https://brightsteptech.com/apps/&lt;slug&gt;/buy/</summary>
        public string BuyUrl { get; set; } = "";
        public string Endpoint { get; set; } = DefaultEndpoint;
        /// <summary>Sent to the server as addin_version.</summary>
        public string AddinVersion { get; set; } = "1.0.0";
        /// <summary>Windows user name, part of machine_hash. Default: Environment.UserName.</summary>
        public string OsUserName { get; set; } = Environment.UserName;
        public const string DefaultSupportEmail = "contact@brightsteptech.com";
        /// <summary>Named in every key-mode message that stops the user.</summary>
        public string SupportEmail { get; set; } = DefaultSupportEmail;
    }

    /// <summary>Picks the check for <see cref="LicenseOptions.Mode"/>. Entitlement mode is exactly today's check.</summary>
    public static class LicenseChecks
    {
        public static ILicenseCheck Create(Func<string?> userId, LicenseOptions o, IRecordStore store, IClock? clock = null) =>
            o.Mode == LicenseMode.Key
                ? new KeyLicenseCheck(userId, new HttpKeyClient(o.Endpoint), store, clock ?? new SystemClock(), o)
                : (ILicenseCheck)new EntitlementLicenseCheck(userId, new AutodeskEntitlementClient(), store, clock ?? new SystemClock(), o);
    }

    // ---------------------------------------------------------------- key format

    /// <summary>BRST-XXXXX-XXXXX-XXXXX-XXXXX: 20 Crockford base32 symbols, symbol 20 = check symbol.</summary>
    public static class LicenseKey
    {
        public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        /// <summary>Hyphen-minus, Unicode hyphens and dashes (U+2010-2015), minus sign, small/full-width hyphen-minus,
        /// soft hyphen, zero-width space and joiners, BOM.</summary>
        const string Ignorable = "-\u2010\u2011\u2012\u2013\u2014\u2015\u2212\uFE58\uFE63\uFF0D\u00AD\u200B\u200C\u200D\u2060\uFEFF";

        /// <summary>Returns the 20 normalised symbols, or null when the input is malformed or the check symbol is wrong.</summary>
        public static string? Normalise(string? input)
        {
            if (input == null) return null;
            // Drop every kind of space and line break (NBSP, CR/LF, tab...), invisible marks and every hyphen or dash
            // a mail client or word processor may put in a pasted key.
            var sb = new StringBuilder(input.Length);
            foreach (var ch in input)
                if (!char.IsWhiteSpace(ch) && Ignorable.IndexOf(ch) < 0) sb.Append(ch);
            var s = sb.ToString().ToUpperInvariant();
            if (s.StartsWith("BRST", StringComparison.Ordinal)) s = s.Substring(4);
            s = s.Replace('O', '0').Replace('I', '1').Replace('L', '1');
            if (s.Length != 20) return null;
            foreach (var c in s) if (Alphabet.IndexOf(c) < 0) return null;
            return CheckSymbol(s.Substring(0, 19)) == s[19] ? s : null;
        }

        /// <summary>sum((2i - 1) * value(s_i) for i = 1..19) mod 32, as a symbol. Odd weights are invertible mod 32,
        /// so any single wrong symbol changes the check (FORMAT change of 17 Dec 21:45).</summary>
        public static char CheckSymbol(string first19)
        {
            int sum = 0;
            for (int i = 0; i < 19; i++) sum += (2 * i + 1) * Alphabet.IndexOf(first19[i]); // 0-based i: weight 2(i+1) - 1
            return Alphabet[sum % 32];
        }

        public static string Format(string normalised) =>
            "BRST-" + string.Join("-", Enumerable.Range(0, 4).Select(i => normalised.Substring(i * 5, 5)));
    }

    /// <summary>Hashes the add-in sends (lower-case hex SHA-256 of UTF-8). We never send the raw ids.</summary>
    public static class KeyHashes
    {
        public static string User(string hostUserId, string productCode) => Sha256Hex(hostUserId + "|" + productCode);
        public static string Machine(string machineName, string osUserName) => Sha256Hex(machineName + "|" + osUserName);

        public static string Sha256Hex(string s)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2")));
        }
    }

    // ---------------------------------------------------------------- endpoint

    public sealed class KeyActivateRequest
    {
        public string Key = "", Product = "", UserHash = "", MachineHash = "", AddinVersion = "";

        public string ToJson() =>
            "{\"key\":" + MiniJson.Quote(Key) + ",\"product\":" + MiniJson.Quote(Product) + ",\"user_hash\":" + MiniJson.Quote(UserHash)
            + ",\"machine_hash\":" + MiniJson.Quote(MachineHash) + ",\"addin_version\":" + MiniJson.Quote(AddinVersion) + "}";
    }

    public sealed class KeyServerReply
    {
        public KeyServerReply(string status, string? lease, TimeSpan? retryAfter = null) { Status = status; Lease = lease; RetryAfter = retryAfter; }
        /// <summary>Client-side status for HTTP 429 (not sent by the server in a body).</summary>
        public const string RateLimited = "rate_limited";
        /// <summary>ok | seats_full | revoked | expired | unknown_key | wrong_product, or <see cref="RateLimited"/></summary>
        public string Status { get; }
        public string? Lease { get; }
        /// <summary>Retry-After of a 429, when the server sent one.</summary>
        public TimeSpan? RetryAfter { get; }

        /// <summary>Retry-After: delta seconds or an HTTP date. Null when absent or unreadable.</summary>
        public static TimeSpan? ParseRetryAfter(string? value, DateTime utcNow)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var v = value!.Trim();
            if (long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var secs)) return TimeSpan.FromSeconds(Math.Min(secs, 86400));
            if (DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                var d = at.UtcDateTime - utcNow;
                return d < TimeSpan.Zero ? TimeSpan.Zero : d;
            }
            return null;
        }

        public static KeyServerReply? Parse(string? json)
        {
            var d = MiniJson.ParseFlat(json);
            if (d == null || !(d.TryGetValue("status", out var st) && st is string status)) return null;
            return new KeyServerReply(status, d.TryGetValue("lease", out var l) ? l as string : null);
        }
    }

    /// <summary>POST /v1/activate. Returns null when the server could not be reached or answered non-200.</summary>
    public interface IKeyClient
    {
        KeyServerReply? Activate(KeyActivateRequest request);
    }

    /// <summary>HTTPS POST, 10 s timeout, system proxy with the Windows credentials. The one network call of key mode.</summary>
    public sealed class HttpKeyClient : IKeyClient
    {
        static readonly HttpClient Http = CreateHttp();
        readonly string _url;

        public HttpKeyClient(string endpointBase = LicenseOptions.DefaultEndpoint)
        {
            if (!Uri.TryCreate(endpointBase, UriKind.Absolute, out var u)
                || !(u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)))
                throw new ArgumentException("License endpoint must be https (http only for a loopback test server).", nameof(endpointBase));
            _url = endpointBase.TrimEnd('/') + "/v1/activate";
        }

        static HttpClient CreateHttp()
        {
            var h = new HttpClientHandler { UseProxy = true };  // Proxy null + UseProxy = the system (Windows) proxy
            try { h.DefaultProxyCredentials = CredentialCache.DefaultCredentials; } catch (Exception) { }
            return new HttpClient(h) { Timeout = TimeSpan.FromSeconds(10) };
        }

        public KeyServerReply? Activate(KeyActivateRequest request)
        {
            try
            {
                var body = Task.Run<KeyServerReply?>(async () =>
                {
                    using var content = new StringContent(request.ToJson(), Encoding.UTF8, "application/json");
                    using var resp = await Http.PostAsync(_url, content).ConfigureAwait(false);
                    if ((int)resp.StatusCode == 429)
                    {
                        var ra = resp.Headers.RetryAfter;
                        TimeSpan? wait = ra?.Delta ?? (ra?.Date is DateTimeOffset at ? at.UtcDateTime - DateTime.UtcNow : (TimeSpan?)null);
                        return new KeyServerReply(KeyServerReply.RateLimited, null, wait < TimeSpan.Zero ? TimeSpan.Zero : wait);
                    }
                    if (resp.StatusCode != HttpStatusCode.OK) return null;
                    return KeyServerReply.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
                }).GetAwaiter().GetResult();
                return body;
            }
            catch (Exception) { return null; }
        }
    }

    // ---------------------------------------------------------------- lease

    public sealed class LeasePayload
    {
        public int V; public string Kid = "", Lid = "", Product = "", UserHash = "", MachineHash = "", Plan = "";
        public long Iat, Exp;

        /// <summary>FORMAT "Accept only when": product, user and machine match, and iat - 86400 &lt;= now &lt; exp.</summary>
        public bool Accepts(string product, string userHash, string machineHash, DateTime utcNow)
        {
            var now = ToUnix(utcNow);
            return V == 1 && Product == product && UserHash == userHash && MachineHash == machineHash
                   && Iat - 86400 <= now && now < Exp;
        }

        public static long ToUnix(DateTime utc) => (long)Math.Floor((utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
    }

    /// <summary>Verifies a lease (ECDSA P-256, SHA-256, IEEE P1363 r||s) with the public key for its kid.</summary>
    public sealed class LeaseVerifier
    {
        /// <summary>The release public key. BUILD MUST REPLACE this placeholder (base64 of the 65-byte uncompressed point
        /// 04||X||Y, as WebCrypto exportKey("raw") gives). While it is a placeholder, no lease verifies.</summary>
        public const string Prod1PublicKey = "REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE";

        /// <summary>Release builds know only prod-1. The test-1 key lives in the test projects only.</summary>
        public static LeaseVerifier Release => new LeaseVerifier(new Dictionary<string, string> { { "prod-1", Prod1PublicKey } });

        public static bool IsPlaceholder(string key) => key.StartsWith("REPLACE_", StringComparison.Ordinal);

        readonly Dictionary<string, ECParameters> _keys = new Dictionary<string, ECParameters>(StringComparer.Ordinal);

        /// <param name="publicKeys">kid -> base64 of 04||X||Y (65 bytes). Placeholders and bad keys are skipped.</param>
        public LeaseVerifier(IDictionary<string, string> publicKeys)
        {
            foreach (var kv in publicKeys)
            {
                if (IsPlaceholder(kv.Value)) continue;
                byte[] raw;
                try { raw = Convert.FromBase64String(kv.Value); } catch (FormatException) { continue; }
                if (raw.Length != 65 || raw[0] != 0x04) continue;
                _keys[kv.Key] = new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    Q = new ECPoint { X = raw.Skip(1).Take(32).ToArray(), Y = raw.Skip(33).Take(32).ToArray() },
                };
            }
        }

        public IEnumerable<string> Kids => _keys.Keys;

        /// <summary>Signature and shape only; binding and time are <see cref="LeasePayload.Accepts"/>. Null = not valid.</summary>
        public LeasePayload? Verify(string? lease)
        {
            try
            {
                if (string.IsNullOrEmpty(lease)) return null;
                var parts = lease!.Trim().Split('.');
                if (parts.Length != 2) return null;
                var payloadBytes = Base64Url.Decode(parts[0]);
                var sig = Base64Url.Decode(parts[1]);
                if (payloadBytes == null || sig == null || sig.Length != 64) return null;
                var d = MiniJson.ParseFlat(Encoding.UTF8.GetString(payloadBytes));
                if (d == null) return null;
                var kid = d.TryGetValue("kid", out var k) ? k as string : null;
                if (kid == null || !_keys.TryGetValue(kid, out var pub)) return null;
                using (var ec = ECDsa.Create(pub))
                    if (!ec.VerifyData(payloadBytes, sig, HashAlgorithmName.SHA256)) return null;
                var p = new LeasePayload
                {
                    V = (int)(Num(d, "v") ?? 0), Kid = kid, Lid = Str(d, "lid"), Product = Str(d, "product"),
                    UserHash = Str(d, "user_hash"), MachineHash = Str(d, "machine_hash"), Plan = Str(d, "plan"),
                    Iat = Num(d, "iat") ?? long.MaxValue, Exp = Num(d, "exp") ?? long.MinValue,
                };
                return p.V == 1 ? p : null;
            }
            catch (Exception) { return null; }  // CryptographicException, bad point, etc.
        }

        static string Str(Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) && v is string s ? s : "";
        static long? Num(Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) && v is long n ? n : (long?)null;
    }

    public static class Base64Url
    {
        public static byte[]? Decode(string s)
        {
            if (s.Length == 0 || s.IndexOfAny(new[] { '+', '/', '=' }) >= 0) return null;
            var b = s.Replace('-', '+').Replace('_', '/');
            switch (b.Length % 4) { case 2: b += "=="; break; case 3: b += "="; break; case 1: return null; }
            try { return Convert.FromBase64String(b); } catch (FormatException) { return null; }
        }

        public static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Flat JSON objects only (strings, integers, true/false/null). No JSON library: nothing to clash in the host.</summary>
    public static class MiniJson
    {
        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        /// <summary>Null when the text is not one flat JSON object.</summary>
        public static Dictionary<string, object?>? ParseFlat(string? json)
        {
            if (json == null) return null;
            int i = 0;
            var d = new Dictionary<string, object?>(StringComparer.Ordinal);
            Ws(json, ref i);
            if (i >= json.Length || json[i] != '{') return null;
            i++; Ws(json, ref i);
            if (i < json.Length && json[i] == '}') { i++; return End(json, i) ? d : null; }
            while (true)
            {
                Ws(json, ref i);
                var key = Str(json, ref i); if (key == null) return null;
                Ws(json, ref i);
                if (i >= json.Length || json[i] != ':') return null;
                i++; Ws(json, ref i);
                if (i >= json.Length) return null;
                object? val;
                var c = json[i];
                if (c == '"') { val = Str(json, ref i); if (val == null) return null; }
                else if (c == '-' || (c >= '0' && c <= '9'))
                {
                    int st = i; i++;
                    while (i < json.Length && json[i] >= '0' && json[i] <= '9') i++;
                    if (i < json.Length && (json[i] == '.' || json[i] == 'e' || json[i] == 'E')) return null; // integers only
                    if (!long.TryParse(json.Substring(st, i - st), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) return null;
                    val = n;
                }
                else if (Lit(json, ref i, "true")) val = true;
                else if (Lit(json, ref i, "false")) val = false;
                else if (Lit(json, ref i, "null")) val = null;
                else return null;
                d[key] = val;
                Ws(json, ref i);
                if (i >= json.Length) return null;
                if (json[i] == ',') { i++; continue; }
                if (json[i] == '}') { i++; return End(json, i) ? d : null; }
                return null;
            }
        }

        static bool End(string s, int i) { Ws(s, ref i); return i == s.Length; }
        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static bool Lit(string s, ref int i, string lit)
        {
            if (string.CompareOrdinal(s, i, lit, 0, lit.Length) != 0) return false;
            i += lit.Length; return true;
        }

        static string? Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                var c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) return null;
                var e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u)) return null;
                        sb.Append((char)u); i += 4; break;
                    default: return null;
                }
            }
            return null;
        }
    }

    // ---------------------------------------------------------------- the check

    /// <summary>
    /// Key mode. Order: today's trial path (local, no network); then, if a key is stored, one online activate per host
    /// session (fresh lease); then the saved lease (offline up to 7 days after the last good check).
    /// No network call while no key is stored. A malformed key never reaches the server. When blocked, at most one
    /// server call per 60 s. The key is bound to the host user (roams with the profile, so pooled VDI keeps it); the
    /// lease is bound to user + machine, so a new machine activates online (same user = same seat on the server).
    /// </summary>
    public sealed class KeyLicenseCheck : ILicenseCheck
    {
        static readonly Regex CodeRx = new Regex("^[a-z0-9]+(-[a-z0-9]+)*$");
        /// <summary>Server product codes: lower-case a-z, 0-9 and single hyphens, e.g. "schedules-to-excel" (addins/_shared/products.json).</summary>
        public static bool IsValidProductCode(string? code) => code != null && code.Length <= 64 && CodeRx.IsMatch(code);
        public static readonly TimeSpan BlockedRetry = TimeSpan.FromSeconds(60);

        enum Outcome { NotAsked, Ok, Refused, Unreachable, Busy, ClockWrong, BadAnswer }
        /// <summary>A 429 without Retry-After waits this long; a longer Retry-After is honoured up to 1 hour.</summary>
        static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(1);

        readonly Func<string?> _userId;
        readonly IKeyClient _client;
        readonly IRecordStore _store;
        readonly IClock _clock;
        readonly LicenseOptions _o;
        readonly LeaseVerifier _verifier;
        readonly EntitlementLicenseCheck _trial;
        readonly string _code;
        bool _askedOnline;
        DateTime? _lastAskAt;
        DateTime? _notBefore;          // 429 Retry-After: no call before this time
        Outcome _last = Outcome.NotAsked;
        LicenseResult? _serverFailure; // a definitive "no" from the server this session
        bool _okThisSession;           // the server said ok this session (Licensed, not LicensedOffline)

        /// <exception cref="ArgumentException">ProductCode is not a server product code. Never falls back to Product.</exception>
        public KeyLicenseCheck(Func<string?> userId, IKeyClient client, IRecordStore store, IClock clock, LicenseOptions options,
            LeaseVerifier? verifier = null)
        {
            if (!IsValidProductCode(options.ProductCode))
                throw new ArgumentException("Key mode needs LicenseOptions.ProductCode set to the server's product code "
                    + "(lower-case a-z, 0-9 and '-', e.g. \"schedules-to-excel\", the code in addins/_shared/products.json); got \"" + options.ProductCode + "\".", nameof(options));
            _userId = userId; _client = client; _store = store; _clock = clock; _o = options; _code = options.ProductCode;
            _verifier = verifier ?? LeaseVerifier.Release;
            // The trial path is EntitlementLicenseCheck with no app id: it never calls Autodesk and keeps the same trial
            // file and signature as today's builds (AppId is empty in every shipped add-in), so the trial carries over.
            var trialOptions = new LicenseOptions
            {
                AppId = "", Product = options.Product, HostName = options.HostName, TrialDays = options.TrialDays,
                OfflineGraceDays = options.OfflineGraceDays, SigningSalt = options.SigningSalt, MachineId = options.MachineId,
            };
            _trial = new EntitlementLicenseCheck(userId, NoEntitlement.Instance, store, clock, trialOptions);
        }

        string KeyFile => "key-" + _code + ".dat";
        string LeaseFile => "lease-" + _code + ".dat";
        string Support => string.IsNullOrWhiteSpace(_o.SupportEmail) ? LicenseOptions.DefaultSupportEmail : _o.SupportEmail.Trim();

        public LicenseResult Check()
        {
            var user = _userId()?.Trim();
            if (string.IsNullOrEmpty(user)) return NotSignedIn();
            var trial = _trial.Check();
            var now = _clock.UtcNow;
            var rec = ReadKeyRecord(user!);
            if (rec == null) return trial.State == LicenseState.Trial ? trial : TrialOver();

            var key = rec.Text("key")!;
            var lastSeen = rec.Get("seen") ?? now;
            bool clockBack = now < lastSeen.AddDays(-1);
            if (!clockBack) WriteKeyRecord(user!, key, Max(now, lastSeen));

            bool trialOver = trial.State != LicenseState.Trial;
            bool blocked = trialOver && SavedLease(user!, now, clockBack) == null;
            // One call per host session; again only while blocked (also after a refusal: a seat freed or a card fixed
            // counts without a restart), and then at most once a minute and never before a 429's Retry-After.
            if ((!_askedOnline || (blocked && RetryDue(now))) && !Throttled(now))
            {
                var refused = Ask(user!, key, now, out bool dropsLease);
                if (refused != null)
                {
                    if (dropsLease) _store.Delete(LeaseFile);   // revoked/expired/wrong_product stop now, not at lease end
                    _okThisSession = false;
                    _serverFailure = refused;                   // seats_full/unknown_key keep a valid lease running
                }
                if (_last == Outcome.Ok)
                {   // the server's fresh lease agrees with this clock: a clock put right after running fast recovers
                    clockBack = false;
                    WriteKeyRecord(user!, key, now);
                }
            }
            if (SavedLease(user!, now, clockBack) != null)
                return _okThisSession
                    ? new LicenseResult(LicenseState.Licensed, 0, "Licensed.")
                    : new LicenseResult(LicenseState.LicensedOffline, 0, "Licensed (offline).");
            if (_serverFailure != null)
                return trialOver ? _serverFailure
                    : new LicenseResult(LicenseState.Trial, trial.TrialDaysLeft, trial.Message + " Your license key was not accepted: " + _serverFailure.Message);
            if (!trialOver) return trial;
            return Blocked(user!, now, clockBack);
        }

        /// <summary>The "Activate" button. Malformed keys never reach the server. A key the server refuses is not saved.</summary>
        public LicenseResult EnterKey(string? input)
        {
            var user = _userId()?.Trim();
            if (string.IsNullOrEmpty(user)) return NotSignedIn();
            var key = LicenseKey.Normalise(input);
            if (key == null)
                return new LicenseResult(LicenseState.KeyNeeded, 0,
                    "That is not a valid license key. It looks like BRST-XXXXX-XXXXX-XXXXX-XXXXX: copy it from your license email. Questions: " + Support + ".");
            var trial = _trial.Check();
            var now = _clock.UtcNow;
            if (Throttled(now))                        // a 429 asked us to wait: do not call again yet
                return trial.State == LicenseState.Trial
                    ? new LicenseResult(LicenseState.Trial, trial.TrialDaysLeft, BusyMessage() + " " + trial.Message)
                    : new LicenseResult(LicenseState.KeyNeeded, 0, BusyMessage());
            var refused = Ask(user!, key, now, out _);
            if (refused != null)                       // not saved; whatever was saved before stays
                return trial.State == LicenseState.Trial
                    ? new LicenseResult(refused.State, 0, refused.Message + " Your trial goes on: " + trial.Message)
                    : refused;
            _serverFailure = null;
            WriteKeyRecord(user!, key, _last == Outcome.Ok ? now : Max(now, ReadKeyRecord(user!)?.Get("seen") ?? now));
            if (_last == Outcome.Ok) return new LicenseResult(LicenseState.Licensed, 0, "Licensed. Thank you!");
            var why = _last == Outcome.ClockWrong ? ClockMessage() : _last == Outcome.BadAnswer ? BadAnswerMessage()
                : _last == Outcome.Busy ? BusyMessage() : UnreachableMessage();
            if (trial.State == LicenseState.Trial)
                return new LicenseResult(LicenseState.Trial, trial.TrialDaysLeft, "Your key is saved. " + why + " " + trial.Message);
            return new LicenseResult(LicenseState.KeyNeeded, 0, "Your key is saved. " + why);
        }

        /// <summary>The "Remove key" button: deletes the key and lease. The trial does not start again.</summary>
        public void RemoveKey()
        {
            _store.Delete(KeyFile);
            _store.Delete(LeaseFile);
            _askedOnline = false; _lastAskAt = null; _notBefore = null; _last = Outcome.NotAsked; _serverFailure = null; _okThisSession = false;
        }

        public bool HasKey { get { var u = _userId()?.Trim(); return !string.IsNullOrEmpty(u) && ReadKeyRecord(u!) != null; } }

        bool RetryDue(DateTime now) => _lastAskAt is DateTime t && (now < t || now - t >= BlockedRetry);
        bool Throttled(DateTime now) => _notBefore is DateTime nb && now < nb && _lastAskAt is DateTime t && now >= t;

        /// <summary>Calls the server once. Returns the refusal result when the server said no; null otherwise
        /// (see <see cref="_last"/>: Ok = new lease saved; Unreachable, ClockWrong, BadAnswer = nothing saved).</summary>
        LicenseResult? Ask(string user, string key, DateTime now, out bool dropsLease)
        {
            dropsLease = false;
            _askedOnline = true; _lastAskAt = now;
            var userHash = KeyHashes.User(user, _code);
            var machineHash = KeyHashes.Machine(_o.MachineId, _o.OsUserName);
            var reply = _client.Activate(new KeyActivateRequest
            { Key = key, Product = _code, UserHash = userHash, MachineHash = machineHash, AddinVersion = _o.AddinVersion });
            if (reply == null) { _last = Outcome.Unreachable; return null; }
            if (reply.Status == KeyServerReply.RateLimited)
            {
                var wait = reply.RetryAfter ?? BlockedRetry;
                _notBefore = now + (wait > MaxRetryAfter ? MaxRetryAfter : wait < BlockedRetry ? BlockedRetry : wait);
                _last = Outcome.Busy;
                return null;
            }
            switch (reply.Status)
            {
                case "ok":
                    var p = _verifier.Verify(reply.Lease);
                    if (p == null || p.Product != _code || p.UserHash != userHash || p.MachineHash != machineHash)
                    { _last = Outcome.BadAnswer; return null; }
                    if (!p.Accepts(_code, userHash, machineHash, now)) { _last = Outcome.ClockWrong; return null; }
                    _store.Write(LeaseFile, reply.Lease!.Trim());
                    _okThisSession = true; _serverFailure = null; _last = Outcome.Ok;
                    return null;
                case "seats_full": return Refused(LicenseState.SeatsFull,
                    "All seats on this license are in use. Ask your admin to free a seat, then try again. Questions: " + Support + ".");
                case "revoked": dropsLease = true; return Refused(LicenseState.Revoked,
                    "This license was refunded or cancelled, so it no longer works. If you think this is a mistake, write to " + Support + ".");
                case "expired": dropsLease = true; return Refused(LicenseState.Expired,
                    "Your subscription has ended. Restart it from the link in your license email. Questions: " + Support + ".");
                case "unknown_key": return Refused(LicenseState.KeyNeeded,
                    "We do not know this license key. Check it against your license email, or write to " + Support + ".");
                case "wrong_product": dropsLease = true; return Refused(LicenseState.KeyNeeded,
                    "This license key is for a different Brightstep add-in. Check which add-in your license email names, or write to " + Support + ".");
                default: _last = Outcome.BadAnswer; return null;
            }
        }

        /// <summary>No side effects here: Check() drops the lease; EnterKey() of a refused new key keeps the old key and lease.</summary>
        LicenseResult Refused(LicenseState s, string message)
        {
            _last = Outcome.Refused;
            return new LicenseResult(s, 0, message);
        }

        LeasePayload? SavedLease(string user, DateTime now, bool clockBack)
        {
            if (clockBack) return null;
            var p = SavedLeaseSigned(user);
            return p != null && p.Accepts(_code, KeyHashes.User(user, _code), KeyHashes.Machine(_o.MachineId, _o.OsUserName), now) ? p : null;
        }

        /// <summary>Saved lease with a good signature for this product, user and machine, whatever its dates.</summary>
        LeasePayload? SavedLeaseSigned(string user)
        {
            var p = _verifier.Verify(_store.Read(LeaseFile));
            return p != null && p.Product == _code && p.UserHash == KeyHashes.User(user, _code)
                   && p.MachineHash == KeyHashes.Machine(_o.MachineId, _o.OsUserName) ? p : null;
        }

        /// <summary>Trial over, a key is stored, no valid lease: say the true cause.</summary>
        LicenseResult Blocked(string user, DateTime now, bool clockBack)
        {
            var saved = SavedLeaseSigned(user);
            var unixNow = LeasePayload.ToUnix(now);
            string msg;
            if (clockBack || _last == Outcome.ClockWrong || (saved != null && unixNow < saved.Iat - 86400)) msg = ClockMessage();
            else if (_last == Outcome.Busy) msg = BusyMessage();
            else if (_last == Outcome.BadAnswer) msg = BadAnswerMessage();
            else if (saved != null && unixNow >= saved.Exp)
                msg = "Your license must be confirmed online every 7 days, and the last check was more than 7 days ago. " + UnreachableMessage();
            else msg = UnreachableMessage();
            return new LicenseResult(LicenseState.KeyNeeded, 0, msg);
        }

        string UnreachableMessage() =>
            "We could not reach Brightstep's license server. Check your internet connection. If it works, write to " + Support + ".";
        string BusyMessage() => "Brightstep's license server is busy. Try again in a few minutes.";
        string ClockMessage() =>
            "Your computer's date looks wrong, so we cannot confirm your license. Set the correct date and time in Windows, then try again. If the date is right, write to " + Support + ".";
        string BadAnswerMessage() =>
            "Brightstep's license server answered, but we could not confirm your license. Please write to " + Support + ".";

        LicenseResult NotSignedIn() => new LicenseResult(LicenseState.NotSignedIn, 0,
            "Please sign in to your Autodesk account in " + (string.IsNullOrWhiteSpace(_o.HostName) ? "Revit" : _o.HostName) + ", then try again.");

        LicenseResult TrialOver() => new LicenseResult(LicenseState.KeyNeeded, 0,
            "Your " + _o.TrialDays + "-day trial has ended. To keep using it, buy a license"
            + (string.IsNullOrWhiteSpace(_o.BuyUrl) ? "" : " at " + _o.BuyUrl.Trim()) + " and enter your license key. Questions: " + Support + ".");

        // key-<code>.dat: the key plus the latest time seen, HMAC-signed and bound to the host user (not the machine:
        // a roaming profile on pooled VDI keeps it), so the clock cannot be wound back unnoticed.
        byte[] RecordKey(string user)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(Encoding.UTF8.GetBytes(_o.SigningSalt + "|key|" + _code + "|" + user));
        }

        SignedRecord? ReadKeyRecord(string user)
        {
            var r = SignedRecord.Parse(_store.Read(KeyFile), RecordKey(user));
            return r != null && LicenseKey.Normalise(r.Text("key")) != null ? r : null;
        }

        void WriteKeyRecord(string user, string key, DateTime seen) =>
            _store.Write(KeyFile, new SignedRecord().Set("key", key).Set("seen", seen).Serialize(RecordKey(user)));

        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

        sealed class NoEntitlement : IEntitlementClient
        {
            public static readonly NoEntitlement Instance = new NoEntitlement();
            public bool? IsEntitled(string userId, string appId) => null;
        }
    }
}
