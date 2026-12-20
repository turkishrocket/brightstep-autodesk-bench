using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace FireAlarmCalcs.Core
{
    /// <summary>Rows for the AutoCAD tables and the Excel sheets. Every number traces to counted blocks and cited rows.</summary>
    public static class Report
    {
        static string T(DeviceType t) => t == DeviceType.SlcDevice ? "SLC device" : t == DeviceType.NacAppliance ? "NAC appliance" : t == DeviceType.PanelLoad ? "Panel/power supply load" : "Other";
        public static string TypeWord(DeviceType t) => T(t);

        /// <summary>Hero line per panel: "FACP-1: 4.03 Ah required, 7 Ah battery PASS; NACs 2 PASS, 1 CHECK".</summary>
        public static string Hero(PanelResult p) =>
            p.Panel.Name + ": " + (p.RequiredAh >= 0 && !double.IsInfinity(p.RequiredAh) ? Fmt.N(p.RequiredAh, 2) + " Ah required" : "Ah required not known (an input is out of range: see Checks)") + (p.BatteryAh != null ? ", " + Fmt.N(p.BatteryAh.Value, 0) + " Ah battery" : "") + " " + Calc.Word(p.Status) +
            "; NACs " + p.NacPass + " PASS, " + p.NacCheck + " CHECK" + (p.NacIncomplete > 0 ? ", " + p.NacIncomplete + " INCOMPLETE" : "");

        /// <summary>Second line of every table and sheet: project, designer, count stamp, edition and margin (buyer item 1, 3; QA M2).</summary>
        public static string Stamp(Result r) =>
            "Project: " + Blank(r.Settings?.Project) + " | Designer: " + Blank(r.Settings?.Designer) + " | Counted " + r.CountedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ", " + Plural(r.Counted.Count, "device", "devices") +
            (r.NotCountedDevices > 0 ? " (" + r.NotCountedDevices + " not counted: see Checks)" : "") + " | " + (r.Settings ?? new CalcSettings()).CodeLine;
        static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? "-" : s.Trim();
        static string Plural(int n, string one, string many) => n + " " + (n == 1 ? one : many);

        public const string StaleTitle = "STALE: the drawing changed after this table was made. Every row is CHECK: place tables again.";
        /// <summary>One cell of a placed table found out of date: any status word becomes CHECK (QA M2, every row CHECK).</summary>
        public static string StaleCell(string cell)
        {
            var t = (cell ?? "").Trim();
            return t == "PASS" || t == "INCOMPLETE" ? "CHECK" : cell ?? "";
        }
        /// <summary>A placed table grid made stale: title replaced, every status cell CHECK.</summary>
        public static List<string[]> Stale(IList<string[]> rows)
        {
            var o = rows.Select(r => r.Select(StaleCell).ToArray()).ToList();
            if (o.Count > 0) o[0] = new[] { StaleTitle + " (was: " + (rows[0].FirstOrDefault() ?? "") + ")" };
            return o;
        }

        public static List<string[]> Battery(Result r, PanelResult p)
        {
            var s = r.Settings;
            var rows = new List<string[]>
            {
                new[] { "BATTERY CALCULATION " + p.Panel.Name + " (" + s.Label + ")" + (p.Status == Status.Pass ? "" : " " + Calc.Word(p.Status)) },
                new[] { Stamp(r) },
                new[] { "Item", "Type", "Qty", "Standby mA each", "Alarm mA each", "Standby A", "Alarm A" },
                new[] { "Panel " + p.Panel.Name, "Panel", "1", Fmt.N(p.Panel.StandbyMa, 2), Fmt.N(p.Panel.AlarmMa, 2), Fmt.N((p.Panel.StandbyMa ?? 0) / 1000.0, 4), Fmt.N((p.Panel.AlarmMa ?? 0) / 1000.0, 4) },
            };
            foreach (var l in p.Lines) rows.Add(new[] { l.RowName, l.IsOtherLoad ? "Other load (typed)" : T(l.Type), l.Qty.ToString(), Fmt.N(l.StandbyMaEach, 2), Fmt.N(l.AlarmMaEach, 2), Fmt.N(l.StandbyA, 4), Fmt.N(l.AlarmA, 4) });
            rows.Add(new[] { "Total current", "", "", "", "", Fmt.N(p.StandbyA, 4), Fmt.N(p.AlarmA, 4) });
            rows.Add(new[] { "Standby " + Fmt.N(p.StandbyA, 4) + " A x " + Fmt.N(s.StandbyHours, 0) + " h", "", "", "", "", Fmt.N(p.StandbyAh, 3) + " Ah", "" });
            rows.Add(new[] { "Alarm " + Fmt.N(p.AlarmA, 4) + " A x " + Fmt.N(s.AlarmHours * 60, 0) + " min", "", "", "", "", "", Fmt.N(p.AlarmAh, 3) + " Ah" });
            rows.Add(new[] { "Required with +" + Fmt.N(s.MarginPct, 0) + "% margin", "", "", "", "", Fmt.N(p.RequiredAh, 2) + " Ah", "" });
            rows.Add(new[] { "Battery", p.BatteryAh != null ? Fmt.N(p.BatteryAh.Value, 0) + " Ah" : "none in list", "Charger max " + (p.Panel.MaxChargerAh != null ? Fmt.N(p.Panel.MaxChargerAh.Value, 0) + " Ah" : "not cited"), Calc.Word(p.Status), p.Why, "", "" });
            return rows;
        }

        public static List<string[]> VoltageDrop(Result r)
        {
            var u = r.Unit;
            var rows = new List<string[]>
            {
                new[] { "NAC VOLTAGE DROP (lumped: all load at the end of the line)" },
                new[] { Stamp(r) },
                new[] { "NAC", "Panel", "Devices", "Alarm A", "NAC rating A", "Length " + u, "Allowance %", "Wire (NEC Ch. 9 Table 8, 75 C)", WireTable.PerThousandLabel(u), "Drop V", "Start V", "End of line V", "Minimum V", "Status", "Why" },
            };
            foreach (var n in r.Nacs)
                rows.Add(new[] { n.Circuit, n.Panel, n.Devices.ToString(), Fmt.N(n.AlarmA, 3), Fmt.N(n.RatingA, 2), Fmt.N(n.Length, 0), Fmt.N(n.AllowancePct, 0), n.Wire, Fmt.N(n.PerThousand, 2),
                    Fmt.N(n.DropV, 2), Fmt.N(n.StartV, 2), Fmt.N(n.EndV, 2), Fmt.N(n.MinV, 2), Calc.Word(n.Status), n.Why });
            if (r.Settings.SparePct > 0) rows.Add(new[] { "Spare " + Fmt.N(r.Settings.SparePct, 0) + "% taken off the allowed drop (start V - minimum V)." });
            return rows;
        }

        /// <summary>Device legend with the citation of every row used (so a reviewer can check each current).</summary>
        public static List<string[]> Legend(Result r)
        {
            var rows = new List<string[]> { new[] { "DEVICE LEGEND" }, new[] { Stamp(r) }, new[] { "Device row", "Type", "Qty", "Standby mA", "Alarm mA", "Min V", "Setting", "Source (data sheet)" } };
            foreach (var g in r.Counted.GroupBy(c => c.Row.Name).OrderBy(g => g.Key))
            {
                var d = g.First().Row;
                rows.Add(new[] { d.Name, T(d.Type), g.Count().ToString(), Fmt.N(d.StandbyMa, 2), Fmt.N(d.AlarmMa, 2), Fmt.N(d.MinVolts, 1), d.Setting ?? "", d.Citation.ToString() });
            }
            foreach (var p in r.Panels)
                rows.Add(new[] { "Panel " + p.Panel.Name, "Panel", "1", Fmt.N(p.Panel.StandbyMa, 2), Fmt.N(p.Panel.AlarmMa, 2), "", "NAC start " + Fmt.N(p.Panel.NacStartVolts, 2) + " V", p.Panel.CurrentCitation?.ToString() + "; NAC V: " + p.Panel.VoltsCitation?.ToString() });
            return rows;
        }

        public static List<string[]> Devices(Result r)
        {
            var rows = new List<string[]> { new[] { "Handle", "Block", "Layer", "Device row", "Circuit", "Circuit from", "Panel" } };
            foreach (var c in r.Counted.OrderBy(c => c.Panel).ThenBy(c => c.Circuit).ThenBy(c => c.Block.Key))
                rows.Add(new[] { c.Block.Key, c.Block.EffectiveName, c.Block.Layer, c.Row.Name, c.Circuit, c.CircuitFrom, c.Panel });
            return rows;
        }

        public static List<string[]> Checks(Result r)
        {
            var rows = new List<string[]> { new[] { "Check", "Devices", "Panel", "Handles" } };
            foreach (var c in r.Checks) rows.Add(new[] { c.Text, c.Devices > 0 ? c.Devices.ToString() : "", c.AllPanels ? "all" : c.Panel ?? "", string.Join(" ", c.Keys.Take(200)) + (c.Keys.Count > 200 ? " ..." : "") });
            if (r.NotMatched.Count > 0)
            {
                rows.Add(new[] { "Other blocks not matched by the filter words (not counted, listed so nothing is silent): " + r.NotMatched.Count + " names, " + r.NotMatchedTotal + " blocks" });
                foreach (var kv in r.NotMatched) rows.Add(new[] { "  " + kv.Key, kv.Value.ToString(), "", "" });
            }
            rows.Add(new[] { Stamp(r) });
            if (r.Excluded.Count > 0) rows.Add(new[] { r.Excluded.Count + " blocks marked \"not fire alarm\" by you (not counted): " + string.Join(", ", r.Excluded.Select(b => b.EffectiveName ?? b.BlockName).Distinct().OrderBy(x => x)), r.Excluded.Count.ToString(), "", "" });
            return rows;
        }

        public static List<string[]> Settings(Result r, string drawing, DateTime when, OfficeTables office, IEnumerable<Panel> panels)
        {
            var s = r.Settings;
            var rows = new List<string[]>
            {
                new[] { "Setting", "Value" },
                new[] { "Drawing", drawing }, new[] { "Date", when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) }, new[] { "Product", Product.Name },
                new[] { "Project", Blank(s.Project) }, new[] { "Designer", Blank(s.Designer) }, new[] { "Counted", r.CountedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ", " + Plural(r.Counted.Count, "device", "devices") },
                new[] { "Code edition", s.CodeLine, Editions.NotCovered },
                new[] { "Standby hours", Fmt.N(s.StandbyHours, 0) }, new[] { "Alarm minutes", Fmt.N(s.AlarmHours * 60, 0) + (s.VoiceEvac ? " (voice evacuation system checked)" : "") },
                new[] { "Margin", "+" + Fmt.N(s.MarginPct, 0) + "%", s.MarginSource }, new[] { "Hours source", s.HoursSource }, new[] { "Spare % on allowed drop", Fmt.N(s.SparePct, 0) },
                new[] { "Length unit", r.Unit }, new[] { "Default wire", s.DefaultWire }, new[] { "Default allowance %", Fmt.N(s.DefaultAllowancePct, 0) },
                new[] { "Circuit attribute", string.IsNullOrWhiteSpace(s.CircuitTag) ? "(none: Assign only)" : s.CircuitTag + " (assigned circuits win over the attribute)" },
                new[] { "Filter words", s.FilterWords }, new[] { "Nested blocks", s.IncludeNested ? "included" : "listed in Checks" },
                new[] { "Off/frozen layers", s.IncludeOffFrozen ? "included" : "listed in Checks" }, new[] { "Xrefs", s.IncludeXrefs ? "included" : "listed in Checks" },
                new[] { "Method", "Voltage drop lumped (all load at the end of the line): drop = I x 2 x L x R/1000. Battery Ah = (standby A x hours + alarm A x alarm hours) x (1 + margin)." },
                new[] { "Note", Product.Responsibility },
                new[] { "" }, new[] { "Wire", "ohm/1000 ft", "ohm/km", "Source" },
            };
            foreach (var w in WireTable.Default) rows.Add(new[] { w.Key, Fmt.N(w.OhmsPerKft, 2), Fmt.N(w.OhmsPerKm, 2), "NEC Chapter 9 Table 8, uncoated copper, 75 C (see DATA-SOURCES)" });
            rows.Add(new[] { "" }); rows.Add(new[] { "Device row", "Type", "Standby mA", "Alarm mA", "Min V", "Setting", "Citation" });
            foreach (var d in office?.Devices ?? new List<DeviceRow>()) rows.Add(new[] { d.Name, T(d.Type), Fmt.N(d.StandbyMa, 2), Fmt.N(d.AlarmMa, 2), Fmt.N(d.MinVolts, 1), d.Setting ?? "", d.Citation?.ToString() ?? "" });
            rows.Add(new[] { "" }); rows.Add(new[] { "Panel", "Standby mA", "Alarm mA", "NAC rating A", "NAC start V", "Charger max Ah", "Circuits", "Current citation", "Voltage citation" });
            foreach (var p in panels ?? Enumerable.Empty<Panel>()) foreach (var ol in p.OtherLoads ?? new List<OtherLoad>()) rows.Add(new[] { "Other load on " + p.Name + ": " + ol.Name, "x" + ol.Qty, Fmt.N(ol.StandbyMa, 2), Fmt.N(ol.AlarmMa, 2), ol.Citation?.ToString() ?? "" });
            foreach (var p in panels ?? Enumerable.Empty<Panel>()) rows.Add(new[] { p.Name, Fmt.N(p.StandbyMa, 2), Fmt.N(p.AlarmMa, 2), Fmt.N(p.NacRatingA, 2), Fmt.N(p.NacStartVolts, 2), Fmt.N(p.MaxChargerAh, 0), p.Circuits, p.CurrentCitation?.ToString(), p.VoltsCitation?.ToString() });
            rows.Add(new[] { "" }); rows.Add(new[] { "Battery sizes Ah", string.Join(", ", (office?.BatteriesAh ?? new List<double>()).Select(b => Fmt.N(b, 1))) });
            return rows;
        }

        /// <summary>The workbook: Battery (all panels), Voltage Drop, Devices, Checks, Settings.</summary>
        public static void Workbook(Stream output, Result r, string drawing, DateTime when, OfficeTables office, IEnumerable<Panel> panels)
        {
            var battery = new List<string[]>();
            foreach (var p in r.Panels) { battery.AddRange(Battery(r, p)); battery.Add(new[] { "" }); }
            if (r.Panels.Count == 0) battery.Add(new[] { "No panel yet." });
            Xlsx.Write(output, new List<(string, IList<string[]>)>
            {
                ("Battery", battery), ("Voltage Drop", VoltageDrop(r)), ("Devices", Devices(r)), ("Checks", Checks(r)), ("Settings", Settings(r, drawing, when, office, panels)),
            });
        }
    }

    /// <summary>Minimal multi-sheet .xlsx writer: inline strings, numbers as numbers. Built on the one-line-diagram /
    /// plant-schedule Xlsx.cs (and title-blocks RegisterXlsx) part layout, extended to several sheets.</summary>
    public static class Xlsx
    {
        const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        public static string Col(int i) { var s = ""; i++; while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; } return s; }

        public static void Write(Stream output, IList<(string name, IList<string[]> rows)> sheets)
        {
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                void Part(string name, string xml) { using (var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false))) w.Write(xml); }
                var ct = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
                var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
                var wb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"" + Ns + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
                for (int i = 0; i < sheets.Count; i++)
                {
                    ct.Append("<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                    rels.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
                    wb.Append("<sheet name=\"" + Esc(sheets[i].name) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
                }
                rels.Append("<Relationship Id=\"rId" + (sheets.Count + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                Part("[Content_Types].xml", ct + "</Types>");
                Part("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                Part("xl/_rels/workbook.xml.rels", rels.ToString());
                Part("xl/workbook.xml", wb + "</sheets></workbook>");
                Part("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"" + Ns + "\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf fontId=\"0\"/><xf fontId=\"1\" applyFont=\"1\"/></cellXfs></styleSheet>");
                for (int i = 0; i < sheets.Count; i++)
                {
                    var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"" + Ns + "\"><sheetData>");
                    var rows = sheets[i].rows;
                    for (int r = 0; r < rows.Count; r++)
                    {
                        sb.Append("<row r=\"").Append(r + 1).Append("\">");
                        for (int c = 0; c < rows[r].Length; c++)
                        {
                            var v = rows[r][c] ?? ""; if (v == "") continue;
                            var st = r == 0 ? " s=\"1\"" : "";
                            if (PlainNumber.IsMatch(v) && !(v.Length > 1 && v[0] == '0' && v[1] != '.') && Fmt.TryNum(v, out var num))
                                sb.Append("<c r=\"").Append(Col(c)).Append(r + 1).Append('"').Append(st).Append("><v>").Append(num.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append("</v></c>");
                            else
                                sb.Append("<c r=\"").Append(Col(c)).Append(r + 1).Append('"').Append(st).Append(" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(Esc(v)).Append("</t></is></c>");
                        }
                        sb.Append("</row>");
                    }
                    Part("xl/worksheets/sheet" + (i + 1) + ".xml", sb + "</sheetData></worksheet>");
                }
            }
        }

        /// <summary>Only plain decimals become numbers: a handle such as 1E5 or a circuit such as 1-2 stays text.</summary>
        static readonly System.Text.RegularExpressions.Regex PlainNumber = new System.Text.RegularExpressions.Regex(@"^-?[0-9]+(\.[0-9]+)?$");

        static string Esc(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s ?? "")
            {
                if (ch == '&') sb.Append("&amp;"); else if (ch == '<') sb.Append("&lt;"); else if (ch == '>') sb.Append("&gt;"); else if (ch == '"') sb.Append("&quot;");
                else if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue; else sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
