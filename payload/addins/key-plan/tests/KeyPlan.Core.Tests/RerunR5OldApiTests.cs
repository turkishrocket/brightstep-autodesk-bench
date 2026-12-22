namespace KeyPlan.Core.Tests;

/// <summary>QA r5 M1/m1, old API only (compiles on the r4 Core and fails there).</summary>
public class RerunR5OldApiTests
{
    [Fact]
    public void M1_carried_item_with_no_recorded_fingerprint_is_not_ours_to_delete()
    {
        // An r4 snapshot names the text but holds no fingerprint: we can't prove it is unchanged, so the copy stays.
        var rec = new Record { Sheet = "S", Copy = "C", Fill = "F", Key = "K", Owned = "F,keyText", OwnedKnown = true };
        var now = new[] { new Item { Uid = "F", Id = "2", Kind = "filled region", Hatch = true }, new Item { Uid = "keyText", Id = "3", Kind = "text note" } };
        Assert.True(T.NotAsMade(now, 0, rec));
    }

    [Fact]
    public void m1_key_notes_fingerprint_survives_the_record()
    {
        var r = Record.Parse("S|C|V|F|h|c|0|K|T|=F~x|NOTES123")!;
        Assert.Contains("NOTES123", r.Serialize());
    }
}
