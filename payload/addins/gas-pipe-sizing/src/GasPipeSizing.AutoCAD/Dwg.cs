using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using GasPipeSizing.Core;

namespace GasPipeSizing.AutoCAD
{
    /// <summary>What is stored in the drawing (SPEC Decisions): one dictionary with the Btu/h name map and the schedule's
    /// handle, plus Xdata on our labels (tag, hash of the text we wrote, first piece handle of the section).</summary>
    internal static class Dwg
    {
        const string MapKey = "NAMEMAP", SchedKey = "SCHEDULE", UnitKey = "UNIT";

        /// <summary>The drawing unit the user picked for a drawing with no unit (INSUNITS code), or 0 (QA r2 M3).</summary>
        public static int ReadUnit(Transaction tr, Database db)
        {
            var rb = GetRecord(tr, db, UnitKey); if (rb == null) return 0;
            foreach (var tv in rb) if (tv.TypeCode == (int)DxfCode.Int32 && tv.Value is int v && Units.Known(v)) return v;
            return 0;
        }

        public static void WriteUnit(Transaction tr, Database db, int unit)
        {
            if (!Units.Known(unit)) return;
            SetRecord(tr, db, UnitKey, new ResultBuffer(new TypedValue((int)DxfCode.Int32, unit)));
        }

        static DBDictionary Dict(Transaction tr, Database db, bool create)
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains(Product.DictKey) && tr.GetObject(nod.GetAt(Product.DictKey), OpenMode.ForRead) is DBDictionary d) return d;
            if (!create) return null;
            nod.UpgradeOpen();
            if (nod.Contains(Product.DictKey)) nod.Remove(Product.DictKey);
            var nd = new DBDictionary(); nod.SetAt(Product.DictKey, nd); tr.AddNewlyCreatedDBObject(nd, true);
            return nd;
        }

        static void SetRecord(Transaction tr, Database db, string key, ResultBuffer rb)
        {
            var d = Dict(tr, db, true);
            if (d.Contains(key) && tr.GetObject(d.GetAt(key), OpenMode.ForWrite) is Xrecord xr) { xr.Data = rb; return; }
            if (!d.IsWriteEnabled) d.UpgradeOpen();
            if (d.Contains(key)) d.Remove(key);
            var nx = new Xrecord { Data = rb }; d.SetAt(key, nx); tr.AddNewlyCreatedDBObject(nx, true);
        }

        static ResultBuffer GetRecord(Transaction tr, Database db, string key)
        {
            var d = Dict(tr, db, false);
            if (d == null || !d.Contains(key)) return null;
            return tr.GetObject(d.GetAt(key), OpenMode.ForRead) is Xrecord xr ? xr.Data : null;
        }

        /// <summary>The name map saved with the drawing: pairs of (text name, real Btu/h).</summary>
        public static Dictionary<string, double> ReadMap(Transaction tr, Database db)
        {
            var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var rb = GetRecord(tr, db, MapKey); if (rb == null) return map;
            string name = null;
            foreach (var tv in rb)
            {
                if (tv.TypeCode == (int)DxfCode.Text && tv.Value is string s) name = s;
                else if (tv.TypeCode == (int)DxfCode.Real && name != null && tv.Value is double v && v >= 0) { map[name] = v; name = null; }   // 0 = "not an appliance"
            }
            return map;
        }

        public static void WriteMap(Transaction tr, Database db, IDictionary<string, double> map)
        {
            var rb = new ResultBuffer();
            foreach (var kv in map) { rb.Add(new TypedValue((int)DxfCode.Text, kv.Key)); rb.Add(new TypedValue((int)DxfCode.Real, kv.Value)); }
            if (map.Count == 0) rb.Add(new TypedValue((int)DxfCode.Text, ""));
            SetRecord(tr, db, MapKey, rb);
        }

        public static ObjectId RecordedTable(Transaction tr, Database db)
        {
            var rb = GetRecord(tr, db, SchedKey); if (rb == null) return ObjectId.Null;
            foreach (var tv in rb)
            {
                if (tv.TypeCode != (int)DxfCode.Text || !(tv.Value is string s)) continue;
                if (!long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) continue;
                if (db.TryGetObjectId(new Handle(v), out var id) && !id.IsErased && id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Table)))) return id;
            }
            return ObjectId.Null;
        }

        public static void WriteTable(Transaction tr, Database db, string handle) => SetRecord(tr, db, SchedKey, new ResultBuffer(new TypedValue((int)DxfCode.Text, handle)));

        public static bool LayerLocked(Transaction tr, Database db)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            return lt.Has(Product.Layer) && ((LayerTableRecord)tr.GetObject(lt[Product.Layer], OpenMode.ForRead)).IsLocked;
        }

        public static ObjectId EnsureLayer(Transaction tr, Database db)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(Product.Layer)) return lt[Product.Layer];
            lt.UpgradeOpen();
            var l = new LayerTableRecord { Name = Product.Layer };
            var id = lt.Add(l); tr.AddNewlyCreatedDBObject(l, true);
            return id;
        }

        public static void EnsureRegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(Product.RegApp)) return;
            rat.UpgradeOpen();
            var r = new RegAppTableRecord { Name = Product.RegApp };
            rat.Add(r); tr.AddNewlyCreatedDBObject(r, true);
        }

        /// <summary>Our label: Xdata (RegApp, "label", hash of the contents we wrote, first piece handle of its section).</summary>
        public sealed class Label { public ObjectId Id; public string Hash, Piece, Contents; public bool Edited => Report.Hash(Contents) != Hash; }

        public static List<Label> Labels(Transaction tr, Database db)
        {
            var res = new List<Label>();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(MText)))) continue;
                var mt = (MText)tr.GetObject(id, OpenMode.ForRead);
                var rb = mt.GetXDataForApplication(Product.RegApp); if (rb == null) continue;
                var vals = new List<string>();
                foreach (var tv in rb) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString) vals.Add(tv.Value as string ?? "");
                if (vals.Count < 3 || vals[0] != "label") continue;
                res.Add(new Label { Id = id, Hash = vals[1], Piece = vals[2], Contents = mt.Contents });
            }
            return res;
        }

        public static ResultBuffer LabelXdata(string contents, string piece) => new ResultBuffer(
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, Product.RegApp),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, "label"),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, Report.Hash(contents)),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, piece ?? ""));

        public static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");
    }
}
