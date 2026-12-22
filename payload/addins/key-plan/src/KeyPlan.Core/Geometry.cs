using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using KeyPlan.Clipper2Lib;

namespace KeyPlan.Core
{
    /// <summary>A 3D point as Revit gives it (feet). Plans use X and Y; Z is kept only to apply a crop-box transform.</summary>
    public readonly struct P3
    {
        public readonly double X, Y, Z;
        public P3(double x, double y, double z = 0) { X = x; Y = y; Z = z; }
        public override string ToString() => X.ToString("0.####", CultureInfo.InvariantCulture) + "," + Y.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Revit's Transform shape: origin and three basis vectors, model = Origin + x*BasisX + y*BasisY + z*BasisZ.</summary>
    public sealed class Frame
    {
        public P3 Origin = new P3(0, 0, 0), BasisX = new P3(1, 0, 0), BasisY = new P3(0, 1, 0), BasisZ = new P3(0, 0, 1);
        public static Frame Identity => new Frame();
        public P3 OfPoint(P3 p) => new P3(
            Origin.X + p.X * BasisX.X + p.Y * BasisY.X + p.Z * BasisZ.X,
            Origin.Y + p.X * BasisX.Y + p.Y * BasisY.Y + p.Z * BasisZ.Y,
            Origin.Z + p.X * BasisX.Z + p.Y * BasisY.Z + p.Z * BasisZ.Z);
        public static Frame Rotation(double radians, double ox = 0, double oy = 0)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return new Frame { Origin = new P3(ox, oy, 0), BasisX = new P3(c, s, 0), BasisY = new P3(-s, c, 0), BasisZ = new P3(0, 0, 1) };
        }
    }

    /// <summary>All polygon work: Clipper2 PathsD in feet, 6 decimals (spec). No hand-written offset or union.</summary>
    public static class Geo
    {
        public const int Precision = 6;
        /// <summary>1/64 in in feet: arc chord error and the sliver limit.</summary>
        public const double Inch64 = 1.0 / 64 / 12;
        /// <summary>1/256 in in feet: the hash rounding and the placement tolerance.</summary>
        public const double Inch256 = 1.0 / 256 / 12;
        /// <summary>1/16 in in feet: crop vs scope box tolerance.</summary>
        public const double Inch16 = 1.0 / 16 / 12;
        /// <summary>Shortest edge we hand to Revit (Revit's short-curve tolerance is about 1/32 in; we stay above it).</summary>
        public const double MinEdge = 1.0 / 24 / 12;

        public static PathD Path(IEnumerable<P3> pts) => new PathD(pts.Select(p => new PointD(p.X, p.Y)));
        public static PathsD Paths(IEnumerable<IEnumerable<P3>> loops) { var r = new PathsD(); foreach (var l in loops) r.Add(Path(l)); return r; }

        /// <summary>Area of a set of loops, holes negative (Clipper orientation).</summary>
        public static double Area(PathsD p) => Math.Abs(Clipper.Area(p));

        /// <summary>The filled area of loops, NonZero (a loop and its reversed twin never cancel: each crop counts once).</summary>
        public static PathsD Union(PathsD a) => Clipper.Union(a, new PathsD(), FillRule.NonZero, Precision);
        public static PathsD Union(PathsD a, PathsD b) => Clipper.Union(a, b, FillRule.NonZero, Precision);
        public static PathsD Intersect(PathsD a, PathsD b) => Clipper.Intersect(a, b, FillRule.NonZero, Precision);
        public static PathsD Difference(PathsD a, PathsD b) => Clipper.Difference(a, b, FillRule.NonZero, Precision);
        public static PathsD Xor(PathsD a, PathsD b) => Clipper.Xor(a, b, FillRule.NonZero, Precision);
        public static PathsD Inflate(PathsD a, double d) => Clipper.InflatePaths(a, d, JoinType.Miter, EndType.Polygon, 4, Precision);

        /// <summary>True when every point of a lies within tol of b and the other way round (Hausdorff distance at most tol, up to Clipper's miter).</summary>
        public static bool Near(PathsD a, PathsD b, double tol)
        {
            double eps = tol * tol * 0.01 + 1e-9;
            if (Area(a) < 1e-9 || Area(b) < 1e-9) return Area(a) < 1e-9 && Area(b) < 1e-9;
            return Area(Difference(a, Inflate(b, tol))) <= eps && Area(Difference(b, Inflate(a, tol))) <= eps;
        }

        /// <summary>
        /// Loops ready for FilledRegion.Create: NonZero union, near-duplicate points stripped (edges at least MinEdge), collinear
        /// points dropped, specks under (1/64 in)^2 removed, re-unioned until stable (at most 4 passes) so outer loops run
        /// counter-clockwise and holes clockwise. Thin parts are kept (the area must match the crops); Invalid() is the last word.
        /// </summary>
        public static PathsD Clean(PathsD a)
        {
            if (a.Count == 0) return new PathsD();
            var cur = Union(a);
            for (int pass = 0; pass < 4; pass++)
            {
                var stripped = new PathsD();
                bool changed = false;
                foreach (var p in cur)
                {
                    var s = DropCollinear(Clipper.StripNearDuplicates(p, MinEdge * MinEdge, true));
                    if (s.Count != p.Count) changed = true;
                    if (s.Count >= 3 && Math.Abs(Clipper.Area(s)) > Inch64 * Inch64) stripped.Add(s); else changed = true;
                }
                cur = Union(stripped);
                if (!changed) break;
            }
            return cur;
        }

        static PathD DropCollinear(PathD p)
        {
            var r = new PathD(p);
            bool changed = true;
            while (changed && r.Count > 3)
            {
                changed = false;
                for (int i = 0; i < r.Count && r.Count > 3; i++)
                {
                    var a = r[(i - 1 + r.Count) % r.Count]; var b = r[i]; var c = r[(i + 1) % r.Count];
                    double cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    double len = Math.Sqrt(Sq(c.x - a.x) + Sq(c.y - a.y));
                    if (len > 0 && Math.Abs(cross) / len < 1e-7) { r.RemoveAt(i); changed = true; i--; }
                }
            }
            return r;
        }

        static double Sq(double v) => v * v;

        /// <summary>A vertex this close to an edge it does not belong to (it touches it) makes a loop Revit may refuse.</summary>
        public const double OnEdge = 2e-6;

        static double SegDist(PointD p, PointD a, PointD b)
        {
            double dx = b.x - a.x, dy = b.y - a.y, l2 = dx * dx + dy * dy;
            double t = l2 <= 0 ? 0 : Math.Max(0, Math.Min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / l2));
            return Math.Sqrt(Sq(p.x - a.x - t * dx) + Sq(p.y - a.y - t * dy));
        }

        /// <summary>
        /// Invariant 5: loops are fit for FilledRegion.Create: each closed, no self-intersection, at least 3 points, edges at least
        /// MinEdge, and the union of the loops (EvenOdd, holes inside outers) equals their NonZero area. Returns null when fine, else why.
        /// </summary>
        public static string? Invalid(PathsD loops)
        {
            if (loops.Count == 0) return "no loops";
            foreach (var l in loops)
            {
                if (l.Count < 3) return "loop with fewer than 3 points";
                for (int i = 0; i < l.Count; i++)
                {
                    var a = l[i]; var b = l[(i + 1) % l.Count];
                    if (Math.Sqrt(Sq(b.x - a.x) + Sq(b.y - a.y)) < MinEdge * 0.999) return "edge shorter than 1/24 in";
                }
                // A loop that doubles back on itself (zero-area spike, QA r1 m1): a vertex lying on an edge it does not belong to.
                for (int i = 0; i < l.Count; i++)
                    for (int j = 0; j < l.Count; j++)
                    {
                        int k = (j + 1) % l.Count;
                        if (j == i || k == i) continue;
                        if (SegDist(l[i], l[j], l[k]) < OnEdge) return "loop doubles back on itself";
                    }
                // Self-intersection: the loop's own union must keep its area.
                var one = new PathsD { l };
                if (Math.Abs(Area(Clipper.Union(one, new PathsD(), FillRule.EvenOdd, Precision)) - Math.Abs(Clipper.Area(l))) > 1e-6) return "loop crosses itself";
            }
            for (int i = 0; i < loops.Count; i++)
                for (int j = i + 1; j < loops.Count; j++)
                {
                    // Loops may touch but never cross: either one is inside the other (hole) or they are apart.
                    var a = new PathsD { loops[i] }; var b = new PathsD { loops[j] };
                    double ia = Area(Intersect(a, b)), aa = Area(a), ab = Area(b);
                    if (ia > 1e-6 && Math.Abs(ia - Math.Min(aa, ab)) > 1e-6) return "two loops cross";
                }
            double even = Area(Clipper.Union(loops, new PathsD(), FillRule.EvenOdd, Precision));
            double signed = Clipper.Area(loops);
            if (Math.Abs(even - signed) > 1e-6) return "holes are not inside an outer loop, or an outer is clockwise";
            return null;
        }

        /// <summary>Arc as Revit gives it (centre, radius, start and end angle in its own XY, counter-clockwise), cut into chords whose error is at most 1/64 in. Includes both ends.</summary>
        public static List<P3> Arc(P3 c, double r, double a0, double a1)
        {
            while (a1 < a0) a1 += 2 * Math.PI;
            double sweep = a1 - a0;
            int n = 1;
            if (r > Inch64)
            {
                double maxStep = 2 * Math.Acos(Math.Max(-1, 1 - Inch64 / r));
                n = Math.Max(1, (int)Math.Ceiling(sweep / maxStep));
            }
            var pts = new List<P3>(n + 1);
            for (int i = 0; i <= n; i++) { double t = a0 + sweep * i / n; pts.Add(new P3(c.X + r * Math.Cos(t), c.Y + r * Math.Sin(t), c.Z)); }
            return pts;
        }

        /// <summary>Plan outline of a box (scope box corners): the convex hull of the points in XY (monotone chain), counter-clockwise.</summary>
        public static List<P3> Hull(IEnumerable<P3> points)
        {
            var p = points.Select(q => new P3(Math.Round(q.X, 9), Math.Round(q.Y, 9))).Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
            if (p.Count < 3) return p;
            double Cross(P3 o, P3 a, P3 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            var h = new List<P3>();
            foreach (var q in p) { while (h.Count >= 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
            int lower = h.Count + 1;
            for (int i = p.Count - 2; i >= 0; i--) { var q = p[i]; while (h.Count >= lower && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
            h.RemoveAt(h.Count - 1);
            return h;
        }

        /// <summary>
        /// Content hash of loops, rounded to 1/256 in: independent of loop order, start vertex and direction, so the same
        /// boundary read back from Revit (FilledRegion.GetBoundaries) hashes the same as what we drew.
        /// </summary>
        public static string Hash(IEnumerable<IEnumerable<P3>> loops)
        {
            var keys = new List<string>();
            foreach (var loop in loops)
            {
                var pts = loop.Select(p => (X: (long)Math.Round(p.X / Inch256), Y: (long)Math.Round(p.Y / Inch256))).ToList();
                if (pts.Count > 1 && pts[0] == pts[pts.Count - 1]) pts.RemoveAt(pts.Count - 1);
                var dedup = new List<(long X, long Y)>();
                foreach (var q in pts) if (dedup.Count == 0 || dedup[dedup.Count - 1] != q) dedup.Add(q);
                if (dedup.Count > 1 && dedup[0] == dedup[dedup.Count - 1]) dedup.RemoveAt(dedup.Count - 1);
                if (dedup.Count == 0) continue;
                string Key(List<(long X, long Y)> l)
                {
                    int m = 0;
                    for (int i = 1; i < l.Count; i++) if (l[i].X < l[m].X || (l[i].X == l[m].X && l[i].Y < l[m].Y)) m = i;
                    var sb = new StringBuilder();
                    for (int i = 0; i < l.Count; i++) { var q = l[(m + i) % l.Count]; sb.Append(q.X).Append(',').Append(q.Y).Append(';'); }
                    return sb.ToString();
                }
                var fwd = Key(dedup); dedup.Reverse(); var back = Key(dedup);
                keys.Add(string.CompareOrdinal(fwd, back) <= 0 ? fwd : back);
            }
            keys.Sort(StringComparer.Ordinal);
            using (var sha = SHA256.Create())
            {
                var b = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("|", keys)));
                return string.Concat(b.Take(10).Select(x => x.ToString("x2")));
            }
        }

        public static string Hash(PathsD loops) => Hash(loops.Select(l => l.Select(p => new P3(p.x, p.y))));

        public static List<List<P3>> ToLoops(PathsD p) => p.Select(l => l.Select(q => new P3(q.x, q.y)).ToList()).ToList();
    }
}
