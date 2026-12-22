using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Core.Tests;

/// <summary>
/// Fakes in the API's real shape (SPEC H0 as the XML documents it): a copy's GetMonitoredLinkElementIds() holds the LINK INSTANCE id,
/// never the source element id; level poses are ProjectElevation; grids are plan curves; fixtures are LocationPoint + Rotation.
/// </summary>
public sealed class World
{
    public CheckInput In { get; } = new CheckInput();
    long _next = 1000;
    int _uid;
    public string Uid(string p) => p + "-" + (++_uid).ToString("D6");
    public long NextId() => ++_next;

    public LinkDoc Link(string file, Xform t, bool loaded = true)
    {
        var l = new LinkDoc { Id = NextId(), UniqueId = Uid("link"), FileName = file, InstanceName = "1", Loaded = loaded, Total = t, Elements = loaded ? new List<Elem>() : null };
        In.Links[l.Id] = l;
        return l;
    }

    public Elem Src(LinkDoc l, Kind k, string name, Pose? p, string cat = "")
    {
        var e = new Elem { UniqueId = Uid("src"), Id = NextId(), Name = name, Kind = k, Pose = p, Category = cat };
        l.Elements!.Add(e);
        return e;
    }

    /// <summary>A copy placed exactly where the source sits now (host coordinates), watching link <paramref name="l"/>.</summary>
    public HostCopy CopyOf(LinkDoc l, Elem src, string? name = null)
    {
        var c = new HostCopy
        {
            UniqueId = Uid("host"), Id = NextId(), Name = name ?? src.Name, Kind = src.Kind, Category = src.Category,
            Pose = src.Pose!.In(l.Total!, src.Kind), MonitorsLink = true, LinkIds = new List<long> { l.Id },
        };
        In.Copies.Add(c);
        return c;
    }

    public CheckResult Run() => Checker.Run(In);

    /// <summary>Remember the run now (as Revit would after "Remember this run"), and use it as the last run from now on.
    /// confirm = the user pressed "Confirm first run" (all rows) before closing: only then do first-run proposals become stored pairs.</summary>
    public RunRecord Remember(bool confirm = true)
    {
        var res = Run();
        if (confirm) Checker.Confirm(res, null);
        var rec = RunRecord.From(res, "model-guid", "2026-12-22 06:00", "tester");
        var back = RunRecord.Parse(rec.Serialize());
        In.Last = back;
        return back;
    }

    public static Xform T(double deg, double e, double n, double z) => Xform.RotationZ(deg * Math.PI / 180, new Vec3(e, n, z));
}

public static class PoseEdit
{
    /// <summary>Replace a source's pose with one moved by a host-frame vector (and turned by deg about its own point for fixtures).</summary>
    public static void MoveInHost(this Elem e, LinkDoc l, Vec3 v, double turnDeg = 0)
    {
        var inv = l.Total!.Inverse();
        var lv = inv.OfVector(v);
        var p = e.Pose!;
        e.Pose = e.Kind switch
        {
            Kind.Level => Pose.Level(p.Elev + v.Z),
            Kind.Grid when p.Arc => Pose.ArcGrid(p.Center + lv, p.Radius, p.A + lv, p.B + lv),
            Kind.Grid => Pose.Line(p.A + lv, p.B + lv),
            Kind.Fixture => Pose.Fixture(p.Point + lv, p.Rot + turnDeg * Math.PI / 180),
            _ => p,
        };
    }

    /// <summary>Turn a straight grid about its midpoint (plan), in degrees counter-clockwise.</summary>
    public static void TurnGrid(this Elem e, double deg)
    {
        var p = e.Pose!;
        var m = (p.A + p.B) * 0.5;
        double c = Math.Cos(deg * Math.PI / 180), s = Math.Sin(deg * Math.PI / 180);
        Vec3 R(Vec3 q) { var d = q - m; return new Vec3(m.X + c * d.X - s * d.Y, m.Y + s * d.X + c * d.Y, q.Z); }
        e.Pose = Pose.Line(R(p.A), R(p.B));
    }
}
