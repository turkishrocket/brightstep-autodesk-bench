using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CopyMonitorCheck.Core
{
    public sealed class ReportInput
    {
        public string ProjectName { get; set; } = "";
        public string ModelFile { get; set; } = "";
        public DateTime When { get; set; }
        public string User { get; set; } = "";
        public string RevitVersion { get; set; } = "";
        public CheckResult Result { get; set; } = new CheckResult();
        public List<SinceRow> Since { get; set; } = new List<SinceRow>();
        /// <summary>Why "Since last run" is empty or partial (no record, another model, unreadable).</summary>
        public string SinceNote { get; set; } = "";
        public string LastRunDate { get; set; } = "";
        public string UnitNote { get; set; } = "";
    }

    public static class Report
    {
        public const string SurveyFeetNote = "This model shows lengths in US survey feet: numbers here are in US survey feet (1 US ft = 1200/3937 m), not international feet.";

        public static string StatusWord(Status s) => Since.Word(s);
        public static string StatusWord(Row r) => r.Status == Status.FirstRun && r.Confirmed ? "First run, confirmed" : Since.Word(r.Status);

        public static string KindWord(Row r) => (r.Local ? "Local monitor: " : "") + (r.Kind == Kind.Level ? "Level" : r.Kind == Kind.Grid ? "Grid" : r.Kind == Kind.Fixture ? "Fixture" : "Other");

        public static string FileStem(string project, DateTime when)
        {
            var name = string.IsNullOrWhiteSpace(project) ? "Model" : project.Trim();
            foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' })) name = name.Replace(c, '_');
            if (name.Length > 80) name = name.Substring(0, 80);
            return name + " copy monitor " + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static string ToleranceLine(double tolFt, double tolDeg, LengthUnit u) =>
            "Tolerance " + Units.Num(Units.FromFeet(tolFt, LengthUnit.Millimeters), 1) + " mm" + (u == LengthUnit.Millimeters ? "" : " (" + Units.Format(tolFt, u) + " " + Units.Label(u) + ")")
            + " and " + Units.Num(tolDeg, 3) + "\u00B0";

        public static string CountsLine(CheckResult r) =>
            r.Count(Status.Ok) + " OK, " + r.Count(Status.Changed) + " Changed, " + r.Count(Status.Check) + " Check, " + r.Count(Status.FirstRun) + " First run of " + r.Rows.Count + " monitored elements; "
            + r.LinksRead + " link" + (r.LinksRead == 1 ? "" : "s") + " read";

        public static string FirstRunLine(CheckResult r) => string.Format(Reasons.FirstRunSummary, r.Count(Status.FirstRun));

        public static string SinceLine(ReportInput i) =>
            i.SinceNote.Length > 0 ? i.SinceNote
            : i.Since.Count == 0 ? "Nothing changed since the last run" + (i.LastRunDate.Length > 0 ? " (" + i.LastRunDate + ")" : "") + "."
            : i.Since.Count + " change" + (i.Since.Count == 1 ? "" : "s") + " since the last run" + (i.LastRunDate.Length > 0 ? " (" + i.LastRunDate + ")" : "") + ".";

        public static List<string> HeaderLines(ReportInput i)
        {
            var u = i.Result.Unit;
            var l = new List<string>
            {
                Product.FullName + ": " + i.ProjectName,
                CountsLine(i.Result),
                ToleranceLine(i.Result.TolFt, i.Result.TolDeg, u) + ". Directions in project north. Lengths in " + Units.Label(u) + ".",
                "Model " + i.ModelFile + ", " + i.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + (i.User.Length > 0 ? ", " + i.User : "") + (i.RevitVersion.Length > 0 ? ", Revit " + i.RevitVersion : ""),
            };
            if (i.Result.Count(Status.FirstRun) > 0) l.Add(FirstRunLine(i.Result));
            if (i.UnitNote.Length > 0) l.Add(i.UnitNote);
            return l;
        }

        public static readonly string[] PairColumns = { "Status", "Kind", "Host element", "Link file", "Link instance", "Source", "Paired by", "East", "North", "Up", "Turned (\u00B0)", "Radius change", "Name change", "Reason", "Note", "Details" };

        static string L(double? ft, LengthUnit u) => ft.HasValue ? Units.Format(ft.Value, u) : "";

        public static string By(PairedBy b) => b == PairedBy.LastRun ? "by last run" : b == PairedBy.Exact ? "matches exactly" : b == PairedBy.Name ? "by name" : b == PairedBy.Local ? "local monitor" : "";

        public static List<string[]> PairRows(CheckResult r) => r.Rows.Select(x => new[]
        {
            StatusWord(x), KindWord(x), x.HostName, x.LinkFile, x.LinkInstance, x.SourceName, By(x.PairedBy),
            L(x.East, r.Unit), L(x.North, r.Unit), L(x.Up, r.Unit), x.TurnDeg.HasValue ? Units.Num(x.TurnDeg.Value, 3) : "", L(x.RadiusChange, r.Unit),
            x.OldName.Length > 0 || x.NewName.Length > 0 ? "'" + x.OldName + "' -> '" + x.NewName + "'" : "", x.Reason, x.Note, x.Details,
        }).ToList();

        public static readonly string[] NotCopiedColumns = { "Link file", "Link instance", "Kind", "Name" };
        public static List<string[]> NotCopiedRows(CheckResult r) =>
            r.NotCopied.Select(n => new[] { n.LinkFile, n.LinkInstance, n.Kind == Kind.Level ? "Level" : "Grid", n.Name }).ToList();

        public static readonly string[] SinceColumns = { "Change", "Kind", "Name", "What" };
        public static List<string[]> SinceRows(ReportInput i) =>
            i.Since.Select(s => new[] { s.Event, s.Kind.ToString(), s.Name, s.Text }).ToList();

        public static List<string[]> SettingsRows(ReportInput i) => new List<string[]>
        {
            new[] { "Distance tolerance (ft)", Num.D(i.Result.TolFt) },
            new[] { "Distance tolerance (mm)", Units.Num(Units.FromFeet(i.Result.TolFt, LengthUnit.Millimeters), 3) },
            new[] { "Angle tolerance (\u00B0)", Units.Num(i.Result.TolDeg, 4) },
            new[] { "Length unit", Units.Label(i.Result.Unit) },
            new[] { "Directions", "Project north: east = project +X, north = project +Y" },
            new[] { "Last run", i.LastRunDate.Length > 0 ? i.LastRunDate : "none" },
            new[] { "Product", Product.FullName },
        };
    }

    public static class Export
    {
        public static List<Xlsx.Sheet> Sheets(ReportInput i)
        {
            var sum = new Xlsx.Sheet { Name = "Summary" };
            sum.Above.AddRange(Report.HeaderLines(i));
            sum.Above.Add(Report.SinceLine(i));
            sum.Above.Add(i.Result.NotCopied.Count + " link levels and grids have no copy here (Not copied sheet).");
            var pairs = new Xlsx.Sheet { Name = "Pairs", Header = Report.PairColumns };
            pairs.Rows.AddRange(Report.PairRows(i.Result));
            var nc = new Xlsx.Sheet { Name = "Not copied", Header = Report.NotCopiedColumns };
            nc.Rows.AddRange(Report.NotCopiedRows(i.Result));
            var since = new Xlsx.Sheet { Name = "Since last run", Header = Report.SinceColumns };
            if (i.SinceNote.Length > 0) since.Above.Add(i.SinceNote);
            since.Rows.AddRange(Report.SinceRows(i));
            var set = new Xlsx.Sheet { Name = "Settings", Header = new[] { "Setting", "Value" } };
            set.Rows.AddRange(Report.SettingsRows(i));
            return new List<Xlsx.Sheet> { sum, pairs, nc, since, set };
        }
    }
}
