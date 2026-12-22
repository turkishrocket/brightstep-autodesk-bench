using System;

namespace CopyMonitorCheck.Core
{
    /// <summary>How far a source (already in host coordinates) is from its copy. Plan directions are host X = project east, host Y = project north.</summary>
    public sealed class Delta
    {
        public double East, North, Up, TurnDeg, RadiusChange;
        /// <summary>Line vs arc: the shapes can't be compared.</summary>
        public bool ShapeDiffers;
        /// <summary>Grid ends differ by more than the tolerance (extents only, never a status change in v1).</summary>
        public bool EndsDiffer;
        public double Plan => Math.Sqrt(East * East + North * North);

        public bool Within(double tolFt, double tolDeg) =>
            !ShapeDiffers && !(Plan > tolFt) && !(Math.Abs(Up) > tolFt) && !(Math.Abs(TurnDeg) > tolDeg) && !(Math.Abs(RadiusChange) > tolFt);
    }

    public static class Drift
    {
        /// <summary>Delta from <paramref name="copy"/> to <paramref name="src"/> (both host coordinates).</summary>
        public static Delta Of(Kind k, Pose copy, Pose src, double tolFt)
        {
            var d = new Delta();
            switch (k)
            {
                case Kind.Level:
                    d.Up = src.Elev - copy.Elev;
                    break;
                case Kind.Fixture:
                    d.East = src.Point.X - copy.Point.X;
                    d.North = src.Point.Y - copy.Point.Y;
                    d.Up = src.Point.Z - copy.Point.Z;
                    d.TurnDeg = Units.WrapDeg(Units.ToDeg(src.Rot - copy.Rot));
                    break;
                case Kind.Grid:
                    if (copy.Arc != src.Arc) { d.ShapeDiffers = true; break; }
                    if (copy.Arc)
                    {
                        d.East = src.Center.X - copy.Center.X;
                        d.North = src.Center.Y - copy.Center.Y;
                        d.RadiusChange = src.Radius - copy.Radius;
                    }
                    else
                    {
                        double cx = copy.B.X - copy.A.X, cy = copy.B.Y - copy.A.Y, sx = src.B.X - src.A.X, sy = src.B.Y - src.A.Y;
                        double cl = Math.Sqrt(cx * cx + cy * cy), sl = Math.Sqrt(sx * sx + sy * sy);
                        if (!(cl > 1e-9) || !(sl > 1e-9)) { d.ShapeDiffers = true; break; }
                        // Line direction mod 180 deg: a reversed grid (start/end swapped) is the same grid.
                        d.TurnDeg = WrapHalf(Units.ToDeg(Math.Atan2(sy, sx) - Math.Atan2(cy, cx)));
                        // Perpendicular offset from the copy's midpoint to the source line.
                        double mx = (copy.A.X + copy.B.X) / 2, my = (copy.A.Y + copy.B.Y) / 2;
                        double ex = sx / sl, ey = sy / sl;
                        double t = (mx - src.A.X) * ex + (my - src.A.Y) * ey;
                        d.East = src.A.X + ex * t - mx;
                        d.North = src.A.Y + ey * t - my;
                    }
                    double same = Math.Max(P(copy.A, src.A), P(copy.B, src.B)), swapped = Math.Max(P(copy.A, src.B), P(copy.B, src.A));
                    d.EndsDiffer = Math.Min(same, swapped) > tolFt;
                    break;
            }
            return d;
        }

        static double P(Vec3 a, Vec3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>Wrap to (-90, 90]: a line turned 180 deg is the same line.</summary>
        public static double WrapHalf(double deg)
        {
            deg %= 180.0;
            if (deg <= -90.0) deg += 180.0;
            if (deg > 90.0) deg -= 180.0;
            return deg;
        }
    }
}
