using System;
using System.Collections.Generic;
using System.Linq;

namespace DeedPlotter.Core
{
    /// <summary>A polyline vertex in feet (X east, Y north); Bulge is for the segment that starts here (AutoCAD sign: + = counter-clockwise).</summary>
    public struct Vertex
    {
        public double X, Y, Bulge;
        public Vertex(double x, double y, double bulge = 0) { X = x; Y = y; Bulge = bulge; }
        public override string ToString() => X.ToString("0.000") + "," + Y.ToString("0.000") + (Bulge != 0 ? " b" + Bulge.ToString("0.0000") : "");
    }

    /// <summary>Resolved curve: radius and central angle in feet/degrees, chord azimuth and length.</summary>
    public sealed class CurveSolution
    {
        public double R, DeltaDeg, ChordAz, ChordLen, ArcLen;
        public bool Right;
    }

    public sealed class PlotResult
    {
        /// <summary>Vertices from the point of beginning (0,0). When the tract closes, the last point is not repeated.</summary>
        public List<Vertex> Vertices = new List<Vertex>();
        /// <summary>For each drawn segment, the index of its call in the call list.</summary>
        public List<int> SegmentCall = new List<int>();
        /// <summary>For each call: its resolved curve (null for lines and undrawn calls).</summary>
        public Dictionary<int, CurveSolution> Curves = new Dictionary<int, CurveSolution>();
        public bool Closed;
        public double EndX, EndY;
        public double Perimeter, MisclosureDist, MisclosureAz;
        /// <summary>Perimeter / misclosure; null when it closes exactly (under 0.005 ft).</summary>
        public double? Precision;
        public double AreaSqFt;
        public int CheckCount, NotDrawn;
    }

    /// <summary>Calls -> polyline geometry, closure and area (SPEC Decisions: Geometry).</summary>
    public static class Plotter
    {
        public const double CloseTol = 0.005;   // ft: under this the tract closes

        public static PlotResult Plot(IList<Call> calls, Settings s = null)
        {
            s ??= new Settings();
            var r = new PlotResult();
            double x = 0, y = 0;
            double? prevExitAz = null;
            var verts = new List<Vertex> { new Vertex(0, 0) };
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                c.GeometryNotes.Clear();
                if (c.Tie || c.ValueChecks().Any(v => v.StartsWith("no bearing") || v.StartsWith("no distance") || v.StartsWith("distance must") || v.StartsWith("a curve needs") || v.StartsWith("curve direction")))
                {
                    if (!c.Tie) c.GeometryNotes.Add("not drawn");
                    r.NotDrawn++;
                    continue;
                }
                if (c.Kind == CallKind.Line)
                {
                    double az = Angles.Norm(c.Azimuth.Value + s.RotationDeg);
                    double d = Units.ToFeet(c.Distance.Value, c.Unit, s);
                    x += d * Math.Sin(Angles.Rad(az)); y += d * Math.Cos(Angles.Rad(az));
                    verts.Add(new Vertex(x, y));
                    r.SegmentCall.Add(i);
                    r.Perimeter += d;
                    prevExitAz = az;
                }
                else
                {
                    var sol = Solve(c, s, out var note);
                    if (sol == null) { c.GeometryNotes.Add(note ?? "curve values can't make a curve"); r.NotDrawn++; continue; }
                    if (note != null) c.GeometryNotes.Add(note);
                    if (c.Azimuth == null)
                    {
                        if (prevExitAz == null) { c.GeometryNotes.Add("no chord bearing and no course before it: not drawn"); r.NotDrawn++; continue; }
                        sol.ChordAz = Angles.Norm(prevExitAz.Value + (sol.Right ? 1 : -1) * sol.DeltaDeg / 2);
                        c.GeometryNotes.Add("no chord bearing: assumed tangent to the course before");
                    }
                    else sol.ChordAz = Angles.Norm(c.Azimuth.Value + s.RotationDeg);
                    var last = verts[verts.Count - 1];
                    last.Bulge = Math.Tan(Angles.Rad(sol.DeltaDeg) / 4) * (sol.Right ? -1 : 1);
                    verts[verts.Count - 1] = last;
                    x += sol.ChordLen * Math.Sin(Angles.Rad(sol.ChordAz)); y += sol.ChordLen * Math.Cos(Angles.Rad(sol.ChordAz));
                    verts.Add(new Vertex(x, y));
                    r.SegmentCall.Add(i);
                    r.Curves[i] = sol;
                    r.Perimeter += sol.ArcLen;
                    prevExitAz = Angles.Norm(sol.ChordAz + (sol.Right ? 1 : -1) * sol.DeltaDeg / 2);
                }
            }
            r.EndX = x; r.EndY = y;
            r.MisclosureDist = Math.Sqrt(x * x + y * y);
            // bearing of the closing line, from the last point back to the point of beginning
            r.MisclosureAz = r.MisclosureDist > 0 ? Angles.Norm(Angles.Deg(Math.Atan2(-x, -y))) : 0;
            r.Closed = r.SegmentCall.Count >= 2 && r.MisclosureDist < CloseTol;
            r.Precision = r.MisclosureDist < CloseTol ? (double?)null : r.Perimeter / r.MisclosureDist;
            if (r.Closed) verts.RemoveAt(verts.Count - 1);
            r.Vertices = verts;
            r.AreaSqFt = Math.Abs(SignedArea(verts));
            r.CheckCount = calls.Count(c => !c.IsOk);
            return r;
        }

        /// <summary>Signed area of a closed polyline with bulges (CCW positive): shoelace plus each circular segment.</summary>
        public static double SignedArea(IList<Vertex> v)
        {
            int n = v.Count; if (n < 2) return 0;
            double a = 0;
            for (int i = 0; i < n; i++)
            {
                var p = v[i]; var q = v[(i + 1) % n];
                a += p.X * q.Y - q.X * p.Y;
            }
            a /= 2;
            for (int i = 0; i < n; i++)
            {
                var p = v[i]; if (p.Bulge == 0) continue;
                var q = v[(i + 1) % n];
                double c = Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
                double delta = 4 * Math.Atan(Math.Abs(p.Bulge));
                double R = c / (2 * Math.Sin(delta / 2));
                a += Math.Sign(p.Bulge) * R * R / 2 * (delta - Math.Sin(delta));
            }
            return a;
        }

        /// <summary>
        /// Radius and central angle from any two of radius, arc, delta, chord (feet). Extra values must agree, else a note.
        /// Radius + chord alone: the minor arc, with a note. Null = can't be drawn (note says why).
        /// </summary>
        public static CurveSolution Solve(Call c, Settings s, out string note)
        {
            note = null;
            double? R = c.Radius.HasValue ? Units.ToFeet(c.Radius.Value, c.Unit, s) : (double?)null;
            double? L = c.Arc.HasValue ? Units.ToFeet(c.Arc.Value, c.Unit, s) : (double?)null;
            double? C = c.Chord.HasValue ? Units.ToFeet(c.Chord.Value, c.Unit, s) : (double?)null;
            double? D = c.DeltaDeg.HasValue ? Angles.Rad(c.DeltaDeg.Value) : (double?)null;
            if (c.Right == null) { note = "curve direction (left or right) not given"; return null; }
            if ((R ?? 1) <= 0 || (L ?? 1) <= 0 || (C ?? 1) <= 0 || (D ?? 1) <= 0 || (D ?? 0) >= 2 * Math.PI) { note = "a curve value is 0, negative or a full circle"; return null; }
            double r, d;
            if (R != null && D != null) { r = R.Value; d = D.Value; }
            else if (R != null && L != null) { r = R.Value; d = L.Value / r; }
            else if (L != null && D != null) { d = D.Value; r = L.Value / d; }
            else if (C != null && D != null) { d = D.Value; r = C.Value / (2 * Math.Sin(d / 2)); }
            else if (R != null && C != null)
            {
                if (C.Value > 2 * R.Value + 1e-9) { note = "chord longer than the diameter"; return null; }
                r = R.Value; d = 2 * Math.Asin(Math.Min(1, C.Value / (2 * r)));
                note = "radius and chord only: assumed the shorter arc (under a half circle)";
            }
            else if (L != null && C != null)
            {
                if (C.Value >= L.Value) { note = "chord not shorter than the arc"; return null; }
                d = SolveDeltaFromArcChord(L.Value, C.Value); r = L.Value / d;
            }
            else { note = "a curve needs two of radius, arc, delta and chord"; return null; }
            if (d >= 2 * Math.PI || d <= 0 || double.IsNaN(r)) { note = "curve values can't make a curve"; return null; }
            double arc = r * d, chord = 2 * r * Math.Sin(d / 2);
            // extra values must agree (deed rounding: 0.02 ft, or a second of delta on this radius)
            double tol = 0.02 + r * Angles.Rad(1.0 / 3600);
            var bad = new List<string>();
            if (L != null && Math.Abs(L.Value - arc) > tol) bad.Add("arc " + Fmt(c.Arc.Value) + " vs " + Fmt(Back(arc, c, s)) + " from the other values");
            if (C != null && Math.Abs(C.Value - chord) > tol) bad.Add("chord " + Fmt(c.Chord.Value) + " vs " + Fmt(Back(chord, c, s)) + " from the other values");
            if (R != null && Math.Abs(R.Value - r) > tol) bad.Add("radius " + Fmt(c.Radius.Value) + " vs " + Fmt(Back(r, c, s)) + " from the other values");
            if (D != null && Math.Abs(D.Value - d) * r > tol) bad.Add("delta " + Angles.FormatDms(c.DeltaDeg.Value) + " vs " + Angles.FormatDms(Angles.Deg(d)));
            if (bad.Count > 0) note = (note == null ? "" : note + "; ") + "curve values don't agree: " + string.Join(", ", bad);
            // the chord used for the end point: the deed's own chord if given and agreeing, else the computed one
            double useChord = (C != null && Math.Abs(C.Value - chord) <= tol) ? C.Value : chord;
            return new CurveSolution { R = r, DeltaDeg = Angles.Deg(d), ChordLen = useChord, ArcLen = arc, Right = c.Right.Value };
        }

        static double Back(double ft, Call c, Settings s) => ft / Units.ToFeet(1, c.Unit, s);
        static string Fmt(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Central angle from arc L and chord C: L/C = (d/2)/sin(d/2), solved by bisection on (0, 2 pi).</summary>
        public static double SolveDeltaFromArcChord(double L, double C)
        {
            double k = L / C, lo = 1e-12, hi = 2 * Math.PI - 1e-12;
            for (int i = 0; i < 200; i++)
            {
                double mid = (lo + hi) / 2;
                double f = (mid / 2) / Math.Sin(mid / 2);
                if (f < k) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }
    }
}
