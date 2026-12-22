namespace KeyPlan.Core.Tests;

/// <summary>QA r2 m1/m2 wording: these use only the r1 API, so they compile (and fail) on the old dist Core.</summary>
public class RerunR2OldApiTests
{
    [Fact]
    public void M1r2_new_reference_sheet_names_the_sheet_to_remove_on()
    {
        var f = new Found { KeyFillFromSheet = "A100" };
        Assert.Contains("Remove Key Plans on A100", Rerun.Changed(null, f, true));
    }

    [Fact]
    public void M2r2_reference_sheet_message_does_not_claim_the_copy_is_still_there()
    {
        var withCopy = new Record { Sheet = "B", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h1", Key = "K" };
        var said = Rerun.Changed(withCopy, new Found(), true);
        Assert.DoesNotContain("as well as the copy", said);
        Assert.Contains("held a copy we placed", said);
        Assert.Contains("Remove Key Plans on this sheet", said);
    }
}
