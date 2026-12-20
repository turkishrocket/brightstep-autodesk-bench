using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using FireAlarmCalcs.Core;

namespace FireAlarmCalcs.AutoCAD
{
    /// <summary>
    /// Reading the drawing into the Core model, and the three things the add-in keeps in it (SPEC Decisions): the circuit
    /// XData the user assigned, the drawing setup (one Xrecord in the named object dictionary) and the tag on placed tables.
    /// Every call takes the caller's transaction.
    /// </summary>
    internal static class Dwg
    {
        const string App = Product.RegApp;

        // ---------- reading blocks (one read transaction per Count; writes nothing) ----------
        public static List<BlockInstance> ReadBlocks(Transaction tr, Database db, Dictionary<string, ObjectId> ids)
        {
            var list = new List<BlockInstance>();
            var layers = new Dictionary<ObjectId, (bool off, bool frozen)>();
            (bool, bool) LayerState(ObjectId lid)
            {
                if (!layers.TryGetValue(lid, out var s)) { var l = (LayerTableRecord)tr.GetObject(lid, OpenMode.ForRead); s = (l.IsOff, l.IsFrozen); layers[lid] = s; }
                return s;
            }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)))) continue;
                var br = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
                var def = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                var top = Make(tr, br, def, "", false, LayerState(br.LayerId));
                ids[br.Handle.ToString()] = id;
                bool xref = def.IsFromExternalReference || def.IsDependent;
                if (!xref) list.Add(top);
                // QA M3: an xref that is not loaded cannot be read: a Check line, never silent
                if (def.IsFromExternalReference && def.XrefStatus != XrefStatus.Resolved) { list.Add(new BlockInstance { Handle = br.Handle.ToString(), BlockName = def.Name, Layer = StripXref(br.Layer), UnresolvedXref = true }); continue; }
                // one level down: blocks inside this block (or inside the xref drawing's model space)
                var parentState = LayerState(br.LayerId);
                foreach (ObjectId cid in def)
                {
                    if (!cid.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)))) continue;
                    var cbr = (BlockReference)tr.GetObject(cid, OpenMode.ForRead);
                    var cdef = (BlockTableRecord)tr.GetObject(cbr.BlockTableRecord, OpenMode.ForRead);
                    var cs = LayerState(cbr.LayerId);
                    var child = Make(tr, cbr, cdef, br.Handle.ToString(), xref, (cs.Item1 || parentState.Item1, cs.Item2 || parentState.Item2));
                    if (string.Equals(child.Layer, "0", StringComparison.OrdinalIgnoreCase)) child.Layer = top.Layer;   // layer 0 inside a block shows on the parent's layer
                    list.Add(child);
                }
            }
            // QA M3: paper space (every layout) top-level references: listed (fire alarm ones as a Check), never silent
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId bid in bt)
            {
                if (bid == ms.ObjectId) continue;
                var lb = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                if (!lb.IsLayout || lb.LayoutId.IsNull) continue;
                var layoutName = ((Layout)tr.GetObject(lb.LayoutId, OpenMode.ForRead)).LayoutName;
                foreach (ObjectId id in lb)
                {
                    if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)))) continue;
                    var br = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
                    var def = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    ids[br.Handle.ToString()] = id;
                    if (def.IsFromExternalReference && def.XrefStatus != XrefStatus.Resolved) { list.Add(new BlockInstance { Handle = br.Handle.ToString(), BlockName = def.Name, Layer = StripXref(br.Layer), UnresolvedXref = true, Space = layoutName }); continue; }
                    var b = Make(tr, br, def, "", def.IsFromExternalReference || def.IsDependent, LayerState(br.LayerId));
                    b.Space = string.IsNullOrEmpty(layoutName) ? "Layout" : layoutName;
                    list.Add(b);
                }
            }
            return list;
        }

        static BlockInstance Make(Transaction tr, BlockReference br, BlockTableRecord def, string parent, bool inXref, (bool off, bool frozen) layer)
        {
            var b = new BlockInstance
            {
                Handle = br.Handle.ToString(), ParentHandle = parent, BlockName = StripXref(def.Name), Layer = StripXref(br.Layer),
                LayerOff = layer.off, LayerFrozen = layer.frozen, InXref = inXref, IsMInsert = br is MInsertBlock,
                X = br.Position.X, Y = br.Position.Y, XDataCircuit = CircuitXData(br)
            };
            if (br.IsDynamicBlock && br.DynamicBlockTableRecord != br.BlockTableRecord)
                b.DynamicName = StripXref(((BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead)).Name);
            foreach (ObjectId aid in br.AttributeCollection)
            {
                if (aid.IsErased) continue;
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                b.Attributes.Add(new KeyValuePair<string, string>(ar.Tag, ar.IsMTextAttribute ? ar.MTextAttribute.Text : ar.TextString));
            }
            return b;
        }

        /// <summary>"PLAN-A|SD" (a block of an attached xref) reads as SD.</summary>
        static string StripXref(string s) { var i = (s ?? "").LastIndexOf('|'); return i >= 0 ? s.Substring(i + 1) : s ?? ""; }

        // ---------- circuit XData (input the user typed) ----------
        public static string CircuitXData(DBObject o)
        {
            using (var rb = o.GetXDataForApplication(App))
            {
                if (rb == null) return null;
                var v = rb.AsArray();
                for (int i = 1; i + 1 < v.Length; i++)
                    if (v[i].TypeCode == (int)DxfCode.ExtendedDataAsciiString && (string)v[i].Value == "CIRCUIT") return v[i + 1].Value as string;
                return null;
            }
        }

        public static void SetCircuit(Transaction tr, Database db, ObjectId id, string circuit)
        {
            RegApp(tr, db);
            var e = (Entity)tr.GetObject(id, OpenMode.ForWrite);
            e.XData = string.IsNullOrWhiteSpace(circuit)
                ? new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, App))   // only the app name: removes our XData
                : new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, App), new TypedValue((int)DxfCode.ExtendedDataAsciiString, "CIRCUIT"),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, Circuit.Normalize(circuit)));
        }

        public static void RegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(App)) return;
            rat.UpgradeOpen(); var r = new RegAppTableRecord { Name = App }; rat.Add(r); tr.AddNewlyCreatedDBObject(r, true);
        }

        // ---------- drawing setup (inputs only; no results) ----------
        public static DrawingSetup ReadSetup(Transaction tr, Database db)
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (!nod.Contains(Product.DictKey)) return new DrawingSetup();
            var xr = tr.GetObject(nod.GetAt(Product.DictKey), OpenMode.ForRead) as Xrecord;
            if (xr?.Data == null) return new DrawingSetup();
            var text = string.Concat(xr.Data.AsArray().Where(v => v.TypeCode == (int)DxfCode.Text).Select(v => (string)v.Value));
            try { return JsonFile.Read<DrawingSetup>(text) ?? new DrawingSetup(); }
            catch (System.Runtime.Serialization.SerializationException) { return new DrawingSetup(); }
        }

        public static void WriteSetup(Transaction tr, Database db, DrawingSetup s)
        {
            var text = JsonFile.Write(s);
            var chunks = new List<TypedValue>();
            for (int i = 0; i < text.Length; i += 200) chunks.Add(new TypedValue((int)DxfCode.Text, text.Substring(i, Math.Min(200, text.Length - i))));
            var rb = new ResultBuffer(chunks.ToArray());
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains(Product.DictKey)) { var xr = (Xrecord)tr.GetObject(nod.GetAt(Product.DictKey), OpenMode.ForWrite); xr.Data = rb; }
            else { nod.UpgradeOpen(); var xr = new Xrecord { Data = rb }; nod.SetAt(Product.DictKey, xr); tr.AddNewlyCreatedDBObject(xr, true); }
        }

        // ---------- placed tables ----------
        public static bool IsOurTable(Entity e)
        {
            if (!(e is Table)) return false;
            using (var rb = e.GetXDataForApplication(App))
                return rb != null && rb.AsArray().Any(v => v.TypeCode == (int)DxfCode.ExtendedDataAsciiString && (string)v.Value == "TABLE");
        }

        /// <summary>Our tables in every layout and model space (a rerun replaces them).</summary>
        public static List<ObjectId> OurTables(Transaction tr, Database db)
        {
            var r = new List<ObjectId>();
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId bid in bt)
            {
                var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                if (!b.IsLayout) continue;
                foreach (ObjectId id in b)
                    if (id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Table))) && IsOurTable((Entity)tr.GetObject(id, OpenMode.ForRead))) r.Add(id);
            }
            return r;
        }

        /// <summary>Tag: "TABLE", the input fingerprint of the count it shows, and "STALE" once marked out of date (QA M2).</summary>
        public static void TagTable(Transaction tr, Database db, Table t, string fingerprint, bool stale = false)
        {
            RegApp(tr, db);
            var vals = new List<TypedValue> { new TypedValue((int)DxfCode.ExtendedDataRegAppName, App), new TypedValue((int)DxfCode.ExtendedDataAsciiString, "TABLE"),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, "FP:" + (fingerprint ?? "")) };
            if (stale) vals.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, "STALE"));
            t.XData = new ResultBuffer(vals.ToArray());
        }

        /// <summary>(fingerprint, already marked stale) of one of our tables. A table from before fix-r1 has no fingerprint: out of date.</summary>
        public static (string fp, bool stale) TableTag(Table t)
        {
            using (var rb = t.GetXDataForApplication(App))
            {
                var strs = rb == null ? new List<string>() : rb.AsArray().Where(v => v.TypeCode == (int)DxfCode.ExtendedDataAsciiString).Select(v => (string)v.Value).ToList();
                var fp = strs.FirstOrDefault(x => x.StartsWith("FP:"));
                return (fp == null ? "" : fp.Substring(3), strs.Contains("STALE"));
            }
        }

        public static void Layer(Transaction tr, Database db)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(Product.Layer)) return;
            lt.UpgradeOpen();
            var l = new LayerTableRecord { Name = Product.Layer, Color = Color.FromColorIndex(ColorMethod.ByAci, 7) };
            lt.Add(l); tr.AddNewlyCreatedDBObject(l, true);
        }

        public static bool LayerLocked(Transaction tr, Database db)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            return lt.Has(Product.Layer) && ((LayerTableRecord)tr.GetObject(lt[Product.Layer], OpenMode.ForRead)).IsLocked;
        }

        public static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");
    }
}
