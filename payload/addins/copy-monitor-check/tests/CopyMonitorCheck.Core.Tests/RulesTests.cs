using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Core.Tests;

public class RulesTests
{
    const double Tol = Tolerances.DefaultDistanceFt;
    static readonly Xform T0 = World.T(23.5, 1_234_567.0, 2_345_678.0, 12.0);

    static (World w, LinkDoc l) New() { var w = new World(); return (w, w.Link("Arch.rvt", T0)); }
    static Row Only(CheckResult r) => Assert.Single(r.Rows);

    [Fact]
    public void Level_in_step_is_OK_by_exact_match()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        var f = Only(w.Run());
        Assert.Equal(Status.FirstRun, f.Status); Assert.Equal(PairedBy.Exact, f.PairedBy); Assert.Equal(s.UniqueId, f.SourceUid);
        Assert.Equal("First run: lines up with Level 2 (unconfirmed)", f.Reason);
        w.Remember();
        var r = Only(w.Run());
        Assert.Equal(Status.Ok, r.Status); Assert.Equal(PairedBy.LastRun, r.PairedBy); Assert.Equal(s.UniqueId, r.SourceUid);
        Assert.Equal("In step with Level 2 in Arch.rvt", r.Reason);
        Assert.Equal(0, r.Up!.Value, 9);
    }

    [Fact]
    public void Level_moved_up_half_a_foot_is_Changed_with_the_spec_text()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s); w.Remember();
        s.MoveInHost(l, new Vec3(0, 0, 0.5));
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status); Assert.Equal(PairedBy.LastRun, r.PairedBy);
        Assert.Equal(0.5, r.Up!.Value, 9);
        Assert.Equal("Source level is 0.500 ft higher in the link", r.Reason);
        Assert.Null(r.East); Assert.Null(r.TurnDeg);
    }

    [Fact]
    public void Level_uses_the_link_transform_Z()
    {
        var w = new World(); var l = w.Link("A.rvt", World.T(0, 0, 0, 3.0));
        var s = w.Src(l, Kind.Level, "L1", Pose.Level(10));
        var c = w.CopyOf(l, s);
        Assert.Equal(13.0, c.Pose!.Elev, 12);
    }

    [Fact]
    public void Grid_moved_east_and_turned_gives_offset_and_angle()
    {
        var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
        var s = w.Src(l, Kind.Grid, "C", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 100, 0)));
        s.TurnGrid(-0.2);
        w.CopyOf(l, s); w.Remember();
        // the architect squared the grid up to north-south and moved it east: offset is measured perpendicular to the source line
        s.Pose = Pose.Line(new Vec3(0.333, 0, 0), new Vec3(0.333, 100, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status);
        Assert.Equal(0.333, r.East!.Value, 9); Assert.Equal(0, r.North!.Value, 9); Assert.Equal(0.2, r.TurnDeg!.Value, 9);
        Assert.Equal("Source grid is 0.333 ft east and turned 0.200\u00B0 counter-clockwise", r.Reason);
    }

    [Fact]
    public void Reversed_grid_is_the_same_grid()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Grid, "4", Pose.Line(new Vec3(5, 0, 0), new Vec3(5, 80, 0)));
        w.CopyOf(l, s); w.Remember();
        s.Pose = Pose.Line(new Vec3(5, 80, 0), new Vec3(5, 0, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Ok, r.Status); Assert.Equal(0, r.TurnDeg!.Value, 9); Assert.Equal("", r.Note);
    }

    [Fact]
    public void Grid_ends_only_is_OK_with_a_note()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Grid, "4", Pose.Line(new Vec3(5, 0, 0), new Vec3(5, 80, 0)));
        w.CopyOf(l, s); w.Remember();
        s.Pose = Pose.Line(new Vec3(5, -10, 0), new Vec3(5, 80, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Ok, r.Status); Assert.Equal("Ends differ (extents only)", r.Note);
    }

    [Fact]
    public void Arc_grid_centre_and_radius()
    {
        var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
        var s = w.Src(l, Kind.Grid, "R1", Pose.ArcGrid(new Vec3(0, 0, 0), 50, new Vec3(50, 0, 0), new Vec3(0, 50, 0)));
        w.CopyOf(l, s); w.Remember();
        s.Pose = Pose.ArcGrid(new Vec3(0, 0.25, 0), 50.1, new Vec3(50.1, 0.25, 0), new Vec3(0, 50.35, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status);
        Assert.Equal(0.25, r.North!.Value, 9); Assert.Equal(0.1, r.RadiusChange!.Value, 9); Assert.Null(r.TurnDeg);
        Assert.Equal("Source grid center moved 0.250 ft north, radius 0.100 ft larger", r.Reason);
    }

    [Fact]
    public void Line_to_arc_is_Check()
    {
        var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
        var s = w.Src(l, Kind.Grid, "R1", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 50, 0)));
        w.CopyOf(l, s);
        s.Pose = Pose.ArcGrid(new Vec3(0, 0, 0), 50, new Vec3(50, 0, 0), new Vec3(0, 50, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Check, r.Status); Assert.Equal(Reasons.Shape, r.Reason); Assert.False(r.HasNumbers);
    }

    [Fact]
    public void Fixture_moved_north_up_and_turned()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Fixture, "Downlight", Pose.Fixture(new Vec3(10, 10, 9), 0), "Lighting Fixtures");
        w.CopyOf(l, s);
        w.Remember();
        s.MoveInHost(l, new Vec3(0, 0.25, 0.1), 90);
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status); Assert.Equal(PairedBy.LastRun, r.PairedBy);
        Assert.Equal(0.25, r.North!.Value, 9); Assert.Equal(0.1, r.Up!.Value, 9); Assert.Equal(90, r.TurnDeg!.Value, 9);
        Assert.Equal("Source moved 0.250 ft north, 0.100 ft up, turned 90.000\u00B0 counter-clockwise", r.Reason);
    }

    [Fact]
    public void Fixture_moved_before_any_remembered_run_is_Check()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Fixture, "Downlight", Pose.Fixture(new Vec3(10, 10, 9), 0), "Lighting Fixtures");
        w.CopyOf(l, s);
        s.MoveInHost(l, new Vec3(1, 0, 0));
        var r = Only(w.Run());
        Assert.Equal(Status.Check, r.Status); Assert.Equal(Reasons.FixtureNotMatched, r.Reason); Assert.False(r.HasNumbers);
    }

    [Fact]
    public void Fixture_of_another_category_is_never_a_candidate()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Fixture, "A", Pose.Fixture(new Vec3(10, 10, 9), 0), "Lighting Fixtures");
        w.CopyOf(l, s);
        s.Category = "Air Terminals";
        Assert.Equal(Status.Check, Only(w.Run()).Status);
    }

    [Fact]
    public void Rename_only_is_Changed()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s); w.Remember();
        s.Name = "L02";
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status); Assert.Equal("Renamed in the link: 'Level 2' -> 'L02'", r.Reason);
    }

    [Fact]
    public void Name_compare_is_exact_case_and_spaces()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Grid, "A", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 9, 0)));
        w.CopyOf(l, s); w.Remember();
        s.Name = "a ";
        Assert.Equal(Status.Changed, Only(w.Run()).Status);
    }

    [Fact]
    public void Trap_renamed_and_moved_level_is_Check()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.Src(l, Kind.Level, "Level 3", Pose.Level(20));
        w.CopyOf(l, s);
        s.Name = "L02"; s.MoveInHost(l, new Vec3(0, 0, 1));
        var r = w.Run().Rows[0];
        Assert.Equal(Status.Check, r.Status); Assert.StartsWith("Can't tell which element in Arch.rvt", r.Reason);
        Assert.Contains("L02", r.Details); Assert.False(r.HasNumbers);
    }

    [Fact]
    public void Trap_two_link_levels_at_one_elevation_is_Check()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        w.Src(l, Kind.Level, "Level 2 dup", Pose.Level(10));
        var r = Only(w.Run());
        Assert.Equal(Status.Check, r.Status); Assert.Equal(Reasons.Several, r.Reason);
    }

    [Fact]
    public void Second_candidate_within_ten_tolerances_blocks_the_exact_match()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        w.Src(l, Kind.Level, "Level 2b", Pose.Level(10 + 9.5 * Tol));
        Assert.Equal(Reasons.Several, Only(w.Run()).Reason);
    }

    [Fact]
    public void Name_pair_is_vetoed_when_another_link_level_sits_near_the_copy()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s);
        s.MoveInHost(l, new Vec3(0, 0, 2));                       // the named one moved 2 ft
        w.Src(l, Kind.Level, "Mezzanine", Pose.Level(10 + 5 * Tol)); // another sits 5 mm from the copy (inside the 10x band)
        var r = Only(w.Run());
        Assert.Equal(Status.Check, r.Status); Assert.Equal("A different link level sits exactly here: renamed or moved?", r.Reason);
    }

    [Fact]
    public void Trap_rename_and_reuse_is_Check_without_a_stored_pair_and_right_with_one()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        var c = w.CopyOf(l, s);
        var before = new World();
        // no stored pair: "Level 2" renamed "L02" in place, a new "Level 2" added elsewhere
        s.Name = "L02";
        var newer = w.Src(l, Kind.Level, "Level 2", Pose.Level(14));
        var r = Only(w.Run());
        Assert.Equal(Status.Check, r.Status); Assert.Equal("A different link level sits exactly here: renamed or moved?", r.Reason);
        // stored pair: pairs the true source
        l.Elements!.Remove(newer); s.Name = "Level 2";
        w.Remember();
        s.Name = "L02"; l.Elements.Add(newer);
        r = Only(w.Run());
        Assert.Equal(s.UniqueId, r.SourceUid); Assert.Equal(Status.Changed, r.Status);
    }

    [Fact]
    public void Trap_grids_shifted_by_one_spacing_never_pair_to_the_neighbour()
    {
        var (w, l) = New();
        var g = new List<Elem>();
        for (int k = 0; k < 4; k++) g.Add(w.Src(l, Kind.Grid, (k + 1).ToString(), Pose.Line(new Vec3(30 * k, 0, 0), new Vec3(30 * k, 90, 0))));
        var copies = g.Select(s => w.CopyOf(l, s)).ToList();
        // shift the whole row by one spacing in link X (each grid now sits on its neighbour's old place)
        foreach (var s in g) s.Pose = Pose.Line(s.Pose!.A + new Vec3(30, 0, 0), s.Pose.B + new Vec3(30, 0, 0));
        var res = w.Run();
        foreach (var r in res.Rows) Assert.True(r.Status == Status.Check || r.SourceUid == g[copies.FindIndex(c => c.UniqueId == r.HostUid)].UniqueId, r.HostName + " paired wrong: " + r.Reason);
        Assert.Equal(Status.Check, res.Rows[1].Status);
        // with a stored pair every copy pairs its own source and measures 30 ft
        foreach (var s in g) s.Pose = Pose.Line(s.Pose!.A - new Vec3(30, 0, 0), s.Pose.B - new Vec3(30, 0, 0));
        w.Remember();
        foreach (var s in g) s.Pose = Pose.Line(s.Pose!.A + new Vec3(30, 0, 0), s.Pose.B + new Vec3(30, 0, 0));
        res = w.Run();
        for (int k = 0; k < 4; k++)
        {
            Assert.Equal(g[k].UniqueId, res.Rows[k].SourceUid);
            Assert.Equal(30.0, Math.Sqrt(res.Rows[k].East!.Value * res.Rows[k].East!.Value + res.Rows[k].North!.Value * res.Rows[k].North!.Value), 6);
        }
    }

    [Fact]
    public void Trap_dense_fixture_row_pairs_exactly_when_unmoved()
    {
        var (w, l) = New();
        var src = Enumerable.Range(0, 30).Select(k => w.Src(l, Kind.Fixture, "Light", Pose.Fixture(new Vec3(2 * k, 0, 9), 0), "Lighting Fixtures")).ToList();
        foreach (var s in src) w.CopyOf(l, s);
        var res = w.Run();
        Assert.All(res.Rows, r => Assert.Equal(Status.FirstRun, r.Status));
        for (int k = 0; k < 30; k++) Assert.Equal(src[k].UniqueId, res.Rows[k].SourceUid);
        w.Remember();
        Assert.All(w.Run().Rows, r => Assert.Equal(Status.Ok, r.Status));
    }

    [Fact]
    public void Source_deleted_is_Changed_with_stored_pair_and_Check_without()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Grid, "C", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 50, 0)));
        w.Src(l, Kind.Grid, "D", Pose.Line(new Vec3(20, 0, 0), new Vec3(20, 50, 0)));
        w.CopyOf(l, s);
        l.Elements!.Remove(s);
        Assert.Equal(Status.Check, Only(w.Run()).Status);
        l.Elements.Insert(0, s);
        w.Remember();
        l.Elements.Remove(s);
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status); Assert.Equal(Reasons.SourceDeleted, r.Reason); Assert.False(r.HasNumbers);
    }

    [Fact]
    public void One_to_one_two_copies_on_one_source_are_both_Check()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        w.CopyOf(l, s); w.CopyOf(l, s);
        var res = w.Run();
        Assert.All(res.Rows, r => { Assert.Equal(Status.Check, r.Status); Assert.Equal(Reasons.OneToOne, r.Reason); });
    }

    [Theory]
    [InlineData("two")]
    [InlineData("none")]
    [InlineData("notlink")]
    [InlineData("unloaded")]
    [InlineData("nested")]
    [InlineData("mirrored")]
    [InlineData("unread")]
    [InlineData("other")]
    [InlineData("multi")]
    [InlineData("hostgone")]
    [InlineData("geometry")]
    [InlineData("both")]
    public void Step1_and_element_checks_are_never_OK(string what)
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Level, "Level 2", Pose.Level(10));
        var c = w.CopyOf(l, s);
        var l2 = w.Link("Str.rvt", T0); w.Src(l2, Kind.Level, "Level 2", Pose.Level(10));
        switch (what)
        {
            case "two": c.LinkIds.Add(l2.Id); break;
            case "none": c.LinkIds.Clear(); break;
            case "notlink": c.LinkIds[0] = 42; break;
            case "unloaded": l.Loaded = false; break;
            case "nested": l.Nested = true; break;
            case "mirrored": l.Total = new Xform(T0.Origin, T0.BasisX * -1, T0.BasisY, T0.BasisZ); break;
            case "unread": l.Elements = null; break;
            case "other": c.Kind = Kind.Other; break;
            case "multi": c.MultiSegment = true; break;
            case "hostgone": c.HostGone = true; break;
            case "geometry": c.Pose = null; break;
            case "both": c.MonitorsLocal = true; c.LocalIds.Add(1); break;
        }
        var r = w.Run().Rows[0];
        Assert.Equal(Status.Check, r.Status);
        Assert.Contains(r.Reason, Reasons.AllCheck.Select(x => x.Replace("{0}", "2")).Concat(Reasons.AllCheck));
        Assert.False(r.HasNumbers); Assert.Equal("", r.SourceUid);
    }

    [Fact]
    public void Unloaded_link_keeps_the_stored_pair_for_the_next_run()
    {
        var (w, l) = New();
        var s = w.Src(l, Kind.Fixture, "F", Pose.Fixture(new Vec3(1, 2, 3), 0), "Lighting Fixtures");
        w.CopyOf(l, s);
        w.Remember();
        l.Loaded = false;
        var rec = w.Remember();
        Assert.Equal(s.UniqueId, rec.Rows[0].SourceUid);
        l.Loaded = true; s.MoveInHost(l, new Vec3(1, 0, 0));
        var r = Only(w.Run());
        Assert.Equal(PairedBy.LastRun, r.PairedBy); Assert.Equal(1.0, r.East!.Value, 9);
    }

    [Fact]
    public void Local_monitor_pairs_by_its_local_id()
    {
        var w = new World();
        var target = new Elem { UniqueId = "loc-1", Id = 77, Name = "Ref Level", Kind = Kind.Level, Pose = Pose.Level(10.5) };
        w.In.Local[77] = target;
        w.In.Copies.Add(new HostCopy { UniqueId = "h1", Id = 5, Name = "Level 1", Kind = Kind.Level, Pose = Pose.Level(10), MonitorsLocal = true, LocalIds = { 77 } });
        var r = Only(w.Run());
        Assert.Equal(Status.Changed, r.Status); Assert.Equal(0.5, r.Up!.Value, 9); Assert.True(r.Local); Assert.Equal("", r.OldName);
        w.In.Copies[0].LocalIds.Add(78);
        Assert.Equal(Status.Check, Only(w.Run()).Status);
    }

    [Fact]
    public void Row_count_equals_monitoring_elements_and_not_copied_counts()
    {
        var (w, l) = New();
        var lv = Enumerable.Range(0, 6).Select(k => w.Src(l, Kind.Level, "L" + k, Pose.Level(12 * k))).ToList();
        var gr = Enumerable.Range(0, 5).Select(k => w.Src(l, Kind.Grid, "G" + k, Pose.Line(new Vec3(25 * k, 0, 0), new Vec3(25 * k, 60, 0)))).ToList();
        foreach (var s in lv.Take(4)) w.CopyOf(l, s);
        foreach (var s in gr.Take(3)) w.CopyOf(l, s);
        var other = new World(); // another link not monitored by anything: never listed as not copied
        var l2 = w.Link("Unwatched.rvt", T0); w.Src(l2, Kind.Level, "X", Pose.Level(1));
        var res = w.Run();
        Assert.Equal(7, res.Rows.Count);
        int paired = res.Rows.Count(r => r.Status != Status.Check && r.SourceUid.Length > 0);
        Assert.Equal(11 - paired, res.NotCopied.Count);
        Assert.DoesNotContain(res.NotCopied, n => n.LinkFile == "Unwatched.rvt");
        Assert.Equal(1, res.LinksRead);
    }

    [Theory]
    [InlineData("level")]
    [InlineData("gridE")]
    [InlineData("gridTurn")]
    [InlineData("fixPlan")]
    [InlineData("fixUp")]
    [InlineData("fixTurn")]
    [InlineData("arcR")]
    public void Tolerance_edges(string what)
    {
        foreach (var (eps, expect) in new[] { (-1e-9, Status.Ok), (1e-9, Status.Changed) })
        {
            var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
            Elem s = what switch
            {
                "level" => w.Src(l, Kind.Level, "L", Pose.Level(10)),
                "arcR" => w.Src(l, Kind.Grid, "R", Pose.ArcGrid(new Vec3(0, 0, 0), 40, new Vec3(40, 0, 0), new Vec3(0, 40, 0))),
                var g when g.StartsWith("grid") => w.Src(l, Kind.Grid, "G", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 50, 0))),
                _ => w.Src(l, Kind.Fixture, "F", Pose.Fixture(new Vec3(3, 4, 5), 0), "Cat"),
            };
            w.CopyOf(l, s);
            w.Remember();
            double d = Tol + eps, a = Tolerances.DefaultAngleDeg + eps;
            switch (what)
            {
                case "level": s.Pose = Pose.Level(10 + d); break;
                case "gridE": s.Pose = Pose.Line(new Vec3(d, 0, 0), new Vec3(d, 50, 0)); break;
                case "gridTurn": s.TurnGrid(a); break;
                case "fixPlan": s.Pose = Pose.Fixture(new Vec3(3 + d * 0.6, 4 + d * 0.8, 5), 0); break;
                case "fixUp": s.Pose = Pose.Fixture(new Vec3(3, 4, 5 + d), 0); break;
                case "fixTurn": s.Pose = Pose.Fixture(new Vec3(3, 4, 5), a * Math.PI / 180); break;
                case "arcR": s.Pose = Pose.ArcGrid(new Vec3(0, 0, 0), 40 + d, new Vec3(40 + d, 0, 0), new Vec3(0, 40 + d, 0)); break;
            }
            Assert.Equal(expect, w.Run().Rows[0].Status);
        }
    }

    [Fact]
    public void West_south_down_and_clockwise_words()
    {
        var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
        var s = w.Src(l, Kind.Fixture, "F", Pose.Fixture(new Vec3(0, 0, 0), 0), "C");
        w.CopyOf(l, s); w.Remember();
        s.Pose = Pose.Fixture(new Vec3(-0.3, -0.4, -0.1), -0.1);
        Assert.Equal("Source moved 0.300 ft west, 0.400 ft south, 0.100 ft down, turned 5.730\u00B0 clockwise", w.Run().Rows[0].Reason);
    }

    [Fact]
    public void Survey_feet_model_reports_in_US_feet()
    {
        var (w, l) = New();
        w.In.Unit = LengthUnit.UsSurveyFeet;
        var s = w.Src(l, Kind.Level, "L", Pose.Level(0));
        w.CopyOf(l, s); w.Remember();
        s.MoveInHost(l, new Vec3(0, 0, 1000));
        Assert.Equal("Source level is 999.998 US ft higher in the link", w.Run().Rows[0].Reason);
    }
}
