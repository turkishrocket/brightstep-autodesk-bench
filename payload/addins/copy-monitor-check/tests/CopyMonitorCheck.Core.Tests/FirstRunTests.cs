using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Core.Tests;

/// <summary>QA pre-host r1 (22 Dec) blocker and majors, and the CEO rule that fixed them: a row is OK only through a stored pair
/// (link instance UniqueId + source UniqueId) from a remembered run whose source still exists. No stored pair = First run.</summary>
public class FirstRunTests
{
    static readonly Xform T0 = World.T(23.5, 1_234_567.0, 2_345_678.0, 12.0);
    static (World w, LinkDoc l) New() { var w = new World(); return (w, w.Link("Arch.rvt", T0)); }

    /// <summary>QA B1 / traps T1: a light row at 2 ft centres shifted 2 ft east. Old Core: 10 of 11 OK on the neighbour.</summary>
    [Fact]
    public void B1_fixture_row_shifted_by_its_spacing_is_never_OK_on_first_run()
    {
        var (w, l) = New();
        var src = Enumerable.Range(0, 11).Select(k => w.Src(l, Kind.Fixture, "Light Type A", Pose.Fixture(new Vec3(2 * k, 0, 9), 0), "Lighting Fixtures")).ToList();
        var copies = src.Select(s => w.CopyOf(l, s)).ToList();
        foreach (var s in src) s.Pose = Pose.Fixture(s.Pose!.Point + new Vec3(2, 0, 0), 0);
        var res = w.Run();
        Assert.DoesNotContain(res.Rows, r => r.Status == Status.Ok || r.Status == Status.Changed);
        Assert.Equal(10, res.Count(Status.FirstRun));
        Assert.All(res.Rows.Where(r => r.Status == Status.FirstRun), r => Assert.StartsWith("First run:", r.Reason));
    }

    /// <summary>T1b: with a stored run every copy keeps its own source and measures 2 ft.</summary>
    [Fact]
    public void B1_with_a_stored_run_all_rows_are_Changed_2_ft_on_their_own_source()
    {
        var (w, l) = New();
        var src = Enumerable.Range(0, 11).Select(k => w.Src(l, Kind.Fixture, "Light Type A", Pose.Fixture(new Vec3(2 * k, 0, 9), 0), "Lighting Fixtures")).ToList();
        foreach (var s in src) w.CopyOf(l, s);
        w.Remember();
        foreach (var s in src) s.Pose = Pose.Fixture(s.Pose!.Point + new Vec3(2, 0, 0), 0);
        var res = w.Run();
        for (int k = 0; k < 11; k++)
        {
            var r = res.Rows[k];
            Assert.Equal(Status.Changed, r.Status); Assert.Equal(src[k].UniqueId, r.SourceUid); Assert.Equal(PairedBy.LastRun, r.PairedBy);
            Assert.Equal(2.0, Math.Sqrt(r.East!.Value * r.East.Value + r.North!.Value * r.North.Value), 9);
        }
    }

    /// <summary>QA M1 / T2: level renamed L02 and moved 2 ft; a new "Level 2" sits at the old height. Old Core: OK on the wrong source.</summary>
    [Fact]
    public void M1_renamed_and_moved_level_with_a_new_one_in_its_place_is_not_OK()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        s.Name = "L02"; s.MoveInHost(l, new Vec3(0, 0, 2));
        w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.FirstRun, r.Status);
    }

    /// <summary>QA M2 / T3: "Level 2" renamed L02 and moved 2 ft, new "Level 2" 5 ft up. Old Core: Changed "5.000 ft higher" (wrong pair).</summary>
    [Fact]
    public void M2_name_pair_on_first_run_shows_same_name_distance_and_is_not_Changed()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        s.Name = "L02"; s.MoveInHost(l, new Vec3(0, 0, 2));
        w.Src(l, Kind.Level, "Level 2", Pose.Level(15));
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.FirstRun, r.Status);
        Assert.Equal("First run: same name, 5.000 ft apart (unconfirmed)", r.Reason);
    }

    /// <summary>QA M3 / T4 (levels): source deleted, a neighbour moved onto its spot. Old Core: Changed "Renamed ... 'Level 2' -> 'Level 3'".</summary>
    [Fact]
    public void M3_deleted_level_with_neighbour_on_its_spot_is_not_a_rename()
    {
        var (w, l) = New();
        var s2 = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        var s3 = w.Src(l, Kind.Level, "Level 3", Pose.Level(20));
        w.CopyOf(l, s2);
        l.Elements!.Remove(s2); s3.Pose = Pose.Level(10);
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.Check, r.Status);
        Assert.DoesNotContain("Renamed", r.Reason);
    }

    /// <summary>QA M3 / T5 (grids): the same with grids.</summary>
    [Fact]
    public void M3_deleted_grid_with_neighbour_on_its_spot_is_not_a_rename()
    {
        var (w, l) = New();
        var a = w.Src(l, Kind.Grid, "A", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 90, 0)));
        var b = w.Src(l, Kind.Grid, "B", Pose.Line(new Vec3(30, 0, 0), new Vec3(30, 90, 0)));
        w.CopyOf(l, a);
        l.Elements!.Remove(a); b.Pose = Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 90, 0));
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.Check, r.Status);
        Assert.DoesNotContain("Renamed", r.Reason);
    }

    /// <summary>CEO rule 2: with a stored run, source deleted = Changed "Source deleted in the link", even when a neighbour moved onto its spot.</summary>
    [Fact]
    public void Stored_run_source_deleted_with_neighbour_on_its_spot_is_Source_deleted()
    {
        var (w, l) = New();
        var s2 = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        var s3 = w.Src(l, Kind.Level, "Level 3", Pose.Level(20));
        w.CopyOf(l, s2);
        w.Remember();
        l.Elements!.Remove(s2); s3.Pose = Pose.Level(10);
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.Changed, r.Status); Assert.Equal(Reasons.SourceDeleted, r.Reason); Assert.False(r.HasNumbers);
    }

    [Fact]
    public void Unconfirmed_first_run_is_not_stored_and_stays_first_run()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        var rec = w.Remember(confirm: false);
        Assert.Equal("", Assert.Single(rec.Rows).SourceUid);
        Assert.Equal(Status.FirstRun, Assert.Single(w.Run().Rows).Status);
        w.Remember(confirm: true);
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal(Status.Ok, r.Status); Assert.Equal(PairedBy.LastRun, r.PairedBy);
    }

    [Fact]
    public void Confirm_picks_only_the_picked_rows_or_all_when_none_picked()
    {
        var (w, l) = New();
        var c1 = w.CopyOf(l, w.Src(l, Kind.Level, "L1", Pose.Level(10)));
        var c2 = w.CopyOf(l, w.Src(l, Kind.Level, "L2", Pose.Level(20)));
        var res = w.Run();
        Assert.Equal(1, Checker.Confirm(res, new List<string> { c1.UniqueId }));
        Assert.True(res.Rows[0].Confirmed); Assert.False(res.Rows[1].Confirmed);
        Assert.Equal("First run, confirmed", Report.StatusWord(res.Rows[0]));
        Assert.Equal(1, Checker.Confirm(res, new List<string>()));
        Assert.True(res.Rows[1].Confirmed);
        Assert.Equal(c2.UniqueId, res.Rows[1].HostUid);
    }

    [Fact]
    public void Summary_line_names_the_first_run_rows()
    {
        var (w, l) = New();
        w.CopyOf(l, w.Src(l, Kind.Level, "L1", Pose.Level(10)));
        w.CopyOf(l, w.Src(l, Kind.Level, "L2", Pose.Level(20)));
        var res = w.Run();
        Assert.Equal("2 rows are on their first run: they become OK or Changed from the next run once confirmed (Confirm first run).", Report.FirstRunLine(res));
        Assert.Contains("0 OK, 0 Changed, 0 Check, 2 First run of 2", Report.CountsLine(res));
    }

    /// <summary>m5: a lost monitor is reported once, not stored again.</summary>
    [Fact]
    public void Lost_monitor_is_not_stored_again()
    {
        var (w, l) = New();
        var c = w.CopyOf(l, w.Src(l, Kind.Level, "L1", Pose.Level(10)));
        w.Remember();
        c.MonitorsLink = false; w.In.StillHere[c.UniqueId] = "L1";
        var res = w.Run();
        Assert.Equal(Reasons.NoLongerMonitored, Assert.Single(res.Rows).Reason);
        var rec = w.Remember();
        Assert.Empty(rec.Rows);
    }

    /// <summary>m1: turn only = "Source turned ...", never "Source moved turned".</summary>
    [Fact]
    public void Turn_only_fixture_text()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Fixture, "Light", Pose.Fixture(new Vec3(0, 0, 9), 0), "Lighting Fixtures");
        w.CopyOf(l, s); w.Remember();
        s.Pose = Pose.Fixture(s.Pose!.Point, 5 * Math.PI / 180);
        var r = Assert.Single(w.Run().Rows);
        Assert.Equal("Source turned 5.000\u00B0 counter-clockwise", r.Reason);
    }

    /// <summary>m6: the shared source of a one-to-one Check pair is watched, so it is not listed as Not copied.</summary>
    [Fact]
    public void One_to_one_source_is_not_listed_as_not_copied()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "L1", Pose.Level(10));
        w.CopyOf(l, s); w.CopyOf(l, s);
        var res = w.Run();
        Assert.All(res.Rows, r => Assert.Equal(Reasons.OneToOne, r.Reason));
        Assert.Empty(res.NotCopied);
    }
}
