namespace KeyPlan.Core.Tests;

[Collection("FrameRule")]
public class PlannerTests : IDisposable
{
    public PlannerTests() { Planner.FrameRule = () => CropFrame.Unproven; }
    public void Dispose() { Planner.FrameRule = () => CropFrame.Unproven; }

    static List<List<(double X, double Y)>> One(List<(double X, double Y)> l) => new() { l };
    static readonly Shown Key = Fakes.KeyPlan(-50, -50, 250, 150);

    [Fact]
    public void Rectangular_crop_is_done_and_fill_equals_crop()
    {
        var v = Fakes.View("Level 1 - Area A", One(Fakes.Rect(0, 0, 100, 80)), 0, 0, 0, Truth.Model);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Done, r.Status);
        Assert.Equal(8000, Geo.Area(r.Fill), 6);
        Assert.Null(Geo.Invalid(r.Fill));
        Assert.Empty(r.Checks);
    }

    [Fact]
    public void Crop_off_is_check_and_no_fill()
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 100, 80)), 0, 0, 0, Truth.Model, cropOn: false);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Empty(r.Fill);
        Assert.Contains(r.Checks, c => c.Contains("has no crop"));
    }

    [Fact]
    public void Crop_off_beside_a_cropped_plan_draws_the_cropped_one_and_checks()
    {
        var a = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 100, 80)), 0, 0, 0, Truth.Model, cropOn: false);
        var b = Fakes.View("Level 2", One(Fakes.Rect(100, 0, 200, 80)), 0, 0, 0, Truth.Model);
        var r = Planner.Plan(new[] { a.View, b.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Equal(8000, Geo.Area(r.Fill), 6);
    }

    [Fact]
    public void Two_plans_are_union_and_check()
    {
        var a = Fakes.View("Level 2", One(Fakes.Rect(0, 0, 100, 80)), 0, 0, 0, Truth.Model);
        var b = Fakes.View("Level 3", One(Fakes.Rect(50, 0, 150, 80)), 0, 0, 0, Truth.Model);
        a.View.Level = "Level 2"; b.View.Level = "Level 3";
        var r = Planner.Plan(new[] { a.View, b.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Equal(150 * 80, Geo.Area(r.Fill), 6);
        Assert.Contains(r.Checks, c => c.StartsWith("2 plans on this sheet (Level 2, Level 3)"));
    }

    [Fact]
    public void Split_crop_is_union_and_check()
    {
        var v = Fakes.View("Level 1", new() { Fakes.Rect(0, 0, 50, 80), Fakes.Rect(60, 0, 100, 80) }, 0, 0, 0, Truth.Model, split: true);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Equal(50 * 80 + 40 * 80, Geo.Area(r.Fill), 6);
        Assert.Equal(2, r.Fill.Count);
    }

    [Theory]
    [InlineData(Truth.Model)]
    [InlineData(Truth.CropBox)]
    public void Rotated_crop_without_scope_box_is_check_while_unproven(Truth t)
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 60, 40)), 0.4, 20, 10, t);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Contains(r.Checks, c => c.Contains("couldn't prove"));
    }

    [Theory]
    [InlineData(Truth.Model)]
    [InlineData(Truth.CropBox)]
    public void Rotated_crop_with_matching_scope_box_picks_the_right_frame(Truth t)
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 60, 40)), 0.4, 20, 10, t, scopeBox: "Area B");
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Done, r.Status);
        Assert.Equal(2400, Geo.Area(r.Fill), 4);
        // Every fill point is in the true area.
        foreach (var l in r.Fill) foreach (var p in l)
            Assert.True(Fakes.EdgeDist(v.TrueArea, p.x, p.y) < 1e-4);
    }

    [Fact]
    public void Crop_not_matching_scope_box_is_check()
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 60, 40)), 0, 0, 0, Truth.Model, scopeBox: "Area B", scopeMatches: false);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Contains(r.Checks, c => c.Contains("does not match scope box Area B"));
        Assert.Equal(2400, Geo.Area(r.Fill), 6);
    }

    [Fact]
    public void Proven_rule_from_h0_makes_rotated_done()
    {
        Planner.FrameRule = () => CropFrame.Model;
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 60, 40)), 0.4, 20, 10, Truth.Model);
        Assert.Equal(Status.Done, Planner.Plan(new[] { v.View }, Key).Status);
    }

    [Fact]
    public void Part_outside_key_plan_is_check_with_percent()
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(200, 0, 300, 100)), 0, 0, 0, Truth.Model);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Equal(50, r.OutsidePercent, 6);
        Assert.Contains(r.Checks, c => c.Contains("outside the key plan (50%)"));
        Assert.Equal(50 * 100, Geo.Area(r.Fill), 6);
    }

    [Fact]
    public void All_outside_is_check_and_no_fill()
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(400, 0, 500, 100)), 0, 0, 0, Truth.Model);
        var r = Planner.Plan(new[] { v.View }, Key);
        Assert.Equal(Status.Check, r.Status);
        Assert.Empty(r.Fill);
        Assert.Equal(100, r.OutsidePercent, 6);
    }

    [Fact]
    public void Unproven_key_plan_makes_every_sheet_check()
    {
        var v = Fakes.View("Level 1", One(Fakes.Rect(0, 0, 60, 40)), 0, 0, 0, Truth.Model);
        var k = Fakes.KeyPlan(-50, -50, 250, 150); k.Proven = false;
        Assert.Equal(Status.Check, Planner.Plan(new[] { v.View }, k).Status);
    }

    [Fact]
    public void No_plans_is_skipped()
    {
        Assert.Equal(Status.Skipped, Planner.Plan(Array.Empty<ViewArea>(), Key).Status);
    }

    // Invariant 2: every read the host can fail must keep the row out of Done.
    [Fact]
    public void Never_a_quiet_fill_when_a_read_is_missing()
    {
        ViewArea Good() => Fakes.View("L1", One(Fakes.Rect(0, 0, 60, 40)), 0, 0, 0, Truth.Model, scopeBox: "B").View;
        Assert.Equal(Status.Done, Planner.Plan(new[] { Good() }, Key).Status);
        var mutations = new List<Action<ViewArea>>
        {
            v => v.CropActive = false,
            v => v.ReadError = "threw",
            v => v.CropLoops.Clear(),
            v => v.Split = true,
            v => v.ScopeBoxCorners = v.ScopeBoxCorners!.Select(p => new P3(p.X + 1, p.Y, p.Z)).ToList(),
            v => v.CropTransform = Frame.Rotation(0.3, 5, 5),
        };
        foreach (var m in mutations)
        {
            var v = Good(); m(v);
            var r = Planner.Plan(new[] { v }, Key);
            if (m == mutations[5]) { Assert.Equal(Status.Done, r.Status); continue; } // scope box still decides the frame: proven
            Assert.NotEqual(Status.Done, r.Status);
        }
        // Without the scope box the transform mutation must leave Done.
        var w = Fakes.View("L1", One(Fakes.Rect(0, 0, 60, 40)), 0, 0, 0, Truth.Model).View;
        w.CropTransform = Frame.Rotation(0.3, 5, 5);
        Assert.Equal(Status.Check, Planner.Plan(new[] { w }, Key).Status);
    }

    [Fact]
    public void Arc_crop_notes_the_chords()
    {
        var pts = Geo.Arc(new P3(50, 50), 30, 0, Math.PI).Concat(new[] { new P3(20, 0), new P3(80, 0) }).ToList();
        var v = new ViewArea { Name = "L1", CropActive = true, CropLoops = new() { pts }, HadArcs = true };
        var r = Planner.Plan(new[] { v }, Key);
        Assert.Equal(Status.Done, r.Status);
        Assert.Contains(r.Notes, n => n.Contains("1/64 in"));
    }
}
