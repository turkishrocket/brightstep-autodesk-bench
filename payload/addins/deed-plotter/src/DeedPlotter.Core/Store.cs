using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeedPlotter.Core
{
    /// <summary>
    /// The deed kept on the plotted polyline (SPEC Decisions: Data in the drawing): call table, source text, settings and
    /// point of beginning, as one text, split into chunks for the Xrecord. Round-trips exactly.
    /// </summary>
    public sealed class DeedRecord
    {
        public const int Version = 1;
        public string Name = "";
        public string SourceText = "";
        public Settings Settings = new Settings();
        public List<Call> Calls = new List<Call>();
        public double? DeedAreaSqFt;
        public double PobX, PobY;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string E(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");
        static string U(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 't' ? '\t' : n == 'n' ? '\n' : n == 'r' ? '\r' : n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }
        static string D(double? v) => v == null ? "" : v.Value.ToString("R", Inv);
        static double? P(string s) => string.IsNullOrEmpty(s) ? (double?)null : double.Parse(s, Inv);

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append("DEED\t").Append(Version).Append('\t').Append(E(Name)).Append('\t').Append(D(DeedAreaSqFt)).Append('\t')
              .Append(D(PobX)).Append('\t').Append(D(PobY)).Append('\t').Append(D(Settings.RotationDeg)).Append('\t')
              .Append((int)Settings.Vara).Append('\t').Append((int)Settings.Foot).Append('\t').Append(Settings.CallNumbers ? 1 : 0).Append('\n');
            sb.Append("TEXT\t").Append(E(SourceText)).Append('\n');
            foreach (var c in Calls)
                sb.Append("CALL\t").Append(string.Join("\t", new[] {
                    ((int)c.Kind).ToString(Inv), D(c.Azimuth), D(c.Distance), ((int)c.Unit).ToString(Inv), D(c.Radius), D(c.Arc), D(c.DeltaDeg), D(c.Chord),
                    c.Right == null ? "" : c.Right.Value ? "1" : "0", c.Tie ? "1" : "0", E(c.EndWords), E(c.Source),
                    c.SourceIndex.ToString(Inv), c.SourceLength.ToString(Inv), E(string.Join("\u001f", c.ParserNotes)) })).Append('\n');
            return sb.ToString();
        }

        public static DeedRecord Deserialize(string text)
        {
            var r = new DeedRecord();
            foreach (var line in (text ?? "").Split('\n'))
            {
                if (line.Length == 0) continue;
                var f = line.Split('\t');
                switch (f[0])
                {
                    case "DEED":
                        if (int.Parse(f[1], Inv) > Version) throw new FormatException("This deed was saved by a newer version of Deed Plotter.");
                        r.Name = U(f[2]); r.DeedAreaSqFt = P(f[3]); r.PobX = P(f[4]) ?? 0; r.PobY = P(f[5]) ?? 0;
                        r.Settings = new Settings { RotationDeg = P(f[6]) ?? 0, Vara = (VaraKind)int.Parse(f[7], Inv), Foot = (FootKind)int.Parse(f[8], Inv), CallNumbers = f[9] == "1" };
                        break;
                    case "TEXT": r.SourceText = U(f[1]); break;
                    case "CALL":
                        var c = new Call
                        {
                            Kind = (CallKind)int.Parse(f[1], Inv), Azimuth = P(f[2]), Distance = P(f[3]), Unit = (DistUnit)int.Parse(f[4], Inv),
                            Radius = P(f[5]), Arc = P(f[6]), DeltaDeg = P(f[7]), Chord = P(f[8]),
                            Right = f[9] == "" ? (bool?)null : f[9] == "1", Tie = f[10] == "1", EndWords = U(f[11]), Source = U(f[12]),
                            SourceIndex = int.Parse(f[13], Inv), SourceLength = int.Parse(f[14], Inv),
                        };
                        var notes = U(f[15]);
                        c.ParserNotes = notes.Length == 0 ? new List<string>() : notes.Split('\u001f').ToList();
                        r.Calls.Add(c);
                        break;
                }
            }
            return r;
        }

        /// <summary>Chunks for Xrecord text values (AutoCAD strings: kept well under the 2,049 character limit).</summary>
        public static List<string> Chunk(string s, int size = 250)
        {
            var r = new List<string>();
            for (int i = 0; i < s.Length; i += size) r.Add(s.Substring(i, Math.Min(size, s.Length - i)));
            if (r.Count == 0) r.Add("");
            return r;
        }
    }

    /// <summary>Edits of the call table (SPEC Story 2). A cell that can't be read leaves the value empty, so the row shows Check.</summary>
    public static class Edit
    {
        public enum Column { Type, Bearing, Distance, Unit, Radius, Arc, Delta, Chord, Direction }

        public static void Apply(Call c, Column col, string text, Settings s)
        {
            text = (text ?? "").Trim();
            c.ParserNotes.Clear();   // the user fixed this row
            switch (col)
            {
                case Column.Type:
                    c.Kind = text.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? CallKind.Curve : CallKind.Line;
                    if (text.StartsWith("t", StringComparison.OrdinalIgnoreCase)) c.Tie = true; else c.Tie = false;
                    break;
                case Column.Bearing: c.Azimuth = Angles.ParseBearingCell(text); if (c.Azimuth == null && text.Length > 0) c.ParserNotes.Add("bearing \"" + text + "\" not read"); break;
                case Column.Distance: c.Distance = Len(c, text); break;
                case Column.Unit:
                    var u = Units.Parse(text.Split(' ')[0]);
                    if (u == DistUnit.None) c.ParserNotes.Add("unit \"" + text + "\" not known"); else c.Unit = u;
                    break;
                case Column.Radius: c.Radius = Len(c, text); break;
                case Column.Arc: c.Arc = Len(c, text); break;
                case Column.Chord: c.Chord = Len(c, text); break;
                case Column.Delta:
                    c.DeltaDeg = Angles.ParseAngleCell(text);
                    if (c.DeltaDeg == null && text.Length > 0) c.ParserNotes.Add("delta \"" + text + "\" not read");
                    break;
                case Column.Direction:
                    if (text.StartsWith("r", StringComparison.OrdinalIgnoreCase)) c.Right = true;
                    else if (text.StartsWith("l", StringComparison.OrdinalIgnoreCase)) c.Right = false;
                    else c.Right = null;
                    break;
            }
        }

        static double? Len(Call c, string text)
        {
            if (text.Length == 0) return null;
            var v = Parser.Num(text.TrimEnd('\'', ' ').Replace("ft", "").Trim());
            if (v == null || v <= 0) { c.ParserNotes.Add("\"" + text + "\" is not a length"); return null; }
            return v;
        }
    }

    /// <summary>Reads text from a PDF or image on this PC (Windows OCR). Lives in the host layer; v1 works fully without it.</summary>
    public interface IOcrReader
    {
        /// <summary>Text of every page, pages joined by a blank line. Throws with a plain message when it can't read.</summary>
        string ReadFile(string path);
    }
}
