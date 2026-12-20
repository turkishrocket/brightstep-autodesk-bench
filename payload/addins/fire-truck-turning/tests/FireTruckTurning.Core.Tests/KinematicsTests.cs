using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using FireTruckTurning.Core;
using Xunit;

namespace FireTruckTurning.Core.Tests
{
    public static class T
    {
        public static Truck Truck(Vehicle v = null)
        {
            var checks = new List<CheckLine>();
            var t = VehicleCheck.Derive(v ?? Vehicle.Example(), checks);
            Assert.True(t != null, string.Join(" | ", checks));
            return t;
        }

        /// <summary>A plain symmetric truck: WB 20 ft, curb-to-curb 40 ft both sides.</summary>
        public static Vehicle Plain(double curbL = 40, double curbR = 40) => new Vehicle
        {
            Name = "Test", Source = "test", Wheelbase = new Length(20, "ft"), FrontOverhang = new Length(6, "ft"),
            RearOverhang = new Length(10, "ft"), BodyWidth = new Length(8.5, "ft"), FrontTireWidth = new Length(8, "ft"),
            RearTireWidth = new Length(8, "ft"), CurbLeft = new Length(curbL, "ft"), CurbRight = new Length(curbR, "ft"),
        };

        public static DrivePath Straight(double len) => new DrivePath(new[] { Seg.Line(new V2(0, 0), new V2(len, 0)) });

        /// <summary>Straight lead-in, then a circle of radius rf turning left (sweep in radians), then straight out.</summary>
        public static DrivePath LeadArc(double lead, double rf, double sweep, double tail, bool left = true)
        {
            var a = new V2(0, 0); var b = new V2(lead, 0);
            var c = new V2(lead, left ? rf : -rf);
            double a0 = (b - c).Angle;
            var arc = Seg.Arc(c, rf, a0, left ? sweep : -sweep);
            var tan = arc.TangentAt(arc.Len);
            return new DrivePath(new[] { Seg.Line(a, b), arc, Seg.Line(arc.B, arc.B + tan * tail) });
        }

        public static double Hausdorff(Paths64 a, Paths64 b)
        {
            double h = 0;
            foreach (var p in a) foreach (var v in Geo.FromPath(p)) h = Math.Max(h, Geo.BoundaryDist(b, v));
            foreach (var p in b) foreach (var v in Geo.FromPath(p)) h = Math.Max(h, Geo.BoundaryDist(a, v));
            return h;
        }
    }

    public class KinematicsTests
    {
        [Fact]
        public void RigidWheelbaseEveryStep()
        {
            var t = T.Truck(T.Plain());
            foreach (var path in new[] { T.Straight(100), T.LeadArc(30, 35, Math.PI / 2, 60), T.LeadArc(30, 40, Math.PI, 30, false) })
            {
                var r = Tracker.Run(t, path);
                Assert.True(r.Complete);
                foreach (var p in r.Poses) Assert.True(Math.Abs(V2.Dist(p.F, p.R) - t.L) / t.L < 1e-9);
            }
        }

        [Fact]
        public void StraightPathEnvelopeIsTheRectangle()
        {
            var t = T.Truck(T.Plain());
            var r = Tracker.Run(t, T.Straight(100));
            foreach (var p in r.Poses) Assert.True(Math.Abs(p.R.Y) < 1e-12);
            var sw = Envelope.Build(t, r.Poses, 20);
            var pts = sw.Body.SelectMany(Geo.FromPath).ToList();
            double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
            double pad = Envelope.PadFt + 2 / Geo.Scale;
            Assert.InRange(minX, -(t.L + t.ROH) - pad, -(t.L + t.ROH) + 1e-6);
            Assert.InRange(maxX, 100 + t.FOH - 1e-6, 100 + t.FOH + pad);
            Assert.InRange(maxY, t.W / 2 - 1e-6, t.W / 2 + pad);
            Assert.InRange(minY, -t.W / 2 - pad, -t.W / 2 + 1e-6);
            double area = Geo.Area(sw.Body);
            double rect = t.W * (100 + t.FOH + t.L + t.ROH);
            Assert.InRange(area, rect - 1e-3, rect + 2 * (t.W + 100 + t.FOH + t.L + t.ROH) * pad + 1e-3);
        }

        [Theory]
        [InlineData(37.0)]
        [InlineData(45.0)]
        [InlineData(80.0)]
        public void SteadyCircleRearRadiusClosedForm(double rf)
        {
            var t = T.Truck(T.Plain());
            var path = T.LeadArc(10, rf, 6 * Math.PI, 0.01);
            var r = Tracker.Run(t, path);
            Assert.True(r.Complete);
            var c = new V2(10, rf);
            // Last pose on the circle (before the tiny tail).
            var p = r.Poses.Last(q => q.S <= 10 + rf * 6 * Math.PI);
            double rr = V2.Dist(p.R, c);
            double want = Math.Sqrt(rf * rf - t.L * t.L);
            Assert.True(Math.Abs(rr - want) / want < 0.0005, $"rear radius {rr} vs {want}");
            // The rear axle never sits outside the closed form by more than the tolerance (never flattering inward).
            Assert.True(rr <= want * 1.0005);
        }

        [Fact]
        public void FullLockRadiiMatchTheSheetClosedForms()
        {
            var v = T.Plain(40, 40);
            var t = T.Truck(v);
            double rf = t.MinFrontRadius(true) * 1.00001;
            var path = T.LeadArc(10, rf, 8 * Math.PI, 0.01);
            var r = Tracker.Run(t, path);
            Assert.True(r.Complete);
            var c = new V2(10, rf);
            var p = r.Poses.Last(q => q.S <= 10 + rf * 8 * Math.PI);
            var n = p.H.Left;
            // Outer front tire outer edge (right side on a left turn) = curb-to-curb.
            double outerFront = V2.Dist(p.F - n * (t.Wf / 2), c);
            Assert.True(Math.Abs(outerFront - 40) / 40 < 0.0005, $"curb {outerFront}");
            // Front outer body corner = wall-to-wall.
            var body = Envelope.Body(t, p);
            double wall = body.Max(q => V2.Dist(q, c));
            Assert.True(Math.Abs(wall - t.WallToWall(true)) / wall < 0.0005, $"wall {wall} vs {t.WallToWall(true)}");
            double inner = V2.Dist(p.R + n * (t.Wr / 2), c);
            Assert.True(Math.Abs(inner - t.Inside(true)) / inner < 0.001, $"inside {inner} vs {t.Inside(true)}");
            // The envelope reaches the wall-to-wall radius (never smaller).
            var sw = Envelope.Build(t, r.Poses.Where(q => q.S > 10 + rf * 4 * Math.PI).ToList(), 0);
            double far = sw.Body.SelectMany(Geo.FromPath).Max(q => V2.Dist(q, c));
            Assert.True(far >= t.WallToWall(true) * (1 - 0.0005));
        }

        /// <summary>The front axle may follow an arc tighter than the steady-state minimum for a while (steering builds
        /// up as dδ/ds = 1/Rf - sin δ / L). The stop must come exactly where that closed-form ODE reaches the lock.</summary>
        [Fact]
        public void OverSteerStopsWhereTheSteeringOdeReachesLock()
        {
            var t = T.Truck(T.Plain());
            double rf = t.MinFrontRadius(true) * 0.99;
            var path = T.LeadArc(10, rf, 8 * Math.PI, 10);
            var r = Tracker.Run(t, path);
            Assert.False(r.Complete);
            Assert.True(r.StopLeft);
            // RK4 on the ODE from the arc start.
            double d = 0, s = 0, h = 0.001, lim = t.MaxLeft + Tracker.LockTolDeg * Math.PI / 180;
            Func<double, double> f = x => 1 / rf - Math.Sin(x) / t.L;
            while (d <= lim)
            {
                double k1 = f(d), k2 = f(d + h / 2 * k1), k3 = f(d + h / 2 * k2), k4 = f(d + h * k3);
                d += h / 6 * (k1 + 2 * k2 + 2 * k3 + k4); s += h;
                Assert.True(s < 10000);
            }
            Assert.InRange(r.StopS, 10 + s - 0.1, 10 + s + 0.1);
            Assert.True(r.Poses.Last().S < r.StopS);
            foreach (var p in r.Poses) Assert.True(Math.Abs(p.Delta) <= lim + 1e-12);
            Assert.Contains("cannot steer", r.StopMessage(false));
        }

        [Fact]
        public void ArcAtFullLockIsFeasibleForever()
        {
            var t = T.Truck(T.Plain());
            var r = Tracker.Run(t, T.LeadArc(10, t.MinFrontRadius(true), 10 * Math.PI, 10));
            Assert.True(r.Complete);
        }

        [Fact]
        public void SharpCornerBeyondLockStopsAtTheCorner()
        {
            var t = T.Truck(T.Plain());
            var path = new DrivePath(new[] { Seg.Line(new V2(0, 0), new V2(50, 0)), Seg.Line(new V2(50, 0), new V2(50, 50)) });
            var r = Tracker.Run(t, path);
            Assert.False(r.Complete);
            Assert.Equal(50, r.StopS, 6);
            Assert.InRange(r.NeedDeg, 89.9, 90.1);
            Assert.True(r.Poses.Last().S <= 50 - 1e-9);
        }

        /// <summary>After the turn the rear axle settles onto the exit line as the closed-form tractrix:
        /// tan(a/2) = tan(a0/2) exp(-s/L), a = heading angle to the exit line. (SPEC asked for under 1% of L after 3 L;
        /// a tractrix only reaches about 5% of its start angle after 3 L, so the closed form is the test, and 1% after 6 L.)</summary>
        [Fact]
        public void ExitTractrixMatchesTheClosedForm()
        {
            var t = T.Truck(T.Plain());
            double rf = 45;
            var path = T.LeadArc(10, rf, Math.PI / 2, 7 * t.L);
            var r = Tracker.Run(t, path);
            Assert.True(r.Complete);
            double exitStart = 10 + rf * Math.PI / 2;
            var exit = new V2(0, 1);
            var p0 = r.Poses.First(q => q.S >= exitStart - 1e-9);
            double a0 = Math.Atan2(V2.Cross(exit, p0.H), V2.Dot(exit, p0.H));
            Assert.True(Math.Abs(a0) > 0.05);
            double prev = double.MaxValue; double at6L = double.NaN;
            foreach (var p in r.Poses.Where(q => q.S >= p0.S))
            {
                double a = Math.Atan2(V2.Cross(exit, p.H), V2.Dot(exit, p.H));
                double want = 2 * Math.Atan(Math.Tan(a0 / 2) * Math.Exp(-(p.S - p0.S) / t.L));
                Assert.True(Math.Abs(a - want) < 1e-9, $"a {a} want {want} at {p.S}");
                double off = Math.Abs(p.R.X - (10 + rf));
                Assert.True(off <= prev + 1e-9);
                prev = off;
                if (p.S >= exitStart + 6 * t.L && double.IsNaN(at6L)) at6L = off;
            }
            Assert.True(at6L < 0.01 * t.L, $"offset {at6L}");
        }

        [Fact]
        public void HalvingTheStepMovesTheEnvelopeLessThanAQuarterInch()
        {
            var t = T.Truck(T.Plain());
            var path = T.LeadArc(20, 34, Math.PI * 0.6, 40);
            double ds = Tracker.DefaultStep(t, path.Length);
            var a = Envelope.Build(t, Tracker.Run(t, path, ds).Poses, 0).Body;
            var b = Envelope.Build(t, Tracker.Run(t, path, ds / 2).Poses, 0).Body;
            Assert.True(T.Hausdorff(a, b) < 0.25 / 12, $"hausdorff {T.Hausdorff(a, b)}");
            // A 4x coarser step still lands within a quarter inch (the default has margin).
            var c = Envelope.Build(t, Tracker.Run(t, path, ds * 4).Poses, 0).Body;
            Assert.True(T.Hausdorff(a, c) < 0.25 / 12);
        }

        [Fact]
        public void MirroredPathGivesMirroredEnvelope()
        {
            var t = T.Truck(T.Plain());
            var a = Envelope.Build(t, Tracker.Run(t, T.LeadArc(20, 36, Math.PI / 2, 40, true)).Poses, 0).Body;
            var b = Envelope.Build(t, Tracker.Run(t, T.LeadArc(20, 36, Math.PI / 2, 40, false)).Poses, 0).Body;
            var bm = new Paths64(b.Select(p => new Path64(p.Select(q => new Point64(q.X, -q.Y)))));
            // Equal up to integer rounding and the 0.001 ft outward pad's round-join facets.
            Assert.True(T.Hausdorff(a, bm) < 2.5 * Envelope.PadFt, $"{T.Hausdorff(a, bm)}");
            Assert.Equal(Geo.Area(a), Math.Abs(Geo.Area(bm)), 4);
        }

        [Fact]
        public void AsymmetricLockUsesTheRightSide()
        {
            // Left tighter (36.24) than right (38.70), as the Charlotte sheet.
            var t = T.Truck(T.Plain(36.24, 38.70));
            Assert.True(t.MaxLeft > t.MaxRight);
            double rf = (t.MinFrontRadius(true) + t.MinFrontRadius(false)) / 2;
            Assert.True(Tracker.Run(t, T.LeadArc(10, rf, 6 * Math.PI, 5, true)).Complete);
            var right = Tracker.Run(t, T.LeadArc(10, rf, 6 * Math.PI, 5, false));
            Assert.False(right.Complete);
            Assert.False(right.StopLeft);
            Assert.Contains("(right)", right.StopMessage(false));
        }

        [Fact]
        public void EnvelopeCoversEveryBodyCornerAndTire()
        {
            var t = T.Truck();
            var r = Tracker.Run(t, T.LeadArc(15, 33, Math.PI * 0.75, 50));
            Assert.True(r.Complete);
            var sw = Envelope.Build(t, r.Poses, 20);
            double biggest = 0;
            foreach (var ch in sw.Chunks) biggest = Math.Max(biggest, Math.Abs(Geo.Area(new Paths64 { Geo.ToPath(ch.BodyHull) })));
            Assert.True(Geo.Area(sw.Body) >= biggest);
            foreach (var p in r.Poses)
            {
                foreach (var c in Envelope.Body(t, p)) Assert.True(Geo.Inside(sw.Body, c), $"body corner {c} at {p.S}");
                foreach (var tr in Envelope.TireRects(t, p)) foreach (var c in tr) Assert.True(Geo.Inside(sw.Tires, c));
            }
            Assert.Single(sw.Body.Where(q => Clipper.Area(q) > 0)); // one outer loop, no gap
        }

        [Fact]
        public void CornerTurnAtTightestRadiusIsFeasible()
        {
            var t = T.Truck();
            foreach (bool left in new[] { true, false })
            {
                double rf = t.MinFrontRadius(left);
                var p = DrivePath.CornerTurn(new V2(-100, 0), new V2(0, 0), new V2(0, 0), new V2(0, left ? 100 : -100), rf, 40, 80, out var err, out bool isLeft);
                Assert.Null(err);
                Assert.Equal(left, isLeft);
                Assert.True(Tracker.Run(t, p).Complete);
                var tight = DrivePath.CornerTurn(new V2(-100, 0), new V2(0, 0), new V2(0, 0), new V2(0, left ? 100 : -100), rf * 0.5, 40, 80, out err, out _);
                Assert.False(Tracker.Run(t, tight).Complete);
            }
            Assert.Null(DrivePath.CornerTurn(new V2(0, 0), new V2(10, 0), new V2(0, 5), new V2(10, 5), 30, 10, 10, out var e2, out _));
            Assert.Contains("parallel", e2);
        }

        [Fact]
        public void ReversedPolylineStartsAtTheOtherEnd()
        {
            var p = DrivePath.FromPolyline(new[] { new V2(0, 0), new V2(10, 0), new V2(20, 10) }, new[] { 0.0, 0.3 });
            var q = p.Reversed();
            Assert.Equal(p.Length, q.Length, 9);
            Assert.True(V2.Dist(q.PointAt(0), new V2(20, 10)) < 1e-9);
            Assert.True(V2.Dist(q.PointAt(q.Length), new V2(0, 0)) < 1e-9);
            for (double s = 0; s < p.Length; s += 0.7)
                Assert.True(V2.Dist(p.PointAt(s), q.PointAt(p.Length - s)) < 1e-9);
        }

        [Fact]
        public void BulgeArcHasTheRightRadiusAndSide()
        {
            // Quarter circle radius 10, CCW from (10,0) to (0,10) around the origin: bulge tan(pi/8).
            var s = Seg.FromBulge(new V2(10, 0), new V2(0, 10), Math.Tan(Math.PI / 8));
            Assert.Equal(10, s.R, 9);
            Assert.True(V2.Dist(s.C, new V2(0, 0)) < 1e-9);
            Assert.True(V2.Dist(s.PointAt(s.Len / 2), new V2(10 / Math.Sqrt(2), 10 / Math.Sqrt(2))) < 1e-9);
            var cw = Seg.FromBulge(new V2(10, 0), new V2(0, -10), -Math.Tan(Math.PI / 8));
            Assert.True(V2.Dist(cw.C, new V2(0, 0)) < 1e-9);
            // More than a half circle (bulge > 1).
            var big = Seg.FromBulge(new V2(10, 0), new V2(0, -10), Math.Tan(3 * Math.PI / 8));
            Assert.True(V2.Dist(big.C, new V2(0, 0)) < 1e-9);
            Assert.Equal(1.5 * Math.PI * 10, big.Len, 6);
        }
    }
}
