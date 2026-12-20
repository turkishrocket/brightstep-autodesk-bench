using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FireAlarmCalcs.Core;
using Xunit;

namespace FireAlarmCalcs.Core.Tests
{
    /// <summary>Test fixtures. Every current here is FAKE, for arithmetic only, never shipped.</summary>
    static class F
    {
        public static Citation Cite => new Citation { Maker = "FAKE test maker", Model = "T-1", DataSheet = "FAKE-DS", Revision = "2026-01", Page = "2" };
        public static DeviceRow Row(string name, DeviceType t, double sb, double al, double? minV = null) =>
            new DeviceRow { Name = name, Type = t, StandbyMa = sb, AlarmMa = al, MinVolts = minV, Citation = Cite };
        public static Panel Panel(string name, string circuits, double sb = 120, double al = 300, double? startV = 20.4, double? charger = 18, double rating = 3) =>
            new Panel { Name = name, StandbyMa = sb, AlarmMa = al, CurrentCitation = Cite, NacRatingA = rating, NacStartVolts = startV, VoltsCitation = Cite, MaxChargerAh = charger, Circuits = circuits };
        static int _h = 0x100;
        public static BlockInstance B(string name, string circuit = null, string layer = "FA-DEVICES", string tag = "CIRCUIT")
        {
            var b = new BlockInstance { Handle = (_h++).ToString("X"), BlockName = name, Layer = layer };
            if (circuit != null) b.Attributes.Add(new KeyValuePair<string, string>(tag, circuit));
            return b;
        }
        public static IEnumerable<BlockInstance> Many(int n, string name, string circuit) => Enumerable.Range(0, n).Select(_ => B(name, circuit)).ToList();
    }

    public class BatteryTests
    {
        // SPEC test plan, by hand:
        // standby = panel 120 mA + 40 x 0.3 mA + 20 x 0 mA = 132 mA = 0.132 A;  0.132 A x 24 h = 3.168 Ah
        // alarm   = panel 300 mA + 40 x 0.3 mA + 20 x 100 mA = 2312 mA = 2.312 A;  2.312 A x 5/60 h = 0.192667 Ah
        // sum 3.360667 Ah x 1.20 = 4.0328 Ah -> smallest battery >= 4.0328 in [7, 12, 18] = 7 Ah
        static (List<BlockInstance>, DrawingSetup, OfficeTables) Spec()
        {
            var blocks = new List<BlockInstance>();
            blocks.AddRange(F.Many(40, "FA-SMOKE", "L1"));
            blocks.AddRange(F.Many(10, "FA-HS", "N1-1"));
            blocks.AddRange(F.Many(10, "FA-HS", "N1-2"));
            var setup = new DrawingSetup { Panels = { F.Panel("FACP-1", "L1, N1-*") } };
            setup.Settings.CircuitTag = "CIRCUIT";
            setup.Mapping["FA-SMOKE"] = "Smoke"; setup.Mapping["FA-HS"] = "HornStrobe";
            setup.Nac("N1-1").Length = 100; setup.Nac("N1-2").Length = 100;
            var office = new OfficeTables { Devices = { F.Row("Smoke", DeviceType.SlcDevice, 0.3, 0.3), F.Row("HornStrobe", DeviceType.NacAppliance, 0, 100, 16) }, BatteriesAh = { 7, 12, 18 } };
            return (blocks, setup, office);
        }

        [Fact]
        public void SpecExampleByHand()
        {
            var (b, s, o) = Spec();
            var r = Calc.Run(b, s, o, 2);
            var p = r.Panels.Single();
            Assert.Equal(0.132, p.StandbyA, 9);
            Assert.Equal(2.312, p.AlarmA, 9);
            Assert.Equal(3.168, p.StandbyAh, 9);
            Assert.Equal(2.312 * 5 / 60.0, p.AlarmAh, 9);
            Assert.Equal(4.0328, p.RequiredAh, 4);
            Assert.Equal(7, p.BatteryAh);
            Assert.Empty(r.Checks);
            Assert.Equal(Status.Pass, p.Status);
        }

        [Fact]
        public void PublishedBatteryExample()
        {
            // DATA-SOURCES section 5 (firealarmguy.net guide, example A): 0.205 A x 24 h + 1.27 A x 0.083 h = 5.03 Ah, x 1.2 = 6.04 -> 7 Ah.
            // We use 5 min = 5/60 h exactly: 4.92 + 1.27 x 0.083333 = 5.025833 Ah x 1.2 = 6.031 Ah -> 7 Ah (same pick).
            var setup = new DrawingSetup { Panels = { F.Panel("P", "N1-*", sb: 205, al: 1270) } };
            var r = Calc.Run(new List<BlockInstance>(), setup, new OfficeTables { BatteriesAh = { 7, 12, 18 } }, 2);
            Assert.Equal(6.031, r.Panels[0].RequiredAh, 3);
            Assert.Equal(7, r.Panels[0].BatteryAh);
            // example B (voice): 0.365 x 24 + 6.05 x 0.25 = 10.2725 x 1.2 = 12.327 Ah -> 18 Ah from [7, 12, 18]
            setup = new DrawingSetup { Panels = { F.Panel("P", "N1-*", sb: 365, al: 6050) } }; setup.Settings.VoiceEvac = true;
            r = Calc.Run(new List<BlockInstance>(), setup, new OfficeTables { BatteriesAh = { 7, 12, 18 } }, 2);
            Assert.Equal(12.327, r.Panels[0].RequiredAh, 6);
            Assert.Equal(18, r.Panels[0].BatteryAh);
        }

        [Fact]
        public void VoiceIs15MinutesAndMargin25()
        {
            var (b, s, o) = Spec();
            s.Settings.VoiceEvac = true; s.Settings.MarginPct = 25;
            // (3.168 + 2.312 x 0.25) x 1.25 = (3.168 + 0.578) x 1.25 = 4.6825
            var p = Calc.Run(b, s, o, 2).Panels.Single();
            Assert.Equal(4.6825, p.RequiredAh, 6);
            Assert.Equal(7, p.BatteryAh);
        }

        [Fact]
        public void NoBatteryBigEnoughIsCheck()
        {
            var (b, s, o) = Spec();
            o.BatteriesAh = new List<double> { 2, 4 };   // 4 < 4.0328
            var p = Calc.Run(b, s, o, 2).Panels.Single();
            Assert.Null(p.BatteryAh);
            Assert.Equal(Status.Check, p.Status);
        }

        [Fact]
        public void BatteryAboveChargerIsCheck()
        {
            var (b, s, o) = Spec();
            s.Panels[0].MaxChargerAh = 5;
            var p = Calc.Run(b, s, o, 2).Panels.Single();
            Assert.Equal(7, p.BatteryAh);
            Assert.Equal(Status.Check, p.Status);
            Assert.Contains("charger", p.Why);
        }

        [Fact]
        public void EachMissingInputGivesOneCheckAndNoPass()
        {
            // charger limit
            var (b, s, o) = Spec(); s.Panels[0].MaxChargerAh = null;
            var r = Calc.Run(b, s, o, 2);
            Assert.Single(r.Checks); Assert.Equal("charger limit", r.Checks[0].Kind);
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            // start voltage
            (b, s, o) = Spec(); s.Panels[0].NacStartVolts = null;
            r = Calc.Run(b, s, o, 2);
            Assert.Single(r.Checks.Where(c => c.Kind == "no start voltage").Select(c => c.Panel).Distinct());
            Assert.All(r.Nacs, n => Assert.Equal(Status.Check, n.Status));
            Assert.NotEqual(Status.Pass, r.Panels[0].Status);
            // length
            (b, s, o) = Spec(); s.Nacs.Clear(); s.Nac("N1-1").Length = 100;
            r = Calc.Run(b, s, o, 2);
            Assert.Single(r.Checks); Assert.Equal("no length", r.Checks[0].Kind);
            Assert.Equal(Status.Check, r.Nacs.Single(n => n.Circuit == "N1-2").Status);
            Assert.Equal(Status.Incomplete, r.Nacs.Single(n => n.Circuit == "N1-1").Status);
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            // minimum voltage
            (b, s, o) = Spec(); o.Devices[1].MinVolts = null;
            r = Calc.Run(b, s, o, 2);
            Assert.Single(r.Checks); Assert.Equal("no minimum voltage", r.Checks[0].Kind);
            Assert.All(r.Nacs, n => Assert.Equal(Status.Check, n.Status));
            // citation: the row is not usable, its 40 devices are listed, not counted
            (b, s, o) = Spec(); o.Devices[0].Citation.Page = "";
            r = Calc.Run(b, s, o, 2);
            var c1 = Assert.Single(r.Checks); Assert.Equal("device row not usable", c1.Kind); Assert.Equal(40, c1.Devices);
            Assert.Equal(0.120 + 0, r.Panels[0].StandbyA, 9);   // the uncited smoke currents never enter the total
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            // device row
            (b, s, o) = Spec(); s.Mapping.Remove("FA-SMOKE");
            r = Calc.Run(b, s, o, 2);
            c1 = Assert.Single(r.Checks); Assert.Equal("no device row", c1.Kind); Assert.Equal(40, c1.Devices);
            Assert.Contains("40 blocks named FA-SMOKE have no device row", c1.Text);
            // circuit
            (b, s, o) = Spec(); b.Add(F.B("FA-SMOKE"));
            r = Calc.Run(b, s, o, 2);
            c1 = Assert.Single(r.Checks); Assert.Equal("no circuit", c1.Kind); Assert.Equal(1, c1.Devices);
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
        }

        [Fact]
        public void PanelCurrentWithoutCitationIsCheck()
        {
            var (b, s, o) = Spec(); s.Panels[0].CurrentCitation = new Citation();
            var r = Calc.Run(b, s, o, 2);
            Assert.Equal("panel citation", Assert.Single(r.Checks).Kind);
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
        }

        [Fact]
        public void NoCheckValueEntersATotal()
        {
            var (b, s, o) = Spec();
            var before = Calc.Run(b, s, o, 2).Panels[0];
            b.AddRange(F.Many(5, "FA-UNKNOWN", "L1"));          // no device row
            b.AddRange(F.Many(3, "FA-SMOKE", "X9"));             // circuit on no panel
            var after = Calc.Run(b, s, o, 2);
            Assert.Equal(before.StandbyA, after.Panels[0].StandbyA, 12);
            Assert.Equal(before.AlarmA, after.Panels[0].AlarmA, 12);
            Assert.Equal(8, after.NotCountedDevices);
        }

        [Fact]
        public void ExampleRowCanNeverBeSavedOrCounted()
        {
            var ex = JsonFile.ExampleRow();
            Assert.NotEmpty(ex.Problems());
            var t = new OfficeTables { Devices = { ex } };
            using (var ms = new MemoryStream()) { Assert.NotEmpty(JsonFile.SaveOffice(t, ms)); Assert.Equal(0, ms.Length); }
        }

        [Fact]
        public void RowWithoutCitationIsRefusedAndJsonRoundTrips()
        {
            var bad = F.Row("Smoke", DeviceType.SlcDevice, 0.3, 0.3); bad.Citation.Maker = "";
            using (var ms = new MemoryStream()) { var p = JsonFile.SaveOffice(new OfficeTables { Devices = { bad } }, ms); Assert.Contains(p, x => x.Contains("citation")); Assert.Equal(0, ms.Length); }
            var good = new OfficeTables { Devices = { F.Row("Horn", DeviceType.NacAppliance, 0, 88.5, 16) }, BatteriesAh = { 7, 12 } };
            string text;
            using (var ms = new MemoryStream()) { Assert.Empty(JsonFile.SaveOffice(good, ms)); text = System.Text.Encoding.UTF8.GetString(ms.ToArray()); }
            var back = JsonFile.Read<OfficeTables>(text);
            Assert.Equal(88.5, back.Devices[0].AlarmMa);
            Assert.Equal(DeviceType.NacAppliance, back.Devices[0].Type);
            Assert.Equal("FAKE-DS", back.Devices[0].Citation.DataSheet);
            Assert.Equal(new List<double> { 7, 12 }, back.BatteriesAh);
            var setup = new DrawingSetup { Panels = { F.Panel("P", "N1-*") } }; setup.Mapping["A"] = "B"; setup.Nac("n1-1").Length = 12.5;
            var s2 = JsonFile.Read<DrawingSetup>(JsonFile.Write(setup));
            Assert.Equal("B", s2.Mapping["A"]); Assert.Equal(12.5, s2.Nacs[0].Length); Assert.Equal("N1-1", s2.Nacs[0].Circuit); Assert.Equal(20.4, s2.Panels[0].NacStartVolts);
        }
    }

    public class VoltageDropTests
    {
        static Result One(double ampsTotalMa, double length, string wire, double startV, double minV, int insunits = 2, double spare = 0, double allowance = 0)
        {
            // fix-r3: one appliance draws at most 2,000 mA (Ranges), so a large NAC load is split over k equal appliances.
            int k = (int)System.Math.Ceiling(ampsTotalMa / 1000.0); if (k < 1) k = 1;
            var blocks = F.Many(k, "FA-HS", "N1-1").ToList();
            var setup = new DrawingSetup { Panels = { F.Panel("FACP-1", "N1-*", startV: startV) } };
            setup.Settings.CircuitTag = "CIRCUIT"; setup.Settings.SparePct = spare;
            setup.Mapping["FA-HS"] = "HS";
            var n = setup.Nac("N1-1"); n.Length = length; n.Wire = wire; n.AllowancePct = allowance;
            var office = new OfficeTables { Devices = { F.Row("HS", DeviceType.NacAppliance, 0, ampsTotalMa / k, minV) }, BatteriesAh = { 7, 12, 18 } };
            return Calc.Run(blocks, setup, office, insunits);
        }

        [Fact]
        public void SpecExample14AwgSolid300Ft()
        {
            // 1.5 A, 300 ft, 14 AWG solid at Table 8 3.07 ohm/1000 ft (DATA-SOURCES):
            // drop = 1.5 x 2 x 300 x 3.07/1000 = 1.5 x 600 x 0.00307 = 2.763 V; end = 20.4 - 2.763 = 17.637 V >= 16 V -> PASS
            var w = WireTable.Find("14 AWG solid");
            var n = One(1500, 300, "14 AWG solid", 20.4, 16).Nacs.Single();
            Assert.Equal(1.5 * 600 * w.OhmsPerKft / 1000, n.DropV.Value, 9);
            Assert.Equal(2.763, n.DropV.Value, 9);
            Assert.Equal(17.637, n.EndV.Value, 9);
            Assert.Equal(Status.Pass, n.Status);
            // passes up to: allowed 4.4 V / (1.5 x 2 x 0.00307) = 4.4 / 0.00921 = 477.74 ft
            Assert.Equal(4.4 / 0.00921, n.PassLength.Value, 6);
        }

        [Fact]
        public void TooLongIsCheckWithShortfallAndPassLength()
        {
            // 1.5 A, 600 ft: drop = 1.5 x 1200 x 0.00307 = 5.526 V; end 14.874 V < 16 V; short by 5.526 - 4.4 = 1.126 V
            var n = One(1500, 600, "14 AWG solid", 20.4, 16).Nacs.Single();
            Assert.Equal(5.526, n.DropV.Value, 9);
            Assert.Equal(Status.Check, n.Status);
            Assert.Contains("short by 1.13 V", n.Why);
            Assert.Contains("passes up to 478 ft", n.Why);
        }

        [Fact]
        public void SpareAndAllowance()
        {
            // allowance 10%: L = 330 ft; drop = 1.5 x 660 x 0.00307 = 3.0393 V. Spare 10%: allowed = 4.4 x 0.9 = 3.96 V -> PASS
            var n = One(1500, 300, "14 AWG solid", 20.4, 16, spare: 10, allowance: 10).Nacs.Single();
            Assert.Equal(3.0393, n.DropV.Value, 9);
            Assert.Equal(3.96, n.AllowedDropV.Value, 9);
            Assert.Equal(Status.Pass, n.Status);
            // spare 40%: allowed 2.64 V < 3.0393 -> CHECK
            Assert.Equal(Status.Check, One(1500, 300, "14 AWG solid", 20.4, 16, spare: 40, allowance: 10).Nacs.Single().Status);
        }

        [Fact]
        public void OverRatingIsCheck()
        {
            var n = One(3500, 10, "12 AWG solid", 20.4, 16).Nacs.Single();   // 3.5 A on a 3 A NAC
            Assert.Equal(Status.Check, n.Status);
            Assert.Contains("over the NAC rating", n.Why);
        }

        [Fact]
        public void MetricDrawingUsesOhmsPerKm()
        {
            // m drawing (INSUNITS 6): 1.5 A, 91.44 m (= 300 ft), 14 AWG solid 10.1 ohm/km:
            // drop = 1.5 x 2 x 91.44 x 10.1/1000 = 2.770632 V (ft calc 2.763 V; Table 8's km column is rounded to 3 digits)
            var n = One(1500, 91.44, "14 AWG solid", 20.4, 16, insunits: 6).Nacs.Single();
            Assert.Equal(2.770632, n.DropV.Value, 9);
            Assert.InRange(n.DropV.Value - 2.763, -0.02, 0.02);
        }

        [Fact]
        public void PublishedNacExampleEndOfLine()
        {
            // DATA-SOURCES section 4 (engineersuniverse.com, end-of-line method): 8 x 0.15 A = 1.20 A, 480 ft, round trip 960 ft.
            // 14 AWG at their 2.57 ohm/kft: 1.20 x 960 x 2.57/1000 = 2.96064 V -> 20.4 - 2.96 = 17.44 V (they print 2.96 / 17.4)
            // 16 AWG at their 4.02 ohm/kft: 1.20 x 960 x 4.02/1000 = 4.63104 V -> 15.77 V < 16.0 (they print 4.63 / 15.8, fails)
            Assert.Equal(2.96064, Calc.Drop(1.20, 480, 2.57), 9);
            Assert.Equal(4.63104, Calc.Drop(1.20, 480, 4.02), 9);
            Assert.True(20.4 - Calc.Drop(1.20, 480, 4.02) < 16.0);
            // The same circuit with our Table 8 (75 C) 14 AWG solid value 3.07: 1.2 x 960 x 3.07/1000 = 3.53664 V, end 16.86336 V
            var n = One(1200, 480, "14 AWG solid", 20.4, 16).Nacs.Single();
            Assert.Equal(3.53664, n.DropV.Value, 9);
            Assert.Equal(16.86336, n.EndV.Value, 9);
            Assert.Equal(Status.Pass, n.Status);
            // HCAI PIN 63 visible-circuit spare 10%: allowed drop (20.4 - 16) x 0.9 = 3.96 V >= 3.537 -> still PASS
            Assert.Equal(Status.Pass, One(1200, 480, "14 AWG solid", 20.4, 16, spare: 10).Nacs.Single().Status);
        }
    }

    public class WireTableTests
    {
        [Fact]
        public void MatchesDataSourcesFile()
        {
            // DATA-SOURCES.md holds the cited Table 8 values in a "wire-table" block: | key | ohm/kft | ohm/km |
            var dir = System.AppContext.BaseDirectory;
            string path = null;
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent) { var p = Path.Combine(d.FullName, "DATA-SOURCES.md"); if (File.Exists(p)) { path = p; break; } }
            Assert.NotNull(path);
            var lines = File.ReadAllLines(path).SkipWhile(l => !l.Contains("<!-- wire-table -->")).Skip(1).TakeWhile(l => !l.Contains("<!-- /wire-table -->")).ToList();
            int seen = 0;
            foreach (var w in WireTable.Default)
            {
                var row = lines.FirstOrDefault(l => l.Split('|').Select(x => x.Trim()).Contains(w.Key));
                Assert.True(row != null, "DATA-SOURCES has no row for " + w.Key);
                var cells = row.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                Assert.Equal(w.OhmsPerKft, double.Parse(cells[1], System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal(w.OhmsPerKm, double.Parse(cells[2], System.Globalization.CultureInfo.InvariantCulture));
                seen++;
            }
            Assert.Equal(8, seen);
        }

        [Fact]
        public void KmAndKftColumnsAgreeWithinTableRounding()
        {
            foreach (var w in WireTable.Default)
            {
                Assert.InRange(Units.OhmsPerKm(w.OhmsPerKft) / w.OhmsPerKm, 0.99, 1.01);
                Assert.InRange(Units.OhmsPerKft(Units.OhmsPerKm(w.OhmsPerKft)), w.OhmsPerKft - 1e-9, w.OhmsPerKft + 1e-9);
            }
        }

        [Fact]
        public void LengthWordsAllParse()
        {
            foreach (var kv in Units.Words)
            {
                var v = Units.ParseLength("100 " + kv.Key, kv.Value);
                Assert.Equal(100, v.Value, 9);
            }
            Assert.Equal(100 / 0.3048, Units.ParseLength("100 m", "ft").Value, 9);
            Assert.Equal(30.48, Units.ParseLength("100 ft", "m").Value, 9);
            Assert.Null(Units.ParseLength("100 yd", "ft"));
            Assert.Null(Units.ParseLength("-5", "ft"));
            Assert.Null(Units.ParseLength("", "ft"));
            Assert.Equal(1.0 / 12, Units.PolylineFactor(1)); Assert.Null(Units.PolylineFactor(0)); Assert.Equal(0.001, Units.PolylineFactor(4));
            Assert.Equal("m", Units.LengthUnit(4)); Assert.Equal("ft", Units.LengthUnit(1)); Assert.Equal("ft", Units.LengthUnit(0));
        }
    }

    public class ReportTests
    {
        [Fact]
        public void WorkbookHasFiveSheetsAndHandlesStayText()
        {
            var blocks = new List<BlockInstance> { new BlockInstance { Handle = "1E5", BlockName = "FA-HS", Layer = "FA", Attributes = { new KeyValuePair<string, string>("CIRCUIT", "N1-1") } } };
            var setup = new DrawingSetup { Panels = { F.Panel("FACP-1", "N1-*") } }; setup.Settings.CircuitTag = "CIRCUIT"; setup.Mapping["FA-HS"] = "HS"; setup.Nac("N1-1").Length = 50;
            var office = new OfficeTables { Devices = { F.Row("HS", DeviceType.NacAppliance, 0, 100, 16) }, BatteriesAh = { 7 } };
            var r = Calc.Run(blocks, setup, office, 2);
            using (var ms = new MemoryStream())
            {
                Report.Workbook(ms, r, "Plan.dwg", new System.DateTime(2026, 12, 20), office, setup.Panels);
                ms.Position = 0;
                using (var z = new ZipArchive(ms))
                {
                    var wb = new StreamReader(z.GetEntry("xl/workbook.xml").Open()).ReadToEnd();
                    foreach (var n in new[] { "Battery", "Voltage Drop", "Devices", "Checks", "Settings" }) Assert.Contains("name=\"" + n + "\"", wb);
                    var dev = new StreamReader(z.GetEntry("xl/worksheets/sheet3.xml").Open()).ReadToEnd();
                    Assert.Contains("<t xml:space=\"preserve\">1E5</t>", dev);
                    var set = new StreamReader(z.GetEntry("xl/worksheets/sheet5.xml").Open()).ReadToEnd();
                    Assert.Contains("FAKE-DS", set);
                    Assert.Contains("designer of record", set);
                }
            }
            Assert.Contains("FACP-1: ", Report.Hero(r.Panels[0]));
            var legend = Report.Legend(r);
            Assert.Contains(legend, row => row[0] == "HS" && row[7].Contains("FAKE-DS"));
        }
    }
}
