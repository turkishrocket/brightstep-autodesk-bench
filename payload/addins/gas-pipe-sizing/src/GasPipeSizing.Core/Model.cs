using System;
using System.Collections.Generic;
using System.Linq;

namespace GasPipeSizing.Core
{
    /// <summary>A straight piece of a line or polyline on a gas layer (drawing units, WCS). Polyline segment handle =
    /// "handle:index". Z is used for the true 3D length; joints are found in 3D.</summary>
    public sealed class Seg
    {
        public string Handle = "", Layer = "";
        public double X1, Y1, Z1, X2, Y2, Z2;
        public Seg() { }
        public Seg(string h, string layer, double x1, double y1, double x2, double y2, double z1 = 0, double z2 = 0)
        { Handle = h; Layer = layer; X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; Z1 = z1; Z2 = z2; }
        public double Length => Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1) + (Z2 - Z1) * (Z2 - Z1));
    }

    /// <summary>An arc, bulge, spline or other curve on a gas layer: a Check with its length, never sized in v1.</summary>
    public sealed class CurvePiece
    {
        public string Handle = "", Layer = "", Kind = "Arc";
        public double Length, X, Y;
    }

    /// <summary>A block reference in model space (effective name for dynamic blocks) with its extents and its visible
    /// attributes (tag -> value), drawing units.</summary>
    public sealed class BlockIn
    {
        public string Handle = "", Layer = "", Name = "";
        /// <summary>"" = a block in model space or in a loaded xref (read as an appliance); KindNested / KindMinsert =
        /// never read as a load (a Check when a gas end reaches it).</summary>
        public string Kind = "";
        public const string KindNested = "Nested", KindMinsert = "MINSERT", KindXref = "Xref";
        public double X, Y, MinX, MinY, MaxX, MaxY;
        public List<KeyValuePair<string, string>> Attributes = new List<KeyValuePair<string, string>>();
    }

    /// <summary>Text or MText on a gas layer (only riser words are looked for).</summary>
    public sealed class NoteIn
    {
        public string Handle = "", Layer = "", Text = "";
        public double X, Y;
    }

    public sealed class SizeOptions
    {
        public int Insunits = 1;
        /// <summary>Meter (point of delivery), drawing units, WCS.</summary>
        public double MeterX, MeterY, MeterZ;
        public bool HasMeter;
        /// <summary>Btu per cubic foot. Default 1,000.</summary>
        public double HeatingValue = 1000;
        /// <summary>Extra length for risers and fittings, feet, added to the longest length.</summary>
        public double ExtraFeet = 0;
        /// <summary>Btu/h by block name (case-insensitive). An attribute on the block always wins.</summary>
        public Dictionary<string, double> NameMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public string LabelPrefix = "G";
    }

    public sealed class SizeInput
    {
        public List<Seg> Lines = new List<Seg>();
        public List<CurvePiece> Curves = new List<CurvePiece>();
        public List<BlockIn> Blocks = new List<BlockIn>();
        /// <summary>Blocks found inside other blocks (positions in WCS). An appliance there is not read.</summary>
        public List<BlockIn> NestedBlocks = new List<BlockIn>();
        public List<NoteIn> Notes = new List<NoteIn>();
        /// <summary>Rows the host adds (xrefs, MEP objects, lines inside blocks, layer state).</summary>
        public List<CheckRow> HostChecks = new List<CheckRow>();
    }

    /// <summary>Something not sized, with the reason and where it is. Blocking rows stop label writing.</summary>
    public sealed class CheckRow
    {
        public string Reason = "";
        public bool Blocking;
        public string[] Handles = new string[0];
        /// <summary>Inches of gas line in this row that got no size (0 = a note, a block, a point).</summary>
        public double Length;
        public double MinX, MinY, MaxX, MaxY;
    }

    /// <summary>An appliance: a block at an open gas end.</summary>
    public sealed class ApplianceRow
    {
        public string Handle = "", Name = "";
        /// <summary>Btu/h and cfh; NaN when not known (a blocking Check).</summary>
        public double Btuh = double.NaN, Cfh = double.NaN;
        /// <summary>"Attribute BTU", "Name map", "" (missing).</summary>
        public string Source = "";
        /// <summary>Length from the meter along the pipe, inches (no extra length).</summary>
        public double PathLength;
        public double X, Y;
        public bool Known => !double.IsNaN(Cfh);
    }

    /// <summary>A section: the pipe between two nodes that are not plain 2-pipe joints (meter, tees, appliances, ends).</summary>
    public sealed class SectionRow
    {
        public int Id;
        public string From = "", To = "";
        public string[] Handles = new string[0];
        /// <summary>Inches.</summary>
        public double Length;
        public List<string> Serves = new List<string>();
        public double Btuh, Cfh;
        /// <summary>Column of GasTable.Sizes, -1 = not sized (see NotSized).</summary>
        public int Col = -1;
        public double Capacity;
        public string NotSized;
        /// <summary>Label point (middle of the section, drawing units) and the direction of the piece it sits on (radians).</summary>
        public double LabelX, LabelY, LabelZ, LabelAngle;
        public double MinX, MinY, MaxX, MaxY;
        /// <summary>Section ids from this one up to the meter (this one first).</summary>
        public List<int> PathToMeter = new List<int>();
        public bool Sized => Col >= 0 && NotSized == null;
        public string Size => Sized ? GasTable.Label(Col) : "";
    }

    public sealed class SizeResult
    {
        public bool Metric;
        public double InchesPerUnit = 1, HeatingValue = 1000, ExtraFeet;
        public List<SectionRow> Sections = new List<SectionRow>();
        public List<ApplianceRow> Appliances = new List<ApplianceRow>();
        public List<CheckRow> Checks = new List<CheckRow>();
        /// <summary>Longest length in feet including the extra length; NaN when there is none.</summary>
        public double LongestFeet = double.NaN;
        public string LongestTo = "";
        /// <summary>Table row length (ft) used, -1 when none.</summary>
        public int RowFeet = -1;
        public double TotalBtuh, TotalCfh;
        /// <summary>Block names (xref prefix removed) whose load could not be read while a gas end reaches them: the
        /// whole tree is a Check until each has a load or is marked "not an appliance" in the name map.</summary>
        public List<string> Unread = new List<string>();
        /// <summary>Inches of every straight line and curve read on gas layers.</summary>
        public double DrawnLength;
        public double SizedLength => Sections.Where(s => s.Sized).Sum(s => s.Length);
        public double CheckLength => Checks.Sum(c => c.Length);
        public bool Blocked => Checks.Any(c => c.Blocking);
        public int BlockingCount => Checks.Count(c => c.Blocking);
        /// <summary>Labels may be written only when nothing blocks and every section with a load has a size.</summary>
        public bool CanWrite => !Blocked && Sections.Count > 0 && Sections.All(s => s.Sized);
    }
}
