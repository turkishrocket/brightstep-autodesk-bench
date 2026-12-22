using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GasPipeSizing.Core
{
    /// <summary>The Btu/h-by-block-name list the user types ("WH-1 = 199,000", one per line) and the default gas layers.</summary>
    public static class NameMap
    {
        /// <summary>Lines "NAME = 199,000". Blank value lines are kept out of the map (the block stays a Check). Returns
        /// null with problems when a line cannot be read.</summary>
        public static Dictionary<string, double> Parse(string text, out List<string> problems)
        {
            problems = new List<string>();
            var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            int n = 0;
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                n++;
                var line = raw.Trim();
                if (line.Length == 0) continue;
                int eq = line.LastIndexOf('=');
                if (eq <= 0) { problems.Add("Line " + n + ": write NAME = Btu/h (for example WH-1 = 199,000)"); continue; }
                var name = line.Substring(0, eq).Trim(); var val = line.Substring(eq + 1).Trim();
                if (name.Length == 0) { problems.Add("Line " + n + ": the block name is missing"); continue; }
                if (val.Length == 0) continue;
                if (IsNotApplianceWord(val)) { map[name] = NotAppliance; continue; }
                if (!Loads.TryParseValue(val, Loads.Unit.Btuh, out var v)) { problems.Add("Line " + n + ": \"" + val + "\" is not a number of Btu/h (or write: not an appliance)"); continue; }
                if (v < Loads.MinBtuh) { problems.Add("Line " + n + ": " + val + " is under 1,000 Btu/h. Is it MBH or kW? Type Btu/h (199 MBH = 199,000)"); continue; }
                map[name] = v;
            }
            return problems.Count == 0 ? map : null;
        }

        /// <summary>One line per name, sorted; names in <paramref name="missing"/> without a value get an empty line to fill.</summary>
        public static string Format(IDictionary<string, double> map, IEnumerable<string> missing = null)
        {
            var sb = new StringBuilder();
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in map?.Keys ?? new string[0]) names.Add(k);
            foreach (var k in missing ?? new string[0]) if (!string.IsNullOrWhiteSpace(k) && k != "?") names.Add(k);
            foreach (var k in names)
                sb.Append(k).Append(" = ").Append(map != null && map.TryGetValue(k, out var v) ? (v == NotAppliance ? NotApplianceText : v.ToString("#,0.##", CultureInfo.InvariantCulture)) : "").Append("\n");
            return sb.ToString();
        }

        /// <summary>Stored value of a name marked "not an appliance" (a title block, a valve, furniture).</summary>
        public const double NotAppliance = 0;
        public const string NotApplianceText = "not an appliance";
        static bool IsNotApplianceWord(string v)
        {
            var w = string.Join(" ", v.ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim('\'', '"');
            return w == NotApplianceText || w == "none";
        }

        /// <summary>Block name without the xref prefix (XREF|NAME, XREF$0$NAME).</summary>
        public static string Plain(string name)
        {
            var n = name ?? ""; int bar = n.LastIndexOf('|'); if (bar >= 0) n = n.Substring(bar + 1);
            int d = n.IndexOf("$0$", StringComparison.Ordinal); if (d >= 0) n = n.Substring(d + 3);
            return n;
        }

        /// <summary>Default gas layers: the name contains GAS or starts with G- (spec story 1).</summary>
        public static bool DefaultGasLayer(string name)
        {
            var n = (name ?? "").ToUpperInvariant();
            int bar = n.LastIndexOf('|'); if (bar >= 0) n = n.Substring(bar + 1);
            return n.Contains("GAS") || n.StartsWith("G-", StringComparison.Ordinal);
        }
    }
}
