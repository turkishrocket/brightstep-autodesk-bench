using System.IO.Compression;
using System.Text;
using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Core.Tests;

public class SinceExportTests
{
    static (World w, LinkDoc l, List<Elem> lv, List<HostCopy> c) Setup()
    {
        var w = new World(); var l = w.Link("Arch.rvt", World.T(10, 500, -300, 0));
        var lv = Enumerable.Range(0, 4).Select(k => w.Src(l, Kind.Level, "Level " + k, Pose.Level(12 * k))).ToList();
        var c = lv.Take(3).Select(s => w.CopyOf(l, s)).ToList();
        return (w, l, lv, c);
    }

    [Fact]
    public void Rerun_with_no_change_gives_no_rows()
    {
        var (w, _, _, _) = Setup();
        var rec = w.Remember();
        Assert.Empty(Since.Compare(rec, w.Run()));
    }

    [Fact]
    public void Each_event_type_gives_exactly_one_row()
    {
        var (w, l, lv, c) = Setup();
        var extraSrc = w.Src(l, Kind.Grid, "A", Pose.Line(new Vec3(0, 0, 0), new Vec3(0, 50, 0)));
        var extra = w.CopyOf(l, extraSrc);
        var rec = w.Remember();
        // Lost monitor: copy 0 stops monitoring (element still here)
        w.In.Copies.Remove(c[0]); w.In.StillHere[c[0].UniqueId] = c[0].Name;
        // Source deleted: level 1
        l.Elements!.Remove(lv[1]);
        // Status changed: level 2 moved
        lv[2].MoveInHost(l, new Vec3(0, 0, 0.5));
        // Started monitoring: a new copy of level 3
        w.CopyOf(l, lv[3]);
        // New not copied: a new grid in the link
        w.Src(l, Kind.Grid, "B", Pose.Line(new Vec3(40, 0, 0), new Vec3(40, 50, 0)));
        var res = w.Run();
        var rows = Since.Compare(rec, res);
        Assert.Single(rows, r => r.Event == "Lost monitor");
        Assert.Single(rows, r => r.Event == "Source deleted");
        Assert.Single(rows, r => r.Event == "Status changed");
        Assert.Single(rows, r => r.Event == "Started monitoring");
        Assert.Single(rows, r => r.Event == "New not copied" && r.Name == "B");
        Assert.Equal(5, rows.Count);
        var lost = res.Rows.Single(r => r.HostUid == c[0].UniqueId);
        Assert.Equal(Status.Check, lost.Status); Assert.Equal(Reasons.NoLongerMonitored, lost.Reason);
        // next run with nothing new: no rows again, and the lost monitor is reported once, not stored again (QA r1 m5)
        var rec2 = w.Remember();
        var res2 = w.Run();
        Assert.Empty(Since.Compare(rec2, res2));
        Assert.DoesNotContain(res2.Rows, r => r.HostUid == c[0].UniqueId);
        Assert.Equal(Status.Changed, res2.Rows.Single(r => r.HostUid == c[1].UniqueId).Status);
    }

    [Fact]
    public void Moved_again_with_same_status_is_one_Moved_row()
    {
        var (w, l, lv, _) = Setup();
        w.Remember();
        lv[0].MoveInHost(l, new Vec3(0, 0, 0.5));
        var rec = w.Remember();
        lv[0].MoveInHost(l, new Vec3(0, 0, 0.5));
        var rows = Since.Compare(rec, w.Run());
        Assert.Equal("Moved", Assert.Single(rows).Event);
    }

    [Fact]
    public void Record_from_another_model_is_ignored_with_a_note()
    {
        var (w, _, _, _) = Setup();
        var text = RunRecord.From(w.Run(), "other-guid", "d", "u").Serialize();
        Assert.Null(Since.Usable(text, "model-guid", out var note)); Assert.Equal(Since.OtherModel, note);
        Assert.NotNull(Since.Usable(text, "OTHER-GUID", out note)); Assert.Equal("", note);
        Assert.Null(Since.Usable("garbage", "x", out note)); Assert.Equal(Since.Unreadable, note);
        Assert.Null(Since.Usable("", "x", out note)); Assert.Equal(Since.NoRecord, note);
    }

    [Fact]
    public void Record_round_trips_odd_names()
    {
        var w = new World(); var l = w.Link("A.rvt", Xform.Identity);
        var s = w.Src(l, Kind.Grid, "A\\t\tB\nC", Pose.ArcGrid(new Vec3(1.1, 2.2, 0), 3.3, new Vec3(4.4, 2.2, 0), new Vec3(1.1, 5.5, 0)));
        w.CopyOf(l, s);
        var rec = RunRecord.From(w.Run(), "g", "2026-12-22", "me\tyou");
        var back = RunRecord.Parse(rec.Serialize());
        Assert.Equal(rec.Serialize(), back.Serialize());
        Assert.Equal("A\\t\tB\nC", back.Rows[0].HostName); Assert.Equal("me\tyou", back.User);
        Assert.Equal(7, back.Rows[0].CopyPose.Length);
        Assert.Throws<FormatException>(() => RunRecord.Parse(rec.Serialize().Replace("\tGrid\t", "\tWall\t")));
    }

    static ReportInput Input()
    {
        var (w, l, lv, _) = Setup();
        w.Remember();
        lv[0].MoveInHost(l, new Vec3(0, 0, 0.5));
        var rec = w.Remember();
        lv[1].Name = "L01";
        var res = w.Run();
        return new ReportInput { ProjectName = "Tower: A/B", ModelFile = "Str.rvt", When = new DateTime(2026, 12, 22, 9, 30, 0), Result = res, Since = Since.Compare(rec, res), LastRunDate = rec.Date };
    }

    [Fact]
    public void Workbook_has_the_five_sheets_and_the_pairs()
    {
        var i = Input();
        using var ms = new MemoryStream();
        Xlsx.Write(ms, Export.Sheets(i));
        ms.Position = 0;
        using var z = new ZipArchive(ms);
        var wb = new StreamReader(z.GetEntry("xl/workbook.xml")!.Open()).ReadToEnd();
        foreach (var n in new[] { "Summary", "Pairs", "Not copied", "Since last run", "Settings" }) Assert.Contains("name=\"" + n + "\"", wb);
        var pairs = new StreamReader(z.GetEntry("xl/worksheets/sheet2.xml")!.Open()).ReadToEnd();
        Assert.Contains("Renamed in the link: &apos;Level 1&apos; -&gt; &apos;L01&apos;".Replace("&apos;", "'"), pairs);
        Assert.Equal(Report.PairColumns.Length, Report.PairRows(i.Result)[0].Length);
        Assert.Equal("Tower_ A_B copy monitor 2026-12-22", Report.FileStem(i.ProjectName, i.When));
    }

    [Fact]
    public void Pdf_lists_changed_and_check_rows_only()
    {
        var i = Input();
        var rows = Pdf.TableRows(i);
        Assert.Equal(i.Result.Rows.Count(r => r.Status != Status.Ok), rows.Count);
        var bytes = Pdf.Build(i);
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text); Assert.Contains("Page 1 of 1", text); Assert.EndsWith("%%EOF\n", text);
    }

    [Fact]
    public void Speed_200_levels_and_grids_and_3000_fixtures_over_6_links()
    {
        var w = new World();
        var rnd = new Random(7);
        for (int k = 0; k < 6; k++)
        {
            var l = w.Link("L" + k + ".rvt", World.T(rnd.NextDouble() * 360, 1e6 * rnd.NextDouble(), 1e6 * rnd.NextDouble(), 0));
            for (int j = 0; j < 17; j++) w.CopyOf(l, w.Src(l, Kind.Level, "Lv" + j, Pose.Level(11 * j)));
            for (int j = 0; j < 17; j++) w.CopyOf(l, w.Src(l, Kind.Grid, "G" + j, Pose.Line(new Vec3(21 * j, 0, 0), new Vec3(21 * j, 300, 0))));
            for (int j = 0; j < 500; j++) w.CopyOf(l, w.Src(l, Kind.Fixture, "F", Pose.Fixture(new Vec3(2 * (j % 25), 2 * (j / 25), 9), 0), "Lighting Fixtures"));
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var res = w.Run();
        sw.Stop();
        Assert.Equal(6 * 534, res.Rows.Count);
        Assert.Equal(6 * 534, res.Count(Status.FirstRun));
        Assert.True(sw.Elapsed.TotalSeconds < 5, "took " + sw.Elapsed);
    }
}
