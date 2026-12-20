using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FireTruckTurning.Core
{
    /// <summary>A single-unit truck as the user types it from the department's turning data sheet.</summary>
    public sealed class Vehicle
    {
        public string Name = "";
        /// <summary>Where the numbers come from, e.g. "Charlotte FD turning sheet Rev 03/30/2023". Printed in the table.</summary>
        public string Source = "";
        public Length Wheelbase = Length.None;
        /// <summary>Front axle to the bumper face (bumper extension included).</summary>
        public Length FrontOverhang = Length.None;
        /// <summary>Rear axle (tandem middle) to the rear face.</summary>
        public Length RearOverhang = Length.None;
        /// <summary>Widest of body and bumper.</summary>
        public Length BodyWidth = Length.None;
        /// <summary>Front tires, outside edge to outside edge.</summary>
        public Length FrontTireWidth = Length.None;
        /// <summary>Rear tires, outside edge to outside edge.</summary>
        public Length RearTireWidth = Length.None;
        public Length CurbLeft = Length.None, CurbRight = Length.None;
        public Length WallLeft = Length.None, WallRight = Length.None;
        /// <summary>Outside front tire turn angle, degrees; NaN = not typed.</summary>
        public double AngleLeft = double.NaN, AngleRight = double.NaN;
        /// <summary>"curb" (default, the value reviewers check) or "angle".</summary>
        public string Drive = "curb";
        // Details (defaults shown on the form).
        /// <summary>Front tire center to center; empty = front tire width minus 12 in.</summary>
        public Length FrontTrack = Length.None;
        /// <summary>Tire footprint length; empty = 40 in.</summary>
        public Length TireLength = Length.None;
        /// <summary>Width of one side's rear tire set (duals); empty = 24 in.</summary>
        public Length RearTireSetWidth = Length.None;
        /// <summary>Tandem rear axle spacing (first to last rear axle); empty = 54 in; type 0 for a single rear axle.</summary>
        public Length RearAxleSpacing = Length.None;

        public Vehicle Clone() => (Vehicle)MemberwiseClone();

        /// <summary>The example truck: Charlotte NC turning data sheet (Rev 03/30/2023) public numbers; the overhangs and
        /// tire widths are NOT on that sheet and are marked example.</summary>
        public static Vehicle Example() => new Vehicle
        {
            Name = "Example only: replace with your department's sheet",
            Source = "Charlotte NC turning data sheet Rev 03/30/2023 (wheelbase, bumper width, radii, angles); overhangs and tire widths are example values",
            Wheelbase = new Length(250, "in"),
            FrontOverhang = new Length(69, "in"),
            RearOverhang = new Length(150, "in"),
            BodyWidth = new Length(104.4, "in"),
            FrontTireWidth = new Length(96, "in"),
            RearTireWidth = new Length(96, "in"),
            CurbLeft = new Length(36.24, "ft"), CurbRight = new Length(38.70, "ft"),
            WallLeft = new Length(40.07, "ft"), WallRight = new Length(42.31, "ft"),
            AngleLeft = 33.5, AngleRight = 31.0,
        };

        // ---------- JSON (flat object; every value a string, lengths as "<number> <unit>") ----------
        static readonly string[] Keys = { "name", "source", "wheelbase", "frontOverhang", "rearOverhang", "bodyWidth",
            "frontTireWidth", "rearTireWidth", "curbLeft", "curbRight", "wallLeft", "wallRight", "angleLeft", "angleRight",
            "drive", "frontTrack", "tireLength", "rearTireSetWidth", "rearAxleSpacing" };

        public Dictionary<string, string> ToMap()
        {
            string A(double d) => double.IsNaN(d) ? "" : d.ToString("0.###", CultureInfo.InvariantCulture);
            return new Dictionary<string, string>
            {
                ["name"] = Name ?? "", ["source"] = Source ?? "", ["wheelbase"] = Wheelbase.ToString(),
                ["frontOverhang"] = FrontOverhang.ToString(), ["rearOverhang"] = RearOverhang.ToString(),
                ["bodyWidth"] = BodyWidth.ToString(), ["frontTireWidth"] = FrontTireWidth.ToString(),
                ["rearTireWidth"] = RearTireWidth.ToString(), ["curbLeft"] = CurbLeft.ToString(), ["curbRight"] = CurbRight.ToString(),
                ["wallLeft"] = WallLeft.ToString(), ["wallRight"] = WallRight.ToString(), ["angleLeft"] = A(AngleLeft),
                ["angleRight"] = A(AngleRight), ["drive"] = Drive ?? "curb", ["frontTrack"] = FrontTrack.ToString(),
                ["tireLength"] = TireLength.ToString(), ["rearTireSetWidth"] = RearTireSetWidth.ToString(), ["rearAxleSpacing"] = RearAxleSpacing.ToString(),
            };
        }

        /// <summary>Reads a map; any unknown key or unreadable value is listed in errors and the vehicle is not returned.</summary>
        public static Vehicle FromMap(Dictionary<string, string> m, List<string> errors)
        {
            var v = new Vehicle();
            int before = errors.Count;
            foreach (var kv in m)
                if (Array.IndexOf(Keys, kv.Key) < 0) errors.Add("Unknown field \"" + kv.Key + "\".");
            string S(string k) => m.TryGetValue(k, out var s) ? s ?? "" : "";
            Length L(string k)
            {
                if (!Length.TryParse(S(k), out var len)) { errors.Add("Field " + k + " must be a number and one of in, ft, mm, cm, m (got \"" + S(k) + "\")."); return Length.None; }
                return len;
            }
            double D(string k)
            {
                string s = S(k).Trim();
                if (s.Length == 0) return double.NaN;
                if (s.Length > 20 || !double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double d)) { errors.Add("Field " + k + " must be degrees (got \"" + s + "\")."); return double.NaN; }
                return d;
            }
            v.Name = S("name"); v.Source = S("source");
            v.Wheelbase = L("wheelbase"); v.FrontOverhang = L("frontOverhang"); v.RearOverhang = L("rearOverhang");
            v.BodyWidth = L("bodyWidth"); v.FrontTireWidth = L("frontTireWidth"); v.RearTireWidth = L("rearTireWidth");
            v.CurbLeft = L("curbLeft"); v.CurbRight = L("curbRight"); v.WallLeft = L("wallLeft"); v.WallRight = L("wallRight");
            v.AngleLeft = D("angleLeft"); v.AngleRight = D("angleRight");
            v.Drive = S("drive").Length == 0 ? "curb" : S("drive");
            if (v.Drive != "curb" && v.Drive != "angle") errors.Add("Field drive must be curb or angle.");
            v.FrontTrack = L("frontTrack"); v.TireLength = L("tireLength"); v.RearTireSetWidth = L("rearTireSetWidth"); v.RearAxleSpacing = L("rearAxleSpacing");
            return errors.Count == before ? v : null;
        }

        public string ToJson() => VehicleJson.WriteObject(ToMap());
    }

    /// <summary>The numbers the tracker uses, in feet and radians, per side. Built only by <see cref="VehicleCheck"/>.</summary>
    public sealed class Truck
    {
        public double L, FOH, ROH, W, Wf, Wr, Tf, TireLen, RearSet, RearSpacing;
        /// <summary>Rear axle center radius at full lock (left, right).</summary>
        public double RrLeft, RrRight;
        /// <summary>Bicycle (single-track) max steer angle, radians, positive (left, right).</summary>
        public double MaxLeft, MaxRight;
        public double MaxFor(bool left) => left ? MaxLeft : MaxRight;
        /// <summary>Tightest radius the front axle center holds in a steady turn: L / sin(max).</summary>
        public double MinFrontRadius(bool left) => L / Math.Sin(MaxFor(left));
        public double CurbToCurb(bool left) { double rr = left ? RrLeft : RrRight; return Math.Sqrt(Sq(rr + Wf / 2) + L * L); }
        public double WallToWall(bool left) { double rr = left ? RrLeft : RrRight; return Math.Sqrt(Sq(rr + W / 2) + Sq(L + FOH)); }
        /// <summary>Inner rear tire inner edge radius at full lock.</summary>
        public double Inside(bool left) => (left ? RrLeft : RrRight) - Wr / 2;
        /// <summary>Inner body side radius at full lock (the body can be wider than the rear tires).</summary>
        public double InsideBody(bool left) => (left ? RrLeft : RrRight) - W / 2;
        static double Sq(double x) => x * x;
    }

    public sealed class CheckLine
    {
        /// <summary>True = the truck cannot be used until fixed. False = information shown on the form (never blocks).</summary>
        public bool Blocks;
        public string Text;
        public override string ToString() => (Blocks ? "Check: " : "Note: ") + Text;
    }

    /// <summary>Validates typed vehicle data against hard floors (catches inches typed as feet and the reverse) and derives
    /// the full-lock geometry from the sheet.</summary>
    public static class VehicleCheck
    {
        public const double DisagreeFt = 1.0;

        static void Range(List<CheckLine> c, string label, Length v, double lo, double hi, bool required)
        {
            if (!v.IsSet) { if (required) c.Add(new CheckLine { Blocks = true, Text = label + " is empty." }); return; }
            double f = v.Feet;
            if (!(f >= lo && f <= hi))
                c.Add(new CheckLine { Blocks = true, Text = label + " " + v + " = " + f.ToString("0.##", CultureInfo.InvariantCulture) + " ft is outside " + lo + "-" + hi + " ft. Check the number and its unit (inches or feet?)." });
        }

        static void Angle(List<CheckLine> c, string label, double a)
        {
            if (double.IsNaN(a)) return;
            if (!(a >= 15 && a <= 60)) c.Add(new CheckLine { Blocks = true, Text = label + " " + a.ToString("0.##", CultureInfo.InvariantCulture) + "° is outside 15-60°." });
        }

        /// <summary>Returns the truck, or null when any blocking line was added.</summary>
        public static Truck Derive(Vehicle v, List<CheckLine> checks)
        {
            int start = checks.Count;
            Range(checks, "Wheelbase", v.Wheelbase, 8, 40, true);
            Range(checks, "Front overhang", v.FrontOverhang, 0, 20, true);
            Range(checks, "Rear overhang", v.RearOverhang, 0, 25, true);
            Range(checks, "Body width", v.BodyWidth, 5, 12, true);
            Range(checks, "Front tire width", v.FrontTireWidth, 4, 12, true);
            Range(checks, "Rear tire width", v.RearTireWidth, 4, 12, true);
            Range(checks, "Curb-to-curb left", v.CurbLeft, 10, 150, false);
            Range(checks, "Curb-to-curb right", v.CurbRight, 10, 150, false);
            Range(checks, "Wall-to-wall left", v.WallLeft, 10, 160, false);
            Range(checks, "Wall-to-wall right", v.WallRight, 10, 160, false);
            Angle(checks, "Tire angle left", v.AngleLeft);
            Angle(checks, "Tire angle right", v.AngleRight);
            Range(checks, "Front track", v.FrontTrack, 3, 12, false);
            Range(checks, "Tire length", v.TireLength, 1, 6, false);
            Range(checks, "Rear tire set width", v.RearTireSetWidth, 0.5, 4, false);
            Range(checks, "Rear axle spacing", v.RearAxleSpacing, 0, 8, false);
            if (Blocking(checks, start)) return null;

            var t = new Truck
            {
                L = v.Wheelbase.Feet, FOH = v.FrontOverhang.Feet, ROH = v.RearOverhang.Feet,
                Wf = v.FrontTireWidth.Feet, Wr = v.RearTireWidth.Feet,
            };
            // Body width never smaller than the tires: the widest part sweeps.
            t.W = Math.Max(v.BodyWidth.Feet, Math.Max(t.Wf, t.Wr));
            t.Tf = v.FrontTrack.IsSet ? v.FrontTrack.Feet : t.Wf - 1.0;
            t.TireLen = v.TireLength.IsSet ? v.TireLength.Feet : 40.0 / 12.0;
            t.RearSet = v.RearTireSetWidth.IsSet ? v.RearTireSetWidth.Feet : 2.0;
            t.RearSpacing = v.RearAxleSpacing.IsSet ? v.RearAxleSpacing.Feet : 54.0 / 12.0;
            if (t.RearSpacing / 2 + t.TireLen / 2 > t.ROH + 0.01 && v.RearOverhang.IsSet)
                checks.Add(new CheckLine { Blocks = true, Text = "The rear tires reach past the rear overhang: check the rear overhang, axle spacing and tire length." });
            if (t.TireLen / 2 > t.FOH + 0.01)
                checks.Add(new CheckLine { Blocks = true, Text = "The front tires reach past the front overhang: check the front overhang and tire length." });
            if (t.Tf >= t.Wf) checks.Add(new CheckLine { Blocks = true, Text = "Front track must be less than the front tire width (outside to outside)." });
            if (t.RearSet > t.Wr / 2) checks.Add(new CheckLine { Blocks = true, Text = "Rear tire set width is more than half the rear tire width." });
            if (v.Drive != "curb" && v.Drive != "angle") checks.Add(new CheckLine { Blocks = true, Text = "Pick what drives the turn: curb-to-curb or tire angle." });
            if (Blocking(checks, start)) return null;

            foreach (bool left in new[] { true, false })
            {
                string side = left ? "left" : "right";
                Length curb = left ? v.CurbLeft : v.CurbRight;
                double ang = left ? v.AngleLeft : v.AngleRight;
                Length wall = left ? v.WallLeft : v.WallRight;
                double rrCurb = double.NaN, rrAng = double.NaN;
                if (curb.IsSet)
                {
                    double c = curb.Feet;
                    if (c <= t.L) checks.Add(new CheckLine { Blocks = true, Text = "Curb-to-curb " + side + " (" + Units.Show(c, false) + ") must be more than the wheelbase." });
                    else rrCurb = Math.Sqrt(c * c - t.L * t.L) - t.Wf / 2;
                }
                if (!double.IsNaN(ang)) rrAng = t.L / Math.Tan(ang * Math.PI / 180) - t.Tf / 2;
                double rr;
                if (v.Drive == "angle") rr = !double.IsNaN(rrAng) ? rrAng : double.NaN;
                else rr = !double.IsNaN(rrCurb) ? rrCurb : double.NaN;
                if (double.IsNaN(rr))
                {
                    checks.Add(new CheckLine { Blocks = true, Text = (v.Drive == "angle" ? "Tire angle " : "Curb-to-curb ") + side + " is empty: type it from the sheet." });
                    continue;
                }
                if (rr - t.Wr / 2 <= 0)
                    checks.Add(new CheckLine { Blocks = true, Text = "The " + side + " turn puts the turn center under the truck (inside radius " + Units.Show(rr - t.Wr / 2, false) + "). Check the radius or angle." });
                if (left) t.RrLeft = rr; else t.RrRight = rr;
                double max = Math.Atan(t.L / rr);
                if (left) t.MaxLeft = max; else t.MaxRight = max;
                // Informational: the sheet's values against each other (never blocks; see SPEC note on kingpin geometry).
                if (!double.IsNaN(rrCurb) && !double.IsNaN(rrAng))
                {
                    double cFromAng = Math.Sqrt(Sq(rrAng + t.Wf / 2) + t.L * t.L);
                    double diff = Math.Abs(cFromAng - curb.Feet);
                    if (diff > DisagreeFt)
                        checks.Add(new CheckLine { Blocks = false, Text = "Your sheet's " + side + " values disagree with each other by " + diff.ToString("0.0", CultureInfo.InvariantCulture) + " ft (tire angle gives curb-to-curb " + cFromAng.ToString("0.00", CultureInfo.InvariantCulture) + " ft, the sheet says " + curb.Feet.ToString("0.00", CultureInfo.InvariantCulture) + " ft); using " + (v.Drive == "angle" ? "the tire angle" : "curb-to-curb (the value reviewers check)") + "." });
                }
                if (wall.IsSet)
                {
                    double w = Math.Sqrt(Sq(rr + t.W / 2) + Sq(t.L + t.FOH));
                    double diff = Math.Abs(w - wall.Feet);
                    if (diff > DisagreeFt)
                        checks.Add(new CheckLine { Blocks = false, Text = "Computed wall-to-wall " + side + " is " + w.ToString("0.00", CultureInfo.InvariantCulture) + " ft, the sheet says " + wall.Feet.ToString("0.00", CultureInfo.InvariantCulture) + " ft (" + diff.ToString("0.0", CultureInfo.InvariantCulture) + " ft apart). Check the front overhang and body width." });
                }
            }
            return Blocking(checks, start) ? null : t;
        }

        static bool Blocking(List<CheckLine> c, int from)
        {
            for (int i = from; i < c.Count; i++) if (c[i].Blocks) return true;
            return false;
        }
        static double Sq(double x) => x * x;
    }

    /// <summary>Strict JSON for the vehicle library: an array of flat objects whose values are all strings.</summary>
    public static class VehicleJson
    {
        public static string WriteObject(Dictionary<string, string> m)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in m)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("\n  ").Append(Str(kv.Key)).Append(": ").Append(Str(kv.Value));
            }
            return sb.Append("\n}").ToString();
        }

        public static string WriteArray(IEnumerable<Dictionary<string, string>> items)
        {
            var parts = new List<string>();
            foreach (var m in items) parts.Add(WriteObject(m));
            return "[\n" + string.Join(",\n", parts) + "\n]\n";
        }

        static string Str(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s ?? "")
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        /// <summary>Reads "[ {..}, {..} ]" or a single "{..}". Throws FormatException on anything else.</summary>
        public static List<Dictionary<string, string>> ReadArray(string text)
        {
            int i = 0;
            var r = new List<Dictionary<string, string>>();
            Ws(text, ref i);
            if (i < text.Length && text[i] == '{') { r.Add(Obj(text, ref i)); }
            else
            {
                Expect(text, ref i, '[');
                Ws(text, ref i);
                if (i < text.Length && text[i] == ']') { i++; }
                else
                {
                    while (true)
                    {
                        Ws(text, ref i);
                        r.Add(Obj(text, ref i));
                        Ws(text, ref i);
                        if (i < text.Length && text[i] == ',') { i++; continue; }
                        Expect(text, ref i, ']');
                        break;
                    }
                }
            }
            Ws(text, ref i);
            if (i != text.Length) throw new FormatException("Extra text after the vehicle list.");
            return r;
        }

        static Dictionary<string, string> Obj(string t, ref int i)
        {
            var m = new Dictionary<string, string>();
            Expect(t, ref i, '{');
            Ws(t, ref i);
            if (i < t.Length && t[i] == '}') { i++; return m; }
            while (true)
            {
                Ws(t, ref i);
                string k = ReadStr(t, ref i);
                Ws(t, ref i);
                Expect(t, ref i, ':');
                Ws(t, ref i);
                string v = ReadStr(t, ref i);
                if (m.ContainsKey(k)) throw new FormatException("Field \"" + k + "\" appears twice.");
                m[k] = v;
                Ws(t, ref i);
                if (i < t.Length && t[i] == ',') { i++; continue; }
                Expect(t, ref i, '}');
                return m;
            }
        }

        static string ReadStr(string t, ref int i)
        {
            Expect(t, ref i, '"');
            var sb = new StringBuilder();
            while (i < t.Length)
            {
                char c = t[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= t.Length) break;
                char e = t[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > t.Length) throw new FormatException("Bad \\u escape.");
                        sb.Append((char)int.Parse(t.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4; break;
                    default: throw new FormatException("Bad escape.");
                }
            }
            throw new FormatException("Unterminated text value.");
        }

        static void Ws(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; }
        static void Expect(string t, ref int i, char c)
        {
            if (i >= t.Length || t[i] != c) throw new FormatException("Expected '" + c + "' at character " + i + ".");
            i++;
        }
    }
}
