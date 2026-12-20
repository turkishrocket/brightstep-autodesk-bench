using System;
using System.Collections.Generic;
using System.Linq;

namespace FireAlarmCalcs.Core
{
    /// <summary>
    /// DC resistance of uncoated copper conductors at 75 C, NEC Chapter 9 Table 8. Each value is cited line by line in
    /// DATA-SOURCES.md ("Wire table"); a unit test reads that file and fails if a value here differs. Editable per
    /// office through the office JSON in a later version; v1 uses this table.
    /// </summary>
    public static class WireTable
    {
        public sealed class Wire { public string Key; public double OhmsPerKft; public double OhmsPerKm; }

        public static readonly IReadOnlyList<Wire> Default = new List<Wire>
        {
            new Wire { Key = "18 AWG solid",    OhmsPerKft = 7.77, OhmsPerKm = 25.5 },
            new Wire { Key = "18 AWG stranded", OhmsPerKft = 7.95, OhmsPerKm = 26.1 },
            new Wire { Key = "16 AWG solid",    OhmsPerKft = 4.89, OhmsPerKm = 16.0 },
            new Wire { Key = "16 AWG stranded", OhmsPerKft = 4.99, OhmsPerKm = 16.4 },
            new Wire { Key = "14 AWG solid",    OhmsPerKft = 3.07, OhmsPerKm = 10.1 },
            new Wire { Key = "14 AWG stranded", OhmsPerKft = 3.14, OhmsPerKm = 10.3 },
            new Wire { Key = "12 AWG solid",    OhmsPerKft = 1.93, OhmsPerKm = 6.34 },
            new Wire { Key = "12 AWG stranded", OhmsPerKft = 1.98, OhmsPerKm = 6.50 },
        };

        public static Wire Find(string key) => Default.FirstOrDefault(w => string.Equals(w.Key, (key ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Resistance per unit length used in the drop formula: ohms per 1000 ft in a ft drawing, ohms per km
        /// (the table's own metric column) in a m drawing. Both columns are printed in Table 8.</summary>
        public static double PerThousand(Wire w, string unit) => unit == "m" ? w.OhmsPerKm : w.OhmsPerKft;
        public static string PerThousandLabel(string unit) => unit == "m" ? "ohm/km" : "ohm/1000 ft";
    }
}
