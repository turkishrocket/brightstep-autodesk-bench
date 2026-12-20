using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeedPlotter.Core
{
    /// <summary>Closed polyline -> metes-and-bounds description (SPEC Story 6, DEEDWRITE). Feet, quadrant bearings.</summary>
    public static class Writer
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public sealed class Options
        {
            public int DistanceDecimals = 2;
            public int SecondDecimals = 0;
            /// <summary>Basis-of-bearing rotation (degrees) that was added when plotting: removed again here.</summary>
            public double RotationDeg;
        }

        /// <summary>Text for a closed tract. Vertices in feet; start = the vertex that is the point of beginning.</summary>
        public static string Describe(IList<Vertex> verts, int start = 0, Options o = null)
        {
            o ??= new Options();
            int n = verts.Count;
            if (n < 2) throw new ArgumentException("needs two or more vertices");
            string dfmt = "#,##0." + new string('0', Math.Max(0, o.DistanceDecimals));
            if (o.DistanceDecimals <= 0) dfmt = "#,##0";
            string F(double v) => v.ToString(dfmt, Inv);
            var sb = new StringBuilder("Beginning at the point of beginning");
            for (int k = 0; k < n; k++)
            {
                var p = verts[(start + k) % n]; var q = verts[(start + k + 1) % n];
                double dx = q.X - p.X, dy = q.Y - p.Y;
                double c = Math.Sqrt(dx * dx + dy * dy);
                double az = Angles.Norm(Angles.Deg(Math.Atan2(dx, dy)) - o.RotationDeg);
                bool lastCall = k == n - 1;
                sb.Append("; thence ");
                if (Math.Abs(p.Bulge) < 1e-12)
                    sb.Append(Angles.FormatBearing(az, o.SecondDecimals)).Append(", ").Append(F(c)).Append(" feet");
                else
                {
                    double delta = 4 * Math.Atan(Math.Abs(p.Bulge));
                    double R = c / (2 * Math.Sin(delta / 2));
                    sb.Append("along a curve to the ").Append(p.Bulge < 0 ? "right" : "left")
                      .Append(" having a radius of ").Append(F(R)).Append(" feet, an arc length of ").Append(F(R * delta))
                      .Append(" feet, a central angle of ").Append(Angles.FormatDms(Angles.Deg(delta), o.SecondDecimals))
                      .Append(", a chord bearing of ").Append(Angles.FormatBearing(az, o.SecondDecimals))
                      .Append(" and a chord of ").Append(F(c)).Append(" feet");
                }
                if (lastCall) sb.Append(" to the point of beginning");
            }
            double area = Math.Abs(Plotter.SignedArea(Rotate(verts, start)));
            sb.Append(".\nContaining ").Append(area.ToString("#,##0", Inv)).Append(" square feet or ")
              .Append((area / 43560.0).ToString("0.000", Inv)).Append(" acres, more or less.");
            return sb.ToString();
        }

        static List<Vertex> Rotate(IList<Vertex> v, int start)
        {
            var r = new List<Vertex>();
            for (int i = 0; i < v.Count; i++) r.Add(v[(start + i) % v.Count]);
            return r;
        }
    }
}
