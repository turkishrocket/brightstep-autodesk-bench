using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FireAlarmCalcs.Core
{
    public static class Fmt
    {
        public static string N(double v, int dp) => v.ToString("0." + new string('0', Math.Max(0, dp)), CultureInfo.InvariantCulture).TrimEnd('.');
        public static string N(double? v, int dp) => v == null ? "" : N(v.Value, dp);
        static readonly System.Text.RegularExpressions.Regex ThousandsComma = new System.Text.RegularExpressions.Regex(@"^-?[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        public static bool TryNum(string s, out double v)
        {
            v = double.NaN;
            s = (s ?? "").Trim();
            // r1 m3: a comma only as a thousands separator ("1,200"); "1,5" or "1,000.5,3" is ambiguous = not a number.
            if (s.IndexOf(',') >= 0) { if (!ThousandsComma.IsMatch(s)) return false; s = s.Replace(",", ""); }
            return s.Length > 0 && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }

    /// <summary>Lengths: ft when INSUNITS is inches or feet (or unitless for typed lengths), m when mm, cm or m (SPEC Units).</summary>
    public static class Units
    {
        /// <summary>"ft" or "m" for the drawing. Unitless or another unit = ft (typed lengths only; see PolylineFactor).</summary>
        public static string LengthUnit(int insunits) => insunits == 4 || insunits == 5 || insunits == 6 ? "m" : "ft";

        /// <summary>Drawing units -> ft or m for a picked polyline. Null when the drawing unit is not known (unitless or
        /// an unusual unit): the length is then not taken from the drawing; the user types it (unsure = Check).</summary>
        public static double? PolylineFactor(int insunits)
        {
            switch (insunits)
            {
                case 1: return 1.0 / 12.0;          // inches -> ft
                case 2: return 1.0;                 // feet
                case 21: return 1200.0 / 3937.0 / 0.3048; // US survey feet -> international ft
                case 4: return 0.001;               // mm -> m
                case 5: return 0.01;                // cm -> m
                case 6: return 1.0;                 // m
                default: return null;
            }
        }

        public const double FtPerM = 1 / 0.3048;
        /// <summary>ohms per 1000 ft -> ohms per km (1 km = 3280.84 ft).</summary>
        public static double OhmsPerKm(double ohmsPerKft) => ohmsPerKft * FtPerM;
        public static double OhmsPerKft(double ohmsPerKm) => ohmsPerKm / FtPerM;

        /// <summary>Every unit word the length parser knows. Typed lengths may carry one.</summary>
        public static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ft"] = "ft", ["feet"] = "ft", ["foot"] = "ft", ["'"] = "ft",
            ["m"] = "m", ["meter"] = "m", ["meters"] = "m", ["metre"] = "m", ["metres"] = "m",
        };

        /// <summary>Reads a typed length in the drawing unit ("300", "300 ft", "91.4 m"). A different unit word is converted;
        /// an unknown word or a non-positive number returns null.</summary>
        public static double? ParseLength(string text, string unit)
        {
            var s = (text ?? "").Trim();
            if (s.Length == 0) return null;
            int i = 0; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == ',')) i++;
            if (!Fmt.TryNum(s.Substring(0, i), out var v) || v <= 0) return null;
            var w = s.Substring(i).Trim();
            if (w.Length == 0) return v;
            if (!Words.TryGetValue(w, out var u)) return null;
            if (u == unit) return v;
            return u == "m" ? v * FtPerM : v / FtPerM;
        }
    }
}
