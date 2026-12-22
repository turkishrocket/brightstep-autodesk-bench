namespace KeyPlan.Core.Tests;

/// <summary>QA r2 M1 (stray fills in the key plan), m1 (old sheet names the new one), m3 (a type change is an edit).</summary>
public class RerunR2Tests
{
    [Fact]
    public void M1_a_region_in_the_key_plan_we_did_not_record_is_stray()
    {
        var recs = new[]
        {
            new Record { Sheet = "S1", Fill = "ourRef", Key = "K" },                         // key plan's own sheet: ours
            new Record { Sheet = "S2", Copy = "C2", Viewport = "V2", Fill = "inCopy", Key = "K" }, // fill in a copy, not in the key plan
        };
        Assert.Empty(Rerun.StrayFills(new[] { "ourRef" }, recs));
        Assert.Equal(new[] { "userHatch" }, Rerun.StrayFills(new[] { "ourRef", "userHatch" }, recs));
        // Our fill carried over by a user duplicate: same mark but a new element, never in a record.
        Assert.Equal(new[] { "dupOfOurs" }, Rerun.StrayFills(new[] { "dupOfOurs" }, Array.Empty<Record>()));
        Assert.Equal(new[] { "inCopy" }, Rerun.StrayFills(new[] { "inCopy" }, recs));
    }

    [Fact]
    public void M1_stray_fill_makes_every_done_row_check_and_names_it()
    {
        Assert.Equal(Status.Check, Rerun.WithStray(Status.Done, 1));
        Assert.Equal(Status.Skipped, Rerun.WithStray(Status.Skipped, 2));
        Assert.Equal(Status.Done, Rerun.WithStray(Status.Done, 0));
        var note = Rerun.StrayNote(new[] { "123456" }, "Key Plan L1");
        Assert.Contains("123456", note);
        Assert.Contains("Key Plan L1", note);
        Assert.Contains("never delete", note);
        Assert.Contains("2 filled regions", Rerun.StrayRow(2));
    }

    [Fact]
    public void M1_fuzz_no_done_with_any_stray()
    {
        var r = new Random(52031);
        for (int i = 0; i < 5000; i++)
        {
            int n = r.Next(0, 3);
            var planned = (Status)r.Next(0, 3);
            var s = Rerun.WithStray(planned, n);
            if (n > 0) Assert.NotEqual(Status.Done, s);
            if (planned != Status.Done) Assert.Equal(planned, s);
        }
    }

    [Fact]
    public void M1r2_old_reference_sheet_names_where_the_key_plan_is_now()
    {
        var oldRef = new Record { Sheet = "A", Fill = "F", FillHash = "h1", Key = "K" };
        var f = new Found { FillExists = true, CurrentFillHash = "h1", KeyPlanSheet = "A200" };
        Assert.Equal(Act.SheetChanged, Rerun.Decide(oldRef, f, "h2", false, false, "K"));
        var said = Rerun.Changed(oldRef, f, false);
        Assert.Contains("A200", said);
        Assert.Contains("Remove Key Plans on this sheet", said);
    }

    [Fact]
    public void M3_a_type_change_on_our_fill_is_kept_on_rerun()
    {
        var rec = new Record { Sheet = "S", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h1", Key = "K", FillType = "T1" };
        var f = new Found { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = "h1", CurrentFillType = "T2" };
        Assert.Equal(Act.KeepEdited, Rerun.Decide(rec, f, "h1", false, false, "K"));
        Assert.Equal(Act.ShownChanged, Rerun.Decide(rec, f, "h2", false, false, "K"));
        f.CurrentFillType = "T1";
        Assert.Equal(Act.ShownChanged, Rerun.Decide(rec, f, "h2", false, false, "K"));
        // An older record has no type: the shape alone decides.
        var old = rec.Clone(); old.FillType = "";
        f.CurrentFillType = "T2";
        Assert.Equal(Act.ShownChanged, Rerun.Decide(old, f, "h2", false, false, "K"));
        // Round trip keeps the type; an r1 line (8 fields) parses with none.
        Assert.Equal("T1", Record.Parse(rec.Serialize())!.FillType);
        Assert.Equal("", Record.Parse("S|C|V|F|h1||0|K")!.FillType);
    }
}
