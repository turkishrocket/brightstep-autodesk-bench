using System;
using System.Collections.Generic;
using System.Linq;
using DeedPlotter.Core;
using Xunit;

public class ClosureTests
{
    static Call L(double az, double d) => new Call { Kind = CallKind.Line, Azimuth = az, Distance = d, Unit = DistUnit.Feet };

    [Fact]
    public void Square100ClosesWithArea10000()
    {
        var p = Plotter.Plot(new List<Call> { L(0, 100), L(90, 100), L(180, 100), L(270, 100) });
        Assert.True(p.Closed);
        Assert.Null(p.Precision);
        Assert.Equal(0, p.MisclosureDist, 9);
        Assert.Equal(10000, p.AreaSqFt, 6);
        Assert.Equal(400, p.Perimeter, 9);
        Assert.Equal(4, p.Vertices.Count);
    }

    [Fact]
    public void FiveCallTractWithHandMisclosure()
    {
        // Hand traverse: exact pentagon-ish tract, then the last call is 0.12 ft short along its own line.
        // Courses: N 0 E 200; N 90 E 150 (due E); S 0 E 100 (az 180); S 90 W 50 (az 270); last back to start:
        // end of 4th = (100, 100); back to (0,0): az = 225 (S 45 W), length = 141.4214. Written 0.12 short = 141.3014.
        var calls = new List<Call> { L(0, 200), L(90, 150), L(180, 100), L(270, 50), L(225, Math.Sqrt(2) * 100 - 0.12) };
        var p = Plotter.Plot(calls);
        Assert.False(p.Closed);
        Assert.Equal(0.12, p.MisclosureDist, 6);
        // the closing line runs on along the same course: S 45° W
        Assert.Equal(225, p.MisclosureAz, 6);
        Assert.Equal("S 45°00'00\" W", Angles.FormatBearing(p.MisclosureAz));
        double perim = 200 + 150 + 100 + 50 + Math.Sqrt(2) * 100 - 0.12;
        Assert.Equal(perim / 0.12, p.Precision.Value, 3);
        // hand area of the closed figure (0,0),(0,200),(150,200),(150,100),(100,100): 200*150 - 100*50 - (100*100/2)= 20000
        Assert.Equal(20000, p.AreaSqFt, 0);
    }

    [Fact]
    public void TangentCurveAreaIncludesSegment()
    {
        // 100 ft N, then a right curve R 50 delta 90 (tangent; chord bearing N 45 E), then due S 150, then due W 150.
        // Curve chord = 50*sqrt2 at az 45 -> ends at (50, 150). Segment area = R^2/2 (pi/2 - 1) = 1250*(0.5708) = 713.495.
        var calls = new List<Call> {
            L(0, 100),
            new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Right = true, Unit = DistUnit.Feet },
            L(180, 150), L(270, 50) };
        var p = Plotter.Plot(calls);
        Assert.True(p.Closed, "misclosure " + p.MisclosureDist);
        // polygon (0,0),(0,100),(50,150),(50,0): shoelace = 50*100 + 50*50/2 = 6250; right curve on a CW tract bulges out.
        double seg = 50 * 50 / 2.0 * (Math.PI / 2 - 1);
        Assert.Equal(6250 + seg, p.AreaSqFt, 6);
        Assert.Contains(calls[1].GeometryNotes, n => n.Contains("assumed tangent"));
        Assert.False(calls[1].IsOk);

        // left curve with the same chord: bulges inward -> exactly 2 segments less
        var calls2 = new List<Call> {
            L(0, 100),
            new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Right = false, Azimuth = 45, Unit = DistUnit.Feet },
            L(180, 150), L(270, 50) };
        var calls1 = new List<Call> {
            L(0, 100),
            new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Right = true, Azimuth = 45, Unit = DistUnit.Feet },
            L(180, 150), L(270, 50) };
        var a1 = Plotter.Plot(calls1).AreaSqFt; var a2 = Plotter.Plot(calls2).AreaSqFt;
        Assert.Equal(2 * seg, a1 - a2, 6);
        Assert.True(calls1[1].IsOk);
    }

    [Fact]
    public void ArcLengthIsInPerimeter()
    {
        var calls = new List<Call> { L(0, 100), new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Right = true, Azimuth = 45, Unit = DistUnit.Feet }, L(180, 150), L(270, 50) };
        Assert.Equal(100 + 50 * Math.PI / 2 + 150 + 50, Plotter.Plot(calls).Perimeter, 6);
    }

    [Theory]
    [InlineData(50.0, null, 90.0, null)]
    [InlineData(50.0, 78.5398, null, null)]
    [InlineData(null, 78.5398, 90.0, null)]
    [InlineData(null, null, 90.0, 70.7107)]
    [InlineData(null, 78.5398, null, 70.7107)]
    public void AnyTwoCurveValuesGiveTheSameCurve(double? R, double? L, double? D, double? C)
    {
        var c = new Call { Kind = CallKind.Curve, Radius = R, Arc = L, DeltaDeg = D, Chord = C, Right = true, Azimuth = 45, Unit = DistUnit.Feet };
        var sol = Plotter.Solve(c, new Settings(), out var note);
        Assert.NotNull(sol);
        Assert.Null(note);
        Assert.Equal(50, sol.R, 2);
        Assert.Equal(90, sol.DeltaDeg, 2);
    }

    [Fact]
    public void RadiusAndChordOnlyIsCheck()
    {
        var c = new Call { Kind = CallKind.Curve, Radius = 50, Chord = 70.7107, Right = true, Azimuth = 45, Unit = DistUnit.Feet };
        var sol = Plotter.Solve(c, new Settings(), out var note);
        Assert.NotNull(sol);
        Assert.Contains("shorter arc", note);
        Plotter.Plot(new List<Call> { c });
        Assert.False(c.IsOk);
    }

    [Fact]
    public void DisagreeingCurveValuesAreCheck()
    {
        var c = new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Arc = 80.00, Right = true, Azimuth = 45, Unit = DistUnit.Feet };
        Plotter.Plot(new List<Call> { c });
        Assert.False(c.IsOk);
        Assert.Contains("don't agree", c.CheckText);
    }

    [Fact]
    public void OneCurveValueIsNotDrawnAndCheck()
    {
        var c = new Call { Kind = CallKind.Curve, Radius = 50, Right = true, Azimuth = 45, Unit = DistUnit.Feet };
        var p = Plotter.Plot(new List<Call> { L(0, 10), c });
        Assert.Equal(1, p.NotDrawn);
        Assert.Single(p.SegmentCall);
        Assert.False(c.IsOk);
    }

    [Fact]
    public void FirstCurveWithoutChordBearingIsNotDrawn()
    {
        var c = new Call { Kind = CallKind.Curve, Radius = 50, DeltaDeg = 90, Right = true, Unit = DistUnit.Feet };
        var p = Plotter.Plot(new List<Call> { c });
        Assert.Equal(1, p.NotDrawn);
        Assert.False(c.IsOk);
    }

    [Fact]
    public void RotationTurnsEveryCourse()
    {
        var p = Plotter.Plot(new List<Call> { L(0, 100) }, new Settings { RotationDeg = 90 });
        Assert.Equal(100, p.Vertices[1].X, 9);
        Assert.Equal(0, p.Vertices[1].Y, 9);
    }

    [Fact]
    public void ChainsTractAreaInAcres()
    {
        // 10 chains square = 10 acres exactly
        var calls = new[] { 0.0, 90, 180, 270 }.Select(a => new Call { Kind = CallKind.Line, Azimuth = a, Distance = 10, Unit = DistUnit.Chains }).ToList();
        var p = Plotter.Plot(calls);
        Assert.Equal(10, p.AreaSqFt / 43560, 9);
    }

    [Fact]
    public void ReportShowsChecksFirstAndNotASurvey()
    {
        var parse = Parser.Parse("Beginning at a stake; thence N 0° E 100 feet; thence N 90° E 100 feet; thence S 0° E 100 feet; thence S 90 W one hundred feet to the point of beginning, containing 0.23 acres, more or less.");
        var p = Plotter.Plot(parse.Calls);
        var rows = Report.Rows(p, parse);
        Assert.Equal("Check", rows[0].label);
        Assert.Contains("1 call needs", rows[0].value);
        Assert.Contains(rows, r => r.label == "Deed area" && r.value.Contains("10,019"));
        Assert.Equal(Product.NotASurvey, rows[rows.Count - 1].value);
        var csv = Report.Csv(parse.Calls, p, parse, new Settings());
        Assert.Contains("Check", csv);
    }
}
