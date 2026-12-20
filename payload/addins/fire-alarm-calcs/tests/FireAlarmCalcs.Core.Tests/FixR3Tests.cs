using System;
using System.Collections.Generic;
using System.Linq;
using FireAlarmCalcs.Core;
using Xunit;

namespace FireAlarmCalcs.Core.Tests
{
    /// <summary>QA pre-host r3: M1 one plausible-range table for every numeric field (slips refused, never PASS),
    /// M2 picked routes read again at every count and in the fingerprint, minors m1 m2 m6 and r1 m3.</summary>
    public class FixR3Tests
    {
        static (List<BlockInstance>, DrawingSetup, OfficeTables) Spec()
        {
            var blocks = new List<BlockInstance>();
            blocks.AddRange(F.Many(40, "FA-SMOKE", "L1"));
            blocks.AddRange(F.Many(10, "FA-HS", "N1-1"));
            var setup = new DrawingSetup { Panels = { F.Panel("FACP-1", "L1, N1-*") } };
            setup.Settings.CircuitTag = "CIRCUIT";
            setup.Mapping["FA-SMOKE"] = "Smoke"; setup.Mapping["FA-HS"] = "HornStrobe";
            setup.Nac("N1-1").Length = 100;
            var office = new OfficeTables { Devices = { F.Row("Smoke", DeviceType.SlcDevice, 0.3, 0.3), F.Row("HornStrobe", DeviceType.NacAppliance, 0, 100, 16) }, BatteriesAh = { 7, 12, 18 } };
            return (blocks, setup, office);
        }
        static bool AnyPass(Result r) => r.Panels.Any(p => p.Status == Status.Pass) || r.Nacs.Any(n => n.Status == Status.Pass);

        // ---------- M1: the table ----------

        [Fact]
        public void EveryFieldHasOneRow()
        {
            var fields = Enum.GetValues(typeof(Field)).Cast<Field>().ToList();
            Assert.Equal(fields.Count, Ranges.Table.Count);
            foreach (var f in fields) Assert.Single(Ranges.Table, b => b.Field == f);
            foreach (var b in Ranges.Table) { Assert.True(b.Low < b.High, b.Field.ToString()); Assert.False(string.IsNullOrWhiteSpace(b.Label)); }
        }

        [Fact]
        public void EveryFieldAtBothBoundsAndTheTenfoldSlips()
        {
            foreach (var b in Ranges.Table)
            {
                var f = b.Field;
                Assert.Null(Ranges.Check(f, b.Low)); Assert.Null(Ranges.Check(f, b.High));
                // x10 past the top: refused, and the message names the value and guesses the real one
                var hi = Ranges.Check(f, b.High * 10);
                Assert.NotNull(hi); Assert.Contains("is above", hi); Assert.Contains("did you mean", hi);
                Assert.NotNull(Ranges.Check(f, b.High * 1.001));
                Assert.NotNull(Ranges.Check(f, -1)); Assert.NotNull(Ranges.Check(f, double.NaN)); Assert.NotNull(Ranges.Check(f, double.PositiveInfinity));
                if (b.Low > 0)
                {
                    var lo = Ranges.Check(f, b.Low / 10);
                    Assert.NotNull(lo); Assert.Contains("is below", lo); Assert.Contains("did you mean", lo);
                    Assert.NotNull(Ranges.Check(f, b.Low * 0.999));
                    if (b.ZeroOk) Assert.Null(Ranges.Check(f, 0)); else Assert.NotNull(Ranges.Check(f, 0));
                }
                else Assert.Null(Ranges.Check(f, 0));
                // the field's palette checker is the same rule
                Assert.Equal(Ranges.Check(f, b.High * 10), Ranges.For(f)(b.High * 10));
            }
        }

        [Fact]
        public void SlipMessagesNameTheLikelyValue()
        {
            Assert.Contains("did you mean 26?", Ranges.Check(Field.ChargerAh, 260));
            Assert.Contains("260 Ah is above 200 Ah", Ranges.Check(Field.ChargerAh, 260));
            Assert.Contains("did you mean 3?", Ranges.Check(Field.NacRatingA, 30));
            Assert.Contains("did you mean 100 (the field is in mA, not A)?", Ranges.Check(Field.PanelStandbyMa, 0.1));
            Assert.Contains("did you mean 200 (the field is in mA, not A)?", Ranges.Check(Field.NacAlarmMa, 0.2));
            Assert.Contains("did you mean 25 (the field is in mA, not A)?", Ranges.Check(Field.OtherLoadStandbyMa, 0.025));
            Assert.Contains("did you mean 24?", Ranges.Check(Field.StandbyHours, 240));
            Assert.NotNull(Ranges.Check(Field.OtherLoadQty, 2.5));
        }

        [Fact]
        public void DeviceRowRangeDependsOnType()
        {
            var nac = F.Row("HS", DeviceType.NacAppliance, 0, 0.2, 16);
            Assert.Contains(nac.Problems(), p => p.Contains("alarm current") && p.Contains("did you mean 200"));
            var slc = F.Row("SD", DeviceType.SlcDevice, 0.045, 0.2);   // a real addressable detector in microamps
            Assert.Empty(slc.Problems());
            var load = F.Row("DH", DeviceType.PanelLoad, 0.025, 0);
            Assert.Contains(load.Problems(), p => p.Contains("standby current") && p.Contains("did you mean 25"));
            Assert.NotEmpty(JsonFile.OfficeProblems(new OfficeTables { Devices = { nac } }));
            Assert.Contains(JsonFile.OfficeProblems(new OfficeTables { BatteriesAh = { 260 } }), p => p.Contains("did you mean 26"));
        }

        // ---------- M1: the QA probes end to end ----------

        [Fact]
        public void QaW01PanelAmpsTypedAsMilliampsIsNotPass()
        {
            var (b, s, o) = Spec(); s.Panels[0].StandbyMa = 0.1; s.Panels[0].AlarmMa = 0.3;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r)); Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            Assert.Contains(r.Checks, c => c.Text.Contains("standby current 0.1 mA") && c.Text.Contains("did you mean 100"));
        }

        [Fact]
        public void QaW02StrobeAmpsTypedAsMilliampsIsNotPass()
        {
            var (b, s, o) = Spec(); o.Devices[1].AlarmMa = 0.2; s.Nac("N1-1").Length = 3000; s.Nac("N1-1").Wire = "18 AWG solid";
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r));
            Assert.Contains(r.Checks, c => c.Text.Contains("HornStrobe") && c.Text.Contains("did you mean 200"));
        }

        [Fact]
        public void QaW03NacRatingTenfoldIsNotPass()
        {
            var (b, s, o) = Spec(); s.Panels[0].NacRatingA = 30;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r)); Assert.Equal(Status.Check, r.Nacs.Single().Status);
            Assert.Contains("did you mean 3?", r.Nacs.Single().Why);
        }

        [Fact]
        public void QaW04ChargerTenfoldIsNotPass()
        {
            var (b, s, o) = Spec(); s.Panels[0].MaxChargerAh = 260;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r));
            Assert.Contains(r.Checks, c => c.Text.Contains("260 Ah") && c.Text.Contains("did you mean 26?"));
        }

        [Fact]
        public void QaW05DoorHoldersInAmpsAreNotPass()
        {
            var (b, s, o) = Spec();
            s.Panels[0].OtherLoads.Add(new OtherLoad { Name = "Door holder", Qty = 20, StandbyMa = 0.025, AlarmMa = 0, Citation = F.Cite });
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r));
            Assert.Contains(r.Checks, c => c.Text.Contains("Door holder") && c.Text.Contains("did you mean 25"));
        }

        [Fact]
        public void QaV11ImpossibleAllowedDropIsCheck()
        {
            var (b, s, o) = Spec(); s.Panels[0].NacStartVolts = 30; o.Devices[1].MinVolts = 8; s.Nac("N1-1").Length = 2000;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r)); Assert.Contains("allows a 22.00 V drop", r.Nacs.Single().Why);
            // a real pair just inside the cap still works
            (b, s, o) = Spec(); s.Panels[0].NacStartVolts = 26; o.Devices[1].MinVolts = 16;
            Assert.Equal(Status.Pass, Calc.Run(b, s, o, 2).Nacs.Single().Status);
        }

        /// <summary>Fuzz: a random field of the clean spec gets a x10, /10, x1000 or /1000 slip. Whenever the result is
        /// outside the table's range the run has no PASS.</summary>
        [Fact]
        public void FuzzSlipsOutsideTheTableNeverPass()
        {
            var rnd = new Random(2026122005);
            var setters = new List<(string, Func<DrawingSetup, OfficeTables, double>, Action<DrawingSetup, OfficeTables, double>, Field)>
            {
                ("panel standby", (s, o) => s.Panels[0].StandbyMa.Value, (s, o, v) => s.Panels[0].StandbyMa = v, Field.PanelStandbyMa),
                ("panel alarm", (s, o) => s.Panels[0].AlarmMa.Value, (s, o, v) => s.Panels[0].AlarmMa = v, Field.PanelAlarmMa),
                ("NAC rating", (s, o) => s.Panels[0].NacRatingA.Value, (s, o, v) => s.Panels[0].NacRatingA = v, Field.NacRatingA),
                ("start V", (s, o) => s.Panels[0].NacStartVolts.Value, (s, o, v) => s.Panels[0].NacStartVolts = v, Field.NacStartVolts),
                ("charger", (s, o) => s.Panels[0].MaxChargerAh.Value, (s, o, v) => s.Panels[0].MaxChargerAh = v, Field.ChargerAh),
                ("smoke standby", (s, o) => o.Devices[0].StandbyMa.Value, (s, o, v) => o.Devices[0].StandbyMa = v, Field.SlcStandbyMa),
                ("HS alarm", (s, o) => o.Devices[1].AlarmMa.Value, (s, o, v) => o.Devices[1].AlarmMa = v, Field.NacAlarmMa),
                ("min V", (s, o) => o.Devices[1].MinVolts.Value, (s, o, v) => o.Devices[1].MinVolts = v, Field.MinVolts),
                ("length", (s, o) => s.Nac("N1-1").Length.Value, (s, o, v) => s.Nac("N1-1").Length = v, Field.LengthFt),
                ("hours", (s, o) => s.Settings.StandbyHours, (s, o, v) => s.Settings.StandbyHours = v, Field.StandbyHours),
                ("battery", (s, o) => o.BatteriesAh[0], (s, o, v) => o.BatteriesAh[0] = v, Field.BatteryAh),
            };
            double[] factors = { 10, 0.1, 1000, 0.001, 100, 0.01 };
            int outside = 0, inside = 0;
            for (int k = 0; k < 600; k++)
            {
                var (b, s, o) = Spec();
                var (name, get, set, field) = setters[rnd.Next(setters.Count)];
                var f = factors[rnd.Next(factors.Length)];
                var v = get(s, o) * f; set(s, o, v);
                var r = Calc.Run(b, s, o, 2);
                if (Ranges.Check(field, v) != null) { outside++; Assert.False(AnyPass(r), "run " + k + " " + name + " x" + f + " = " + v + " gave a PASS"); }
                else inside++;
            }
            Assert.True(outside > 300, "fuzz must hit slips outside the table: " + outside);
            Assert.True(inside > 0);
        }

        // ---------- M2: picked routes ----------

        static (List<BlockInstance>, DrawingSetup, OfficeTables) Picked(double length = 100, string handle = "2F3")
        {
            var (b, s, o) = Spec(); var n = s.Nac("N1-1"); n.Length = length; n.LengthSource = "polyline " + handle; n.RouteHandle = handle;
            return (b, s, o);
        }

        [Fact]
        public void PickedRouteUnchangedPasses()
        {
            var (b, s, o) = Picked();
            var r = Calc.Run(b, s, o, 2, new Dictionary<string, double?> { ["2F3"] = 100.004 });   // inside the absolute tolerance
            Assert.Equal(Status.Pass, r.Nacs.Single().Status); Assert.Equal(Status.Pass, r.Panels[0].Status);
        }

        [Fact]
        public void EditThenRecountMarksNacCheckAndTablesStale()
        {
            var (b, s, o) = Picked();
            var before = new Dictionary<string, double?> { ["2F3"] = 100 };
            var placed = Calc.Fingerprint(b, s, o, 2, before);          // tables placed now carry this
            Assert.Equal(Status.Pass, Calc.Run(b, s, o, 2, before).Nacs.Single().Status);
            // the designer stretches the route to 650 ft and presses Count again
            var after = new Dictionary<string, double?> { ["2F3"] = 650 };
            var r = Calc.Run(b, s, o, 2, after);
            var n = r.Nacs.Single();
            Assert.Equal(Status.Check, n.Status);
            Assert.Contains("now 650.00 ft long, was 100.00 ft", n.Why);
            Assert.False(AnyPass(r));
            Assert.NotEqual(placed, Calc.Fingerprint(b, s, o, 2, after)); // MarkStaleTables compares exactly this
            // also any small move: the old table is STALE (absolute, no relative tolerance)
            Assert.NotEqual(placed, Calc.Fingerprint(b, s, o, 2, new Dictionary<string, double?> { ["2F3"] = 100.02 }));
            Assert.Equal(Status.Check, Calc.Run(b, s, o, 2, new Dictionary<string, double?> { ["2F3"] = 100.02 }).Nacs.Single().Status);
        }

        [Fact]
        public void ErasedOrUnreadRouteIsCheck()
        {
            var (b, s, o) = Picked();
            foreach (var routes in new[] { new Dictionary<string, double?> { ["2F3"] = null }, new Dictionary<string, double?>(), null })
            {
                var r = Calc.Run(b, s, o, 2, routes);
                Assert.Equal(Status.Check, r.Nacs.Single().Status);
                Assert.Contains("erased or no longer a line", r.Nacs.Single().Why);
                Assert.False(AnyPass(r));
            }
            Assert.NotEqual(Calc.Fingerprint(b, s, o, 2, new Dictionary<string, double?> { ["2F3"] = 100 }), Calc.Fingerprint(b, s, o, 2, new Dictionary<string, double?> { ["2F3"] = null }));
        }

        [Fact]
        public void SetupFromBeforeFixR3StillKnowsItsRoute()
        {
            var (b, s, o) = Spec(); var n = s.Nac("N1-1"); n.LengthSource = "polyline 1A"; n.RouteHandle = "";
            var back = JsonFile.Read<DrawingSetup>(JsonFile.Write(s));
            Assert.Equal("1A", back.Nac("N1-1").Route);
            Assert.Equal(Status.Check, Calc.Run(b, back, o, 2, new Dictionary<string, double?> { ["1A"] = 120 }).Nacs.Single().Status);
            Assert.Equal(Status.Pass, Calc.Run(b, back, o, 2, new Dictionary<string, double?> { ["1A"] = 100 }).Nacs.Single().Status);
            // a typed length has no route and needs no reading
            var (b2, s2, o2) = Spec();
            Assert.Equal(Status.Pass, Calc.Run(b2, s2, o2, 2).Nacs.Single().Status);
        }

        /// <summary>Drawing-wide: every input the result depends on moves the fingerprint (help: any change = STALE).</summary>
        [Fact]
        public void EveryInputChangeMovesTheFingerprint()
        {
            var edits = new List<Action<List<BlockInstance>, DrawingSetup, OfficeTables>>
            {
                (b, s, o) => b.Add(F.B("FA-HS", "N1-1")),
                (b, s, o) => b[0].Attributes[0] = new KeyValuePair<string, string>("CIRCUIT", "L2"),
                (b, s, o) => b[3].Layer = "OTHER",
                (b, s, o) => b[3].XDataCircuit = "N1-9",
                (b, s, o) => s.Panels[0].StandbyMa = 121,
                (b, s, o) => s.Panels[0].NacStartVolts = 20.5,
                (b, s, o) => s.Panels[0].OtherLoads.Add(new OtherLoad { Name = "x", StandbyMa = 5, AlarmMa = 5, Citation = F.Cite }),
                (b, s, o) => s.Nac("N1-1").Length = 101,
                (b, s, o) => s.Nac("N1-1").Wire = "12 AWG solid",
                (b, s, o) => s.Settings.MarginPct = 25,
                (b, s, o) => s.Mapping["FA-SMOKE"] = DrawingSetup.NotFireAlarm,
                (b, s, o) => o.Devices[1].AlarmMa = 101,
                (b, s, o) => o.BatteriesAh.Add(26),
            };
            var (b0, s0, o0) = Picked(); var routes = new Dictionary<string, double?> { ["2F3"] = 100 };
            var fp0 = Calc.Fingerprint(b0, s0, o0, 2, routes);
            Assert.Equal(fp0, Calc.Fingerprint(b0, s0, o0, 2, new Dictionary<string, double?> { ["2F3"] = 100 }));
            for (int i = 0; i < edits.Count; i++)
            {
                var (b, s, o) = Picked();
                // same handles as the reference copy
                for (int j = 0; j < b.Count; j++) b[j].Handle = b0[j].Handle;
                Assert.Equal(fp0, Calc.Fingerprint(b, s, o, 2, routes));
                edits[i](b, s, o);
                Assert.NotEqual(fp0, Calc.Fingerprint(b, s, o, 2, routes));
            }
            Assert.NotEqual(fp0, Calc.Fingerprint(b0, s0, o0, 6, routes));
        }

        // ---------- minors ----------

        [Fact]
        public void BadBatterySizeIsNamedNotSilent()
        {
            var (b, s, o) = Spec(); o.BatteriesAh = new List<double> { -7 };
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r));
            Assert.Contains(r.Checks, c => c.Text.Contains("Battery size -7 Ah"));
            Assert.Contains("no usable battery sizes", r.Panels[0].Why);
        }

        [Fact]
        public void HeroNeverPrintsNegativeOrNaNAh()
        {
            var (b, s, o) = Spec(); s.Panels[0].StandbyMa = double.NaN;
            var r = Calc.Run(b, s, o, 2);
            Assert.DoesNotContain("NaN", Report.Hero(r.Panels[0]));
            Assert.DoesNotContain("NaN", r.Panels[0].Why);
            (b, s, o) = Spec(); s.Panels[0].StandbyMa = -5000;
            r = Calc.Run(b, s, o, 2);
            Assert.DoesNotContain("-", Report.Hero(r.Panels[0]).Split(':')[1].Split(',')[0]);
            Assert.Contains("not known", Report.Hero(r.Panels[0]));
        }

        [Fact]
        public void CommaIsOnlyAThousandsSeparator()
        {
            Assert.True(Fmt.TryNum("1,200", out var a)); Assert.Equal(1200, a);
            Assert.True(Fmt.TryNum("12,345.5", out a)); Assert.Equal(12345.5, a);
            Assert.False(Fmt.TryNum("1,5", out _)); Assert.False(Fmt.TryNum("1,50", out _)); Assert.False(Fmt.TryNum("1,2345", out _));
            Assert.Null(Units.ParseLength("1,5", "ft")); Assert.Equal(1200, Units.ParseLength("1,200 ft", "ft"));
        }
    }
}
