using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace FireTruckTurning.Core
{
    public enum ObstacleKind { Curb, Wall }

    /// <summary>A picked-layer object, already flattened to points in feet (arcs and splines at chord error &lt;= 0.1 in).</summary>
    public sealed class Obstacle
    {
        public string Id = "";
        public string Layer = "";
        public ObstacleKind Kind;
        public bool Closed;
        public List<V2> Points = new List<V2>();
    }

    public sealed class ConflictRow
    {
        public Obstacle Obstacle;
        /// <summary>Path distance range (front axle) where the truck touches it.</summary>
        public double S0, S1;
        /// <summary>How far the obstacle reaches inside the region (feet; the region includes the clearance).</summary>
        public double Depth;
        /// <summary>Closed overlap areas, for the red hatch (may be empty for a curb line).</summary>
        public Paths64 Overlap = new Paths64();
        /// <summary>Pieces of the obstacle inside the region.</summary>
        public Paths64 InsidePieces = new Paths64();
    }

    public sealed class NearRow
    {
        public Obstacle Obstacle;
        /// <summary>Smallest distance to the swept region the obstacle is tested against (feet).</summary>
        public double Clearance;
    }

    public sealed class ConflictResult
    {
        public readonly List<ConflictRow> Conflicts = new List<ConflictRow>();
        public readonly List<NearRow> Near = new List<NearRow>();
    }

    /// <summary>Curb objects are tested against the wheel area (between and under the wheels; the body may overhang a
    /// curb); wall objects against the
    /// body envelope. The clearance grows each region before the test (round joins).</summary>
    public static class Conflicts
    {
        public const double SampleFt = 0.01;
        /// <summary>Obstacles closer than this (and not in conflict) get a clearance row.</summary>
        public const double NearFt = 5.0;

        public static ConflictResult Find(Sweep sw, IList<Obstacle> obstacles, double clearanceFt)
        {
            var res = new ConflictResult();
            var grownBody = Envelope.Grow(sw.Body, clearanceFt);
            var grownTires = Envelope.Grow(sw.Tires, clearanceFt);
            var edgesBody = Edges(grownBody); var edgesTires = Edges(grownTires);
            var rawBody = Edges(sw.Body); var rawTires = Edges(sw.Tires);
            foreach (var ob in obstacles)
            {
                if (ob.Points.Count < (ob.Closed ? 3 : 2)) continue;
                bool curb = ob.Kind == ObstacleKind.Curb;
                var region = curb ? grownTires : grownBody;
                var edges = curb ? edgesTires : edgesBody;
                var path = Geo.ToPath(ob.Points);
                var c = new Clipper64();
                var openPath = new Path64(path);
                if (ob.Closed) openPath.Add(path[0]);
                c.AddOpenSubject(openPath);
                c.AddClip(region);
                var closedOut = new Paths64(); var openOut = new Paths64();
                c.Execute(ClipType.Intersection, FillRule.NonZero, closedOut, openOut);
                Paths64 overlap = new Paths64();
                if (ob.Closed)
                {
                    overlap = Clipper.Intersect(new Paths64 { path }, region, FillRule.NonZero);
                    if (Math.Abs(Geo.Area(overlap)) < 1e-10) overlap = new Paths64();
                }
                if (openOut.Count == 0 && overlap.Count == 0)
                {
                    double d = MinDist(ob, curb ? rawTires : rawBody);
                    if (d <= NearFt) res.Near.Add(new NearRow { Obstacle = ob, Clearance = d });
                    continue;
                }
                var row = new ConflictRow { Obstacle = ob, Overlap = overlap, InsidePieces = openOut };
                var samples = new List<V2>();
                foreach (var piece in openOut) samples.AddRange(Geo.Densify(Geo.FromPath(piece), false, SampleFt));
                foreach (var piece in overlap) samples.AddRange(Geo.Densify(Geo.FromPath(piece), true, SampleFt));
                double depth = 0;
                foreach (var s in samples) depth = Math.Max(depth, EdgeDist(edges, s));
                row.Depth = depth;
                row.S0 = double.MaxValue; row.S1 = double.MinValue;
                foreach (var s in samples)
                {
                    foreach (var ch in sw.Chunks)
                    {
                        double g = clearanceFt + 0.01;
                        if (s.X < ch.MinX - g - 2 || s.X > ch.MaxX + g + 2 || s.Y < ch.MinY - g - 2 || s.Y > ch.MaxY + g + 2) continue;
                        bool hit = NearConvex(curb ? ch.WheelHull : ch.BodyHull, s, g);
                        if (hit) { row.S0 = Math.Min(row.S0, ch.S0); row.S1 = Math.Max(row.S1, ch.S1); }
                    }
                }
                if (row.S0 == double.MaxValue) { row.S0 = 0; row.S1 = sw.Chunks.Count > 0 ? sw.Chunks[sw.Chunks.Count - 1].S1 : 0; }
                res.Conflicts.Add(row);
            }
            res.Conflicts.Sort((a, b) => a.S0.CompareTo(b.S0));
            res.Near.Sort((a, b) => a.Clearance.CompareTo(b.Clearance));
            return res;
        }

        /// <summary>Inside the convex CCW hull or within g of it.</summary>
        static bool NearConvex(List<V2> h, V2 p, double g)
        {
            bool inside = true;
            for (int i = 0; i < h.Count; i++)
            {
                var a = h[i]; var b = h[(i + 1) % h.Count];
                if (V2.Cross(b - a, p - a) < 0) { inside = false; break; }
            }
            if (inside) return true;
            for (int i = 0; i < h.Count; i++) if (Geo.SegDist(p, h[i], h[(i + 1) % h.Count]) <= g) return true;
            return false;
        }

        struct Edge { public V2 A, B; public double MinX, MinY, MaxX, MaxY; }

        static List<Edge> Edges(Paths64 region)
        {
            var r = new List<Edge>();
            foreach (var p in region)
            {
                var v = Geo.FromPath(p);
                for (int i = 0; i < v.Count; i++)
                {
                    var a = v[i]; var b = v[(i + 1) % v.Count];
                    r.Add(new Edge { A = a, B = b, MinX = Math.Min(a.X, b.X), MinY = Math.Min(a.Y, b.Y), MaxX = Math.Max(a.X, b.X), MaxY = Math.Max(a.Y, b.Y) });
                }
            }
            return r;
        }

        static double EdgeDist(List<Edge> edges, V2 p)
        {
            double best = double.MaxValue;
            foreach (var e in edges)
            {
                double bx = Math.Max(0, Math.Max(e.MinX - p.X, p.X - e.MaxX)), by = Math.Max(0, Math.Max(e.MinY - p.Y, p.Y - e.MaxY));
                if (bx * bx + by * by >= best * best) continue;
                double d = Geo.SegDist(p, e.A, e.B);
                if (d < best) best = d;
            }
            return best;
        }

        static double MinDist(Obstacle ob, List<Edge> edges)
        {
            double best = double.MaxValue;
            int n = ob.Points.Count, segs = ob.Closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                var a = ob.Points[i]; var b = ob.Points[(i + 1) % n];
                double minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X), minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y);
                foreach (var e in edges)
                {
                    double gx = Math.Max(0, Math.Max(e.MinX - maxX, minX - e.MaxX)), gy = Math.Max(0, Math.Max(e.MinY - maxY, minY - e.MaxY));
                    double lb = Math.Sqrt(gx * gx + gy * gy);
                    if (lb >= best || lb > NearFt) continue;
                    double d = Geo.SegSegDist(a, b, e.A, e.B);
                    if (d < best) best = d;
                }
            }
            return best;
        }
    }
}
