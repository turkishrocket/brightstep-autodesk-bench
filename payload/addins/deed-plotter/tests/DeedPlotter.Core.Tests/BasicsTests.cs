using DeedPlotter.Core;
using Xunit;

public class BearingTests
{
    [Theory]
    [InlineData("N 45°30'15\" E")]
    [InlineData("N45-30-15E")]
    [InlineData("N 45 30 15 E")]
    [InlineData("North 45 degrees 30 minutes 15 seconds East")]
    [InlineData("N 45° 30' 15\" E")]
    [InlineData("N. 45°30'15\" E.")]
    [InlineData("N 45º30′15″ E")]
    [InlineData("N 45 deg 30 min 15 sec E")]
    public void AllSpellingsGiveTheSameAzimuth(string s)
    {
        var az = Angles.ParseBearingCell(s);
        Assert.NotNull(az);
        Assert.Equal(45 + 30 / 60.0 + 15 / 3600.0, az.Value, 9);
    }

    [Theory]
    [InlineData("due North", 0)]
    [InlineData("due East", 90)]
    [InlineData("due South", 180)]
    [InlineData("due West", 270)]
    [InlineData("N 90° E", 90)]
    [InlineData("S 0° W", 180)]
    [InlineData("N 0° E", 0)]
    [InlineData("N 45° E", 45)]
    [InlineData("North 45 degrees East", 45)]
    [InlineData("S 45° E", 135)]
    [InlineData("S 45° W", 225)]
    [InlineData("N 45° W", 315)]
    [InlineData("N 45.5° E", 45.5)]
    [InlineData("S 10.25 W", 190.25)]
    [InlineData("azimuth 123°45'00\"", 123.75)]
    [InlineData("azimuth of 300-00-00", 300)]
    public void KnownAzimuths(string s, double want)
    {
        var az = Angles.ParseBearingCell(s);
        Assert.NotNull(az);
        Assert.Equal(want, az.Value, 9);
    }

    [Theory]
    [InlineData("N 95° E")]
    [InlineData("N 45°60'00\" E")]
    [InlineData("N 45°30'75\" E")]
    [InlineData("northeast")]
    [InlineData("")]
    public void BadBearingsAreNull(string s) => Assert.Null(Angles.ParseBearingCell(s));

    [Theory]
    [InlineData(45.504166666666666, "N 45°30'15\" E")]
    [InlineData(135, "S 45°00'00\" E")]
    [InlineData(359.99999999, "N 0°00'00\" E")]
    [InlineData(270, "S 90°00'00\" W")]
    [InlineData(10.999999, "N 11°00'00\" E")]
    public void FormatBearing(double az, string want) => Assert.Equal(want, Angles.FormatBearing(az));

    [Fact]
    public void FormatParseRoundTrip()
    {
        var rnd = new System.Random(7);
        for (int i = 0; i < 2000; i++)
        {
            double az = rnd.NextDouble() * 360;
            var s = Angles.FormatBearing(az, 2);
            var back = Angles.ParseBearingCell(s);
            Assert.NotNull(back);
            double diff = System.Math.Abs(((back.Value - az) % 360 + 540) % 360 - 180);
            Assert.True(diff * 3600 <= 0.0051, s + " " + az);
        }
    }
}

public class UnitTests
{
    static readonly Settings S = new Settings();
    [Fact] public void Chain() => Assert.Equal(66, Units.ToFeet(1, DistUnit.Chains, S), 9);
    [Fact] public void Links() => Assert.Equal(16.5, Units.ToFeet(25, DistUnit.Links, S), 9);
    [Fact] public void Rod() => Assert.Equal(16.5, Units.ToFeet(1, DistUnit.Rods, S), 9);
    [Fact] public void TexasVara() => Assert.Equal(2777.78, Units.ToFeet(1000, DistUnit.Varas, S), 2);
    [Fact] public void CaliforniaVara() => Assert.Equal(2750.00, Units.ToFeet(1000, DistUnit.Varas, new Settings { Vara = VaraKind.California }), 6);
    [Fact] public void MeterInternational() => Assert.Equal(1 / 0.3048, Units.ToFeet(1, DistUnit.Meters, S), 9);
    [Fact] public void MeterSurveyFoot() => Assert.Equal(3937.0 / 1200, Units.ToFeet(1, DistUnit.Meters, new Settings { Foot = FootKind.UsSurvey }), 9);

    [Theory]
    [InlineData("feet", DistUnit.Feet)] [InlineData("foot", DistUnit.Feet)] [InlineData("ft.", DistUnit.Feet)] [InlineData("ft", DistUnit.Feet)] [InlineData("'", DistUnit.Feet)]
    [InlineData("chains", DistUnit.Chains)] [InlineData("chain", DistUnit.Chains)] [InlineData("ch.", DistUnit.Chains)] [InlineData("chs", DistUnit.Chains)]
    [InlineData("links", DistUnit.Links)] [InlineData("link", DistUnit.Links)] [InlineData("lks.", DistUnit.Links)] [InlineData("lk", DistUnit.Links)]
    [InlineData("rods", DistUnit.Rods)] [InlineData("rod", DistUnit.Rods)] [InlineData("poles", DistUnit.Rods)] [InlineData("pole", DistUnit.Rods)]
    [InlineData("perches", DistUnit.Rods)] [InlineData("perch", DistUnit.Rods)]
    [InlineData("varas", DistUnit.Varas)] [InlineData("vara", DistUnit.Varas)] [InlineData("vrs.", DistUnit.Varas)] [InlineData("vr", DistUnit.Varas)]
    [InlineData("meters", DistUnit.Meters)] [InlineData("metres", DistUnit.Meters)] [InlineData("meter", DistUnit.Meters)] [InlineData("metre", DistUnit.Meters)] [InlineData("m", DistUnit.Meters)]
    [InlineData("yards", DistUnit.None)] [InlineData("inches", DistUnit.None)]
    public void UnitWords(string w, DistUnit u) => Assert.Equal(u, Units.Parse(w));

    [Fact]
    public void EveryUnitWordInTheMapParsesInACall()
    {
        foreach (var w in Units.AllWords)
        {
            if (w == "′") continue; // normalized to ' before parsing
            var r = Parser.Parse("thence N 10° E 12.5 " + w + " to a stake");
            Assert.Single(r.Calls);
            Assert.Equal(Units.Parse(w), r.Calls[0].Unit);
            Assert.Equal(12.5, r.Calls[0].Distance);
        }
    }
}
