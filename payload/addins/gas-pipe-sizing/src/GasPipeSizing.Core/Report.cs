using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GasPipeSizing.Core
{
    /// <summary>Words and rows the window, the schedule table and the CSV share. Lengths are always in feet (the table's
    /// unit); cfh is never rounded in the sizing, only in what is shown (to 0.1).</summary>
    public static class Report
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Feet(double ft) => double.IsNaN(ft) ? "-" : ft.ToString("#,0.#", Inv) + " ft";
        public static string Btu(double btuh) => btuh.ToString("#,0", Inv);
        public static string Cfh(double cfh) => cfh.ToString("#,0.#", Inv);

        /// <summary>Hero line: "Longest run 86 ft (Meter -> RANGE-1), 12 sections sized, total 412,000 Btu/h = 412 cfh", or
        /// "Not sized: 3 items" when a blocking Check is open.</summary>
        public static string Hero(SizeResult r)
        {
            if (r.Blocked) return "Not sized: " + r.BlockingCount + (r.BlockingCount == 1 ? " item" : " items") + " to fix (see Checks)";
            return "Longest run " + Feet(r.LongestFeet) + " (Meter -> " + r.LongestTo + "), " + r.Sections.Count(s => s.Sized) + (r.Sections.Count == 1 ? " section" : " sections") +
                " sized, total " + Btu(r.TotalBtuh) + " Btu/h = " + Cfh(r.TotalCfh) + " cfh";
        }

        public static string Basis(SizeResult r) =>
            GasTable.Conditions + ". Heating value " + Btu(r.HeatingValue) + " Btu/cf, specific gravity 0.60. " +
            (r.RowFeet > 0 ? "Longest length " + Feet(r.LongestFeet) + (r.ExtraFeet > 0 ? " (includes " + Feet(r.ExtraFeet) + " extra for risers and fittings)" : "") + ", " + r.RowFeet.ToString("#,0", Inv) + " ft row used." : "No table row used.");

        public static readonly string[] Header = { "Section", "From", "To", "Length (ft)", "Serves", "Btu/h", "cfh", "Size", "Capacity (cfh)", "Row (ft)" };

        public static string[] SectionRow(SizeResult r, SectionRow s) => new[]
        {
            s.Id.ToString(Inv), s.From, s.To, (s.Length / 12).ToString("#,0.#", Inv), string.Join(", ", s.Serves.Distinct()),
            Btu(s.Btuh), Cfh(s.Cfh), s.Sized ? s.Size : "not sized", s.Sized ? Btu(s.Capacity) : "", s.Sized ? r.RowFeet.ToString("#,0", Inv) : "",
        };

        public static IEnumerable<string[]> SectionRows(SizeResult r) => r.Sections.Select(s => SectionRow(r, s));

        public static string LabelText(SectionRow s, string prefix) => (string.IsNullOrWhiteSpace(prefix) ? "" : prefix.Trim() + " ") + s.Size;

        /// <summary>The CSV: a header block (table, edition, method, heating value, sg, drop, longest length and its path,
        /// date, drawing), then sections, appliances and Checks.</summary>
        public static string Csv(SizeResult r, string drawing, DateTime when)
        {
            var sb = new StringBuilder();
            void Line(params string[] cells) => sb.Append(string.Join(",", cells.Select(Esc))).Append("\r\n");
            Line("Gas Pipe Sizing", Product.Name);
            Line("Drawing", drawing);
            Line("Date", when.ToString("yyyy-MM-dd HH:mm", Inv));
            Line("Table", GasTable.Name + " (IFGC 2021 as adopted, e.g. 2021 Seattle Fuel Gas Code)");
            Line("Method", "Longest length");
            Line("Pipe", "Schedule 40 metallic (steel)");
            Line("Gas", "Natural gas, inlet pressure under 2 psi, pressure drop 0.5 in w.c., specific gravity 0.60");
            Line("Heating value (Btu/cf)", Btu(r.HeatingValue));
            Line("Extra length (ft)", r.ExtraFeet.ToString("0.#", Inv));
            Line("Longest length (ft)", double.IsNaN(r.LongestFeet) ? "" : r.LongestFeet.ToString("0.##", Inv), "Meter -> " + r.LongestTo);
            Line("Row used (ft)", r.RowFeet > 0 ? r.RowFeet.ToString(Inv) : "none");
            Line("Result", Hero(r));
            Line();
            Line(Header);
            foreach (var row in SectionRows(r)) Line(row);
            Line();
            Line("Appliance", "Btu/h", "cfh", "Source", "Path from meter (ft)");
            foreach (var a in r.Appliances) Line(a.Name, a.Known ? Btu(a.Btuh) : "", a.Known ? Cfh(a.Cfh) : "", a.Known ? a.Source : "missing", (a.PathLength / 12).ToString("0.#", Inv));
            Line();
            Line("Check", "Blocks labels", "Length not sized (ft)");
            foreach (var c in r.Checks) Line(c.Reason, c.Blocking ? "yes" : "no", c.Length > 0 ? (c.Length / 12).ToString("0.#", Inv) : "");
            return sb.ToString();
        }

        /// <summary>CSV cell: quoted when needed; a leading = + - @ is prefixed with ' so a spreadsheet never runs it.</summary>
        public static string Esc(string s)
        {
            s = s ?? "";
            if (s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0) s = "'" + s;
            return s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>Hash of a label's text, stored in its Xdata: a later run replaces an unedited label and keeps an edited one.</summary>
        public static string Hash(string text)
        {
            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (char c in text ?? "") { h ^= c; h *= 1099511628211UL; }
                return h.ToString("x16", Inv);
            }
        }
    }
}
