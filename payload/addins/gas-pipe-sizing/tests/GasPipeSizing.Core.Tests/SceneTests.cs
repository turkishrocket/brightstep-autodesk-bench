using GasPipeSizing.Core;

namespace GasPipeSizing.Core.Tests;

public class SceneTests
{
    /// <summary>IFGC Appendix A, Example 1 (2021 SFGC A106.1): outlets A 35, B 75, C 35, D 100 cfh; longest length 60 ft;
    /// Table 402.4(2) 60 ft row. Drawn in inches with CFH attributes.
    /// Meter -(20 ft)- T1; T1 -(10 ft)- T2 -(30 ft)- A, T2 -(10 ft)- B; T1 -(15 ft)- T3 -(10 ft)- C, T3 -(20 ft)- D.</summary>
    public static Scene Example1()
    {
        var s = new Scene().Meter(0, 0)
            .Line(0, 0, 240, 0)            // section 3: meter to T1, 20 ft
            .Line(240, 0, 240, 120)        // section 1: T1 to T2, 10 ft
            .Line(240, 120, 600, 120)      // to A, 30 ft  (meter -> A = 60 ft, the longest)
            .Line(240, 120, 240, 240)      // to B, 10 ft
            .Line(240, 0, 240, -180)       // section 2: T1 to T3, 15 ft
            .Line(240, -180, 360, -180)    // to C, 10 ft
            .Line(240, -180, 240, -420);   // to D, 20 ft
        s.Block("A", 600, 120, "CFH", "35").Block("B", 240, 240, "CFH", "75").Block("C", 360, -180, "CFH", "35").Block("D", 240, -420, "CFH", "100");
        return s;
    }

    [Fact]
    public void G1_appendix_A_example_1_gives_the_codes_sizes()
    {
        var r = Example1().Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(60, r.LongestFeet, 9);
        Assert.Equal(60, r.RowFeet);
        Assert.Equal("1/2\"", r.Sec("A").Size);     // 35 cfh
        Assert.Equal("3/4\"", r.Sec("B").Size);     // 75 cfh
        var s1 = r.Sections.Single(s => s.Cfh == 110); Assert.Equal("3/4\"", s1.Size);
        var s2 = r.Sections.Single(s => s.Cfh == 135); Assert.Equal("3/4\"", s2.Size);
        var s3 = r.Sections.Single(s => s.From == "Meter"); Assert.Equal(245, s3.Cfh, 9); Assert.Equal("1\"", s3.Size);
        Assert.Equal("1/2\"", r.Sec("C").Size);
        Assert.Equal("3/4\"", r.Sec("D").Size);
        Assert.Equal(7, r.Sections.Count);
        Assert.True(r.CanWrite);
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
    }

    [Fact]
    public void Longest_length_just_over_a_row_takes_the_next_row()
    {
        var s = Example1();
        s.In.Lines[2].X2 = 600.12; s.In.Blocks[0].X = 600.12; s.In.Blocks[0].MinX += 0.12; s.In.Blocks[0].MaxX += 0.12;   // 60.01 ft
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(70, r.RowFeet);
    }

    [Fact]
    public void Extra_length_is_added_to_the_longest_length()
    {
        var s = Example1(); s.Opt.ExtraFeet = 15;
        var r = s.Run();
        Assert.Equal(75, r.LongestFeet, 9); Assert.Equal(80, r.RowFeet);
    }

    [Fact]
    public void Tee_with_a_shared_vertex_is_sized()
    {
        var r = new Scene().Meter(0, 0).Poly(0, 0, 120, 0, 240, 0).Line(120, 0, 120, 120).Block("WH", 240, 0, "BTU", "40,000").Block("RANGE", 120, 120, "BTU", "65000").Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(3, r.Sections.Count);
        Assert.Equal(105, r.Sections.Single(s => s.From == "Meter").Cfh, 9);
    }

    [Fact]
    public void End_on_the_middle_of_a_line_is_a_blocking_tee_without_a_joint()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(120, 0, 120, 120).Block("WH", 240, 0, "BTU", "40000").Block("RANGE", 120, 120, "BTU", "65000").Run();
        Assert.True(r.Blocked);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Tee without a joint"));
        Assert.False(r.CanWrite);
        Assert.Equal(0, r.SizedLength);
    }

    [Fact]
    public void A_small_gap_is_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 120, 0).Line(120.3, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.True(r.Blocked);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Gap of 0.3 in"));
    }

    [Fact]
    public void A_gap_bigger_than_ten_tolerances_is_not_a_gap_but_the_far_side_is_not_connected()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 120, 0).Line(121, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.DoesNotContain(r.Checks, c => c.Reason.StartsWith("Gap"));
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Not connected to the meter"));
        Assert.True(r.Blocked);
    }

    [Fact]
    public void Crossing_lines_are_an_info_check_and_do_not_join()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(240, 0, 240, 240).Line(240, 240, 120, 240).Line(120, 240, 120, -120)
            .Block("WH", 120, -120, "BTU", "40000").Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Contains(r.Checks, c => !c.Blocking && c.Reason.StartsWith("Gas lines cross"));
        Assert.Single(r.Sections);
        Assert.Equal((240 + 240 + 120 + 360) / 12.0, r.LongestFeet, 6);
    }

    [Fact]
    public void A_loop_blocks_the_whole_system()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 120, 0).Line(120, 0, 240, 0).Line(240, 0, 240, 120).Line(240, 120, 120, 120).Line(120, 120, 120, 0)
            .Line(240, 120, 360, 120).Block("WH", 360, 120, "BTU", "40000").Run();
        Assert.True(r.Blocked);
        Assert.Contains(r.Checks, c => c.Reason.StartsWith("Loop"));
        Assert.Equal(0, r.SizedLength);
        Assert.Equal(r.DrawnLength, r.CheckLength, 6);
    }

    [Fact]
    public void An_end_inside_two_blocks_is_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Block("WH2", 242, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Gas end inside 2 blocks"));
        Assert.All(r.Sections, s => Assert.False(s.Sized));
    }

    [Fact]
    public void A_block_with_a_load_and_no_gas_end_is_blocking_and_says_the_load()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Block("DRYER", 900, 900, "BTU", "22,000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason == "Appliance DRYER is not connected: no gas line ends inside it (22,000 Btu/h left out)");
        Assert.False(r.CanWrite);
    }

    [Fact]
    public void An_open_stub_with_no_appliance_blocks_the_whole_tree_QA_r2_M1()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 120, 0).Line(120, 0, 240, 0).Line(120, 0, 120, 1200).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.True(r.Blocked, r.Why());
        Assert.False(r.CanWrite);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.Contains("(120, 1200) no appliance block"));
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Open gas end") && Math.Abs(c.Length - 1200) < 1e-6);
        Assert.All(r.Sections, s => Assert.False(s.Sized));
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
    }

    [Fact]
    public void Meter_click_away_from_an_open_end_is_blocking()
    {
        var r = new Scene().Meter(5, 5).Line(0, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("The meter point is not on the end"));
        Assert.Empty(r.Sections);
        Assert.Equal(r.DrawnLength, r.CheckLength, 6);
    }

    [Fact]
    public void Meter_on_a_tee_is_blocking()
    {
        var r = new Scene().Meter(120, 0).Line(0, 0, 120, 0).Line(120, 0, 240, 0).Line(120, 0, 120, 120).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("The meter point is on a joint"));
    }

    [Fact]
    public void Host_rows_for_xrefs_and_nested_blocks_block_labels()
    {
        var s = Example1();
        s.In.HostChecks.Add(new CheckRow { Reason = "Xref PLAN not read", Blocking = true });
        var r = s.Run();
        Assert.True(r.Blocked); Assert.False(r.CanWrite);
        Assert.All(r.Sections, x => Assert.False(x.Sized));
        var s2 = Example1();
        s2.In.NestedBlocks.Add(new BlockIn { Handle = "N1", Name = "WH", Attributes = { new("BTU", "40000") } });
        Assert.Contains(s2.Run().Checks, c => c.Blocking && c.Reason.Contains("inside another block"));
    }

    [Fact]
    public void Dashed_linetype_does_not_matter_and_layers_join()
    {
        var s = new Scene().Meter(0, 0).Line(0, 0, 120, 0, "G-GAS").Line(120, 0, 240, 0, "P-GAS-DASHED").Block("WH", 240, 0, "BTU", "40000");
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Single(r.Sections);
    }

    [Fact]
    public void An_arc_is_a_blocking_check_with_its_length()
    {
        var s = Example1(); s.In.Curves.Add(new CurvePiece { Handle = "A1", Layer = "G-GAS", Length = 30, X = 50, Y = 50 });
        var r = s.Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Arc on G-GAS") && c.Length == 30);
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
    }

    [Fact]
    public void MBH_and_CFH_attributes_and_attribute_beats_name_map()
    {
        var s = new Scene().Meter(0, 0).Poly(0, 0, 120, 0, 240, 0).Line(120, 0, 120, 120).Block("WH-1", 240, 0, "MBH", "199").Block("RANGE", 120, 120, "BTU", "65000");
        s.Opt.NameMap["RANGE"] = 1; s.Opt.NameMap["WH-1"] = 5;
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(199000, r.Appliances.Single(a => a.Name == "WH-1").Btuh);
        Assert.Equal("Attribute MBH", r.Appliances.Single(a => a.Name == "WH-1").Source);
        Assert.Equal(65000, r.Appliances.Single(a => a.Name == "RANGE").Btuh);
        var s2 = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Block("WH-1", 240, 0);
        s2.Opt.NameMap["wh-1"] = 199000;
        var r2 = s2.Run();
        Assert.False(r2.Blocked, r2.Why());
        Assert.Equal("Name map", r2.Appliances[0].Source);
        Assert.Equal(199, r2.TotalCfh, 9);
    }

    [Fact]
    public void Appliance_with_no_load_makes_the_whole_tree_a_check()
    {
        var s = Example1(); s.In.Blocks[3].Attributes.Clear();   // D has no load
        var r = s.Run();
        Assert.True(r.Blocked);
        Assert.False(r.Sec("D").Sized);
        Assert.False(r.Sections.Single(x => x.From == "Meter").Sized);
        Assert.False(r.Sections.Single(x => x.Serves.Contains("D") && x.Serves.Contains("C") && x.From != "Meter").Sized);
        Assert.False(r.Sec("A").Sized); Assert.False(r.Sec("C").Sized);   // QA r1 rule: an unread load = the whole tree is a Check
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Loads not read") && c.Reason.Contains("D (no load)"));
        Assert.Equal(new[] { "D" }, r.Unread);
        Assert.False(r.CanWrite);
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
    }

    [Fact]
    public void Load_over_4_inch_is_check_for_that_section_and_upstream()
    {
        var r = new Scene().Meter(0, 0).Poly(0, 0, 120, 0, 240, 0).Line(120, 0, 120, 120).Block("BIG", 240, 0, "CFH", "30000").Block("RANGE", 120, 120, "BTU", "65000").Run();
        Assert.False(r.Sec("BIG").Sized);
        Assert.False(r.Sections.Single(x => x.From == "Meter").Sized);
        Assert.True(r.Sec("RANGE").Sized);
        Assert.True(r.Blocked);
    }

    [Fact]
    public void Over_2000_ft_blocks_the_whole_tree()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 2000.5 * 12, 0).Block("WH", 2000.5 * 12, 0, "BTU", "40000").Run();
        Assert.True(r.Blocked);
        Assert.Contains(r.Checks, c => c.Reason.StartsWith("Longest length 2,000.5 ft is over"));
        Assert.All(r.Sections, x => Assert.False(x.Sized));
    }

    [Fact]
    public void Exactly_2000_ft_uses_the_last_row()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 24000, 0).Block("WH", 24000, 0, "BTU", "40000").Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(2000, r.RowFeet);
        Assert.Equal("1-1/4\"", r.Sections[0].Size);   // 40 cfh: 1 in = 39 < 40, 1-1/4 = 79
    }

    [Fact]
    public void Line_drawn_twice_is_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(240, 0, 0, 0).Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Line drawn twice"));
        Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
        Assert.Equal(480, r.DrawnLength, 6);
    }

    [Fact]
    public void Partly_overlapping_lines_are_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Line(120, 0, 360, 0).Block("WH", 360, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Gas lines drawn over each other"));
    }

    [Fact]
    public void Block_inserted_twice_is_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000").Block("WH", 240, 0, "BTU", "40000").Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Block WH inserted twice"));
    }

    [Fact]
    public void A_block_holding_two_open_ends_is_blocking()
    {
        var r = new Scene().Meter(0, 0).Line(0, 0, 120, 0).Line(120, 0, 240, 0).Line(120, 0, 120, 120).Line(120, 120, 230, 10)
            .Block("PLAN", 235, 5, half: 50).Run();
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Block PLAN holds 2 open gas ends"));
    }

    [Fact]
    public void Riser_notes_block_until_extra_length_is_typed()
    {
        var s = Example1(); s.In.Notes.Add(new NoteIn { Handle = "T1", Layer = "G-GAS", Text = "1\" UP TO RTU" });
        Assert.Contains(s.Run().Checks, c => c.Blocking && c.Reason.StartsWith("Riser note"));
        s.Opt.ExtraFeet = 10;
        Assert.DoesNotContain(s.Run().Checks, c => c.Reason.StartsWith("Riser note"));
        var s2 = Example1(); s2.In.Notes.Add(new NoteIn { Handle = "T2", Layer = "G-GAS", Text = "GROUP SUPPLY" });
        Assert.DoesNotContain(s2.Run().Checks, c => c.Reason.StartsWith("Riser note"));
    }

    [Fact]
    public void Three_d_lines_use_the_true_length()
    {
        var s = new Scene().Meter(0, 0);
        s.In.Lines.Add(new Seg("Z1", "G-GAS", 0, 0, 0, 0, 0, 120));   // vertical 10 ft
        s.In.Lines.Add(new Seg("Z2", "G-GAS", 0, 0, 240, 0, 120, 120));
        s.Block("WH", 240, 0, "BTU", "40000");
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(30, r.LongestFeet, 9);
    }

    [Theory]
    [InlineData(1, 12.0)]     // inches: 12 units = 1 ft
    [InlineData(2, 1.0)]      // feet
    [InlineData(4, 304.8)]    // mm
    [InlineData(6, 0.3048)]   // m
    [InlineData(0, 12.0)]     // unitless = inches
    public void Units_give_feet_in_every_drawing(int ins, double unitsPerFoot)
    {
        var s = new Scene().Meter(0, 0); s.Opt.Insunits = ins;
        s.In.Lines.Add(new Seg("L", "G-GAS", 0, 0, 45 * unitsPerFoot, 0));
        double half = unitsPerFoot / 2;
        s.Block("WH", 45 * unitsPerFoot, 0, "BTU", "40000", half);
        var r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Equal(45, r.LongestFeet, 6);
        Assert.Equal(50, r.RowFeet);
    }

    [Fact]
    public void Heating_value_divides_btu_and_is_not_rounded()
    {
        var s = new Scene().Meter(0, 0).Line(0, 0, 240, 0).Block("WH", 240, 0, "BTU", "40000"); s.Opt.HeatingValue = 1030;
        var r = s.Run();
        Assert.Equal(40000 / 1030.0, r.Sections[0].Cfh, 12);
    }

    [Fact]
    public void Same_input_same_output()
    {
        var a = Report.Csv(Example1().Run(), "x.dwg", new DateTime(2026, 12, 22));
        var b = Report.Csv(Example1().Run(), "x.dwg", new DateTime(2026, 12, 22));
        Assert.Equal(a, b);
    }

    [Fact]
    public void B1_a_title_block_around_ends_is_a_check_until_the_user_marks_it_not_an_appliance()
    {
        var s = Example1(); s.Block("TITLE", 200, -100, half: 2000);
        var r = s.Run();
        Assert.True(r.Blocked); Assert.False(r.CanWrite);
        Assert.Contains(r.Checks, c => c.Blocking && c.Reason.StartsWith("Loads not read") && c.Reason.Contains("TITLE (no load)") && c.Reason.Contains("not an appliance"));
        s.Opt.NameMap = NameMap.Parse("TITLE = not an appliance", out _)!;
        r = s.Run();
        Assert.False(r.Blocked, r.Why());
        Assert.Contains(r.Checks, c => !c.Blocking && c.Reason.Contains("TITLE is marked \"not an appliance\""));
        Assert.Equal("1\"", r.Sections.Single(x => x.From == "Meter").Size);
    }

    [Fact]
    public void A_block_with_a_load_around_three_ends_is_still_a_fix()
    {
        var s = Example1(); s.Block("TITLE", 200, -100, "BTU", "1000", half: 2000);
        Assert.Contains(s.Run().Checks, c => c.Blocking && c.Reason.StartsWith("Block TITLE holds"));
    }
}
