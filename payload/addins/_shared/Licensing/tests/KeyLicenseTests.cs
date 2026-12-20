using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Brightstep.Licensing;
using Xunit;

namespace Brightstep.Licensing.Tests;

/// <summary>test-1 key pair and vectors from vectors/lease-test-1.json (made by make-vectors.mjs with WebCrypto).</summary>
static class Vectors
{
    public static readonly JsonElement Root = JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "vectors", "lease-test-1.json"))).RootElement;
    public static string PublicRaw => Root.GetProperty("public_key_raw_b64").GetString()!;
    public static LeaseVerifier TestVerifier => new(new Dictionary<string, string> { { "test-1", PublicRaw } });

    public static ECDsa PrivateKey()
    {
        var k = ECDsa.Create();
        k.ImportFromPem(Root.GetProperty("private_key_pkcs8_pem").GetString());
        return k;
    }

    public static string Sign(string payloadJson, ECDsa key)
    {
        var p = Encoding.UTF8.GetBytes(payloadJson);
        return Base64Url.Encode(p) + "." + Base64Url.Encode(key.SignData(p, HashAlgorithmName.SHA256)); // P1363 by default
    }

    public static string Lease(ECDsa key, string product, string userHash, string machineHash, long iat, string kid = "test-1", long? exp = null) =>
        Sign($"{{\"v\":1,\"kid\":\"{kid}\",\"lid\":\"lic_1\",\"product\":\"{product}\",\"user_hash\":\"{userHash}\"," +
             $"\"machine_hash\":\"{machineHash}\",\"plan\":\"month\",\"iat\":{iat},\"exp\":{exp ?? iat + 604800}}}", key);
}

/// <summary>A fake /v1/activate: answers Status; on "ok" signs a lease for the request with the test-1 key.</summary>
sealed class FakeKeyClient : IKeyClient
{
    readonly IClock _clock;
    readonly ECDsa _key = Vectors.PrivateKey();
    public FakeKeyClient(IClock clock) { _clock = clock; }
    public bool Reachable = true;
    public string Status = "ok";
    public bool Busy;                 // HTTP 429
    public TimeSpan? RetryAfter;
    public string? LeaseOverride;
    public int Calls;
    public KeyActivateRequest? Last;

    public KeyServerReply? Activate(KeyActivateRequest r)
    {
        Calls++; Last = r;
        if (!Reachable) return null;
        if (Busy) return new KeyServerReply(KeyServerReply.RateLimited, null, RetryAfter);
        if (Status != "ok") return new KeyServerReply(Status, null);
        return new KeyServerReply("ok", LeaseOverride ??
            Vectors.Lease(_key, r.Product, r.UserHash, r.MachineHash, LeasePayload.ToUnix(_clock.UtcNow)));
    }
}

public class KeyLicenseTests
{
    static readonly string GoodKey = Vectors.Root.GetProperty("valid_keys")[0].GetProperty("input").GetString()!;
    const string Code = "schedules-to-excel";   // live site slug (addins/_shared/products.json)
    readonly FakeClock _clock = new();
    readonly MemStore _store = new();
    readonly FakeKeyClient _client;
    string? _user = "USER123";

    public KeyLicenseTests() { _client = new FakeKeyClient(_clock); }

    LicenseOptions Opts(string machine = "PC1") => new()
    {
        Mode = LicenseMode.Key, Product = "SchedulesExcel", ProductCode = Code, SigningSalt = "test", MachineId = machine,
        OsUserName = "drafter", BuyUrl = "https://brightsteptech.com/apps/schedules-to-excel/buy/",
    };

    KeyLicenseCheck New(string machine = "PC1", LeaseVerifier? v = null) =>
        new(() => _user, _client, _store, _clock, Opts(machine), v ?? Vectors.TestVerifier);

    /// <summary>Starts the trial (first use, no network) and moves past its 14 days.</summary>
    void PastTrial() { New().Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15); }

    // ---- key format and vectors

    [Fact]
    public void Vector_keys_normalise_as_the_file_says()
    {
        foreach (var k in Vectors.Root.GetProperty("valid_keys").EnumerateArray())
            Assert.Equal(k.GetProperty("normalised").GetString(), LicenseKey.Normalise(k.GetProperty("input").GetString()));
        foreach (var k in Vectors.Root.GetProperty("invalid_keys").EnumerateArray())
            Assert.Null(LicenseKey.Normalise(k.GetProperty("input").GetString()));
    }

    [Fact]
    public void Every_single_symbol_substitution_of_a_valid_key_is_rejected()
    {
        int tried = 0;
        foreach (var k in Vectors.Root.GetProperty("valid_keys").EnumerateArray())
        {
            var n = k.GetProperty("normalised").GetString()!;
            Assert.Equal(n, LicenseKey.Normalise(n));
            for (int pos = 0; pos < 20; pos++)
                foreach (var c in LicenseKey.Alphabet)
                {
                    if (c == n[pos]) continue;
                    var bad = n.Substring(0, pos) + c + n.Substring(pos + 1);
                    Assert.True(LicenseKey.Normalise(bad) == null, $"{bad} (pos {pos + 1}) passed the check");
                    tried++;
                }
        }
        Assert.Equal(3 * 20 * 31, tried);
    }

    [Fact]
    public void Check_symbol_uses_odd_weights()
    {
        // Contract example: 18 zeros then "1" -> weight of symbol 19 is 2*19 - 1 = 37 -> 37 mod 32 = 5.
        Assert.Equal('5', LicenseKey.CheckSymbol(new string('0', 18) + "1"));
        Assert.Equal('1', LicenseKey.CheckSymbol("1" + new string('0', 18)));   // weight 1
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BRST-")]
    [InlineData("hello world")]
    public void Garbage_is_not_a_key(string? input) => Assert.Null(LicenseKey.Normalise(input));

    [Fact]
    public void Format_round_trips()
    {
        var n = LicenseKey.Normalise(GoodKey)!;
        Assert.Equal(GoodKey, LicenseKey.Format(n));
    }

    [Fact]
    public void Vector_lease_from_WebCrypto_verifies_and_hashes_match()
    {
        var ctx = Vectors.Root.GetProperty("context");
        var product = ctx.GetProperty("product").GetString()!;
        var uh = KeyHashes.User(ctx.GetProperty("host_user_id").GetString()!, product);
        var mh = KeyHashes.Machine(ctx.GetProperty("machine_name").GetString()!, ctx.GetProperty("os_user").GetString()!);
        Assert.Equal(ctx.GetProperty("user_hash").GetString(), uh);
        Assert.Equal(ctx.GetProperty("machine_hash").GetString(), mh);
        var p = Vectors.TestVerifier.Verify(Vectors.Root.GetProperty("lease").GetString());
        Assert.NotNull(p);
        Assert.Equal("lic_test_0001", p!.Lid);
        Assert.Equal("year", p.Plan);
        foreach (var t in Vectors.Root.GetProperty("accept_at_unix").EnumerateArray())
            Assert.True(p.Accepts(product, uh, mh, DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()).UtcDateTime));
        foreach (var t in Vectors.Root.GetProperty("reject_at_unix").EnumerateArray())
            Assert.False(p.Accepts(product, uh, mh, DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()).UtcDateTime));
    }

    // ---- lease verify

    [Theory]
    [InlineData(0)]   // payload
    [InlineData(1)]   // signature
    public void Tampered_byte_is_rejected(int part)
    {
        var lease = Vectors.Root.GetProperty("lease").GetString()!;
        var parts = lease.Split('.');
        var b = Base64Url.Decode(parts[part])!;
        b[b.Length / 2] ^= 0x01;
        parts[part] = Base64Url.Encode(b);
        Assert.Null(Vectors.TestVerifier.Verify(string.Join(".", parts)));
    }

    [Theory]
    [InlineData("other-product", "u", "m")]
    [InlineData(Code, "other-user", "m")]
    [InlineData(Code, "u", "other-machine")]
    public void Wrong_product_user_or_machine_is_not_accepted(string product, string user, string machine)
    {
        using var k = Vectors.PrivateKey();
        var now = _clock.UtcNow;
        var p = Vectors.TestVerifier.Verify(Vectors.Lease(k, Code, "u", "m", LeasePayload.ToUnix(now)))!;
        Assert.True(p.Accepts(Code, "u", "m", now));
        Assert.False(p.Accepts(product, user, machine, now));
    }

    [Fact]
    public void Release_verifier_rejects_the_test_key()
    {
        Assert.True(LeaseVerifier.IsPlaceholder(LeaseVerifier.Prod1PublicKey)); // build must replace it before release
        Assert.Empty(LeaseVerifier.Release.Kids);
        using var k = Vectors.PrivateKey();
        var testLease = Vectors.Lease(k, Code, "u", "m", 1);
        var fakeProd = Vectors.Lease(k, Code, "u", "m", 1, kid: "prod-1");
        Assert.Null(LeaseVerifier.Release.Verify(testLease));
        Assert.Null(LeaseVerifier.Release.Verify(fakeProd));
        // Release key set (here: some real prod-1 key): a test-1 lease still fails, it knows only prod-1.
        using var prod = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = prod.ExportParameters(false).Q;
        var prodRaw = Convert.ToBase64String(new byte[] { 4 }.Concat(q.X!).Concat(q.Y!).ToArray());
        var release = new LeaseVerifier(new Dictionary<string, string> { { "prod-1", prodRaw } });
        Assert.Null(release.Verify(testLease));
        Assert.Null(release.Verify(fakeProd));
        Assert.NotNull(release.Verify(Vectors.Lease(prod, Code, "u", "m", 1, kid: "prod-1")));
    }

    [Fact]
    public void Full_check_with_release_verifier_never_licenses_a_test_lease()
    {
        PastTrial();
        var r = New(v: LeaseVerifier.Release).EnterKey(GoodKey);
        Assert.False(r.MayRun);
        Assert.Null(_store.Read("lease-" + Code + ".dat"));
    }

    [Theory]
    [InlineData("v", "2")]
    [InlineData("iat", "\"x\"")]
    public void Bad_payload_fields_are_rejected(string field, string value)
    {
        using var k = Vectors.PrivateKey();
        var json = $"{{\"v\":1,\"kid\":\"test-1\",\"product\":\"p\",\"user_hash\":\"u\",\"machine_hash\":\"m\",\"iat\":1,\"exp\":604801,\"{field}\":{value}}}";
        var p = Vectors.TestVerifier.Verify(Vectors.Sign(json, k));
        Assert.True(p == null || !p.Accepts("p", "u", "m", DateTimeOffset.FromUnixTimeSeconds(2).UtcDateTime));
    }

    // ---- the check

    [Fact]
    public void Valid_key_and_lease_is_licensed_and_saved()
    {
        PastTrial();
        var c = New();
        var r = c.EnterKey(GoodKey);
        Assert.Equal(LicenseState.Licensed, r.State);
        Assert.True(r.MayRun);
        Assert.NotNull(_store.Read("key-" + Code + ".dat"));
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
        Assert.Equal(LicenseKey.Normalise(GoodKey), _client.Last!.Key);
        Assert.Equal(Code, _client.Last.Product);
        Assert.Equal(KeyHashes.User("USER123", Code), _client.Last.UserHash);
        Assert.Equal(KeyHashes.Machine("PC1", "drafter"), _client.Last.MachineHash);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(1, _client.Calls); // one call per session
    }

    [Fact]
    public void Next_session_calls_once_and_renews_the_lease()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _clock.UtcNow = _clock.UtcNow.AddDays(6);
        var c = New();
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(2, _client.Calls);
        _client.Reachable = false;
        _clock.UtcNow = _clock.UtcNow.AddDays(6.9); // 12.9 days after the first lease, 6.9 after the renewal
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
    }

    [Fact]
    public void Offline_day_7_ok_and_day_7_plus_1_second_blocked()
    {
        PastTrial(); New().EnterKey(GoodKey);
        var issued = _clock.UtcNow;
        _client.Reachable = false;
        _clock.UtcNow = issued.AddDays(7).AddSeconds(-1);
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
        _clock.UtcNow = issued.AddDays(7).AddSeconds(1);
        var r = New().Check();
        Assert.Equal(LicenseState.KeyNeeded, r.State);
        Assert.False(r.MayRun);
        Assert.Contains("confirmed online every 7 days", r.Message);
        Assert.Contains("could not reach Brightstep's license server", r.Message);
        Assert.Contains("contact@brightsteptech.com", r.Message);
    }

    [Fact]
    public void Clock_set_back_over_a_day_is_not_accepted()
    {
        PastTrial(); New().EnterKey(GoodKey);
        var issued = _clock.UtcNow;
        _client.Reachable = false;
        _clock.UtcNow = issued.AddDays(-1).AddSeconds(1);
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
        _clock.UtcNow = issued.AddDays(-1).AddSeconds(-1);
        Assert.False(New().Check().MayRun);
    }

    [Fact]
    public void Clock_wound_back_after_use_does_not_stretch_the_lease()
    {
        PastTrial(); New().EnterKey(GoodKey);
        var issued = _clock.UtcNow;
        _client.Reachable = false;
        _clock.UtcNow = issued.AddDays(6); New().Check();          // seen = day 6
        _clock.UtcNow = issued.AddDays(4);                          // wound back 2 days, lease itself still in window
        Assert.False(New().Check().MayRun);
    }

    [Theory]
    [InlineData("seats_full", LicenseState.SeatsFull, "Ask your admin to free a seat, then try again", false)]
    [InlineData("revoked", LicenseState.Revoked, "refunded or cancelled", true)]
    [InlineData("expired", LicenseState.Expired, "Restart it from the link in your license email", true)]
    [InlineData("unknown_key", LicenseState.KeyNeeded, "do not know this license key", false)]
    [InlineData("wrong_product", LicenseState.KeyNeeded, "different Brightstep add-in", true)]
    public void Each_server_status_maps_to_its_message(string status, LicenseState state, string words, bool dropsLease)
    {
        PastTrial();
        _client.Reachable = false; New().EnterKey(GoodKey);        // key saved, no lease yet
        _client.Reachable = true; _client.Status = status;
        var c = New();
        var r = c.Check();
        Assert.Equal(state, r.State);
        Assert.Contains(words, r.Message);
        Assert.False(r.MayRun);
        Assert.Equal(state, c.Check().State);

        _client.Status = "ok"; New().Check();                      // now a good lease exists
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        _client.Status = status;
        var withLease = New().Check();
        if (dropsLease)
        {   // refund/cancel/wrong product stop now, not at lease end
            Assert.False(withLease.MayRun);
            Assert.Null(_store.Read("lease-" + Code + ".dat"));
            _client.Reachable = false;
            Assert.False(New().Check().MayRun);
        }
        else
        {   // seats_full / unknown_key (e.g. a server restore) never delete a valid lease
            Assert.Equal(LicenseState.LicensedOffline, withLease.State);
            Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
        }
    }

    [Theory]
    [InlineData("seats_full")]
    [InlineData("unknown_key")]
    public void Refused_key_is_not_saved(string status)
    {
        _client.Status = status;
        var r = New().EnterKey(GoodKey);
        Assert.False(r.MayRun);
        Assert.Null(_store.Read("key-" + Code + ".dat"));
        Assert.Equal(LicenseState.Trial, New().Check().State);     // trial goes on
    }

    [Fact]
    public void Unknown_status_or_bad_lease_counts_as_unreachable()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        _client.Status = "maintenance";
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
        _client.Status = "ok"; _client.LeaseOverride = "not.a-lease";
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
    }

    [Fact]
    public void Server_unreachable_with_a_lease_runs_offline()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _client.Reachable = false;
        _clock.UtcNow = _clock.UtcNow.AddDays(3);
        var r = New().Check();
        Assert.Equal(LicenseState.LicensedOffline, r.State);
        Assert.True(r.MayRun);
    }

    [Fact]
    public void Server_unreachable_without_a_lease_after_trial_is_blocked_with_a_plain_message()
    {
        PastTrial();
        _client.Reachable = false;
        var r = New().EnterKey(GoodKey);
        Assert.Equal(LicenseState.KeyNeeded, r.State);
        Assert.Contains("could not reach", r.Message);
        Assert.NotNull(_store.Read("key-" + Code + ".dat"));       // saved: pasted once
        var c = New();
        Assert.Equal(LicenseState.KeyNeeded, c.Check().State);
        _client.Reachable = true;                                  // back online, same session
        Assert.Equal(LicenseState.KeyNeeded, c.Check().State);     // within 60 s: no second call
        _clock.UtcNow = _clock.UtcNow.AddSeconds(61);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
    }

    [Fact]
    public void Server_unreachable_without_a_lease_during_trial_keeps_the_trial_and_calls_once_per_session()
    {
        _client.Reachable = false;
        var r = New().EnterKey(GoodKey);
        Assert.Equal(LicenseState.Trial, r.State);
        Assert.Contains("key is saved", r.Message);
        var c = New();
        Assert.Equal(LicenseState.Trial, c.Check().State);
        Assert.Equal(LicenseState.Trial, c.Check().State);
        Assert.Equal(2, _client.Calls); // EnterKey + one per new session, no freeze on every command
    }

    [Fact]
    public void Trial_is_unchanged_14_days_and_no_network_call_without_a_key()
    {
        var r = New().Check();
        Assert.Equal(LicenseState.Trial, r.State);
        Assert.Equal(14, r.TrialDaysLeft);
        _clock.UtcNow = _clock.UtcNow.AddDays(13.5);
        Assert.Equal(1, New().Check().TrialDaysLeft);
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        var e = New().Check();
        Assert.Equal(LicenseState.KeyNeeded, e.State);
        Assert.False(e.MayRun);
        Assert.Contains("14-day trial has ended", e.Message);
        Assert.Contains("https://brightsteptech.com/apps/schedules-to-excel/buy/", e.Message);
        Assert.Equal(0, _client.Calls);
    }

    [Fact]
    public void Trial_carries_over_from_an_entitlement_build_with_no_app_id()
    {
        // Every shipped add-in today: EntitlementLicenseCheck, AppId empty. Same salt/product/machine -> same trial file.
        var o = Opts(); o.Mode = LicenseMode.Entitlement; o.AppId = "";
        new EntitlementLicenseCheck(() => _user, new FakeClient(), _store, _clock, o).Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(10);
        Assert.Equal(4, New().Check().TrialDaysLeft);
    }

    [Theory]
    [InlineData("BRST-12345")]
    [InlineData("BRST-7K3QX-9ZM2P-DV4TR-8HWCS")] // bad check symbol
    [InlineData("not a key")]
    public void Malformed_key_never_calls_the_server(string input)
    {
        var r = New().EnterKey(input);
        Assert.Equal(LicenseState.KeyNeeded, r.State);
        Assert.Contains("BRST-XXXXX", r.Message);
        Assert.Equal(0, _client.Calls);
        Assert.Null(_store.Read("key-" + Code + ".dat"));
    }

    [Fact]
    public void Key_removed_after_trial_is_trial_ended_not_a_new_trial()
    {
        PastTrial();
        var c = New();
        Assert.Equal(LicenseState.Licensed, c.EnterKey(GoodKey).State);
        c.RemoveKey();
        Assert.Null(_store.Read("key-" + Code + ".dat"));
        Assert.Null(_store.Read("lease-" + Code + ".dat"));
        Assert.Equal(LicenseState.KeyNeeded, c.Check().State);
        Assert.Equal(LicenseState.KeyNeeded, New().Check().State);
    }

    [Fact]
    public void Key_entered_on_day_one_and_removed_keeps_the_original_trial_start()
    {
        _clock.UtcNow = _clock.UtcNow.AddDays(2);
        var c = New(); c.Check();                                  // first use: day 2
        c.EnterKey(GoodKey);
        _clock.UtcNow = _clock.UtcNow.AddDays(5);
        c.RemoveKey();
        Assert.Equal(9, New().Check().TrialDaysLeft);
    }

    [Fact]
    public void Edited_key_file_counts_as_no_key()
    {
        PastTrial(); New().EnterKey(GoodKey);
        var f = "key-" + Code + ".dat";
        Assert.Contains("seen=2026-12-31", _store.Files[f]);
        _store.Files[f] = _store.Files[f].Replace("seen=2026-12-31", "seen=2026-12-01");
        Assert.Equal(LicenseState.KeyNeeded, New().Check().State);
        Assert.Contains("trial has ended", New().Check().Message);
    }

    [Fact]
    public void Lease_copied_to_another_machine_is_not_accepted()
    {
        PastTrial(); New("PC1").EnterKey(GoodKey);
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
        var other = new MemStore();
        foreach (var kv in _store.Files) other.Files[kv.Key] = kv.Value;   // whole folder copied to PC2
        _client.Reachable = false;
        var c = new KeyLicenseCheck(() => _user, _client, other, _clock, Opts("PC2"), Vectors.TestVerifier);
        Assert.False(c.Check().MayRun);
    }

    [Fact]
    public void Another_host_user_needs_their_own_activation()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _client.Reachable = false;
        _user = "OTHER";
        var c = New();
        // Key file is per machine, lease is per user: OTHER has no lease and no trial left on this clock.
        c.Check(); // first use starts OTHER's trial
        _clock.UtcNow = _clock.UtcNow.AddDays(15);
        Assert.False(New().Check().MayRun);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Not_signed_in_cannot_run_and_never_calls(string? user)
    {
        _user = user;
        Assert.Equal(LicenseState.NotSignedIn, New().Check().State);
        Assert.Equal(LicenseState.NotSignedIn, New().EnterKey(GoodKey).State);
        Assert.Equal(0, _client.Calls);
    }

    // ---- QA r1 fixes

    [Fact]
    public void Pooled_vdi_new_machine_name_keeps_the_key_and_activates_online()   // M3
    {
        PastTrial(); New("VDI-001").EnterKey(GoodKey);            // roaming profile: same store, new VM name next login
        var c = New("VDI-042");
        Assert.True(c.HasKey);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(KeyHashes.Machine("VDI-042", "drafter"), _client.Last!.MachineHash);
        Assert.Equal(KeyHashes.User("USER123", Code), _client.Last.UserHash); // same user = same seat on the server
        _client.Reachable = false;                                 // next login, server down: lease is per machine
        var d = New("VDI-077");
        Assert.True(d.HasKey);
        var r = d.Check();
        Assert.False(r.MayRun);
        Assert.Contains("could not reach Brightstep's license server", r.Message);
        Assert.DoesNotContain("trial has ended", r.Message);
    }

    [Fact]
    public void Key_belongs_to_the_host_user_not_to_the_windows_profile()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _user = "SOMEONE-ELSE";
        Assert.False(New().HasKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("SchedulesExcel")]
    [InlineData("schedules excel")]
    [InlineData("schedules_excel")]
    [InlineData("-schedules")]
    [InlineData("schedules--excel")]
    public void Key_mode_needs_a_server_product_code(string code)   // M4
    {
        var o = Opts(); o.ProductCode = code;
        var ex = Assert.Throws<ArgumentException>(() => new KeyLicenseCheck(() => _user, _client, _store, _clock, o, Vectors.TestVerifier));
        Assert.Contains("ProductCode", ex.Message);
        Assert.Equal(0, _client.Calls);
    }

    [Theory]
    [InlineData("schedules-to-excel")]
    [InlineData("title-blocks-excel")]
    [InlineData("keynotes")]
    public void Server_slugs_are_accepted(string code) => Assert.True(KeyLicenseCheck.IsValidProductCode(code));

    [Fact]
    public void Pc_clock_fast_while_online_says_the_date_looks_wrong()   // M5 (Q6)
    {
        PastTrial();
        var serverNow = _clock.UtcNow;
        _clock.UtcNow = serverNow.AddDays(10);                     // PC 10 days fast
        using var k = Vectors.PrivateKey();
        _client.LeaseOverride = Vectors.Lease(k, Code, KeyHashes.User("USER123", Code), KeyHashes.Machine("PC1", "drafter"), LeasePayload.ToUnix(serverNow));
        var r = New().EnterKey(GoodKey);
        Assert.False(r.MayRun);
        Assert.Contains("date looks wrong", r.Message);
        Assert.DoesNotContain("could not reach", r.Message);
        Assert.Contains("date looks wrong", New().Check().Message);
    }

    [Fact]
    public void Clock_wound_back_offline_says_the_date_looks_wrong()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _client.Reachable = false;
        _clock.UtcNow = _clock.UtcNow.AddDays(6); New().Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(-3);
        Assert.Contains("date looks wrong", New().Check().Message);
    }

    [Fact]
    public void Clock_put_right_after_running_fast_recovers_at_the_next_good_check()
    {
        PastTrial();
        var real = _clock.UtcNow;
        _clock.UtcNow = real.AddDays(10);                          // fast: seen is written 10 days ahead
        _client.Reachable = false;
        New().EnterKey(GoodKey);
        _clock.UtcNow = real;                                      // put right
        _client.Reachable = true;
        Assert.Equal(LicenseState.Licensed, New().Check().State);
        _client.Reachable = false;
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State); // seen was reset by the good check
    }

    [Fact]
    public void Server_unreachable_after_trial_without_any_lease_names_the_server_and_support()
    {
        PastTrial(); _client.Reachable = false; New().EnterKey(GoodKey);
        var r = New().Check();
        Assert.Equal("We could not reach Brightstep's license server. Check your internet connection. If it works, write to contact@brightsteptech.com.", r.Message);
    }

    [Fact]
    public void Every_message_that_stops_the_user_names_support_and_has_no_dash()
    {
        var stops = new List<LicenseResult>();
        stops.Add(New().EnterKey("nope"));
        foreach (var st in new[] { "seats_full", "revoked", "expired", "unknown_key", "wrong_product" })
        { _client.Status = st; stops.Add(New().EnterKey(GoodKey)); }
        _client.Status = "ok";
        PastTrial();
        stops.Add(New().Check());                                  // trial over, no key
        _client.Reachable = false; New().EnterKey(GoodKey);
        stops.Add(New().Check());                                  // unreachable
        _client.Reachable = true; _client.Status = "maintenance";
        stops.Add(New().Check());                                  // bad answer
        foreach (var r in stops)
        {
            Assert.False(r.MayRun, r.Message);
            Assert.Contains("contact@brightsteptech.com", r.Message);
            Assert.DoesNotContain("\u2014", r.Message);
            Assert.DoesNotContain("\u2013", r.Message);
        }
    }

    [Theory]
    [InlineData("BRST\u00A07K3QX\u00A09ZM2P\u00A0DV4TR\u00A08HWCC")]   // NBSP
    [InlineData("BRST-7K3QX-9ZM2P\r\nDV4TR-8HWCC\r\n")]                 // line breaks
    [InlineData("BRST\u20117K3QX\u20119ZM2P\u2011DV4TR\u20118HWCC")]    // non-breaking hyphen
    [InlineData("BRST\u20137K3QX\u20149ZM2P\u2012DV4TR\u22128HWCC")]    // en dash, em dash, figure dash, minus
    [InlineData("\uFEFFBRST-7K3QX-9ZM2P-DV4TR-8HWCC\u200B")]              // BOM, zero-width space
    public void Pasted_key_with_unicode_spaces_and_dashes_normalises(string input) =>   // m1
        Assert.Equal("7K3QX9ZM2PDV4TR8HWCC", LicenseKey.Normalise(input));

    [Fact]
    public void Refused_stored_key_does_not_end_trial_days_left()   // m4
    {
        New().EnterKey(GoodKey);                                   // day 0, licensed
        _clock.UtcNow = _clock.UtcNow.AddDays(3);
        _client.Status = "revoked";
        var r = New().Check();
        Assert.Equal(LicenseState.Trial, r.State);
        Assert.True(r.MayRun);
        Assert.Equal(11, r.TrialDaysLeft);
        Assert.Contains("not accepted", r.Message);
        _clock.UtcNow = _clock.UtcNow.AddDays(12);
        Assert.Equal(LicenseState.Revoked, New().Check().State);
    }

    [Fact]
    public void Refused_new_key_keeps_the_saved_key_and_lease()
    {
        PastTrial(); var c = New(); c.EnterKey(GoodKey);
        _client.Status = "unknown_key";
        Assert.Equal(LicenseState.KeyNeeded, c.EnterKey(Vectors.Root.GetProperty("valid_keys")[2].GetProperty("input").GetString()).State);
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
        Assert.True(c.HasKey);
        Assert.True(c.Check().MayRun);
    }

    [Fact]
    public void Blocked_calls_the_server_at_most_once_a_minute()   // m5
    {
        PastTrial(); _client.Reachable = false; New().EnterKey(GoodKey);
        var c = New();
        var before = _client.Calls;
        for (int i = 0; i < 5; i++) { c.Check(); _clock.UtcNow = _clock.UtcNow.AddSeconds(10); }
        Assert.Equal(before + 1, _client.Calls);                   // 5 clicks in 50 s = 1 call
        _clock.UtcNow = _clock.UtcNow.AddSeconds(20);
        c.Check();
        Assert.Equal(before + 2, _client.Calls);
    }

    // ---- QA r2 fixes

    [Fact]
    public void Rate_limited_is_its_own_message_and_never_blames_the_internet()   // M7
    {
        PastTrial();
        _client.Busy = true;
        var e = New().EnterKey(GoodKey);
        Assert.Equal(LicenseState.KeyNeeded, e.State);
        Assert.Contains("Brightstep's license server is busy. Try again in a few minutes.", e.Message);
        Assert.NotNull(_store.Read("key-" + Code + ".dat"));       // saved: pasted once
        var r = New().Check();
        Assert.Equal("Brightstep's license server is busy. Try again in a few minutes.", r.Message);
        Assert.DoesNotContain("internet", r.Message);
        Assert.False(r.MayRun);
    }

    [Fact]
    public void Rate_limited_with_a_valid_lease_keeps_running()
    {
        PastTrial(); New().EnterKey(GoodKey);
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        _client.Busy = true;
        Assert.Equal(LicenseState.LicensedOffline, New().Check().State);
    }

    [Fact]
    public void Retry_after_is_honoured_by_check_and_enter_key()
    {
        PastTrial(); _client.Reachable = false; New().EnterKey(GoodKey);
        _client.Reachable = true; _client.Busy = true; _client.RetryAfter = TimeSpan.FromSeconds(300);
        var c = New();
        c.Check();
        var calls = _client.Calls;
        _client.Busy = false;
        _clock.UtcNow = _clock.UtcNow.AddSeconds(120);
        Assert.Contains("busy", c.Check().Message);                // 60 s passed, Retry-After not
        Assert.Contains("busy", c.EnterKey(GoodKey).Message);
        Assert.Equal(calls, _client.Calls);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(181);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(calls + 1, _client.Calls);
    }

    [Fact]
    public void Rate_limited_without_retry_after_waits_60_seconds()
    {
        PastTrial(); _client.Reachable = false; New().EnterKey(GoodKey);
        _client.Reachable = true; _client.Busy = true;
        var c = New(); c.Check();
        var calls = _client.Calls;
        _clock.UtcNow = _clock.UtcNow.AddSeconds(30); c.Check();
        Assert.Equal(calls, _client.Calls);
        _client.Busy = false;
        _clock.UtcNow = _clock.UtcNow.AddSeconds(31);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
    }

    [Theory]
    [InlineData("120", 120)]
    [InlineData(" 5 ", 5)]
    [InlineData("Thu, 17 Dec 2026 09:02:00 GMT", 120)]
    [InlineData("Thu, 17 Dec 2026 08:00:00 GMT", 0)]
    public void Parses_retry_after(string value, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds),
            KeyServerReply.ParseRetryAfter(value, new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    public void Unreadable_retry_after_is_null(string? value) =>
        Assert.Null(KeyServerReply.ParseRetryAfter(value, DateTime.UtcNow));

    /// <summary>One-shot loopback HTTP server: answers the first request with the given raw response.</summary>
    static (string url, Task done) OneShotServer(string rawResponse)
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        var done = Task.Run(async () =>
        {
            using var client = await l.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var buf = new byte[65536]; var got = new StringBuilder();
            while (true)
            {
                var n = await stream.ReadAsync(buf);
                if (n == 0) break;
                got.Append(Encoding.ASCII.GetString(buf, 0, n));
                var t = got.ToString(); var h = t.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (h >= 0)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(t, "Content-Length: *(\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!m.Success || t.Length - h - 4 >= int.Parse(m.Groups[1].Value)) break;
                }
            }
            var resp = Encoding.ASCII.GetBytes(rawResponse);
            await stream.WriteAsync(resp);
            l.Stop();
        });
        return ($"http://127.0.0.1:{port}/api/license", done);
    }

    [Fact]
    public void Http_client_maps_429_with_retry_after()
    {
        var (url, done) = OneShotServer("HTTP/1.1 429 Too Many Requests\r\nRetry-After: 120\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        var r = new HttpKeyClient(url).Activate(new KeyActivateRequest { Key = "K", Product = "p", UserHash = "u", MachineHash = "m", AddinVersion = "1" });
        done.Wait(5000);
        Assert.NotNull(r);
        Assert.Equal(KeyServerReply.RateLimited, r!.Status);
        Assert.Equal(TimeSpan.FromSeconds(120), r.RetryAfter);
    }

    [Fact]
    public void Http_client_reads_a_200_reply_and_treats_500_as_unreachable()
    {
        var body = "{\"status\":\"revoked\"}";
        var (url, done) = OneShotServer($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
        var r = new HttpKeyClient(url).Activate(new KeyActivateRequest { Key = "K" });
        done.Wait(5000);
        Assert.Equal("revoked", r!.Status);
        var (url2, done2) = OneShotServer("HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        Assert.Null(new HttpKeyClient(url2).Activate(new KeyActivateRequest { Key = "K" }));
        done2.Wait(5000);
    }

    [Fact]
    public void After_a_refusal_the_same_session_asks_again_after_60_seconds()   // m-c (N1)
    {
        PastTrial(); _client.Reachable = false; New().EnterKey(GoodKey);
        _client.Reachable = true; _client.Status = "seats_full";
        var c = New();
        Assert.Equal(LicenseState.SeatsFull, c.Check().State);
        _client.Status = "ok";                                     // admin freed a seat
        var calls = _client.Calls;
        _clock.UtcNow = _clock.UtcNow.AddSeconds(30);
        Assert.Equal(LicenseState.SeatsFull, c.Check().State);
        Assert.Equal(calls, _client.Calls);
        _clock.UtcNow = _clock.UtcNow.AddSeconds(31);
        Assert.Equal(LicenseState.Licensed, c.Check().State);      // no host restart needed
    }

    [Fact]
    public void One_wrong_unknown_key_answer_keeps_a_two_day_old_lease()   // m-c (N3)
    {
        PastTrial(); New().EnterKey(GoodKey);
        _clock.UtcNow = _clock.UtcNow.AddDays(2);
        _client.Status = "unknown_key";
        Assert.True(New().Check().MayRun);
        Assert.NotNull(_store.Read("lease-" + Code + ".dat"));
    }

    // ---- plumbing

    [Fact]
    public void Request_json_is_the_contract_shape()
    {
        var j = new KeyActivateRequest { Key = "K", Product = "p\"q", UserHash = "u", MachineHash = "m", AddinVersion = "1.0.0" }.ToJson();
        Assert.Equal("{\"key\":\"K\",\"product\":\"p\\\"q\",\"user_hash\":\"u\",\"machine_hash\":\"m\",\"addin_version\":\"1.0.0\"}", j);
        var d = JsonDocument.Parse(j).RootElement;
        Assert.Equal("p\"q", d.GetProperty("product").GetString());
    }

    [Theory]
    [InlineData("{\"status\":\"ok\",\"lease\":\"a.b\"}", "ok", "a.b")]
    [InlineData(" { \"status\" : \"revoked\" } ", "revoked", null)]
    [InlineData("{\"status\":\"expired\",\"lease\":null}", "expired", null)]
    public void Parses_server_reply(string body, string status, string? lease)
    {
        var r = KeyServerReply.Parse(body)!;
        Assert.Equal(status, r.Status);
        Assert.Equal(lease, r.Lease);
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("")]
    [InlineData("{\"lease\":\"x\"}")]
    [InlineData("{\"status\":\"ok\",\"x\":{\"a\":1}}")]
    [InlineData("{\"status\":\"ok\"} trailing")]
    public void Unreadable_reply_is_null(string body) => Assert.Null(KeyServerReply.Parse(body));

    [Fact]
    public void Http_client_unreachable_returns_null()
    {
        var c = new HttpKeyClient("http://127.0.0.1:9/api/license");
        Assert.Null(c.Activate(new KeyActivateRequest { Key = "K" }));
    }

    [Theory]
    [InlineData("http://brightsteptech.com/api/license")]
    [InlineData("ftp://x")]
    [InlineData("not a url")]
    public void Http_client_refuses_non_https(string url) =>
        Assert.Throws<ArgumentException>(() => new HttpKeyClient(url));

    [Fact]
    public void Default_endpoint_is_the_shared_https_constant()
    {
        Assert.Equal("https://brightsteptech.com/api/license", LicenseOptions.DefaultEndpoint);
        Assert.Equal(LicenseOptions.DefaultEndpoint, new LicenseOptions().Endpoint);
        _ = new HttpKeyClient();
    }

    [Fact]
    public void Default_mode_is_entitlement_so_existing_add_ins_are_unchanged()
    {
        var o = new LicenseOptions { Product = "P", SigningSalt = "s" };
        Assert.Equal(LicenseMode.Entitlement, o.Mode);
        Assert.IsType<EntitlementLicenseCheck>(LicenseChecks.Create(() => "u", o, _store, _clock));
        o.Mode = LicenseMode.Key;
        Assert.Throws<ArgumentException>(() => LicenseChecks.Create(() => "u", o, _store, _clock)); // no fallback to Product
        o.ProductCode = "p";
        Assert.IsType<KeyLicenseCheck>(LicenseChecks.Create(() => "u", o, _store, _clock));
    }

    [Fact]
    public void Entitlement_check_refuses_key_options()   // r4 M10 belt and braces
    {
        var o = Opts();                                            // Mode = Key
        var ex = Assert.Throws<ArgumentException>(() => new EntitlementLicenseCheck(() => _user, new FakeClient(), _store, _clock, o));
        Assert.Contains("LicenseChecks.Create", ex.Message);
        o.Mode = LicenseMode.Entitlement;
        Assert.Equal(LicenseState.Trial, new EntitlementLicenseCheck(() => _user, new FakeClient(), _store, _clock, o).Check().State);
        Assert.IsType<KeyLicenseCheck>(LicenseChecks.Create(() => _user, Opts(), _store, _clock)); // the Key path still builds
    }

    [Fact]
    public void New_states_never_run()
    {
        foreach (var s in new[] { LicenseState.KeyNeeded, LicenseState.SeatsFull, LicenseState.Revoked, LicenseState.Expired })
            Assert.False(new LicenseResult(s, 0, "").MayRun);
    }

    // ---- the server's own vector (license-server/test/vectors/server-lease-test-1.json, never edited here)

    /// <summary>Finds the server vector beside this repo's addins folder, or BS_SERVER_VECTOR. Null when absent
    /// (Windows CI payload has no license-server/). BS_REQUIRE_SERVER_VECTOR=1 turns "absent" into a failure.</summary>
    static JsonElement? ServerVector()
    {
        var path = Environment.GetEnvironmentVariable("BS_SERVER_VECTOR");
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); path == null && d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "license-server", "test", "vectors", "server-lease-test-1.json");
            if (File.Exists(p)) path = p;
        }
        if (path == null || !File.Exists(path))
        {
            Assert.True(Environment.GetEnvironmentVariable("BS_REQUIRE_SERVER_VECTOR") != "1", "server vector not found");
            return null;
        }
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
    }

    [Fact]
    public void Server_signed_lease_passes_the_contract_rules()
    {
        if (ServerVector() is not JsonElement v) return;
        Assert.Equal("test-1", v.GetProperty("kid").GetString());
        Assert.Equal(Vectors.PublicRaw, v.GetProperty("public_key_raw_b64").GetString()); // same shared test-1 pair
        var ctx = v.GetProperty("context");
        var product = ctx.GetProperty("product").GetString()!;
        var uh = KeyHashes.User(ctx.GetProperty("host_user_id").GetString()!, product);
        var mh = KeyHashes.Machine(ctx.GetProperty("machine_name").GetString()!, ctx.GetProperty("os_user").GetString()!);
        Assert.Equal(ctx.GetProperty("user_hash").GetString(), uh);
        Assert.Equal(ctx.GetProperty("machine_hash").GetString(), mh);

        var lease = v.GetProperty("lease").GetString()!;
        var p = Vectors.TestVerifier.Verify(lease);
        Assert.NotNull(p);
        var want = v.GetProperty("lease_payload");
        Assert.Equal(want.GetProperty("lid").GetString(), p!.Lid);
        Assert.Equal(want.GetProperty("plan").GetString(), p.Plan);
        Assert.Equal(want.GetProperty("iat").GetInt64(), p.Iat);
        Assert.Equal(want.GetProperty("exp").GetInt64(), p.Exp);
        Assert.Equal(p.Iat + 604800, p.Exp);
        foreach (var t in v.GetProperty("accept_at_unix").EnumerateArray())
            Assert.True(p.Accepts(product, uh, mh, DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()).UtcDateTime), $"accept {t}");
        foreach (var t in v.GetProperty("reject_at_unix").EnumerateArray())
            Assert.False(p.Accepts(product, uh, mh, DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()).UtcDateTime), $"reject {t}");
        var at = DateTimeOffset.FromUnixTimeSeconds(p.Iat).UtcDateTime;
        Assert.False(p.Accepts("other", uh, mh, at));
        Assert.False(p.Accepts(product, "x", mh, at));
        Assert.False(p.Accepts(product, uh, "x", at));
        Assert.Null(LeaseVerifier.Release.Verify(lease));                   // a release build never takes a test lease

        // The full client path takes the server's lease when the server hands it over.
        var clock = new FakeClock { UtcNow = at };
        var store = new MemStore();
        var o = new LicenseOptions { Mode = LicenseMode.Key, Product = "SchedulesExcel", ProductCode = product, SigningSalt = "t",
            MachineId = ctx.GetProperty("machine_name").GetString()!, OsUserName = ctx.GetProperty("os_user").GetString()! };
        var client = new FakeKeyClient(clock) { LeaseOverride = lease };
        var c = new KeyLicenseCheck(() => ctx.GetProperty("host_user_id").GetString(), client, store, clock, o, Vectors.TestVerifier);
        Assert.Equal(LicenseState.Licensed, c.EnterKey(GoodKey).State);
    }

    [Fact]
    public void Server_generated_keys_pass_the_client_check()
    {
        if (ServerVector() is not JsonElement v) return;
        var keys = v.GetProperty("generated_keys").EnumerateArray().ToList();
        Assert.NotEmpty(keys);
        foreach (var k in keys)
            Assert.Equal(k.GetProperty("normalised").GetString(), LicenseKey.Normalise(k.GetProperty("input").GetString()));
    }

    [Fact]
    public void Every_products_json_code_is_a_valid_product_code_and_its_buy_url_matches()
    {
        string? path = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); path == null && d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "addins", "_shared", "products.json");
            if (File.Exists(p)) path = p;
        }
        if (path == null)
        {
            Assert.True(Environment.GetEnvironmentVariable("BS_REQUIRE_SERVER_VECTOR") != "1", "addins/_shared/products.json not found");
            return;
        }
        var products = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("products").EnumerateArray().ToList();
        Assert.NotEmpty(products);
        foreach (var p in products)
        {
            var code = p.GetProperty("code").GetString()!;
            Assert.True(KeyLicenseCheck.IsValidProductCode(code), code);
            Assert.Equal($"https://brightsteptech.com/apps/{code}/buy/", p.GetProperty("buy_url").GetString());
        }
        Assert.Contains(products, p => p.GetProperty("code").GetString() == Code);
    }
}
