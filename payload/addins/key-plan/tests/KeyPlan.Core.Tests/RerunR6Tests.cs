namespace KeyPlan.Core.Tests;

/// <summary>QA r6 (CEO stop rule): Remove Key Plans is list-only; a rerun never touches a fill or item that differs from what we
/// drew, with a fingerprint that sees arc edits and parameter-driven labels.</summary>
public class RerunR6Tests
{
    sealed class FakeHost : IRemoveHost
    {
        public readonly Dictionary<string, (string, string)> Views = new();
        public readonly Dictionary<string, string> Fills = new();
        public readonly Dictionary<string, string> Sheets = new();
        public int Deletes;
        public string SheetNumber(string uid) => Sheets.TryGetValue(uid, out var n) ? n : "";
        public (string Name, string Id)? Copy(string uid) => Views.TryGetValue(uid, out var v) ? v : null;
        public string? Fill(string uid) => Fills.TryGetValue(uid, out var f) ? f : null;
        public void Delete(string uid) => Deletes++;
    }

    static FakeHost Host()
    {
        var h = new FakeHost();
        h.Sheets["S1"] = "A101"; h.Sheets["S2"] = "A102"; h.Sheets["S3"] = "A103";
        h.Views["C2"] = ("Key Plan - A102", "202"); h.Fills["F1"] = "101";
        return h;
    }

    static readonly Record[] Recs =
    {
        new() { Sheet = "S1", Fill = "F1", Key = "K" },                       // our fill in the key plan itself
        new() { Sheet = "S2", Copy = "C2", Fill = "F2", Key = "K" },          // a copy that exists
        new() { Sheet = "S3", Copy = "C3", Fill = "F3", Key = "K" },          // a copy the user already deleted
    };

    [Fact]
    public void Remove_lists_and_never_deletes()
    {
        var h = Host();
        var l = Remover.List(Recs, null, h);
        Assert.Equal(0, h.Deletes);
        Assert.Equal(new[] { "A101: fill we drew in the key plan (id 101)", "A102: key plan copy \"Key Plan - A102\" (id 202)" }, l.Select(x => x.ToString()));
        Assert.Equal(new[] { "F1", "C2" }, l.Select(x => x.Uid));
        var msg = Remover.Message(l);
        Assert.Contains("We don't delete anything; select these and press Delete if you want them gone.", msg);
        Assert.Contains("A102: key plan copy \"Key Plan - A102\" (id 202)", msg);
        // one sheet
        Assert.Equal(new[] { "C2" }, Remover.List(Recs, "S2", h).Select(x => x.Uid));
        Assert.Empty(Remover.List(Recs, "S3", h));
        Assert.Equal(0, h.Deletes);
        Assert.Equal("Nothing made by this add-in was found here.", Remover.Message(new List<Listed>()));
    }

    static string Src(string rel)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, rel))) d = d.Parent;
        Assert.NotNull(d);
        return File.ReadAllText(Path.Combine(d!.FullName, rel));
    }

    [Fact]
    public void Remove_command_and_host_list_have_no_delete_call()
    {
        var app = Src("src/KeyPlan.Revit/App.cs");
        int a = app.IndexOf("class RemoveCommand", StringComparison.Ordinal), b = app.IndexOf("class AlwaysAvailable", StringComparison.Ordinal);
        Assert.True(a > 0 && b > a);
        var cmd = app.Substring(a, b - a);
        Assert.DoesNotContain(".Delete(", cmd);
        Assert.DoesNotContain("Transaction(doc", cmd);
        Assert.Contains("TransactionMode.ReadOnly", app.Substring(a - 300, 300));
        var runner = Src("src/KeyPlan.Revit/Runner.cs");
        int r = runner.IndexOf("public static List<Listed> ListOurs", StringComparison.Ordinal);
        Assert.True(r > 0);
        var tail = runner.Substring(r);
        Assert.DoesNotContain("doc.Delete", tail);
        Assert.Contains("throw new InvalidOperationException(\"Remove Key Plans never deletes anything.\")", tail);
    }

    static Rerun.Edge L(double x0, double y0, double x1, double y1) => new() { Kind = "line", Points = { new P3(x0, y0), new P3(x1, y1) } };
    static Rerun.Edge Arc(double x0, double y0, double x1, double y1, double mx, double my, double cx, double cy, double r) =>
        new() { Kind = "arc", Points = { new P3(x0, y0), new P3(x1, y1), new P3(mx, my), new P3(cx, cy) }, Radius = r };

    // A 10 x 10 square; the top edge straight, bulged out, bulged in (same ends).
    static readonly Rerun.Edge[] Square = { L(0, 0, 10, 0), L(10, 0, 10, 10), L(10, 10, 0, 10), L(0, 10, 0, 0) };
    static Rerun.Edge[] Top(Rerun.Edge e) => new[] { Square[0], Square[1], e, Square[3] };

    [Fact]
    public void M1_arc_edit_with_same_ends_changes_the_shape_sig()
    {
        string straight = Rerun.ShapeSig(new[] { Square });
        string outward = Rerun.ShapeSig(new[] { Top(Arc(10, 10, 0, 10, 5, 12, 5, 4.75, 7.25)) });
        string inward = Rerun.ShapeSig(new[] { Top(Arc(10, 10, 0, 10, 5, 8, 5, 15.25, 7.25)) });
        Assert.Equal(straight, Rerun.ShapeSig(new[] { Square.ToArray() }));
        Assert.NotEqual(straight, outward);
        Assert.NotEqual(straight, inward);
        Assert.NotEqual(outward, inward);
        Assert.Equal(32, straight.Length);
    }

    [Fact]
    public void M1_rerun_with_arc_edited_fill_is_check_with_no_write()
    {
        string sig0 = Rerun.ShapeSig(new[] { Square });
        string sigArc = Rerun.ShapeSig(new[] { Top(Arc(10, 10, 0, 10, 5, 12, 5, 4.75, 7.25)) });
        var rec = new Record { Sheet = "S2", Copy = "C2", Viewport = "V2", Fill = "F", FillHash = "h1", FillSig = sig0, Key = "K" };
        var arcEdited = new Found { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = "h1", CurrentFillSig = sigArc };
        var writes = new[] { Act.Create, Act.Draw };
        foreach (var newHash in new[] { "h1", "h2", "" })
        {
            var a = Rerun.Decide(rec, arcEdited, newHash, true, false, "K");
            Assert.Equal(newHash == "h1" ? Act.KeepEdited : Act.ShownChanged, a);
            Assert.DoesNotContain(a, writes);
            Assert.Equal(Status.Check, Rerun.Final(Status.Done, a));
        }
        // reference sheet (our fill in the key plan itself) too
        Assert.Equal(Act.KeepEdited, Rerun.Decide(new Record { Sheet = "S1", Fill = "F", FillHash = "h1", FillSig = sig0, Key = "K" },
            new Found { FillExists = true, CurrentFillHash = "h1", CurrentFillSig = sigArc }, "h1", true, true, "K"));
        // unreadable shape now = changed
        Assert.True(Rerun.FillEdited(rec, "h1", "", ""));
        // QA r7 M1: unchanged shape, changed shown area = Check (never replaced)
        Assert.Equal(Act.ShownChanged, Rerun.Decide(rec, new Found { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = "h1", CurrentFillSig = sig0 }, "h2", true, false, "K"));
        // an older record has no FillSig: compared on FillHash only, as before
        var old = Record.Parse("S2|C2|V2|F|h1|c|0|K|T|=F~x|n")!;
        Assert.Equal("", old.FillSig);
        Assert.False(Rerun.FillEdited(old, "h1", "T", sigArc));
        Assert.Equal(sig0, Record.Parse(rec.Serialize())!.FillSig);
    }

    static Item I(string uid, string id, string kind, string sig, bool hatch = false) => new() { Uid = uid, Id = id, Kind = kind, Sig = sig, Hatch = hatch };

    [Fact]
    public void M1_arc_edited_carried_hatch_and_M2_relabelled_symbol_are_check_rows()
    {
        string hatch0 = Rerun.Fingerprint(new[] { "OST_FilledRegion", "g" + Rerun.ShapeSig(new[] { Square }) });
        string hatchArc = Rerun.Fingerprint(new[] { "OST_FilledRegion", "g" + Rerun.ShapeSig(new[] { Top(Arc(10, 10, 0, 10, 5, 8, 5, 15.25, 7.25)) }) });
        static string Sym(string zone) => Rerun.Fingerprint(new[] { "OST_GenericAnnotation", "b0;0" }.Concat(Rerun.ParamParts(new[] { (-1002001L, "x"), (77L, zone) })));
        Assert.NotEqual(hatch0, hatchArc);
        Assert.NotEqual(Sym("ZONE A"), Sym("ZONE B"));
        Assert.Equal(Rerun.ParamParts(new[] { (2L, "b"), (1L, "a") }), Rerun.ParamParts(new[] { (1L, "a"), (2L, "b") }));
        var atCopy = new[] { I("F", "2", "filled region", "f0", true), I("hatch", "4", "filled region", hatch0, true), I("zone", "5", "annotation symbol", Sym("ZONE A")) };
        var rec = new Record { Sheet = "S2", Copy = "C2", Fill = "F", Key = "K", Owned = Record.Snapshot(atCopy), OwnedKnown = true };
        var now = new[] { atCopy[0], I("hatch", "4", "filled region", hatchArc, true), I("zone", "5", "annotation symbol", Sym("ZONE B")) };
        var ed = Rerun.EditedItems(now, rec);
        Assert.Equal(new[] { "hatch", "zone" }, ed.Select(i => i.Uid));
        Assert.Empty(Rerun.CarriedHatches(now, rec));
        Assert.Equal("This sheet's key plan copy holds 2 items not as we made them (filled region 4 differs from what we drew, annotation symbol 5 differs from what we drew). We never change or delete them.",
            Rerun.UserItemsRow(Rerun.UserItems(now, rec), ed, new List<string>()));
        Assert.Equal(Status.Check, Rerun.WithStray(Status.Done, ed.Count));
    }

    [Fact]
    public void Deleted_copy_row_says_the_record_is_dropped()
    {
        Assert.Equal("What we made for A102 earlier was deleted, so we forgot it and treat this sheet as new.", Rerun.CopyGoneRow("A102"));
        // with the record dropped the sheet is new: a copy is made
        Assert.Equal(Act.Create, Rerun.Decide(null, new Found(), "h1", true, false, "K"));
    }
}
