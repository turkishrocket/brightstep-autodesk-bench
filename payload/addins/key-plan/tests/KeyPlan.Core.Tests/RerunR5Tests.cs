namespace KeyPlan.Core.Tests;

/// <summary>QA r5 M1/m1: an element we put in a copy is ours only while its content fingerprint is the one recorded at copy time.
/// Edited, unknown or unreadable = the user's: the copy is not deleted and each item is named.</summary>
public class RerunR5Tests
{
    static Item I(string uid, string id, string kind, string sig, bool hatch = false, string role = "") => new Item { Uid = uid, Id = id, Kind = kind, Hatch = hatch, Sig = sig, Role = role };

    static readonly Item[] AtCopy = { I("crop", "1", "element", "c0"), I("F", "2", "filled region", "f0", true, "fill"), I("keyText", "3", "text note", "t0"), I("carriedHatch", "4", "filled region", "h0", true) };

    static Record Made() => new Record { Sheet = "S2", Copy = "C2", Viewport = "V2", Fill = "F", FillHash = "fh", Key = "K", Owned = Record.Snapshot(AtCopy), OwnedKnown = true, KeyNotes = "n0" };

    [Fact]
    public void M1_unchanged_copy_is_removed()
    {
        var rec = Record.Parse(Made().Serialize())!;
        Assert.Empty(Rerun.EditedItems(AtCopy, rec));
        Assert.False(T.NotAsMade(AtCopy, 0, rec));
    }

    [Fact]
    public void M1_edited_carried_text_keeps_the_copy_and_is_named()
    {
        var rec = Made();
        var now = new[] { AtCopy[0], AtCopy[1], I("keyText", "3", "text note", "t1-bold"), AtCopy[3] };
        Assert.True(T.NotAsMade(now, 0, rec));
        var ed = Rerun.EditedItems(now, rec);
        Assert.Equal(new[] { "keyText" }, ed.Select(i => i.Uid));
        Assert.Equal("This sheet's key plan copy holds 1 item not as we made it (text note 3 differs from what we drew). We never change or delete them.",
            Rerun.UserItemsRow(Rerun.UserItems(now, rec), ed, new List<string>()));
    }

    [Fact]
    public void M1_reshaped_carried_hatch_keeps_the_copy_and_is_no_longer_a_carried_hatch()
    {
        var rec = Made();
        var now = new[] { AtCopy[0], AtCopy[1], AtCopy[2], I("carriedHatch", "4", "filled region", "h1", true) };
        Assert.True(T.NotAsMade(now, 0, rec));
        Assert.Empty(Rerun.CarriedHatches(now, rec));
        Assert.Equal(new[] { "carriedHatch" }, Rerun.EditedItems(now, rec).Select(i => i.Uid));
    }

    [Fact]
    public void M1_unreadable_fingerprint_either_side_keeps_the_copy()
    {
        var rec = Made();
        var now = new[] { AtCopy[0], AtCopy[1], I("keyText", "3", "text note", ""), AtCopy[3] };
        Assert.True(T.NotAsMade(now, 0, rec));
        var rec2 = Made(); rec2.Owned = "crop~c0,F~f0,keyText~,carriedHatch~h0";
        Assert.True(T.NotAsMade(AtCopy, 0, rec2));
        var r4 = Made(); r4.Owned = "crop,F,keyText,carriedHatch"; // r4 record: no fingerprints = unknown
        Assert.True(T.NotAsMade(AtCopy, 0, r4));
    }

    [Fact]
    public void M1_our_fill_edited_keeps_the_copy_and_says_so()
    {
        var rec = Made();
        Assert.True(T.NotAsMade(AtCopy, 0, rec, fillEdited: true));
        // our fill's own fingerprint is never compared (it may be redrawn after the snapshot); FillEdited decides
        Assert.Empty(Rerun.EditedItems(new[] { I("F", "2", "filled region", "f9", true, "fill") }, rec));
        Assert.Contains("differs from what we drew", Rerun.Say(Act.KeepEdited, "A101"));
    }

    [Fact]
    public void M1_added_and_changed_items_both_named()
    {
        var rec = Made();
        var now = new[] { AtCopy[0], AtCopy[1], I("keyText", "3", "text note", "t1"), AtCopy[3], I("mine", "9", "dimension", "d") };
        var line = Rerun.UserItemsRow(Rerun.UserItems(now, rec), Rerun.EditedItems(now, rec), new List<string>());
        Assert.Contains("2 items not as we made them (dimension 9 added, text note 3 differs from what we drew)", line);
    }

    [Fact]
    public void M1_fingerprint_is_stable_and_null_part_is_unreadable()
    {
        Assert.Equal(Rerun.Fingerprint(new[] { "a", "b" }), Rerun.Fingerprint(new[] { "a", "b" }));
        Assert.NotEqual(Rerun.Fingerprint(new[] { "a", "b" }), Rerun.Fingerprint(new[] { "ab", "" }));
        Assert.Equal(32, Rerun.Fingerprint(new[] { "a" }).Length);
        Assert.Equal("", Rerun.Fingerprint(new string?[] { "a", null }));
    }

    [Fact]
    public void m1_key_notes_hash_ignores_our_fill_and_detects_a_changed_label()
    {
        var key0 = new[] { I("lbl", "1", "text note", "A"), I("ourFill", "2", "filled region", "f0", true, "fill") };
        var keyFillRedrawn = new[] { I("lbl", "1", "text note", "A"), I("ourFill2", "5", "filled region", "f1", true, "fill") };
        var keyRenamed = new[] { I("lbl", "1", "text note", "B"), I("ourFill", "2", "filled region", "f0", true, "fill") };
        string h0 = Rerun.NotesHash(key0);
        Assert.Equal(h0, Rerun.NotesHash(keyFillRedrawn));
        Assert.NotEqual(h0, Rerun.NotesHash(keyRenamed));
        Assert.Equal("?", Rerun.NotesHash(new[] { I("lbl", "1", "text note", "") }));
        var rec = Made(); rec.KeyNotes = h0;
        Assert.False(Rerun.KeyNotesChanged(rec, h0));
        Assert.True(Rerun.KeyNotesChanged(rec, Rerun.NotesHash(keyRenamed)));
        Assert.True(Rerun.KeyNotesChanged(rec, "?"));
        var old = Made(); old.KeyNotes = "";
        Assert.False(Rerun.KeyNotesChanged(old, "x"));
        var reference = Made(); reference.Copy = "";
        Assert.False(Rerun.KeyNotesChanged(reference, "x"));
        Assert.Equal("Key plan notes changed since the copies were made. To refresh, delete the old copies (Remove Key Plans selects them) and Run.", Rerun.KeyNotesRow);
        Assert.Equal(h0, Record.Parse(new Record { Sheet = "S", KeyNotes = h0, OwnedKnown = true }.Serialize())!.KeyNotes);
    }
}
