using GasPipeSizing.Core;
using Xunit.Abstractions;

namespace GasPipeSizing.Core.Tests;

/// <summary>QA pre-host r2 (22 Dec 2026). M1: every open gas end except the meter is served by exactly one appliance with
/// a readable load, else the whole tree is a Check. M2: every container kind is read or a blocking row. M3: a drawing
/// with no unit is never read as inches. Red proof against the r2 dist Core DLL: qa/2026-12-22-fix-r2/red.txt.</summary>
public class QaR2Tests
{
    readonly ITestOutputHelper _out;
    public QaR2Tests(ITestOutputHelper o) { _out = o; }

    static Scene Tree()
    {
        // meter -> T at 20 ft; A (50,000 Btu/h) 10 ft east; branch end at (240, 120) for the case under test
        return new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(240, 0, 360, 0).Line(240, 0, 240, 120)
            .Block("A", 360, 0, "BTU", "50,000");
    }
    static void AllOff(SizeResult r) { Assert.True(r.Blocked, r.Why()); Assert.False(r.CanWrite); Assert.All(r.Sections, x => Assert.False(x.Sized)); }

    [Theory]
    [InlineData(12.5)] [InlineData(20)] [InlineData(40)] [InlineData(300)]
    public void M1_scene50_no_load_appliance_past_12_in_blocks_the_tree(double off)
    {
        var r = Tree().Block("WH-1", 240, 120 + off + 6).Run();   // WH-1 (no attribute, no map) off past the end
        AllOff(r);
        var row = r.Checks.Single(c => c.Reason.StartsWith("Gas end with no single appliance load"));
        Assert.Contains("(240, 120) no appliance block", row.Reason);
        if (off <= Sizer.NearbyReach) Assert.Contains("WH-1", row.Reason);
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
    }

    [Fact]
    public void M1_scene53_metric_same()
    {
        var s = new Scene().Meter(0, 0).Line(0, 0, 6096, 0).Line(6096, 0, 9144, 0).Line(6096, 0, 6096, 3048).Block("A", 9144, 0, "BTU", "50,000", 152);
        s.Opt.Insunits = 4;
        s.Block("WH-1", 6096, 3048 + 320 + 152, half: 152);
        AllOff(s.Run());
    }

    [Fact]
    public void M1_two_loaded_appliances_at_one_end_block_the_whole_tree_not_just_the_path()
    {
        var r = Tree().Block("B", 240, 120, "BTU", "30,000").Block("C", 240, 125, "BTU", "20,000").Run();
        AllOff(r);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("inside 2 blocks"));
    }

    [Fact]
    public void M1_end_in_a_block_with_no_load_blocks_the_whole_tree()
    {
        var s = Tree().Block("B", 240, 120);
        s.Opt.NameMap["B"] = NameMap.NotAppliance;   // marked: still no load at this end
        AllOff(s.Run());
    }

    [Fact]
    public void M1_served_tree_still_sizes()
    {
        var r = Tree().Block("B", 240, 120, "BTU", "30,000").Run();
        Assert.False(r.Blocked, r.Why()); Assert.True(r.CanWrite);
    }

    [Fact]
    public void M3_unitless_drawing_is_refused_until_the_unit_is_picked()
    {
        foreach (int code in new[] { 0, 3, 14 })
        {
            var s = Tree().Block("B", 240, 120, "BTU", "30,000"); s.Opt.Insunits = code;
            var r = s.Run();
            AllOff(r);
            Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("pick the unit it was drawn in"));
        }
        var ok = Tree().Block("B", 240, 120, "BTU", "30,000"); ok.Opt.Insunits = 1;
        Assert.True(ok.Run().CanWrite);
    }

    [Fact]
    public void M2_guard_every_container_kind_is_read_or_a_blocking_row()
    {
        foreach (Container c in Enum.GetValues(typeof(Container)))
            Assert.True(Containers.IsRead(c) || !string.IsNullOrWhiteSpace(Containers.Why(c, "X", "Y")), c.ToString());
        Assert.False(Containers.IsRead(Container.XrefInXref));
        Assert.False(Containers.IsRead(Container.XrefInBlock));
        Assert.False(Containers.IsRead(Container.TooDeep));
    }

    /// <summary>Guard: on fresh seeds, realistic trees with appliances moved 0-40 in off their ends, loads removed, two
    /// blocks at one end and stubs. Whenever the core allows labels, an independent check finds every open end of the
    /// drawn lines (not the meter) inside exactly one block whose load the generator gave.</summary>
    [Fact]
    public void Guard_every_written_tree_has_every_open_end_served()
    {
        int baseSeed = (int)(DateTime.UtcNow.Ticks % 1000000) * 5 + 6100000;
        if (int.TryParse(Environment.GetEnvironmentVariable("SEEDOFF3"), out var o3)) baseSeed = o3;
        _out.WriteLine("seed base " + baseSeed);
        int written = 0, trees = 0;
        for (int seed = baseSeed; seed < baseSeed + 800; seed++)
        {
            var g = FuzzOracleTests.Make(seed, 0.05);
            var rnd = new Random(seed ^ 0x3c3c);
            double k = Units.InchesPerUnit(g.Insunits);
            var loaded = new HashSet<string>();
            foreach (var b in g.Input.Blocks.ToList())
            {
                double p = rnd.NextDouble();
                if (p < 0.08)
                {   // moved off its end, load removed
                    double d = rnd.NextDouble() * 40 / k;
                    b.Attributes.Clear(); g.Opt.NameMap.Remove(b.Name);
                    b.MinX += d + 6 / k; b.MaxX += d + 6 / k; b.X += d + 6 / k;
                }
                else if (p < 0.12) { b.Attributes.Clear(); g.Opt.NameMap.Remove(b.Name); }
                else if (p < 0.15) { g.Input.Blocks.Add(new BlockIn { Handle = b.Handle + "x", Name = b.Name + "X", X = b.X, Y = b.Y, MinX = b.MinX, MinY = b.MinY, MaxX = b.MaxX, MaxY = b.MaxY, Attributes = { new("BTU", "20,000") } }); loaded.Add(b.Handle + "x"); loaded.Add(b.Handle); }
                else loaded.Add(b.Handle);
            }
            var r = Sizer.Run(g.Input, g.Opt);
            trees++;
            if (!r.CanWrite) continue;
            written++;
            // independent: open ends by exact endpoint counting in inches (generator joins are exact)
            var cnt = new Dictionary<(long, long), int>();
            foreach (var l in g.Input.Lines)
                foreach (var pt in new[] { (l.X1 * k, l.Y1 * k), (l.X2 * k, l.Y2 * k) })
                { var key = ((long)Math.Round(pt.Item1 * 100), (long)Math.Round(pt.Item2 * 100)); cnt[key] = cnt.GetValueOrDefault(key) + 1; }
            foreach (var kv in cnt.Where(kv => kv.Value == 1 && !(kv.Key.Item1 == 0 && kv.Key.Item2 == 0)))
            {
                double x = kv.Key.Item1 / 100.0, y = kv.Key.Item2 / 100.0;
                var hold = g.Input.Blocks.Where(b => x >= b.MinX * k - 0.06 && x <= b.MaxX * k + 0.06 && y >= b.MinY * k - 0.06 && y <= b.MaxY * k + 0.06).ToList();
                Assert.True(hold.Count == 1 && loaded.Contains(hold[0].Handle), "seed " + seed + ": written with an unserved end at " + x + ", " + y);
            }
        }
        _out.WriteLine($"trees {trees}, written {written}");
        Assert.True(written > 50, "too few written trees: " + written);
    }

    /// <summary>Lost share of the tree-wide Check on realistic fuzz (fresh seeds): the generator's trees with stubs at 0,
    /// 5 and 10 % of leaves plus 0-6 unloaded furniture blocks. Printed for PROGRESS.md; ceiling at the measured value.</summary>
    [Theory]
    [InlineData(0.0, 0.10)] [InlineData(0.05, 0.45)] [InlineData(0.10, 0.65)]
    public void Lost_share_of_the_tree_wide_check_on_realistic_fuzz(double stubRate, double ceiling)
    {
        int baseSeed = (int)(DateTime.UtcNow.Ticks % 1000000) * 7 + 8100000;
        _out.WriteLine("seed base " + baseSeed + ", stub rate " + stubRate);
        double drawn = 0, lost = 0; int trees = 0, blocked = 0;
        for (int seed = baseSeed; seed < baseSeed + 600; seed++)
        {
            var g = FuzzOracleTests.Make(seed, stubRate);
            var rnd = new Random(seed ^ 0x5a5a);
            double k = Units.InchesPerUnit(g.Insunits);
            double x0 = g.Nodes.Min(n => n.x), x1 = g.Nodes.Max(n => n.x), y0 = g.Nodes.Min(n => n.y), y1 = g.Nodes.Max(n => n.y);
            int extra = rnd.Next(7);
            for (int i = 0; i < extra; i++)
            {
                double cx = x0 + rnd.NextDouble() * (x1 - x0), cy = y0 + rnd.NextDouble() * (y1 - y0), half = 9 + rnd.NextDouble() * 9;
                g.Input.Blocks.Add(new BlockIn { Handle = "F" + i, Name = "FURN-" + i, X = cx / k, Y = cy / k, MinX = (cx - half) / k, MinY = (cy - half) / k, MaxX = (cx + half) / k, MaxY = (cy + half) / k });
            }
            var r = Sizer.Run(g.Input, g.Opt);
            if (r.Checks.Any(c => c.Reason.StartsWith("Longest length"))) continue;   // over the table: not this rule
            trees++; drawn += r.DrawnLength;
            if (!r.CanWrite) { blocked++; lost += r.DrawnLength; }
        }
        double share = lost / Math.Max(drawn, 1);
        _out.WriteLine($"LOST stubRate={stubRate}: trees {trees}, blocked {blocked}, length share {share:P2}");
        Assert.True(share <= ceiling, share.ToString("P2"));
    }
}
