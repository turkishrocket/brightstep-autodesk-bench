using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireAlarmCalcs.Core;
using Xunit;

namespace FireAlarmCalcs.Core.Tests
{
    /// <summary>QA pre-host r2 M1: impossible voltages (decimal slips) never give a PASS.</summary>
    public class FixR2Tests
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

        [Fact]
        public void CleanSpecStillPasses()
        {
            var (b, s, o) = Spec(); var r = Calc.Run(b, s, o, 2);
            Assert.Equal(Status.Pass, r.Panels[0].Status); Assert.Equal(Status.Pass, r.Nacs.Single().Status);
        }

        [Fact]
        public void QaU29MinVoltHalfAVoltIsNotPass()
        {
            var (b, s, o) = Spec(); o.Devices[1].MinVolts = 0.5;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r)); Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            Assert.Contains(r.Checks, c => c.Text.Contains("below 8 V"));
        }

        [Fact]
        public void QaU30StartVolt590IsNotPass()
        {
            var (b, s, o) = Spec(); s.Panels[0].NacStartVolts = 590;
            var r = Calc.Run(b, s, o, 2);
            Assert.False(AnyPass(r)); Assert.Equal(Status.Incomplete, r.Panels[0].Status);
            Assert.Contains(r.Checks, c => c.Text.Contains("above 30 V"));
        }

        [Fact]
        public void OfficeTableWithImpossibleMinVoltIsNotSaved()
        {
            var (_, _, o) = Spec(); o.Devices[1].MinVolts = 1.6;
            using var ms = new MemoryStream();
            var p = JsonFile.SaveOffice(o, ms);
            Assert.NotNull(p); Assert.Contains(p, x => x.Contains("HornStrobe") && x.Contains("below 8 V"));
        }

        [Fact]
        public void RangeEdges()
        {
            Assert.Null(Ranges.MinVolts(8)); Assert.Null(Ranges.MinVolts(33)); Assert.NotNull(Ranges.MinVolts(7.99)); Assert.NotNull(Ranges.MinVolts(33.01));
            Assert.Null(Ranges.StartVolts(16)); Assert.Null(Ranges.StartVolts(30)); Assert.NotNull(Ranges.StartVolts(15.99)); Assert.NotNull(Ranges.StartVolts(30.01));
            Assert.NotNull(Ranges.MinVolts(double.NaN)); Assert.NotNull(Ranges.StartVolts(double.PositiveInfinity));
        }

        /// <summary>Fuzz: 500 drawings with a random min V and start V in 0..600 (decimal slips included). Any value outside our
        /// bounds, or min V not below start V, must never PASS; inside both with min below start, the NAC is judged on its drop.</summary>
        [Fact]
        public void FuzzVoltagesNeverFlatter()
        {
            var rnd = new Random(2026122003);
            var slips = new double[] { 0.5, 1.6, 2.04, 16, 20.4, 24, 27.3, 33, 160, 204, 590, 600, 7.9, 8, 30, 30.1, 16.0, 15.9 };
            int outOfRange = 0, inRangePass = 0;
            for (int k = 0; k < 500; k++)
            {
                var (b, s, o) = Spec();
                double minV = k % 2 == 0 ? slips[rnd.Next(slips.Length)] : Math.Round(rnd.NextDouble() * 600, 2);
                double startV = k % 3 == 0 ? slips[rnd.Next(slips.Length)] : Math.Round(rnd.NextDouble() * 40, 2);
                o.Devices[1].MinVolts = minV; s.Panels[0].NacStartVolts = startV;
                var r = Calc.Run(b, s, o, 2);
                var nac = r.Nacs.SingleOrDefault(); // a refused device row leaves no NAC row (its devices are a Check)
                bool bad = Ranges.MinVolts(minV) != null || Ranges.StartVolts(startV) != null || minV >= startV;
                if (bad) { outOfRange++; Assert.False(AnyPass(r), "run " + k + " min " + minV + " start " + startV + " gave a PASS"); }
                else if (nac != null && nac.Status == Status.Pass) { inRangePass++; Assert.True(nac.EndV >= minV - 1e-9, "run " + k); }
            }
            Assert.True(outOfRange > 300, "fuzz must hit out-of-range values: " + outOfRange);
            Assert.True(inRangePass > 0, "fuzz must also hit real passes: " + inRangePass);
        }
    }
}
