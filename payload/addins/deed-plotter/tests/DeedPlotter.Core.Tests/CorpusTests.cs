using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DeedPlotter.Core;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Parser corpus (SPEC test plan): 60 descriptions written by us from templates, each with its expected call table.
/// Every call must be parsed (count matches) and every OK row must equal the expected values: a wrong OK row fails.
/// Some descriptions carry known traps (number in words, missing unit, concave curve, one curve value) that must be Check.
/// </summary>
public class CorpusTests
{
    readonly ITestOutputHelper _out;
    public CorpusTests(ITestOutputHelper o) { _out = o; }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    sealed class Want { public CallKind Kind; public double Az; public double Dist; public DistUnit Unit; public double R, Delta; public bool Right; public bool MustCheck; }

    static string Dms(double a, int style)
    {
        int d = (int)Math.Floor(a); int m = (int)Math.Floor((a - d) * 60 + 1e-9); int s = (int)Math.Round(((a - d) * 60 - m) * 60);
        if (s == 60) { s = 0; m++; } if (m == 60) { m = 0; d++; }
        switch (style)
        {
            case 0: return $"{d}°{m:00}'{s:00}\"";
            case 1: return $"{d}-{m:00}-{s:00}";
            case 2: return $"{d} {m:00} {s:00}";
            case 3: return $"{d} degrees {m} minutes {s} seconds";
            case 4: return $"{d}° {m:00}' {s:00}\"";
            default: return $"{d}°{m:00}′{s:00}″";
        }
    }
    static string Bearing(double az, int style)
    {
        string ns, ew; double a;
        if (az <= 90) { ns = "N"; ew = "E"; a = az; } else if (az <= 180) { ns = "S"; ew = "E"; a = 180 - az; }
        else if (az <= 270) { ns = "S"; ew = "W"; a = az - 180; } else { ns = "N"; ew = "W"; a = 360 - az; }
        if (style == 3) { ns = ns == "N" ? "North" : "South"; ew = ew == "E" ? "East" : "West"; }
        string sep = style == 1 ? "" : " ";
        return ns + sep + Dms(a, style) + sep + ew;
    }
    static readonly (DistUnit u, string word)[] UnitWords = {
        (DistUnit.Feet, "feet"), (DistUnit.Feet, "ft."), (DistUnit.Feet, "'"), (DistUnit.Chains, "chains"), (DistUnit.Rods, "rods"),
        (DistUnit.Rods, "poles"), (DistUnit.Varas, "varas"), (DistUnit.Meters, "meters"), (DistUnit.Links, "links") };

    static (string text, List<Want> want) Make(int seed)
    {
        var rnd = new Random(seed);
        int n = 3 + rnd.Next(6);
        var w = new List<Want>();
        var sb = new StringBuilder("Beginning at a corner stake in the line of Tract " + (seed + 1) + ", Book " + (100 + seed) + " Page 7");
        int style = seed % 6;
        var (unit, uw) = UnitWords[seed % UnitWords.Length];
        for (int i = 0; i < n; i++)
        {
            sb.Append(rnd.Next(2) == 0 ? "; thence " : "; THENCE ");
            bool curve = unit == DistUnit.Feet && rnd.Next(4) == 0;
            double az = Math.Round(rnd.NextDouble() * 359 * 3600) / 3600;
            if (!curve)
            {
                double d = Math.Round(5 + rnd.NextDouble() * 400, 2);
                int trap = (seed + i) % 17 == 0 ? 1 : (seed + i) % 19 == 0 ? 2 : 0;
                string dist = trap == 1 ? "one hundred " + (uw == "'" ? "feet" : uw) : trap == 2 ? "a distance of " + d.ToString(Inv) : d.ToString("0.00", Inv) + (uw == "'" ? "'" : " " + uw);
                sb.Append(Bearing(az, style)).Append(rnd.Next(2) == 0 ? ", " : " ").Append(dist);
                if (rnd.Next(2) == 0) sb.Append(" to a 1/2 inch iron pipe");
                if (rnd.Next(3) == 0) sb.Append(" along the lands now or formerly of Jones");
                w.Add(new Want { Kind = CallKind.Line, Az = az, Dist = d, Unit = unit, MustCheck = trap != 0 });
            }
            else
            {
                double R = Math.Round(20 + rnd.NextDouble() * 500, 2);
                double delta = Math.Round((1 + rnd.NextDouble() * 120) * 3600) / 3600;
                bool right = rnd.Next(2) == 0;
                double L = R * delta * Math.PI / 180, C = 2 * R * Math.Sin(delta * Math.PI / 360);
                int form = (seed + i) % 4;
                bool mustCheck = false;
                switch (form)
                {
                    case 0: sb.Append($"along a curve to the {(right ? "right" : "left")} having a radius of {R:0.00} feet, an arc length of {L:0.00} feet, a central angle of {Dms(delta, 0)}, a chord bearing of {Bearing(az, 0)} and a chord of {C:0.00} feet"); break;
                    case 1: sb.Append($"along a curve to the {(right ? "right" : "left")}, R={R:0.00}', L={L:0.00}', Δ={Dms(delta, 0)}, CB={Bearing(az, 0)}, CH={C:0.00}'"); break;
                    case 2: sb.Append($"along a curve to the {(right ? "right" : "left")} with a radius of {R:0.00} feet, the chord of which bears {Bearing(az, 0)}, {C:0.00} feet, delta {Dms(delta, 0)}"); break;
                    default: sb.Append($"along a curve concave to the northwest having a radius of {R:0.00} feet"); mustCheck = true; break;
                }
                w.Add(new Want { Kind = CallKind.Curve, Az = az, R = R, Delta = delta, Right = right, Unit = DistUnit.Feet, MustCheck = mustCheck });
            }
        }
        sb.Append(" to the point of beginning, containing 1.25 acres, more or less.");
        return (sb.ToString(), w);
    }

    [Fact]
    public void SixtyDescriptionsNoWrongOkRow()
    {
        int calls = 0, ok = 0, check = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var (text, want) = Make(seed);
            var r = Parser.Parse(text);
            Plotter.Plot(r.Calls);
            Assert.True(want.Count == r.Calls.Count, $"seed {seed}: {r.Calls.Count} calls, want {want.Count}\n{text}");
            Assert.Equal(1.25 * 43560, r.DeedAreaSqFt.Value, 6);
            for (int i = 0; i < want.Count; i++)
            {
                var c = r.Calls[i]; var e = want[i];
                calls++;
                if (e.MustCheck) Assert.False(c.IsOk, $"seed {seed} call {i + 1} should be Check\n{c.Source}");
                if (!c.IsOk) { check++; continue; }
                ok++;
                string ctx = $"seed {seed} call {i + 1}: {c.Source}";
                Assert.True(e.Kind == c.Kind, ctx);
                Assert.True(Math.Abs(e.Az - c.Azimuth.Value) < 1e-6, ctx + " az " + c.Azimuth);
                if (e.Kind == CallKind.Line)
                {
                    Assert.True(Math.Abs(e.Dist - c.Distance.Value) < 1e-9, ctx + " dist " + c.Distance);
                    Assert.True(e.Unit == c.Unit, ctx + " unit " + c.Unit);
                }
                else
                {
                    var sol = Plotter.Solve(c, new Settings(), out _);
                    Assert.True(Math.Abs(e.R - sol.R) < 0.01, ctx + " R " + sol.R);
                    Assert.True(Math.Abs(e.Delta - sol.DeltaDeg) < 1e-3, ctx + " delta " + sol.DeltaDeg);
                    Assert.True(e.Right == c.Right, ctx);
                }
            }
        }
        _out.WriteLine($"corpus: {calls} calls, {ok} OK (all equal to expected), {check} Check");
        Assert.True(ok > calls / 2, $"only {ok} of {calls} calls OK");
    }
}

/// <summary>DEEDWRITE round trip (SPEC test plan): plot(describe(p)) == p for 500 random polygons with arcs.</summary>
public class RoundTripTests
{
    static List<Vertex> RandomTract(Random rnd)
    {
        int n = 3 + rnd.Next(8);
        var v = new List<Vertex>();
        var angles = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() * 2 * Math.PI).OrderBy(a => a).ToList();
        double cx = rnd.NextDouble() * 5000 - 2500, cy = rnd.NextDouble() * 5000 - 2500;
        foreach (var a in angles)
        {
            double r = 50 + rnd.NextDouble() * 950;
            double bulge = rnd.Next(3) == 0 ? (rnd.NextDouble() - 0.5) * 1.2 : 0;
            if (Math.Abs(bulge) < 0.01) bulge = 0;
            v.Add(new Vertex(cx + r * Math.Cos(a), cy + r * Math.Sin(a), bulge));
        }
        if (rnd.Next(2) == 0) v.Reverse();   // both directions
        // bulges belong to the segment that starts at each vertex; reversing keeps random bulges valid
        return v.Where((p, i) => { var q = v[(i + 1) % v.Count]; return Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) > 1; }).ToList();
    }

    static void Check(int seed, Writer.Options o, Func<List<Vertex>, int, double> tolFor)
    {
        var rnd = new Random(seed);
        var src = RandomTract(rnd);
        if (src.Count < 3) return;
        int start = rnd.Next(src.Count);
        var text = Writer.Describe(src, start, o);
        var parse = Parser.Parse(text);
        Assert.True(parse.Calls.Count == src.Count, $"seed {seed}: {parse.Calls.Count} calls for {src.Count} sides\n{text}");
        var p = Plotter.Plot(parse.Calls);
        Assert.True(p.SegmentCall.Count == src.Count, $"seed {seed}: not all drawn\n{text}");
        for (int k = 0; k < src.Count; k++)
        {
            var want = src[(start + k) % src.Count];
            var got = p.Vertices[k];
            double ex = got.X - (want.X - src[start].X), ey = got.Y - (want.Y - src[start].Y);
            double err = Math.Sqrt(ex * ex + ey * ey);
            double tol = tolFor(src, k);
            Assert.True(err <= tol, $"seed {seed} vertex {k}: off {err:0.0000} ft (tol {tol:0.0000})\n{text}");
            Assert.True(Math.Abs(got.Bulge - want.Bulge) < 1e-4 + Math.Abs(want.Bulge) * 1e-4, $"seed {seed} vertex {k}: bulge {got.Bulge} vs {want.Bulge}\n{text}");
        }
        double a0 = Math.Abs(Plotter.SignedArea(src));
        double perim = 0;
        for (int i = 0; i < src.Count; i++) { var a = src[i]; var b = src[(i + 1) % src.Count]; perim += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)); }
        double atol = 0.01 * src.Count + a0 * 1e-6 + perim * tolFor(src, src.Count - 1);
        Assert.True(Math.Abs(a0 - p.AreaSqFt) <= atol, $"seed {seed}: area {p.AreaSqFt} vs {a0} (tol {atol})");
    }

    [Fact]
    public void FiveHundredPolygonsWithinFiveThousandths()
    {
        // full-precision description (4 decimals, 0.01"): every vertex within 0.005 ft
        var o = new Writer.Options { DistanceDecimals = 4, SecondDecimals = 2 };
        for (int seed = 0; seed < 500; seed++) Check(seed, o, (_, __) => 0.005);
    }

    [Fact]
    public void FiveHundredPolygonsAtDeedPrecision()
    {
        // deed precision (0.01 ft, whole seconds): each call adds at most 0.005 ft plus half a second of its length
        var o = new Writer.Options();
        for (int seed = 1000; seed < 1500; seed++)
            Check(seed, o, (src, k) =>
            {
                double t = 0;
                for (int i = 0; i < src.Count; i++)   // all legs: a sound upper bound for any vertex
                {
                    var p = src[i % src.Count]; var q = src[(i + 1) % src.Count];
                    t += 0.006 + Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y)) * (0.5 / 3600 * Math.PI / 180) * 1.01;
                }
                return t;
            });
    }
}
