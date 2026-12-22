using GasPipeSizing.Core;

namespace GasPipeSizing.Core.Tests;

/// <summary>QA pre-host r1 (22 Dec 2026): one structural rule. A block within Sizer.ApplianceReach of an open gas end
/// either gives a load that is read, or the whole tree is a Check listing it. Each test here was run red against the
/// r1 dist Core DLL (qa/2026-12-22-fix-r1/red.txt).</summary>
public class QaR1Tests
{
    static Scene Tree()
    {
        // meter -> T at 20 ft; A (50,000 Btu/h) 10 ft east; a second branch 10 ft north for the block under test
        return new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(240, 0, 360, 0).Line(240, 0, 240, 120)
            .Block("A", 360, 0, "BTU", "50,000");
    }
    static bool Listed(SizeResult r, string handle) => r.Checks.Any(c => c.Blocking && c.Handles.Contains(handle));

    [Fact]
    public void B1_scene27_cookline_block_over_three_drops_with_no_load_blocks_the_tree()
    {
        var s = Tree();
        s.Line(240, 120, 200, 160).Line(240, 120, 240, 170).Line(240, 120, 280, 160);   // 3 drops into COOKLINE-1
        s.Block("COOKLINE-1", 240, 170, half: 45);   // holds all 3 ends (the r1 background rule)
        var r = s.Run();
        Assert.True(r.Blocked, r.Why()); Assert.False(r.CanWrite);
        Assert.Contains("COOKLINE-1", r.Unread);
        Assert.All(r.Sections, x => Assert.False(x.Sized));
    }

    [Fact]
    public void M1_line_ending_2_in_short_of_an_unloaded_appliance_blocks_the_tree()
    {
        var s = Tree(); s.Block("WH-1", 240, 128, half: 6);   // block edge at y = 122, line ends at 120
        var r = s.Run();
        Assert.True(r.Blocked, r.Why()); Assert.False(r.CanWrite);
        Assert.Contains("WH-1", r.Unread);
    }

    [Fact]
    public void M1_unloaded_block_beyond_the_reach_is_left_alone()
    {
        var s = Tree(); s.Block("CHAIR", 240, 120 + Sizer.ApplianceReach + 6 + 1, half: 6);
        var r = s.Run();
        Assert.Empty(r.Unread);
    }

    [Fact]
    public void M2_xref_appliance_with_a_typed_load_gets_the_load()
    {
        var s = Tree(); s.Block("ARCH|WH-1", 240, 120); s.In.Blocks[^1].Kind = BlockIn.KindXref;
        s.Opt.NameMap = NameMap.Parse("WH-1 = 40,000", out _)!;
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        var a = r.Appliances.Single(x => x.Name == "ARCH|WH-1");
        Assert.Equal(40000, a.Btuh); Assert.Equal("Name map", a.Source);
        Assert.Equal(90000, r.Sections.Single(x => x.From == "Meter").Btuh);
    }

    [Fact]
    public void M2_xref_appliance_with_no_load_blocks_the_tree_by_its_plain_name()
    {
        var s = Tree(); s.Block("ARCH$0$WH-1", 240, 120); s.In.Blocks[^1].Kind = BlockIn.KindXref;
        var r = s.Run();
        Assert.True(r.Blocked); Assert.Contains("WH-1", r.Unread);
    }

    [Theory]
    [InlineData("BTU", "75")]
    [InlineData("BTU", "999")]
    [InlineData("INPUT", "199 Btu/h")]
    [InlineData("MBH", "0.5")]
    [InlineData("CFH", "0.9")]
    public void M3_loads_under_1000_btuh_are_a_check_asking_for_the_unit(string tag, string value)
    {
        var s = Tree(); s.Block("WH-1", 240, 120, tag, value);
        var r = s.Run();
        Assert.True(r.Blocked); Assert.False(r.CanWrite);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("under 1,000 Btu/h"));
    }

    [Fact]
    public void M3_name_map_under_1000_is_refused_when_typed_and_a_check_when_stored()
    {
        Assert.Null(NameMap.Parse("WH-1 = 199", out var p));
        Assert.Contains(p, x => x.Contains("under 1,000 Btu/h"));
        var s = Tree(); s.Block("WH-1", 240, 120); s.Opt.NameMap["WH-1"] = 199;
        var r = s.Run();
        Assert.True(r.Blocked); Assert.Contains("WH-1", r.Unread);
    }

    [Theory]
    [InlineData(2500, true)]
    [InlineData(899, true)]
    [InlineData(1201, true)]
    [InlineData(900, false)]
    [InlineData(1200, false)]
    [InlineData(double.NaN, true)]
    public void M3_heating_value_outside_900_to_1200_is_refused(double hv, bool refused)
    {
        var s = Tree(); s.Block("WH-1", 240, 120, "BTU", "40,000"); s.Opt.HeatingValue = hv;
        var r = s.Run();
        Assert.Equal(refused, r.Blocked);
        if (refused) Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("natural gas only"));
    }

    [Fact]
    public void M4_minsert_at_a_gas_end_is_a_check_even_with_a_load()
    {
        var s = Tree(); s.Block("WH-1", 240, 120, "BTU", "40,000"); s.In.Blocks[^1].Kind = BlockIn.KindMinsert;
        var r = s.Run();
        Assert.True(r.Blocked); Assert.False(r.CanWrite);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("MINSERT"));
    }

    [Fact]
    public void M4_minsert_away_from_the_gas_is_still_a_visible_row()
    {
        var s = Tree(); s.Block("DESKS", 5000, 5000); s.In.Blocks[^1].Kind = BlockIn.KindMinsert;
        var r = s.Run();
        Assert.Contains(r.Checks, c => c.Reason.StartsWith("MINSERT DESKS"));
    }

    [Fact]
    public void m1_nested_block_at_a_gas_end_with_no_load_blocks_the_tree()
    {
        var s = Tree(); s.In.NestedBlocks.Add(new BlockIn { Handle = "N1", Name = "WH-1", X = 240, Y = 120, MinX = 234, MinY = 114, MaxX = 246, MaxY = 126 });
        var r = s.Run();
        Assert.True(r.Blocked); Assert.Contains("WH-1", r.Unread);
    }

    [Fact]
    public void Not_an_appliance_round_trips_through_the_name_map_text()
    {
        var m = NameMap.Parse("TITLE = Not an appliance\nVALVE = none\nWH-1 = 40,000", out _)!;
        Assert.Equal(NameMap.NotAppliance, m["TITLE"]); Assert.Equal(NameMap.NotAppliance, m["VALVE"]);
        var again = NameMap.Parse(NameMap.Format(m), out _)!;
        Assert.Equal(m, again);
        Assert.Contains("TITLE = not an appliance", NameMap.Format(m));
    }

    /// <summary>Guard: every block kind, with every load state, at a gas end either gives a read load or a blocking row
    /// naming its handle. Nothing in between.</summary>
    [Fact]
    public void Guard_every_block_kind_at_a_gas_end_builds_a_load_or_a_check()
    {
        var kinds = new[] { "", BlockIn.KindXref, BlockIn.KindNested, BlockIn.KindMinsert };
        var loads = new (string tag, string val)[] { (null!, null!), ("BTU", "40,000"), ("BTU", "75"), ("BTU", "abc"), ("MBH", "40") };
        var offsets = new[] { 0.0, 2.0, Sizer.ApplianceReach - 0.5 };   // end inside, 2 in short, at the edge of the reach
        foreach (var kind in kinds) foreach (var (tag, val) in loads) foreach (var off in offsets)
        {
            var s = Tree(); s.Block("X-1", 240, 120 + 6 + off, tag, val); var b = s.In.Blocks[^1]; b.Kind = kind;
            if (kind == BlockIn.KindNested) { s.In.Blocks.Remove(b); s.In.NestedBlocks.Add(b); }
            var r = s.Run();
            var app = r.Appliances.FirstOrDefault(a => a.Handle == b.Handle && a.Known);
            bool ok = (app != null && !Listed(r, b.Handle)) || (Listed(r, b.Handle) && !r.CanWrite);
            Assert.True(ok, $"kind '{kind}' {tag}={val} off {off}: {r.Why()}");
            if (app != null) Assert.Equal(40000, app.Btuh);
        }
    }
}
