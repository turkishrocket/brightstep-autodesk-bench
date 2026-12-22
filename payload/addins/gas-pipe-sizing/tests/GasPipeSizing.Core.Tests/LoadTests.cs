using System.Diagnostics;
using GasPipeSizing.Core;

namespace GasPipeSizing.Core.Tests;

public class LoadTests
{
    [Theory]
    [InlineData("199,000", 199000)]
    [InlineData("199000", 199000)]
    [InlineData(" 40,000 Btu/h ", 40000)]
    [InlineData("40000 BTUH", 40000)]
    [InlineData("1,234,567", 1234567)]
    [InlineData("65000.5", 65000.5)]
    public void Btu_values_read(string text, double want)
    {
        Assert.True(Loads.TryParseValue(text, Loads.Unit.Btuh, out var v)); Assert.Equal(want, v, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-40000")]
    [InlineData("40,00")]
    [InlineData("4,0000")]
    [InlineData("40000-60000")]
    [InlineData("40000 60000")]
    [InlineData("199 MBH")]   // unit does not fit a BTU tag
    [InlineData("1,,000")]
    [InlineData("40000 cfh")]
    public void Unclear_values_are_not_read(string text) => Assert.False(Loads.TryParseValue(text, Loads.Unit.Btuh, out _));

    [Fact]
    public void MBH_is_times_1000_and_CFH_is_flow()
    {
        Assert.True(Loads.TryParseValue("199 MBH", Loads.Unit.Mbh, out var m)); Assert.Equal(199000, m);
        var b = new BlockIn { Name = "X", Attributes = { new("CFH", "35") } };
        var l = Loads.Of(b, null, 1000); Assert.Equal(35, l.Cfh); Assert.Equal(35000, l.Btuh);
    }

    [Fact]
    public void An_unreadable_attribute_never_falls_back_to_the_name_map()
    {
        var b = new BlockIn { Name = "WH", Attributes = { new("BTU", "see spec") } };
        var l = Loads.Of(b, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { ["WH"] = 40000 }, 1000);
        Assert.False(l.Known); Assert.NotNull(l.Problem);
    }

    [Fact]
    public void Disagreeing_load_attributes_are_a_problem()
    {
        var b = new BlockIn { Name = "WH", Attributes = { new("BTU", "40000"), new("CFH", "50") } };
        Assert.NotNull(Loads.Of(b, null, 1000).Problem);
        var ok = new BlockIn { Name = "WH", Attributes = { new("BTU", "40000"), new("CFH", "40") } };
        Assert.True(Loads.Of(ok, null, 1000).Known);
    }

    [Fact]
    public void Parsers_are_linear_on_40_separators()
    {
        var inputs = new[]
        {
            "1" + string.Concat(Enumerable.Repeat(",000", 40)) + "x",
            "199000" + string.Concat(Enumerable.Repeat(" -", 40)),
            string.Concat(Enumerable.Repeat("1,", 40)) + "!",
            string.Concat(Enumerable.Repeat(", ", 40)),
        };
        var sw = Stopwatch.StartNew();
        for (int rep = 0; rep < 1000; rep++)
            foreach (var t in inputs) { Loads.TryParseValue(t, Loads.Unit.Btuh, out _); Loads.IsRiserNote(t); }
        Assert.True(sw.ElapsedMilliseconds < 2000, sw.ElapsedMilliseconds + " ms");
        var big = string.Concat(Enumerable.Repeat("UPX-", 4000));
        sw.Restart(); Loads.IsRiserNote(big); Assert.True(sw.ElapsedMilliseconds < 200);
    }

    [Theory]
    [InlineData("UP", true)]
    [InlineData("1\" G DN", true)]
    [InlineData("riser to roof", true)]
    [InlineData("SUPPLY", false)]
    [InlineData("GROUP", false)]
    [InlineData("DOWNSTREAM", false)]
    public void Riser_words_are_whole_words(string t, bool want) => Assert.Equal(want, Loads.IsRiserNote(t));
}
