using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeedPlotter.Core
{
    /// <summary>The closure report (SPEC Story 4): rows for the AutoCAD Table and the CSV.</summary>
    public static class Report
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<(string label, string value)> Rows(PlotResult p, ParseResult parse, string unitLabel = "ft")
        {
            var rows = new List<(string, string)>();
            int checks = parse?.Calls.Count(c => !c.IsOk) ?? p.CheckCount;
            if (checks > 0) rows.Add(("Check", checks + (checks == 1 ? " call needs" : " calls need") + " checking"));
            if (p.NotDrawn > 0) rows.Add(("Not drawn", p.NotDrawn + (p.NotDrawn == 1 ? " call" : " calls") + " (see the call table)"));
            rows.Add(("Calls drawn", p.SegmentCall.Count.ToString(Inv)));
            rows.Add(("Perimeter", p.Perimeter.ToString("#,##0.00", Inv) + " ft"));
            if (p.Precision == null) rows.Add(("Misclosure", "0.00 ft (closes)"));
            else
            {
                rows.Add(("Misclosure", p.MisclosureDist.ToString("#,##0.00", Inv) + " ft, " + Angles.FormatBearing(p.MisclosureAz)));
                rows.Add(("Precision", "1:" + Math.Floor(p.Precision.Value).ToString("#,##0", Inv)));
            }
            rows.Add(("Computed area", p.AreaSqFt.ToString("#,##0", Inv) + " sq ft = " + (p.AreaSqFt / 43560).ToString("#,##0.000", Inv) + " acres"));
            if (parse?.DeedAreaSqFt != null)
            {
                double d = parse.DeedAreaSqFt.Value;
                rows.Add(("Deed area", d.ToString("#,##0", Inv) + " sq ft = " + (d / 43560).ToString("#,##0.000", Inv) + " acres"));
                double diff = p.AreaSqFt - d;
                rows.Add(("Difference", (diff >= 0 ? "+" : "") + diff.ToString("#,##0", Inv) + " sq ft = " + (diff >= 0 ? "+" : "") + (diff / 43560).ToString("0.000", Inv) + " acres"));
            }
            else rows.Add(("Deed area", "not stated in the text"));
            rows.Add(("Note", Product.NotASurvey));
            return rows;
        }

        /// <summary>CSV: the call table, a blank line, then the closure rows.</summary>
        public static string Csv(IList<Call> calls, PlotResult p, ParseResult parse, Settings s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("#,Type,Bearing,Distance,Unit,Radius,Arc,Delta,Chord,Direction,Status,Check,Words");
            for (int i = 0; i < calls.Count; i++)
            {
                var c = calls[i];
                sb.AppendLine(string.Join(",", new[] {
                    (i + 1).ToString(Inv), c.Tie ? "Tie" : c.Kind.ToString(), c.Azimuth == null ? "" : Angles.FormatBearing(c.Azimuth.Value),
                    N(c.Distance), Units.Short(c.Unit, s), N(c.Radius), N(c.Arc), c.DeltaDeg == null ? "" : Angles.FormatDms(c.DeltaDeg.Value),
                    N(c.Chord), c.Right == null ? "" : c.Right.Value ? "Right" : "Left", c.Status, c.CheckText, c.EndWords }.Select(Q)));
            }
            sb.AppendLine();
            foreach (var (l, v) in Rows(p, parse)) sb.AppendLine(Q(l) + "," + Q(v));
            return sb.ToString();
        }

        static string N(double? v) => v == null ? "" : v.Value.ToString("0.00##", Inv);
        static string Q(string s)
        {
            s ??= "";
            // a leading = + - @ would run as a formula in Excel
            if (s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>Label text for a call (SPEC Story 3): "N 45°30'15" E  123.45'" or "R=50.00' L=39.27' Δ=45°00'00" CB=... CH=...".</summary>
        public static string Label(Call c, CurveSolution sol, Settings s)
        {
            string u = c.Unit == DistUnit.Feet ? "'" : " " + Units.Short(c.Unit, s);
            string F(double v) => v.ToString("0.00", Inv) + u;
            if (c.Kind == CallKind.Line) return Angles.FormatBearing(c.Azimuth.Value) + "  " + F(c.Distance.Value);
            double toUnit = 1 / Units.ToFeet(1, c.Unit, s);
            return "R=" + F(sol.R * toUnit) + " L=" + F(sol.ArcLen * toUnit) + " Δ=" + Angles.FormatDms(sol.DeltaDeg) +
                   "\nCB=" + Angles.FormatBearing(Angles.Norm(sol.ChordAz - s.RotationDeg)) + " CH=" + F(sol.ChordLen * toUnit);
        }
    }
}
