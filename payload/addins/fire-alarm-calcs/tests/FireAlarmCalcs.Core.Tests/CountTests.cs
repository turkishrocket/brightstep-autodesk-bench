using System;
using System.Collections.Generic;
using System.Linq;
using FireAlarmCalcs.Core;
using Xunit;

namespace FireAlarmCalcs.Core.Tests
{
    public class CountTests
    {
        static (DrawingSetup, OfficeTables) Base()
        {
            var setup = new DrawingSetup { Panels = { F.Panel("FACP-1", "L1, N1-*") } };
            setup.Settings.CircuitTag = "CIRCUIT";
            setup.Mapping["SD"] = "Smoke"; setup.Mapping["HS"] = "HS";
            setup.Nac("N1-1").Length = 100; setup.Nac("N1-2").Length = 100;
            var office = new OfficeTables { Devices = { F.Row("Smoke", DeviceType.SlcDevice, 0.3, 0.3), F.Row("HS", DeviceType.NacAppliance, 0, 100, 16) }, BatteriesAh = { 7, 12, 18 } };
            return (setup, office);
        }

        [Fact]
        public void FilterWordsMatchNamePartsNotSubstrings()
        {
            var w = Calc.Words(new CalcSettings());
            Assert.True(Calc.Matches("FA-SD", w));
            Assert.True(Calc.Matches("SMOKEDET_CEILING", w));
            Assert.True(Calc.Matches("E-FIRE-ALRM", w));
            Assert.True(Calc.Matches("FA12", w));
            Assert.False(Calc.Matches("FACADE", w));
            Assert.False(Calc.Matches("SOFA", w));
            Assert.False(Calc.Matches("DETAIL-MARK", w));     // DET is short: whole part only
            Assert.False(Calc.Matches("", w));
        }

        [Fact]
        public void DynamicBlockCountsUnderItsMasterName()
        {
            var (s, o) = Base();
            var a = new BlockInstance { Handle = "A1", BlockName = "*U12", DynamicName = "SD", Layer = "FA", Attributes = { new KeyValuePair<string, string>("CIRCUIT", "L1") } };
            var b = new BlockInstance { Handle = "A2", BlockName = "*U13", DynamicName = "sd", Layer = "FA", Attributes = { new KeyValuePair<string, string>("circuit", "l1") } };
            var r = Calc.Run(new List<BlockInstance> { a, b }, s, o, 2);
            Assert.Equal(2, r.Counted.Count);
            Assert.Equal(new[] { "SD" }, r.CandidateNames);
        }

        [Fact]
        public void AnonymousWithoutMasterIsListed()
        {
            var (s, o) = Base();
            var a = new BlockInstance { Handle = "A1", BlockName = "*U7", Layer = "FA-DEVICES" };
            var r = Calc.Run(new List<BlockInstance> { a }, s, o, 2);
            Assert.Empty(r.Counted);
            Assert.Equal("anonymous", Assert.Single(r.Checks.Where(c => c.Devices > 0)).Kind);
        }

        [Fact]
        public void LowerCaseAndSpacesInCircuit()
        {
            var (s, o) = Base();
            var r = Calc.Run(new List<BlockInstance> { F.B("HS", " n1-1 "), F.B("HS", "N1-1"), F.B("HS", "n1-2") }, s, o, 2);
            Assert.Equal(new[] { "N1-1", "N1-2" }, r.Nacs.Select(n => n.Circuit).ToArray());
            Assert.Equal(2, r.Nacs[0].Devices);
        }

        [Fact]
        public void SameBlockOnTwoCircuits()
        {
            var (s, o) = Base();
            var r = Calc.Run(new List<BlockInstance> { F.B("HS", "N1-1"), F.B("HS", "N1-2") }, s, o, 2);
            Assert.Equal(2, r.Nacs.Count);
            Assert.All(r.Nacs, n => Assert.Equal(1, n.Devices));
        }

        [Fact]
        public void AssignedXDataWinsOverAttribute()
        {
            var (s, o) = Base();
            var b = F.B("HS", "N1-1"); b.XDataCircuit = "N1-2";
            var r = Calc.Run(new List<BlockInstance> { b }, s, o, 2);
            Assert.Equal("N1-2", r.Counted.Single().Circuit);
            Assert.Equal("assigned", r.Counted.Single().CircuitFrom);
        }

        [Fact]
        public void FrozenXrefNestedDefaults()
        {
            var (s, o) = Base();
            var frozen = F.B("SD", "L1"); frozen.LayerFrozen = true;
            var off = F.B("SD", "L1"); off.LayerOff = true;
            var x = F.B("SD", "L1"); x.InXref = true;
            var parent = new BlockInstance { Handle = "P1", BlockName = "ROOM-TYPICAL", Layer = "A-ROOM" };
            var nested = F.B("SD", "L1"); nested.ParentHandle = "P1";
            var r = Calc.Run(new List<BlockInstance> { frozen, off, x, parent, nested }, s, o, 2);
            Assert.Single(r.Counted);                       // nested one level down: Details default on
            Assert.Equal("P1/" + nested.Handle, r.Counted[0].Block.Key);
            Assert.Equal(2, r.Checks.Single(c => c.Kind == "off or frozen layer").Devices);
            Assert.Equal(1, r.Checks.Single(c => c.Kind == "xref").Devices);
            s.Settings.IncludeOffFrozen = true; s.Settings.IncludeXrefs = true; s.Settings.IncludeNested = false;
            r = Calc.Run(new List<BlockInstance> { frozen, off, x, parent, nested }, s, o, 2);
            Assert.Equal(3, r.Counted.Count);
            Assert.Equal(1, r.Checks.Single(c => c.Kind == "nested").Devices);
        }

        [Fact]
        public void NestedInsideACountedDeviceIsNotCountedTwice()
        {
            var (s, o) = Base();
            var parent = F.B("SD", "L1");
            var inner = new BlockInstance { Handle = "I1", BlockName = "SMOKE-SYMBOL", Layer = "FA", ParentHandle = parent.Handle };
            var r = Calc.Run(new List<BlockInstance> { inner, parent }, s, o, 2);   // order must not matter
            Assert.Single(r.Counted);
            Assert.Empty(r.Checks);
            Assert.Equal("inside counted", r.Fate[inner.Key]);
        }

        [Fact]
        public void NestedInsideAListedBlockIsNotListedTwice()
        {
            var (s, o) = Base();
            var parent = F.B("FA-UNKNOWN", "L1");
            var inner = new BlockInstance { Handle = "I2", BlockName = "SMOKE-SYMBOL", Layer = "FA", ParentHandle = parent.Handle };
            var r = Calc.Run(new List<BlockInstance> { parent, inner }, s, o, 2);
            Assert.Equal(1, r.NotCountedDevices);
        }

        [Fact]
        public void NotFireAlarmIsExcludedNotChecked()
        {
            var (s, o) = Base();
            s.Mapping["FA-NOTE"] = DrawingSetup.NotFireAlarm;
            var r = Calc.Run(new List<BlockInstance> { F.B("FA-NOTE") }, s, o, 2);
            Assert.Single(r.Excluded);
            Assert.Empty(r.Checks);
        }

        [Fact]
        public void MInsertIsListed()
        {
            var (s, o) = Base();
            var m = F.B("SD", "L1"); m.IsMInsert = true;
            var r = Calc.Run(new List<BlockInstance> { m }, s, o, 2);
            Assert.Equal("minsert", Assert.Single(r.Checks).Kind);
        }

        [Fact]
        public void CircuitOnNoPanelAndOnTwoPanels()
        {
            var (s, o) = Base();
            s.Panels.Add(F.Panel("FACP-2", "N1-2"));     // N1-2 now matches FACP-1 (N1-*) and FACP-2
            var r = Calc.Run(new List<BlockInstance> { F.B("HS", "N1-2"), F.B("SD", "Z9") }, s, o, 2);
            Assert.Empty(r.Counted);
            Assert.Contains(r.Checks, c => c.Kind == "circuit on two panels" && c.Devices == 1);
            Assert.Contains(r.Checks, c => c.Kind == "circuit without panel" && c.Devices == 1);
            Assert.All(r.Panels, p => Assert.NotEqual(Status.Pass, p.Status));
        }

        [Fact]
        public void DuplicateDeviceRowIsNotUsable()
        {
            var (s, o) = Base();
            o.Devices.Add(F.Row("smoke", DeviceType.SlcDevice, 9, 9));
            var r = Calc.Run(new List<BlockInstance> { F.B("SD", "L1") }, s, o, 2);
            Assert.Empty(r.Counted);
            Assert.Contains("twice", Assert.Single(r.Checks).Text);
        }

        [Fact]
        public void InvariantOn500RandomDrawings()
        {
            var rnd = new Random(186);
            var names = new[] { "SD", "HS", "FA-UNKNOWN", "FA-NOTE", "FACADE", "DOOR", "*U3", "STROBE-W" };
            for (int run = 0; run < 500; run++)
            {
                var (s, o) = Base();
                s.Mapping["FA-NOTE"] = DrawingSetup.NotFireAlarm;
                s.Settings.IncludeNested = rnd.Next(2) == 0; s.Settings.IncludeXrefs = rnd.Next(2) == 0; s.Settings.IncludeOffFrozen = rnd.Next(2) == 0;
                var blocks = new List<BlockInstance>();
                int n = rnd.Next(0, 60);
                for (int i = 0; i < n; i++)
                {
                    var name = names[rnd.Next(names.Length)];
                    var b = new BlockInstance { Handle = "H" + run + "_" + i, BlockName = name, Layer = rnd.Next(3) == 0 ? "FA-DEV" : "0",
                        LayerFrozen = rnd.Next(10) == 0, InXref = rnd.Next(12) == 0, IsMInsert = rnd.Next(30) == 0, DynamicName = name == "*U3" && rnd.Next(2) == 0 ? "SD" : null };
                    var c = new[] { "L1", "N1-1", "n1-2", "", "Z9", null }[rnd.Next(6)];
                    if (c != null) b.Attributes.Add(new KeyValuePair<string, string>("CIRCUIT", c));
                    if (rnd.Next(8) == 0) b.XDataCircuit = "N1-1";
                    if (i > 0 && rnd.Next(5) == 0) b.ParentHandle = blocks[rnd.Next(i)].Handle;
                    if (rnd.Next(20) == 0 && i > 0) b.Handle = blocks[rnd.Next(i)].Handle;   // the same reference read twice
                    blocks.Add(b);
                }
                var r = Calc.Run(blocks, s, o, 2);
                // every candidate key has exactly one fate; counted + listed + excluded + inside = candidates
                var countedKeys = r.Counted.Select(c => c.Block.Key).ToList();
                Assert.Equal(countedKeys.Count, countedKeys.Distinct().Count());
                var checkKeys = r.Checks.SelectMany(c => c.Keys).ToList();
                Assert.Equal(checkKeys.Count, checkKeys.Distinct().Count());
                Assert.Empty(countedKeys.Intersect(checkKeys));
                Assert.Empty(r.Excluded.Select(b => b.Key).Intersect(countedKeys.Concat(checkKeys)));
                var cand = r.Fate.Keys.ToList();
                Assert.Equal(cand.Count, countedKeys.Count + checkKeys.Count + r.Excluded.Count + r.Fate.Values.Count(v => v.StartsWith("inside")));
                foreach (var k in countedKeys) Assert.Equal("counted", r.Fate[k]);
                foreach (var k in checkKeys) Assert.Equal("check", r.Fate[k]);
                // totals use only counted devices
                foreach (var p in r.Panels)
                {
                    var mine = r.Counted.Where(c => c.Panel == p.Panel.Name).ToList();
                    Assert.Equal(0.120 + mine.Sum(c => c.Row.StandbyMa.Value) / 1000.0, p.StandbyA, 9);
                    if (r.Checks.Count > 0) Assert.NotEqual(Status.Pass, p.Status);
                }
                // same drawing = same result
                var again = Calc.Run(blocks, s, o, 2);
                Assert.Equal(r.Panels.Select(p => p.RequiredAh), again.Panels.Select(p => p.RequiredAh));
                Assert.Equal(r.Checks.Select(c => c.Text), again.Checks.Select(c => c.Text));
            }
        }
    }
}
