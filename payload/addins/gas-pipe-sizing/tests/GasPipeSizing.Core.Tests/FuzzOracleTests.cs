using GasPipeSizing.Core;
using Xunit.Abstractions;

namespace GasPipeSizing.Core.Tests;

/// <summary>Random gas trees against an independent oracle. The oracle never calls Sizer or GasTable: it reads the
/// generator's own tree (parents, piece lengths, loads), walks every appliance path by brute force and looks sizes up
/// in the source-A fixture text. Seed sets: three fixed (11, 50000, 90000), one fresh per run (clock), and SEEDOFF
/// from the environment when set (memory: duct r8, fixed seeds overfit).</summary>
public class FuzzOracleTests
{
    readonly ITestOutputHelper _out;
    public FuzzOracleTests(ITestOutputHelper o) { _out = o; }

    internal sealed class Gen
    {
        public List<(double x, double y)> Nodes = new() { (0, 0) };
        public List<int> Parent = new() { -1 };
        public List<List<string>> PieceHandles = new() { new() };   // pieces of the edge node -> parent
        public List<double> EdgeLen = new() { 0 };
        public List<(double x1, double y1, double x2, double y2, int a, int b)> Drawn = new();   // pieces, with end nodes (or -1 for corners)
        public Dictionary<int, double> Btu = new();
        public HashSet<int> Stubs = new();
        public int Insunits;
        public SizeInput Input = new();
        public SizeOptions Opt = new();
    }

    static double SegDist(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((px - x1) * dx + (py - y1) * dy) / l2));
        return Math.Sqrt(Math.Pow(px - x1 - t * dx, 2) + Math.Pow(py - y1 - t * dy, 2));
    }
    static bool Crosses((double x1, double y1, double x2, double y2) a, (double x1, double y1, double x2, double y2) b)
    {
        double d(double ax, double ay, double bx, double by, double cx, double cy) => (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        double d1 = d(a.x1, a.y1, a.x2, a.y2, b.x1, b.y1), d2 = d(a.x1, a.y1, a.x2, a.y2, b.x2, b.y2), d3 = d(b.x1, b.y1, b.x2, b.y2, a.x1, a.y1), d4 = d(b.x1, b.y1, b.x2, b.y2, a.x2, a.y2);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    internal static Gen Make(int seed, double stubRate = 0.1)
    {
        var rnd = new Random(seed);
        var g = new Gen { Insunits = new[] { 1, 2, 4, 6 }[rnd.Next(4)] };
        const double clear = 12;   // inches between anything not joined
        int want = 3 + rnd.Next(25);
        var deg = new List<int> { 0 };
        int h = 0;
        for (int tries = 0; tries < 4000 && g.Nodes.Count - 1 < want; tries++)
        {
            int u = g.Nodes.Count == 1 ? 0 : 1 + rnd.Next(g.Nodes.Count - 1);
            if (u == 0 && deg[0] > 0) continue;
            if (deg[u] >= (u == 0 ? 1 : 4)) continue;
            // one or two straight pieces (a corner makes a 2-pipe joint)
            var pts = new List<(double x, double y)> { g.Nodes[u] };
            int pieces = rnd.NextDouble() < 0.3 ? 2 : 1;
            for (int p = 0; p < pieces; p++)
            {
                double ang = rnd.Next(24) * Math.PI / 12 + (rnd.NextDouble() < 0.3 ? rnd.NextDouble() * 0.2 : 0);
                double len = 24 + rnd.NextDouble() * 456;
                var last = pts[^1]; pts.Add((last.x + len * Math.Cos(ang), last.y + len * Math.Sin(ang)));
            }
            bool ok = true;
            for (int p = 0; p + 1 < pts.Count && ok; p++)
            {
                var a = pts[p]; var b = pts[p + 1];
                foreach (var d in g.Drawn)
                {
                    bool touchesU = p == 0 && (d.a == u || d.b == u);
                    if (Crosses((a.x, a.y, b.x, b.y), (d.x1, d.y1, d.x2, d.y2))) { ok = false; break; }
                    if (!touchesU && (SegDist(a.x, a.y, d.x1, d.y1, d.x2, d.y2) < clear || SegDist(d.x1, d.y1, a.x, a.y, b.x, b.y) < clear || SegDist(d.x2, d.y2, a.x, a.y, b.x, b.y) < clear)) { ok = false; break; }
                    if (SegDist(b.x, b.y, d.x1, d.y1, d.x2, d.y2) < clear) { ok = false; break; }
                    if (touchesU)
                    {
                        // angle at u between this piece and d must be at least 20 degrees
                        var other = d.a == u ? (d.x2, d.y2) : (d.x1, d.y1);
                        double a1 = Math.Atan2(b.y - a.y, b.x - a.x), a2 = Math.Atan2(other.Item2 - a.y, other.Item1 - a.x);
                        double diff = Math.Abs(Math.IEEERemainder(a1 - a2, 2 * Math.PI));
                        if (diff < 20 * Math.PI / 180) { ok = false; break; }
                    }
                }
                if (ok && p == 1)
                {
                    // corner angle not too sharp, and the second piece clear of the first's start
                    if (SegDist(pts[0].x, pts[0].y, a.x, a.y, b.x, b.y) < clear) ok = false;
                    if (SegDist(b.x, b.y, pts[0].x, pts[0].y, a.x, a.y) < clear) ok = false;
                    double c1 = Math.Atan2(pts[0].y - a.y, pts[0].x - a.x), c2 = Math.Atan2(b.y - a.y, b.x - a.x);
                    if (Math.Abs(Math.IEEERemainder(c1 - c2, 2 * Math.PI)) < 20 * Math.PI / 180) ok = false;
                }
            }
            if (!ok) continue;
            int v = g.Nodes.Count;
            g.Nodes.Add(pts[^1]); g.Parent.Add(u); deg.Add(1); deg[u]++;
            var hs = new List<string>(); double L = 0;
            for (int p = 0; p + 1 < pts.Count; p++)
            {
                string hh = "S" + (++h); hs.Add(hh);
                L += Math.Sqrt(Math.Pow(pts[p + 1].x - pts[p].x, 2) + Math.Pow(pts[p + 1].y - pts[p].y, 2));
                g.Drawn.Add((pts[p].x, pts[p].y, pts[p + 1].x, pts[p + 1].y, p == 0 ? u : -1, p + 1 == pts.Count - 1 ? v : -1));
            }
            g.PieceHandles.Add(hs); g.EdgeLen.Add(L);
        }
        double k = Units.InchesPerUnit(g.Insunits);
        g.Opt = new SizeOptions { Insunits = g.Insunits, HasMeter = true, MeterX = 0, MeterY = 0 };
        int i = 0;
        foreach (var d in g.Drawn)
        {
            // collect handles in the same order as PieceHandles were made
            i++;
            g.Input.Lines.Add(new Seg("S" + i, "G-GAS", d.x1 / k, d.y1 / k, d.x2 / k, d.y2 / k));
        }
        var leaves = Enumerable.Range(1, g.Nodes.Count - 1).Where(n => deg[n] == 1).ToList();
        bool any = false;
        foreach (var n in leaves)
        {
            if (rnd.NextDouble() < stubRate && (any || n != leaves[^1])) { g.Stubs.Add(n); continue; }
            any = true;
            double btu = (5 + rnd.Next(246)) * 1000;
            g.Btu[n] = btu;
            var (x, y) = g.Nodes[n]; double half = 3;
            string name = "APP" + n;
            var b = new BlockIn { Handle = "B" + n, Name = name, X = x / k, Y = y / k, MinX = (x - half) / k, MinY = (y - half) / k, MaxX = (x + half) / k, MaxY = (y + half) / k };
            if (rnd.NextDouble() < 0.2) g.Opt.NameMap[name] = btu;
            else if (rnd.NextDouble() < 0.2) b.Attributes.Add(new("MBH", (btu / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            else b.Attributes.Add(new("BTU", btu.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture)));
            g.Input.Blocks.Add(b);
        }
        return g;
    }

    /// <summary>The oracle: handle -> size label ("" = no size), longest length, and per-handle load.</summary>
    static (Dictionary<string, string> size, Dictionary<string, double> btu, double longest, bool blocked) Oracle(Gen g)
    {
        var table = TableTests.Fixture();
        string[] names = { "1/2\"", "3/4\"", "1\"", "1-1/4\"", "1-1/2\"", "2\"", "2-1/2\"", "3\"", "4\"" };
        double longest = 0;
        var load = new double[g.Nodes.Count];
        foreach (var kv in g.Btu)
        {
            double path = 0;
            for (int n = kv.Key; n != 0; n = g.Parent[n]) { path += g.EdgeLen[n]; load[n] += kv.Value; }
            longest = Math.Max(longest, path / 12);
        }
        int row = -1;
        for (int r = 0; r < table.Count; r++) if (table[r].feet >= longest) { row = r; break; }
        var size = new Dictionary<string, string>(); var btu = new Dictionary<string, double>();
        bool blocked = row < 0;
        for (int n = 1; n < g.Nodes.Count; n++)
        {
            string s = "";
            if (load[n] > 0)
            {
                if (row >= 0) for (int c = 0; c < 9; c++) { double cap = table[row].caps[c]; if (cap > 0 && cap >= load[n] / 1000) { s = names[c]; break; } }
                if (s == "") blocked = true;   // over 4 in: this piece and (by monotone loads) every piece upstream
            }
            foreach (var hh in g.PieceHandles[n]) { size[hh] = s; btu[hh] = load[n]; }
        }
        // QA r2 M1: an open end with no appliance (a stub) makes the whole tree a Check
        if (g.Stubs.Count > 0) blocked = true;
        if (row < 0 || g.Stubs.Count > 0) foreach (var key in size.Keys.ToList()) size[key] = "";
        return (size, btu, longest, blocked);
    }

    static IEnumerable<int> Seeds()
    {
        var sets = new List<int> { 11, 50000, 90000, (int)(DateTime.UtcNow.Ticks % 1000000) * 7 + 130000 };
        var env = Environment.GetEnvironmentVariable("SEEDOFF");
        if (int.TryParse(env, out var off)) sets.Add(off);
        foreach (var b in sets) for (int i = 0; i < 500; i++) yield return b + i;
    }

    [Fact]
    public void Every_piece_gets_exactly_the_oracle_size_and_all_invariants_hold()
    {
        int trees = 0, clean = 0, over = 0; double lostClean = 0, drawnClean = 0;
        int firstSeed = Seeds().Skip(1500).First();
        _out.WriteLine("fresh seed set starts at " + firstSeed);
        foreach (int seed in Seeds())
        {
            var g = Make(seed);
            var r = Sizer.Run(g.Input, g.Opt);
            var o = Oracle(g);
            trees++;
            var core = new Dictionary<string, string>();
            foreach (var s in r.Sections) foreach (var hh in s.Handles) core[hh] = s.Size;
            foreach (var kv in o.size)
            {
                core.TryGetValue(kv.Key, out var got); got ??= "";
                Assert.True(kv.Value == got, "seed " + seed + " piece " + kv.Key + ": core " + got + " oracle " + kv.Value + " | " + r.Why());
            }
            // never smaller than the oracle: same as equal here, written out for the spec's invariant
            Assert.Equal(o.blocked, r.Blocked);
            if (r.Blocked) Assert.False(r.CanWrite);   // any blocking Check: no labels
            Assert.Equal(o.longest, r.LongestFeet, 6);
            if (!o.blocked) { Assert.True(r.RowFeet >= r.LongestFeet - 1e-9); }
            foreach (var s in r.Sections)
            {
                foreach (var hh in s.Handles) Assert.Equal(o.btu[hh], s.Btuh);   // exact downstream sums
                if (s.Sized)
                {
                    int row = GasTable.RowFor(r.LongestFeet);
                    Assert.True(GasTable.Capacity(row, s.Col) >= s.Cfh);
                    for (int c = 0; c < s.Col; c++) Assert.True(GasTable.Capacity(row, c) < s.Cfh);
                    if (s.PathToMeter.Count > 1) { var up = r.Sections.Single(x => x.Id == s.PathToMeter[1]); if (up.Sized) Assert.True(up.Col >= s.Col, "size grows toward the meter"); }
                }
            }
            var meterSec = r.Sections.Single(s => s.From == "Meter");
            Assert.Equal(g.Btu.Values.Sum(), meterSec.Btuh);
            Assert.Equal(r.DrawnLength, r.SizedLength + r.CheckLength, 6);
            if (o.blocked) over++;
            else
            {
                clean++;
                // clean trees (every open end served): no Check row at all, nothing lost
                Assert.True(r.Checks.Count == 0, "seed " + seed + ": " + r.Why());
                Assert.True(r.CanWrite);
                drawnClean += r.DrawnLength; lostClean += r.CheckLength;
                Assert.Equal(0, r.CheckLength, 6);
            }
        }
        _out.WriteLine($"trees {trees}, clean {clean}, over table {over}, lost on clean {lostClean / Math.Max(drawnClean, 1):P2} (open ends only)");
        Assert.True(clean > trees * 0.2, "too few clean trees: " + clean);
    }

    /// <summary>QA r1 lost-% ceiling for the tree-wide "Loads not read" Check: realistic trees plus 0-6 unloaded blocks
    /// (furniture, valves, 18-36 in) dropped anywhere in the tree's box, on fresh seeds only. A tree may turn into a
    /// Check only when one of those blocks really comes within the reach of an open end, and marking them "not an
    /// appliance" must give back exactly the same sizes. Ceiling on the share of clean drawn length lost.</summary>
    [Fact]
    public void Unread_block_rule_lost_share_stays_under_the_ceiling_on_fresh_seeds()
    {
        int baseSeed = (int)(DateTime.UtcNow.Ticks % 1000000) * 3 + 2100000;
        var env = Environment.GetEnvironmentVariable("SEEDOFF2"); if (int.TryParse(env, out var o2)) baseSeed = o2;
        _out.WriteLine("seed base " + baseSeed);
        double drawn = 0, lost = 0; int trees = 0, flipped = 0;
        for (int seed = baseSeed; seed < baseSeed + 600; seed++)
        {
            var g = Make(seed);
            var before = Sizer.Run(g.Input, g.Opt);
            if (before.Blocked) continue;
            var rnd = new Random(seed ^ 0x5a5a);
            double k = Units.InchesPerUnit(g.Insunits);
            double x0 = g.Nodes.Min(n => n.x), x1 = g.Nodes.Max(n => n.x), y0 = g.Nodes.Min(n => n.y), y1 = g.Nodes.Max(n => n.y);
            int extra = rnd.Next(7);
            for (int i = 0; i < extra; i++)
            {
                double cx = x0 + rnd.NextDouble() * (x1 - x0), cy = y0 + rnd.NextDouble() * (y1 - y0), half = 9 + rnd.NextDouble() * 9;
                g.Input.Blocks.Add(new BlockIn { Handle = "F" + i, Name = "FURN-" + i, X = cx / k, Y = cy / k, MinX = (cx - half) / k, MinY = (cy - half) / k, MaxX = (cx + half) / k, MaxY = (cy + half) / k });
            }
            var r = Sizer.Run(g.Input, g.Opt);
            trees++; drawn += r.DrawnLength;
            if (r.Unread.Count > 0)
            {
                flipped++; lost += r.DrawnLength;
                Assert.False(r.CanWrite);
                Assert.All(r.Unread, n => Assert.StartsWith("FURN-", n));
                foreach (var n in r.Unread) g.Opt.NameMap[n] = NameMap.NotAppliance;
                var again = Sizer.Run(g.Input, g.Opt);
                Assert.Empty(again.Unread);
                Assert.Equal(before.Sections.Select(x => x.Size), again.Sections.Select(x => x.Size));
            }
            else Assert.Equal(before.Sections.Select(x => x.Size), r.Sections.Select(x => x.Size));
        }
        double share = lost / Math.Max(drawn, 1);
        _out.WriteLine($"trees {trees}, turned to Check by an unread block {flipped}, length share {share:P2}");
        Assert.True(trees > 300, "too few clean trees: " + trees);
        Assert.True(share <= 0.08, "unread-block rule took " + share.ToString("P2") + " of clean length");
    }

    static bool IsAncestor(Gen g, int anc, int n) { for (int m = n; m != -1; m = g.Parent[m]) if (m == anc) return true; return false; }

    [Fact]
    public void Two_thousand_segments_size_fast()
    {
        // H1 host-free part: a comb of 1,000 branches (2,000 pieces) sizes well under a second
        var s = new Scene().Meter(0, 0);
        int n = 1000;
        for (int i = 0; i < n; i++)
        {
            s.Line(i * 12, 0, (i + 1) * 12, 0);
            s.Line((i + 1) * 12, 0, (i + 1) * 12, 6);
            s.Block("A" + i, (i + 1) * 12, 6, "BTU", "1,000", 2);
        }
        s.Line(n * 12, 0, n * 12 + 12, 0); s.Block("END", n * 12 + 12, 0, "BTU", "1,000", 2);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = s.Run();
        _out.WriteLine("2,000 pieces: " + sw.ElapsedMilliseconds + " ms; " + r.Why().Length);
        Assert.True(sw.ElapsedMilliseconds < 3000);
        Assert.False(r.Blocked, r.Why().Substring(0, Math.Min(400, r.Why().Length)));
    }
}
