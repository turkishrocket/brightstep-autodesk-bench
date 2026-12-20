using System;
using System.Collections.Generic;
using System.Globalization;

namespace FireTruckTurning.Core
{
    public struct Pose
    {
        /// <summary>Distance of the front axle centre along the path (feet).</summary>
        public double S;
        public V2 F, R;
        /// <summary>Unit heading, rear axle to front axle.</summary>
        public V2 H;
        /// <summary>Bicycle steer angle at this pose, radians, + = left.</summary>
        public double Delta;
    }

    public sealed class TrackResult
    {
        public readonly List<Pose> Poses = new List<Pose>();
        /// <summary>True when the truck drove the whole path.</summary>
        public bool Complete;
        /// <summary>When not complete: the path distance where steering ran out, the angle needed and the side's lock.</summary>
        public double StopS = double.NaN, NeedDeg = double.NaN, MaxDeg = double.NaN;
        public bool StopLeft;
        public string StopMessage(bool metric) => Complete ? null :
            "Truck cannot steer this tight at station " + Units.Station(StopS, metric) + ": needs " +
            NeedDeg.ToString("0.0", CultureInfo.InvariantCulture) + "°, max " + MaxDeg.ToString("0.0", CultureInfo.InvariantCulture) +
            "° (" + (StopLeft ? "left" : "right") + "). Nothing is drawn past this point.";
    }

    /// <summary>Low-speed kinematic (bicycle) tracker: the front axle centre follows the path, the rear axle centre
    /// follows as a tractrix. Between samples the front axle moves along the chord and the rear axle's heading is
    /// updated with the exact tractrix solution for straight motion, so |F - R| = L holds exactly at every step.</summary>
    public static class Tracker
    {
        /// <summary>Lock tolerance for numeric noise only (degrees).</summary>
        public const double LockTolDeg = 0.01;

        public static double DefaultStep(Truck t, double pathLen) => Math.Min(Math.Min(t.L / 400, 0.25 / 12), pathLen / 2000);

        public static TrackResult Run(Truck t, DrivePath path, double ds = 0)
        {
            var res = new TrackResult();
            if (path.Length <= 0) { res.Complete = true; return res; }
            if (ds <= 0) ds = DefaultStep(t, path.Length);
            var stations = Stations(path, ds);
            double L = t.L;
            var F = path.PointAt(0);
            var h = path.TangentAt(0);
            var R = F - h * L;
            res.Poses.Add(new Pose { S = 0, F = F, R = R, H = h, Delta = 0 });
            for (int k = 1; k < stations.Count; k++)
            {
                double s = stations[k];
                var F1 = path.PointAt(s);
                var chord = F1 - F;
                double d = chord.Len;
                V2 h1 = h;
                if (d > 0)
                {
                    var u = chord * (1 / d);
                    double a0 = Math.Atan2(V2.Cross(u, h), V2.Dot(u, h));
                    double a1;
                    if (Math.Abs(a0) >= Math.PI / 2 - 1e-9) a1 = a0; // driving sideways or backwards: caught below as over-steer
                    else a1 = 2 * Math.Atan(Math.Tan(a0 / 2) * Math.Exp(-d / L));
                    double c = Math.Cos(a1), sn = Math.Sin(a1);
                    h1 = new V2(u.X * c - u.Y * sn, u.X * sn + u.Y * c);
                }
                var tan = path.TangentAt(s);
                double delta = Math.Atan2(V2.Cross(h1, tan), V2.Dot(h1, tan));
                bool left = delta > 0;
                double max = t.MaxFor(left);
                if (Math.Abs(delta) > max + LockTolDeg * Math.PI / 180)
                {
                    res.StopS = s; res.StopLeft = left;
                    res.NeedDeg = Math.Abs(delta) * 180 / Math.PI; res.MaxDeg = max * 180 / Math.PI;
                    return res;
                }
                F = F1; h = h1; R = F - h * L;
                res.Poses.Add(new Pose { S = s, F = F, R = R, H = h, Delta = delta });
            }
            res.Complete = true;
            return res;
        }

        /// <summary>Stations every ds or less, every joint included exactly (a corner is met where it is).</summary>
        static List<double> Stations(DrivePath p, double ds)
        {
            var r = new List<double> { 0 };
            var joints = new List<double>(p.Joints) { p.Length };
            double prev = 0;
            foreach (double j in joints)
            {
                if (j <= prev + 1e-12) continue;
                int n = Math.Max(1, (int)Math.Ceiling((j - prev) / ds - 1e-9));
                for (int i = 1; i <= n; i++) r.Add(i == n ? j : prev + (j - prev) * i / n);
                prev = j;
            }
            return r;
        }
    }
}
