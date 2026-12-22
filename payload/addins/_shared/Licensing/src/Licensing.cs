// Compiled as SOURCE into each add-in's own host assembly (see README: one rule for every add-in).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Brightstep.Licensing
{
    public enum LicenseState
    {
        /// <summary>Autodesk says the user owns the app (checked online now).</summary>
        Licensed,
        /// <summary>Offline, but a signed result from the last 7 days says the user owns it.</summary>
        LicensedOffline,
        /// <summary>Not bought yet; inside our own trial.</summary>
        Trial,
        TrialExpired,
        /// <summary>Not signed in to Autodesk in the host, so we cannot know who the user is.</summary>
        NotSignedIn,
        // Key mode only (KeyLicensing.cs). Never returned by EntitlementLicenseCheck. None of them may run.
        /// <summary>Trial over and no confirmed license key (none entered, refused key, or offline with no valid lease).</summary>
        KeyNeeded,
        /// <summary>Every seat of the license is taken by other users.</summary>
        SeatsFull,
        /// <summary>The license was refunded or cancelled.</summary>
        Revoked,
        /// <summary>The subscription ended.</summary>
        Expired,
    }

    /// <summary>Which check an add-in runs. Key mode lives in KeyLicensing.cs (built ahead, not in Licensing.props);
    /// declared here so EntitlementLicenseCheck can refuse Key options.</summary>
    public enum LicenseMode
    {
        /// <summary>Autodesk Entitlement API (paid marketplace listing). Default: today's behaviour.</summary>
        Entitlement,
        /// <summary>Trial listing + license key sold on brightsteptech.com, checked against our endpoint.</summary>
        Key,
    }

    public sealed class LicenseResult
    {
        public LicenseResult(LicenseState state, int trialDaysLeft, string message)
        { State = state; TrialDaysLeft = trialDaysLeft; Message = message; }
        public LicenseState State { get; }
        public int TrialDaysLeft { get; }
        public string Message { get; }
        public bool MayRun => State == LicenseState.Licensed || State == LicenseState.LicensedOffline || State == LicenseState.Trial;
    }

    public interface ILicenseCheck
    {
        LicenseResult Check();
    }

    /// <summary>Answers "did this user buy this app?" true / false, or null when the answer could not be fetched.</summary>
    public interface IEntitlementClient
    {
        bool? IsEntitled(string userId, string appId);
    }

    public interface IClock { DateTime UtcNow { get; } }
    public sealed class SystemClock : IClock { public DateTime UtcNow => DateTime.UtcNow; }

    /// <summary>Reads and writes small named records. The file store keeps them under %AppData%.</summary>
    public interface IRecordStore
    {
        string? Read(string name);
        void Write(string name, string content);
        void Delete(string name);
    }

    public sealed class FileRecordStore : IRecordStore
    {
        readonly string _dir;
        public FileRecordStore(string directory) { _dir = directory; }

        /// <summary>%AppData%\Brightstep\{product}: outside the .bundle, so reinstalling does not reset the trial.</summary>
        public static FileRecordStore ForProduct(string product) =>
            new FileRecordStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Brightstep", product));

        public string? Read(string name)
        {
            try { var p = Path.Combine(_dir, name); return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public void Write(string name, string content)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                var p = Path.Combine(_dir, name);
                var tmp = p + ".tmp";
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(p)) File.Delete(p);
                File.Move(tmp, p);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Delete(string name)
        {
            try { var p = Path.Combine(_dir, name); if (File.Exists(p)) File.Delete(p); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Autodesk Entitlement API: GET checkentitlement?userid=&amp;appid= returns JSON with "IsValid".
    /// The only network call in our add-ins. Short timeout; any failure returns null (treated as offline).
    /// </summary>
    public sealed class AutodeskEntitlementClient : IEntitlementClient
    {
        public const string DefaultEndpoint = "https://apps.autodesk.com/webservices/checkentitlement";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        readonly string _endpoint;

        public AutodeskEntitlementClient(string endpoint = DefaultEndpoint) { _endpoint = endpoint; }

        public bool? IsEntitled(string userId, string appId)
        {
            try
            {
                var url = _endpoint + "?userid=" + Uri.EscapeDataString(userId) + "&appid=" + Uri.EscapeDataString(appId);
                // Run off the host's UI thread context so .Result cannot deadlock.
                var body = Task.Run(async () =>
                {
                    using var resp = await Http.GetAsync(url).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) return null;
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }).GetAwaiter().GetResult();
                return body == null ? null : ParseIsValid(body);
            }
            catch (Exception) { return null; }
        }

        static readonly Regex IsValidRx = new Regex("\"IsValid\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);

        /// <summary>Reads IsValid from the reply without a JSON library (no dependency to clash in the host).</summary>
        public static bool? ParseIsValid(string json)
        {
            var m = IsValidRx.Match(json ?? "");
            if (!m.Success) return null;
            return string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed partial class LicenseOptions
    {
        public string AppId { get; set; } = "";
        public string Product { get; set; } = "";
        /// <summary>Host product named in messages ("Revit", "AutoCAD").</summary>
        public string HostName { get; set; } = "Revit";
        public int TrialDays { get; set; } = 14;
        public int OfflineGraceDays { get; set; } = 7;
        /// <summary>Key material for the HMAC that signs cached records. Not a secret against a determined cracker;
        /// it stops casual editing and copying of the files between users or machines.</summary>
        public string SigningSalt { get; set; } = "";
        /// <summary>Binds records to this machine. Default: machine name.</summary>
        public string MachineId { get; set; } = Environment.MachineName;
        /// <summary>Entitlement (default, today's behaviour) or Key. Only LicenseChecks.Create (KeyLicensing.cs) builds
        /// the Key check; EntitlementLicenseCheck refuses Key options.</summary>
        public LicenseMode Mode { get; set; } = LicenseMode.Entitlement;
    }

    /// <summary>
    /// Entitlement check with a signed cache, offline grace and our own trial keyed to the Autodesk user id.
    /// Flow: ask Autodesk; yes = licensed (cache it); no = trial or expired; no answer = cached yes within grace, else trial.
    /// </summary>
    public sealed class EntitlementLicenseCheck : ILicenseCheck
    {
        readonly Func<string?> _userId;
        readonly IEntitlementClient _client;
        readonly IRecordStore _store;
        readonly IClock _clock;
        readonly LicenseOptions _o;
        LicenseResult? _sessionResult;

        public EntitlementLicenseCheck(Func<string?> userId, IEntitlementClient client, IRecordStore store, IClock clock, LicenseOptions options)
        {
            if (options.Mode == LicenseMode.Key)
                throw new ArgumentException("These options are for Key mode: build the check with LicenseChecks.Create, "
                    + "not EntitlementLicenseCheck (it would ignore the license key).", nameof(options));
            _userId = userId; _client = client; _store = store; _clock = clock; _o = options;
        }

        /// <summary>Checks once per session (per instance) after a positive online answer; otherwise checks again.</summary>
        public LicenseResult Check()
        {
            if (_sessionResult != null && _sessionResult.State == LicenseState.Licensed) return _sessionResult;
            _sessionResult = CheckNow();
            return _sessionResult;
        }

        LicenseResult CheckNow()
        {
            var user = _userId()?.Trim();
            if (string.IsNullOrEmpty(user))
                return new LicenseResult(LicenseState.NotSignedIn, 0, "Please sign in to your Autodesk account in " + (string.IsNullOrWhiteSpace(_o.HostName) ? "Revit" : _o.HostName) + ", then try again.");
            var now = _clock.UtcNow;
            var key = Key(user!);
            var licName = "license-" + Hash(user!).Substring(0, 16) + ".dat";
            var trialName = "trial-" + Hash(user!).Substring(0, 16) + ".dat";

            var online = string.IsNullOrEmpty(_o.AppId) ? null : _client.IsEntitled(user!, _o.AppId);
            var lic = SignedRecord.Parse(_store.Read(licName), key);
            bool clockWentBack = lic != null && lic.Get("seen") is DateTime seen && now < seen.AddDays(-1);

            if (online == true)
            {
                _store.Write(licName, new SignedRecord().Set("user", user!).Set("valid", now).Set("seen", now).Serialize(key));
                return new LicenseResult(LicenseState.Licensed, 0, "Licensed.");
            }
            if (online == false) _store.Delete(licName);

            if (online == null && lic != null && !clockWentBack && lic.Get("valid") is DateTime validAt
                && lic.Text("user") == user && now >= validAt.AddDays(-1) && now <= validAt.AddDays(_o.OfflineGraceDays))
            {
                _store.Write(licName, lic.Set("seen", Max(now, lic.Get("seen") ?? now)).Serialize(key));
                return new LicenseResult(LicenseState.LicensedOffline, 0, "Licensed (offline).");
            }

            // Trial: start date stored signed, keyed to the user id. An edited file ends the trial. A deleted file starts a
            // new trial (known limit: no server, by the SPEC's no-network rule; see README).
            var trial = SignedRecord.Parse(_store.Read(trialName), key);
            DateTime start;
            if (trial?.Get("start") is DateTime s && trial.Text("user") == user) start = s;
            else
            {
                var raw = _store.Read(trialName);
                if (raw != null)
                {
                    // Present but not valid: someone edited it. Treat the trial as used.
                    return Expired(online);
                }
                start = now;
                trial = new SignedRecord().Set("user", user!).Set("start", start);
            }
            var lastSeen = trial!.Get("seen") ?? start;
            if (now < lastSeen.AddDays(-1)) return Expired(online); // clock set back
            _store.Write(trialName, trial.Set("seen", Max(now, lastSeen)).Serialize(key));

            var daysLeft = (int)Math.Ceiling((start.AddDays(_o.TrialDays) - now).TotalDays);
            if (daysLeft > 0)
                return new LicenseResult(LicenseState.Trial, daysLeft, daysLeft == 1 ? "Trial: 1 day left." : $"Trial: {daysLeft} days left.");
            return Expired(online);
        }

        LicenseResult Expired(bool? online) => new LicenseResult(LicenseState.TrialExpired, 0, online == null
            ? "Your trial has ended. Connect to the internet so we can confirm your purchase, or buy it on the Autodesk Marketplace."
            : "Your trial has ended. You can buy it on the Autodesk Marketplace.");

        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

        byte[] Key(string user)
        {
            using var sha = SHA256.Create();
            // The app id is deliberately left out (always ""): setting it at listing must not change the key, or a trial
            // started on a pre-listing build would read as edited and end early (EULA: 14 days from first use; search-sites
            // B79 m7). "" keeps the key byte-identical to every build shipped so far, whose AppId is empty.
            return sha.ComputeHash(Encoding.UTF8.GetBytes(_o.SigningSalt + "|" + _o.Product + "|" + "" + "|" + user + "|" + _o.MachineId));
        }

        static string Hash(string s)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2")));
        }
    }

    /// <summary>key=value lines plus an HMAC-SHA256 "sig" line. Parse returns null if the signature does not match.</summary>
    public sealed class SignedRecord
    {
        readonly SortedDictionary<string, string> _v = new SortedDictionary<string, string>(StringComparer.Ordinal);

        public SignedRecord Set(string k, string v) { _v[k] = v.Replace("\n", " ").Replace("\r", " "); return this; }
        public SignedRecord Set(string k, DateTime v) => Set(k, v.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        public string? Text(string k) => _v.TryGetValue(k, out var v) ? v : null;
        public DateTime? Get(string k) =>
            _v.TryGetValue(k, out var v) && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : (DateTime?)null;

        string Body() => string.Join("\n", _v.Select(kv => kv.Key + "=" + kv.Value));

        public string Serialize(byte[] key) => Body() + "\nsig=" + Sign(Body(), key);

        public static SignedRecord? Parse(string? text, byte[] key)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var r = new SignedRecord();
            string? sig = null;
            foreach (var line in text!.Replace("\r", "").Split('\n'))
            {
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                var k = line.Substring(0, i); var v = line.Substring(i + 1);
                if (k == "sig") sig = v; else r._v[k] = v;
            }
            if (sig == null || !FixedEquals(sig, Sign(r.Body(), key))) return null;
            return r;
        }

        static string Sign(string body, byte[] key)
        {
            using var h = new HMACSHA256(key);
            return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(body)));
        }

        static bool FixedEquals(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }
    }
}
