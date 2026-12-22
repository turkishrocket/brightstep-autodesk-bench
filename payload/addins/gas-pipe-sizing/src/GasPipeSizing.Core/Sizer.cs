using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GasPipeSizing.Core
{
    /// <summary>Sizes a natural gas tree by the longest length method of IFGC Table 402.4(2).
    /// Lines on gas layers join only end to end (absolute tolerance 0.05 in, 1 mm in metric drawings). The tree is walked
    /// from the meter; every appliance is a block at an open end. Longest length L = longest meter-to-appliance path plus
    /// the extra length; the row used is the first row at or above L. Each section gets the smallest size whose capacity
    /// in that row carries its downstream load. Anything unsure is a Check row and gets no size, never a guess.
    /// Invariant: sized length + Check length = drawn length.</summary>
    public static class Sizer
    {
        /// <summary>Join tolerance in inches: 0.05 in (1 mm in metric drawings); never scaled by the drawing.</summary>
        public static double Tol(bool metric) => metric ? 1 / 25.4 : 0.05;
        /// <summary>An open end this many tolerances from another line is a gap (blocking).</summary>
        public const double GapFactor = 10;
        /// <summary>A block whose extents come this close to an open gas end (inches, absolute) must have a readable load
        /// or be marked "not an appliance" in the name map; else the whole tree is a Check (QA r1 B1/M1).</summary>
        public const double ApplianceReach = 12;
        /// <summary>Distance (inches) within which the open-end row names the nearest block with no load.</summary>
        public const double NearbyReach = 120;
        /// <summary>Natural gas only in v1: heating value range accepted, Btu/cf.</summary>
        public const double MinHeatingValue = 900, MaxHeatingValue = 1200;
        const double Cell = 24;

        sealed class E { public int Id, N1, N2; public string H, Layer; public double X1, Y1, Z1, X2, Y2, Z2, L; }

        public static SizeResult Run(SizeInput input, SizeOptions opt)
        {
            opt = opt ?? new SizeOptions();
            input = input ?? new SizeInput();
            bool metric = Units.IsMetric(opt.Insunits);
            double k = Units.InchesPerUnit(opt.Insunits), tol = Tol(metric);
            var r = new SizeResult { Metric = metric, InchesPerUnit = k, HeatingValue = opt.HeatingValue, ExtraFeet = opt.ExtraFeet };
            CheckRow Row(string why, bool blocking, IEnumerable<string> h, double lenIn, double x0, double y0, double x1, double y1)
            {
                var c = new CheckRow { Reason = why, Blocking = blocking, Handles = (h ?? new string[0]).Distinct().ToArray(), Length = lenIn, MinX = Math.Min(x0, x1) / k, MinY = Math.Min(y0, y1) / k, MaxX = Math.Max(x0, x1) / k, MaxY = Math.Max(y0, y1) / k };
                r.Checks.Add(c); return c;
            }
            string Ft(double inches) => Report.Feet(inches / 12);

            // 1. Read and scale to inches. Exact duplicates (same world key) are drawn twice: the copy is a blocking Check.
            var segs = new List<Seg>(); var keys = new Dictionary<string, Seg>();
            foreach (var l in input.Lines)
            {
                var s = new Seg(l.Handle, l.Layer, l.X1 * k, l.Y1 * k, l.X2 * k, l.Y2 * k, l.Z1 * k, l.Z2 * k);
                if (!(s.Length > 1e-9) || double.IsNaN(s.Length) || double.IsInfinity(s.Length)) continue;
                var key = DupKey.Of(l, k, tol);
                if (keys.TryGetValue(key, out var first))
                {
                    r.DrawnLength += s.Length;
                    Row("Line drawn twice on " + s.Layer + " (same ends as another gas line): delete the copy", true, new[] { s.Handle, first.Handle }, s.Length, s.X1, s.Y1, s.X2, s.Y2);
                    continue;
                }
                keys[key] = s; segs.Add(s);
            }
            r.DrawnLength += segs.Sum(s => s.Length);
            foreach (var c in input.Curves)
            {
                double len = Math.Max(0, c.Length * k); r.DrawnLength += len;
                Row((string.IsNullOrEmpty(c.Kind) ? "Arc" : c.Kind) + " on " + c.Layer + " (" + Ft(len) + "): curved gas pipe is not sized in v1, draw it with straight lines", true, new[] { c.Handle }, len, c.X * k, c.Y * k, c.X * k, c.Y * k);
            }
            foreach (var h in input.HostChecks) r.Checks.Add(h);
            bool allBlocked = r.Checks.Any(c => c.Blocking);
            string allWhy = allBlocked ? "a Check row above" : null;
            // rows that block only the path from one appliance to the meter (not the whole system)
            var pathRows = new HashSet<CheckRow>();
            bool AnyWhole() => r.Checks.Any(c => c.Blocking && !pathRows.Contains(c));
            void BlockAll(string why) { if (!allBlocked) { allBlocked = true; allWhy = why; } }

            // QA r2 M3: a drawing with no unit (INSUNITS 0) or one we do not read is never guessed as inches
            if (!Units.Known(opt.Insunits))
            {
                Row(Product.UnitNotSet(opt.Insunits), true, null, 0, 0, 0, 0, 0);
                BlockAll("the drawing unit is not set");
            }
            double hv = opt.HeatingValue;
            if (!(hv >= MinHeatingValue && hv <= MaxHeatingValue))
            {
                Row("Heating value " + (double.IsNaN(hv) ? "is not a number" : Report.Btu(hv) + " Btu/cf is outside 900-1,200") + ": v1 sizes natural gas only (propane is about 2,500 Btu/cf and needs its own table)", true, null, 0, 0, 0, 0, 0);
                BlockAll("heating value"); hv = 1000;
            }
            double extra = opt.ExtraFeet;
            if (double.IsNaN(extra) || double.IsInfinity(extra) || extra < 0) { Row("Extra length must be 0 ft or more", true, null, 0, 0, 0, 0, 0); BlockAll("extra length"); extra = 0; }

            // 2. Partial overlaps (two gas lines on top of each other along part of their length): blocking.
            var sg = new GridHash(Cell);
            for (int i = 0; i < segs.Count; i++) sg.AddSegment(i, segs[i].X1, segs[i].Y1, segs[i].X2, segs[i].Y2);
            for (int i = 0; i < segs.Count; i++)
                foreach (int j in sg.Near(segs[i].X1, segs[i].Y1, segs[i].X2, segs[i].Y2))
                {
                    if (j <= i) continue;
                    var a = segs[i]; var b = segs[j];
                    if (Collinear(a, b, tol) && Overlap(a, b) > tol)
                        Row("Gas lines drawn over each other (" + a.Layer + "): the overlap is not sized; trim or delete one", true, new[] { a.Handle, b.Handle }, 0, a.X1, a.Y1, a.X2, a.Y2);
                }
            if (AnyWhole()) BlockAll("a Check row above");

            // 3. Nodes: ends within the tolerance (3D) on any checked layer are one node.
            var edges = new List<E>();
            foreach (var s in segs) edges.Add(new E { Id = edges.Count, H = s.Handle, Layer = s.Layer, X1 = s.X1, Y1 = s.Y1, Z1 = s.Z1, X2 = s.X2, Y2 = s.Y2, Z2 = s.Z2, L = s.Length });
            int np = edges.Count * 2;
            var px = new double[np]; var py = new double[np]; var pz = new double[np];
            for (int i = 0; i < edges.Count; i++) { px[2 * i] = edges[i].X1; py[2 * i] = edges[i].Y1; pz[2 * i] = edges[i].Z1; px[2 * i + 1] = edges[i].X2; py[2 * i + 1] = edges[i].Y2; pz[2 * i + 1] = edges[i].Z2; }
            var uf = new UF(np);
            var pg = new GridHash(Math.Max(tol * 8, 1));
            for (int i = 0; i < np; i++) pg.AddPoint(i, px[i], py[i]);
            for (int i = 0; i < np; i++)
                foreach (int j in pg.NearBox(px[i] - tol, py[i] - tol, px[i] + tol, py[i] + tol))
                    if (j > i && D3(px[i] - px[j], py[i] - py[j], pz[i] - pz[j]) <= tol) uf.Union(i, j);
            var nodeOf = new Dictionary<int, int>(); var nx = new List<double>(); var ny = new List<double>(); var nz = new List<double>();
            int NodeId(int p) { int root = uf.Find(p); if (!nodeOf.TryGetValue(root, out var id)) { id = nx.Count; nodeOf[root] = id; nx.Add(px[root]); ny.Add(py[root]); nz.Add(pz[root]); } return id; }
            foreach (var e in edges) { e.N1 = NodeId(2 * e.Id); e.N2 = NodeId(2 * e.Id + 1); }
            var live = new List<E>();
            foreach (var e in edges)
            {
                if (e.N1 == e.N2) Row("Very short gas line on " + e.Layer + " (shorter than the join tolerance): not sized", false, new[] { e.H }, e.L, e.X1, e.Y1, e.X2, e.Y2);
                else live.Add(e);
            }
            int nn = nx.Count;
            var deg = new int[nn]; var adj = new List<E>[nn];
            for (int i = 0; i < nn; i++) adj[i] = new List<E>();
            foreach (var e in live) { deg[e.N1]++; deg[e.N2]++; adj[e.N1].Add(e); adj[e.N2].Add(e); }
            var eg = new GridHash(Cell);
            foreach (var e in live) eg.AddSegment(e.Id, e.X1, e.Y1, e.X2, e.Y2);
            var ng = new GridHash(Cell);
            for (int i = 0; i < nn; i++) if (deg[i] > 0) ng.AddPoint(i, nx[i], ny[i]);

            // 4. Open ends: a tee without a joint (end on the middle of another gas line) and gaps are blocking.
            double gap = GapFactor * tol;
            var gapPairs = new HashSet<(int, int)>();
            for (int n = 0; n < nn; n++)
            {
                if (deg[n] != 1) continue;
                var own = adj[n][0];
                foreach (int id in eg.NearBox(nx[n] - gap - Cell, ny[n] - gap - Cell, nx[n] + gap + Cell, ny[n] + gap + Cell))
                {
                    var b = edges[id]; if (b.Id == own.Id) continue;
                    double d = Dist3(nx[n], ny[n], nz[n], b, out double t);
                    if (d > gap) continue;
                    bool interior = t * b.L > tol && (1 - t) * b.L > tol;
                    if (!interior) continue;   // near an end of b: handled as end-to-end below
                    if (d <= tol) Row("Tee without a joint: a gas line ends on the middle of another; break the line here (BREAKATPOINT)", true, new[] { own.H, b.H }, 0, nx[n], ny[n], nx[n], ny[n]);
                    else Row("Gap of " + Inch(d, metric) + " between a gas line end and another gas line: join them or move the end away", true, new[] { own.H, b.H }, 0, nx[n], ny[n], nx[n], ny[n]);
                }
                foreach (int m in ng.NearBox(nx[n] - gap, ny[n] - gap, nx[n] + gap, ny[n] + gap))
                {
                    if (m == n) continue;
                    double d = D3(nx[n] - nx[m], ny[n] - ny[m], nz[n] - nz[m]);
                    if (d > gap || d <= tol) continue;
                    if (adj[m].Any(e => e.Id == own.Id)) continue;   // the other end of this same short line
                    var key = n < m ? (n, m) : (m, n);
                    if (!gapPairs.Add(key)) continue;
                    Row("Gap of " + Inch(d, metric) + " between two gas line ends: join them (the lines do not connect)", true, new[] { own.H }.Concat(adj[m].Select(e => e.H)), 0, nx[n], ny[n], nx[m], ny[m]);
                }
            }
            if (AnyWhole()) BlockAll("a Check row above");

            // 5. The meter: the clicked point must be within the tolerance of exactly one open end.
            int meter = -1;
            if (!opt.HasMeter) { Row("Click the meter: no meter point yet", true, null, 0, 0, 0, 0, 0); BlockAll("no meter"); }
            else
            {
                double mx = opt.MeterX * k, my = opt.MeterY * k, mz = opt.MeterZ * k;
                var near = ng.NearBox(mx - tol, my - tol, mx + tol, my + tol).Where(i => Math.Sqrt((nx[i] - mx) * (nx[i] - mx) + (ny[i] - my) * (ny[i] - my)) <= tol).ToList();
                // a riser drawn in 3D puts two ends over one plan point: the end at the clicked elevation wins when it is the only one
                var near3 = near.Where(i => D3(nx[i] - mx, ny[i] - my, nz[i] - mz) <= tol).ToList();
                if (near.Count > 1 && near3.Count == 1) near = near3;
                var ends = near.Where(i => deg[i] == 1).ToList();
                if (near.Count == 1 && ends.Count == 1) meter = ends[0];
                else
                {
                    string why = near.Count == 0 ? "The meter point is not on the end of a gas line: click the open end where the gas enters (use the Endpoint snap)"
                        : ends.Count == 0 ? "The meter point is on a joint or tee, not an open end: click the open end where the gas enters"
                        : "The meter point touches " + near.Count + " gas line ends: click one open end";
                    Row(why, true, null, 0, mx, my, mx, my); BlockAll("meter");
                }
            }

            // 6. Appliances: a block at an open end. Loads come from attributes, then the name map.
            var blocks = new List<(BlockIn b, BlockIn s, Loads.Load load)>();
            // blocks never read as a load (nested, MINSERT) and blocks marked "not an appliance": kept aside, checked below
            var aside = new List<(BlockIn b, BlockIn s, Loads.Load load)>();
            var marked = new List<(BlockIn b, BlockIn s, Loads.Load load)>();
            var bkeys = new HashSet<string>();
            foreach (var b in input.Blocks.Concat(input.NestedBlocks.Select(nb => { if (string.IsNullOrEmpty(nb.Kind)) nb.Kind = BlockIn.KindNested; return nb; })))
            {
                var load = Loads.Of(b, opt.NameMap, hv);
                if (!bkeys.Add(DupKey.Of(b, k, tol)))
                {
                    Row("Block " + b.Name + " inserted twice at the same point: delete the copy (its load would count twice)", true, new[] { b.Handle }, 0, b.X * k, b.Y * k, b.X * k, b.Y * k);
                    BlockAll("a Check row above"); continue;
                }
                var s = new BlockIn { Handle = b.Handle, Layer = b.Layer, Name = b.Name, Kind = b.Kind, X = b.X * k, Y = b.Y * k, MinX = Math.Min(b.MinX, b.MaxX) * k, MinY = Math.Min(b.MinY, b.MaxY) * k, MaxX = Math.Max(b.MinX, b.MaxX) * k, MaxY = Math.Max(b.MinY, b.MaxY) * k };
                if (b.Kind == BlockIn.KindNested || b.Kind == BlockIn.KindMinsert) aside.Add((b, s, load));
                else if (load.NotAppliance) marked.Add((b, s, load));
                else blocks.Add((b, s, load));
            }
            var openEnds = Enumerable.Range(0, nn).Where(n => deg[n] == 1 && n != meter).ToList();
            var endBlocks = new Dictionary<int, List<int>>();   // open end -> blocks holding it
            var blockEnds = new Dictionary<int, List<int>>();   // block -> open ends it holds
            var bg = new GridHash(Cell * 4);
            for (int i = 0; i < blocks.Count; i++) bg.AddSegment(i, blocks[i].s.MinX, blocks[i].s.MinY, blocks[i].s.MaxX, blocks[i].s.MaxY);
            foreach (int n in openEnds)
            {
                var hold = new List<int>();
                for (int i = 0; i < blocks.Count; i++)
                {
                    var s = blocks[i].s;
                    if (nx[n] >= s.MinX - tol && nx[n] <= s.MaxX + tol && ny[n] >= s.MinY - tol && ny[n] <= s.MaxY + tol) hold.Add(i);
                }
                endBlocks[n] = hold;
                foreach (var i in hold) { if (!blockEnds.TryGetValue(i, out var l)) blockEnds[i] = l = new List<int>(); l.Add(n); }
            }
            // THE RULE (QA r1): a load that cannot be read never disappears quietly. Every block whose extents come within
            // ApplianceReach of an open gas end and has no readable load (no load, an unreadable one, nested, MINSERT) makes
            // the whole tree a Check, listed by name. Only the user's stored "not an appliance" mark takes a block out.
            bool Reaches(BlockIn bs) => openEnds.Any(n => nx[n] >= bs.MinX - ApplianceReach && nx[n] <= bs.MaxX + ApplianceReach && ny[n] >= bs.MinY - ApplianceReach && ny[n] <= bs.MaxY + ApplianceReach);
            // the nearest block without a readable load (any kind, marked included), named in the open-end row
            string NearUnloaded(int n)
            {
                var cand = blocks.Where(x => !x.load.Known).Concat(aside).Concat(marked).ToList();
                if (cand.Count == 0) return "";
                double BoxD(BlockIn bs) { double dx = Math.Max(0, Math.Max(bs.MinX - nx[n], nx[n] - bs.MaxX)), dy = Math.Max(0, Math.Max(bs.MinY - ny[n], ny[n] - bs.MaxY)); return Math.Sqrt(dx * dx + dy * dy); }
                var best = cand.OrderBy(x => BoxD(x.s)).First(); double d = BoxD(best.s);
                return d <= NearbyReach ? " (nearest block with no load: " + NameMap.Plain(best.b.Name) + ", " + Inch(d, metric) + " away)" : "";
            }
            var unread = new List<(string name, string why, BlockIn s)>();
            foreach (var bb in blocks) if (!bb.load.Known && Reaches(bb.s)) unread.Add((NameMap.Plain(bb.b.Name), bb.load.Problem != null ? "load not readable" : "no load", bb.s));
            foreach (var bb in aside)
            {
                bool reach = Reaches(bb.s);
                string where = bb.b.Kind == BlockIn.KindMinsert ? "MINSERT: its copies are not read" : "inside another block";
                if (reach) unread.Add((NameMap.Plain(bb.b.Name), where, bb.s));
                else if (bb.b.Kind == BlockIn.KindMinsert) Row("MINSERT " + bb.b.Name + ": its copies are not read (no gas end near it)", bb.load.Known || bb.load.Problem != null, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY);
                else if (bb.load.Known || bb.load.Problem != null) Row("Appliance " + bb.b.Name + " is inside another block and is not read: insert it on its own", true, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY);
            }
            foreach (var bb in marked) if (Reaches(bb.s)) Row("Block " + bb.b.Name + " is marked \"not an appliance\" in the name map: no load read", false, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY);
            if (unread.Count > 0)
            {
                var unames = unread.Select(u => u.name + " (" + u.why + ")").Distinct().ToList();
                foreach (var u in unread) if (!r.Unread.Contains(u.name, StringComparer.OrdinalIgnoreCase)) r.Unread.Add(u.name);
                Row("Loads not read, so nothing is sized and labels stay off: " + string.Join(", ", unames.Take(12)) + (unames.Count > 12 ? " and " + (unames.Count - 12) + " more" : "") +
                    ". Add a load or mark it 'not an appliance' in the name map", true, unread.Select(u => u.s.Handle), 0,
                    unread.Min(u => u.s.MinX), unread.Min(u => u.s.MinY), unread.Max(u => u.s.MaxX), unread.Max(u => u.s.MaxY));
                BlockAll("a load is not read");
            }
            // node -> appliance row (known or unknown load); unknown load = blocking for the path to the meter
            var appAt = new Dictionary<int, ApplianceRow>();
            var unknownAt = new HashSet<int>();
            var openNoBlock = new List<int>();
            // QA r2 M1 (the inverted check): every open end that is not the meter must be served by exactly one appliance
            // with a readable load. Any other open end makes the whole tree a Check, so a load can never drop silently.
            var unserved = new List<(int n, string why)>();
            foreach (int n in openEnds)
            {
                var hold = endBlocks[n];
                if (hold.Count == 0) { openNoBlock.Add(n); unserved.Add((n, "no appliance block")); continue; }
                if (hold.Count > 1) unserved.Add((n, "inside " + hold.Count + " blocks"));
                else if (blockEnds[hold[0]].Count > 1) unserved.Add((n, "block " + blocks[hold[0]].b.Name + " holds more than one gas end"));
                else if (!blocks[hold[0]].load.Known) unserved.Add((n, "block " + blocks[hold[0]].b.Name + " has no readable load"));
                if (hold.Count > 1)
                {
                    var bnames = string.Join(", ", hold.Select(i => blocks[i].b.Name).Distinct());
                    pathRows.Add(Row("Gas end inside " + hold.Count + " blocks (" + bnames + "): which appliance it feeds is not clear", true, hold.Select(i => blocks[i].b.Handle), 0, nx[n], ny[n], nx[n], ny[n]));
                    appAt[n] = new ApplianceRow { Handle = blocks[hold[0]].b.Handle, Name = "?", X = nx[n] / k, Y = ny[n] / k };
                    unknownAt.Add(n); continue;
                }
                int bi = hold[0]; var bb = blocks[bi];
                var row = new ApplianceRow { Handle = bb.b.Handle, Name = bb.b.Name, X = nx[n] / k, Y = ny[n] / k };
                appAt[n] = row;
                if (blockEnds[bi].Count > 1) { unknownAt.Add(n); continue; }   // reported once per block below
                if (bb.load.Problem != null) { pathRows.Add(Row("Appliance " + bb.b.Name + ": " + bb.load.Problem + "; it gets no load", true, new[] { bb.b.Handle }, 0, nx[n], ny[n], nx[n], ny[n])); unknownAt.Add(n); continue; }
                if (!bb.load.Known) { pathRows.Add(Row("Appliance " + bb.b.Name + " has no Btu/h: add a BTU attribute or type its Btu/h in the appliance list", true, new[] { bb.b.Handle }, 0, nx[n], ny[n], nx[n], ny[n])); unknownAt.Add(n); continue; }
                row.Btuh = bb.load.Btuh; row.Cfh = bb.load.Cfh; row.Source = bb.load.Source;
            }
            if (unserved.Count > 0)
            {
                string At(int n) => "(" + Num(nx[n] / k) + ", " + Num(ny[n] / k) + ")";
                var parts = unserved.Select(u => At(u.n) + " " + u.why + NearUnloaded(u.n)).ToList();
                Row("Gas end" + (unserved.Count > 1 ? "s" : "") + " with no single appliance load, so nothing is sized and labels stay off: " + string.Join("; ", parts.Take(8)) + (parts.Count > 8 ? "; and " + (parts.Count - 8) + " more" : "") +
                    ". Every open gas end except the meter needs one appliance block with its Btu/h", true, null, 0,
                    unserved.Min(u => nx[u.n]), unserved.Min(u => ny[u.n]), unserved.Max(u => nx[u.n]), unserved.Max(u => ny[u.n]));
                BlockAll("a gas end has no single appliance load");
            }
            foreach (var kv in blockEnds.Where(kv => kv.Value.Count > 1))
            {
                var bb = blocks[kv.Key];
                pathRows.Add(Row("Block " + bb.b.Name + " holds " + kv.Value.Count + " open gas ends: an appliance has one gas end (if it is a background plan, attach it as an xref)", true, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY));
            }
            // a block with a load and no gas end: its load would be left out
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blockEnds.ContainsKey(i)) continue;
                var bb = blocks[i];
                if (bb.load.Known) Row("Appliance " + bb.b.Name + " is not connected: no gas line ends inside it (" + Report.Btu(bb.load.Btuh) + " Btu/h left out)", true, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY);
                else if (bb.load.Problem != null) Row("Block " + bb.b.Name + " has a load attribute but no gas line ends inside it: " + bb.load.Problem, true, new[] { bb.b.Handle }, 0, bb.s.MinX, bb.s.MinY, bb.s.MaxX, bb.s.MaxY);
            }
            // riser notes on gas layers with no extra length
            if (!(extra > 0))
                foreach (var t in input.Notes)
                    if (Loads.IsRiserNote(t.Text))
                        Row("Riser note \"" + Short(t.Text) + "\" on " + t.Layer + ": risers found, add their length under Details (Extra length)", true, new[] { t.Handle }, 0, t.X * k, t.Y * k, t.X * k, t.Y * k);
            if (AnyWhole()) BlockAll("a Check row above");

            // 7. The tree from the meter. Lines not reached are listed with their length.
            var compOf = new int[nn]; for (int i = 0; i < nn; i++) compOf[i] = -1;
            int comps = 0;
            var compNodes = new List<List<int>>();
            for (int s0 = 0; s0 < nn; s0++)
            {
                if (deg[s0] == 0 || compOf[s0] >= 0) continue;
                var q = new Queue<int>(); q.Enqueue(s0); compOf[s0] = comps; var lst = new List<int>();
                while (q.Count > 0) { int u = q.Dequeue(); lst.Add(u); foreach (var e in adj[u]) { int v = e.N1 == u ? e.N2 : e.N1; if (compOf[v] < 0) { compOf[v] = comps; q.Enqueue(v); } } }
                compNodes.Add(lst); comps++;
            }
            int rootComp = meter >= 0 ? compOf[meter] : -1;
            for (int c = 0; c < comps; c++)
            {
                if (c == rootComp) continue;
                var ce = live.Where(e => compOf[e.N1] == c).ToList();
                double len = ce.Sum(e => e.L);
                var apps = compNodes[c].Where(appAt.ContainsKey).Select(n => appAt[n]).ToList();
                var (x0, y0, x1, y1) = Box(ce);
                if (meter < 0)
                {
                    // no meter: every line is listed under one row per connected system
                    Row("Not sized (no meter): " + Ft(len) + " of gas line" + (apps.Count > 0 ? " serving " + apps.Count + " appliance(s)" : ""), true, ce.Select(e => e.H), len, x0, y0, x1, y1);
                }
                else if (apps.Count > 0)
                    Row("Not connected to the meter: " + Ft(len) + " of gas line serving " + string.Join(", ", apps.Select(a => a.Name)) + (apps.Any(a => a.Known) ? " (" + Report.Btu(apps.Where(a => a.Known).Sum(a => a.Btuh)) + " Btu/h left out)" : ""), true, ce.Select(e => e.H), len, x0, y0, x1, y1);
                else
                    Row("Gas line not connected to the meter: " + Ft(len) + ", no appliance on it (not sized)", false, ce.Select(e => e.H), len, x0, y0, x1, y1);
            }
            if (meter < 0) return Finish(r);
            if (AnyWhole()) BlockAll("a Check row above");

            var tree = live.Where(e => compOf[e.N1] == rootComp).ToList();
            var treeNodes = compNodes[rootComp];
            // crossings (mid to mid) inside the tree: no joint, listed for information
            var tg = new GridHash(Cell);
            foreach (var e in tree) tg.AddSegment(e.Id, e.X1, e.Y1, e.X2, e.Y2);
            foreach (var a in tree)
                foreach (int id in tg.Near(a.X1, a.Y1, a.X2, a.Y2))
                {
                    var b = edges[id]; if (b.Id <= a.Id || b.N1 == a.N1 || b.N1 == a.N2 || b.N2 == a.N1 || b.N2 == a.N2) continue;
                    if (Cross(a, b, tol, out double cx, out double cy))
                        Row("Gas lines cross with no joint (they are not connected there)", false, new[] { a.H, b.H }, 0, cx, cy, cx, cy);
                }
            if (tree.Count >= treeNodes.Count)
            {
                var (x0, y0, x1, y1) = Box(tree);
                Row("Loop in the gas piping: v1 sizes trees only (each appliance fed one way from the meter)", true, tree.Select(e => e.H), 0, x0, y0, x1, y1);
                BlockAll("loop");
                Row("Not sized: " + Ft(tree.Sum(e => e.L)) + " of gas line connected to the meter (loop)", true, tree.Select(e => e.H), tree.Sum(e => e.L), x0, y0, x1, y1);
                return Finish(r);
            }

            // parent edge, distance from the meter, BFS order
            var parent = new E[nn]; var dist = new double[nn]; var order = new List<int>(); var seen = new bool[nn];
            var qq = new Queue<int>(); qq.Enqueue(meter); seen[meter] = true;
            while (qq.Count > 0)
            {
                int u = qq.Dequeue(); order.Add(u);
                foreach (var e in adj[u]) { int v = e.N1 == u ? e.N2 : e.N1; if (seen[v]) continue; seen[v] = true; parent[v] = e; dist[v] = dist[u] + e.L; qq.Enqueue(v); }
            }
            var appNodes = order.Where(appAt.ContainsKey).ToList();
            foreach (var n in appNodes) { appAt[n].PathLength = dist[n]; r.Appliances.Add(appAt[n]); }
            if (appNodes.Count == 0)
            {
                Row("No appliance found at the ends of the gas lines from the meter: each appliance is a block with a gas line ending inside it", true, null, 0, nx[meter], ny[meter], nx[meter], ny[meter]);
                BlockAll("no appliance");
            }
            else
            {
                int far = appNodes.OrderByDescending(n => dist[n]).First();
                r.LongestFeet = dist[far] / 12 + extra; r.LongestTo = appAt[far].Name;
                int row = GasTable.RowFor(r.LongestFeet);
                if (row < 0) { Row("Longest length " + Report.Feet(r.LongestFeet) + " is over the table's last row (" + GasTable.MaxFeet.ToString("N0", CultureInfo.InvariantCulture) + " ft): not sized", true, null, 0, nx[far], ny[far], nx[far], ny[far]); BlockAll("longest length over 2,000 ft"); }
                else r.RowFeet = GasTable.RowFeet(row);
            }
            r.TotalBtuh = r.Appliances.Where(a => a.Known).Sum(a => a.Btuh);
            r.TotalCfh = r.Appliances.Where(a => a.Known).Sum(a => a.Cfh);

            // loads downstream of each node (post-order)
            var cfh = new double[nn]; var btu = new double[nn]; var unknown = new bool[nn]; var serves = new List<string>[nn];
            for (int i = order.Count - 1; i >= 0; i--)
            {
                int u = order[i]; serves[u] = serves[u] ?? new List<string>();
                if (appAt.TryGetValue(u, out var ap))
                {
                    serves[u].Add(ap.Name);
                    if (unknownAt.Contains(u) || !ap.Known) unknown[u] = true; else { cfh[u] += ap.Cfh; btu[u] += ap.Btuh; }
                }
                if (u == meter) continue;
                var pe = parent[u]; int p = pe.N1 == u ? pe.N2 : pe.N1;
                serves[p] = serves[p] ?? new List<string>();
                cfh[p] += cfh[u]; btu[p] += btu[u]; unknown[p] |= unknown[u]; serves[p].AddRange(serves[u]);
            }

            // 8. Sections from each branch node down to the next node that is not a 2-pipe joint.
            var names = new Dictionary<int, string>(); int tees = 0, endsN = 0;
            string NodeName(int n)
            {
                if (names.TryGetValue(n, out var s)) return s;
                if (n == meter) s = "Meter";
                else if (appAt.TryGetValue(n, out var a)) s = a.Name;
                else if (deg[n] == 1) s = "End " + (++endsN);
                else s = "Tee " + (++tees);
                names[n] = s; return s;
            }
            var secOfNode = new Dictionary<int, SectionRow>();   // section ending at node
            var stubs = new List<(int from, int to, List<E> es)>();
            foreach (int u in order)
            {
                if (u != meter && deg[u] == 2) continue;
                foreach (var e0 in adj[u])
                {
                    int v0 = e0.N1 == u ? e0.N2 : e0.N1;
                    if (parent[v0] == null || parent[v0].Id != e0.Id) continue;   // only downstream
                    var es = new List<E> { e0 }; int v = v0;
                    while (deg[v] == 2 && v != meter) { var next = adj[v].First(x => x.Id != es[es.Count - 1].Id); es.Add(next); v = next.N1 == v ? next.N2 : next.N1; }
                    if (cfh[v] == 0 && !unknown[v]) { stubs.Add((u, v, es)); continue; }
                    var sec = new SectionRow { Id = r.Sections.Count + 1, From = NodeName(u), To = NodeName(v), Handles = es.Select(x => x.H).Distinct().ToArray(), Length = es.Sum(x => x.L), Btuh = btu[v], Cfh = cfh[v] };
                    sec.Serves = serves[v].Distinct().ToList();
                    Label(sec, es, u, k, nx, ny, nz);
                    var (x0, y0, x1, y1) = Box(es); sec.MinX = x0 / k; sec.MinY = y0 / k; sec.MaxX = x1 / k; sec.MaxY = y1 / k;
                    if (secOfNode.TryGetValue(u, out var up)) { sec.PathToMeter.Add(sec.Id); sec.PathToMeter.AddRange(up.PathToMeter); } else sec.PathToMeter.Add(sec.Id);
                    secOfNode[v] = sec;
                    r.Sections.Add(sec);
                    if (unknown[v]) sec.NotSized = "load not known downstream";
                }
            }
            foreach (var st in stubs)
            {
                var (x0, y0, x1, y1) = Box(st.es); double len = st.es.Sum(e => e.L);
                Row("Open gas end " + NodeName(st.to) + " has no appliance: " + Ft(len) + " not sized (see the gas end row above)", true, st.es.Select(e => e.H), len, x0, y0, x1, y1);
            }
            var byId = r.Sections.ToDictionary(s => s.Id);
            if (r.RowFeet > 0)
            {
                int row = GasTable.RowFor(r.LongestFeet);
                foreach (var s in r.Sections)
                {
                    if (s.NotSized != null) continue;
                    int col = GasTable.ColumnFor(row, s.Cfh);
                    if (col < 0)
                    {
                        foreach (var id in s.PathToMeter) byId[id].NotSized = byId[id].NotSized ?? "load over the 4 in capacity of the " + r.RowFeet + " ft row";
                        continue;
                    }
                    s.Col = col; s.Capacity = GasTable.Capacity(row, col);
                }
            }
            // a missing load blocks every section upstream of it
            foreach (var s in r.Sections.Where(x => x.NotSized != null).ToList())
                foreach (var id in s.PathToMeter) if (byId[id].NotSized == null) byId[id].NotSized = "load not known downstream";
            if (allBlocked || r.RowFeet < 0)
                foreach (var s in r.Sections) s.NotSized = s.NotSized ?? "not sized: " + (allWhy ?? "see Checks");
            foreach (var s in r.Sections) if (s.NotSized != null) { s.Col = -1; s.Capacity = 0; }

            // 9. Every section without a size is a blocking Check row with its length (one row when all of them).
            var unsized = r.Sections.Where(s => !s.Sized).ToList();
            if (unsized.Count > 0 && unsized.Count == r.Sections.Count && r.Sections.Count > 1)
            {
                double len = unsized.Sum(s => s.Length);
                Row("Not sized: all " + unsized.Count + " sections (" + Ft(len) + ") until the Check rows above are fixed", true, unsized.SelectMany(s => s.Handles), len, unsized.Min(s => s.MinX) * k, unsized.Min(s => s.MinY) * k, unsized.Max(s => s.MaxX) * k, unsized.Max(s => s.MaxY) * k);
            }
            else
                foreach (var s in unsized)
                    Row("Section " + s.Id + " (" + s.From + " to " + s.To + ", " + Ft(s.Length) + ") not sized: " + s.NotSized, true, s.Handles, s.Length, s.MinX * k, s.MinY * k, s.MaxX * k, s.MaxY * k);
            return Finish(r);
        }

        static SizeResult Finish(SizeResult r)
        {
            // blocking rows first, then the information rows; each group in the order found
            var b = r.Checks.Where(c => c.Blocking).ToList(); var i = r.Checks.Where(c => !c.Blocking).ToList();
            r.Checks.Clear(); r.Checks.AddRange(b); r.Checks.AddRange(i);
            return r;
        }

        /// <summary>Label point: halfway along the section, on the piece that holds it, in drawing units.</summary>
        static void Label(SectionRow s, List<E> es, int from, double k, List<double> nx, List<double> ny, List<double> nz)
        {
            double half = es.Sum(e => e.L) / 2, acc = 0; int cur = from;
            foreach (var e in es)
            {
                bool fwd = e.N1 == cur;
                double ax = fwd ? e.X1 : e.X2, ay = fwd ? e.Y1 : e.Y2, az = fwd ? e.Z1 : e.Z2, bx = fwd ? e.X2 : e.X1, by = fwd ? e.Y2 : e.Y1, bz = fwd ? e.Z2 : e.Z1;
                if (acc + e.L >= half)
                {
                    double t = e.L > 0 ? (half - acc) / e.L : 0;
                    s.LabelX = (ax + (bx - ax) * t) / k; s.LabelY = (ay + (by - ay) * t) / k; s.LabelZ = (az + (bz - az) * t) / k;
                    double ang = Math.Atan2(by - ay, bx - ax);
                    if (Math.Abs(bx - ax) < 1e-9 && Math.Abs(by - ay) < 1e-9) ang = 0;
                    // keep text readable: between -90 and +90 degrees
                    if (ang > Math.PI / 2 + 1e-9) ang -= Math.PI; else if (ang <= -Math.PI / 2 + 1e-9) ang += Math.PI;
                    s.LabelAngle = ang; return;
                }
                acc += e.L; cur = fwd ? e.N2 : e.N1;
            }
        }

        static (double, double, double, double) Box(IEnumerable<E> es)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var e in es) { x0 = Math.Min(x0, Math.Min(e.X1, e.X2)); y0 = Math.Min(y0, Math.Min(e.Y1, e.Y2)); x1 = Math.Max(x1, Math.Max(e.X1, e.X2)); y1 = Math.Max(y1, Math.Max(e.Y1, e.Y2)); }
            if (x0 == double.MaxValue) return (0, 0, 0, 0);
            return (x0, y0, x1, y1);
        }

        static string Short(string s) { s = (s ?? "").Trim(); return s.Length > 30 ? s.Substring(0, 30) + "..." : s; }
        static string Num(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        static string Inch(double inches, bool metric) => metric ? (inches * 25.4).ToString("0.#", CultureInfo.InvariantCulture) + " mm" : inches.ToString("0.##", CultureInfo.InvariantCulture) + " in";
        static double D3(double a, double b, double c) => Math.Sqrt(a * a + b * b + c * c);
        static double Dist3(double x, double y, double z, E s, out double t)
        {
            double dx = s.X2 - s.X1, dy = s.Y2 - s.Y1, dz = s.Z2 - s.Z1, l2 = dx * dx + dy * dy + dz * dz;
            t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((x - s.X1) * dx + (y - s.Y1) * dy + (z - s.Z1) * dz) / l2));
            return D3(x - (s.X1 + t * dx), y - (s.Y1 + t * dy), z - (s.Z1 + t * dz));
        }
        /// <summary>Proper crossing of two pieces in plan, away from all four ends.</summary>
        static bool Cross(E a, E b, double tol, out double cx, out double cy)
        {
            cx = cy = 0;
            double rx = a.X2 - a.X1, ry = a.Y2 - a.Y1, sx = b.X2 - b.X1, sy = b.Y2 - b.Y1;
            double den = rx * sy - ry * sx; if (Math.Abs(den) < 1e-12) return false;
            double t = ((b.X1 - a.X1) * sy - (b.Y1 - a.Y1) * sx) / den, u = ((b.X1 - a.X1) * ry - (b.Y1 - a.Y1) * rx) / den;
            double la = Math.Sqrt(rx * rx + ry * ry), lb = Math.Sqrt(sx * sx + sy * sy);
            if (t * la <= tol || (1 - t) * la <= tol || u * lb <= tol || (1 - u) * lb <= tol) return false;
            cx = a.X1 + t * rx; cy = a.Y1 + t * ry; return true;
        }
        static bool Collinear(Seg a, Seg b, double tol) => LineOff(b.X1, b.Y1, b.Z1, a) <= tol && LineOff(b.X2, b.Y2, b.Z2, a) <= tol;
        static double LineOff(double x, double y, double z, Seg a)
        {
            double dx = a.X2 - a.X1, dy = a.Y2 - a.Y1, dz = a.Z2 - a.Z1, l = D3(dx, dy, dz);
            double qx = x - a.X1, qy = y - a.Y1, qz = z - a.Z1;
            double cx = qy * dz - qz * dy, cy = qz * dx - qx * dz, cz = qx * dy - qy * dx;
            return D3(cx, cy, cz) / l;
        }
        static double Overlap(Seg a, Seg b)
        {
            double dx = a.X2 - a.X1, dy = a.Y2 - a.Y1, dz = a.Z2 - a.Z1, l = D3(dx, dy, dz); dx /= l; dy /= l; dz /= l;
            double p = (b.X1 - a.X1) * dx + (b.Y1 - a.Y1) * dy + (b.Z1 - a.Z1) * dz, q = (b.X2 - a.X1) * dx + (b.Y2 - a.Y1) * dy + (b.Z2 - a.Z1) * dz;
            return Math.Min(l, Math.Max(p, q)) - Math.Max(0, Math.Min(p, q));
        }
    }
}
