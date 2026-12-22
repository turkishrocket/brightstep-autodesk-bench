namespace KeyPlan.Core.Tests;

/// <summary>
/// Invariant 1 (own oracle; QA's shapely oracle is separate): random sheets with 1-3 plan views (rectangular, rotated, L/U/notched,
/// split, dependent of a cropped parent, scope-box driven) in both possible crop frames, a rotated key plan crop. Fresh seed
/// sets. A Done row must match the true area at every sample point away from edges; under the true frame rule (as H0 would
/// set it) every drawn fill must match, Done or Check.
/// </summary>
[Collection("FrameRule")]
public class FuzzTests : IDisposable
{
    public void Dispose() { Planner.FrameRule = () => CropFrame.Unproven; }

    static List<List<(double X, double Y)>> Shape(Random r, out bool split)
    {
        split = false;
        double w = 20 + r.NextDouble() * 120, h = 20 + r.NextDouble() * 90;
        switch (r.Next(5))
        {
            case 0: return new() { Fakes.Rect(0, 0, w, h) };
            case 1: // L
                return new() { new() { (0, 0), (w, 0), (w, h * 0.4), (w * 0.5, h * 0.4), (w * 0.5, h), (0, h) } };
            case 2: // U
                return new() { new() { (0, 0), (w, 0), (w, h), (w * 0.7, h), (w * 0.7, h * 0.3), (w * 0.3, h * 0.3), (w * 0.3, h), (0, h) } };
            case 3: // notch
                return new() { new() { (0, 0), (w, 0), (w, h), (w * 0.6, h), (w * 0.6, h * 0.8), (w * 0.4, h * 0.8), (w * 0.4, h), (0, h) } };
            default: // split into 2-4 rectangles (Revit gives them without offsets)
                split = true;
                int n = 2 + r.Next(3);
                var res = new List<List<(double X, double Y)>>();
                double x = 0;
                for (int i = 0; i < n; i++) { double ww = w / n; res.Add(Fakes.Rect(x, 0, x + ww * 0.9, h)); x += ww; }
                return res;
        }
    }

    static (int done, int check, int wrongDone, int wrongProven) RunSet(int seed, int sheets)
    {
        var r = new Random(seed);
        int done = 0, check = 0, wrongDone = 0, wrongProven = 0;
        for (int s = 0; s < sheets; s++)
        {
            var truth = r.Next(2) == 0 ? Truth.Model : Truth.CropBox;
            int nViews = r.NextDouble() < 0.7 ? 1 : 2 + r.Next(2);
            var views = new List<FakeView>();
            for (int i = 0; i < nViews; i++)
            {
                var local = Shape(r, out bool split);
                double angle = r.NextDouble() < 0.5 ? 0 : (r.NextDouble() * 2 - 1) * Math.PI;
                double ox = angle == 0 && r.NextDouble() < 0.5 ? 0 : (r.NextDouble() - 0.5) * 400, oy = angle == 0 && ox == 0 ? 0 : (r.NextDouble() - 0.5) * 400;
                bool scope = !split && local.Count == 1 && local[0].Count == 4 && r.NextDouble() < 0.4;
                bool dependent = r.NextDouble() < 0.15; // a dependent view: its own crop inside a cropped parent; read the same way
                if (dependent) local = new() { Fakes.Rect(5, 5, 25, 25) };
                views.Add(Fakes.View("Plan " + i, local, angle, ox, oy, truth, split: split && !dependent, scopeBox: scope && !dependent ? "SB" + i : null));
            }
            // Key plan crop: a rotated rectangle around the middle of everything (model XY, proven).
            var allPts = views.SelectMany(v => v.TrueArea.SelectMany(l => l)).ToList();
            double cx = allPts.Average(p => p.X), cy = allPts.Average(p => p.Y), ka = (r.NextDouble() - 0.5) * 1.2;
            double kw = 80 + r.NextDouble() * 300, kh = 80 + r.NextDouble() * 300;
            var kloc = Fakes.Rect(-kw / 2, -kh / 2, kw / 2, kh / 2).Select(p => (X: cx + p.X * Math.Cos(ka) - p.Y * Math.Sin(ka), Y: cy + p.X * Math.Sin(ka) + p.Y * Math.Cos(ka))).ToList();
            var key = new Shown { Proven = true, Area = Geo.Union(Geo.Paths(new[] { kloc.Select(p => new P3(p.X, p.Y)) })) };

            foreach (var rule in new[] { CropFrame.Unproven, truth == Truth.Model ? CropFrame.Model : CropFrame.CropBoxTransform })
            {
                Planner.FrameRule = () => rule;
                var plan = Planner.Plan(views.Select(v => v.View).ToList(), key);
                if (rule == CropFrame.Unproven) { if (plan.Status == Status.Done) done++; else check++; }
                bool judge = rule != CropFrame.Unproven || plan.Status == Status.Done;
                if (!judge || plan.Fill.Count == 0) continue;
                // Oracle: true union of the cropped views, intersected with the key plan (point-in-polygon only).
                var truthPolys = views.Where(v => v.View.CropActive).SelectMany(v => v.TrueArea).ToList();
                var edges = truthPolys.Concat(new[] { kloc }).ToList();
                double minX = allPts.Min(p => p.X) - 10, maxX = allPts.Max(p => p.X) + 10, minY = allPts.Min(p => p.Y) - 10, maxY = allPts.Max(p => p.Y) + 10;
                int bad = 0;
                for (int k = 0; k < 300; k++)
                {
                    double x = minX + r.NextDouble() * (maxX - minX), y = minY + r.NextDouble() * (maxY - minY);
                    if (Fakes.EdgeDist(edges, x, y) < 1e-3) continue;
                    bool want = truthPolys.Any(p => Fakes.In(p, x, y)) && Fakes.In(kloc, x, y);
                    if (want != Fakes.InFill(plan.Fill, x, y)) bad++;
                }
                if (bad > 0) { if (rule == CropFrame.Unproven) wrongDone++; else wrongProven++; }
                Assert.Null(Geo.Invalid(plan.Fill));
            }
        }
        return (done, check, wrongDone, wrongProven);
    }

    [Theory]
    [InlineData(51000)]
    [InlineData(93000)]
    [InlineData(137000)]
    public void Done_rows_are_never_wrong_and_proven_frames_always_right(int seed)
    {
        var (done, check, wrongDone, wrongProven) = RunSet(seed, 1500);
        Assert.Equal(0, wrongDone);
        Assert.Equal(0, wrongProven);
        Assert.True(done > 100, "too few Done rows to mean anything: " + done);
        Assert.True(check > 100, "too few Check rows: " + check);
    }

    [Fact]
    public void Touching_crops_and_slivers_give_valid_loops()
    {
        var r = new Random(7001);
        for (int i = 0; i < 400; i++)
        {
            double w = 10 + r.NextDouble() * 50, gap = r.NextDouble() < 0.5 ? 0 : r.NextDouble() * Geo.Inch64;
            double over = r.NextDouble() * Geo.Inch64;
            var a = new List<P3> { new(0, 0), new(w, 0), new(w, 30), new(0, 30) };
            var b = new List<P3> { new(w + gap, over), new(2 * w, over), new(2 * w, 30 + over), new(w + gap, 30 + over) };
            var c = new List<P3> { new(w / 3, 30), new(w / 3 + Geo.Inch64 * r.NextDouble(), 30), new(w / 3 + Geo.Inch64, 60), new(w / 3, 60) };
            var views = new[] { a, b, c }.Select((l, k) => new ViewArea { Name = "P" + k, CropActive = true, CropLoops = new() { l } }).ToList();
            var plan = Planner.Plan(views, Fakes.KeyPlan(-10, -10, 200, 200));
            Assert.Null(Geo.Invalid(plan.Fill));
            double want = Geo.Area(Geo.Union(Geo.Paths(new[] { a, b, c })));
            // Exact within 1e-4 sq ft, or the row says it was simplified (never a quiet difference).
            Assert.True(Math.Abs(Geo.Area(plan.Fill) - want) < 1e-4 || plan.Checks.Contains(Why.Simplified), $"area {Geo.Area(plan.Fill)} vs {want}");
        }
    }
}
