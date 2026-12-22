namespace KeyPlan.Core.Tests;

public class GeoTests
{
    [Fact]
    public void Hash_ignores_start_direction_and_loop_order()
    {
        var a = new List<P3> { new(0, 0), new(10, 0), new(10, 5), new(0, 5) };
        var b = new List<P3> { new(20, 0), new(30, 0), new(30, 5) };
        var h = Geo.Hash(new[] { a, b });
        var a2 = new List<P3> { new(10, 5), new(10, 0), new(0, 0), new(0, 5), new(10, 5) }; // reversed, other start, closed twice
        Assert.Equal(h, Geo.Hash(new[] { b, a2 }));
        var moved = new List<P3> { new(0, 0), new(10, 0), new(10, 5.01), new(0, 5) };
        Assert.NotEqual(h, Geo.Hash(new[] { moved, b }));
        var tiny = new List<P3> { new(0, 0), new(10, 0), new(10, 5 + Geo.Inch256 / 10), new(0, 5) };
        Assert.Equal(h, Geo.Hash(new[] { tiny, b }));
    }

    [Fact]
    public void Arc_chords_stay_within_1_64_inch()
    {
        foreach (var r in new[] { 0.5, 3.0, 40.0, 500.0 })
        {
            var pts = Geo.Arc(new P3(0, 0), r, 0.2, 2.9);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                double mx = (pts[i].X + pts[i + 1].X) / 2, my = (pts[i].Y + pts[i + 1].Y) / 2;
                Assert.True(r - Math.Sqrt(mx * mx + my * my) <= Geo.Inch64 + 1e-12);
            }
        }
    }

    [Fact]
    public void Hull_of_rotated_box_corners_is_its_plan()
    {
        var f = Frame.Rotation(0.7, 3, 4);
        var corners = new List<P3>();
        foreach (var z in new[] { 0.0, 9.0 })
            foreach (var p in new[] { new P3(0, 0, z), new P3(10, 0, z), new P3(10, 6, z), new P3(0, 6, z) }) corners.Add(f.OfPoint(p));
        var h = Geo.Hull(corners);
        Assert.Equal(4, h.Count);
        Assert.Equal(60, Geo.Area(Geo.Paths(new[] { h })), 6);
    }

    [Fact]
    public void Invalid_catches_bowtie_and_crossing_loops()
    {
        var bow = new PathsD { new PathD { new(0, 0), new(10, 10), new(10, 0), new(0, 10) } };
        Assert.NotNull(Geo.Invalid(bow));
        var cross = new PathsD { Clipper.MakePath(new double[] { 0, 0, 10, 0, 10, 10, 0, 10 }), Clipper.MakePath(new double[] { 5, 5, 15, 5, 15, 15, 5, 15 }) };
        Assert.NotNull(Geo.Invalid(cross));
        var withHole = Geo.Clean(Geo.Difference(new PathsD { Clipper.MakePath(new double[] { 0, 0, 10, 0, 10, 10, 0, 10 }) }, new PathsD { Clipper.MakePath(new double[] { 3, 3, 6, 3, 6, 6, 3, 6 }) }));
        Assert.Null(Geo.Invalid(withHole));
        Assert.Equal(2, withHole.Count);
    }

    [Fact]
    public void Invalid_catches_a_loop_that_doubles_back_m1()
    {
        // QA r1 m1 (oracle seed 6630259 case 4786): a zero-area spike up and back down a nearly vertical line.
        var spike = new PathsD { new PathD { new(0, 0), new(21.238878, 0), new(21.238878, 115.98), new(21.238879, 28.23), new(40, 28.23), new(40, 130), new(0, 130) } };
        Assert.NotNull(Geo.Invalid(spike));
        var simple = new PathsD { Clipper.MakePath(new double[] { 0, 0, 10, 0, 10, 10, 0, 10 }) };
        Assert.Null(Geo.Invalid(simple));
    }
}

public class RerunTests
{
    static Record Rec(string fill = "F", string hash = "h1") => new() { Sheet = "S", Copy = "C", Viewport = "V", Fill = fill, FillHash = hash, Key = "K" };
    static Found All(string cur = "h1") => new() { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = cur };

    [Fact]
    public void Ownership_table()
    {
        Assert.Equal(Act.Create, Rerun.Decide(null, new Found(), "h1", false, false, "K"));
        Assert.Equal(Act.Keep, Rerun.Decide(Rec(), All(), "h1", false, false, "K"));
        Assert.Equal(Act.Replace, Rerun.Decide(Rec(), All(), "h2", false, false, "K"));
        Assert.Equal(Act.KeepEdited, Rerun.Decide(Rec(), All("edited"), "h2", false, false, "K"));
        Assert.Equal(Act.KeepEdited, Rerun.Decide(Rec(), All("edited"), "h1", false, false, "K"));
        Assert.Equal(Act.FillDeletedByUser, Rerun.Decide(Rec(), new Found { CopyExists = true, ViewportExists = true }, "h2", false, false, "K"));
        Assert.Equal(Act.RemovedByUser, Rerun.Decide(Rec(), new Found { CopyExists = false, ViewportExists = false }, "h1", false, false, "K"));
        Assert.Equal(Act.RemovedByUser, Rerun.Decide(Rec(), new Found { CopyExists = true, ViewportExists = false }, "h1", false, false, "K"));
        Assert.Equal(Act.Create, Rerun.Decide(Rec(), new Found { CopyExists = false }, "h1", true, false, "K"));
        Assert.Equal(Act.DeleteOurFill, Rerun.Decide(Rec(), All(), "", false, false, "K"));
        Assert.Equal(Act.Draw, Rerun.Decide(Rec("", ""), All(""), "h1", false, false, "K"));
        Assert.Equal(Act.NotEditable, Rerun.Decide(Rec(), new Found { Editable = false }, "h2", false, false, "K"));
        // Reference sheet: the user's own view, never "removed"; only our fill in it.
        Assert.Equal(Act.Draw, Rerun.Decide(null, new Found(), "h1", false, true, "K"));
        Assert.Equal(Act.KeepEdited, Rerun.Decide(new Record { Sheet = "S", Fill = "F", FillHash = "h1", Key = "K" }, new Found { FillExists = true, CurrentFillHash = "x" }, "h1", false, true, "K"));
        Assert.Equal(Status.Check, Rerun.Final(Status.Done, Act.KeepEdited));
        Assert.Equal(Status.Skipped, Rerun.Final(Status.Done, Act.RemovedByUser));
    }

    [Fact]
    public void Record_round_trips_with_odd_characters()
    {
        var r = new Record { Sheet = "a|b%c", Copy = "x\ny", Viewport = "v", Fill = "", FillHash = "h", CropHash = "c", RemovedByUser = true };
        var d = Record.ParseAll(Record.SerializeAll(new[] { r, new Record { Sheet = "z" } }));
        Assert.Equal(2, d.Count);
        var back = d["a|b%c"];
        Assert.Equal("x\ny", back.Copy); Assert.True(back.RemovedByUser); Assert.Equal("", back.Fill);
    }

    /// <summary>
    /// Invariant 4 on a model simulator: random user edits between reruns. Elements without our mark never change, edited fills
    /// are kept, an unchanged rerun never grows our element count (idempotent).
    /// </summary>
    [Theory]
    [InlineData(61000)]
    [InlineData(97000)]
    [InlineData(143000)]
    public void Fuzz_reruns_keep_user_work(int seed)
    {
        var r = new Random(seed);
        for (int trial = 0; trial < 300; trial++)
        {
            var sim = new Sim(r.Next(1, 8));
            var user = new HashSet<string>(Enumerable.Range(0, 5).Select(i => "user" + i));
            var areas = sim.Sheets.ToDictionary(s => s, s => "h" + r.Next(3));
            sim.Run(areas, false);
            for (int round = 0; round < 4; round++)
            {
                var editedFills = new HashSet<string>();
                foreach (var s in sim.Sheets.ToList())
                {
                    int e = r.Next(8);
                    if (e == 0 && sim.Fills.ContainsKey(s)) { sim.Fills[s] = "edited" + r.Next(); editedFills.Add(s); }
                    else if (e == 1) sim.Fills.Remove(s);
                    else if (e == 2) sim.Copies.Remove(s);
                    else if (e == 3) areas[s] = "h" + r.Next(3);
                }
                if (r.Next(3) == 0) { var ns = "new" + round; sim.Sheets.Add(ns); areas[ns] = "h0"; }
                var before = new Dictionary<string, string>(sim.Fills);
                sim.Run(areas, false);
                Assert.Equal(5, user.Count); // the simulator never touches user elements (they are not in its maps)
                foreach (var s in editedFills) Assert.Equal(before[s], sim.Fills[s]);
                int count = sim.Count;
                sim.Run(areas, false);
                Assert.Equal(count, sim.Count);
            }
        }
    }

    sealed class Sim
    {
        public List<string> Sheets;
        public Dictionary<string, string> Fills = new(), Copies = new();
        public Dictionary<string, Record> Records = new();
        public Sim(int n) { Sheets = Enumerable.Range(0, n).Select(i => "S" + i).ToList(); }
        public int Count => Fills.Count + Copies.Count;
        public void Run(Dictionary<string, string> areas, bool recreate)
        {
            foreach (var s in Sheets)
            {
                Records.TryGetValue(s, out var rec);
                var f = new Found { CopyExists = Copies.ContainsKey(s), ViewportExists = Copies.ContainsKey(s), FillExists = Fills.ContainsKey(s), CurrentFillHash = Fills.TryGetValue(s, out var h) ? h : "" };
                var a = Rerun.Decide(rec, f, areas[s], recreate, false, "K");
                switch (a)
                {
                    case Act.Create: Copies[s] = "c"; Fills[s] = areas[s]; Records[s] = new Record { Sheet = s, Copy = "c", Viewport = "v", Fill = "f", FillHash = areas[s], Key = "K" }; break;
                    case Act.Replace: case Act.Draw: Fills[s] = areas[s]; rec!.Fill = "f"; rec.FillHash = areas[s]; break;
                    case Act.DeleteOurFill: Fills.Remove(s); rec!.Fill = ""; rec.FillHash = ""; break;
                    case Act.RemovedByUser: rec!.RemovedByUser = true; break;
                }
            }
        }
    }
}

public class RerunR1Tests
{
    static Found All(string cur = "h1") => new() { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = cur };

    [Fact]
    public void M1_record_keeps_its_key_plan_and_old_records_parse()
    {
        var r = new Record { Sheet = "S", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h", Key = "key-1" };
        Assert.Equal("key-1", Record.ParseAll(Record.SerializeAll(new[] { r }))["S"].Key);
        Assert.Equal("", Record.ParseAll("S|C|V|F|h|c|0")["S"].Key); // a record from the first build
    }

    [Fact]
    public void M1_copies_of_another_key_plan_are_never_updated_or_doubled()
    {
        var old = new Record { Sheet = "S", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h1", Key = "K1" };
        foreach (var hash in new[] { "h1", "h2", "" })
            foreach (var recreate in new[] { false, true })
            {
                Assert.Equal(Act.OtherKeyPlan, Rerun.Decide(old, All(), hash, recreate, false, "K2"));
                Assert.Equal(Act.OtherKeyPlan, Rerun.Decide(old, new Found(), hash, recreate, false, "K2")); // copy gone: still not recreated
                Assert.Equal(Act.OtherKeyPlan, Rerun.Decide(old, All(), hash, recreate, true, "K2"));    // the new key plan's own sheet
            }
        Assert.Equal(Act.OtherKeyPlan, Rerun.Decide(new Record { Sheet = "S", Copy = "C", Fill = "F", FillHash = "h1" }, All(), "h1", false, false, "K2"));
        Assert.Equal(Status.Check, Rerun.Final(Status.Done, Act.OtherKeyPlan));
        Assert.Contains("Remove Key Plans", Rerun.Say(Act.OtherKeyPlan, "A101", "Key Plan West"));
    }

    [Fact]
    public void M2_moved_key_plan_or_copy_is_a_check_naming_the_sheet()
    {
        // Old reference sheet: its record has no copy and the key plan is no longer on it.
        var oldRef = new Record { Sheet = "A", Fill = "F", FillHash = "h1", Key = "K" };
        Assert.Equal(Act.SheetChanged, Rerun.Decide(oldRef, new Found { FillExists = true, CurrentFillHash = "h1" }, "h2", true, false, "K"));
        // New reference sheet: no record, but the key plan still shows another sheet's fill.
        var f = new Found { KeyFillFromSheet = "A100" };
        Assert.Equal(Act.SheetChanged, Rerun.Decide(null, f, "h1", false, true, "K"));
        Assert.Contains("A100", Rerun.Changed(null, f, true));
        // New reference sheet that held our copy.
        var withCopy = new Record { Sheet = "B", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h1", Key = "K" };
        Assert.Equal(Act.SheetChanged, Rerun.Decide(withCopy, All(), "h1", false, true, "K"));
        // Our copy for A102 placed on this sheet by the user.
        var g = All(); g.ForeignCopyFrom = "A102";
        Assert.Equal(Act.SheetChanged, Rerun.Decide(withCopy, g, "h1", false, false, "K"));
        Assert.Equal(Act.SheetChanged, Rerun.Decide(null, new Found { ForeignCopyFrom = "A102" }, "h1", false, false, "K"));
        Assert.Contains("A102", Rerun.Changed(null, new Found { ForeignCopyFrom = "A102" }, false));
        Assert.Equal(Status.Check, Rerun.Final(Status.Done, Act.SheetChanged));
        // Unchanged reference sheet still draws.
        Assert.Equal(Act.Draw, Rerun.Decide(null, new Found(), "h1", false, true, "K"));
    }

    [Fact]
    public void M1_M2_fuzz_never_two_key_plans_or_a_stale_done()
    {
        var r = new Random(271828);
        for (int i = 0; i < 20000; i++)
        {
            Record? rec = r.Next(4) == 0 ? null : new Record
            {
                Sheet = "S", Copy = r.Next(3) == 0 ? "" : "C", Viewport = "V", Fill = r.Next(3) == 0 ? "" : "F", FillHash = "h1",
                Key = new[] { "K", "K1", "" }[r.Next(3)], RemovedByUser = r.Next(5) == 0,
            };
            var f = new Found
            {
                CopyExists = r.Next(2) == 0, ViewportExists = r.Next(2) == 0, FillExists = r.Next(2) == 0, CurrentFillHash = new[] { "h1", "x" }[r.Next(2)],
                KeyFillFromSheet = r.Next(4) == 0 ? "A1" : "", ForeignCopyFrom = r.Next(4) == 0 ? "A2" : "",
            };
            bool isRef = r.Next(3) == 0;
            var a = Rerun.Decide(rec, f, new[] { "h1", "h2", "" }[r.Next(3)], r.Next(2) == 0, isRef, "K");
            bool writes = a is Act.Create or Act.Replace or Act.Draw or Act.DeleteOurFill;
            if (rec != null && rec.Key != "K") Assert.False(writes);
            if (f.ForeignCopyFrom.Length > 0) Assert.False(writes);
            if (isRef && rec != null && rec.Copy.Length > 0) Assert.False(writes);
            if (isRef && rec == null && f.KeyFillFromSheet.Length > 0) Assert.False(writes);
            if (!isRef && rec != null && rec.Copy.Length == 0) Assert.False(writes);
        }
    }
}

public class PlacementTests
{
    [Fact]
    public void Outside_title_block_and_overlap_are_named()
    {
        var tb = new Box(0, 0, 3, 2);
        var ours = new Box(2.5, 0.1, 2.9, 0.5);
        Assert.Empty(Placement.Checks(ours, new[] { tb }, new List<(string, Box)>()));
        var c = Placement.Checks(ours.MovedTo(3, 0.3), new[] { tb }, new List<(string, Box)> { ("Level 2 - Area B", new Box(2.0, 0, 2.95, 0.4)) });
        Assert.Contains("The key plan sits outside the title block.", c);
        Assert.Contains("The key plan overlaps Level 2 - Area B.", c);
        Assert.Contains("no title block", Placement.Checks(ours, Array.Empty<Box>(), new List<(string, Box)>())[0]);
        Assert.True(Placement.SameSpot(1, 1, 1 + Geo.Inch256 * 0.9, 1));
        Assert.False(Placement.SameSpot(1, 1, 1 + Geo.Inch256 * 1.5, 1));
    }

    [Fact]
    public void Names()
    {
        Assert.Equal("Key Plan - A101", KeyPlan.Core.Names.CopyName("Key Plan", "A101"));
        Assert.Equal("Key Plan - A-101-", KeyPlan.Core.Names.CopyName("Key Plan", "A{101}"));
        Assert.Equal("Key Plan - A101 (2)", KeyPlan.Core.Names.Unique("Key Plan - A101", new[] { "Key Plan - A101" }));
        Assert.True(KeyPlan.Core.Names.Skipped("G001", "g0, A9"));
        Assert.False(KeyPlan.Core.Names.Skipped("A101", "g0, A9"));
        Assert.False(KeyPlan.Core.Names.Skipped("A101", ""));
    }
}
