using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace FireAlarmCalcs.Core
{
    public enum DeviceType { SlcDevice, NacAppliance, PanelLoad, Other }

    /// <summary>Where a current or voltage came from. Every device row and every panel value needs one (SPEC story 2).</summary>
    [DataContract]
    public sealed class Citation
    {
        [DataMember(Order = 1)] public string Maker { get; set; } = "";
        [DataMember(Order = 2)] public string Model { get; set; } = "";
        [DataMember(Order = 3)] public string DataSheet { get; set; } = "";
        [DataMember(Order = 4)] public string Revision { get; set; } = "";
        [DataMember(Order = 5)] public string Page { get; set; } = "";

        /// <summary>Every field filled. A partial citation is no citation.</summary>
        public bool IsComplete => new[] { Maker, Model, DataSheet, Revision, Page }.All(s => !string.IsNullOrWhiteSpace(s));
        public List<string> Missing()
        {
            var m = new List<string>();
            if (string.IsNullOrWhiteSpace(Maker)) m.Add("maker"); if (string.IsNullOrWhiteSpace(Model)) m.Add("model");
            if (string.IsNullOrWhiteSpace(DataSheet)) m.Add("data sheet"); if (string.IsNullOrWhiteSpace(Revision)) m.Add("revision/date");
            if (string.IsNullOrWhiteSpace(Page)) m.Add("page");
            return m;
        }
        public override string ToString() => IsComplete ? Maker.Trim() + " " + Model.Trim() + ", " + DataSheet.Trim() + " rev " + Revision.Trim() + ", p. " + Page.Trim() : "(no citation)";
    }

    /// <summary>One row of the office device table. Currents in mA, as on the data sheet.</summary>
    [DataContract]
    public sealed class DeviceRow
    {
        [DataMember(Order = 1)] public string Name { get; set; } = "";
        [DataMember(Order = 2)] public DeviceType Type { get; set; }
        [DataMember(Order = 3)] public double? StandbyMa { get; set; }
        [DataMember(Order = 4)] public double? AlarmMa { get; set; }
        /// <summary>Minimum listed operating voltage (NAC appliances). Blank = Check on every NAC it is on.</summary>
        [DataMember(Order = 5)] public double? MinVolts { get; set; }
        [DataMember(Order = 6)] public string Setting { get; set; } = "";
        [DataMember(Order = 7)] public Citation Citation { get; set; } = new Citation();

        /// <summary>Why this row cannot be saved or used, or empty. Rows that fail never enter a total.</summary>
        public List<string> Problems()
        {
            var p = new List<string>();
            if (string.IsNullOrWhiteSpace(Name)) p.Add("has no name");
            if ((Name ?? "").IndexOf("example, not a real device", StringComparison.OrdinalIgnoreCase) >= 0) p.Add("is the example row, not a real device");
            if (StandbyMa == null) p.Add("has no standby current"); else { var e = Ranges.Current(StandbyMa); if (e != null) p.Add("standby current " + e); }
            if (AlarmMa == null) p.Add("has no alarm current"); else { var e = Ranges.Current(AlarmMa); if (e != null) p.Add("alarm current " + e); }
            if (MinVolts != null) { var e = Ranges.MinVolts(MinVolts); if (e != null) p.Add("minimum voltage " + e); }
            if (Citation == null || !Citation.IsComplete) p.Add("has no full citation (" + string.Join(", ", (Citation ?? new Citation()).Missing()) + " missing)");
            return p;
        }
    }

    /// <summary>A panel or power supply with its own battery. Currents in mA, NAC rating in A, start voltage in V.</summary>
    [DataContract]
    public sealed class Panel
    {
        [DataMember(Order = 1)] public string Name { get; set; } = "";
        [DataMember(Order = 2)] public double? StandbyMa { get; set; }
        [DataMember(Order = 3)] public double? AlarmMa { get; set; }
        [DataMember(Order = 4)] public Citation CurrentCitation { get; set; } = new Citation();
        /// <summary>Rating of each NAC output, A.</summary>
        [DataMember(Order = 5)] public double? NacRatingA { get; set; }
        /// <summary>NAC output voltage at the end of battery discharge (V). Never defaulted: blank = Check.</summary>
        [DataMember(Order = 6)] public double? NacStartVolts { get; set; }
        [DataMember(Order = 7)] public Citation VoltsCitation { get; set; } = new Citation();
        /// <summary>Largest battery the charger can charge (Ah). Blank = Check.</summary>
        [DataMember(Order = 8)] public double? MaxChargerAh { get; set; }
        /// <summary>Circuit names that belong to this panel: comma-separated; "N1-*" is a prefix rule, any case.</summary>
        [DataMember(Order = 9)] public string Circuits { get; set; } = "";
        /// <summary>Other loads on this panel's battery: aux / 24 V outputs, relays, duct detectors, door holders, power supply loads.</summary>
        [DataMember(Order = 10)] public List<OtherLoad> OtherLoads { get; set; } = new List<OtherLoad>();

        public bool Owns(string circuit)
        {
            var c = Circuit.Normalize(circuit);
            if (c.Length == 0) return false;
            foreach (var raw in (Circuits ?? "").Split(','))
            {
                var r = Circuit.Normalize(raw);
                if (r.Length == 0) continue;
                if (r.EndsWith("*")) { var pre = r.Substring(0, r.Length - 1); if (pre.Length > 0 && c.StartsWith(pre, StringComparison.Ordinal)) return true; }
                else if (r == c) return true;
            }
            return false;
        }
    }

    /// <summary>A load on a panel's battery that is not a block in the drawing (aux / 24 V output). Currents in mA, user-cited.</summary>
    [DataContract]
    public sealed class OtherLoad
    {
        [DataMember(Order = 1)] public string Name { get; set; } = "";
        [DataMember(Order = 2)] public int Qty { get; set; } = 1;
        [DataMember(Order = 3)] public double? StandbyMa { get; set; }
        [DataMember(Order = 4)] public double? AlarmMa { get; set; }
        [DataMember(Order = 5)] public Citation Citation { get; set; } = new Citation();
        public List<string> Problems()
        {
            var p = new List<string>();
            if (string.IsNullOrWhiteSpace(Name)) p.Add("has no name");
            if (Qty < 1) p.Add("quantity must be 1 or more");
            if (StandbyMa == null) p.Add("has no standby current"); else { var e = Ranges.Current(StandbyMa); if (e != null) p.Add("standby current " + e); }
            if (AlarmMa == null) p.Add("has no alarm current"); else { var e = Ranges.Current(AlarmMa); if (e != null) p.Add("alarm current " + e); }
            if (Citation == null || !Citation.IsComplete) p.Add("has no full citation");
            return p;
        }
    }

    /// <summary>Valid range of every typed number (QA M1). Returns why a value is out of range, or null. The palette refuses
    /// to save an out-of-range value; a value loaded from a file that is out of range is a Check and its panel INCOMPLETE.</summary>
    public static class Ranges
    {
        static bool Bad(double? v) => v == null || double.IsNaN(v.Value) || double.IsInfinity(v.Value);
        /// <summary>Currents in mA: 0 or more, at most 100,000 mA (100 A).</summary>
        public static string Current(double? v) => Bad(v) ? "is not a number" : v < 0 ? "is below 0" : v > 100000 ? "is above 100,000 mA" : null;
        /// <summary>Our sanity bounds for 24 V DC fire alarm NACs (QA r2 M1), not a code value: a NAC appliance's listed
        /// minimum voltage 8 to 33 V (24 V appliances are listed in ranges such as 16-33 V; some filtered ones lower), and a
        /// panel NAC start voltage 16 to 30 V (24 V panels are tested from 85% to 110% of 24 V, 20.4-26.4 V, so 16-30 V
        /// takes every real start value). A value outside them is almost always a typing slip (1.6 for 16, 204 for 20.4).</summary>
        public const double MinVoltsLow = 8, MinVoltsHigh = 33, StartVoltsLow = 16, StartVoltsHigh = 30;
        public static string MinVolts(double? v) => Bad(v) ? "is not a number" : v < MinVoltsLow ? "is below 8 V (a 24 V appliance is not listed that low)" : v > MinVoltsHigh ? "is above 33 V (a 24 V appliance is not listed that high)" : null;
        public static string StartVolts(double? v) => Bad(v) ? "is not a number" : v < StartVoltsLow ? "is below 16 V (a 24 V panel NAC starts higher)" : v > StartVoltsHigh ? "is above 30 V (a 24 V panel NAC starts lower)" : null;
        public static string Amps(double? v) => Bad(v) ? "is not a number" : v <= 0 ? "must be above 0 A" : v > 100 ? "is above 100 A" : null;
        public static string Ah(double? v) => Bad(v) ? "is not a number" : v <= 0 ? "must be above 0 Ah" : v > 10000 ? "is above 10,000 Ah" : null;
        /// <summary>Allowance, spare: 0 to 100 %.</summary>
        public static string Percent(double? v) => Bad(v) ? "is not a number" : v < 0 ? "is below 0%" : v > 100 ? "is above 100%" : null;
        public static string Length(double? v) => Bad(v) ? "is not a number" : v <= 0 ? "must be above 0" : v > 1000000 ? "is too long" : null;
        public static string Hours(double? v) => Bad(v) ? "is not a number" : v <= 0 ? "must be above 0 h" : v > 1000 ? "is above 1,000 h" : null;
        public static string Minutes(double? v) => Bad(v) ? "is not a number" : v <= 0 ? "must be above 0 min" : v > 1440 ? "is above 1,440 min" : null;
    }

    /// <summary>NFPA 72 editions whose battery text we read in a public copy (DATA-SOURCES.md section 2). 2016 and 2022 are
    /// not covered: their final text was not checked, so they are not offered.</summary>
    public static class Editions
    {
        public const string Nfpa2019 = "NFPA 72-2019";
        public static readonly string[] Supported = { Nfpa2019 };
        public const double MinMarginPct = 20;
        public const double MinStandbyHours = 24;
        public const string MarginClause = "10.6.7.2.1.1";
        public const string HoursClause = "10.6.7.2.1";
        public const string VoiceClause = "10.6.7.2.1.2";
        public const string NotCovered = "NFPA 72-2016 and 2022 are not covered in this version (their final text was not checked).";
    }

    public static class Circuit
    {
        /// <summary>Circuit names compare trimmed, upper case, inner spaces collapsed: "n1-2" = "N1-2" (SPEC test plan).</summary>
        public static string Normalize(string s) => string.Join(" ", (s ?? "").Trim().ToUpperInvariant().Split(new[] { ' ', '\t', '\u00a0' }, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Per-NAC inputs: length to the last appliance and wire.</summary>
    [DataContract]
    public sealed class NacInput
    {
        [DataMember(Order = 1)] public string Circuit { get; set; } = "";
        /// <summary>Length in the drawing's length unit (ft or m), typed or read from a picked polyline.</summary>
        [DataMember(Order = 2)] public double? Length { get; set; }
        [DataMember(Order = 3)] public string LengthSource { get; set; } = "";
        /// <summary>Wire size key from the wire table, e.g. "14 AWG solid". Blank = the Details default.</summary>
        [DataMember(Order = 4)] public string Wire { get; set; } = "";
        /// <summary>Vertical/routing allowance %. Null = the Details default.</summary>
        [DataMember(Order = 5)] public double? AllowancePct { get; set; }
    }

    /// <summary>Calculation settings (Details). Defaults are shown on the result and in Settings.</summary>
    [DataContract]
    public sealed class CalcSettings
    {
        [DataMember(Order = 1)] public double StandbyHours { get; set; } = 24;
        /// <summary>Alarm minutes: 5, or 15 when VoiceEvac is checked.</summary>
        [DataMember(Order = 2)] public bool VoiceEvac { get; set; }
        /// <summary>Safety margin in percent: 20 or 25, labelled with the edition (DATA-SOURCES.md).</summary>
        [DataMember(Order = 3)] public double MarginPct { get; set; } = 20;
        [DataMember(Order = 4)] public string DefaultWire { get; set; } = "14 AWG solid";
        [DataMember(Order = 5)] public double DefaultAllowancePct { get; set; }
        /// <summary>Spare % on the allowed drop (HCAI PIN 63 in California); 0 = off.</summary>
        [DataMember(Order = 6)] public double SparePct { get; set; }
        [DataMember(Order = 7)] public string FilterWords { get; set; } = "FA, FIRE, SMOKE, HORN, STROBE, PULL, DET, SPKR";
        [DataMember(Order = 8)] public bool IncludeNested { get; set; } = true;
        [DataMember(Order = 9)] public bool IncludeOffFrozen { get; set; }
        [DataMember(Order = 10)] public bool IncludeXrefs { get; set; }
        /// <summary>Attribute tag that holds the circuit, e.g. CIRCUIT. Blank = Assign (XData) only.</summary>
        [DataMember(Order = 11)] public string CircuitTag { get; set; } = "";
        [DataMember(Order = 12)] public double? AlarmMinutesOverride { get; set; }
        /// <summary>Code edition the battery rules come from. Only Editions.Supported is offered; anything else = Check.</summary>
        [DataMember(Order = 13)] public string Edition { get; set; } = Editions.Nfpa2019;
        /// <summary>Printed on every placed table and the Excel file (buyer: reviewers want it).</summary>
        [DataMember(Order = 14)] public string Project { get; set; } = "";
        [DataMember(Order = 15)] public string Designer { get; set; } = "";

        public bool EditionSupported => Editions.Supported.Contains((Edition ?? "").Trim());
        /// <summary>Every setting out of its valid range, as Check text (empty = all fine).</summary>
        public List<string> Problems()
        {
            var p = new List<string>();
            if (!EditionSupported) p.Add("Code edition \"" + Edition + "\" is not covered. " + Editions.NotCovered);
            var e = Ranges.Hours(StandbyHours); if (e != null) p.Add("Standby hours " + e + ".");
            else if (StandbyHours < Editions.MinStandbyHours - 1e-9) p.Add("Standby hours " + Fmt.N(StandbyHours, 1) + " is below the " + Fmt.N(Editions.MinStandbyHours, 0) + " h of " + Editions.Nfpa2019 + " " + Editions.HoursClause + ".");
            if (AlarmMinutesOverride != null) { e = Ranges.Minutes(AlarmMinutesOverride); if (e != null) p.Add("Alarm minutes " + e + "."); else if (AlarmMinutesOverride < (VoiceEvac ? 15 : 5) - 1e-9) p.Add("Alarm minutes " + Fmt.N(AlarmMinutesOverride.Value, 1) + " is below the " + (VoiceEvac ? "15" : "5") + " min of " + Editions.Nfpa2019 + "."); }
            if (double.IsNaN(MarginPct) || double.IsInfinity(MarginPct) || MarginPct > 100) p.Add("Margin is not between " + Fmt.N(Editions.MinMarginPct, 0) + "% and 100%.");
            else if (MarginPct < Editions.MinMarginPct - 1e-9) p.Add("Margin " + Fmt.N(MarginPct, 0) + "% is below the " + Fmt.N(Editions.MinMarginPct, 0) + "% of " + Editions.Nfpa2019 + " " + Editions.MarginClause + ".");
            e = Ranges.Percent(DefaultAllowancePct); if (e != null) p.Add("Default allowance " + e + ".");
            e = Ranges.Percent(SparePct); if (e != null) p.Add("Spare " + e + ".");
            return p;
        }

        public double AlarmHours => (AlarmMinutesOverride ?? (VoiceEvac ? 15.0 : 5.0)) / 60.0;
        public string Label => Fmt.N(StandbyHours, 0) + " h / " + Fmt.N(AlarmHours * 60, 0) + " min / +" + Fmt.N(MarginPct, 0) + "% margin";
        /// <summary>Where the margin comes from (DATA-SOURCES.md section 2). Only NFPA 72-2019 is covered.</summary>
        public string MarginSource => Math.Abs(MarginPct - 20) < 1e-9 ? "20% safety margin: NFPA 72-2019 10.6.7.2.1.1."
            : "+" + Fmt.N(MarginPct, 0) + "% typed by you; NFPA 72-2019 10.6.7.2.1.1 asks for at least 20%.";
        /// <summary>One line printed on every table and the Excel file: edition, hours and margin with clauses.</summary>
        public string CodeLine => (EditionSupported ? Editions.Nfpa2019 : "Edition not covered") + ": " + Fmt.N(StandbyHours, 0) + " h standby + " + Fmt.N(AlarmHours * 60, 0) + " min alarm (" + (VoiceEvac && AlarmMinutesOverride == null ? Editions.VoiceClause : Editions.HoursClause) + "), +" + Fmt.N(MarginPct, 0) + "% margin (" + Editions.MarginClause + ")";
        public string HoursSource => VoiceEvac ? "24 h + 15 min (voice evacuation): NFPA 72-2019 10.6.7.2.1.2." : "24 h + 5 min: NFPA 72-2019 10.6.7.2.1.";
    }

    /// <summary>Everything stored in one drawing (named dictionary): mapping, panels, NAC inputs, settings. Inputs only, no results.</summary>
    [DataContract]
    public sealed class DrawingSetup
    {
        /// <summary>Block effective name (upper case) -> device row name, or NotFireAlarm.</summary>
        [DataMember(Order = 1)] public Dictionary<string, string> Mapping { get; set; } = new Dictionary<string, string>();
        [DataMember(Order = 2)] public List<Panel> Panels { get; set; } = new List<Panel>();
        [DataMember(Order = 3)] public List<NacInput> Nacs { get; set; } = new List<NacInput>();
        [DataMember(Order = 4)] public CalcSettings Settings { get; set; } = new CalcSettings();
        public const string NotFireAlarm = "(not fire alarm)";

        public NacInput Nac(string circuit)
        {
            var c = Circuit.Normalize(circuit);
            var n = Nacs.FirstOrDefault(x => Circuit.Normalize(x.Circuit) == c);
            if (n == null) { n = new NacInput { Circuit = c }; Nacs.Add(n); }
            return n;
        }
    }

    /// <summary>The office tables (JSON file the user keeps): devices and battery sizes.</summary>
    [DataContract]
    public sealed class OfficeTables
    {
        [DataMember(Order = 1)] public List<DeviceRow> Devices { get; set; } = new List<DeviceRow>();
        /// <summary>Battery sizes the office uses, Ah (e.g. 7, 12, 18, 26, 33, 55). Typed by the user, never shipped values.</summary>
        [DataMember(Order = 2)] public List<double> BatteriesAh { get; set; } = new List<double>();
    }

    /// <summary>
    /// One block reference as the AutoCAD layer reads it. Shape copied from AutoCAD: BlockReference.Name is the
    /// definition actually inserted ("*U12" for a dynamic block with a changed visibility state); the effective name
    /// comes from DynamicBlockTableRecord; attributes are AttributeReference Tag/TextString pairs (tags are stored in
    /// upper case by AutoCAD, but compared ignoring case here); xref blocks sit in an xref's block table record.
    /// </summary>
    public sealed class BlockInstance
    {
        public string Handle = "";
        /// <summary>Handle of the top-level reference this one sits in (nested one level), else empty.</summary>
        public string ParentHandle = "";
        public string BlockName = "";
        /// <summary>Dynamic master name, or null when the reference is not dynamic.</summary>
        public string DynamicName;
        public string Layer = "0";
        public bool LayerOff, LayerFrozen, InXref, IsMInsert;
        /// <summary>Layout name when the reference is in paper space; empty = model space.</summary>
        public string Space = "";
        /// <summary>An attached xref that is not loaded/resolved: its blocks cannot be read (always a Check).</summary>
        public bool UnresolvedXref;
        public List<KeyValuePair<string, string>> Attributes = new List<KeyValuePair<string, string>>();
        /// <summary>Circuit the user assigned (XData). Wins over the attribute.</summary>
        public string XDataCircuit;
        public double X, Y;

        /// <summary>Unique per counted thing: a nested reference repeats in every parent reference.</summary>
        public string Key => string.IsNullOrEmpty(ParentHandle) ? Handle : ParentHandle + "/" + Handle;
        /// <summary>The name a user sees: the dynamic master, else the inserted definition. Null for an anonymous block with no master.</summary>
        public string EffectiveName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(DynamicName)) return DynamicName.Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(BlockName) || BlockName.StartsWith("*")) return null;
                return BlockName.Trim().ToUpperInvariant();
            }
        }
        public string Attribute(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            foreach (var kv in Attributes) if (string.Equals((kv.Key ?? "").Trim(), tag.Trim(), StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }
    }
}
