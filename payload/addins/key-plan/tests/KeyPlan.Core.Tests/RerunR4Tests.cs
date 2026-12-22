namespace KeyPlan.Core.Tests;

/// <summary>QA r4 M1/m1 (r6: Remove never deletes): a copy holding anything we did not make is a Check row; every item is named.</summary>
public class RerunR4Tests
{
    static Item I(string uid, string id, string kind, bool hatch = false) => new Item { Uid = uid, Id = id, Kind = kind, Hatch = hatch, Sig = "s-" + uid };

    static Record Made() => new Record { Sheet = "S2", Copy = "C2", Viewport = "V2", Fill = "F", Key = "K", Owned = "crop~s-crop,F~s-F,keyText~s-keyText,carriedHatch~s-carriedHatch", OwnedKnown = true }; // QA r5 M1: with fingerprints

    [Fact]
    public void M1_copy_with_only_our_elements_is_removed()
    {
        var rec = Made();
        var now = new[] { I("crop", "1", "element"), I("F", "2", "filled region", true), I("keyText", "3", "text note"), I("carriedHatch", "4", "filled region", true) };
        Assert.Empty(Rerun.UserItems(now, rec));
        Assert.False(T.NotAsMade(now, 0, rec));
    }

    [Fact]
    public void M1_user_text_and_hatch_in_copy_keep_it_and_are_named()
    {
        var rec = Made();
        var now = new[] { I("F", "2", "filled region", true), I("userText", "123", "text note"), I("userItem", "456", "detail item", true) };
        Assert.True(T.NotAsMade(now, 0, rec));
        var user = Rerun.UserItems(now, rec);
        Assert.Equal(new[] { "userText", "userItem" }, user.Select(u => u.Uid));
        var row = Rerun.UserItemsRow(user, new List<string>());
        Assert.Contains("2 items not as we made them (text note 123 added, detail item 456 added)", row);
        Assert.Contains("never change or delete", row);
        Assert.DoesNotContain("use Remove", row);
    }

    [Fact]
    public void M1_dependent_view_keeps_the_copy()
    {
        var rec = Made();
        Assert.True(T.NotAsMade(new[] { I("F", "2", "filled region", true) }, 1, rec));
        Assert.Contains("dependent view Key Plan - A102 - Dependent 1 (id 9)", Rerun.UserItemsRow(new List<Item>(), new[] { "Key Plan - A102 - Dependent 1 (id 9)" }));
    }

    [Fact]
    public void M1_old_record_without_snapshot_treats_everything_but_our_fill_as_the_users()
    {
        var rec = Record.Parse(new Record { Sheet = "S", Copy = "C", Fill = "F", Key = "K" }.Serialize().Replace("|", "!").Split('!').Take(9).Aggregate((a, b) => a + "|" + b))!;
        Assert.False(rec.OwnedKnown);
        var now = new[] { I("F", "2", "filled region", true), I("dup", "3", "text note") };
        Assert.True(T.NotAsMade(now, 0, rec));
        Assert.Empty(Rerun.CarriedHatches(now, rec));
    }

    [Fact]
    public void M1_snapshot_round_trips_and_empty_snapshot_stays_known()
    {
        var r = Record.Parse(Made().Serialize())!;
        Assert.True(r.OwnedKnown);
        Assert.Equal(new[] { "crop", "F", "keyText", "carriedHatch" }.OrderBy(x => x), r.OwnedSet().OrderBy(x => x));
        var e = Record.Parse(new Record { Sheet = "S", OwnedKnown = true }.Serialize())!;
        Assert.True(e.OwnedKnown);
        Assert.Empty(e.OwnedSet());
        var old = Record.Parse(new Record { Sheet = "S" }.Serialize())!;
        Assert.False(old.OwnedKnown);
        // a clone saved again keeps the snapshot
        Assert.Equal(Made().Serialize(), Record.Parse(Made().Clone().Serialize())!.Serialize());
    }

    [Fact]
    public void m1_carried_hatches_of_any_hatch_kind_are_check_but_ours_to_delete()
    {
        var rec = Made();
        var now = new[] { I("F", "2", "filled region", true), I("carriedHatch", "4", "detail item", true), I("keyText", "3", "text note") };
        Assert.Equal(new[] { "carriedHatch" }, Rerun.CarriedHatches(now, rec).Select(i => i.Uid));
        Assert.False(T.NotAsMade(now, 0, rec));
        Assert.Equal(Status.Check, Rerun.WithStray(Status.Done, 1));
        Assert.True(Rerun.HatchCategory("OST_DetailComponents"));
        Assert.True(Rerun.HatchCategory("OST_IOSDetailGroups"));
        Assert.False(Rerun.HatchCategory("OST_TextNotes"));
        Assert.Equal("text note", Rerun.Kind("OST_TextNotes", "Text Notes"));
        Assert.Equal("spot elevations", Rerun.Kind("OST_SpotElevations", "Spot Elevations"));
        Assert.Equal("element", Rerun.Kind("", ""));
    }
}
