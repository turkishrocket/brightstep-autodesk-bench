using System;
using System.Collections.Generic;
using System.Globalization;

namespace FireTruckTurning.Core
{
    public sealed class TurnSettings
    {
        /// <summary>Body outline every this many feet of travel (0 = start and end only).</summary>
        public double OutlineEveryFt = 20;
        /// <summary>Buffer added around the swept regions before the conflict test (feet).</summary>
        public double ClearanceFt = 0;
        /// <summary>Step override (feet); 0 = the default step.</summary>
        public double StepFt = 0;
    }

    public enum Verdict { Ok, Conflicts, CannotTurn, BadVehicle }

    public sealed class TurnOutcome
    {
        public List<CheckLine> Checks = new List<CheckLine>();
        public Truck Truck;
        public TrackResult Track;
        public Sweep Sweep;
        public ConflictResult Conflicts;
        public Verdict Verdict;
        /// <summary>The hero line: green, amber or red on the palette.</summary>
        public string Hero;
    }

    /// <summary>One turn: vehicle check, tracking, envelope and conflicts. Every update recomputes from these inputs.</summary>
    public static class Turn
    {
        public const string ModelNote = "Low-speed kinematic swept path. The front axle center follows the path you drew. Check the vehicle data against your fire department's sheet; the reviewer decides acceptance.";

        public static TurnOutcome Compute(Vehicle v, DrivePath path, IList<Obstacle> obstacles, TurnSettings st, bool metric)
        {
            var o = new TurnOutcome();
            o.Truck = VehicleCheck.Derive(v, o.Checks);
            if (o.Truck == null)
            {
                o.Verdict = Verdict.BadVehicle;
                o.Hero = "Fix the vehicle data first: " + FirstBlock(o.Checks);
                return o;
            }
            if (path == null || path.Length <= 0)
            {
                o.Verdict = Verdict.CannotTurn;
                o.Hero = "The path is empty: pick a polyline, line or arc for the front axle to follow.";
                return o;
            }
            o.Track = Tracker.Run(o.Truck, path, st.StepFt);
            o.Sweep = Envelope.Build(o.Truck, o.Track.Poses, st.OutlineEveryFt);
            o.Conflicts = Conflicts.Find(o.Sweep, obstacles ?? new List<Obstacle>(), Math.Max(0, st.ClearanceFt));
            int n = o.Conflicts.Conflicts.Count;
            if (!o.Track.Complete)
            {
                o.Verdict = Verdict.CannotTurn;
                o.Hero = o.Track.StopMessage(metric) + (n > 0 ? " " + Count(n) + " before it." : "");
            }
            else if (n > 0) { o.Verdict = Verdict.Conflicts; o.Hero = Count(n) + ": see the list."; }
            else { o.Verdict = Verdict.Ok; o.Hero = "Turn OK: no conflicts."; }
            return o;
        }

        static string Count(int n) => n == 1 ? "1 conflict" : n.ToString(CultureInfo.InvariantCulture) + " conflicts";

        static string FirstBlock(List<CheckLine> c)
        {
            foreach (var x in c) if (x.Blocks) return x.Text;
            return "";
        }

        /// <summary>Rows of the vehicle data table drawn in the drawing (label, value).</summary>
        public static List<string[]> TableRows(Vehicle v, Truck t, bool metric, string date)
        {
            string L(double ft) => Units.Show(ft, metric);
            string Deg(double r) => (r * 180 / Math.PI).ToString("0.0", CultureInfo.InvariantCulture) + "°";
            return new List<string[]>
            {
                new[] { "Vehicle", v.Name ?? "" },
                new[] { "Data source", v.Source ?? "" },
                new[] { "Wheelbase", L(t.L) },
                new[] { "Front overhang", L(t.FOH) },
                new[] { "Rear overhang", L(t.ROH) },
                new[] { "Width (widest)", L(t.W) },
                new[] { "Front tire width (outside)", L(t.Wf) },
                new[] { "Rear tire width (outside)", L(t.Wr) },
                new[] { "Turn input used", v.Drive == "angle" ? "tire angle" : "curb-to-curb" },
                new[] { "Curb-to-curb L / R", L(t.CurbToCurb(true)) + " / " + L(t.CurbToCurb(false)) },
                new[] { "Wall-to-wall L / R", L(t.WallToWall(true)) + " / " + L(t.WallToWall(false)) },
                new[] { "Inside radius L / R", L(t.Inside(true)) + " / " + L(t.Inside(false)) },
                new[] { "Max steer (bicycle) L / R", Deg(t.MaxLeft) + " / " + Deg(t.MaxRight) },
                new[] { "Model", ModelNote },
                new[] { "Date", date ?? "" },
            };
        }
    }
}
