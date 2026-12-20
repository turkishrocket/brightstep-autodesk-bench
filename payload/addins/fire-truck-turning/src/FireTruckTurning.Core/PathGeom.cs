using System;
using System.Collections.Generic;

namespace FireTruckTurning.Core
{
    /// <summary>One piece of the path the front axle centre drives: a line or a circular arc (feet).</summary>
    public sealed class Seg
    {
        public bool IsArc;
        public V2 A, B;            // line ends; for an arc its start and end points
        public V2 C;               // arc centre
        public double R, A0, Sweep; // arc radius, start angle, signed sweep (+ = counter-clockwise = left turn)
        public double Len => IsArc ? Math.Abs(Sweep) * R : V2.Dist(A, B);

        public V2 PointAt(double t)
        {
            if (!IsArc) { double l = Len; return l > 0 ? A + (B - A) * (t / l) : A; }
            double a = A0 + Math.Sign(Sweep) * t / R;
            return C + V2.FromAngle(a) * R;
        }

        public V2 TangentAt(double t)
        {
            if (!IsArc) return (B - A).Unit;
            double a = A0 + Math.Sign(Sweep) * t / R;
            var radial = V2.FromAngle(a);
            return Sweep > 0 ? radial.Left : radial.Left * -1;
        }

        public static Seg Line(V2 a, V2 b) => new Seg { A = a, B = b };

        /// <summary>Arc from AutoCAD polyline bulge (tan of a quarter of the included angle; + = counter-clockwise).</summary>
        public static Seg FromBulge(V2 a, V2 b, double bulge)
        {
            if (Math.Abs(bulge) < 1e-12) return Line(a, b);
            double sweep = 4 * Math.Atan(bulge);
            double chord = V2.Dist(a, b);
            double r = chord / (2 * Math.Abs(Math.Sin(sweep / 2)));
            var mid = (a + b) * 0.5;
            var dir = (b - a).Unit;
            // Centre lies left of the chord for a CCW arc of less than 180 degrees.
            double h = Math.Sqrt(Math.Max(0, r * r - chord * chord / 4));
            double sgn = (Math.Abs(sweep) < Math.PI ? 1 : -1) * Math.Sign(sweep);
            var c = mid + dir.Left * (h * sgn);
            return new Seg { IsArc = true, A = a, B = b, C = c, R = r, A0 = (a - c).Angle, Sweep = sweep };
        }

        public static Seg Arc(V2 c, double r, double a0, double sweep)
        {
            var s = new Seg { IsArc = true, C = c, R = r, A0 = a0, Sweep = sweep };
            s.A = c + V2.FromAngle(a0) * r;
            s.B = c + V2.FromAngle(a0 + sweep) * r;
            return s;
        }

        public Seg Reversed()
        {
            if (!IsArc) return Line(B, A);
            return new Seg { IsArc = true, A = B, B = A, C = C, R = R, A0 = A0 + Sweep, Sweep = -Sweep };
        }
    }

    /// <summary>The front axle centre's path: segments end to end.</summary>
    public sealed class DrivePath
    {
        public readonly List<Seg> Segs = new List<Seg>();
        readonly List<double> _start = new List<double>();
        public double Length { get; private set; }

        public DrivePath(IEnumerable<Seg> segs)
        {
            foreach (var s in segs)
            {
                if (s.Len < 1e-9) continue;
                _start.Add(Length);
                Segs.Add(s);
                Length += s.Len;
            }
        }

        /// <summary>From polyline vertices and bulges (bulge i belongs to the segment from vertex i to i+1).</summary>
        public static DrivePath FromPolyline(IList<V2> pts, IList<double> bulges)
        {
            var segs = new List<Seg>();
            for (int i = 0; i + 1 < pts.Count; i++)
                segs.Add(Seg.FromBulge(pts[i], pts[i + 1], bulges != null && i < bulges.Count ? bulges[i] : 0));
            return new DrivePath(segs);
        }

        public DrivePath Reversed()
        {
            var r = new List<Seg>();
            for (int i = Segs.Count - 1; i >= 0; i--) r.Add(Segs[i].Reversed());
            return new DrivePath(r);
        }

        int Find(double s)
        {
            int lo = 0, hi = Segs.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (_start[mid] <= s) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        public V2 PointAt(double s)
        {
            s = Math.Max(0, Math.Min(Length, s));
            int i = Find(s);
            return Segs[i].PointAt(s - _start[i]);
        }

        /// <summary>Tangent at s. At a joint the outgoing segment's tangent is used (the truck is already on it).</summary>
        public V2 TangentAt(double s)
        {
            s = Math.Max(0, Math.Min(Length, s));
            int i = Find(s);
            return Segs[i].TangentAt(s - _start[i]);
        }

        /// <summary>Distance at which each segment starts (joints), for stepping exactly onto corners.</summary>
        public IReadOnlyList<double> Joints => _start;

        /// <summary>Two lane centre lines meeting at a corner -> approach, fillet arc of radius rf, departure.</summary>
        /// <returns>null with a message when the lines are parallel or turn back on themselves.</returns>
        public static DrivePath CornerTurn(V2 e0, V2 e1, V2 x0, V2 x1, double rf, double approach, double depart, out string error, out bool left)
        {
            error = null; left = true;
            var d1 = e1 - e0; var d2 = x1 - x0;
            double den = V2.Cross(d1, d2);
            if (d1.Len < 1e-9 || d2.Len < 1e-9 || Math.Abs(den) < 1e-9 * d1.Len * d2.Len)
            { error = "The two lines are parallel: pick an entry line and an exit line that meet at the corner."; return null; }
            double t = V2.Cross(x0 - e0, d2) / den;
            var X = e0 + d1 * t;
            // Entry runs from its far end toward the corner; exit from the corner to its far end.
            var u1 = (V2.Dist(e0, X) >= V2.Dist(e1, X) ? X - e0 : X - e1).Unit;
            var u2 = (V2.Dist(x1, X) >= V2.Dist(x0, X) ? x1 - X : x0 - X).Unit;
            double theta = Math.Atan2(V2.Cross(u1, u2), V2.Dot(u1, u2));
            if (Math.Abs(theta) < Math.PI / 180) { error = "The lines meet almost straight on: there is no turn to draw."; return null; }
            if (Math.Abs(theta) > Math.PI * 170 / 180) { error = "The exit turns back more than 170 degrees (a U-turn): not covered in this version."; return null; }
            left = theta > 0;
            double tl = rf * Math.Tan(Math.Abs(theta) / 2);
            var T1 = X - u1 * tl; var T2 = X + u2 * tl;
            var c = T1 + (left ? u1.Left : u1.Left * -1) * rf;
            var segs = new List<Seg>
            {
                Seg.Line(T1 - u1 * approach, T1),
                Seg.Arc(c, rf, (T1 - c).Angle, theta),
                Seg.Line(T2, T2 + u2 * depart),
            };
            return new DrivePath(segs);
        }
    }
}
