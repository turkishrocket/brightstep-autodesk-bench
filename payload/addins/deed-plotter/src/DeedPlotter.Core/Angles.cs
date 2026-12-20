using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DeedPlotter.Core
{
    /// <summary>Bearings and angles: parse the spellings in SPEC "Formats read", format surveyor style.</summary>
    public static class Angles
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const string Num = @"\d{1,3}(?:\.\d+)?";
        const string DegSep = @"(?:°|º|˚|\s*deg(?:rees?|s)?\.?|-|\s)";
        const string MinSep = @"(?:'|′|’|\s*min(?:utes?|s)?\.?|-|\s)";
        const string SecSep = @"(?:""|″|”|''|\s*sec(?:onds?|s)?\.?)";
        /// <summary>Degrees, optional minutes, optional seconds. Separators: symbols, words, hyphens or spaces.</summary>
        public const string AngleRx =
            @"(?<d>" + Num + @")\s*(?:" + DegSep + @"\s*(?:(?<m>\d{1,2}(?:\.\d+)?)\s*" + MinSep + @"?\s*(?:(?<s>\d{1,2}(?:\.\d+)?)\s*" + SecSep + @"?)?)?)?";
        public const string QuadrantRx =
            @"(?<![A-Za-z])(?<ns>North|South|N|S)\.?\s*" + AngleRx + @"\s*(?<ew>East|West|E|W)(?![A-Za-z])";
        public const string DueRx = @"\bdue\s+(?<dir>North|South|East|West)\b";
        public const string AzimuthRx = @"\bazimuth\s+(?:of\s+)?" + AngleRx;

        static readonly Regex Quad = new Regex(QuadrantRx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Due = new Regex(DueRx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Az = new Regex(AzimuthRx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex AngleOnly = new Regex("^" + AngleRx + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A bearing found in text: azimuth in degrees (0 = north, clockwise), span, and a problem (null = OK).</summary>
        public sealed class Found
        {
            public double Azimuth; public int Index, Length; public string Problem; public string Text;
        }

        public static Found FindBearing(string text, int start = 0)
        {
            Found best = null;
            void Consider(Found f) { if (f != null && (best == null || f.Index < best.Index)) best = f; }
            var m = Quad.Match(text, start);
            while (m.Success)
            {
                var f = FromQuadrant(m);
                if (f != null) { Consider(f); break; }
                m = m.NextMatch();
            }
            var d = Due.Match(text, start);
            if (d.Success) Consider(new Found { Azimuth = DueAz(d.Groups["dir"].Value), Index = d.Index, Length = d.Length, Text = d.Value });
            var a = Az.Match(text, start);
            if (a.Success)
            {
                var v = Dms(a);
                var f = new Found { Index = a.Index, Length = a.Length, Text = a.Value, Azimuth = v ?? 0 };
                if (v == null || v.Value >= 360) f.Problem = "azimuth out of range";
                Consider(f);
            }
            return best;
        }

        static double DueAz(string dir)
        {
            switch (char.ToUpperInvariant(dir[0])) { case 'N': return 0; case 'E': return 90; case 'S': return 180; default: return 270; }
        }

        static Found FromQuadrant(Match m)
        {
            // A bare number between N and E must have a degree marker or be followed by minutes; "N 45 E" is also fine.
            var v = Dms(m);
            var f = new Found { Index = m.Index, Length = m.Length, Text = m.Value };
            if (v == null) { f.Problem = "minutes or seconds over 59"; f.Azimuth = 0; return f; }
            if (v.Value > 90) { f.Problem = "quadrant angle over 90°"; f.Azimuth = 0; return f; }
            bool n = char.ToUpperInvariant(m.Groups["ns"].Value[0]) == 'N';
            bool e = char.ToUpperInvariant(m.Groups["ew"].Value[0]) == 'E';
            double a = v.Value;
            f.Azimuth = n ? (e ? a : 360 - a) : (e ? 180 - a : 180 + a);
            f.Azimuth = Norm(f.Azimuth);
            return f;
        }

        /// <summary>Degrees from d/m/s groups; null when minutes or seconds are 60 or more.</summary>
        static double? Dms(Match m)
        {
            double d = double.Parse(m.Groups["d"].Value, Inv);
            double mi = m.Groups["m"].Success ? double.Parse(m.Groups["m"].Value, Inv) : 0;
            double s = m.Groups["s"].Success ? double.Parse(m.Groups["s"].Value, Inv) : 0;
            if (mi >= 60 || s >= 60) return null;
            if ((m.Groups["m"].Success || m.Groups["s"].Success) && d != Math.Floor(d)) return null;
            return d + mi / 60 + s / 3600;
        }

        /// <summary>Parse a whole cell: a bearing ("N 45°30'15" E", "due North", "azimuth 123°") -> azimuth, or null.</summary>
        public static double? ParseBearingCell(string cell)
        {
            if (string.IsNullOrWhiteSpace(cell)) return null;
            var t = Normalize(cell.Trim()).TrimEnd('.', ',', ';', ' ');
            var f = FindBearing(t);
            if (f == null || f.Problem != null) return null;
            if (t.Substring(0, f.Index).Trim().Length > 0 || t.Substring(f.Index + f.Length).Trim().Length > 0) return null;
            return f.Azimuth;
        }

        /// <summary>Parse an angle cell ("45°30'15"", "45-30-15", "45.5") -> degrees, or null.</summary>
        public static double? ParseAngleCell(string cell)
        {
            if (string.IsNullOrWhiteSpace(cell)) return null;
            var m = AngleOnly.Match(Normalize(cell.Trim()));
            return m.Success ? Dms(m) : null;
        }

        /// <summary>Same typography for every input: curly quotes, prime marks and degree look-alikes.</summary>
        public static string Normalize(string t)
        {
            if (t == null) return "";
            return t.Replace('\u2019', '\'').Replace('\u2018', '\'').Replace('\u2032', '\'').Replace('\u201D', '"').Replace('\u201C', '"')
                    .Replace('\u2033', '"').Replace('º', '°').Replace('˚', '°').Replace('\u00A0', ' ').Replace('\r', ' ');   // char for char: source offsets stay valid
        }

        public static double Norm(double az) { az %= 360; if (az < 0) az += 360; if (az >= 360 - 1e-12) az = 0; return az; }

        /// <summary>Degrees -> d°mm'ss" with the given decimals on seconds (carry handled).</summary>
        public static string FormatDms(double deg, int secDecimals = 0)
        {
            double scale = Math.Pow(10, secDecimals);
            double totalSec = Math.Round(Math.Abs(deg) * 3600 * scale) / scale;
            int d = (int)Math.Floor(totalSec / 3600 + 1e-12);
            double rest = totalSec - d * 3600.0;
            int mi = (int)Math.Floor(rest / 60 + 1e-12);
            double s = rest - mi * 60.0;
            if (s < 0) s = 0;
            string ss = s.ToString(secDecimals == 0 ? "00" : "00." + new string('0', secDecimals), Inv);
            return (deg < 0 ? "-" : "") + d.ToString(Inv) + "°" + mi.ToString("00", Inv) + "'" + ss + "\"";
        }

        /// <summary>Azimuth -> quadrant bearing "N 45°30'15" E"; exact cardinal directions print as N 0°00'00" E etc.</summary>
        public static string FormatBearing(double az, int secDecimals = 0)
        {
            az = Norm(az);
            double scale = 3600 * Math.Pow(10, secDecimals);
            az = Math.Round(az * scale) / scale;
            if (az >= 360) az -= 360;
            string ns, ew; double a;
            if (az <= 90) { ns = "N"; ew = "E"; a = az; }
            else if (az <= 180) { ns = "S"; ew = "E"; a = 180 - az; }
            else if (az <= 270) { ns = "S"; ew = "W"; a = az - 180; }
            else { ns = "N"; ew = "W"; a = 360 - az; }
            return ns + " " + FormatDms(a, secDecimals) + " " + ew;
        }

        public static double Rad(double deg) => deg * Math.PI / 180;
        public static double Deg(double rad) => rad * 180 / Math.PI;
    }
}
