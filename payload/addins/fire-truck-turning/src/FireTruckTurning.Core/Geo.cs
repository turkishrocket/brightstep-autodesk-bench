using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace FireTruckTurning.Core
{
    /// <summary>2D point / vector in feet.</summary>
    public struct V2
    {
        public double X, Y;
        public V2(double x, double y) { X = x; Y = y; }
        public static V2 operator +(V2 a, V2 b) => new V2(a.X + b.X, a.Y + b.Y);
        public static V2 operator -(V2 a, V2 b) => new V2(a.X - b.X, a.Y - b.Y);
        public static V2 operator *(V2 a, double k) => new V2(a.X * k, a.Y * k);
        public static V2 operator *(double k, V2 a) => new V2(a.X * k, a.Y * k);
        public double Len => Math.Sqrt(X * X + Y * Y);
        public V2 Unit { get { double l = Len; return l > 0 ? new V2(X / l, Y / l) : new V2(0, 0); } }
        /// <summary>Left normal (rotated +90 degrees).</summary>
        public V2 Left => new V2(-Y, X);
        public static double Dot(V2 a, V2 b) => a.X * b.X + a.Y * b.Y;
        public static double Cross(V2 a, V2 b) => a.X * b.Y - a.Y * b.X;
        public static double Dist(V2 a, V2 b) => (a - b).Len;
        public static V2 FromAngle(double a) => new V2(Math.Cos(a), Math.Sin(a));
        public double Angle => Math.Atan2(Y, X);
        public override string ToString() => "(" + X.ToString("0.####") + ", " + Y.ToString("0.####") + ")";
    }

    public static class Geo
    {
        /// <summary>Clipper integer scale: 10,000 per foot (0.0012 in).</summary>
        public const double Scale = 10000.0;

        public static double NormAngle(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a <= -Math.PI) a += 2 * Math.PI;
            return a;
        }

        /// <summary>Monotone-chain convex hull, counter-clockwise, no repeated last point.</summary>
        public static List<V2> Hull(IList<V2> pts)
        {
            var p = new List<V2>(pts);
            p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            if (p.Count < 3) return p;
            var h = new V2[2 * p.Count];
            int k = 0;
            for (int i = 0; i < p.Count; i++)
            {
                while (k >= 2 && V2.Cross(h[k - 1] - h[k - 2], p[i] - h[k - 2]) <= 0) k--;
                h[k++] = p[i];
            }
            for (int i = p.Count - 2, t = k + 1; i >= 0; i--)
            {
                while (k >= t && V2.Cross(h[k - 1] - h[k - 2], p[i] - h[k - 2]) <= 0) k--;
                h[k++] = p[i];
            }
            var r = new List<V2>(k - 1);
            for (int i = 0; i < k - 1; i++) r.Add(h[i]);
            return r;
        }

        public static Path64 ToPath(IList<V2> pts)
        {
            var p = new Path64(pts.Count);
            foreach (var v in pts) p.Add(new Point64((long)Math.Round(v.X * Scale), (long)Math.Round(v.Y * Scale)));
            return p;
        }

        public static List<V2> FromPath(Path64 p)
        {
            var r = new List<V2>(p.Count);
            foreach (var q in p) r.Add(new V2(q.X / Scale, q.Y / Scale));
            return r;
        }

        public static double Area(Paths64 ps)
        {
            double a = 0;
            foreach (var p in ps) a += Clipper.Area(p);
            return a / (Scale * Scale);
        }

        /// <summary>Inside or on the region (non-zero fill of all loops).</summary>
        public static bool Inside(Paths64 region, V2 v)
        {
            var pt = new Point64((long)Math.Round(v.X * Scale), (long)Math.Round(v.Y * Scale));
            int wind = 0;
            foreach (var p in region)
            {
                var r = Clipper.PointInPolygon(pt, p);
                if (r == PointInPolygonResult.IsOn) return true;
                if (r == PointInPolygonResult.IsInside) wind += Clipper.IsPositive(p) ? 1 : -1;
            }
            return wind != 0;
        }

        public static double SegDist(V2 p, V2 a, V2 b)
        {
            var ab = b - a;
            double l2 = V2.Dot(ab, ab);
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, V2.Dot(p - a, ab) / l2)) : 0;
            return V2.Dist(p, a + ab * t);
        }

        static bool SegCross(V2 a, V2 b, V2 c, V2 d)
        {
            double d1 = V2.Cross(b - a, c - a), d2 = V2.Cross(b - a, d - a), d3 = V2.Cross(d - c, a - c), d4 = V2.Cross(d - c, b - c);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        public static double SegSegDist(V2 a, V2 b, V2 c, V2 d)
        {
            if (SegCross(a, b, c, d)) return 0;
            return Math.Min(Math.Min(SegDist(a, c, d), SegDist(b, c, d)), Math.Min(SegDist(c, a, b), SegDist(d, a, b)));
        }

        /// <summary>Distance from a point to the boundary of the region (all loop edges).</summary>
        public static double BoundaryDist(Paths64 region, V2 v)
        {
            double best = double.MaxValue;
            foreach (var p in region)
            {
                int n = p.Count;
                for (int i = 0; i < n; i++)
                {
                    var a = new V2(p[i].X / Scale, p[i].Y / Scale);
                    var b = new V2(p[(i + 1) % n].X / Scale, p[(i + 1) % n].Y / Scale);
                    double d = SegDist(v, a, b);
                    if (d < best) best = d;
                }
            }
            return best;
        }

        /// <summary>Points along a polyline at most step apart (vertices kept).</summary>
        public static List<V2> Densify(IList<V2> pts, bool closed, double step)
        {
            var r = new List<V2>();
            int n = pts.Count;
            int segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % n];
                int k = Math.Max(1, (int)Math.Ceiling(V2.Dist(a, b) / step));
                for (int j = 0; j < k; j++) r.Add(a + (b - a) * ((double)j / k));
            }
            if (!closed && n > 0) r.Add(pts[n - 1]);
            return r;
        }
    }
}
