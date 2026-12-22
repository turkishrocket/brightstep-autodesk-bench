using System;

namespace GasPipeSizing.Core
{
    /// <summary>Drawing units (INSUNITS) and the report's unit system.</summary>
    public static class Units
    {
        public const double M_PER_IN = 0.0254;
        public const double LBSF_TO_KGM2 = 0.45359237 / (0.3048 * 0.3048);   // 4.8824...

        /// <summary>Inches per drawing unit. Unitless (0) and unsupported codes return 1 only as a placeholder: the sizer
        /// refuses them (QA r2 M3) until the user picks the drawing unit in the window.</summary>
        public static double InchesPerUnit(int insunits)
        {
            switch (insunits)
            {
                case 1: return 1.0;                       // inches
                case 2: return 12.0;                      // feet
                case 21: return 1200.0 / 3937.0 / M_PER_IN; // US survey feet
                case 4: return 1.0 / 25.4;                // millimeters
                case 5: return 1.0 / 2.54;                // centimeters
                case 6: return 1000.0 / 25.4;             // meters
                default: return 1.0;
            }
        }

        /// <summary>INSUNITS codes this add-in reads as written (others read as inches, with a note).</summary>
        public static bool Known(int insunits) => insunits == 1 || insunits == 2 || insunits == 21 || insunits == 4 || insunits == 5 || insunits == 6;

        /// <summary>Metric report (mm sizes, m, m², kg) when the drawing is in mm, cm or m.</summary>
        public static bool IsMetric(int insunits) => insunits == 4 || insunits == 5 || insunits == 6;

        public static string UnitWord(int insunits)
        {
            switch (insunits)
            {
                case 1: return "inches"; case 2: return "feet"; case 21: return "US survey feet";
                case 4: return "millimeters"; case 5: return "centimeters"; case 6: return "meters";
                default: return "no unit set";
            }
        }

        /// <summary>The units the window offers when the drawing has none (code, word), in this order.</summary>
        public static readonly int[] Pickable = { 1, 2, 4, 5, 6 };

        public static string LengthWord(bool metric) => metric ? "m" : "ft";
        public static string AreaWord(bool metric) => metric ? "m²" : "sq ft";
        public static string WeightWord(bool metric) => metric ? "kg" : "lb";
        public static string SizeWord(bool metric) => metric ? "mm" : "in";

        /// <summary>Length in inches to the report unit (ft or m).</summary>
        public static double Length(double inches, bool metric) => metric ? inches * M_PER_IN : inches / 12.0;
        /// <summary>Area in square inches to the report unit (sq ft or m²).</summary>
        public static double Area(double sqIn, bool metric) => metric ? sqIn * M_PER_IN * M_PER_IN : sqIn / 144.0;
        /// <summary>Weight in pounds to the report unit (lb or kg).</summary>
        public static double Weight(double lb, bool metric) => metric ? lb * 0.45359237 : lb;
        /// <summary>A size in inches as the report shows it (in, or mm rounded to 1).</summary>
        public static double Size(double inches, bool metric) => metric ? Math.Round(inches * 25.4) : inches;
    }
}
