namespace KeyPlan.Core.Tests;

/// <summary>QA r3 M1: a user region carried into (or drawn in) our copy makes that row Check on every later run, never Done.</summary>
public class RerunR3Tests
{
    [Fact]
    public void M1_run2_no_key_stray_but_copy_holds_one_is_not_done()
    {
        // Run 1 copied the key plan while it held a user hatch; the user deleted it from the key plan; run 2: copy unchanged.
        var rec = new Record { Sheet = "S2", Copy = "C2", Viewport = "V2", Fill = "ourFill", FillHash = "h", Key = "K" };
        var found = new Found { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = "h" };
        var act = Rerun.Decide(rec, found, "h", false, false, "K");
        Assert.Equal(Act.Keep, act);
        var keyStrays = Rerun.StrayFills(Array.Empty<string>(), new[] { rec });
        var copyStrays = Rerun.CopyStrays(new[] { "ourFill", "carriedUserHatch" }, rec);
        Assert.Equal(new[] { "carriedUserHatch" }, copyStrays);
        var s = Rerun.WithStray(Rerun.WithStray(Rerun.Final(Status.Done, act), keyStrays.Count), copyStrays.Count);
        Assert.NotEqual(Status.Done, s);
        Assert.Equal(Status.Check, s);
    }

    [Fact]
    public void M1_only_the_recorded_fill_is_ours_in_a_copy()
    {
        var rec = new Record { Sheet = "S2", Copy = "C2", Fill = "ourFill" };
        Assert.Empty(Rerun.CopyStrays(new[] { "ourFill" }, rec));
        Assert.Empty(Rerun.CopyStrays(Array.Empty<string>(), rec));
        Assert.Equal(new[] { "userDrawn" }, Rerun.CopyStrays(new[] { "userDrawn" }, new Record { Copy = "C2" })); // no fill recorded
        Assert.Equal(new[] { "a", "b" }, Rerun.CopyStrays(new[] { "a", "ourFill", "b", "a" }, rec));
        var row = Rerun.CopyStrayRow(new[] { "4711" });
        Assert.Contains("4711", row);
        Assert.Contains("never delete", row);
        Assert.Contains("delete it from this sheet's key plan copy", row); // QA r4 M1: never sends the user to Remove
        Assert.Contains("delete the copies (Remove Key Plans selects them) and Run", Rerun.StrayNote(new[] { "1" }, "K"));
    }
}
