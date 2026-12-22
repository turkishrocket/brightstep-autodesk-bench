namespace KeyPlan.Core.Tests;

/// <summary>
/// Fake plan views in Revit's real data shape: GetCropShape() loops in "the coordinate frame of the view" and a CropBox.Transform.
/// Which frame Revit really uses is H0's question, so every fake world is built both ways (Truth.Model: loops already in model
/// XY; Truth.CropBox: loops in crop-box local XY, model = Transform.OfPoint). The oracle knows the model-space truth independently.
/// </summary>
public enum Truth { Model, CropBox }

public sealed class FakeView
{
    public ViewArea View = new();
    /// <summary>The model-XY polygons this view truly shows (oracle side, built from the generator's parameters, not from View).</summary>
    public List<List<(double X, double Y)>> TrueArea = new();
}

public static class Fakes
{
    public static List<(double X, double Y)> Rect(double x0, double y0, double x1, double y1) =>
        new() { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };

    static (double X, double Y) Rot((double X, double Y) p, double a, double ox, double oy) =>
        (ox + p.X * Math.Cos(a) - p.Y * Math.Sin(a), oy + p.X * Math.Sin(a) + p.Y * Math.Cos(a));

    /// <summary>
    /// A plan view whose true shown area (model XY) is the given local polygons rotated by angle about (ox, oy).
    /// The crop box frame: rotation angle, origin (ox, oy). Revit's loops are given in the frame the world says.
    /// </summary>
    public static FakeView View(string name, List<List<(double X, double Y)>> local, double angle, double ox, double oy, Truth truth,
        bool split = false, bool cropOn = true, string? scopeBox = null, bool scopeMatches = true)
    {
        var f = new FakeView();
        var frame = Frame.Rotation(angle, ox, oy);
        f.TrueArea = local.Select(l => l.Select(p => Rot(p, angle, ox, oy)).ToList()).ToList();
        f.View = new ViewArea
        {
            Name = name, Level = "Level 1", CropActive = cropOn, Split = split, CropTransform = frame,
            CropLoops = truth == Truth.Model
                ? f.TrueArea.Select(l => l.Select(p => new P3(p.X, p.Y, 10)).ToList()).ToList()
                : local.Select(l => l.Select(p => new P3(p.X, p.Y, 0)).ToList()).ToList(),
        };
        if (scopeBox != null)
        {
            // Scope box: an oriented 3D box; we give its 8 corners in model coordinates (as its geometry edges give them).
            var all = local.SelectMany(l => l).ToList();
            double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
            if (!scopeMatches) { maxX += 3; }
            var corners = new List<P3>();
            foreach (var z in new[] { -5.0, 40.0 })
                foreach (var c in Rect(minX, minY, maxX, maxY)) { var m = Rot(c, angle, ox, oy); corners.Add(new P3(m.X, m.Y, z)); }
            f.View.ScopeBox = scopeBox; f.View.ScopeBoxCorners = corners;
        }
        return f;
    }

    public static Shown KeyPlan(double x0, double y0, double x1, double y1)
    {
        var s = new Shown { Proven = true };
        s.Area = Geo.Union(Geo.Paths(new[] { Rect(x0, y0, x1, y1).Select(p => new P3(p.X, p.Y)) }));
        return s;
    }

    // ---- independent oracle: point-in-polygon on the true areas (no Clipper) ----
    public static bool In(List<(double X, double Y)> poly, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>Distance from (x,y) to the nearest edge of any polygon (samples too close to an edge are not judged).</summary>
    public static double EdgeDist(IEnumerable<List<(double X, double Y)>> polys, double x, double y)
    {
        double best = double.MaxValue;
        foreach (var p in polys)
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            {
                var a = p[j]; var b = p[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, L = dx * dx + dy * dy;
                double t = L == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / L, 0, 1);
                double ex = a.X + t * dx - x, ey = a.Y + t * dy - y;
                best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
            }
        return best;
    }

    /// <summary>In our fill: even-odd over all loops (holes are separate loops).</summary>
    public static bool InFill(PathsD fill, double x, double y)
    {
        bool inside = false;
        foreach (var l in fill) if (In(l.Select(p => (p.x, p.y)).ToList(), x, y)) inside = !inside;
        return inside;
    }
}
