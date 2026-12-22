using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using GasPipeSizing.Core;

namespace GasPipeSizing.AutoCAD
{
    /// <summary>Reads model space into the host-free input: straight pieces of lines and polylines on gas layers (any
    /// linetype, true 3D length), curves (Check), block references with their visible and constant attributes (effective
    /// name for dynamic blocks), blocks nested inside blocks (any depth, Check only), MINSERT (Check only), blocks inside loaded xrefs (appliances), and text on gas layers (riser words). Gas lines in xrefs, AutoCAD
    /// MEP / Plant 3D objects and lines inside blocks are not read: each is a Check row. Read only.</summary>
    internal static class Reader
    {
        public static List<string> LayerNames(Transaction tr, Database db)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            var names = new List<string>();
            foreach (ObjectId id in lt)
            {
                var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (l.IsDependent) continue;   // xref layers: the xref is not read
                names.Add(l.Name);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public static SizeInput Read(Transaction tr, Database db, ICollection<string> gasLayers)
        {
            var gas = new HashSet<string>(gasLayers, StringComparer.OrdinalIgnoreCase);
            var input = new SizeInput();
            int mep = 0; var mepHandles = new List<string>();
            var linesInBlock = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            // layer state of checked gas layers: read anyway, said once
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            foreach (var name in gas)
            {
                if (!lt.Has(name)) continue;
                var l = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForRead);
                if (l.IsOff || l.IsFrozen) input.HostChecks.Add(new CheckRow { Reason = "Layer " + name + " is " + (l.IsFrozen ? "frozen" : "off") + ": its gas lines are read and sized anyway (thaw or turn it on to see them)" });
            }
            foreach (ObjectId id in ms)
            {
                var cls = id.ObjectClass?.DxfName ?? "";
                if ((cls.StartsWith("AECB", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("ACPP", StringComparison.OrdinalIgnoreCase)) && cls.IndexOf("PIPE", StringComparison.OrdinalIgnoreCase) >= 0)
                { mep++; if (mepHandles.Count < 50) mepHandles.Add(id.Handle.ToString()); continue; }
                if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                if (e is Table) continue;   // our schedule and other tables (Table derives from BlockReference)
                if (e is BlockReference br)
                {
                    var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    if (btr.IsLayout) continue;
                    if (btr.IsFromExternalReference || btr.IsDependent)
                    {
                        if (!btr.IsFromExternalReference) continue;
                        input.HostChecks.Add(Xref(tr, btr, br, gas, input));
                        continue;
                    }
                    var b = Block(tr, br, Matrix3d.Identity);
                    if (br is MInsertBlock mi)
                    {
                        // QA r1 M4: copies are not proven before a host run; the whole array's box is one Check block
                        b.Kind = BlockIn.KindMinsert; ArrayBox(b, mi);
                        input.Blocks.Add(b); continue;
                    }
                    input.Blocks.Add(b);
                    Inner(tr, btr, br.BlockTransform, b, gas, input, linesInBlock, 1);
                    continue;
                }
                if (!gas.Contains(e.Layer) || string.Equals(e.Layer, Product.Layer, StringComparison.OrdinalIgnoreCase)) continue;
                Add(input, e);
            }
            if (mep > 0) input.HostChecks.Add(new CheckRow { Reason = "AutoCAD MEP or Plant 3D pipe objects not read (" + mep + "): size them with their own tools or draw the gas lines as lines", Blocking = true, Handles = mepHandles.ToArray() });
            return input;
        }

        /// <summary>Blocks inside a block, any depth (capped at 8), as nested blocks: never read as a load, a Check when a gas
        /// end reaches them (QA r1 m1). Gas-layer curves inside a block are a Note once per block definition.</summary>
        static void Inner(Transaction tr, BlockTableRecord btr, Matrix3d xf, BlockIn top, HashSet<string> gas, SizeInput input, HashSet<string> linesInBlock, int depth)
        {
            if (depth > Containers.MaxDepth)
            {
                // QA r2 m4: never a silent stop
                input.HostChecks.Add(new CheckRow { Reason = Containers.Why(Container.TooDeep, btr.Name, top.Name), Blocking = true, Handles = new[] { top.Handle.Split(':')[0] }, MinX = top.MinX, MinY = top.MinY, MaxX = top.MaxX, MaxY = top.MaxY });
                return;
            }
            foreach (ObjectId cid in btr)
            {
                var ce = tr.GetObject(cid, OpenMode.ForRead) as Entity;
                if (ce is BlockReference nb && !(ce is Table))
                {
                    var nbtr = (BlockTableRecord)tr.GetObject(nb.BlockTableRecord, OpenMode.ForRead);
                    if (nbtr.IsLayout) continue;
                    if (nbtr.IsFromExternalReference)
                    {
                        // QA r2 M2: an xref inside a block (or inside an xref's block) is a blocking row, never skipped
                        var outerKind = top.Kind == BlockIn.KindXref ? Container.XrefInXref : Container.XrefInBlock;
                        input.HostChecks.Add(new CheckRow { Reason = Containers.Why(outerKind, nbtr.Name, top.Name), Blocking = true, Handles = new[] { top.Handle.Split(':')[0] }, MinX = top.MinX, MinY = top.MinY, MaxX = top.MaxX, MaxY = top.MaxY });
                        continue;
                    }
                    var n = Block(tr, nb, xf); n.Kind = BlockIn.KindNested; n.Handle = top.Handle.Split(':')[0] + ":n" + nb.Handle;   // zoom shows the outer insert
                    input.NestedBlocks.Add(n);
                    Inner(tr, nbtr, xf * nb.BlockTransform, top, gas, input, linesInBlock, depth + 1);
                }
                else if (ce is Curve && gas.Contains(ce.Layer) && linesInBlock.Add(btr.Name))
                    // information only: a pipe missing from the tree already shows as an appliance not connected
                    input.HostChecks.Add(new CheckRow { Reason = "Block " + top.Name + " has lines on a gas layer inside it: lines inside blocks are not read as pipe", Blocking = false, Handles = new[] { top.Handle }, MinX = top.MinX, MinY = top.MinY, MaxX = top.MaxX, MaxY = top.MaxY });
            }
        }

        /// <summary>Box of every copy of a MINSERT: the first copy's box moved by each corner offset of the array, in the
        /// block's rotation.</summary>
        static void ArrayBox(BlockIn b, MInsertBlock mi)
        {
            double cs = mi.ColumnSpacing * Math.Max(0, mi.Columns - 1), rs = mi.RowSpacing * Math.Max(0, mi.Rows - 1);
            double c = Math.Cos(mi.Rotation), sn = Math.Sin(mi.Rotation);
            double x0 = b.MinX, y0 = b.MinY, x1 = b.MaxX, y1 = b.MaxY;
            foreach (var (u, v) in new[] { (cs, 0.0), (0.0, rs), (cs, rs) })
            {
                double dx = u * c - v * sn, dy = u * sn + v * c;
                x0 = Math.Min(x0, b.MinX + dx); y0 = Math.Min(y0, b.MinY + dy); x1 = Math.Max(x1, b.MaxX + dx); y1 = Math.Max(y1, b.MaxY + dy);
            }
            b.MinX = x0; b.MinY = y0; b.MaxX = x1; b.MaxY = y1;
        }

        /// <summary>One row per xref: blocking when it holds gas lines or is not loaded (we cannot know). Its blocks are
        /// read as appliances (QA r1 M2): attributes, else the name map by the name without the xref prefix.</summary>
        static CheckRow Xref(Transaction tr, BlockTableRecord btr, BlockReference br, HashSet<string> gas, SizeInput input)
        {
            var row = new CheckRow { Handles = new[] { br.Handle.ToString() }, MinX = br.Position.X, MinY = br.Position.Y, MaxX = br.Position.X, MaxY = br.Position.Y };
            if (btr.XrefStatus != XrefStatus.Resolved) { row.Reason = Containers.Why(Container.XrefNotLoaded, btr.Name, null); row.Blocking = true; return row; }
            int lines = 0, blocks = 0;
            var dummy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId xid in btr)
            {
                var xe = tr.GetObject(xid, OpenMode.ForRead) as Entity; if (xe == null) continue;
                if (xe is Curve && (gas.Contains(Plain(xe.Layer)) || NameMap.DefaultGasLayer(xe.Layer))) lines++;
                else if (xe is BlockReference xb && !(xe is Table))
                {
                    var xbtr = (BlockTableRecord)tr.GetObject(xb.BlockTableRecord, OpenMode.ForRead);
                    if (xbtr.IsLayout) continue;
                    if (xbtr.IsFromExternalReference)
                    {
                        // QA r2 M2: a nested xref is a blocking row, never skipped silently
                        input.HostChecks.Add(new CheckRow { Reason = Containers.Why(Container.XrefInXref, Plain(xbtr.Name), btr.Name), Blocking = true, Handles = new[] { br.Handle.ToString() }, MinX = br.Position.X, MinY = br.Position.Y, MaxX = br.Position.X, MaxY = br.Position.Y });
                        continue;
                    }
                    var b = Block(tr, xb, br.BlockTransform); b.Handle = br.Handle + ":x" + xb.Handle;   // handle of the xref insert first (zoom)
                    if (xb is MInsertBlock xmi) { b.Kind = BlockIn.KindMinsert; ArrayBox(b, xmi); }   // box in xref units: a Check either way
                    else b.Kind = BlockIn.KindXref;
                    input.Blocks.Add(b); blocks++;
                    if (b.Kind == BlockIn.KindXref) Inner(tr, xbtr, br.BlockTransform * xb.BlockTransform, b, new HashSet<string>(), input, dummy, 1);
                }
            }
            if (lines > 0)
            {
                row.Reason = "Xref " + btr.Name + " not read as pipe: it has " + lines + " gas line(s). Draw the gas piping in this drawing (or bind and explode a copy)";
                row.Blocking = true;
            }
            else row.Reason = "Xref " + btr.Name + ": " + blocks + " block(s) read as possible appliances (a gas end must reach one for it to count)";
            return row;
        }

        /// <summary>Layer name without the xref prefix (XREF|NAME, XREF$0$NAME).</summary>
        static string Plain(string layer)
        {
            var n = layer ?? ""; int bar = n.LastIndexOf('|'); if (bar >= 0) n = n.Substring(bar + 1);
            int d = n.IndexOf("$0$", StringComparison.Ordinal); if (d >= 0) n = n.Substring(d + 3);
            return n;
        }

        static BlockIn Block(Transaction tr, BlockReference br, Matrix3d outer)
        {
            var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
            string name = btr.Name;
            try { if (br.IsDynamicBlock && tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) is BlockTableRecord dyn) name = dyn.Name; }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            var pos = br.Position.TransformBy(outer);
            var b = new BlockIn { Handle = br.Handle.ToString(), Layer = br.Layer, Name = name, X = pos.X, Y = pos.Y };
            Extents3d? ext = null;
            try { ext = br.GeometricExtents; } catch (Autodesk.AutoCAD.Runtime.Exception) { }
            if (ext.HasValue)
            {
                var a = ext.Value.MinPoint.TransformBy(outer); var c = ext.Value.MaxPoint.TransformBy(outer);
                b.MinX = Math.Min(a.X, c.X); b.MinY = Math.Min(a.Y, c.Y); b.MaxX = Math.Max(a.X, c.X); b.MaxY = Math.Max(a.Y, c.Y);
            }
            else { b.MinX = b.MaxX = b.X; b.MinY = b.MaxY = b.Y; }
            foreach (ObjectId aid in br.AttributeCollection)
                if (tr.GetObject(aid, OpenMode.ForRead) is AttributeReference ar && !ar.Invisible)
                    b.Attributes.Add(new KeyValuePair<string, string>(ar.Tag, ar.IsMTextAttribute ? ar.MTextAttribute.Text : ar.TextString));
            if (btr.HasAttributeDefinitions)
                foreach (ObjectId did in btr)
                    if (tr.GetObject(did, OpenMode.ForRead) is AttributeDefinition ad && ad.Constant && !ad.Invisible)
                        b.Attributes.Add(new KeyValuePair<string, string>(ad.Tag, ad.TextString));
            return b;
        }

        static void Add(SizeInput input, Entity e)
        {
            string h = e.Handle.ToString(), layer = e.Layer;
            switch (e)
            {
                case Line l:
                    input.Lines.Add(new Seg(h, layer, l.StartPoint.X, l.StartPoint.Y, l.EndPoint.X, l.EndPoint.Y, l.StartPoint.Z, l.EndPoint.Z));
                    break;
                case Polyline _:
                case Polyline2d _:
                case Polyline3d _:
                    {
                        // vertex i sits at parameter i for every polyline kind; a piece whose length along the curve differs from
                        // its chord is a bulge or a fitted curve: Check, never a straight length.
                        var c = (Curve)e;
                        int n;
                        try { n = (int)Math.Round(c.EndParam); } catch (Autodesk.AutoCAD.Runtime.Exception) { n = 0; }
                        if (e is Polyline2d p2 && p2.PolyType != Poly2dType.SimplePoly) { Curve(input, c, h, layer, "Curve-fit polyline"); break; }
                        if (e is Polyline3d p3 && p3.PolyType != Poly3dType.SimplePoly) { Curve(input, c, h, layer, "Spline-fit 3D polyline"); break; }
                        for (int i = 0; i < n; i++)
                        {
                            var a = c.GetPointAtParameter(i); var b = c.GetPointAtParameter(i + 1);
                            double along = c.GetDistanceAtParameter(i + 1) - c.GetDistanceAtParameter(i), chord = a.DistanceTo(b);
                            if (Math.Abs(along - chord) > 1e-6 * Math.Max(1, along))
                                input.Curves.Add(new CurvePiece { Handle = h + ":" + i, Layer = layer, Kind = "Polyline arc", Length = along, X = (a.X + b.X) / 2, Y = (a.Y + b.Y) / 2 });
                            else input.Lines.Add(new Seg(h + ":" + i, layer, a.X, a.Y, b.X, b.Y, a.Z, b.Z));
                        }
                        break;
                    }
                case Arc _:
                case Circle _:
                case Spline _:
                case Ellipse _:
                    Curve(input, (Curve)e, h, layer, e is Arc ? "Arc" : e is Circle ? "Circle" : e is Spline ? "Spline" : "Ellipse");
                    break;
                case DBText t:
                    input.Notes.Add(new NoteIn { Handle = h, Layer = layer, Text = t.TextString, X = t.Position.X, Y = t.Position.Y });
                    break;
                case MText mt:
                    input.Notes.Add(new NoteIn { Handle = h, Layer = layer, Text = mt.Text, X = mt.Location.X, Y = mt.Location.Y });
                    break;
            }
        }

        static void Curve(SizeInput input, Curve c, string h, string layer, string kind)
        {
            double len = 0; double x = 0, y = 0;
            try { len = c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam); var m = c.GetPointAtDist(len / 2); x = m.X; y = m.Y; }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            input.Curves.Add(new CurvePiece { Handle = h, Layer = layer, Kind = kind, Length = len, X = x, Y = y });
        }
    }
}
