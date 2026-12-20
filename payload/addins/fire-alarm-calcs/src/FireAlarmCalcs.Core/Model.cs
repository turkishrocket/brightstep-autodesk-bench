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
            if (StandbyMa == null) p.Add("has no standby current"); else { var e = Ranges.Check(Ranges.Standby(Type), StandbyMa); if (e != null) p.Add("standby current " + e); }
            if (AlarmMa == null) p.Add("has no alarm current"); else { var e = Ranges.Check(Ranges.Alarm(Type), AlarmMa); if (e != null) p.Add("alarm current " + e); }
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
            if (Qty < 1) p.Add("quantity must be 1 or more"); else { var e = Ranges.Check(Field.OtherLoadQty, Qty); if (e != null) p.Add("quantity " + e); }
            if (StandbyMa == null) p.Add("has no standby current"); else { var e = Ranges.Check(Field.OtherLoadStandbyMa, StandbyMa); if (e != null) p.Add("standby current " + e); }
            if (AlarmMa == null) p.Add("has no alarm current"); else { var e = Ranges.Check(Field.OtherLoadAlarmMa, AlarmMa); if (e != null) p.Add("alarm current " + e); }
            if (Citation == null || !Citation.IsComplete) p.Add("has no full citation");
            return p;
        }
    }

    /// <summary>Every numeric input field. Each has one row in <see cref="Ranges.Table"/> (QA r3 M1: one table, every field).</summary>
    public enum Field
    {
        PanelStandbyMa, PanelAlarmMa, NacRatingA, NacStartVolts, ChargerAh, BatteryAh,
        SlcStandbyMa, SlcAlarmMa, NacStandbyMa, NacAlarmMa, LoadStandbyMa, LoadAlarmMa, OtherStandbyMa, OtherAlarmMa,
        OtherLoadStandbyMa, OtherLoadAlarmMa, OtherLoadQty, MinVolts, LengthFt, LengthM,
        AllowancePct, SparePct, MarginPct, StandbyHours, AlarmMinutes,
    }

    /// <summary>One plausible range. ZeroOk: 0 is a real value (no standby draw) even though the range starts higher.</summary>
    public sealed class Bound
    {
        public Field Field; public string Label = ""; public string Unit = ""; public double Low, High; public bool LowExclusive, ZeroOk;
        /// <summary>A mA field where a value under Low most likely is amps typed in mA (0.1 for 100 mA).</summary>
        public bool AmpsSlip;
    }

    /// <summary>
    /// Plausible range of EVERY typed number (QA r2 M1, r3 M1). These are our sanity bounds for 24 V DC fire alarm work, not
    /// code values: a value outside them is almost always a typing slip (a decimal point, or amps typed in a mA field), and a
    /// slip must never give a PASS. The palette refuses to save such a value with a plain message naming the field and the
    /// likely slip ("Charger max Ah 260 Ah is above 200 Ah ... did you mean 26?"); a value loaded from a file that is out of
    /// range is a Check and its panel INCOMPLETE. Reasons per row below.
    /// </summary>
    public static class Ranges
    {
        public static readonly IReadOnlyList<Bound> Table = new List<Bound>
        {
            // Panel or NAC power supply alone (its own data sheet line): standby and alarm draws are tens to a few hundred
            // mA; under 10 mA no panel runs (0.1 typed for 100 mA = amps in a mA field). 10 A standby / 20 A alarm is above
            // any single panel supply's rating, so more is a slip (x10 or a missing decimal point).
            new Bound { Field = Field.PanelStandbyMa, Label = "panel standby current", Unit = "mA", Low = 10, High = 10000, AmpsSlip = true },
            new Bound { Field = Field.PanelAlarmMa, Label = "panel alarm current", Unit = "mA", Low = 10, High = 20000, AmpsSlip = true },
            // Each NAC output is rated about 1.5 to 3 A on panel and booster data sheets (whole boosters up to about 8-10 A):
            // over 10 A is a slip (30 for 3.0). Under 0.25 A no NAC output is listed (0.3 for 3 would only refuse, never pass).
            new Bound { Field = Field.NacRatingA, Label = "NAC rating", Unit = "A", Low = 0.25, High = 10 },
            // QA r2 M1: 24 V panels are tested from 85% to 110% of 24 V (20.4-26.4 V); 16-30 V takes every real start value.
            new Bound { Field = Field.NacStartVolts, Label = "NAC start voltage", Unit = "V", Low = 16, High = 30 },
            // Panel chargers are listed for 7 Ah up to about 200 Ah (the largest networked panels); sealed lead-acid fire
            // alarm batteries are 1.2 to 200 Ah. Over 200 is a slip (260 for 26) that would hide a charger overload.
            new Bound { Field = Field.ChargerAh, Label = "charger max", Unit = "Ah", Low = 1, High = 200 },
            new Bound { Field = Field.BatteryAh, Label = "battery size", Unit = "Ah", Low = 1, High = 200 },
            // Addressable SLC devices draw microamps to a few mA, so no low bound can catch amps typed as mA (0 is real);
            // 4-wire detectors typed here draw up to a few tens of mA. Over 50 / 200 mA is a slip.
            new Bound { Field = Field.SlcStandbyMa, Label = "SLC device standby current", Unit = "mA", Low = 0, High = 50 },
            new Bound { Field = Field.SlcAlarmMa, Label = "SLC device alarm current", Unit = "mA", Low = 0, High = 200 },
            // NAC appliances draw nothing in standby on a supervised NAC (0; 10 mA is generous). In alarm the smallest horns
            // draw a few mA and high-candela strobes up to about 1 A: under 1 mA is amps typed in a mA field (0.2 for 200 mA),
            // over 2,000 mA is a slip.
            new Bound { Field = Field.NacStandbyMa, Label = "NAC appliance standby current", Unit = "mA", Low = 0, High = 10 },
            new Bound { Field = Field.NacAlarmMa, Label = "NAC appliance alarm current", Unit = "mA", Low = 1, High = 2000, AmpsSlip = true },
            // Panel loads (annunciators, relays, door holders, aux power supply loads): 0 when off in that state, else at
            // least about 10 mA; under 1 mA is amps typed in a mA field (0.025 for 25 mA). Aux outputs are rated a few A.
            new Bound { Field = Field.LoadStandbyMa, Label = "panel load standby current", Unit = "mA", Low = 1, High = 5000, ZeroOk = true, AmpsSlip = true },
            new Bound { Field = Field.LoadAlarmMa, Label = "panel load alarm current", Unit = "mA", Low = 1, High = 5000, ZeroOk = true, AmpsSlip = true },
            new Bound { Field = Field.OtherLoadStandbyMa, Label = "other load standby current", Unit = "mA", Low = 1, High = 5000, ZeroOk = true, AmpsSlip = true },
            new Bound { Field = Field.OtherLoadAlarmMa, Label = "other load alarm current", Unit = "mA", Low = 1, High = 5000, ZeroOk = true, AmpsSlip = true },
            // Device rows of type Other can be anything (a module drawing microamps): no low bound, the aux-output high bound.
            new Bound { Field = Field.OtherStandbyMa, Label = "device standby current", Unit = "mA", Low = 0, High = 5000 },
            new Bound { Field = Field.OtherAlarmMa, Label = "device alarm current", Unit = "mA", Low = 0, High = 5000 },
            new Bound { Field = Field.OtherLoadQty, Label = "other load quantity", Unit = "", Low = 1, High = 1000 },
            // QA r2 M1: 24 V appliances are listed in ranges such as 16-33 V; some filtered ones lower.
            new Bound { Field = Field.MinVolts, Label = "minimum voltage", Unit = "V", Low = 8, High = 33 },
            // A lumped 24 V NAC run past 10,000 ft (3,050 m) never passes at real loads; under 1 ft (0.3 m) is a slip.
            new Bound { Field = Field.LengthFt, Label = "NAC length", Unit = "ft", Low = 1, High = 10000 },
            new Bound { Field = Field.LengthM, Label = "NAC length", Unit = "m", Low = 0.3, High = 3050 },
            // Percentages 0-100. A x10 slip in allowance, spare or margin only makes the result stricter (never a false PASS).
            new Bound { Field = Field.AllowancePct, Label = "allowance", Unit = "%", Low = 0, High = 100 },
            new Bound { Field = Field.SparePct, Label = "spare", Unit = "%", Low = 0, High = 100 },
            new Bound { Field = Field.MarginPct, Label = "battery margin", Unit = "%", Low = 0, High = 100 },
            // Standby is 24 h by NFPA 72-2019 10.6.7.2.1 (some authorities ask 60 or 72 h); over a week (168 h) is a slip
            // (240 for 24). Under 24 h is a separate Check (CalcSettings.Problems).
            new Bound { Field = Field.StandbyHours, Label = "standby hours", Unit = "h", Low = 1, High = 168 },
            // Alarm is 5 or 15 min by NFPA 72-2019 (some ask 2 h); under 1 min is a slip (0.5 for 5), over 4 h too.
            new Bound { Field = Field.AlarmMinutes, Label = "alarm minutes", Unit = "min", Low = 1, High = 240 },
        };

        static readonly Dictionary<Field, Bound> ByField = Table.ToDictionary(b => b.Field);
        public static Bound Of(Field f) => ByField[f];

        static bool Bad(double? v) => v == null || double.IsNaN(v.Value) || double.IsInfinity(v.Value);
        static string G(double v) => v.ToString("#,0.###", System.Globalization.CultureInfo.InvariantCulture);
        static string U(Bound b, double v) => G(v) + (b.Unit.Length == 0 ? "" : b.Unit == "%" ? "%" : " " + b.Unit);

        /// <summary>The likely intended value: the first of x1000 (amps typed in mA), x10, /10, x100, /100, /1000 that lands
        /// inside the range, or null.</summary>
        public static double? Guess(Field f, double v)
        {
            var b = Of(f);
            if (v <= 0) return null;
            foreach (var k in new[] { b.AmpsSlip && v < b.Low ? 1000.0 : 0, 10, 0.1, 100, 0.01, 0.001 })
            {
                if (k == 0) continue;
                var x = Math.Round(v * k, 6);
                if (x >= b.Low && x <= b.High && !(b.LowExclusive && x <= b.Low)) return x;
            }
            return null;
        }

        /// <summary>Why the value is outside its plausible range, or null when it is fine. Starts with the value, ends with
        /// the likely slip ("260 Ah is above 200 Ah, the most a charger is listed for here: did you mean 26?").</summary>
        public static string Check(Field f, double? v)
        {
            var b = Of(f);
            if (Bad(v)) return "is not a number";
            var x = v.Value;
            if (b.ZeroOk && x == 0) return null;
            string why = null;
            if (x < 0) why = U(b, x) + " is below 0";
            else if (x < b.Low || (b.LowExclusive && x <= b.Low)) why = U(b, x) + " is below " + U(b, b.Low) + (b.ZeroOk ? " (0 is fine when it draws nothing)" : "") + ", the least a real " + b.Label + " is";
            else if (x > b.High) why = U(b, x) + " is above " + U(b, b.High) + ", the most a real " + b.Label + " is";
            if (why == null) return f == Field.OtherLoadQty && Math.Abs(x - Math.Round(x)) > 1e-9 ? "must be a whole number" : null;
            var g = Guess(f, x);
            if (g != null) why += ": did you mean " + G(g.Value) + (b.AmpsSlip && x < b.Low && Math.Abs(g.Value - x * 1000) < 1e-6 ? " (the field is in mA, not A)" : "") + "?";
            return why;
        }

        public static Func<double?, string> For(Field f) => v => Check(f, v);

        /// <summary>Range field of a device row's current by its type (SLC, NAC appliance, panel load, other).</summary>
        public static Field Standby(DeviceType t) => t == DeviceType.SlcDevice ? Field.SlcStandbyMa : t == DeviceType.NacAppliance ? Field.NacStandbyMa : t == DeviceType.PanelLoad ? Field.LoadStandbyMa : Field.OtherStandbyMa;
        public static Field Alarm(DeviceType t) => t == DeviceType.SlcDevice ? Field.SlcAlarmMa : t == DeviceType.NacAppliance ? Field.NacAlarmMa : t == DeviceType.PanelLoad ? Field.LoadAlarmMa : Field.OtherAlarmMa;
        public static Field LengthField(string unit) => unit == "m" ? Field.LengthM : Field.LengthFt;

        // Shorthands kept for existing callers.
        public const double MinVoltsLow = 8, MinVoltsHigh = 33, StartVoltsLow = 16, StartVoltsHigh = 30;
        /// <summary>QA r3 m6: start minus minimum over this many volts is not a real 24 V NAC (start 30 V, min 8 V = 22 V).</summary>
        public const double MaxAllowedDropV = 10;
        public static string MinVolts(double? v) => Check(Field.MinVolts, v);
        public static string StartVolts(double? v) => Check(Field.NacStartVolts, v);
        public static string Amps(double? v) => Check(Field.NacRatingA, v);
        public static string Ah(double? v) => Check(Field.ChargerAh, v);
        public static string Percent(double? v) => Check(Field.AllowancePct, v);
        public static string Hours(double? v) => Check(Field.StandbyHours, v);
        public static string Minutes(double? v) => Check(Field.AlarmMinutes, v);
        public static string Length(double? v) => Check(Field.LengthFt, v);
        /// <summary>Any current in mA: only "not a number" or negative (the type-aware bounds are in the table).</summary>
        public static string Current(double? v) => Bad(v) ? "is not a number" : v < 0 ? G(v.Value) + " mA is below 0" : null;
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
        /// <summary>Handle (hex) of the picked route curve (QA r3 M2). Every count reads it again; blank = typed length.</summary>
        [DataMember(Order = 6)] public string RouteHandle { get; set; } = "";
        /// <summary>The route handle, also from setups saved before fix-r3 ("polyline 2F3" in LengthSource).</summary>
        public string Route => !string.IsNullOrWhiteSpace(RouteHandle) ? RouteHandle.Trim()
            : (LengthSource ?? "").StartsWith("polyline ", StringComparison.Ordinal) ? LengthSource.Substring(9).Trim() : "";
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
            e = Ranges.Check(Field.AllowancePct, DefaultAllowancePct); if (e != null) p.Add("Default allowance " + e + ".");
            e = Ranges.Check(Field.SparePct, SparePct); if (e != null) p.Add("Spare " + e + ".");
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
