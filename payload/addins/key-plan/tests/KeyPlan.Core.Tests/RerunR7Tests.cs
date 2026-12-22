using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using KeyPlan.Core;
using Xunit;
using Record = KeyPlan.Core.Record;

// QA r7 M1 (CEO, final): the add-in never deletes or replaces any element. Written against names only (Enum/ToString), so
// it compiles on the old Core and fails there.
public class RerunR7Tests
{
    static Found All(string cur) => new() { CopyExists = true, ViewportExists = true, FillExists = true, CurrentFillHash = cur };

    [Fact]
    public void No_act_deletes_or_replaces()
    {
        var names = Enum.GetNames(typeof(Act));
        Assert.DoesNotContain("Replace", names);
        Assert.DoesNotContain("DeleteOurFill", names);
    }

    [Fact]
    public void Existing_fill_changed_area_is_check_not_redrawn()
    {
        var rec = new Record { Sheet = "S", Copy = "C", Viewport = "V", Fill = "F", FillHash = "h1", Key = "K" };
        foreach (var newHash in new[] { "h2", "" })
        {
            var a = Rerun.Decide(rec, All("h1"), newHash, true, false, "K");
            Assert.Equal("ShownChanged", a.ToString());
            Assert.Equal(Status.Check, Rerun.Final(Status.Done, a));
            Assert.Contains("delete it, then Run", Rerun.Say(a, "A102"));
        }
        Assert.Equal("Keep", Rerun.Decide(rec, All("h1"), "h1", true, false, "K").ToString());
    }

    [Fact]
    public void Fuzz_decide_never_returns_a_deleting_act()
    {
        var r = new Random(7071);
        for (int i = 0; i < 20000; i++)
        {
            Record? rec = r.Next(4) == 0 ? null : new Record { Sheet = "S", Copy = r.Next(3) == 0 ? "" : "C", Viewport = "V", Fill = r.Next(3) == 0 ? "" : "F", FillHash = "h1", FillSig = r.Next(2) == 0 ? "" : "s", FillType = "T", Key = "K", RemovedByUser = r.Next(5) == 0 };
            var f = new Found { CopyExists = r.Next(2) == 0, ViewportExists = r.Next(2) == 0, FillExists = r.Next(2) == 0, CurrentFillHash = new[] { "h1", "x" }[r.Next(2)], CurrentFillSig = new[] { "s", "t", "" }[r.Next(3)], CurrentFillType = new[] { "T", "U" }[r.Next(2)] };
            var a = Rerun.Decide(rec, f, new[] { "h1", "h2", "" }[r.Next(3)], r.Next(2) == 0, r.Next(3) == 0, "K").ToString();
            Assert.NotEqual("Replace", a);
            Assert.NotEqual("DeleteOurFill", a);
            if (f.FillExists && rec != null && rec.Fill.Length > 0) Assert.NotEqual("Draw", a); // never a second fill beside ours
        }
    }

    [Fact]
    public void Host_code_has_no_delete_except_duplicates_in_a_fresh_copy()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src/KeyPlan.Revit"))) d = d.Parent;
        Assert.NotNull(d);
        int deletes = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(d!.FullName, "src"), "*.cs", SearchOption.AllDirectories))
            deletes += Regex.Matches(File.ReadAllText(file), @"doc\.Delete\(").Count;
        Assert.Equal(1, deletes); // Host.cs: duplicate detailing inside a copy made in this same run
        Assert.Contains("PlacedAgainRow", File.ReadAllText(Path.Combine(d.FullName, "src/KeyPlan.Revit/Runner.cs")));
    }
}
