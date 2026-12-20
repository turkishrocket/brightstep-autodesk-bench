using System;
using System.Collections.Generic;
using System.Linq;
using FireTruckTurning.Core;
using Xunit;
using Xunit.Abstractions;

namespace FireTruckTurning.Core.Tests
{
    /// <summary>Random paths x random trucks on fresh seed sets (memory: fixed seeds overfit). FTT_SEEDOFF moves every set;
    /// FTT_FUZZ_N sets the count per set (default 500).</summary>
    public class FuzzTests
    {
        readonly ITestOutputHelper _out;
        public FuzzTests(ITestOutputHelper o) { _out = o; }

        static int SeedOff => int.TryParse(Environment.GetEnvironmentVariable("FTT_SEEDOFF"), out int s) ? s : 0;
        static int N => int.TryParse(Environment.GetEnvironmentVariable("FTT_FUZZ_N"), out int n) ? n : 500;

        static Vehicle RandomVehicle(Random r)
        {
            double L = 12 + r.NextDouble() * 13;
            double wf = 7.5 + r.NextDouble() * 1.0, wr = 7.5 + r.NextDouble() * 1.0;
            double rrMin = wr / 2 + 2 + r.NextDouble() * 15;
            double cl = Math.Sqrt(Math.Pow(rrMin + wf / 2, 2) + L * L);
            double cr = Math.Sqrt(Math.Pow(rrMin + r.NextDouble() * 4 + wf / 2, 2) + L * L);
            return new Vehicle
            {
                Name = "fuzz", Source = "fuzz", Wheelbase = new Length(Math.Round(L * 12, 2), "in"),
                FrontOverhang = new Length(3 + r.NextDouble() * 5, "ft"), RearOverhang = new Length(4 + r.NextDouble() * 10, "ft"),
                BodyWidth = new Length(Math.Round((8 + r.NextDouble() * 0.7) * 304.8), "mm"), FrontTireWidth = new Length(wf, "ft"),
                RearTireWidth = new Length(wr, "ft"), CurbLeft = new Length(cl, "ft"), CurbRight = new Length(cr * 0.3048, "m"),
            };
        }

        /// <summary>Tangent-continuous lines and arcs; arcs no tighter than ratio x the side's steady minimum radius.</summary>
        static DrivePath RandomPath(Random r, Truck t, double minRatio, double maxRatio)
        {
            var segs = new List<Seg>();
            var p = new V2(r.NextDouble() * 100, r.NextDouble() * 100);
            var dir = V2.FromAngle(r.NextDouble() * 2 * Math.PI);
            double lead = 5 + r.NextDouble() * 15;
            segs.Add(Seg.Line(p, p + dir * lead)); p = p + dir * lead;
            int n = 1 + r.Next(3);
            for (int i = 0; i < n; i++)
            {
                bool left = r.Next(2) == 0;
                double rf = t.MinFrontRadius(left) * (minRatio + r.NextDouble() * (maxRatio - minRatio));
                double sweep = (20 + r.NextDouble() * 130) * Math.PI / 180 * (left ? 1 : -1);
                var c = p + (left ? dir.Left : dir.Left * -1) * rf;
                var arc = Seg.Arc(c, rf, (p - c).Angle, sweep);
                segs.Add(arc);
                p = arc.B; dir = arc.TangentAt(arc.Len);
                double gap = r.NextDouble() * 30;
                if (gap > 0.5) { segs.Add(Seg.Line(p, p + dir * gap)); p = p + dir * gap; }
            }
            return new DrivePath(segs);
        }

        static bool InQuad(V2[] q, V2 p)
        {
            bool pos = false, neg = false;
            for (int i = 0; i < 4; i++)
            {
                double c = V2.Cross(q[(i + 1) % 4] - q[i], p - q[i]);
                if (c > 0) pos = true; else if (c < 0) neg = true;
            }
            return !(pos && neg);
        }

        static bool SegTouchesQuad(V2 a, V2 b, V2[] q)
        {
            if (InQuad(q, a) || InQuad(q, b)) return true;
            for (int i = 0; i < 4; i++) if (Geo.SegSegDist(a, b, q[i], q[(i + 1) % 4]) == 0) return true;
            return false;
        }

        static double DistToQuad(V2 a, V2 b, V2[] q)
        {
            if (SegTouchesQuad(a, b, q)) return 0;
            double d = double.MaxValue;
            for (int i = 0; i < 4; i++) d = Math.Min(d, Geo.SegSegDist(a, b, q[i], q[(i + 1) % 4]));
            return d;
        }

        [Theory]
        [InlineData(70001)]
        [InlineData(110003)]
        [InlineData(150007)]
        public void FeasiblePathsKeepEveryInvariant(int seedBase)
        {
            var r = new Random(seedBase + SeedOff);
            int done = 0, conflictsChecked = 0, listed = 0;
            for (int i = 0; i < N; i++)
            {
                var v = RandomVehicle(r);
                var checks = new List<CheckLine>();
                var t = VehicleCheck.Derive(v, checks);
                Assert.True(t != null, string.Join(" | ", checks));
                var path = RandomPath(r, t, 1.0005, 3);
                var tr = Tracker.Run(t, path);
                Assert.True(tr.Complete, $"seed {seedBase} i {i}: stopped at {tr.StopS} need {tr.NeedDeg} max {tr.MaxDeg}");
                foreach (var p in tr.Poses)
                {
                    Assert.True(Math.Abs(V2.Dist(p.F, p.R) - t.L) / t.L < 1e-9);
                    Assert.True(Math.Abs(p.Delta) <= t.MaxFor(p.Delta > 0) + Tracker.LockTolDeg * Math.PI / 180);
                }
                var sw = Envelope.Build(t, tr.Poses, 20);
                // One outer loop (connected, no gap); holes are allowed where the path loops back (cover test below).
                Assert.Single(sw.Body.Where(q => Clipper2Lib.Clipper.Area(q) > 0));
                // Cover: a sample of poses, every corner of body and tires inside.
                for (int k = 0; k < tr.Poses.Count; k += Math.Max(1, tr.Poses.Count / 25))
                {
                    foreach (var c in Envelope.Body(t, tr.Poses[k])) Assert.True(Geo.Inside(sw.Body, c), $"seed {seedBase} i {i} pose {k}");
                    foreach (var q in Envelope.TireRects(t, tr.Poses[k])) foreach (var c in q) Assert.True(Geo.Inside(sw.Tires, c));
                }
                // Same input, same output.
                var tr2 = Tracker.Run(t, path);
                Assert.Equal(tr.Poses.Count, tr2.Poses.Count);
                Assert.Equal(Geo.Area(sw.Body), Geo.Area(Envelope.Build(t, tr2.Poses, 20).Body));

                if (i % 10 == 0)
                {
                    // Conflicts: random segments near the path; brute force over every pose's body / tire rectangles.
                    var obs = new List<Obstacle>();
                    var pts = sw.Body[0];
                    for (int j = 0; j < 30; j++)
                    {
                        var basePt = Geo.FromPath(pts)[r.Next(pts.Count)] + new V2(r.NextDouble() * 6 - 3, r.NextDouble() * 6 - 3);
                        var b = basePt + V2.FromAngle(r.NextDouble() * 6.3) * (0.2 + r.NextDouble() * 4);
                        obs.Add(new Obstacle { Id = "o" + j, Layer = "X", Kind = j % 2 == 0 ? ObstacleKind.Curb : ObstacleKind.Wall, Points = { basePt, b } });
                    }
                    var res = Conflicts.Find(sw, obs, 0);
                    var ids = new HashSet<string>(res.Conflicts.Select(c => c.Obstacle.Id));
                    foreach (var ob in obs)
                    {
                        bool touch = false; double near = double.MaxValue;
                        foreach (var p in tr.Poses)
                        {
                            var quads = ob.Kind == ObstacleKind.Wall ? new[] { Envelope.Body(t, p) } : Envelope.TireRects(t, p);
                            foreach (var q in quads) if (SegTouchesQuad(ob.Points[0], ob.Points[1], q)) { touch = true; break; }
                            if (touch) break;
                            if (ob.Kind == ObstacleKind.Wall) near = Math.Min(near, DistToQuad(ob.Points[0], ob.Points[1], Envelope.Body(t, p)));
                        }
                        conflictsChecked++;
                        if (touch) Assert.True(ids.Contains(ob.Id), $"seed {seedBase} i {i}: {ob.Id} ({ob.Kind}) touches the truck but is not listed");
                        // A listed wall is never far from the truck (no wild false alarms): within 0.05 ft of some pose.
                        if (ids.Contains(ob.Id) && ob.Kind == ObstacleKind.Wall && !touch) Assert.True(near < 0.05, $"{ob.Id} listed at {near} ft");
                        if (ids.Contains(ob.Id)) listed++;
                    }
                }
                done++;
            }
            _out.WriteLine($"seed {seedBase + SeedOff}: {done} paths, {conflictsChecked} obstacles brute-checked, {listed} listed");
        }

        [Theory]
        [InlineData(70011)]
        [InlineData(110013)]
        [InlineData(150017)]
        public void InfeasiblePathsStopAtTheFirstOverSteer(int seedBase)
        {
            var r = new Random(seedBase + SeedOff);
            int stopped = 0;
            for (int i = 0; i < N / 5; i++)
            {
                var t = VehicleCheck.Derive(RandomVehicle(r), new List<CheckLine>());
                var path = RandomPath(r, t, 0.3, 0.9);
                var tr = Tracker.Run(t, path);
                if (tr.Complete) continue; // a short tight arc can be within lock (steering builds up); covered by the ODE test
                stopped++;
                double lim = Tracker.LockTolDeg * Math.PI / 180;
                Assert.True(tr.NeedDeg > tr.MaxDeg);
                foreach (var p in tr.Poses) Assert.True(Math.Abs(p.Delta) <= t.MaxFor(p.Delta > 0) + lim);
                Assert.True(tr.Poses.Last().S < tr.StopS);
                // Driving only up to the last drawn pose is feasible: the stop is the first over-steer, not a later one.
                var cut = new DrivePath(TrimSegs(path, tr.Poses.Last().S));
                Assert.True(Tracker.Run(t, cut, Tracker.DefaultStep(t, path.Length)).Complete);
            }
            Assert.True(stopped > N / 20, $"only {stopped} stopped");
        }

        static IEnumerable<Seg> TrimSegs(DrivePath p, double upTo)
        {
            double s = 0;
            foreach (var g in p.Segs)
            {
                if (s >= upTo - 1e-12) yield break;
                double len = g.Len;
                if (s + len <= upTo) { yield return g; s += len; continue; }
                double keep = upTo - s;
                if (g.IsArc) yield return Seg.Arc(g.C, g.R, g.A0, Math.Sign(g.Sweep) * keep / g.R);
                else yield return Seg.Line(g.A, g.PointAt(keep));
                yield break;
            }
        }
    }
}
