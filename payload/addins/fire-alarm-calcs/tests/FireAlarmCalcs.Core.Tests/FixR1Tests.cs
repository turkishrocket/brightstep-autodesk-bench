using System;
using System.Collections.Generic;
using System.Linq;
using FireAlarmCalcs.Core;
using Xunit;

namespace FireAlarmCalcs.Core.Tests
{
    /// <summary>QA pre-host r1 (M1-M3, m1) and buyer items (aux loads, stranded wire, edition, stamp). Hand arithmetic in comments.</summary>
    public class FixR1Tests
    {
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
        static bool AnyPass(Result r) => r.Panels.Any(p => p.Status == Status.Pass) || r.Nacs.Any(n => n.Status == Status.Pass);

        // ---------- aux / other loads (buyer item 2) ----------
        [Fact]
        public void OtherLoadsAddToBatteryByHand()
        {
            // 4 door holders 25 mA standby / 0 alarm + 2 relays 30 / 30 mA:
            // standby 0.132 + 0.100 + 0.060 = 0.292 A x 24 h = 7.008 Ah
            // alarm 2.312 + 0 + 0.060 = 2.372 A x 5/60 = 0.197667 Ah
            // (7.008 + 0.197667) x 1.2 = 8.6468 Ah -> 12 Ah from [7, 12, 18]
            var (b, s, o) = Spec();
            s.Panels[0].OtherLoads.Add(new OtherLoad { Name = "Door holder", Qty = 4, StandbyMa = 25, AlarmMa = 0, Citation = F.Cite });
            s.Panels[0].OtherLoads.Add(new OtherLoad { Name = "Duct relay", Qty = 2, StandbyMa = 30, AlarmMa = 30, Citation = F.Cite });
            var p = Calc.Run(b, s, o, 2).Panels.Single();
            Assert.Equal(0.292, p.StandbyA, 9);
            Assert.Equal(2.372, p.AlarmA, 9);
            Assert.Equal(8.6468, p.RequiredAh, 4);
            Assert.Equal(12, p.BatteryAh);
            Assert.Equal(Status.Pass, p.Status);
            var rows = Report.Battery(Calc.Run(b, s, o, 2), p);
            Assert.Contains(rows, x => x[0].StartsWith("Door holder") && x[1] == "Other load (typed)" && x[2] == "4");
        }

        [Fact]
        public void UncitedOrNegativeOtherLoadIsCheckAndNotInTotal()
        {
            foreach (var bad in new[] {
                new OtherLoad { Name = "Aux", Qty = 1, StandbyMa = 50, AlarmMa = 50, Citation = new Citation() },
                new OtherLoad { Name = "Aux", Qty = 1, StandbyMa = -50, AlarmMa = 50, Citation = F.Cite },
                new OtherLoad { Name = "Aux", Qty = 1, StandbyMa = null, AlarmMa = 50, Citation = F.Cite },
                new OtherLoad { Name = "Aux", Qty = 0, StandbyMa = 50, AlarmMa = 50, Citation = F.Cite },
                new OtherLoad { Name = "Aux", Qty = 1, StandbyMa = double.NaN, AlarmMa = 50, Citation = F.Cite } })
            {
                var (b, s, o) = Spec(); s.Panels[0].OtherLoads.Add(bad);
                var r = Calc.Run(b, s, o, 2);
                Assert.Equal(0.132, r.Panels[0].StandbyA, 9);
                Assert.Contains(r.Checks, c => c.Kind == "other load" && c.Panel == "FACP-1");
                Assert.False(AnyPass(r));
            }
        }

        // ---------- stranded wire (buyer item 3) ----------
        [Fact]
        public void StrandedWireByHand()
        {
            // N1-1: 10 x 100 mA = 1.0 A, 100 ft. 14 AWG stranded 3.14 ohm/kft: 1.0 x 2 x 100 x 3.14 / 1000 = 0.628 V; solid 3.07 -> 0.614 V
            var (b, s, o) = Spec(); s.Nac("N1-1").Wire = "14 AWG stranded";
            var r = Calc.Run(b, s, o, 2);
            var n1 = r.Nacs.Single(n => n.Circuit == "N1-1"); var n2 = r.Nacs.Single(n => n.Circuit == "N1-2");
            Assert.Equal(0.628, n1.DropV.Value, 9); Assert.Equal("14 AWG stranded", n1.Wire);
            Assert.Equal(0.614, n2.DropV.Value, 9);
            Assert.Contains(Report.VoltageDrop(r), row => row[0] == "N1-1" && row[7] == "14 AWG stranded");
            // metric drawing (INSUNITS 6 = m): 12 AWG stranded 6.50 ohm/km, 1.0 A, 50 m: 1.0 x 2 x 50 x 6.50 / 1000 = 0.65 V
            (b, s, o) = Spec(); s.Nac("N1-1").Wire = "12 AWG stranded"; s.Nac("N1-1").Length = 50;
            Assert.Equal(0.65, Calc.Run(b, s, o, 6).Nacs.Single(n => n.Circuit == "N1-1").DropV.Value, 9);
            // 18 AWG stranded 7.95 ohm/kft, 1.0 A, 100 ft: 1.59 V
            (b, s, o) = Spec(); s.Nac("N1-1").Wire = "18 AWG stranded";
            Assert.Equal(1.59, Calc.Run(b, s, o, 2).Nacs.Single(n => n.Circuit == "N1-1").DropV.Value, 9);
        }

        // ---------- M1: QA targeted cases ----------
        [Fact]
        public void QaTargetedOutOfRangeNeverPass()
        {
            var cases = new List<Action<DrawingSetup, OfficeTables>>
            {
                (s, o) => s.Panels[0].StandbyMa = -100,                 // T01
                (s, o) => s.Nac("N1-1").AllowancePct = -50,             // T02
                (s, o) => s.Nac("N1-1").AllowancePct = -100,            // T02b
                (s, o) => s.Nac("N1-1").AllowancePct = 150,
                (s, o) => o.Devices[1].MinVolts = 0,                    // T03
                (s, o) => o.Devices[1].MinVolts = -16,                  // T03b
                (s, o) => o.Devices[1].MinVolts = 25,                   // above the 20.4 V start
                (s, o) => o.Devices[1].MinVolts = 20.4,                 // equal to the start
                (s, o) => s.Settings.StandbyHours = 4,                  // m2 T04
                (s, o) => s.Settings.MarginPct = -20,                   // T34
                (s, o) => s.Settings.MarginPct = 10,
                (s, o) => s.Settings.AlarmMinutesOverride = 0,          // T35
                (s, o) => s.Panels[0].StandbyMa = double.NaN,           // m10 T05
                (s, o) => s.Panels[0].NacStartVolts = -20.4,
                (s, o) => s.Panels[0].NacRatingA = 0,
                (s, o) => s.Panels[0].MaxChargerAh = -18,
                (s, o) => s.Settings.SparePct = 120,
                (s, o) => s.Settings.Edition = "NFPA 72-2022",
                (s, o) => o.Devices[0].StandbyMa = -0.3,
            };
            int i = 0;
            foreach (var c in cases)
            {
                var (b, s, o) = Spec(); c(s, o);
                var r = Calc.Run(b, s, o, 2);
                Assert.False(AnyPass(r), "case " + i + " gave a PASS");
                i++;
            }
        }

        /// <summary>Fuzz: one random input set out of range (negative, zero where invalid, NaN, infinity, huge) never leaves any PASS.</summary>
        [Fact]
        public void FuzzNoOutOfRangeInputGivesPass()
        {
            var rnd = new Random(20261220);
            double[] bads = { -1, -0.001, -1e6, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
            var setters = new List<(string, Action<DrawingSetup, OfficeTables, double>, double[])>
            {
                ("panel standby", (s, o, v) => s.Panels[0].StandbyMa = v, new[] { 1e9 }),
                ("panel alarm", (s, o, v) => s.Panels[0].AlarmMa = v, new[] { 1e9 }),
                ("NAC rating", (s, o, v) => s.Panels[0].NacRatingA = v, new double[] { 0, 1e6 }),
                ("start V", (s, o, v) => s.Panels[0].NacStartVolts = v, new double[] { 0, 1e6 }),
                ("charger", (s, o, v) => s.Panels[0].MaxChargerAh = v, new double[] { 0 }),
                ("row standby", (s, o, v) => o.Devices[0].StandbyMa = v, new[] { 1e9 }),
                ("row alarm", (s, o, v) => o.Devices[1].AlarmMa = v, new[] { 1e9 }),
                ("min V", (s, o, v) => o.Devices[1].MinVolts = v, new double[] { 0, 20.4, 30, 1e6 }),
                ("length", (s, o, v) => s.Nac("N1-2").Length = v, new double[] { 0, 1e9 }),
                ("allowance", (s, o, v) => s.Nac("N1-1").AllowancePct = v, new double[] { 100.5, 1e6 }),
                ("default allowance", (s, o, v) => s.Settings.DefaultAllowancePct = v, new double[] { 101 }),
                ("spare", (s, o, v) => s.Settings.SparePct = v, new double[] { 101 }),
                ("hours", (s, o, v) => s.Settings.StandbyHours = v, new double[] { 0, 23.9, 1e6 }),
                ("margin", (s, o, v) => s.Settings.MarginPct = v, new double[] { 0, 19.9, 101 }),
                ("alarm min", (s, o, v) => s.Settings.AlarmMinutesOverride = v, new double[] { 0, 4.9 }),
                ("other load", (s, o, v) => s.Panels[0].OtherLoads.Add(new OtherLoad { Name = "Aux", StandbyMa = v, AlarmMa = 10, Citation = F.Cite }), new[] { 1e9 }),
            };
            int runs = 0;
            for (int k = 0; k < 600; k++)
            {
                var (b, s, o) = Spec();
                // random in-range variety first (all valid)
                s.Panels[0].StandbyMa = rnd.Next(0, 400); s.Panels[0].AlarmMa = rnd.Next(0, 800);
                s.Nac("N1-1").Length = 1 + rnd.Next(0, 300); s.Nac("N1-1").AllowancePct = rnd.Next(0, 101);
                s.Settings.MarginPct = 20 + rnd.Next(0, 30); s.Settings.SparePct = rnd.Next(0, 30);
                // then 1-3 out-of-range values
                int nBad = 1 + rnd.Next(0, 3); var applied = new List<string>();
                for (int j = 0; j < nBad; j++)
                {
                    var (name, set, extra) = setters[rnd.Next(setters.Count)];
                    var pool = bads.Concat(extra).ToArray();
                    var v = pool[rnd.Next(pool.Length)]; set(s, o, v); applied.Add(name + "=" + v);
                }
                var r = Calc.Run(b, s, o, 2);
                Assert.False(AnyPass(r), "fuzz run " + k + " gave a PASS with " + string.Join(", ", applied));
                runs++;
            }
            Assert.Equal(600, runs);
        }

        [Fact]
        public void RangesRefuseAtInput()
        {
            Assert.NotNull(Ranges.Current(-1)); Assert.Null(Ranges.Current(0)); Assert.NotNull(Ranges.Current(double.NaN));
            Assert.NotNull(Ranges.Percent(-0.1)); Assert.NotNull(Ranges.Percent(100.1)); Assert.Null(Ranges.Percent(100)); Assert.Null(Ranges.Percent(0));
            Assert.NotNull(Ranges.MinVolts(0)); Assert.Null(Ranges.MinVolts(16)); Assert.NotNull(Ranges.StartVolts(0)); Assert.Null(Ranges.StartVolts(20.4));
            Assert.NotNull(Ranges.Length(0)); Assert.NotNull(Ranges.Amps(0)); Assert.NotNull(Ranges.Ah(0)); Assert.NotNull(Ranges.Hours(0)); Assert.NotNull(Ranges.Minutes(0));
        }

        // ---------- m1: no minimum voltage makes its panel INCOMPLETE ----------
        [Fact]
        public void NoMinimumVoltageMakesItsPanelIncomplete()
        {
            var (b, s, o) = Spec(); o.Devices[1].MinVolts = null;
            var r = Calc.Run(b, s, o, 2);
            var c = Assert.Single(r.Checks); Assert.Equal("FACP-1", c.Panel);
            Assert.Equal(Status.Incomplete, r.Panels[0].Status);
        }

        // ---------- M3: nothing silent ----------
        [Fact]
        public void NotMatchedBlocksAreListedWithCounts()
        {
            var (b, s, o) = Spec();
            for (int i = 0; i < 3; i++) b.Add(F.B("SPSRL", null, "E-DEVC"));
            b.Add(F.B("TITLE", null, "A-ANNO"));
            var r = Calc.Run(b, s, o, 2);
            Assert.Equal(3, r.NotMatched["SPSRL"]); Assert.Equal(1, r.NotMatched["TITLE"]); Assert.Equal(4, r.NotMatchedTotal);
            Assert.Equal(Status.Pass, r.Panels[0].Status);   // listed, not a Check: the user decides by mapping
            Assert.Contains(Report.Checks(r), row => row[0].Trim() == "SPSRL" && row[1] == "3");
            // map it and it counts
            s.Mapping["SPSRL"] = "Smoke"; foreach (var x in b.Where(x => x.BlockName == "SPSRL")) x.Attributes.Add(new KeyValuePair<string, string>("CIRCUIT", "L1"));
            r = Calc.Run(b, s, o, 2);
            Assert.False(r.NotMatched.ContainsKey("SPSRL")); Assert.Equal(63, r.Counted.Count);
        }

        [Fact]
        public void EveryBlockCountedListedOrInsideOne()
        {
            var (b, s, o) = Spec();
            b.Add(F.B("SPSRL", null, "E-DEVC"));
            var paper = F.B("FA-SMOKE", "L1"); paper.Space = "Layout1"; b.Add(paper);
            var paperOther = F.B("TITLE", null, "0"); paperOther.Space = "Layout1"; b.Add(paperOther);
            var xr = new BlockInstance { Handle = "X1", BlockName = "SITE-PLAN", UnresolvedXref = true }; b.Add(xr);
            var parent = F.B("FA-HS", "N1-1"); b.Add(parent);
            b.Add(new BlockInstance { Handle = "C1", ParentHandle = parent.Handle, BlockName = "LENS", Layer = "0" });
            var r = Calc.Run(b, s, o, 2);
            Assert.Contains(r.Checks, c => c.Kind == "xref not loaded" && c.Text.Contains("SITE-PLAN"));
            Assert.Contains(r.Checks, c => c.Kind == "paper space" && c.Devices == 1);
            Assert.Equal(1, r.NotMatched["TITLE [layout Layout1]"]);
            Assert.False(AnyPass(r));
            // invariant: each block key is counted, in a Check, inside a counted/listed block, excluded, or in NotMatched
            int listed = r.Fate.Count + r.NotMatchedTotal;
            Assert.Equal(b.Count, listed);
        }

        // ---------- M2 + buyer: stamp, stale, fingerprint, edition ----------
        [Fact]
        public void TablesCarryStampEditionAndProject()
        {
            var (b, s, o) = Spec(); s.Settings.Project = "Main St School"; s.Settings.Designer = "D. Ruiz";
            var r = Calc.Run(b, s, o, 2); r.CountedAt = new DateTime(2026, 12, 20, 13, 45, 0);
            var stamp = Report.Stamp(r);
            Assert.Contains("Project: Main St School", stamp); Assert.Contains("Designer: D. Ruiz", stamp);
            Assert.Contains("Counted 2026-12-20 13:45, 60 devices", stamp);
            Assert.Contains("NFPA 72-2019", stamp); Assert.Contains("+20% margin (10.6.7.2.1.1)", stamp); Assert.Contains("24 h standby + 5 min alarm (10.6.7.2.1)", stamp);
            Assert.Equal(stamp, Report.Battery(r, r.Panels[0])[1][0]);
            Assert.Equal(stamp, Report.VoltageDrop(r)[1][0]);
            Assert.Equal(stamp, Report.Legend(r)[1][0]);
            Assert.DoesNotContain(Report.Settings(r, "a.dwg", r.CountedAt, o, s.Panels), row => string.Join(" ", row).IndexOf("draft", StringComparison.OrdinalIgnoreCase) >= 0);
            s.Settings.VoiceEvac = true;
            Assert.Contains("24 h standby + 15 min alarm (10.6.7.2.1.2)", s.Settings.CodeLine);
        }

        [Fact]
        public void StaleTableEveryRowCheck()
        {
            var (b, s, o) = Spec();
            var r = Calc.Run(b, s, o, 2);
            var stale = Report.Stale(Report.VoltageDrop(r));
            Assert.StartsWith(Report.StaleTitle, stale[0][0]);
            Assert.DoesNotContain(stale.SelectMany(x => x), c => c == "PASS" || c == "INCOMPLETE");
            Assert.Equal(r.Nacs.Count, stale.Count(x => x.Contains("CHECK")));
        }

        [Fact]
        public void FingerprintChangesOnAnyEdit()
        {
            var (b, s, o) = Spec();
            var f0 = Calc.Fingerprint(b, s, o, 2);
            Assert.Equal(f0, Calc.Fingerprint(b, s, o, 2));
            var edits = new List<Action<List<BlockInstance>, DrawingSetup, OfficeTables>>
            {
                (bb, ss, oo) => bb.Add(F.B("FA-HS", "N1-1")),
                (bb, ss, oo) => bb.RemoveAt(0),
                (bb, ss, oo) => bb[3].Attributes[0] = new KeyValuePair<string, string>("CIRCUIT", "N1-2"),
                (bb, ss, oo) => bb[3].XDataCircuit = "N9",
                (bb, ss, oo) => bb[3].Layer = "OTHER",
                (bb, ss, oo) => ss.Nac("N1-1").Length = 101,
                (bb, ss, oo) => ss.Settings.MarginPct = 25,
                (bb, ss, oo) => oo.Devices[0].AlarmMa = 0.31,
                (bb, ss, oo) => ss.Panels[0].OtherLoads.Add(new OtherLoad { Name = "Aux" }),
            };
            foreach (var e in edits) { var (b2, s2, o2) = Spec(); var g = Calc.Fingerprint(b2, s2, o2, 2); e(b2, s2, o2); Assert.NotEqual(g, Calc.Fingerprint(b2, s2, o2, 2)); }
            Assert.NotEqual(f0, Calc.Fingerprint(b, s, o, 4));
        }

        [Fact]
        public void OnlyVerifiedEditionOffered()
        {
            Assert.Equal(new[] { "NFPA 72-2019" }, Editions.Supported);
            Assert.Contains("2022 are not covered", Editions.NotCovered);
            var cs = new CalcSettings { MarginPct = 25 };
            Assert.DoesNotContain("draft", cs.MarginSource);
            Assert.Empty(cs.Problems());
        }
    }
}
