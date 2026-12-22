namespace KeyPlan.Core.Tests;

/// <summary>QA r4 M1 (old API only, so it compiles on the r3 Core and fails there): the copy-stray row must not send the user to
/// Remove Key Plans, which deletes the copy and everything inside it.</summary>
public class RerunR4OldApiTests
{
    [Fact]
    public void M1_copy_stray_row_never_sends_the_user_to_remove()
    {
        var row = Rerun.CopyStrayRow(new[] { "4711" });
        Assert.DoesNotContain("Remove Key Plans", row);
        Assert.Contains("from this sheet's key plan copy", row);
    }

    [Fact]
    public void m1_key_plan_note_counts_detail_items_too()
    {
        Assert.Contains("detail item", Rerun.StrayNote(new[] { "1" }, "K"));
        Assert.Contains("detail item", Rerun.StrayRow(1));
    }
}
