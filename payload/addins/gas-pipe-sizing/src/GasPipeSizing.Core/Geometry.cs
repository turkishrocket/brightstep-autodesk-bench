using System;
using System.Collections.Generic;
using System.Linq;

namespace GasPipeSizing.Core
{
    /// <summary>Uniform grid hash (from Pipe Takeoff / Duct Takeoff). Segments are entered in every cell along them.</summary>
    public sealed class GridHash
    {
        readonly double cell;
        readonly Dictionary<(long, long), List<int>> cells = new Dictionary<(long, long), List<int>>();
        public GridHash(double cell) { this.cell = cell; }
        (long, long) Key(double x, double y) => ((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
        void Add((long, long) key, int id) { if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<int>(); if (l.Count == 0 || l[l.Count - 1] != id) l.Add(id); }
        public void AddPoint(int id, double x, double y) => Add(Key(x, y), id);
        public void AddSegment(int id, double x1, double y1, double x2, double y2) { foreach (var k in Samples(x1, y1, x2, y2)) Add(k, id); }

        IEnumerable<(long, long)> Samples(double x1, double y1, double x2, double y2)
        {
            double len = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            int n = Math.Max(1, (int)Math.Ceiling(len / (cell / 4)));
            var seen = new HashSet<(long, long)>();
            for (int i = 0; i <= n; i++) { var k = Key(x1 + (x2 - x1) * i / n, y1 + (y2 - y1) * i / n); if (seen.Add(k)) yield return k; }
        }

        public List<int> Near(double x1, double y1, double x2, double y2)
        {
            var set = new HashSet<int>();
            foreach (var (cx, cy) in Samples(x1, y1, x2, y2))
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (cells.TryGetValue((cx + dx, cy + dy), out var l)) foreach (var id in l) set.Add(id);
            var r = set.ToList(); r.Sort(); return r;
        }

        public List<int> NearBox(double x0, double y0, double x1, double y1)
        {
            var set = new HashSet<int>();
            var a = Key(x0, y0); var b = Key(x1, y1);
            long cellsWanted = (b.Item1 - a.Item1 + 1) * (b.Item2 - a.Item2 + 1);
            if (cellsWanted > cells.Count * 4L)
            { foreach (var kv in cells) if (kv.Key.Item1 >= a.Item1 && kv.Key.Item1 <= b.Item1 && kv.Key.Item2 >= a.Item2 && kv.Key.Item2 <= b.Item2) foreach (var id in kv.Value) set.Add(id); }
            else
                for (long x = a.Item1; x <= b.Item1; x++)
                    for (long y = a.Item2; y <= b.Item2; y++)
                        if (cells.TryGetValue((x, y), out var l)) foreach (var id in l) set.Add(id);
            var r = set.ToList(); r.Sort(); return r;
        }
    }

    internal sealed class UF
    {
        readonly int[] p;
        public UF(int n) { p = Enumerable.Range(0, n).ToArray(); }
        public int Find(int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }
        public void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) { if (a < b) p[b] = a; else p[a] = b; } }
    }

    /// <summary>One world-coordinate key per object read (memory: erosion r4-r6). Two objects with the same key are the
    /// same thing drawn twice. Coordinates are rounded to the join tolerance grid (inches).</summary>
    public static class DupKey
    {
        static string R(double v, double tol) => Math.Round(v / tol).ToString(System.Globalization.CultureInfo.InvariantCulture);
        static string P(double x, double y, double z, double tol) => R(x, tol) + "," + R(y, tol) + "," + R(z, tol);
        /// <summary>A line: its two ends in either order.</summary>
        public static string Of(Seg s, double k, double tol)
        {
            var a = P(s.X1 * k, s.Y1 * k, s.Z1 * k, tol); var b = P(s.X2 * k, s.Y2 * k, s.Z2 * k, tol);
            return "L|" + (string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a);
        }
        /// <summary>A block: its name and insertion point.</summary>
        public static string Of(BlockIn b, double k, double tol) => "B|" + (b.Name ?? "").ToUpperInvariant() + "|" + P(b.X * k, b.Y * k, 0, tol);
        public static string Of(CurvePiece c, double k, double tol) => "C|" + P(c.X * k, c.Y * k, 0, tol) + "|" + R(c.Length * k, tol);
    }
}
