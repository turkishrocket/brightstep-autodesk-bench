using System;
using System.Collections.Generic;
using Clipper2Lib;

namespace FireTruckTurning.Core
{
    /// <summary>Swept regions and lines of one tracked turn (feet).</summary>
    public sealed class Sweep
    {
        /// <summary>Body envelope: union of the convex hulls of the body at consecutive poses (Clipper2), padded outward.</summary>
        public Paths64 Body;
        /// <summary>Wheel area: union of the hulls of all four tire footprints together (the ground between and under the
        /// wheels, overhangs left out) at consecutive poses. Curbs are tested against it.</summary>
        public Paths64 Tires;
        /// <summary>Front left outer edge, front right outer edge, rear left inner edge, rear right inner edge.</summary>
        public List<V2>[] Tracks;
        /// <summary>Body outlines at the start, every interval and the end (closed, 4 corners).</summary>
        public List<V2[]> Outlines;
        /// <summary>Per chunk: path distance range and the body / tire hulls (for station lookup).</summary>
        public List<Chunk> Chunks;
    }

    public sealed class Chunk
    {
        public double S0, S1;
        public List<V2> BodyHull;
        public List<V2> WheelHull;
        public double MinX, MinY, MaxX, MaxY;
    }

    public static class Envelope
    {
        /// <summary>Front axle travel per hull chunk (feet). The hull of all poses in a chunk contains every pose in it.</summary>
        public const double ChunkFt = 0.5;
        /// <summary>Outward pad (feet) that covers the corner arcs between samples and integer rounding. Only enlarges.</summary>
        public const double PadFt = 0.001;

        public static V2[] Body(Truck t, Pose p)
        {
            var l = p.H.Left * (t.W / 2);
            var back = p.R - p.H * t.ROH;
            var front = p.F + p.H * t.FOH;
            return new[] { back - l, front - l, front + l, back + l };
        }

        static V2[] Rect(V2 c, V2 h, double len, double wid)
        {
            var a = h * (len / 2); var b = h.Left * (wid / 2);
            return new[] { c - a - b, c + a - b, c + a + b, c - a + b };
        }

        /// <summary>Footprints: front left, front right, rear left, rear right (rear = tandem group).</summary>
        public static V2[][] TireRects(Truck t, Pose p)
        {
            double fw = t.Wf - t.Tf;          // one front tire's width
            var n = p.H.Left;
            double rearLen = t.RearSpacing + t.TireLen;
            return new[]
            {
                Rect(p.F + n * (t.Tf / 2), p.H, t.TireLen, fw),
                Rect(p.F - n * (t.Tf / 2), p.H, t.TireLen, fw),
                Rect(p.R + n * (t.Wr / 2 - t.RearSet / 2), p.H, rearLen, t.RearSet),
                Rect(p.R - n * (t.Wr / 2 - t.RearSet / 2), p.H, rearLen, t.RearSet),
            };
        }

        public static Sweep Build(Truck t, IList<Pose> poses, double outlineEveryFt)
        {
            var sw = new Sweep { Chunks = new List<Chunk>(), Tracks = new List<V2>[4], Outlines = new List<V2[]>() };
            for (int i = 0; i < 4; i++) sw.Tracks[i] = new List<V2>();
            var body = new Paths64();
            var tires = new Paths64();
            if (poses.Count == 0) { sw.Body = body; sw.Tires = tires; return sw; }

            int startIdx = 0;
            while (startIdx < poses.Count)
            {
                int end = startIdx;
                while (end + 1 < poses.Count && poses[end + 1].S - poses[startIdx].S <= ChunkFt) end++;
                if (end == startIdx && end + 1 < poses.Count) end++;
                var bp = new List<V2>();
                var tp = new List<V2>();
                for (int k = startIdx; k <= end; k++)
                {
                    bp.AddRange(Body(t, poses[k]));
                    var tr = TireRects(t, poses[k]);
                    for (int i = 0; i < 4; i++) tp.AddRange(tr[i]);
                }
                var ch = new Chunk { S0 = poses[startIdx].S, S1 = poses[end].S, BodyHull = Geo.Hull(bp), WheelHull = Geo.Hull(tp) };
                ch.MinX = ch.MinY = double.MaxValue; ch.MaxX = ch.MaxY = double.MinValue;
                foreach (var v in ch.BodyHull) { ch.MinX = Math.Min(ch.MinX, v.X); ch.MinY = Math.Min(ch.MinY, v.Y); ch.MaxX = Math.Max(ch.MaxX, v.X); ch.MaxY = Math.Max(ch.MaxY, v.Y); }
                tires.Add(Geo.ToPath(ch.WheelHull));
                body.Add(Geo.ToPath(ch.BodyHull));
                sw.Chunks.Add(ch);
                if (end == poses.Count - 1) break;
                startIdx = end; // share the boundary pose: consecutive poses always sit in one hull together
            }
            sw.Body = Pad(Clipper.Union(body, FillRule.NonZero));
            sw.Tires = Pad(Clipper.Union(tires, FillRule.NonZero));

            // Tracks: thin to about 0.25 ft of travel (every pose would be tens of thousands of vertices).
            double lastS = double.NegativeInfinity;
            for (int k = 0; k < poses.Count; k++)
            {
                var p = poses[k];
                if (k != poses.Count - 1 && p.S - lastS < 0.25) continue;
                lastS = p.S;
                var n = p.H.Left;
                sw.Tracks[0].Add(p.F + n * (t.Wf / 2));
                sw.Tracks[1].Add(p.F - n * (t.Wf / 2));
                sw.Tracks[2].Add(p.R + n * (t.Wr / 2 - t.RearSet));
                sw.Tracks[3].Add(p.R - n * (t.Wr / 2 - t.RearSet));
            }

            sw.Outlines.Add(Body(t, poses[0]));
            if (outlineEveryFt > 0)
            {
                double next = outlineEveryFt;
                for (int k = 1; k < poses.Count - 1; k++)
                    if (poses[k].S >= next - 1e-9) { sw.Outlines.Add(Body(t, poses[k])); next += outlineEveryFt; }
            }
            if (poses.Count > 1) sw.Outlines.Add(Body(t, poses[poses.Count - 1]));
            return sw;
        }

        static Paths64 Pad(Paths64 p) => Clipper.InflatePaths(p, PadFt * Geo.Scale, JoinType.Round, EndType.Polygon);

        /// <summary>The region grown by a clearance (feet), round corners: only ever larger.</summary>
        public static Paths64 Grow(Paths64 p, double ft) => ft <= 0 ? p : Clipper.InflatePaths(p, ft * Geo.Scale, JoinType.Round, EndType.Polygon);
    }
}
