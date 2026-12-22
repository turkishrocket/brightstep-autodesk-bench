using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GasPipeSizing.Core
{
    /// <summary>Reads an appliance's load from its attributes. No regular expressions: one left-to-right scan, linear in
    /// the length of the text.</summary>
    public static class Loads
    {
        /// <summary>Attribute tags read as a load, and their unit: Btu/h, MBH (x 1,000 Btu/h) or cfh.</summary>
        public enum Unit { Btuh, Mbh, Cfh }
        /// <summary>A load under this many Btu/h is a Check (MBH or kW typed as Btu/h), never read.</summary>
        public const double MinBtuh = 1000;
        public static readonly string[] Tags = { "BTU", "BTUH", "BTU/H", "INPUT", "MBH", "CFH" };

        public static bool TagUnit(string tag, out Unit u)
        {
            u = Unit.Btuh;
            switch ((tag ?? "").Trim().ToUpperInvariant())
            {
                case "BTU": case "BTUH": case "BTU/H": case "INPUT": u = Unit.Btuh; return true;
                case "MBH": u = Unit.Mbh; return true;
                case "CFH": u = Unit.Cfh; return true;
                default: return false;
            }
        }

        /// <summary>Unit words that may follow the number in the value; anything else makes the value unread.</summary>
        static bool SuffixFits(string suffix, Unit u)
        {
            var s = suffix.Replace(" ", "").Replace(".", "").ToUpperInvariant();
            if (s.Length == 0) return true;
            switch (u)
            {
                case Unit.Btuh: return s == "BTU" || s == "BTUH" || s == "BTU/H" || s == "BTU/HR" || s == "BTUHR";
                case Unit.Mbh: return s == "MBH" || s == "MBTUH" || s == "MBTU/H";
                default: return s == "CFH" || s == "CF/H" || s == "CFHR" || s == "CF/HR";
            }
        }

        /// <summary>Parses "199,000", "199000 Btu/h", "199.5 MBH". Commas must group thousands. Returns false for empty,
        /// zero, negative, a range, two numbers or a unit that does not fit the tag.</summary>
        public static bool TryParseValue(string text, Unit u, out double value)
        {
            value = 0;
            if (text == null) return false;
            var t = text.Trim();
            if (t.Length == 0 || t.Length > 64) return false;
            int i = 0; var digits = new StringBuilder();
            int group = -1; bool dot = false, any = false;
            while (i < t.Length)
            {
                char ch = t[i];
                if (ch >= '0' && ch <= '9') { digits.Append(ch); any = true; if (group >= 0 && !dot) group++; i++; continue; }
                if (ch == ',' && !dot && any)
                {
                    // thousands separator: the group before must be 1-3 digits (first) or exactly 3 (later)
                    if (group >= 0 && group != 3) return false;
                    if (group < 0 && digits.Length > 3) return false;
                    group = 0; i++; continue;
                }
                if (ch == '.' && !dot && any && i + 1 < t.Length && t[i + 1] >= '0' && t[i + 1] <= '9') { if (group >= 0 && group != 3) return false; dot = true; digits.Append('.'); i++; continue; }
                break;
            }
            if (!any) return false;
            if (group >= 0 && !dot && group != 3) return false;
            if (!SuffixFits(t.Substring(i), u)) return false;
            if (!double.TryParse(digits.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return false;
            if (!(v > 0) || double.IsInfinity(v)) return false;
            value = u == Unit.Mbh ? v * 1000 : v;
            return true;
        }

        public sealed class Load
        {
            public double Btuh = double.NaN, Cfh = double.NaN;
            public string Source = "";
            /// <summary>Why no load was read (null = read, or no load attribute at all).</summary>
            public string Problem;
            /// <summary>Marked "not an appliance" in the name map (a visible, stored user choice).</summary>
            public bool NotAppliance;
            public bool Known => !double.IsNaN(Cfh);
        }

        /// <summary>The load of a block: from its load attributes (they must agree), else from the name map. A load
        /// attribute that cannot be read is a problem, never a fallback to the name map.</summary>
        public static Load Of(BlockIn b, IDictionary<string, double> nameMap, double heatingValue)
        {
            var l = new Load();
            var found = new List<(string tag, double btuh, double cfh)>();
            foreach (var kv in b.Attributes ?? new List<KeyValuePair<string, string>>())
            {
                if (!TagUnit(kv.Key, out var u)) continue;
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (!TryParseValue(kv.Value, u, out var v)) { l.Problem = "attribute " + kv.Key.Trim().ToUpperInvariant() + " = \"" + Short(kv.Value) + "\" is not a number of " + Word(u); return l; }
                double bt = u == Unit.Cfh ? v * heatingValue : v;
                if (bt < MinBtuh) { l.Problem = "attribute " + kv.Key.Trim().ToUpperInvariant() + " = \"" + Short(kv.Value) + "\" is under 1,000 Btu/h: is it MBH or kW? Type the load in Btu/h"; return l; }
                if (u == Unit.Cfh) found.Add((kv.Key, bt, v)); else found.Add((kv.Key, v, v / heatingValue));
            }
            if (found.Count > 0)
            {
                // two load attributes must give the same flow (within 0.5 %), else the block is a Check
                double c0 = found[0].cfh;
                if (found.Any(f => Math.Abs(f.cfh - c0) > 0.005 * c0)) { l.Problem = "its load attributes disagree (" + string.Join(", ", found.Select(f => f.tag.Trim().ToUpperInvariant())) + ")"; return l; }
                l.Btuh = found[0].btuh; l.Cfh = found[0].cfh; l.Source = "Attribute " + found[0].tag.Trim().ToUpperInvariant();
                return l;
            }
            if (nameMap != null && (nameMap.TryGetValue(b.Name ?? "", out var nm) || nameMap.TryGetValue(NameMap.Plain(b.Name), out nm)))
            {
                if (nm == NameMap.NotAppliance) l.NotAppliance = true;
                else if (!(nm >= MinBtuh) || double.IsInfinity(nm)) l.Problem = "name map value " + nm.ToString("#,0.##", CultureInfo.InvariantCulture) + " is under 1,000 Btu/h: is it MBH or kW? Type the load in Btu/h";
                else { l.Btuh = nm; l.Cfh = nm / heatingValue; l.Source = "Name map"; }
            }
            return l;
        }

        static string Word(Unit u) => u == Unit.Mbh ? "MBH" : u == Unit.Cfh ? "cfh" : "Btu/h";
        static string Short(string s) { s = s.Trim(); return s.Length > 30 ? s.Substring(0, 30) + "..." : s; }

        /// <summary>True when the text holds the word UP, DN, DOWN, RISER or RISE (whole word, any case): a vertical
        /// run whose length is not in the plan.</summary>
        public static bool IsRiserNote(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var sb = new StringBuilder();
            foreach (var ch in text + " ")
            {
                if (char.IsLetter(ch)) { sb.Append(char.ToUpperInvariant(ch)); continue; }
                if (sb.Length > 0)
                {
                    var w = sb.ToString(); sb.Clear();
                    if (w == "UP" || w == "DN" || w == "DOWN" || w == "RISER" || w == "RISE") return true;
                }
            }
            return false;
        }
    }
}
