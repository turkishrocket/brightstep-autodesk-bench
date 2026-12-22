using System;
using System.Globalization;

namespace CopyMonitorCheck.Core
{
    /// <summary>Display and typed length units. Revit stores international feet; US survey feet are shown and typed only when the model's length unit is US survey feet (exact 1200/3937 m).</summary>
    public enum LengthUnit { Feet, Meters, Millimeters, UsSurveyFeet }

    public static class Units
    {
        /// <summary>m = ft x 0.3048 exactly; mm = ft x 304.8. No other factor exists in this product (guard test).</summary>
        public const double MetersPerFoot = 0.3048;

        /// <summary>QA r1 M3: one US survey foot = 1200/3937 m exactly (NIST). Used only when the model or the user picks "US ft".</summary>
        public const double MetersPerSurveyFoot = 1200.0 / 3937.0;

        public static double FromFeet(double ft, LengthUnit u) => u == LengthUnit.Meters ? ft * MetersPerFoot : u == LengthUnit.Millimeters ? ft * MetersPerFoot * 1000.0
            : u == LengthUnit.UsSurveyFeet ? ft * MetersPerFoot / MetersPerSurveyFoot : ft;
        public static double ToFeet(double v, LengthUnit u) => u == LengthUnit.Meters ? v / MetersPerFoot : u == LengthUnit.Millimeters ? v / (MetersPerFoot * 1000.0)
            : u == LengthUnit.UsSurveyFeet ? v * MetersPerSurveyFoot / MetersPerFoot : v;

        public static string Label(LengthUnit u) => u == LengthUnit.Meters ? "m" : u == LengthUnit.Millimeters ? "mm" : u == LengthUnit.UsSurveyFeet ? "US ft" : "ft";

        /// <summary>SPEC: 3 decimals ft, 4 m; mm 1.</summary>
        public static int Decimals(LengthUnit u) => u == LengthUnit.Meters ? 4 : u == LengthUnit.Millimeters ? 1 : 3;

        public static string Format(double feet, LengthUnit u) => Num(FromFeet(feet, u), Decimals(u));

        public static string Num(double v, int decimals)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "-";
            var s = v.ToString("#,0." + new string('0', decimals), CultureInfo.InvariantCulture);
            if (s[0] == '-' && s.IndexOfAny("123456789".ToCharArray()) < 0) s = s.Substring(1);
            return s;
        }

        public static string Deg(double degrees) => Num(degrees, 3) + "\u00B0";

        public const string DecimalCommaMessage = "Use a point for decimals (0.5, not 0,5). Commas are only for thousands (1,234,567.89).";

        /// <summary>A comma that is not a thousands separator (QA r1 m2: "0,5" must never become 5).</summary>
        public static bool HasDecimalComma(string? text)
        {
            if (text == null || text.IndexOf(',') < 0) return false;
            var t = text.Trim().Replace("\u00B0", "");
            return !System.Text.RegularExpressions.Regex.IsMatch(t, @"^[+-]?\d{1,3}(,\d{3})+(\.\d*)?([eE][+-]?\d+)?$");
        }

        /// <summary>Parses a typed number (invariant, thousands commas allowed). False on anything else, including a decimal comma.</summary>
        public static bool TryParse(string? text, out double v)
        {
            v = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (HasDecimalComma(text)) return false;
            var t = text!.Trim().Replace(",", "").Replace("\u00B0", "");
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        public static double ToRad(double deg) => deg * Math.PI / 180.0;
        public static double ToDeg(double rad) => rad * 180.0 / Math.PI;

        /// <summary>Wrap to (-180, 180].</summary>
        public static double WrapDeg(double d)
        {
            d %= 360.0;
            if (d <= -180.0) d += 360.0;
            if (d > 180.0) d -= 360.0;
            return d;
        }
    }
}
