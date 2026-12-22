using GasPipeSizing.Core;

namespace GasPipeSizing.Core.Tests;

/// <summary>Builds drawings in inches (INSUNITS 1) unless a test says otherwise.</summary>
public sealed class Scene
{
    public SizeInput In = new();
    public SizeOptions Opt = new() { Insunits = 1 };
    int h;
    public Scene Line(double x1, double y1, double x2, double y2, string layer = "G-GAS") { In.Lines.Add(new Seg("L" + (++h), layer, x1, y1, x2, y2)); return this; }
    /// <summary>A polyline: straight pieces with handles "P:i".</summary>
    public Scene Poly(params double[] xy)
    {
        string ph = "P" + (++h);
        for (int i = 0; i + 3 < xy.Length; i += 2) In.Lines.Add(new Seg(ph + ":" + (i / 2), "G-GAS", xy[i], xy[i + 1], xy[i + 2], xy[i + 3]));
        return this;
    }
    /// <summary>A 12 in square block centred on (x, y) with one attribute (tag, value) if given.</summary>
    public Scene Block(string name, double x, double y, string tag = null, string value = null, double half = 6)
    {
        var b = new BlockIn { Handle = "B" + (++h), Name = name, Layer = "0", X = x, Y = y, MinX = x - half, MinY = y - half, MaxX = x + half, MaxY = y + half };
        if (tag != null) b.Attributes.Add(new KeyValuePair<string, string>(tag, value));
        In.Blocks.Add(b); return this;
    }
    public Scene Meter(double x, double y) { Opt.HasMeter = true; Opt.MeterX = x; Opt.MeterY = y; return this; }
    public SizeResult Run() => Sizer.Run(In, Opt);
}

public static class Ex
{
    public static SectionRow Sec(this SizeResult r, string to) => r.Sections.Single(s => s.To == to);
    public static string Why(this SizeResult r) => string.Join(" | ", r.Checks.Select(c => (c.Blocking ? "B: " : "i: ") + c.Reason));
}
