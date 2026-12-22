using CopyMonitorCheck.Core;
using Xunit.Abstractions;

namespace CopyMonitorCheck.Core.Tests;

/// <summary>
/// SPEC invariants 1-2 (builder's copy; QA keeps its own Python oracle). The generator knows the true source of every copy and the
/// host-frame move it applied, so expected numbers come from the perturbation itself, not from Drift. Never a wrong pair; numbers to 1e-6.
/// Seed sets: 3 fixed fresh sets (chosen 22 Dec, never tuned) plus one clock seed printed per run.
/// </summary>
public class FuzzTests
{
    readonly ITestOutputHelper _out;
    public FuzzTests(ITestOutputHelper o) { _out = o; }

    /// <summary>|expected - actual| <= 1e-6 (xUnit's precision overload rounds both sides and flakes at a rounding boundary).</summary>
    static void Near(double expected, double actual) => Assert.True(Math.Abs(expected - actual) <= 1e-6, $"expected {expected:R}, got {actual:R}");

    sealed class Truth { public Elem? Src; public bool Deleted; public double E, N, Up, Turn; public bool Moved, Renamed, Dup; public Kind Kind; }

    /// <summary>CMC_SEED_RANGE="start:count" (QA, fresh seeds) replaces the fixed sets.</summary>
    public static IEnumerable<object[]> Seeds()
    {
        var env = Environment.GetEnvironmentVariable("CMC_SEED_RANGE");
        if (!string.IsNullOrEmpty(env) && env.Split(':') is var p && p.Length == 2 && int.TryParse(p[0], out var a) && int.TryParse(p[1], out var n))
            return Enumerable.Range(a, n).Select(k => new object[] { k });
        return new[] { new object[] { 61_403 }, new object[] { 144_919 }, new object[] { 273_557 }, new object[] { Environment.TickCount & 0x7fffffff } };
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Fuzz_no_OK_without_a_stored_pair_and_no_wrong_stored_pair(int seed)
    {
        _out.WriteLine("seed " + seed);
        var rnd = new Random(seed);
        
        int cases = 0, wrong = 0, checks = 0, firstRun = 0, wrongProposals = 0; var perKind = new Dictionary<Kind, (int all, int check)>();
        for (int run = 0; run < 450; run++)
        {
            var w = new World();
            var T = World.T(rnd.NextDouble() * 360 - 180, (rnd.NextDouble() * 2 - 1) * 5e6, (rnd.NextDouble() * 2 - 1) * 5e6, (rnd.NextDouble() * 2 - 1) * 50);
            var l = w.Link("Arch" + run + ".rvt", T);
            var truth = new Dictionary<string, Truth>();
            int nameNo = 0; string Fresh(string p) => p + "#" + (++nameNo);
            // Sources: levels at distinct elevations, straight grids both ways, a few arcs, fixtures on a 2 ft grid.
            var src = new List<Elem>();
            double z = 0;
            for (int k = 0; k < 6; k++) { z += 3 + rnd.NextDouble() * 10; src.Add(w.Src(l, Kind.Level, "Level " + k, Pose.Level(z))); }
            for (int k = 0; k < 5; k++) { double x = k * (15 + rnd.NextDouble() * 10); src.Add(w.Src(l, Kind.Grid, ((char)('A' + k)).ToString(), Pose.Line(new Vec3(x, -10, 0), new Vec3(x, 120, 0)))); }
            for (int k = 0; k < 4; k++) { double y = k * (17 + rnd.NextDouble() * 10); src.Add(w.Src(l, Kind.Grid, (k + 1).ToString(), Pose.Line(new Vec3(-10, y, 0), new Vec3(150, y, 0)))); }
            src.Add(w.Src(l, Kind.Grid, "R1", Pose.ArcGrid(new Vec3(300, 300, 0), 40, new Vec3(340, 300, 0), new Vec3(300, 340, 0))));
            for (int k = 0; k < 12; k++) src.Add(w.Src(l, Kind.Fixture, "Light", Pose.Fixture(new Vec3(2 * k, 4, 9), rnd.Next(4) * Math.PI / 2), "Lighting Fixtures"));
            // Copies of ~85 %.
            foreach (var s in src)
                if (rnd.NextDouble() < 0.85) { var c = w.CopyOf(l, s); truth[c.UniqueId] = new Truth { Src = s, Kind = s.Kind }; }
            bool stored = rnd.NextDouble() < 0.5;
            if (stored) w.Remember();
            // Perturb.
            foreach (var t in truth.Values.ToList())
            {
                var s = t.Src!;
                double p = rnd.NextDouble();
                if (p < 0.10) { l.Elements!.Remove(s); t.Deleted = true; continue; }
                // QA r1 B1 shape: a fixture shifted by exactly its row spacing (2 ft in link X) onto its neighbour's spot.
                if (p < 0.16 && s.Kind == Kind.Fixture) { var v = T.OfVector(new Vec3(2, 0, 0)); s.Pose = Pose.Fixture(s.Pose!.Point + new Vec3(2, 0, 0), s.Pose.Rot); t.E = v.X; t.N = v.Y; t.Moved = true; continue; }
                if (p < 0.35)
                {
                    double mag = (rnd.NextDouble() < 0.5 ? 0.01 : 0.3) + rnd.NextDouble() * 0.6; // never near the tolerance edge (tested apart)
                    double ang = rnd.NextDouble() * 2 * Math.PI;
                    if (s.Kind == Kind.Level) { s.MoveInHost(l, new Vec3(0, 0, mag)); t.Up = mag; }
                    else if (s.Kind == Kind.Grid && !s.Pose!.Arc)
                    {
                        var dir = s.Pose.In(T, Kind.Grid); var d = dir.B - dir.A; var len = d.Length; var nrm = new Vec3(-d.Y / len, d.X / len, 0);
                        var v = nrm * mag; s.MoveInHost(l, v); t.E = v.X; t.N = v.Y;
                    }
                    else if (s.Kind == Kind.Grid) { var v = new Vec3(Math.Cos(ang) * mag, Math.Sin(ang) * mag, 0); s.MoveInHost(l, v); t.E = v.X; t.N = v.Y; }
                    else { var v = new Vec3(Math.Cos(ang) * mag, Math.Sin(ang) * mag, 0.2); double turn = rnd.Next(1, 4) * 30; s.MoveInHost(l, v, turn); t.E = v.X; t.N = v.Y; t.Up = 0.2; t.Turn = turn; }
                    t.Moved = true;
                }
                else if (p < 0.45 && s.Kind == Kind.Grid && !s.Pose!.Arc) { double a = 0.5 + rnd.NextDouble() * 3; s.TurnGrid(a); t.Turn = a; t.Moved = true; }
                if (rnd.NextDouble() < 0.12 && s.Kind != Kind.Fixture) { s.Name = Fresh(s.Name); t.Renamed = true; }
                if (rnd.NextDouble() < 0.05) { w.Src(l, s.Kind, Fresh("dup"), s.Pose, s.Category); t.Dup = true; }
            }
            var res = w.Run();
            Assert.Equal(truth.Count, res.Rows.Count);
            foreach (var r in res.Rows)
            {
                var t = truth[r.HostUid]; cases++;
                (int all, int check) pk = perKind.TryGetValue(t.Kind, out var v0) ? v0 : (0, 0);
                if (r.Status == Status.Check) { checks++; perKind[t.Kind] = (pk.all + 1, pk.check + 1); Assert.False(r.HasNumbers); continue; }
                perKind[t.Kind] = (pk.all + 1, pk.check);
                // CEO rule (QA r1): OK or Changed only through a stored pair; no stored pair = First run, never OK.
                if (r.Status == Status.Ok || r.Status == Status.Changed) { Assert.Equal(PairedBy.LastRun, r.PairedBy); Assert.True(stored); }
                if (!stored) Assert.Equal(Status.FirstRun, r.Status);
                if (r.Status == Status.FirstRun)
                {
                    firstRun++;
                    if (r.SourceUid != t.Src!.UniqueId) { wrongProposals++; continue; } // a proposal, shown unconfirmed: counted, not a stored pair
                    if (t.Kind == Kind.Level) Near(t.Up, r.Up!.Value);
                    else if (t.Kind == Kind.Fixture) { Near(t.E, r.East!.Value); Near(t.N, r.North!.Value); Near(t.Up, r.Up!.Value); Near(t.Turn, r.TurnDeg!.Value); }
                    continue;
                }
                if (r.SourceUid != t.Src!.UniqueId) { wrong++; _out.WriteLine($"WRONG stored pair run {run} {r.HostName}: {r.Reason}"); continue; }
                if (t.Deleted) { Assert.Equal(Reasons.SourceDeleted, r.Reason); Assert.True(stored); continue; }
                Assert.Equal(t.Moved || t.Renamed ? Status.Changed : Status.Ok, r.Status);
                if (t.Kind == Kind.Level) Near(t.Up, r.Up!.Value);
                else if (t.Kind == Kind.Fixture) { Near(t.E, r.East!.Value); Near(t.N, r.North!.Value); Near(t.Up, r.Up!.Value); Near(t.Turn, r.TurnDeg!.Value); }
                else if (r.RadiusChange.HasValue) { Near(t.E, r.East!.Value); Near(t.N, r.North!.Value); Near(0, r.RadiusChange.Value); }
                else
                {
                    Near(t.Turn, r.TurnDeg!.Value);
                    if (t.Turn == 0) { Near(t.E, r.East!.Value); Near(t.N, r.North!.Value); }
                    else { Near(0, r.East!.Value); Near(0, r.North!.Value); } // turned about its midpoint = no offset at the copy's midpoint
                }
            }
        }
        foreach (var kv in perKind) _out.WriteLine($"{kv.Key}: {kv.Value.check} Check of {kv.Value.all} ({100.0 * kv.Value.check / kv.Value.all:0.0} %)");
        _out.WriteLine($"cases {cases}, Check {checks}, First run {firstRun} (wrong proposals {wrongProposals}, never OK), wrong stored pairs {wrong}");
        Assert.True(cases > 10000, "cases " + cases);
        Assert.Equal(0, wrong);
    }
}
