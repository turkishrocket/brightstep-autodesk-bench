// Copied from addins/layout-points/src/LayoutPoints.Core/Geometry.cs (22 Dec 2026); not shared, layout-points is not edited.
using System;

namespace CopyMonitorCheck.Core
{
    /// <summary>A point or vector in decimal feet (Revit internal units).</summary>
    public readonly struct Vec3
    {
        public readonly double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double k) => new Vec3(a.X * k, a.Y * k, a.Z * k);
        public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vec3 Cross(Vec3 b) => new Vec3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double DistanceTo(Vec3 b) => (this - b).Length;
        public override string ToString() => $"({X:R}, {Y:R}, {Z:R})";
    }

    /// <summary>
    /// Same shape as Revit's Transform: Origin + BasisX/Y/Z columns. OfPoint(p) = Origin + p.X*BasisX + p.Y*BasisY + p.Z*BasisZ
    /// (Revit API doc: Transform.OfPoint "applies the transformation to the point"). The Revit layer copies the four vectors in.
    /// </summary>
    public sealed class Xform
    {
        public Vec3 Origin { get; }
        public Vec3 BasisX { get; }
        public Vec3 BasisY { get; }
        public Vec3 BasisZ { get; }

        public Xform(Vec3 origin, Vec3 bx, Vec3 by, Vec3 bz) { Origin = origin; BasisX = bx; BasisY = by; BasisZ = bz; }

        public static readonly Xform Identity = new Xform(Vec3.Zero, new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1));

        /// <summary>Rotation about +Z by <paramref name="angle"/> (radians, counter-clockwise seen from above) then a move.</summary>
        public static Xform RotationZ(double angle, Vec3 move)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new Xform(move, new Vec3(c, s, 0), new Vec3(-s, c, 0), new Vec3(0, 0, 1));
        }

        public Vec3 OfPoint(Vec3 p) => Origin + BasisX * p.X + BasisY * p.Y + BasisZ * p.Z;
        public Vec3 OfVector(Vec3 v) => BasisX * v.X + BasisY * v.Y + BasisZ * v.Z;

        /// <summary>this.Multiply(right): apply right first, then this (Revit's Transform.Multiply order).</summary>
        public Xform Multiply(Xform right) =>
            new Xform(OfPoint(right.Origin), OfVector(right.BasisX), OfVector(right.BasisY), OfVector(right.BasisZ));

        /// <summary>General 3x3 inverse (no orthonormal assumption); throws when the basis is singular.</summary>
        public Xform Inverse()
        {
            double a = BasisX.X, b = BasisY.X, c = BasisZ.X;
            double d = BasisX.Y, e = BasisY.Y, f = BasisZ.Y;
            double g = BasisX.Z, h = BasisY.Z, i = BasisZ.Z;
            double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            if (Math.Abs(det) < 1e-12) throw new InvalidOperationException("transform is singular");
            double inv = 1.0 / det;
            // rows of the inverse matrix
            var r0 = new Vec3((e * i - f * h) * inv, (c * h - b * i) * inv, (b * f - c * e) * inv);
            var r1 = new Vec3((f * g - d * i) * inv, (a * i - c * g) * inv, (c * d - a * f) * inv);
            var r2 = new Vec3((d * h - e * g) * inv, (b * g - a * h) * inv, (a * e - b * d) * inv);
            var bx = new Vec3(r0.X, r1.X, r2.X);
            var by = new Vec3(r0.Y, r1.Y, r2.Y);
            var bz = new Vec3(r0.Z, r1.Z, r2.Z);
            var o = Origin;
            var no = new Vec3(-(r0.Dot(o)), -(r1.Dot(o)), -(r2.Dot(o)));
            return new Xform(no, bx, by, bz);
        }

        /// <summary>det of the 3x3 basis; below 0 = mirrored (Revit Transform.Determinant / HasReflection).</summary>
        public double Determinant => BasisX.Cross(BasisY).Dot(BasisZ);

        /// <summary>The 12 numbers (origin, X, Y, Z) for the snapshot.</summary>
        public double[] ToArray() => new[] { Origin.X, Origin.Y, Origin.Z, BasisX.X, BasisX.Y, BasisX.Z, BasisY.X, BasisY.Y, BasisY.Z, BasisZ.X, BasisZ.Y, BasisZ.Z };

        public static Xform FromArray(double[] a) => new Xform(new Vec3(a[0], a[1], a[2]), new Vec3(a[3], a[4], a[5]), new Vec3(a[6], a[7], a[8]), new Vec3(a[9], a[10], a[11]));

        /// <summary>Largest difference of any of the 12 numbers.</summary>
        public double MaxDiff(Xform o) { var a = ToArray(); var b = o.ToArray(); double m = 0; for (int k = 0; k < 12; k++) { double d = System.Math.Abs(a[k] - b[k]); if (!(d <= m)) m = d; } return m; }

        /// <summary>Rotation of BasisX about Z, radians in (-pi, pi].</summary>
        public double AngleZ => Math.Atan2(BasisX.Y, BasisX.X);
    }
}
