using System;
using System.Linq;
using DeedPlotter.Core;
using Xunit;

public class ParserTests
{
    const string Simple = "BEGINNING at an iron rod found at the northeast corner of Lot 5; thence S 89°59'12\" W, 150.00 feet to an iron rod; " +
        "thence N 00°15'30\" W, 200.00 feet along the lands of Smith to a stone; thence N 89°59'12\" E, 150.00 feet; " +
        "thence S 00°15'30\" E, 200.00 feet to the point of beginning, containing 0.689 acres, more or less.";

    [Fact]
    public void SimpleTractFourCallsAllOk()
    {
        var r = Parser.Parse(Simple);
        Assert.Equal(4, r.Calls.Count);
        Assert.All(r.Calls, c => Assert.True(c.IsOk, c.CheckText));
        Assert.Equal(180 + 89 + 59 / 60.0 + 12 / 3600.0, r.Calls[0].Azimuth.Value, 9);
        Assert.Equal(150, r.Calls[0].Distance);
        Assert.Equal("to an iron rod", r.Calls[0].EndWords);
        Assert.Equal("along the lands of Smith to a stone", r.Calls[1].EndWords);
        Assert.Equal(0.689 * 43560, r.DeedAreaSqFt.Value, 6);
        Assert.Single(r.LeftOut);
        Assert.Contains("Lot 5", r.LeftOut[0]);
        var p = Plotter.Plot(r.Calls);
        Assert.True(p.Closed);
        // the two bearings are 89°44'18" apart, not 90°: hand area = 150 x 200 x sin(89°44'18")
        double turn = (89 + 59 / 60.0 + 12 / 3600.0) + (15 / 60.0 + 30 / 3600.0);
        Assert.Equal(30000 * Math.Sin(turn * Math.PI / 180), p.AreaSqFt, 3);
    }

    [Fact]
    public void SourceSpanPointsIntoTheText()
    {
        var r = Parser.Parse(Simple);
        var c = r.Calls[1];
        Assert.StartsWith("N 00°15'30\" W", Simple.Substring(c.SourceIndex, c.SourceLength));
    }

    [Fact]
    public void ChainsAndLinksAreOneDistance()
    {
        var r = Parser.Parse("thence N 45 E 5 chains 25 links to a post");
        Assert.Equal(5.25, r.Calls[0].Distance.Value, 9);
        Assert.Equal(DistUnit.Chains, r.Calls[0].Unit);
        Assert.True(r.Calls[0].IsOk, r.Calls[0].CheckText);
    }

    [Fact]
    public void MissingUnitUsesMostCommonAndIsCheck()
    {
        var r = Parser.Parse("thence N 10 E 5 chains; thence S 80 E 4 chains; thence S 10 W a distance of 5 to a stake");
        Assert.Equal(DistUnit.Chains, r.Calls[2].Unit);
        Assert.Equal(5, r.Calls[2].Distance);
        Assert.False(r.Calls[2].IsOk);
        Assert.Contains("no unit written", r.Calls[2].CheckText);
    }

    [Fact]
    public void WordsNumberIsCheck()
    {
        var r = Parser.Parse("thence N 10 E one hundred feet to a stake");
        Assert.Null(r.Calls[0].Distance);
        Assert.False(r.Calls[0].IsOk);
        Assert.Contains("words", r.Calls[0].CheckText);
    }

    [Fact]
    public void UnusedNumberIsCheck()
    {
        var r = Parser.Parse("thence along Lot 7 N 10 E 100 feet to a stake");
        Assert.False(r.Calls[0].IsOk);
        Assert.Contains("number not used: 7", r.Calls[0].CheckText);
    }

    [Fact]
    public void MonumentNumbersAfterTheCallAreEndWords()
    {
        var r = Parser.Parse("thence N 10 E 100 feet to a 5/8 inch iron rod");
        Assert.True(r.Calls[0].IsOk, r.Calls[0].CheckText);
        Assert.Equal("to a 5/8 inch iron rod", r.Calls[0].EndWords);
    }

    [Fact]
    public void TwoDistancesIsCheck()
    {
        var r = Parser.Parse("thence N 10 E 100 feet to a point 20 feet from the fence");
        Assert.False(r.Calls[0].IsOk);
    }

    [Fact]
    public void FullCurveCall()
    {
        var r = Parser.Parse("thence along a curve to the right having a radius of 50.00 feet, an arc length of 78.54 feet, a central angle of 90°00'00\", a chord bearing of N 45°00'00\" E and a chord of 70.71 feet to a point");
        var c = r.Calls.Single();
        Assert.Equal(CallKind.Curve, c.Kind);
        Assert.Equal(50, c.Radius); Assert.Equal(78.54, c.Arc); Assert.Equal(90, c.DeltaDeg.Value, 9); Assert.Equal(70.71, c.Chord);
        Assert.Equal(45, c.Azimuth.Value, 9); Assert.True(c.Right);
        Plotter.Plot(r.Calls);
        Assert.True(c.IsOk, c.CheckText);
    }

    [Fact]
    public void ShortCurveForms()
    {
        var r = Parser.Parse("thence along a curve to the left, R=300.00', L=104.72', Δ=20°00'00\", CB=N 80°00'00\" W, CH=104.19'");
        var c = r.Calls.Single();
        Assert.False(c.Right);
        Assert.Equal(300, c.Radius); Assert.Equal(104.72, c.Arc); Assert.Equal(20, c.DeltaDeg.Value, 9); Assert.Equal(104.19, c.Chord);
        Assert.Equal(280, c.Azimuth.Value, 9);
        Plotter.Plot(r.Calls);
        Assert.True(c.IsOk, c.CheckText);
    }

    [Fact]
    public void ChordBearsWithDistance()
    {
        var r = Parser.Parse("thence along a curve to the right with a radius of 100.00 feet, the chord of which bears S 30°00'00\" E 51.76 feet");
        var c = r.Calls.Single();
        Assert.Equal(150, c.Azimuth.Value, 9);
        Assert.Equal(51.76, c.Chord);
        Assert.Equal(100, c.Radius);
        Plotter.Plot(r.Calls);
        Assert.Contains("shorter arc", c.CheckText);
    }

    [Fact]
    public void CurveWithoutDirectionIsCheck()
    {
        var r = Parser.Parse("thence along a curve concave to the northeast having a radius of 50 feet and an arc length of 40 feet");
        var c = r.Calls.Single();
        Assert.Null(c.Right);
        Assert.False(c.IsOk);
        Assert.Contains("concave", c.CheckText);
    }

    [Fact]
    public void BeginningOfCurveIsALine()
    {
        var r = Parser.Parse("thence N 10 E 100 feet to the beginning of a curve to the right");
        Assert.Equal(CallKind.Line, r.Calls[0].Kind);
    }

    [Fact]
    public void TieCallsBeforeThePob()
    {
        var r = Parser.Parse("COMMENCING at the section corner; thence N 10 E 500 feet to the true point of beginning; thence N 0 E 100 feet; thence N 90 E 100 feet; thence S 0 E 100 feet; thence S 90 W 100 feet to the point of beginning.");
        Assert.True(r.Calls[0].Tie);
        Assert.False(r.Calls[1].Tie);
        Assert.False(r.Calls[0].IsOk);
        var p = Plotter.Plot(r.Calls);
        Assert.True(p.Closed);
        Assert.Equal(10000, p.AreaSqFt, 6);
    }

    [Fact]
    public void NothingWithADigitIsDropped()
    {
        var text = "Being part of Tract 12 of the 1925 survey; thence N 10 E 100 feet; and also Deed Book 45 Page 120.";
        var r = Parser.Parse(text);
        var shown = string.Join(" ", r.LeftOut) + " " + string.Join(" ", r.Calls.Select(c => c.Source));
        foreach (var n in new[] { "12", "1925", "45", "120" }) Assert.Contains(n, shown);
    }

    [Fact]
    public void BadBearingIsCheck()
    {
        var r = Parser.Parse("thence N 95°00'00\" E 100 feet");
        Assert.Null(r.Calls[0].Azimuth);
        Assert.False(r.Calls[0].IsOk);
    }

    [Fact]
    public void EditFixesACheckRow()
    {
        var r = Parser.Parse("thence N 10 E one hundred feet to a stake");
        var c = r.Calls[0];
        Edit.Apply(c, Edit.Column.Distance, "100", new Settings());
        Assert.Equal(100, c.Distance);
        Assert.True(c.IsOk, c.CheckText);
        Edit.Apply(c, Edit.Column.Bearing, "nonsense", new Settings());
        Assert.Null(c.Azimuth);
        Assert.False(c.IsOk);
        Edit.Apply(c, Edit.Column.Bearing, "S 10°30' W", new Settings());
        Assert.Equal(190.5, c.Azimuth.Value, 9);
    }

    [Fact]
    public void RecordRoundTrips()
    {
        var r = Parser.Parse(Simple + " thence along a curve to the right; radius 50 feet;");
        var rec = new DeedRecord { Name = "Smith\ttract\n2", SourceText = Simple, Calls = r.Calls, DeedAreaSqFt = r.DeedAreaSqFt, PobX = 1234.5, PobY = -3.25,
            Settings = new Settings { RotationDeg = 1.5, Vara = VaraKind.California, Foot = FootKind.UsSurvey, CallNumbers = true } };
        var text = string.Concat(DeedRecord.Chunk(rec.Serialize()));
        var back = DeedRecord.Deserialize(text);
        Assert.Equal(rec.Serialize(), back.Serialize());
        Assert.Equal("Smith\ttract\n2", back.Name);
        Assert.Equal(VaraKind.California, back.Settings.Vara);
        Assert.Equal(r.Calls.Count, back.Calls.Count);
        Assert.Equal(r.Calls.Select(c => c.CheckText), back.Calls.Select(c => c.CheckText));
    }
}
