using Brightstep.Licensing;
using Xunit;

namespace Brightstep.Licensing.Tests;

sealed class FakeClient : IEntitlementClient
{
    public bool? Answer;
    public int Calls;
    public bool? IsEntitled(string userId, string appId) { Calls++; return Answer; }
}

sealed class FakeClock : IClock { public DateTime UtcNow { get; set; } = new(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc); }

sealed class MemStore : IRecordStore
{
    public readonly Dictionary<string, string> Files = new();
    public string? Read(string name) => Files.TryGetValue(name, out var v) ? v : null;
    public void Write(string name, string content) => Files[name] = content;
    public void Delete(string name) => Files.Remove(name);
}

public class LicenseTests
{
    readonly FakeClient _client = new();
    readonly FakeClock _clock = new();
    readonly MemStore _store = new();
    string? _user = "USER123";

    EntitlementLicenseCheck New(string machine = "PC1") => new(() => _user, _client, _store, _clock,
        new LicenseOptions { AppId = "1234567890", Product = "RoomFinishes", SigningSalt = "test", MachineId = machine });

    [Fact]
    public void Trial_started_before_the_app_id_was_set_carries_over_to_the_listed_build()
    {
        // search-sites B79 minor 7: the EULA says 14 days from first use. A trial started on a build with no app id
        // (pre-listing) must keep its start date when the listed build (app id set) runs, not read as edited/expired.
        _client.Answer = null;
        var pre = new EntitlementLicenseCheck(() => _user, _client, _store, _clock,
            new LicenseOptions { AppId = "", Product = "RoomFinishes", SigningSalt = "test", MachineId = "PC1" });
        Assert.Equal(LicenseState.Trial, pre.Check().State);
        _clock.UtcNow = _clock.UtcNow.AddDays(3);
        _client.Answer = false; // listed build: Autodesk says not entitled yet
        var r = New().Check();
        Assert.Equal(LicenseState.Trial, r.State);
        Assert.Equal(11, r.TrialDaysLeft);
    }

    [Fact]
    public void Online_yes_is_licensed_and_cached_for_the_session()
    {
        _client.Answer = true;
        var c = New();
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(LicenseState.Licensed, c.Check().State);
        Assert.Equal(1, _client.Calls);
    }

    [Fact]
    public void Offline_within_grace_after_a_yes_is_licensed_offline()
    {
        _client.Answer = true; New().Check();
        _client.Answer = null; _clock.UtcNow = _clock.UtcNow.AddDays(6);
        var r = New().Check();
        Assert.Equal(LicenseState.LicensedOffline, r.State);
        Assert.True(r.MayRun);
    }

    [Fact]
    public void Offline_after_grace_falls_back_to_trial_clock()
    {
        _client.Answer = true; New().Check();
        _client.Answer = null; _clock.UtcNow = _clock.UtcNow.AddDays(8);
        var r = New().Check();
        Assert.Equal(LicenseState.Trial, r.State); // first trial use starts now
    }

    [Fact]
    public void Not_bought_starts_a_14_day_trial_then_expires()
    {
        _client.Answer = false;
        var r = New().Check();
        Assert.Equal(LicenseState.Trial, r.State);
        Assert.Equal(14, r.TrialDaysLeft);
        _clock.UtcNow = _clock.UtcNow.AddDays(13.5);
        Assert.Equal(1, New().Check().TrialDaysLeft);
        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        var e = New().Check();
        Assert.Equal(LicenseState.TrialExpired, e.State);
        Assert.False(e.MayRun);
    }

    [Fact]
    public void Trial_works_offline_too()
    {
        _client.Answer = null;
        Assert.Equal(LicenseState.Trial, New().Check().State);
    }

    [Fact]
    public void Refund_or_cancel_removes_the_cached_licence()
    {
        _client.Answer = true; New().Check();
        _client.Answer = false; New().Check();
        _client.Answer = null;
        Assert.Equal(LicenseState.Trial, New().Check().State);
    }

    [Fact]
    public void Edited_licence_file_is_ignored()
    {
        _client.Answer = true; New().Check();
        var name = _store.Files.Keys.Single(k => k.StartsWith("license-"));
        _store.Files[name] = _store.Files[name].Replace("2026-12-16", "2027-12-16");
        _client.Answer = null; _clock.UtcNow = _clock.UtcNow.AddDays(30);
        Assert.NotEqual(LicenseState.LicensedOffline, New().Check().State);
    }

    [Fact]
    public void Edited_trial_file_ends_the_trial()
    {
        _client.Answer = false; New().Check();
        var name = _store.Files.Keys.Single(k => k.StartsWith("trial-"));
        _store.Files[name] = _store.Files[name].Replace("2026-12-16", "2027-12-16");
        Assert.Equal(LicenseState.TrialExpired, New().Check().State);
    }

    [Fact]
    public void Files_copied_to_another_machine_do_not_validate()
    {
        _client.Answer = true; New("PC1").Check();
        _client.Answer = null; _clock.UtcNow = _clock.UtcNow.AddDays(1);
        Assert.NotEqual(LicenseState.LicensedOffline, New("PC2").Check().State);
    }

    [Fact]
    public void Clock_set_back_during_trial_expires_it()
    {
        _client.Answer = false; New().Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(5); New().Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(-4);
        Assert.Equal(LicenseState.TrialExpired, New().Check().State);
    }

    [Fact]
    public void Clock_set_back_does_not_extend_offline_grace()
    {
        _client.Answer = true; New().Check();
        _client.Answer = null; _clock.UtcNow = _clock.UtcNow.AddDays(5); New().Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(-3);
        Assert.NotEqual(LicenseState.LicensedOffline, New().Check().State);
    }

    [Fact]
    public void Another_user_on_the_same_machine_gets_their_own_trial()
    {
        _client.Answer = false; New().Check();
        _clock.UtcNow = _clock.UtcNow.AddDays(20);
        Assert.Equal(LicenseState.TrialExpired, New().Check().State);
        _user = "OTHER";
        Assert.Equal(LicenseState.Trial, New().Check().State);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Not_signed_in_cannot_run(string? user)
    {
        _user = user;
        var r = New().Check();
        Assert.Equal(LicenseState.NotSignedIn, r.State);
        Assert.False(r.MayRun);
        Assert.Equal(0, _client.Calls);
    }

    [Theory]
    [InlineData(null, "in Revit,")]
    [InlineData("AutoCAD", "in AutoCAD,")]
    public void Sign_in_message_names_the_host(string? host, string expected)
    {
        _user = null;
        var o = new LicenseOptions { AppId = "1", Product = "P", SigningSalt = "s" };
        if (host != null) o.HostName = host;
        var r = new EntitlementLicenseCheck(() => _user, _client, _store, _clock, o).Check();
        Assert.Contains(expected, r.Message);
    }

    [Theory]
    [InlineData("{\"UserId\":\"X\",\"AppId\":\"1\",\"IsValid\":true,\"Message\":\"Ok\"}", true)]
    [InlineData("{\"IsValid\" : false}", false)]
    [InlineData("{\"isvalid\":TRUE}", true)]
    [InlineData("<html>error</html>", null)]
    [InlineData("", null)]
    public void Parses_entitlement_reply(string body, bool? expected) =>
        Assert.Equal(expected, AutodeskEntitlementClient.ParseIsValid(body));

    [Fact]
    public void Unreachable_endpoint_returns_null_quickly()
    {
        // Port 9 on localhost: connection refused, no outside network used.
        var c = new AutodeskEntitlementClient("http://127.0.0.1:9/webservices/checkentitlement");
        Assert.Null(c.IsEntitled("u", "a"));
    }

    [Fact]
    public void File_store_round_trips_and_survives_missing_dir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bs-lic-" + Guid.NewGuid().ToString("N"));
        var s = new FileRecordStore(dir);
        Assert.Null(s.Read("x"));
        s.Write("x", "a=1");
        s.Write("x", "a=2");
        Assert.Equal("a=2", s.Read("x"));
        s.Delete("x");
        Assert.Null(s.Read("x"));
        Directory.Delete(dir, true);
    }
}
