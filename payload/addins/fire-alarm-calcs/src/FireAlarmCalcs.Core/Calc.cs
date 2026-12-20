using System;
using System.Collections.Generic;
using System.Linq;

namespace FireAlarmCalcs.Core
{
    public enum Status { Pass, Check, Incomplete }

    /// <summary>Something not counted or not proven. Nothing in Checks enters a total (SPEC story 6).</summary>
    public sealed class CheckItem
    {
        public string Kind = "";
        /// <summary>Panel it makes incomplete; null = every panel (we cannot know where it belongs).</summary>
        public string Panel;
        public bool AllPanels;
        public string Text = "";
        public int Devices;
        public List<string> Keys = new List<string>();
        public override string ToString() => Text;
    }

    public sealed class CountedDevice
    {
        public BlockInstance Block; public DeviceRow Row; public string Circuit = ""; public string CircuitFrom = ""; public string Panel = "";
    }

    public sealed class BatteryLine { public string RowName = ""; public DeviceType Type; public int Qty; public double StandbyMaEach, AlarmMaEach; public bool IsOtherLoad; public double StandbyA => Qty * StandbyMaEach / 1000.0; public double AlarmA => Qty * AlarmMaEach / 1000.0; public List<string> Keys = new List<string>(); }

    public sealed class PanelResult
    {
        public Panel Panel; public List<BatteryLine> Lines = new List<BatteryLine>();
        public double StandbyA, AlarmA, StandbyAh, AlarmAh, RequiredAh;
        public double? BatteryAh; public Status Status; public string Why = "";
        public int NacPass, NacCheck, NacIncomplete;
    }

    public sealed class NacResult
    {
        public string Circuit = ""; public string Panel = ""; public int Devices; public double AlarmA;
        public double? RatingA, Length, LengthWithAllowance, PerThousand, DropV, StartV, EndV, MinV, AllowedDropV, PassLength;
        public string Wire = ""; public double AllowancePct; public Status Status; public string Why = ""; public List<string> Keys = new List<string>();
    }

    public sealed class Result
    {
        public string Unit = "ft";
        public CalcSettings Settings;
        public List<CountedDevice> Counted = new List<CountedDevice>();
        /// <summary>Fire alarm candidates the user marked "not fire alarm": not counted, not a Check (a user decision).</summary>
        public List<BlockInstance> Excluded = new List<BlockInstance>();
        public List<CheckItem> Checks = new List<CheckItem>();
        public List<PanelResult> Panels = new List<PanelResult>();
        public List<NacResult> Nacs = new List<NacResult>();
        /// <summary>Every candidate block key -> where it went: "counted", "check" or "excluded". Invariant: each once.</summary>
        public Dictionary<string, string> Fate = new Dictionary<string, string>();
        public int NotCountedDevices => Checks.Where(c => c.Devices > 0).Sum(c => c.Devices);
        public List<string> CandidateNames = new List<string>();
        /// <summary>Blocks whose name and layer carry no filter word (QA M3): name -> count. Shown on the Devices tab, never silent.</summary>
        public SortedDictionary<string, int> NotMatched = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public int NotMatchedTotal => NotMatched.Values.Sum();
        /// <summary>When the count ran (set by the host; Calc itself reads no clock) and the input fingerprint (QA M2).</summary>
        public DateTime CountedAt;
        public string Fingerprint = "";
    }

    /// <summary>The whole calculation. Stateless: the same drawing and inputs always give the same result.</summary>
    public static class Calc
    {
        /// <summary>Filter words from Details. Short words (under 4 letters) match a whole name part; longer words also
        /// match the start of a part ("SMOKEDET" for SMOKE), so FA never matches FACADE.</summary>
        public static bool Matches(string text, IEnumerable<string> words)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = Split(text.ToUpperInvariant());
            foreach (var w0 in words)
            {
                var w = (w0 ?? "").Trim().ToUpperInvariant(); if (w.Length == 0) continue;
                foreach (var p in parts) if (p == w || (w.Length >= 4 && p.StartsWith(w, StringComparison.Ordinal))) return true;
            }
            return false;
        }

        static List<string> Split(string s)
        {
            var r = new List<string>(); var cur = new System.Text.StringBuilder();
            void Flush() { if (cur.Length > 0) { r.Add(cur.ToString()); cur.Clear(); } }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!char.IsLetterOrDigit(c)) { Flush(); continue; }
                // letters and digits split: "SD2" -> SD, 2; "FA12" -> FA, 12
                if (cur.Length > 0 && char.IsDigit(c) != char.IsDigit(cur[cur.Length - 1])) Flush();
                cur.Append(c);
            }
            Flush();
            return r;
        }

        public static List<string> Words(CalcSettings s) => (s.FilterWords ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        static void Add(Result r, string kind, string text, string panel, bool all, IEnumerable<BlockInstance> blocks)
        {
            var list = blocks?.ToList() ?? new List<BlockInstance>();
            var c = new CheckItem { Kind = kind, Text = text, Panel = panel, AllPanels = all, Devices = list.Count, Keys = list.Select(b => b.Key).ToList() };
            r.Checks.Add(c);
            foreach (var b in list) r.Fate[b.Key] = "check";
        }

        static string Plural(int n, string one, string many) => n + " " + (n == 1 ? one : many);

        /// <summary>Absolute tolerance (ft or m) between a picked route's stored length and its length now (QA r3 M2).</summary>
        public const double RouteTolerance = 0.01;

        /// <param name="routes">Picked route handle -> its length now in ft or m, read by the host at this count; null
        /// value = erased, not a curve, or unreadable. A route handle missing here is treated as gone (Check).</param>
        public static Result Run(IList<BlockInstance> blocks, DrawingSetup setup, OfficeTables office, int insunits, IDictionary<string, double?> routes = null)
        {
            var s = setup.Settings ?? new CalcSettings();
            var r = new Result { Unit = Units.LengthUnit(insunits), Settings = s };
            var words = Words(s);
            var mapping = new Dictionary<string, string>(setup.Mapping ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            var rows = new Dictionary<string, DeviceRow>(StringComparer.OrdinalIgnoreCase);
            var badRows = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in office?.Devices ?? new List<DeviceRow>())
            {
                if (string.IsNullOrWhiteSpace(d.Name)) continue;
                var p = d.Problems();
                if (rows.ContainsKey(d.Name) || badRows.ContainsKey(d.Name)) { badRows[d.Name] = new List<string> { "is in the device table twice" }; rows.Remove(d.Name); continue; }
                if (p.Count > 0) badRows[d.Name] = p; else rows[d.Name] = d;
            }

            // 1. Candidates: name or layer matches a filter word, or the user mapped the name. Duplicate keys once.
            var seen = new HashSet<string>();
            var cands = new List<BlockInstance>();
            var nonCands = new List<BlockInstance>();
            var unresolved = new List<BlockInstance>();
            foreach (var b in blocks.OrderBy(b => string.IsNullOrEmpty(b.ParentHandle) ? 0 : 1))
            {
                if (!seen.Add(b.Key)) continue;
                if (b.UnresolvedXref) { unresolved.Add(b); continue; }
                var name = b.EffectiveName;
                bool mapped = name != null && mapping.ContainsKey(name);
                bool isCand = mapped || Matches(name ?? "", words) || Matches(b.Layer, words) || (name == null && Matches(b.BlockName, words));
                if (isCand) cands.Add(b); else nonCands.Add(b);
            }
            foreach (var g in unresolved.GroupBy(b => b.BlockName ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
                Add(r, "xref not loaded", "Xref " + g.Key + " is not loaded (" + Plural(g.Count(), "reference", "references") + "): blocks inside it cannot be read or counted. Reload it and count again.", null, true, g);

            // 2. Fate of each candidate, top level first so a counted parent hides its children.
            var byNameNoRow = new Dictionary<string, List<BlockInstance>>();
            var byNameBadRow = new Dictionary<string, List<BlockInstance>>();
            var anon = new List<BlockInstance>(); var offFrozen = new List<BlockInstance>(); var xref = new List<BlockInstance>();
            var nestedOff = new List<BlockInstance>(); var minsert = new List<BlockInstance>(); var paper = new List<BlockInstance>();
            var candidateNames = new SortedSet<string>();
            var topFate = new Dictionary<string, string>();   // top-level candidate handle -> "counted", "check" or "excluded"
            foreach (var b in cands)
            {
                var name = b.EffectiveName;
                bool nested = !string.IsNullOrEmpty(b.ParentHandle);
                // Inside a fire alarm block that is counted or listed: the parent is the device; never counted or listed twice.
                if (nested && topFate.TryGetValue(b.ParentHandle, out var pf) && pf != "excluded") { r.Fate[b.Key] = "inside " + pf; continue; }
                string fate = Decide(b, name, nested);
                if (!nested) topFate[b.Handle] = fate;
            }
            string Decide(BlockInstance b, string name, bool nested)
            {
                if (name != null) candidateNames.Add(name);
                if (!string.IsNullOrEmpty(b.Space)) { paper.Add(b); return "check"; }
                if (b.InXref && !s.IncludeXrefs) { xref.Add(b); return "check"; }
                if ((b.LayerOff || b.LayerFrozen) && !s.IncludeOffFrozen) { offFrozen.Add(b); return "check"; }
                if (nested && !s.IncludeNested) { nestedOff.Add(b); return "check"; }
                if (b.IsMInsert) { minsert.Add(b); return "check"; }
                if (name == null) { anon.Add(b); return "check"; }
                if (!mapping.TryGetValue(name, out var rowName) || string.IsNullOrWhiteSpace(rowName))
                { if (!byNameNoRow.TryGetValue(name, out var l)) byNameNoRow[name] = l = new List<BlockInstance>(); l.Add(b); return "check"; }
                if (rowName == DrawingSetup.NotFireAlarm) { r.Excluded.Add(b); r.Fate[b.Key] = "excluded"; return "excluded"; }
                if (!rows.TryGetValue(rowName, out var row))
                { if (!byNameBadRow.TryGetValue(rowName, out var l)) byNameBadRow[rowName] = l = new List<BlockInstance>(); l.Add(b); return "check"; }
                r.Counted.Add(new CountedDevice { Block = b, Row = row });
                r.Fate[b.Key] = "counted";
                return "counted";
            }
            r.CandidateNames = candidateNames.ToList();
            // Not candidates: listed by name unless they sit inside a counted or listed fire alarm block (that block is the device).
            foreach (var b in nonCands)
            {
                if (!string.IsNullOrEmpty(b.ParentHandle) && topFate.TryGetValue(b.ParentHandle, out var pf2) && pf2 != "excluded") { r.Fate[b.Key] = "inside " + pf2; continue; }
                var nm = (b.EffectiveName ?? ("(anonymous) " + (b.BlockName ?? ""))) + (string.IsNullOrEmpty(b.Space) ? "" : " [layout " + b.Space + "]");
                r.NotMatched.TryGetValue(nm, out var k); r.NotMatched[nm] = k + 1;
            }
            if (paper.Count > 0) Add(r, "paper space", Plural(paper.Count, "fire alarm block is", "fire alarm blocks are") + " on a layout (paper space): not counted. Move them to model space or count by hand.", null, true, paper);
            foreach (var kv in byNameNoRow.OrderBy(k => k.Key))
                Add(r, "no device row", Plural(kv.Value.Count, "block", "blocks") + " named " + kv.Key + " have no device row. Pick a row or \"not fire alarm\" on the Devices tab.", null, true, kv.Value);
            foreach (var kv in byNameBadRow.OrderBy(k => k.Key))
            {
                var why = badRows.TryGetValue(kv.Key, out var p) ? string.Join("; ", p) : "is not in the device table";
                Add(r, "device row not usable", Plural(kv.Value.Count, "device", "devices") + " use device row \"" + kv.Key + "\", which " + why + ".", null, true, kv.Value);
            }
            if (anon.Count > 0) Add(r, "anonymous", Plural(anon.Count, "anonymous block has", "anonymous blocks have") + " no block name to match. Count them by hand or redefine them as named blocks.", null, true, anon);
            if (offFrozen.Count > 0) Add(r, "off or frozen layer", Plural(offFrozen.Count, "fire alarm block is", "fire alarm blocks are") + " on layers that are off or frozen (Details: include them).", null, true, offFrozen);
            if (xref.Count > 0) Add(r, "xref", Plural(xref.Count, "fire alarm block is", "fire alarm blocks are") + " inside xrefs (Details: include xrefs).", null, true, xref);
            if (nestedOff.Count > 0) Add(r, "nested", Plural(nestedOff.Count, "fire alarm block is", "fire alarm blocks are") + " nested inside other blocks (Details: include nested blocks).", null, true, nestedOff);
            if (minsert.Count > 0) Add(r, "minsert", Plural(minsert.Count, "MINSERT array is", "MINSERT arrays are") + " not counted (one reference shows many symbols). Explode them or count by hand.", null, true, minsert);

            // 3. Circuit and panel of each counted device. XData (Assign) wins over the attribute.
            var panels = setup.Panels ?? new List<Panel>();
            foreach (var t in s.Problems()) Add(r, "setting", t, null, true, null);
            var noCircuit = new List<BlockInstance>(); var noPanel = new Dictionary<string, List<BlockInstance>>(); var twoPanels = new Dictionary<string, List<BlockInstance>>();
            foreach (var cd in r.Counted.ToList())
            {
                string c = null, from = "";
                if (!string.IsNullOrWhiteSpace(cd.Block.XDataCircuit)) { c = cd.Block.XDataCircuit; from = "assigned"; }
                else if (!string.IsNullOrWhiteSpace(s.CircuitTag)) { var a = cd.Block.Attribute(s.CircuitTag); if (!string.IsNullOrWhiteSpace(a)) { c = a; from = "attribute " + s.CircuitTag.Trim().ToUpperInvariant(); } }
                c = Circuit.Normalize(c);
                if (c.Length == 0) { noCircuit.Add(cd.Block); r.Counted.Remove(cd); continue; }
                var owners = panels.Where(p => p.Owns(c)).ToList();
                if (owners.Count == 0) { if (!noPanel.TryGetValue(c, out var l)) noPanel[c] = l = new List<BlockInstance>(); l.Add(cd.Block); r.Counted.Remove(cd); continue; }
                if (owners.Count > 1) { if (!twoPanels.TryGetValue(c, out var l)) twoPanels[c] = l = new List<BlockInstance>(); l.Add(cd.Block); r.Counted.Remove(cd); continue; }
                cd.Circuit = c; cd.CircuitFrom = from; cd.Panel = owners[0].Name;
            }
            if (noCircuit.Count > 0) Add(r, "no circuit", Plural(noCircuit.Count, "device has", "devices have") + " no circuit" + (string.IsNullOrWhiteSpace(s.CircuitTag) ? " (no circuit attribute chosen and none assigned)" : " (attribute " + s.CircuitTag.Trim().ToUpperInvariant() + " is blank or missing, none assigned)") + ".", null, true, noCircuit);
            foreach (var kv in noPanel.OrderBy(k => k.Key)) Add(r, "circuit without panel", "Circuit " + kv.Key + " (" + Plural(kv.Value.Count, "device", "devices") + ") belongs to no panel. Add it to a panel's circuits on the Circuits tab.", null, true, kv.Value);
            foreach (var kv in twoPanels.OrderBy(k => k.Key)) Add(r, "circuit on two panels", "Circuit " + kv.Key + " (" + Plural(kv.Value.Count, "device", "devices") + ") matches more than one panel's circuits.", null, true, kv.Value);
            foreach (var cd in r.Counted) r.Fate[cd.Block.Key] = "counted";

            // 4. Panel inputs
            var dupPanels = panels.GroupBy(p => (p.Name ?? "").Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 || g.Key.Length == 0).Select(g => g.Key).ToList();
            foreach (var n in dupPanels) Add(r, "panel name", n.Length == 0 ? "A panel has no name." : "Panel name " + n + " is used twice.", null, true, null);
            foreach (var p in panels)
            {
                if (p.StandbyMa == null || p.AlarmMa == null) Add(r, "panel current", "Panel " + p.Name + " has no standby or alarm current.", p.Name, false, null);
                else if (Ranges.Check(Field.PanelStandbyMa, p.StandbyMa) != null || Ranges.Check(Field.PanelAlarmMa, p.AlarmMa) != null)
                    Add(r, "panel current", "Panel " + p.Name + " current is out of range: " + string.Join("; ", new[] { ("standby current ", Ranges.Check(Field.PanelStandbyMa, p.StandbyMa)), ("alarm current ", Ranges.Check(Field.PanelAlarmMa, p.AlarmMa)) }.Where(x => x.Item2 != null).Select(x => x.Item1 + x.Item2)) + ".", p.Name, false, null);
                else if (!(p.CurrentCitation?.IsComplete ?? false)) Add(r, "panel citation", "Panel " + p.Name + " has no full citation for its currents.", p.Name, false, null);
                if (p.MaxChargerAh == null) Add(r, "charger limit", "Panel " + p.Name + " has no cited maximum charger Ah, so no battery size can be proven.", p.Name, false, null);
                else if (Ranges.Ah(p.MaxChargerAh) != null) Add(r, "charger limit", "Panel " + p.Name + " charger limit " + Ranges.Ah(p.MaxChargerAh) + ".", p.Name, false, null);
                if (p.NacRatingA != null && Ranges.Amps(p.NacRatingA) != null) Add(r, "NAC rating", "Panel " + p.Name + " NAC rating " + Ranges.Amps(p.NacRatingA) + ".", p.Name, false, null);
                if (p.NacStartVolts != null && Ranges.StartVolts(p.NacStartVolts) != null) Add(r, "NAC voltage", "Panel " + p.Name + " NAC start voltage " + Ranges.StartVolts(p.NacStartVolts) + ".", p.Name, false, null);
                foreach (var ol in p.OtherLoads ?? new List<OtherLoad>())
                {
                    var pr0 = ol.Problems();
                    if (pr0.Count > 0) Add(r, "other load", "Panel " + p.Name + " other load \"" + ol.Name + "\" " + string.Join("; ", pr0) + " (not in the battery total).", p.Name, false, null);
                }
            }

            // 5. Device rows used: minimum voltage on NAC appliances
            // QA m1: the Check belongs to each panel that has such appliances, so that panel cannot show PASS beside it.
            foreach (var g in r.Counted.Where(c => c.Row.Type == DeviceType.NacAppliance && c.Row.MinVolts == null).GroupBy(c => new { c.Row.Name, c.Panel }))
                Add(r, "no minimum voltage", "Device row " + g.Key.Name + " has no minimum listed voltage (" + Plural(g.Count(), "appliance", "appliances") + " on panel " + g.Key.Panel + ", their NACs are not proven).", g.Key.Panel, false, null);

            // 6. Battery per panel
            double margin = s.MarginPct / 100.0;
            var allBatteries = office?.BatteriesAh ?? new List<double>();
            var batteries = allBatteries.Where(x => Ranges.Check(Field.BatteryAh, x) == null).OrderBy(x => x).ToList();
            // QA r2 m3 / r3 m2: a dropped battery size is named, never silent; the list is office-wide, so every panel.
            foreach (var x in allBatteries.Where(x => Ranges.Check(Field.BatteryAh, x) != null))
                Add(r, "battery size", "Battery size " + Ranges.Check(Field.BatteryAh, x) + ". It is left out of the office battery list.", null, true, null);
            foreach (var p in panels)
            {
                var pr = new PanelResult { Panel = p };
                var mine = r.Counted.Where(c => string.Equals(c.Panel, p.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var g in mine.GroupBy(c => c.Row.Name).OrderBy(g => g.First().Row.Type).ThenBy(g => g.Key))
                {
                    var row = g.First().Row;
                    pr.Lines.Add(new BatteryLine { RowName = row.Name, Type = row.Type, Qty = g.Count(), StandbyMaEach = row.StandbyMa.Value, AlarmMaEach = row.AlarmMa.Value, Keys = g.Select(c => c.Block.Key).ToList() });
                }
                foreach (var ol in (p.OtherLoads ?? new List<OtherLoad>()).Where(o => o.Problems().Count == 0))
                    pr.Lines.Add(new BatteryLine { RowName = ol.Name.Trim() + " (" + ol.Citation + ")", Type = DeviceType.PanelLoad, Qty = ol.Qty, StandbyMaEach = ol.StandbyMa.Value, AlarmMaEach = ol.AlarmMa.Value, IsOtherLoad = true });
                pr.StandbyA = (p.StandbyMa ?? 0) / 1000.0 + pr.Lines.Sum(l => l.StandbyA);
                pr.AlarmA = (p.AlarmMa ?? 0) / 1000.0 + pr.Lines.Sum(l => l.AlarmA);
                pr.StandbyAh = pr.StandbyA * s.StandbyHours;
                pr.AlarmAh = pr.AlarmA * s.AlarmHours;
                pr.RequiredAh = (pr.StandbyAh + pr.AlarmAh) * (1 + margin);
                bool reqKnown = pr.RequiredAh >= 0 && !double.IsInfinity(pr.RequiredAh);   // NaN fails >= too
                var pick = reqKnown ? batteries.Where(x => x >= pr.RequiredAh - 1e-9).Cast<double?>().FirstOrDefault() : null;
                pr.BatteryAh = pick;
                var why = new List<string>();
                if (batteries.Count == 0) why.Add(allBatteries.Count == 0 ? "no battery sizes in the office list" : "no usable battery sizes in the office list (see Checks)");
                else if (pick == null) why.Add(!reqKnown ? "battery not known (see Checks)" : "no battery in the list is " + Fmt.N(pr.RequiredAh, 2) + " Ah or more");
                if (pick != null && p.MaxChargerAh != null && pick > p.MaxChargerAh + 1e-9) why.Add(Fmt.N(pick.Value, 0) + " Ah is above the charger limit of " + Fmt.N(p.MaxChargerAh.Value, 0) + " Ah");
                bool panelChecks = r.Checks.Any(c => c.AllPanels || string.Equals(c.Panel, p.Name, StringComparison.OrdinalIgnoreCase));
                if (why.Count > 0) { pr.Status = Status.Check; pr.Why = string.Join("; ", why); }
                else if (panelChecks) { pr.Status = Status.Incomplete; pr.Why = "incomplete: see Checks"; }
                else pr.Status = Status.Pass;
                if (why.Count > 0 && panelChecks) pr.Why += "; incomplete: see Checks";
                r.Panels.Add(pr);
            }

            // 7. Voltage drop per NAC (lumped: all load at the end of the line)
            var unit = r.Unit;
            var noStart = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in r.Counted.Where(c => c.Row.Type == DeviceType.NacAppliance).GroupBy(c => c.Circuit).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var p = panels.First(x => string.Equals(x.Name, g.First().Panel, StringComparison.OrdinalIgnoreCase));
                var inp = (setup.Nacs ?? new List<NacInput>()).FirstOrDefault(n => Circuit.Normalize(n.Circuit) == g.Key) ?? new NacInput { Circuit = g.Key };
                var n = new NacResult { Circuit = g.Key, Panel = p.Name, Devices = g.Count(), Keys = g.Select(c => c.Block.Key).ToList() };
                n.AlarmA = g.Sum(c => c.Row.AlarmMa.Value) / 1000.0;
                n.RatingA = p.NacRatingA; n.StartV = p.NacStartVolts;
                n.MinV = g.Any(c => c.Row.MinVolts == null) ? (double?)null : g.Max(c => c.Row.MinVolts.Value);
                n.Wire = string.IsNullOrWhiteSpace(inp.Wire) ? s.DefaultWire : inp.Wire.Trim();
                n.AllowancePct = inp.AllowancePct ?? s.DefaultAllowancePct;
                n.Length = inp.Length;
                var w = WireTable.Find(n.Wire);
                var why = new List<string>();
                if (n.RatingA == null) why.Add("panel has no NAC rating");
                else if (n.AlarmA > n.RatingA.Value + 1e-9) why.Add("load " + Fmt.N(n.AlarmA, 3) + " A is over the NAC rating " + Fmt.N(n.RatingA.Value, 2) + " A");
                if (n.StartV == null) why.Add("panel has no cited NAC voltage at end of battery discharge (HCAI PIN 63 uses 20.4 V as an example; type yours)");
                else if (!(p.VoltsCitation?.IsComplete ?? false)) why.Add("panel NAC voltage has no full citation");
                if (n.MinV == null) why.Add("an appliance row has no minimum listed voltage");
                var lenField = Ranges.LengthField(unit);
                if (n.Length == null || n.Length <= 0) why.Add("no length");
                else if (Ranges.Check(lenField, n.Length) != null) why.Add("length " + Ranges.Check(lenField, n.Length));
                // QA r3 M2: a picked route is read again at every count; gone or changed = Check with old and new length.
                var route = inp.Route; double? live = null; bool routeBad = false;
                if (route.Length > 0)
                {
                    if (routes == null || !routes.TryGetValue(route, out live) || live == null)
                    { routeBad = true; why.Add("the picked route (handle " + route + ") is erased or no longer a line" + (n.Length != null ? "; its length was " + Fmt.N(n.Length.Value, 2) + " " + unit : "") + ": pick the route again or type the length"); }
                    else if (n.Length == null || Math.Abs(live.Value - n.Length.Value) > RouteTolerance)
                    { routeBad = true; why.Add("the picked route is now " + Fmt.N(live.Value, 2) + " " + unit + " long, was " + Fmt.N(n.Length ?? 0, 2) + " " + unit + " when picked: pick it again to use the new length"); }
                }
                var allowErr = Ranges.Check(Field.AllowancePct, n.AllowancePct);
                if (allowErr != null) why.Add("allowance " + allowErr);
                if (n.StartV != null && Ranges.StartVolts(n.StartV) != null) why.Add("panel NAC start voltage " + Ranges.StartVolts(n.StartV));
                if (n.RatingA != null && Ranges.Amps(n.RatingA) != null) why.Add("panel NAC rating " + Ranges.Amps(n.RatingA));
                bool minAboveStart = n.StartV != null && n.MinV != null && n.MinV.Value >= n.StartV.Value - 1e-9;
                // QA r3 m6: each voltage can be inside its own bound and still give an impossible allowed drop (30 V - 8 V).
                bool dropTooBig = n.StartV != null && n.MinV != null && !minAboveStart && n.StartV.Value - n.MinV.Value > Ranges.MaxAllowedDropV + 1e-9;
                if (dropTooBig) why.Add("start " + Fmt.N(n.StartV.Value, 2) + " V minus minimum " + Fmt.N(n.MinV.Value, 2) + " V allows a " + Fmt.N(n.StartV.Value - n.MinV.Value, 2) + " V drop; a real 24 V NAC allows at most " + Fmt.N(Ranges.MaxAllowedDropV, 0) + " V: check both values");
                bool rangeErr = routeBad || dropTooBig || allowErr != null || (n.Length != null && !(n.Length <= 0) && Ranges.Check(lenField, n.Length) != null) || minAboveStart
                    || (n.StartV != null && Ranges.StartVolts(n.StartV) != null) || (n.RatingA != null && Ranges.Amps(n.RatingA) != null);
                if (minAboveStart) why.Add("minimum voltage " + Fmt.N(n.MinV.Value, 2) + " V is not below the start voltage " + Fmt.N(n.StartV.Value, 2) + " V");
                if (w == null) why.Add("wire " + n.Wire + " is not in the wire table");
                if (w != null) n.PerThousand = WireTable.PerThousand(w, unit);
                if (n.Length > 0 && w != null && allowErr == null)
                {
                    n.LengthWithAllowance = n.Length.Value * (1 + n.AllowancePct / 100.0);
                    n.DropV = Drop(n.AlarmA, n.LengthWithAllowance.Value, n.PerThousand.Value);
                    if (n.StartV != null) n.EndV = n.StartV.Value - n.DropV.Value;
                }
                if (n.StartV != null && n.MinV != null)
                {
                    n.AllowedDropV = (n.StartV.Value - n.MinV.Value) * (1 - s.SparePct / 100.0);
                    if (w != null && n.AlarmA > 0 && n.AllowedDropV > 0)
                        n.PassLength = n.AllowedDropV.Value / (n.AlarmA * 2 * n.PerThousand.Value / 1000.0) / (1 + n.AllowancePct / 100.0);
                    if (n.DropV == null) { }
                    else if (n.DropV.Value > (n.AllowedDropV ?? 0) + 1e-9)
                        why.Add("end of line " + Fmt.N(n.EndV ?? 0, 2) + " V; allowed drop " + Fmt.N(Math.Max(0, n.AllowedDropV.Value), 2) + " V, short by " + Fmt.N(n.DropV.Value - n.AllowedDropV.Value, 2) + " V" +
                                (n.PassLength != null ? "; passes up to " + Fmt.N(n.PassLength.Value, 0) + " " + unit : ""));
                }
                bool panelChecks = r.Checks.Any(c => c.AllPanels || string.Equals(c.Panel, p.Name, StringComparison.OrdinalIgnoreCase));
                if (why.Count > 0) { n.Status = Status.Check; n.Why = string.Join("; ", why); }
                else if (panelChecks) { n.Status = Status.Incomplete; n.Why = "incomplete: see Checks"; }
                else n.Status = Status.Pass;
                r.Nacs.Add(n);
                if (rangeErr) Add(r, "NAC input", "NAC " + n.Circuit + " has an input out of range: " + n.Why + ".", p.Name, false, null);
                if (n.Length == null || n.Length <= 0) Add(r, "no length", "NAC " + n.Circuit + " has no length.", p.Name, false, null);
                if (n.StartV == null && noStart.Add(p.Name)) Add(r, "no start voltage", "Panel " + p.Name + " has no NAC voltage at end of battery discharge (from its data sheet), so its NACs are not proven.", p.Name, false, null);
            }
            // Second pass: a NAC check added after an earlier NAC was decided still makes that earlier NAC incomplete.
            foreach (var n in r.Nacs.Where(x => x.Status == Status.Pass))
                if (r.Checks.Any(c => c.AllPanels || string.Equals(c.Panel, n.Panel, StringComparison.OrdinalIgnoreCase))) { n.Status = Status.Incomplete; n.Why = "incomplete: see Checks"; }
            foreach (var pr in r.Panels)
            {
                var mine = r.Nacs.Where(x => string.Equals(x.Panel, pr.Panel.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                pr.NacPass = mine.Count(x => x.Status == Status.Pass); pr.NacCheck = mine.Count(x => x.Status == Status.Check); pr.NacIncomplete = mine.Count(x => x.Status == Status.Incomplete);
                // NAC checks added above belong to this panel: a panel PASS must not stand beside them
                if (pr.Status == Status.Pass && r.Checks.Any(c => string.Equals(c.Panel, pr.Panel.Name, StringComparison.OrdinalIgnoreCase))) { pr.Status = Status.Incomplete; pr.Why = "incomplete: see Checks"; }
            }
            if (panels.Count == 0 && cands.Count > 0) Add(r, "no panel", "No panel yet. Add one on the Circuits tab.", null, true, null);
            return r;
        }

        /// <summary>Hash of everything a result depends on: every block read (key, names, layer, flags, attributes, circuit,
        /// space), every picked route length, the drawing setup and the office tables, and the unit. Any change gives a new value (QA M2).</summary>
        public static string Fingerprint(IList<BlockInstance> blocks, DrawingSetup setup, OfficeTables office, int insunits, IDictionary<string, double?> routes = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(insunits).Append('\n');
            // QA r3 M2: every picked route's length as read now, so a route edit makes placed tables STALE.
            if (routes != null)
                foreach (var kv in routes.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.Append("route ").Append(kv.Key).Append('=').Append(kv.Value == null ? "gone" : kv.Value.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            foreach (var b in blocks.OrderBy(b => b.Key, StringComparer.Ordinal))
            {
                sb.Append(b.Key).Append('|').Append(b.BlockName).Append('|').Append(b.DynamicName).Append('|').Append(b.Layer).Append('|')
                  .Append(b.LayerOff).Append(b.LayerFrozen).Append(b.InXref).Append(b.IsMInsert).Append(b.UnresolvedXref).Append('|').Append(b.Space).Append('|')
                  .Append(b.XDataCircuit).Append('|');
                foreach (var a in b.Attributes) sb.Append(a.Key).Append('=').Append(a.Value).Append(';');
                sb.Append('\n');
            }
            sb.Append(JsonFile.Write(setup ?? new DrawingSetup())).Append('\n').Append(JsonFile.Write(office ?? new OfficeTables()));
            using (var h = System.Security.Cryptography.SHA256.Create())
                return string.Concat(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).Take(12).Select(x => x.ToString("x2")));
        }

        /// <summary>Lumped drop: drop = I x 2 x L x (R per 1000 / 1000). Round trip = 2 x L.</summary>
        public static double Drop(double amps, double length, double perThousand) => amps * 2 * length * perThousand / 1000.0;

        public static string Word(Status s) => s == Status.Pass ? "PASS" : s == Status.Check ? "CHECK" : "INCOMPLETE";
    }
}
