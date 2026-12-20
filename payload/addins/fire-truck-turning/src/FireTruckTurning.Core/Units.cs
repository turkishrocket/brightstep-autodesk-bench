using System;
using System.Globalization;

namespace FireTruckTurning.Core
{
    /// <summary>Drawing units (INSUNITS) and the length units vehicle data is typed in. Core math is in feet.</summary>
    public static class Units
    {
        public const double FtPerM = 1.0 / 0.3048;
        public const double FtPerUsSurveyFt = 1200.0 / 3937.0 / 0.3048;

        /// <summary>Feet per drawing unit, or NaN when the drawing's units are not set or not a length we read.
        /// A safety exhibit never guesses its scale: the host refuses to run on NaN.</summary>
        public static double FeetPerDrawingUnit(int insunits)
        {
            switch (insunits)
            {
                case 1: return 1.0 / 12.0;          // inches
                case 2: return 1.0;                 // feet
                case 21: return FtPerUsSurveyFt;    // US survey feet
                case 4: return FtPerM / 1000.0;     // millimeters
                case 5: return FtPerM / 100.0;      // centimeters
                case 6: return FtPerM;              // meters
                default: return double.NaN;
            }
        }

        public static bool Known(int insunits) => !double.IsNaN(FeetPerDrawingUnit(insunits));
        public static bool IsMetric(int insunits) => insunits == 4 || insunits == 5 || insunits == 6;

        public static string DrawingUnitWord(int insunits)
        {
            switch (insunits)
            {
                case 1: return "inches"; case 2: return "feet"; case 21: return "US survey feet";
                case 4: return "millimeters"; case 5: return "centimeters"; case 6: return "meters";
                case 0: return "unitless";
                default: return "INSUNITS " + insunits;
            }
        }

        /// <summary>The unit words vehicle fields accept (fixed list, no free text).</summary>
        public static readonly string[] LengthWords = { "in", "ft", "mm", "cm", "m" };

        /// <summary>Feet per one of the length words; NaN for anything else.</summary>
        public static double FeetPer(string word)
        {
            switch (word)
            {
                case "in": return 1.0 / 12.0;
                case "ft": return 1.0;
                case "mm": return FtPerM / 1000.0;
                case "cm": return FtPerM / 100.0;
                case "m": return FtPerM;
                default: return double.NaN;
            }
        }

        /// <summary>A report length in feet as the drawing shows it: ft, or m when the drawing is metric.</summary>
        public static string Show(double feet, bool metric, int decimals = 2)
        {
            string f = "0." + new string('0', decimals);
            return metric ? (feet / FtPerM).ToString(f, CultureInfo.InvariantCulture) + " m"
                          : feet.ToString(f, CultureInfo.InvariantCulture) + " ft";
        }

        /// <summary>Station of a distance along the path: 1+24 (feet, 100 ft stations) or 0+124 (meters, 1 km).</summary>
        public static string Station(double feet, bool metric)
        {
            if (metric)
            {
                long m = (long)Math.Floor(feet / FtPerM + 1e-9);
                return (m / 1000).ToString(CultureInfo.InvariantCulture) + "+" + (m % 1000).ToString("000", CultureInfo.InvariantCulture);
            }
            long ft = (long)Math.Floor(feet + 1e-9);
            return (ft / 100).ToString(CultureInfo.InvariantCulture) + "+" + (ft % 100).ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>A typed length: number and one of the unit words.</summary>
    public struct Length
    {
        public double Value;
        public string Unit;
        public Length(double v, string u) { Value = v; Unit = u; }
        public bool IsSet => !double.IsNaN(Value) && Unit != null;
        public double Feet => IsSet ? Value * Units.FeetPer(Unit) : double.NaN;
        public static Length None => new Length(double.NaN, null);
        public override string ToString() => IsSet ? Value.ToString("0.###", CultureInfo.InvariantCulture) + " " + Unit : "";

        /// <summary>Reads exactly "&lt;number&gt; &lt;unit word&gt;" (one space) or "" (not set). Anything else = false.</summary>
        public static bool TryParse(string s, out Length v)
        {
            v = None;
            if (s == null) return false;
            s = s.Trim();
            if (s.Length == 0) return true;
            if (s.Length > 40) return false;
            int sp = s.IndexOf(' ');
            if (sp <= 0 || s.IndexOf(' ', sp + 1) >= 0) return false;
            string num = s.Substring(0, sp), unit = s.Substring(sp + 1);
            if (double.IsNaN(Units.FeetPer(unit))) return false;
            if (!double.TryParse(num, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out double d)) return false;
            if (double.IsNaN(d) || double.IsInfinity(d)) return false;
            v = new Length(d, unit);
            return true;
        }
    }
}
