// QA r1 probes (2026-12-17). Not part of the product. Each test prints what it saw; asserts state the finding.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Brightstep.Licensing;
using Xunit;
using Xunit.Abstractions;

sealed class Clock : IClock { public DateTime UtcNow { get; set; } = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc); }
sealed class Store : IRecordStore
{
    public readonly Dictionary<string, string> D = new();
    public string? Read(string n) => D.TryGetValue(n, out var v) ? v : null;
    public void Write(string n, string c) => D[n] = c;
    public void Delete(string n) => D.Remove(n);
}
sealed class Server : IKeyClient
{
    static readonly JsonElement V = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "lease-test-1.json"))).RootElement;
    public static string Pub => V.GetProperty("public_key_raw_b64").GetString()!;
    public static string Key => V.GetProperty("valid_keys")[0].GetProperty("input").GetString()!;
    readonly IClock _c; readonly ECDsa _k = ECDsa.Create();
    public string Status = "ok"; public bool Up = true; public int Calls; public string? KnownProduct = "schedules-excel";
    public Server(IClock c) { _c = c; _k.ImportFromPem(V.GetProperty("private_key_pkcs8_pem").GetString()); }
    public KeyServerReply? Activate(KeyActivateRequest r)
    {
        Calls++;
        if (!Up) return null;
        if (KnownProduct != null && r.Product != KnownProduct) return new KeyServerReply("wrong_product", null);
        if (Status != "ok") return new KeyServerReply(Status, null);
        var iat = LeasePayload.ToUnix(_c.UtcNow);
        var p = Encoding.UTF8.GetBytes($"{{\"v\":1,\"kid\":\"test-1\",\"lid\":\"l\",\"product\":\"{r.Product}\",\"user_hash\":\"{r.UserHash}\",\"machine_hash\":\"{r.MachineHash}\",\"plan\":\"month\",\"iat\":{iat},\"exp\":{iat + 604800}}}");
        return new KeyServerReply("ok", Base64Url.Encode(p) + "." + Base64Url.Encode(_k.SignData(p, HashAlgorithmName.SHA256)));
    }
}

public class Probe
{
    readonly ITestOutputHelper _out; public Probe(ITestOutputHelper o) { _out = o; }
    readonly Clock _clock = new(); readonly Store _store = new();
    static LeaseVerifier TestV => new(new Dictionary<string, string> { { "test-1", Server.Pub } });
    LicenseOptions O(string machine = "PC1", string code = "schedules-excel") => new()
    { Mode = LicenseMode.Key, Product = "SchedulesToExcel", ProductCode = code, SigningSalt = "SchedulesToExcel-v1", MachineId = machine, OsUserName = "drafter" };
    KeyLicenseCheck New(Server s, LicenseOptions o) => new(() => "ADSKUSER1", s, _store, _clock, o, TestV);

    [Fact] public void Q1_nbsp_or_newline_in_pasted_key_is_rejected_by_client()
    {
        var k = LicenseKey.Format(LicenseKey.Normalise(Server.Key)!);
        foreach (var (name, v) in new[] { ("nbsp", k.Replace('-', '\u00a0')), ("crlf", k.Replace("-", "\r\n")), ("nbhyphen", k.Replace('-', '\u2011')), ("lower", k.ToLowerInvariant()), ("tab", k.Replace('-', '\t')) })
            _out.WriteLine($"Q1 {name}: client normalise = {(LicenseKey.Normalise(v) != null)}");
    }

    [Fact] public void Q2_non_persistent_vdi_new_machine_name_each_login_loses_the_key()
    {
        var s = new Server(_clock);
        var day1 = New(s, O("VDI-POOL-017"));
        day1.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        var r1 = day1.EnterKey(Server.Key); _out.WriteLine($"Q2 login1 enter key: {r1.State}");
        // Same roaming %AppData%, next login lands on another pooled VM name.
        var day2 = New(s, O("VDI-POOL-042")); _clock.UtcNow = _clock.UtcNow.AddHours(16);
        var r2 = day2.Check(); _out.WriteLine($"Q2 login2 (roamed AppData, new VM name): {r2.State} / HasKey={day2.HasKey} / \"{r2.Message}\"");
        Assert.False(day2.HasKey); // finding: the key record is bound to MachineId, so the buyer re-pastes the key
    }

    [Fact] public void Q3_product_code_left_empty_falls_back_to_Product_and_server_says_wrong_product()
    {
        var s = new Server(_clock);
        var c = New(s, O(code: "")); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        var r = c.EnterKey(Server.Key); _out.WriteLine($"Q3 ProductCode empty -> sent product 'SchedulesToExcel': {r.State} \"{r.Message}\"");
        Assert.NotEqual(LicenseState.Licensed, r.State);
    }

    [Fact] public void Q4_refund_during_trial_blocks_remaining_trial_days()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(2);
        c.EnterKey(Server.Key);
        s.Status = "revoked"; _clock.UtcNow = _clock.UtcNow.AddDays(1);
        var c2 = New(s, O()); var r = c2.Check();
        _out.WriteLine($"Q4 day 3 of 14, revoked: {r.State} MayRun={r.MayRun}");
    }

    [Fact] public void Q5_server_down_8_days_message_and_calls_per_click()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        c.EnterKey(Server.Key); s.Up = false;
        _clock.UtcNow = _clock.UtcNow.AddDays(8);
        var c2 = New(s, O()); s.Calls = 0;
        LicenseResult r = c2.Check(); c2.Check(); c2.Check();
        _out.WriteLine($"Q5 day 8 of outage: {r.State} \"{r.Message}\"; server calls for 3 clicks = {s.Calls}");
    }

    [Fact] public void Q6_wrong_pc_clock_online_message()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        // Server time is right; the PC clock is 10 days fast. Simulate: server signs with real time, client checks with fast clock.
        var fast = new Clock { UtcNow = _clock.UtcNow.AddDays(10) };
        var c2 = new KeyLicenseCheck(() => "ADSKUSER1", s, _store, fast, O(), TestV);
        var r = c2.EnterKey(Server.Key);
        _out.WriteLine($"Q6 PC clock 10 days fast, online: {r.State} \"{r.Message}\"");
    }

    [Fact] public void Q7_release_verifier_and_kid_confusion()
    {
        var s = new Server(_clock);
        var c = new KeyLicenseCheck(() => "ADSKUSER1", s, _store, _clock, O()); // Release verifier (placeholder prod-1)
        c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        var r = c.EnterKey(Server.Key);
        _out.WriteLine($"Q7 release verifier + test-1 lease: {r.State}; Release kids = [{string.Join(",", LeaseVerifier.Release.Kids)}]");
        // A test-1 key material registered under the prod-1 kid verifies a test-1-signed lease relabelled prod-1? (kid is inside the signed payload)
        var v = new LeaseVerifier(new Dictionary<string, string> { { "prod-1", Server.Pub } });
        _out.WriteLine($"Q7 if the test public key were embedded as prod-1, a lease the repo key signs with kid=test-1 verifies: {v.Verify(s.Activate(new KeyActivateRequest { Product = "schedules-excel", UserHash = "u", MachineHash = "m" })!.Lease) != null}");
    }
}

// ---- QA r2 probes (2026-12-17)
public class Probe2
{
    readonly ITestOutputHelper _out; public Probe2(ITestOutputHelper o) { _out = o; }
    readonly Clock _clock = new(); readonly Store _store = new();
    static LeaseVerifier TestV => new(new Dictionary<string, string> { { "test-1", Server.Pub } });
    LicenseOptions O(string machine = "PC1") => new()
    { Mode = LicenseMode.Key, Product = "SchedulesToExcel", ProductCode = "schedules-excel", SigningSalt = "SchedulesToExcel-v1", MachineId = machine, OsUserName = "drafter" };
    KeyLicenseCheck New(Server s, LicenseOptions o) => new(() => "ADSKUSER1", s, _store, _clock, o, TestV);

    [Fact] public void N1_seats_full_then_seat_freed_same_session()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        s.Status = "seats_full"; var r1 = c.EnterKey(Server.Key);
        _out.WriteLine($"N1 enter key, seats full: {r1.State} \"{r1.Message}\" HasKey={c.HasKey}");
        // A refused key is not saved: re-run with the key stored by an earlier good session
        s.Status = "ok"; var c0 = New(s, O()); c0.EnterKey(Server.Key);
        var c2 = New(s, O()); s.Status = "seats_full"; _clock.UtcNow = _clock.UtcNow.AddDays(8);
        var a = c2.Check(); s.Status = "ok"; var calls = s.Calls;
        for (int i = 0; i < 6; i++) { _clock.UtcNow = _clock.UtcNow.AddMinutes(5); a = c2.Check(); }
        _out.WriteLine($"N1 stored key, new session, seats_full; seat moved by support; 30 min of clicks: {a.State} MayRun={a.MayRun}, server calls in those 30 min={s.Calls - calls}");
    }

    [Fact] public void N2_rate_limited_429_looks_like_no_internet()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15);
        s.Up = false; // HttpKeyClient maps any non-200 (429 included) to null
        var r = c.EnterKey(Server.Key);
        _out.WriteLine($"N2 first activation hits 429: {r.State} \"{r.Message}\"");
    }

    [Fact] public void N3_transient_unknown_key_from_server_drops_a_good_lease_for_the_session()
    {
        var s = new Server(_clock);
        var c = New(s, O()); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15); c.EnterKey(Server.Key);
        _clock.UtcNow = _clock.UtcNow.AddDays(2);
        s.Status = "unknown_key"; var c2 = New(s, O()); var r = c2.Check();
        s.Status = "ok"; _clock.UtcNow = _clock.UtcNow.AddMinutes(10); var r2 = c2.Check();
        _out.WriteLine($"N3 2-day-old lease, server briefly answers unknown_key: {r.State}; 10 min later server fine: {r2.State} \"{r2.Message}\"; lease file kept={_store.D.ContainsKey("lease-schedules-excel.dat")}");
    }

    [Fact] public void N4_pooled_vdi_three_logins_three_vm_names()
    {
        var s = new Server(_clock);
        var c = New(s, O("VDI-01")); c.Check(); _clock.UtcNow = _clock.UtcNow.AddDays(15); c.EnterKey(Server.Key);
        foreach (var vm in new[] { "VDI-17", "VDI-42" })
        {
            _clock.UtcNow = _clock.UtcNow.AddHours(16);
            var r = New(s, O(vm)).Check();
            _out.WriteLine($"N4 login on {vm}: {r.State}");
        }
        s.Up = false; _clock.UtcNow = _clock.UtcNow.AddHours(16);
        var off = New(s, O("VDI-99")).Check();
        _out.WriteLine($"N4 login on VDI-99 with server unreachable: {off.State} \"{off.Message}\"");
    }
}
