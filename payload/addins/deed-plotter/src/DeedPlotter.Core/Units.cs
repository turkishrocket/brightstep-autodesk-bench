using System;
using System.Collections.Generic;

namespace DeedPlotter.Core
{
    public enum DistUnit { None, Feet, Meters, Chains, Links, Rods, Varas }
    public enum VaraKind { Texas, California }
    public enum FootKind { International, UsSurvey }

    /// <summary>Distance units of deed calls (SPEC Decisions: Units). Everything is converted to feet inside Core.</summary>
    public static class Units
    {
        public const double ChainFt = 66.0, LinkFt = 0.66, RodFt = 16.5;
        /// <summary>Texas vara = 33 1/3 inches; California vara = 33 inches.</summary>
        public static double VaraFt(VaraKind k) => k == VaraKind.California ? 33.0 / 12.0 : (100.0 / 3.0) / 12.0;
        public static double MeterPerFoot(FootKind k) => k == FootKind.UsSurvey ? 1200.0 / 3937.0 : 0.3048;

        /// <summary>Unit word as written in a deed (lower case, trailing dot ignored) -> unit. Null when not a distance unit.</summary>
        static readonly Dictionary<string, DistUnit> Words = new Dictionary<string, DistUnit>(StringComparer.OrdinalIgnoreCase)
        {
            ["feet"] = DistUnit.Feet, ["foot"] = DistUnit.Feet, ["ft"] = DistUnit.Feet, ["'"] = DistUnit.Feet, ["′"] = DistUnit.Feet,
            ["meters"] = DistUnit.Meters, ["meter"] = DistUnit.Meters, ["metres"] = DistUnit.Meters, ["metre"] = DistUnit.Meters, ["m"] = DistUnit.Meters,
            ["chains"] = DistUnit.Chains, ["chain"] = DistUnit.Chains, ["ch"] = DistUnit.Chains, ["chs"] = DistUnit.Chains,
            ["links"] = DistUnit.Links, ["link"] = DistUnit.Links, ["lk"] = DistUnit.Links, ["lks"] = DistUnit.Links,
            ["rods"] = DistUnit.Rods, ["rod"] = DistUnit.Rods, ["poles"] = DistUnit.Rods, ["pole"] = DistUnit.Rods,
            ["perches"] = DistUnit.Rods, ["perch"] = DistUnit.Rods,
            ["varas"] = DistUnit.Varas, ["vara"] = DistUnit.Varas, ["vrs"] = DistUnit.Varas, ["vr"] = DistUnit.Varas,
        };
        public static IEnumerable<string> AllWords => Words.Keys;

        public static DistUnit Parse(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return DistUnit.None;
            var w = word.Trim().TrimEnd('.');
            return Words.TryGetValue(w, out var u) ? u : DistUnit.None;
        }

        public static double ToFeet(double value, DistUnit u, Settings s)
        {
            switch (u)
            {
                case DistUnit.Feet: return value;
                case DistUnit.Meters: return value / MeterPerFoot(s.Foot);
                case DistUnit.Chains: return value * ChainFt;
                case DistUnit.Links: return value * LinkFt;
                case DistUnit.Rods: return value * RodFt;
                case DistUnit.Varas: return value * VaraFt(s.Vara);
                default: throw new ArgumentException("no unit");
            }
        }

        public static string Short(DistUnit u, Settings s)
        {
            switch (u)
            {
                case DistUnit.Feet: return "ft";
                case DistUnit.Meters: return "m";
                case DistUnit.Chains: return "ch";
                case DistUnit.Links: return "lk";
                case DistUnit.Rods: return "rod";
                case DistUnit.Varas: return s.Vara == VaraKind.California ? "vr (Calif. 33 in)" : "vr (Texas 33 1/3 in)";
                default: return "";
            }
        }
    }

    /// <summary>The "Details" settings. Defaults: no rotation, Texas vara, international foot.</summary>
    public sealed class Settings
    {
        /// <summary>Basis-of-bearing rotation in degrees, added to every azimuth (clockwise positive).</summary>
        public double RotationDeg;
        public VaraKind Vara = VaraKind.Texas;
        public FootKind Foot = FootKind.International;
        public bool CallNumbers;
        public Settings Clone() => (Settings)MemberwiseClone();
    }
}
