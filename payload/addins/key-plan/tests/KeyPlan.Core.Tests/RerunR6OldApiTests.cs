namespace KeyPlan.Core.Tests;

/// <summary>QA r6 m1 + stop rule, old API only (compiles on the r5 Core and fails there): rows never claim the user changed
/// something (Revit can change a dimension value or a box too), and never send the user to a Remove that deletes.</summary>
public class RerunR6OldApiTests
{
    [Fact]
    public void m1_wording_is_neutral()
    {
        Assert.DoesNotContain("You edited", Rerun.Say(Act.KeepEdited, "A102"));
        Assert.Contains("differs from what we drew", Rerun.Say(Act.KeepEdited, "A102"));
        var row = Rerun.UserItemsRow(new List<Item>(), new List<Item> { new Item { Uid = "t", Id = "3", Kind = "dimension" } }, new List<string>());
        Assert.DoesNotContain("you changed", row);
        Assert.DoesNotContain("Remove Key Plans leaves", row);
    }

    [Fact]
    public void stop_rule_rows_do_not_promise_a_deleting_remove()
    {
        Assert.DoesNotContain("Remove and Run", Rerun.KeyNotesRow);
        Assert.DoesNotContain("then use Remove Key Plans and Run", Rerun.StrayNote(new[] { "1" }, "K"));
    }
}
