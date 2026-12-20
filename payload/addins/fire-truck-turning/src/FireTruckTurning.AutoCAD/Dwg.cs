using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using FireTruckTurning.Core;

namespace FireTruckTurning.AutoCAD
{
    /// <summary>Stored inputs of one turn (Xrecord in the NOD). Every update recomputes from these.</summary>
    internal sealed class TurnInputs
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string VehicleJson = "";
        public string Mode = "path";          // "path" or "corner"
        public string PathHandle = "";        // path mode
        public bool Reverse;                  // path mode: drive from the polyline's end
        public string EntryHandle = "", ExitHandle = ""; // corner mode
        public double RadiusFt;               // corner mode: 0 = tightest
        public string CurbLayers = "", WallLayers = ""; // "|" separated
        public double ClearanceFt, OutlineEveryFt = 20;
        public double TableX, TableY;
        public bool HasTable;

        static readonly string[] Keys = { "id", "vehicle", "mode", "path", "reverse", "entry", "exit", "radius", "curb", "wall", "clearance", "outline", "tx", "ty", "table" };

        public ResultBuffer ToBuffer()
        {
            string D(double d) => d.ToString("R", CultureInfo.InvariantCulture);
            var vals = new[] { Id, VehicleJson, Mode, PathHandle, Reverse ? "1" : "0", EntryHandle, ExitHandle, D(RadiusFt), CurbLayers, WallLayers, D(ClearanceFt), D(OutlineEveryFt), D(TableX), D(TableY), HasTable ? "1" : "0" };
            var rb = new ResultBuffer();
            for (int i = 0; i < Keys.Length; i++)
            {
                rb.Add(new TypedValue((int)DxfCode.Text, Keys[i]));
                // Long texts (vehicle JSON) split into 250-character pieces under the same key.
                string v = vals[i] ?? "";
                if (v.Length == 0) rb.Add(new TypedValue((int)DxfCode.XTextString, ""));
                for (int p = 0; p < v.Length; p += 250) rb.Add(new TypedValue((int)DxfCode.XTextString, v.Substring(p, Math.Min(250, v.Length - p))));
            }
            return rb;
        }

        public static TurnInputs FromBuffer(ResultBuffer rb)
        {
            var m = new Dictionary<string, string>();
            string key = null;
            foreach (var tv in rb.AsArray())
            {
                if (tv.TypeCode == (int)DxfCode.Text) { key = tv.Value as string; m[key] = ""; }
                else if (tv.TypeCode == (int)DxfCode.XTextString && key != null) m[key] += tv.Value as string;
            }
            string S(string k) => m.TryGetValue(k, out var s) ? s : "";
            double D(string k) => double.TryParse(S(k), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;
            return new TurnInputs
            {
                Id = S("id"), VehicleJson = S("vehicle"), Mode = S("mode"), PathHandle = S("path"), Reverse = S("reverse") == "1",
                EntryHandle = S("entry"), ExitHandle = S("exit"), RadiusFt = D("radius"), CurbLayers = S("curb"), WallLayers = S("wall"),
                ClearanceFt = D("clearance"), OutlineEveryFt = D("outline"), TableX = D("tx"), TableY = D("ty"), HasTable = S("table") == "1",
            };
        }
    }

    internal static class Dwg
    {
        public static ObjectId FromHandle(Database db, string handle)
        {
            if (string.IsNullOrWhiteSpace(handle)) return ObjectId.Null;
            try
            {
                var id = db.GetObjectId(false, new Handle(Convert.ToInt64(handle, 16)), 0);
                return id.IsValid && !id.IsErased ? id : ObjectId.Null;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return ObjectId.Null; }
            catch (FormatException) { return ObjectId.Null; }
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

        public static void Layers(Transaction tr, Database db)
        {
            Layer(tr, db, Product.LayerEnvelope, 4);
            Layer(tr, db, Product.LayerWheels, 2);
            Layer(tr, db, Product.LayerVehicle, 7);
            Layer(tr, db, Product.LayerConflict, 1);
            Layer(tr, db, Product.LayerTable, 7);
        }

        public static void RegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(Product.XDataApp)) return;
            rat.UpgradeOpen();
            var r = new RegAppTableRecord { Name = Product.XDataApp };
            rat.Add(r); tr.AddNewlyCreatedDBObject(r, true);
        }

        public static string TurnIdOf(DBObject o)
        {
            var rb = o.GetXDataForApplication(Product.XDataApp);
            if (rb == null) return null;
            foreach (var tv in rb.AsArray()) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString) return tv.Value as string;
            return null;
        }

        // ---------- turn records ----------
        static DBDictionary Turns(Transaction tr, Database db, bool create)
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains(Product.DictKey)) return (DBDictionary)tr.GetObject(nod.GetAt(Product.DictKey), create ? OpenMode.ForWrite : OpenMode.ForRead);
            if (!create) return null;
            nod.UpgradeOpen();
            var d = new DBDictionary();
            nod.SetAt(Product.DictKey, d); tr.AddNewlyCreatedDBObject(d, true);
            return d;
        }

        public static List<TurnInputs> ReadTurns(Transaction tr, Database db)
        {
            var r = new List<TurnInputs>();
            var d = Turns(tr, db, false);
            if (d == null) return r;
            foreach (DBDictionaryEntry e in d)
            {
                var xr = tr.GetObject(e.Value, OpenMode.ForRead) as Xrecord;
                if (xr?.Data != null) r.Add(TurnInputs.FromBuffer(xr.Data));
            }
            return r;
        }

        public static void WriteTurn(Transaction tr, Database db, TurnInputs t)
        {
            var d = Turns(tr, db, true);
            if (d.Contains(t.Id)) { var old = (Xrecord)tr.GetObject(d.GetAt(t.Id), OpenMode.ForWrite); old.Data = t.ToBuffer(); return; }
            var xr = new Xrecord { Data = t.ToBuffer() };
            d.SetAt(t.Id, xr); tr.AddNewlyCreatedDBObject(xr, true);
        }

        /// <summary>Erases every object we drew for this turn (by XData), and only those.</summary>
        public static int EraseTurnObjects(Transaction tr, Database db, string turnId)
        {
            int n = 0;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.IsErased) continue;
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null || TurnIdOf(e) != turnId) continue;
                if (e.IsWriteEnabled == false) e.UpgradeOpen();
                e.Erase(); n++;
            }
            return n;
        }

        // ---------- reading geometry (drawing units -> feet, around an origin) ----------
        public sealed class Frame
        {
            public double K;          // feet per drawing unit
            public Point3d Origin;    // drawing point that maps to (0, 0)
            public V2 In(Point3d p) => new V2((p.X - Origin.X) * K, (p.Y - Origin.Y) * K);
            public Point3d Out(V2 v) => new Point3d(Origin.X + v.X / K, Origin.Y + v.Y / K, 0);
            public Point2d Out2(V2 v) => new Point2d(Origin.X + v.X / K, Origin.Y + v.Y / K);
            public double Len(double ft) => ft / K;
        }

        public static bool IsPlan(Vector3d n) => n.IsCodirectionalTo(Vector3d.ZAxis) || n.IsCodirectionalTo(Vector3d.ZAxis.Negate());

        /// <summary>The path from a polyline, line or arc. Null with a reason for anything else.</summary>
        public static DrivePath PathOf(Curve c, Frame f, out string why)
        {
            why = null;
            switch (c)
            {
                case Line l:
                    return DrivePath.FromPolyline(new[] { f.In(l.StartPoint), f.In(l.EndPoint) }, null);
                case Arc a:
                    if (!IsPlan(a.Normal)) { why = "The arc is not flat in plan."; return null; }
                    {
                        double sweep = a.EndAngle - a.StartAngle; if (sweep <= 0) sweep += 2 * Math.PI;
                        if (a.Normal.Z < 0) sweep = -sweep;
                        var s = f.In(a.StartPoint); var e = f.In(a.EndPoint);
                        return DrivePath.FromPolyline(new[] { s, e }, new[] { Math.Tan(sweep / 4) });
                    }
                case Polyline p:
                    if (!IsPlan(p.Normal)) { why = "The polyline is not flat in plan."; return null; }
                    {
                        var pts = new List<V2>(); var bul = new List<double>();
                        double flip = p.Normal.Z < 0 ? -1 : 1;
                        for (int i = 0; i < p.NumberOfVertices; i++) { pts.Add(f.In(p.GetPoint3dAt(i))); bul.Add(p.GetBulgeAt(i) * flip); }
                        if (p.Closed && pts.Count > 1) pts.Add(pts[0]);
                        return DrivePath.FromPolyline(pts, bul);
                    }
                default:
                    why = "Pick a polyline, line or arc for the front axle to follow (splines and 3D polylines are not read: convert them with PEDIT or FLATTEN).";
                    return null;
            }
        }

        public static string WhatIs(Entity e) => e.GetType().Name;

        /// <summary>Points of an obstacle curve in feet, at chord error well under 0.1 in (sampling every 0.1 ft on curved
        /// pieces). Lines and straight polyline pieces keep their vertices.</summary>
        public static bool ObstaclePoints(Curve c, Frame f, out List<V2> pts, out bool closed)
        {
            pts = new List<V2>(); closed = false;
            try
            {
                if (c is Line l) { pts.Add(f.In(l.StartPoint)); pts.Add(f.In(l.EndPoint)); return true; }
                if (c is Polyline pl)
                {
                    closed = pl.Closed;
                    int n = pl.NumberOfVertices; int segs = pl.Closed ? n : n - 1;
                    for (int i = 0; i < segs; i++)
                    {
                        var a = pl.GetPoint3dAt(i);
                        pts.Add(f.In(a));
                        if (Math.Abs(pl.GetBulgeAt(i)) > 1e-12)
                        {
                            double d0 = pl.GetDistanceAtParameter(i), d1 = pl.GetDistanceAtParameter(i + 1);
                            if (d1 < d0) d1 = pl.Length; // closing segment
                            Sample(pl, d0, d1, f, pts, false);
                        }
                    }
                    if (!pl.Closed) pts.Add(f.In(pl.GetPoint3dAt(n - 1)));
                    return pts.Count >= 2;
                }
                closed = c.Closed;
                double len = c.GetDistanceAtParameter(c.EndParam);
                Sample(c, 0, len, f, pts, true);
                if (closed && pts.Count > 1 && V2.Dist(pts[0], pts[pts.Count - 1]) < 1e-9) pts.RemoveAt(pts.Count - 1);
                return pts.Count >= 2;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return false; }
        }

        static void Sample(Curve c, double d0, double d1, Frame f, List<V2> pts, bool withEnds)
        {
            double stepDu = f.Len(0.1);
            int n = (int)Math.Min(20000, Math.Max(2, Math.Ceiling((d1 - d0) / stepDu)));
            for (int i = withEnds ? 0 : 1; i < n + (withEnds ? 1 : 0); i++)
                pts.Add(f.In(c.GetPointAtDist(Math.Min(d1, d0 + (d1 - d0) * i / n))));
        }

        // ---------- writing ----------
        public static ObjectId Add(Transaction tr, BlockTableRecord ms, Entity e, string layer, string turnId)
        {
            e.Layer = layer;
            e.XData = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, Product.XDataApp),
                                       new TypedValue((int)DxfCode.ExtendedDataAsciiString, turnId));
            var id = ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            return id;
        }

        public static Polyline Poly(IList<V2> pts, Frame f, bool closed)
        {
            var p = new Polyline(pts.Count);
            for (int i = 0; i < pts.Count; i++) p.AddVertexAt(i, f.Out2(pts[i]), 0, 0, 0);
            p.Closed = closed;
            return p;
        }

        public static void HatchLoops(Transaction tr, BlockTableRecord ms, List<ObjectId> loops, string layer, string turnId, short aci, byte transparencyPct)
        {
            if (loops.Count == 0) return;
            var h = new Hatch();
            Add(tr, ms, h, layer, turnId);
            h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
            h.Associative = false;
            h.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
            h.Transparency = new Transparency((byte)(255 * (100 - transparencyPct) / 100));
            foreach (var id in loops) h.AppendLoop(HatchLoopTypes.Default, new ObjectIdCollection { id });
            h.EvaluateHatch(true);
        }
    }
}
