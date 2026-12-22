using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CopyMonitorCheck.Core
{
    public enum Kind { Level, Grid, Fixture, Other }
    /// <summary>FirstRun: no stored pair yet; the proposed pair and its numbers are shown unconfirmed. Never OK, never Changed.</summary>
    public enum Status { Ok, Changed, Check, FirstRun }
    public enum PairedBy { None, LastRun, Exact, Name, Local }

    /// <summary>
    /// Where an element sits, in decimal feet and radians, in its own document's internal coordinates.
    /// Level: <see cref="Elev"/> (Level.ProjectElevation). Grid: line A-B, or arc (Center, Radius, ends A and B); plan only (X, Y).
    /// Fixture: LocationPoint.Point and LocationPoint.Rotation.
    /// </summary>
    public sealed class Pose
    {
        public double Elev { get; private set; }
        public Vec3 A { get; private set; }
        public Vec3 B { get; private set; }
        public bool Arc { get; private set; }
        public Vec3 Center { get; private set; }
        public double Radius { get; private set; }
        public Vec3 Point { get; private set; }
        public double Rot { get; private set; }

        public static Pose Level(double elev) => new Pose { Elev = elev };
        public static Pose Line(Vec3 a, Vec3 b) => new Pose { A = a, B = b };
        public static Pose ArcGrid(Vec3 center, double radius, Vec3 a, Vec3 b) => new Pose { Arc = true, Center = center, Radius = radius, A = a, B = b };
        public static Pose Fixture(Vec3 p, double rotRad) => new Pose { Point = p, Rot = rotRad };

        /// <summary>The same pose seen in the host: link internal -> host internal by the link instance's total transform.</summary>
        public Pose In(Xform t, Kind k)
        {
            switch (k)
            {
                case Kind.Level: return Level(t.OfPoint(new Vec3(0, 0, Elev)).Z);
                case Kind.Grid: return Arc ? ArcGrid(t.OfPoint(Center), Radius, t.OfPoint(A), t.OfPoint(B)) : Line(t.OfPoint(A), t.OfPoint(B));
                case Kind.Fixture: return Fixture(t.OfPoint(Point), Rot + t.AngleZ);
                default: return this;
            }
        }

        /// <summary>Numbers for the run record. Level [elev]; line [ax, ay, bx, by]; arc [cx, cy, r, ax, ay, bx, by]; fixture [x, y, z, rot rad].</summary>
        public double[] ToArray(Kind k) => k == Kind.Level ? new[] { Elev }
            : k == Kind.Grid ? (Arc ? new[] { Center.X, Center.Y, Radius, A.X, A.Y, B.X, B.Y } : new[] { A.X, A.Y, B.X, B.Y })
            : k == Kind.Fixture ? new[] { Point.X, Point.Y, Point.Z, Rot } : new double[0];

        public static Pose? FromArray(Kind k, double[] a)
        {
            if (k == Kind.Level && a.Length == 1) return Level(a[0]);
            if (k == Kind.Grid && a.Length == 4) return Line(new Vec3(a[0], a[1], 0), new Vec3(a[2], a[3], 0));
            if (k == Kind.Grid && a.Length == 7) return ArcGrid(new Vec3(a[0], a[1], 0), a[2], new Vec3(a[3], a[4], 0), new Vec3(a[5], a[6], 0));
            if (k == Kind.Fixture && a.Length == 4) return Fixture(new Vec3(a[0], a[1], a[2]), a[3]);
            return null;
        }
    }

    /// <summary>One element (a host copy, a link element or a local element). Identity is the UniqueId, never the bare id.</summary>
    public class Elem
    {
        public string UniqueId { get; set; } = "";
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public Kind Kind { get; set; }
        /// <summary>Fixtures: the category (as the Revit layer names it, e.g. the category id). Candidates must match it.</summary>
        public string Category { get; set; } = "";
        /// <summary>Null = geometry could not be read (the row is a Check).</summary>
        public Pose? Pose { get; set; }
    }

    /// <summary>A host element with IsMonitoringLinkElement() or IsMonitoringLocalElement() true, as the API gives it.</summary>
    public sealed class HostCopy : Elem
    {
        public bool MonitorsLink { get; set; }
        /// <summary>GetMonitoredLinkElementIds(): per the API XML, the ids of link INSTANCES (not source elements).</summary>
        public List<long> LinkIds { get; set; } = new List<long>();
        public bool MonitorsLocal { get; set; }
        public List<long> LocalIds { get; set; } = new List<long>();
        /// <summary>A segment of a MultiSegmentGrid, or the MultiSegmentGrid itself.</summary>
        public bool MultiSegment { get; set; }
        /// <summary>A hosted fixture whose host is gone.</summary>
        public bool HostGone { get; set; }
    }

    /// <summary>One RevitLinkInstance of the host, keyed by its host element id.</summary>
    public sealed class LinkDoc
    {
        public long Id { get; set; }
        public string UniqueId { get; set; } = "";
        public string FileName { get; set; } = "";
        public string InstanceName { get; set; } = "";
        public bool Nested { get; set; }
        /// <summary>GetLinkDocument() returned a document.</summary>
        public bool Loaded { get; set; }
        /// <summary>GetLinkedFileStatus() text, shown in Details.</summary>
        public string State { get; set; } = "";
        public Xform? Total { get; set; }
        /// <summary>Levels, grids and fixtures read from the link document (link internal coordinates). Null = not read.</summary>
        public List<Elem>? Elements { get; set; }
        public string ReadError { get; set; } = "";
    }

    public sealed class CheckInput
    {
        public List<HostCopy> Copies { get; set; } = new List<HostCopy>();
        public Dictionary<long, LinkDoc> Links { get; set; } = new Dictionary<long, LinkDoc>();
        /// <summary>Host elements a local monitor may point at, by element id.</summary>
        public Dictionary<long, Elem> Local { get; set; } = new Dictionary<long, Elem>();
        public double TolFt { get; set; } = Tolerances.DefaultDistanceFt;
        public double TolDeg { get; set; } = Tolerances.DefaultAngleDeg;
        public LengthUnit Unit { get; set; } = LengthUnit.Feet;
        /// <summary>The remembered run of THIS model (the caller already dropped a record of another model).</summary>
        public RunRecord? Last { get; set; }
        /// <summary>Host elements named in the remembered run that still exist: UniqueId -> current name.</summary>
        public Dictionary<string, string> StillHere { get; set; } = new Dictionary<string, string>();
    }

    public static class Tolerances
    {
        /// <summary>1 mm in feet (exact: 1 / 304.8).</summary>
        public const double DefaultDistanceFt = 1.0 / 304.8;
        public const double DefaultAngleDeg = 0.01;
        /// <summary>Step 3: a second candidate within this many tolerances makes the match not unique.</summary>
        public const double UniqueFactor = 10.0;
    }

    public sealed class Row
    {
        public Status Status { get; set; }
        public Kind Kind { get; set; }
        public bool Local { get; set; }
        public string HostUid { get; set; } = "";
        public long HostId { get; set; }
        public string HostName { get; set; } = "";
        public string LinkUid { get; set; } = "";
        public string LinkFile { get; set; } = "";
        public string LinkInstance { get; set; } = "";
        public long LinkId { get; set; }
        public string SourceUid { get; set; } = "";
        public string SourceName { get; set; } = "";
        public PairedBy PairedBy { get; set; }
        public string Code { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Note { get; set; } = "";
        public string Details { get; set; } = "";
        /// <summary>Drift in host coordinates: project east, project north, up; turn in degrees (+ = counter-clockwise); arc radius change. Null = not measured.</summary>
        public double? East { get; set; }
        public double? North { get; set; }
        public double? Up { get; set; }
        public double? TurnDeg { get; set; }
        public double? RadiusChange { get; set; }
        public string OldName { get; set; } = "";
        public string NewName { get; set; } = "";
        public Pose? CopyPose { get; set; }
        /// <summary>The source's pose in host coordinates (when paired and read).</summary>
        public Pose? SourcePose { get; set; }
        /// <summary>A pair from the remembered run that this run could not use (link unloaded ...): kept in the next record.</summary>
        public string KeptSourceUid { get; set; } = "";
        /// <summary>A First run row the user confirmed: its proposed pair is stored with the run (the only way a guess becomes a stored pair).</summary>
        public bool Confirmed { get; set; }
        public bool HasNumbers => East.HasValue || North.HasValue || Up.HasValue || TurnDeg.HasValue || RadiusChange.HasValue;
    }

    public sealed class NotCopied
    {
        public string LinkUid { get; set; } = "";
        public string LinkFile { get; set; } = "";
        public string LinkInstance { get; set; } = "";
        public string SourceUid { get; set; } = "";
        public Kind Kind { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class CheckResult
    {
        public List<Row> Rows { get; } = new List<Row>();
        public List<NotCopied> NotCopied { get; } = new List<NotCopied>();
        public int LinksRead { get; set; }
        public double TolFt { get; set; }
        public double TolDeg { get; set; }
        public LengthUnit Unit { get; set; }
        public int Count(Status s) => Rows.Count(r => r.Status == s);
    }

    internal static class Num
    {
        public static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
