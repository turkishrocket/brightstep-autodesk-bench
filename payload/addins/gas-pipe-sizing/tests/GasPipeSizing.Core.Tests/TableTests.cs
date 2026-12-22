using System.Globalization;
using GasPipeSizing.Core;

namespace GasPipeSizing.Core.Tests;

public class TableTests
{
    /// <summary>The fixture is the spec's copy of source A (2021 Seattle FGC Table 402.4(2)), lines as written.</summary>
    public static List<(int feet, double[] caps)> Fixture()
    {
        var dir = AppContext.BaseDirectory;
        var path = Path.Combine(dir, "fixtures", "ifgc-402.4-2-sourceA.txt");
        var rows = new List<(int, double[])>();
        foreach (var line in File.ReadAllLines(path))
        {
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim().Replace(",", "")).ToArray();
            rows.Add((int.Parse(cells[0], CultureInfo.InvariantCulture), cells.Skip(1).Select(c => c == "NA" ? 0.0 : double.Parse(c, CultureInfo.InvariantCulture)).ToArray()));
        }
        return rows;
    }

    [Fact]
    public void T0_embedded_table_equals_source_A_fixture_cell_for_cell()
    {
        var f = Fixture();
        Assert.Equal(40, f.Count);
        Assert.Equal(40, GasTable.RowCount);
        int diffs = 0;
        for (int r = 0; r < 40; r++)
        {
            Assert.Equal(f[r].feet, GasTable.RowFeet(r));
            Assert.Equal(9, f[r].caps.Length);
            for (int c = 0; c < 9; c++) if (f[r].caps[c] != GasTable.Capacity(r, c)) diffs++;
        }
        Assert.Equal(0, diffs);
    }

    [Fact]
    public void C_table_is_within_4_5_percent_of_IFGC_equation_4_1()
    {
        // Q = 2313 D^2.623 (dH / (Cr L))^0.541, Cr = 0.6094, dH = 0.5 in w.c. (IFGC 402.4, low pressure)
        double worst = 0;
        for (int r = 0; r < GasTable.RowCount; r++)
            for (int c = 0; c < 9; c++)
            {
                double cap = GasTable.Capacity(r, c); if (cap == 0) continue;
                double q = 2313 * Math.Pow(GasTable.ActualId[c], 2.623) * Math.Pow(0.5 / (0.6094 * GasTable.RowFeet(r)), 0.541);
                worst = Math.Max(worst, Math.Abs(cap / q - 1));
            }
        Assert.True(worst <= 0.045, "worst " + worst);
    }

    [Fact]
    public void Columns_never_shrink_with_size_and_rows_never_grow_with_length()
    {
        for (int r = 0; r < GasTable.RowCount; r++)
            for (int c = 1; c < 9; c++) Assert.True(GasTable.Capacity(r, c) > GasTable.Capacity(r, c - 1));
        for (int r = 1; r < GasTable.RowCount; r++)
        {
            Assert.True(GasTable.RowFeet(r) > GasTable.RowFeet(r - 1));
            for (int c = 0; c < 9; c++) Assert.True(GasTable.Capacity(r, c) <= GasTable.Capacity(r - 1, c));
        }
    }

    [Theory]
    [InlineData(60.0, 60)]
    [InlineData(60.01, 70)]
    [InlineData(0.5, 10)]
    [InlineData(10, 10)]
    [InlineData(2000, 2000)]
    [InlineData(1999.99, 2000)]
    public void Row_is_the_first_row_at_or_above_the_length(double ft, int row) => Assert.Equal(row, GasTable.RowFeet(GasTable.RowFor(ft)));

    [Fact]
    public void Over_2000_ft_has_no_row() { Assert.Equal(-1, GasTable.RowFor(2000.01)); Assert.Equal(-1, GasTable.RowFor(double.NaN)); }

    [Fact]
    public void Cfh_equal_to_a_cell_takes_that_size_and_a_hair_more_the_next()
    {
        int r60 = GasTable.RowFor(60);
        Assert.Equal("3/4\"", GasTable.Label(GasTable.ColumnFor(r60, 137)));
        Assert.Equal("1\"", GasTable.Label(GasTable.ColumnFor(r60, 137.001)));
        Assert.Equal("1/2\"", GasTable.Label(GasTable.ColumnFor(r60, 65)));
        Assert.Equal("3/4\"", GasTable.Label(GasTable.ColumnFor(r60, 65.001)));
    }

    [Fact]
    public void NA_half_inch_at_2000_ft_is_skipped()
    {
        int r = GasTable.RowFor(2000);
        Assert.Equal("3/4\"", GasTable.Label(GasTable.ColumnFor(r, 1)));
        Assert.Equal("3/4\"", GasTable.Label(GasTable.ColumnFor(r, 9.9)));
    }

    [Fact]
    public void Over_4_inch_has_no_column() { Assert.Equal(-1, GasTable.ColumnFor(GasTable.RowFor(60), 8760.01)); Assert.Equal(8, GasTable.ColumnFor(GasTable.RowFor(60), 8760)); }
}
