using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DeedPlotter.Core;

namespace DeedPlotter.AutoCAD
{
    /// <summary>
    /// What the add-in writes into the drawing (SPEC Decisions: Data in the drawing): the tract polyline with the deed
    /// record in its extension dictionary, labels, the gap line and the closure table. GA AutoCAD .NET only.
    /// </summary>
    internal static class Dwg
    {
        const string PartsKey = Product.DictKey + "_PARTS";

        /// <summary>Feet -> drawing units: 1 in a feet drawing, meters per foot in a meter drawing; null = refuse (message).</summary>
        public static double? DrawingUnitsPerFoot(Database db, Settings s, out string refusal)
        {
            refusal = null;
            switch (db.Insunits)
            {
                case UnitsValue.Feet:
                case UnitsValue.USSurveyFeet: return 1.0;
                case UnitsValue.Meters: return Units.MeterPerFoot(s.Foot);
                case UnitsValue.Undefined: refusal = Product.Unitless; return null;
                default: refusal = Product.WrongUnits; return null;
            }
        }

        public static ObjectId Layer(Transaction tr, Database db, string name, short color)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name)) return lt[name];
            lt.UpgradeOpen();
            var l = new LayerTableRecord { Name = name, Color = Color.FromColorIndex(ColorMethod.ByAci, color) };
            var id = lt.Add(l); tr.AddNewlyCreatedDBObject(l, true);
            return id;
        }

        /// <summary>V-DEED for the first deed in the drawing; V-DEED-2 SMITH for the next ones (SPEC Story 5).</summary>
        public static string NextDeedLayer(Transaction tr, Database db, string name)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass.DxfName != "LWPOLYLINE") continue;
                var pl = (Polyline)tr.GetObject(id, OpenMode.ForRead);
                if (ReadRecord(tr, pl) != null) used.Add(pl.Layer);
            }
            string clean = Regex.Replace((name ?? "").Trim().ToUpperInvariant(), @"[<>/\\"":;?*|,=`]", "");
            if (clean.Length > 40) clean = clean.Substring(0, 40);
            if (!used.Any(u => u.StartsWith(Product.Layer, StringComparison.OrdinalIgnoreCase))) return Product.Layer + (clean.Length > 0 ? " " + clean : "");
            for (int n = 2; ; n++)
            {
                string pre = Product.Layer + "-" + n;
                if (!used.Any(u => u.Equals(pre, StringComparison.OrdinalIgnoreCase) || u.StartsWith(pre + " ", StringComparison.OrdinalIgnoreCase)))
                    return pre + (clean.Length > 0 ? " " + clean : "");
            }
        }

        public static void WriteRecord(Transaction tr, Polyline pl, DeedRecord rec, IEnumerable<Handle> parts)
        {
            if (pl.ExtensionDictionary.IsNull) pl.CreateExtensionDictionary();
            var d = (DBDictionary)tr.GetObject(pl.ExtensionDictionary, OpenMode.ForWrite);
            var rb = new ResultBuffer();
            foreach (var chunk in DeedRecord.Chunk(rec.Serialize())) rb.Add(new TypedValue((int)DxfCode.Text, chunk));
            Set(tr, d, Product.DictKey, rb);
            var pb = new ResultBuffer();
            foreach (var h in parts) pb.Add(new TypedValue((int)DxfCode.Text, h.ToString()));
            if (pb.AsArray().Length == 0) pb.Add(new TypedValue((int)DxfCode.Text, ""));
            Set(tr, d, PartsKey, pb);
        }

        static void Set(Transaction tr, DBDictionary d, string key, ResultBuffer rb)
        {
            if (d.Contains(key)) { var x = (Xrecord)tr.GetObject(d.GetAt(key), OpenMode.ForWrite); x.Data = rb; }
            else { var x = new Xrecord { Data = rb }; d.SetAt(key, x); tr.AddNewlyCreatedDBObject(x, true); }
        }

        public static DeedRecord ReadRecord(Transaction tr, DBObject o)
        {
            if (o.ExtensionDictionary.IsNull) return null;
            var d = tr.GetObject(o.ExtensionDictionary, OpenMode.ForRead) as DBDictionary;
            if (d == null || !d.Contains(Product.DictKey)) return null;
            var x = tr.GetObject(d.GetAt(Product.DictKey), OpenMode.ForRead) as Xrecord;
            if (x?.Data == null) return null;
            var text = string.Concat(x.Data.AsArray().Where(v => v.TypeCode == (int)DxfCode.Text).Select(v => v.Value as string));
            return DeedRecord.Deserialize(text);
        }

        /// <summary>The labels, gap line and table drawn with this deed (erased and redrawn by DEEDEDIT).</summary>
        public static List<ObjectId> ReadParts(Transaction tr, Database db, DBObject o)
        {
            var r = new List<ObjectId>();
            if (o.ExtensionDictionary.IsNull) return r;
            var d = tr.GetObject(o.ExtensionDictionary, OpenMode.ForRead) as DBDictionary;
            if (d == null || !d.Contains(PartsKey)) return r;
            var x = tr.GetObject(d.GetAt(PartsKey), OpenMode.ForRead) as Xrecord;
            foreach (var v in x?.Data?.AsArray() ?? new TypedValue[0])
            {
                var s = v.Value as string;
                if (string.IsNullOrEmpty(s)) continue;
                try
                {
                    var h = new Handle(Convert.ToInt64(s, 16));
                    if (db.TryGetObjectId(h, out var id) && !id.IsErased) r.Add(id);
                }
                catch (FormatException) { }
            }
            return r;
        }

        /// <summary>Polyline in drawing units from Core vertices (feet from the point of beginning).</summary>
        public static Polyline MakePolyline(PlotResult p, Point3d pob, double k)
        {
            var pl = new Polyline();
            for (int i = 0; i < p.Vertices.Count; i++)
            {
                var v = p.Vertices[i];
                pl.AddVertexAt(i, new Point2d(pob.X + v.X * k, pob.Y + v.Y * k), v.Bulge, 0, 0);
            }
            pl.Closed = p.Closed;
            pl.Elevation = pob.Z;
            return pl;
        }

        /// <summary>Text along a segment, never upside down, offset to one side. Returns the MText (not yet added).</summary>
        public static MText Label(Point3d a, Point3d b, double bulge, string text, double h, bool outsideLeft)
        {
            var mid = new Point3d((a.X + b.X) / 2, (a.Y + b.Y) / 2, a.Z);
            double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
            double len = a.DistanceTo(b);
            if (Math.Abs(bulge) > 1e-12)
            {
                // the arc's mid point: the chord's mid point moved by the sagitta
                double s = bulge * len / 2;
                mid = new Point3d(mid.X + s * Math.Sin(ang), mid.Y - s * Math.Cos(ang), a.Z);
            }
            double rot = ang;
            while (rot > Math.PI / 2 + 1e-9) rot -= Math.PI;
            while (rot <= -Math.PI / 2 + 1e-9) rot += Math.PI;
            int lines = text.Count(ch => ch == '\n') + 1;
            double off = h * (0.8 + 0.7 * (lines - 1)) * (outsideLeft ? 1 : -1);
            var at = new Point3d(mid.X - off * Math.Sin(ang), mid.Y + off * Math.Cos(ang), a.Z);
            return new MText
            {
                Contents = text.Replace("\n", "\\P"),
                TextHeight = h,
                Location = at,
                Rotation = rot,
                Attachment = AttachmentPoint.MiddleCenter,
            };
        }

        public static Table ClosureTable(Database db, Point3d at, List<(string label, string value)> rows, double h, string title)
        {
            var t = new Table(); t.SetDatabaseDefaults(db); t.TableStyle = db.Tablestyle; t.Position = at;
            t.SetSize(rows.Count + 1, 2);
            t.Columns[0].Width = 16 * h; t.Columns[1].Width = 44 * h;
            for (int r = 0; r <= rows.Count; r++)
            {
                t.Rows[r].Height = h * 2.2;
                for (int c = 0; c < 2; c++) t.SetTextHeight(r, c, r == 0 ? h * 1.3 : h);
            }
            t.MergeCells(CellRange.Create(t, 0, 0, 0, 1));
            t.SetTextString(0, 0, title);
            for (int r = 0; r < rows.Count; r++)
            {
                t.SetTextString(r + 1, 0, rows[r].label);
                t.SetTextString(r + 1, 1, rows[r].value);
                if (rows[r].label == "Check") { t.Cells[r + 1, 0].ContentColor = Color.FromColorIndex(ColorMethod.ByAci, 1); t.Cells[r + 1, 1].ContentColor = Color.FromColorIndex(ColorMethod.ByAci, 1); }
            }
            t.GenerateLayout();
            return t;
        }
    }
}
