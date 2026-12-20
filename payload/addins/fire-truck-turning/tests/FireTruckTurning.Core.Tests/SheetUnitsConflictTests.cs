using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using FireTruckTurning.Core;
using Xunit;
using Xunit.Abstractions;

namespace FireTruckTurning.Core.Tests
{
    public class SheetTests
    {
        readonly ITestOutputHelper _out;
        public SheetTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void CurbToCurbInputReproducesItself()
        {
            foreach (var c in new[] { 30.0, 36.24, 38.70, 45.5, 60 })
            {
                var t = T.Truck(T.Plain(c, c + 1));
                Assert.True(Math.Abs(t.CurbToCurb(true) - c) < 0.01 / 12);
                Assert.True(Math.Abs(t.CurbToCurb(false) - (c + 1)) < 0.01 / 12);
            }
        }

        /// <summary>Charlotte NC sheet (Rev 03/30/2023): WB 250 in, curb-to-curb L 36.24 / R 38.70 ft, wall-to-wall L 40.07 /
        /// R 42.31 ft, bumper width 104.4 in. Overhang and tire widths are our example values (not on the sheet).
        /// Golden numbers frozen 20 Dec 2026 from this build.</summary>
        [Fact]
        public void CharlotteGoldenNumbers()
        {
            var checks = new List<CheckLine>();
            var t = VehicleCheck.Derive(Vehicle.Example(), checks);
            Assert.NotNull(t);
            foreach (var c in checks) _out.WriteLine(c.ToString());
            _out.WriteLine($"RrL {t.RrLeft:0.0000} RrR {t.RrRight:0.0000} maxL {t.MaxLeft * 180 / Math.PI:0.0000} maxR {t.MaxRight * 180 / Math.PI:0.0000} wallL {t.WallToWall(true):0.0000} wallR {t.WallToWall(false):0.0000} inL {t.Inside(true):0.0000} inR {t.Inside(false):0.0000}");
            Assert.Equal(36.24, t.CurbToCurb(true), 4);
            Assert.Equal(38.70, t.CurbToCurb(false), 4);
            // Closed form by hand: Rr = sqrt(C^2 - L^2) - Wf/2, L = 250/12, Wf = 8 ft.
            double L = 250.0 / 12;
            Assert.Equal(Math.Sqrt(36.24 * 36.24 - L * L) - 4, t.RrLeft, 9);
            Assert.Equal(Math.Atan(L / t.RrLeft), t.MaxLeft, 12);
            // Wall-to-wall with the example 69 in front overhang lands within 0.25 ft of the sheet on both sides.
            Assert.InRange(t.WallToWall(true), 40.07 - 0.25, 40.07 + 0.25);
            Assert.InRange(t.WallToWall(false), 42.31 - 0.25, 42.31 + 0.25);
            // The sheet's angles (33.5 / 31.0) disagree with its curb-to-curb under the bicycle model: a note, never a block.
            Assert.Contains(checks, c => !c.Blocks && c.Text.Contains("disagree"));
            Assert.DoesNotContain(checks, c => c.Blocks);
        }

        [Fact]
        public void AngleDriveUsesTheAngle()
        {
            var v = T.Plain(); v.AngleLeft = 35; v.AngleRight = 35; v.Drive = "angle";
            var t = T.Truck(v);
            double tf = 8 - 1;
            Assert.Equal(20 / Math.Tan(35 * Math.PI / 180) - tf / 2, t.RrLeft, 9);
        }

        [Fact]
        public void InchesTypedAsFeetAndTheReverseAreChecks()
        {
            var v = T.Plain(); v.Wheelbase = new Length(250, "ft");
            var c = new List<CheckLine>();
            Assert.Null(VehicleCheck.Derive(v, c));
            Assert.Contains(c, x => x.Blocks && x.Text.Contains("Wheelbase") && x.Text.Contains("inches or feet"));
            v = T.Plain(); v.CurbLeft = new Length(36.24, "in"); c.Clear();
            Assert.Null(VehicleCheck.Derive(v, c));
            Assert.Contains(c, x => x.Blocks && x.Text.Contains("Curb-to-curb left"));
            v = T.Plain(); v.BodyWidth = new Length(102, "ft"); c.Clear();
            Assert.Null(VehicleCheck.Derive(v, c));
            v = T.Plain(); v.BodyWidth = new Length(2590, "mm"); c.Clear();
            Assert.NotNull(VehicleCheck.Derive(v, c));
            v = T.Plain(); v.Wheelbase = new Length(6.35, "m"); c.Clear();
            Assert.NotNull(VehicleCheck.Derive(v, c));
            v = T.Plain(); v.AngleLeft = 0.58; c.Clear(); // radians typed as degrees
            Assert.Null(VehicleCheck.Derive(v, c));
        }

        [Fact]
        public void EmptyRequiredFieldsBlock()
        {
            var v = T.Plain(); v.CurbLeft = Length.None;
            var c = new List<CheckLine>();
            Assert.Null(VehicleCheck.Derive(v, c));
            Assert.Contains(c, x => x.Blocks && x.Text.Contains("left is empty"));
            v = T.Plain(); v.FrontOverhang = Length.None; c.Clear();
            Assert.Null(VehicleCheck.Derive(v, c));
        }

        [Fact]
        public void TurnCentreUnderTheTruckBlocks()
        {
            var v = T.Plain(21, 21); // sqrt(21^2-20^2)=6.4 - 4 = 2.4 ft < half rear width 4
            var c = new List<CheckLine>();
            Assert.Null(VehicleCheck.Derive(v, c));
            Assert.Contains(c, x => x.Text.Contains("turn center under the truck"));
        }

        [Fact]
        public void JsonRoundTripAndStrictReader()
        {
            var v = Vehicle.Example();
            v.Name = "Ladder \"1\" \\ test\nline";
            string j = VehicleJson.WriteArray(new[] { v.ToMap(), Vehicle.Example().ToMap() });
            var maps = VehicleJson.ReadArray(j);
            Assert.Equal(2, maps.Count);
            var err = new List<string>();
            var back = Vehicle.FromMap(maps[0], err);
            Assert.Empty(err);
            Assert.Equal(v.Name, back.Name);
            Assert.Equal(v.ToJson(), back.ToJson());
            Assert.Throws<FormatException>(() => VehicleJson.ReadArray("[{\"a\": 1}]"));
            Assert.Throws<FormatException>(() => VehicleJson.ReadArray("[{\"a\": \"1\"}] x"));
            Assert.Throws<FormatException>(() => VehicleJson.ReadArray("[{\"a\": \"1\", \"a\": \"2\"}]"));
            var m = maps[0]; m["wheelbase"] = "250 inches";
            Assert.Null(Vehicle.FromMap(m, err));
            Assert.Contains(err, e => e.Contains("wheelbase"));
            err.Clear(); m["wheelbase"] = "250 in"; m["color"] = "red";
            Assert.Null(Vehicle.FromMap(m, err));
        }
    }

    public class UnitsTests
    {
        [Theory]
        [InlineData(1, 1.0 / 12)]
        [InlineData(2, 1.0)]
        [InlineData(21, 1200.0 / 3937.0 / 0.3048)]
        [InlineData(4, 1 / 304.8)]
        [InlineData(5, 1 / 30.48)]
        [InlineData(6, 1 / 0.3048)]
        public void DrawingUnits(int code, double ftPer)
        {
            Assert.Equal(ftPer, Units.FeetPerDrawingUnit(code), 12);
            Assert.True(Units.Known(code));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(7)]
        [InlineData(14)]
        [InlineData(99)]
        public void UnitlessAndOddUnitsRefuse(int code)
        {
            Assert.True(double.IsNaN(Units.FeetPerDrawingUnit(code)));
            Assert.False(Units.Known(code));
        }

        [Fact]
        public void EveryUnitWord()
        {
            var want = new Dictionary<string, double> { ["in"] = 1.0 / 12, ["ft"] = 1, ["mm"] = 1 / 304.8, ["cm"] = 1 / 30.48, ["m"] = 1 / 0.3048 };
            Assert.Equal(want.Keys.OrderBy(k => k), Units.LengthWords.OrderBy(k => k));
            foreach (var kv in want)
            {
                Assert.True(Length.TryParse("12.5 " + kv.Key, out var l));
                Assert.Equal(12.5 * kv.Value, l.Feet, 12);
                Assert.Equal("12.5 " + kv.Key, l.ToString());
            }
            foreach (var bad in new[] { "12.5 inch", "12.5in", "12.5  in", "12,5 in", "in", "12.5 IN", "1e3 in", "NaN in", "12.5 ft ft" })
                Assert.False(Length.TryParse(bad, out _), bad);
            Assert.True(Length.TryParse("", out var e)); Assert.False(e.IsSet);
        }

        [Fact]
        public void Stations()
        {
            Assert.Equal("1+24", Units.Station(124.9, false));
            Assert.Equal("0+05", Units.Station(5, false));
            Assert.Equal("12+00", Units.Station(1200, false));
            Assert.Equal("0+124", Units.Station(124 * Units.FtPerM, true));
            Assert.Equal("1+050", Units.Station(1050 * Units.FtPerM + 0.1, true));
            Assert.Equal("10.00 ft", Units.Show(10, false));
            Assert.Equal("3.05 m", Units.Show(10, true));
        }
    }

    public class ConflictTests
    {
        static (Truck t, Sweep sw) StraightSweep()
        {
            var t = T.Truck(T.Plain());
            var r = Tracker.Run(t, T.Straight(100));
            return (t, Envelope.Build(t, r.Poses, 20));
        }

        static Obstacle Line(ObstacleKind k, double y, string id = "A", double x0 = 40, double x1 = 60) =>
            new Obstacle { Id = id, Layer = "L", Kind = k, Points = { new V2(x0, y), new V2(x1, y) } };

        [Fact]
        public void CurbCrossingTheTiresByHalfAFoot()
        {
            var (t, sw) = StraightSweep();
            // Tire area outer edge at y = Wf/2 = 4 (front) or Wr/2 = 4 (rear). A curb across the path at x = 50 from
            // y = 3.5 outward: inside the right... use a line perpendicular entering 0.5 ft.
            var ob = new Obstacle { Id = "C1", Layer = "CURB", Kind = ObstacleKind.Curb, Points = { new V2(50, 3.5), new V2(50, 10) } };
            var res = Conflicts.Find(sw, new[] { ob }, 0);
            Assert.Single(res.Conflicts);
            Assert.InRange(res.Conflicts[0].Depth, 0.49, 0.51);
        }

        [Fact]
        public void CurbJustOutsideIsClearAndAClearanceTurnsItIntoAConflict()
        {
            var (t, sw) = StraightSweep();
            var ob = Line(ObstacleKind.Curb, 4 + 0.01 + Envelope.PadFt);
            var res = Conflicts.Find(sw, new[] { ob }, 0);
            Assert.Empty(res.Conflicts);
            Assert.Single(res.Near);
            Assert.InRange(res.Near[0].Clearance, 0.0095, 0.0105);
            Assert.Single(Conflicts.Find(sw, new[] { ob }, 0.02).Conflicts);
        }

        [Fact]
        public void BodyOverhangCrossesCurbButNotWall()
        {
            var (t, sw) = StraightSweep();
            // Between tire edge (4) and body edge (4.25).
            double y = 4.15;
            Assert.Empty(Conflicts.Find(sw, new[] { Line(ObstacleKind.Curb, y) }, 0).Conflicts);
            var w = Conflicts.Find(sw, new[] { Line(ObstacleKind.Wall, y) }, 0);
            Assert.Single(w.Conflicts);
            Assert.InRange(w.Conflicts[0].Depth, 0.10 - 0.01, 0.10 + 0.01 + Envelope.PadFt);
        }

        [Fact]
        public void OneFootBufferCatchesTheHalfFootClearCase()
        {
            var (t, sw) = StraightSweep();
            var ob = Line(ObstacleKind.Wall, t.W / 2 + 0.5);
            Assert.Empty(Conflicts.Find(sw, new[] { ob }, 0).Conflicts);
            var res = Conflicts.Find(sw, new[] { ob }, 1.0);
            Assert.Single(res.Conflicts);
            Assert.InRange(res.Conflicts[0].Depth, 0.49, 0.51 + Envelope.PadFt);
        }

        [Fact]
        public void ClosedObstacleOverlapAndStationRange()
        {
            var (t, sw) = StraightSweep();
            var post = new Obstacle { Id = "P", Layer = "POST", Kind = ObstacleKind.Wall, Closed = true, Points = { new V2(30, 3), new V2(31, 3), new V2(31, 6), new V2(30, 6) } };
            var res = Conflicts.Find(sw, new[] { post }, 0);
            Assert.Single(res.Conflicts);
            var c = res.Conflicts[0];
            Assert.NotEmpty(c.Overlap);
            Assert.InRange(c.Depth, 1.25 - 0.01, 1.25 + 0.01 + Envelope.PadFt);
            // The body front reaches x=30 when F is at 30 - FOH = 24; the rear leaves x = 31 when F = 31 + L + ROH = 61.
            Assert.InRange(c.S0, 24 - 1.0, 24 + 0.01);
            Assert.InRange(c.S1, 61 - 0.01, 61 + 1.0);
        }

        [Fact]
        public void ObstacleFullyInsideIsListed()
        {
            var (t, sw) = StraightSweep();
            var res = Conflicts.Find(sw, new[] { Line(ObstacleKind.Curb, 0, "IN", 40, 41) }, 0);
            Assert.Single(res.Conflicts);
        }
    }
}
