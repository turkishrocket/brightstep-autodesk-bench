using System;
using System.Collections.Generic;

namespace GasPipeSizing.Core
{
    /// <summary>IFGC Table 402.4(2): Schedule 40 metallic pipe, natural gas, inlet pressure less than 2 psi, pressure drop
    /// 0.5 in w.c., specific gravity 0.60, capacity in cubic feet of gas per hour (cfh). Copied from the 2021 Seattle
    /// Fuel Gas Code, Ch. 4, Table 402.4(2) (adopted city code, IFGC 2021 base,
    /// https://seattle.gov/documents/departments/sdci/codes/fuelgascode/2021sfgcchapter4.pdf, read 21 Dec 2026);
    /// cross-checked 560 of 560 cells against the 2022 New York City Fuel Gas Code Table 402.4(2)
    /// (https://www.nyc.gov/assets/buildings/codes-pdf/cons_codes_2022/2022FGC_Chapter4_GasPipingWB.pdf).
    /// Only the 1/2 to 4 in columns and the 10 to 2,000 ft rows are in v1. NA (flow under 10 cfh) is stored as 0.</summary>
    public static class GasTable
    {
        public const string Name = "IFGC Table 402.4(2)";
        public const string Conditions = "Natural gas, under 2 psi, 0.5 in w.c. drop, Schedule 40 steel, longest length method, IFGC Table 402.4(2)";
        public const double SpecificGravity = 0.60, PressureDropInWc = 0.5;
        public static readonly string[] Sizes = { "1/2", "3/4", "1", "1-1/4", "1-1/2", "2", "2-1/2", "3", "4" };
        public static readonly double[] Nominal = { 0.5, 0.75, 1, 1.25, 1.5, 2, 2.5, 3, 4 };
        /// <summary>Actual inside diameter in inches per column (the table's own header).</summary>
        public static readonly double[] ActualId = { 0.622, 0.824, 1.049, 1.380, 1.610, 2.067, 2.469, 3.068, 4.026 };

        /// <summary>Row length in feet, then the capacity in cfh for each column of Sizes.</summary>
        internal static readonly int[,] Cells =
        {
            { 10, 172, 360, 678, 1390, 2090, 4020, 6400, 11300, 23100 },
            { 20, 118, 247, 466, 957, 1430, 2760, 4400, 7780, 15900 },
            { 30, 95, 199, 374, 768, 1150, 2220, 3530, 6250, 12700 },
            { 40, 81, 170, 320, 657, 985, 1900, 3020, 5350, 10900 },
            { 50, 72, 151, 284, 583, 873, 1680, 2680, 4740, 9660 },
            { 60, 65, 137, 257, 528, 791, 1520, 2430, 4290, 8760 },
            { 70, 60, 126, 237, 486, 728, 1400, 2230, 3950, 8050 },
            { 80, 56, 117, 220, 452, 677, 1300, 2080, 3670, 7490 },
            { 90, 52, 110, 207, 424, 635, 1220, 1950, 3450, 7030 },
            { 100, 50, 104, 195, 400, 600, 1160, 1840, 3260, 6640 },
            { 125, 44, 92, 173, 355, 532, 1020, 1630, 2890, 5890 },
            { 150, 40, 83, 157, 322, 482, 928, 1480, 2610, 5330 },
            { 175, 37, 77, 144, 296, 443, 854, 1360, 2410, 4910 },
            { 200, 34, 71, 134, 275, 412, 794, 1270, 2240, 4560 },
            { 250, 30, 63, 119, 244, 366, 704, 1120, 1980, 4050 },
            { 300, 27, 57, 108, 221, 331, 638, 1020, 1800, 3670 },
            { 350, 25, 53, 99, 203, 305, 587, 935, 1650, 3370 },
            { 400, 23, 49, 92, 189, 283, 546, 870, 1540, 3140 },
            { 450, 22, 46, 86, 177, 266, 512, 816, 1440, 2940 },
            { 500, 21, 43, 82, 168, 251, 484, 771, 1360, 2780 },
            { 550, 20, 41, 78, 159, 239, 459, 732, 1290, 2640 },
            { 600, 19, 39, 74, 152, 228, 438, 699, 1240, 2520 },
            { 650, 18, 38, 71, 145, 218, 420, 669, 1180, 2410 },
            { 700, 17, 36, 68, 140, 209, 403, 643, 1140, 2320 },
            { 750, 17, 35, 66, 135, 202, 389, 619, 1090, 2230 },
            { 800, 16, 34, 63, 130, 195, 375, 598, 1060, 2160 },
            { 850, 16, 33, 61, 126, 189, 363, 579, 1020, 2090 },
            { 900, 15, 32, 59, 122, 183, 352, 561, 992, 2020 },
            { 950, 15, 31, 58, 118, 178, 342, 545, 963, 1960 },
            { 1000, 14, 30, 56, 115, 173, 333, 530, 937, 1910 },
            { 1100, 14, 28, 53, 109, 164, 316, 503, 890, 1810 },
            { 1200, 13, 27, 51, 104, 156, 301, 480, 849, 1730 },
            { 1300, 12, 26, 49, 100, 150, 289, 460, 813, 1660 },
            { 1400, 12, 25, 47, 96, 144, 277, 442, 781, 1590 },
            { 1500, 11, 24, 45, 93, 139, 267, 426, 752, 1530 },
            { 1600, 11, 23, 44, 89, 134, 258, 411, 727, 1480 },
            { 1700, 11, 22, 42, 86, 130, 250, 398, 703, 1430 },
            { 1800, 10, 22, 41, 84, 126, 242, 386, 682, 1390 },
            { 1900, 10, 21, 40, 81, 122, 235, 375, 662, 1350 },
            { 2000, 0, 20, 39, 79, 119, 229, 364, 644, 1310 },
        };

        public static int RowCount => Cells.GetLength(0);
        public static int RowFeet(int row) => Cells[row, 0];
        public static double Capacity(int row, int col) => Cells[row, col + 1];
        public static int MaxFeet => Cells[RowCount - 1, 0];

        /// <summary>The row used for a longest length: the first row whose length is at or above it (never a shorter row).
        /// -1 when the length is over the last row (2,000 ft) or not a finite positive number.</summary>
        public static int RowFor(double feet)
        {
            if (double.IsNaN(feet) || double.IsInfinity(feet) || feet < 0) return -1;
            for (int r = 0; r < RowCount; r++) if (feet <= Cells[r, 0]) return r;
            return -1;
        }

        /// <summary>The smallest column whose capacity in the row is at or above the flow; -1 when even 4 in is too small.
        /// NA cells (0) never carry a flow.</summary>
        public static int ColumnFor(int row, double cfh)
        {
            if (row < 0 || double.IsNaN(cfh) || cfh < 0) return -1;
            for (int c = 0; c < Sizes.Length; c++) { double cap = Cells[row, c + 1]; if (cap > 0 && cap >= cfh) return c; }
            return -1;
        }

        public static string Label(int col) => col < 0 ? "" : Sizes[col] + "\"";
    }
}
