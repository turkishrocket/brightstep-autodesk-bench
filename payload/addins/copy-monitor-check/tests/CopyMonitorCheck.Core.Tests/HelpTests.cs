using System.Net;
using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Core.Tests;

/// <summary>SPEC invariant 7 (host-free part): every reason the code prints is quoted in the help, and the help's numbers and names equal the
/// code's. Window/command claims are audited by hand in PROGRESS.md (file:line).</summary>
public class HelpTests
{
    static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
    static string Help() => WebUtility.HtmlDecode(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "bundle", "Help", "CopyMonitorCheck.html")));

    [Fact]
    public void Every_check_reason_is_in_the_help()
    {
        var h = Help();
        foreach (var r in Reasons.AllCheck)
        {
            var parts = r.Split("{0}");
            foreach (var p in parts.Where(p => p.Trim().Length > 2)) Assert.True(h.Contains(p), "help lacks: " + p);
        }
        Assert.Contains(Reasons.SourceDeleted, h);
        Assert.Contains("Ends differ (extents only)", h);
        foreach (var e in new[] { "Status changed", "Moved", "Started monitoring", "Lost monitor", "Source deleted", "New not copied" }) Assert.Contains(e, h);
    }

    [Fact]
    public void Help_defaults_and_names_match_code()
    {
        var h = Help();
        Assert.Contains("default 1 mm and 0.01\u00B0", h);
        Assert.Equal(1.0, Units.FromFeet(Tolerances.DefaultDistanceFt, LengthUnit.Millimeters), 12);
        Assert.Equal(0.01, Tolerances.DefaultAngleDeg);
        Assert.Contains("within 10 times the tolerance", h); Assert.Equal(10.0, Tolerances.UniqueFactor);
        Assert.Contains("\"" + Product.TransactionRemember + "\"", h);
        foreach (var s in new[] { "Summary", "Pairs", "Not copied", "Since last run", "Settings" }) Assert.Contains(s, h);
        Assert.Contains("copy monitor YYYY-MM-DD.xlsx", h);
        Assert.Contains(Product.RunCommandName, h);
        Assert.Contains("1 US ft = 1200/3937 m", h);
        Assert.Contains("Source level is 0.500 ft higher in the link", h);
        Assert.Contains("Source grid is 0.333 ft east and turned 0.200\u00B0 counter-clockwise", h);
        Assert.Contains("Source moved 0.250 ft north, 0.100 ft up, turned 90.000\u00B0 counter-clockwise", h);
        Assert.Contains("has no copy here", h);
        Assert.Contains(string.Format(Reasons.FirstRunExact, "Level 2"), h);
        Assert.Contains(string.Format(Reasons.FirstRunName, "5.000 ft"), h);
        Assert.Contains(string.Format(Reasons.FirstRunNameTurned, "0.200\u00B0 counter-clockwise"), h);
        Assert.Contains("Confirm first run", h); Assert.Contains("First run, confirmed", h);
        Assert.DoesNotContain("centre", h); Assert.DoesNotContain("one-page", h);
        foreach (var bad in new[] { "tick", "clear the box", "Kindly", "untick" }) Assert.DoesNotContain(bad, h);
    }
}
