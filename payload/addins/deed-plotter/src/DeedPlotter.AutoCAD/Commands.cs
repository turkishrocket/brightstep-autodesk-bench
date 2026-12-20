using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Brightstep.Licensing;
using DeedPlotter.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Vertex = DeedPlotter.Core.Vertex;

[assembly: CommandClass(typeof(DeedPlotter.AutoCAD.Commands))]

namespace DeedPlotter.AutoCAD
{
    /// <summary>
    /// DEEDPLOT (palette), DEEDEDIT (reopen a plotted deed), DEEDWRITE (polyline -> description); DEEDPLOTDRAW is run by
    /// the palette's Plot button. Every command that changes the drawing does it in one Transaction (= one Undo step).
    /// </summary>
    public class Commands
    {
        static ILicenseCheck _license;

        internal static string Refusal()
        {
#if QA_NO_LICENSE
            return null;
#else
            _license ??= new EntitlementLicenseCheck(
                () => AcApp.GetSystemVariable("ONLINEUSERID") as string,
                new AutodeskEntitlementClient(),
                FileRecordStore.ForProduct(Product.Id),
                new SystemClock(),
                new LicenseOptions { AppId = Product.MarketplaceAppId, Product = Product.Id, SigningSalt = Product.SigningSalt, HostName = "AutoCAD" });
            var r = _license.Check();
            return r.MayRun ? null : r.Message + "\n\nBuy " + Product.Name + " on the Autodesk Marketplace: " + Product.BuyUrl;
#endif
        }

        static void Guard(Action<Document> body)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            try
            {
                var no = Refusal(); if (no != null) { AcApp.ShowAlertDialog(no); return; }
                if (!doc.Database.TileMode && Convert.ToInt32(AcApp.GetSystemVariable("CVPORT")) == 1) { AcApp.ShowAlertDialog(Product.PaperSpace); return; }
                body(doc);
            }
            catch (System.Exception ex)
            {
                var status = ex is Autodesk.AutoCAD.Runtime.Exception ae ? ae.ErrorStatus.ToString() : "";
                AcApp.ShowAlertDialog(Product.NothingChanged(status, ex.Message));
            }
        }

        [CommandMethod("BRIGHTSTEP_DPL", "DEEDPLOT", CommandFlags.Modal)]
        public void DeedPlot() => Guard(doc =>
        {
            if (Dwg.DrawingUnitsPerFoot(doc.Database, new Settings(), out var why) == null) { AcApp.ShowAlertDialog(why); return; }
            DeedPalette.Show(doc, null, ObjectId.Null);
        });

        [CommandMethod("BRIGHTSTEP_DPL", "DEEDEDIT", CommandFlags.Modal)]
        public void DeedEdit() => Guard(doc =>
        {
            var ed = doc.Editor;
            var o = new PromptEntityOptions("\nSelect a deed polyline drawn by Deed Plotter: ");
            o.SetRejectMessage("\nThat isn't a polyline."); o.AddAllowedClass(typeof(Polyline), true);
            var r = ed.GetEntity(o);
            if (r.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            DeedRecord rec;
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
                rec = Dwg.ReadRecord(tr, tr.GetObject(r.ObjectId, OpenMode.ForRead));
            if (rec == null) { AcApp.ShowAlertDialog("This polyline wasn't drawn by Deed Plotter, so it has no call table. DEEDWRITE writes a description of any closed polyline."); return; }
            DeedPalette.Show(doc, rec, r.ObjectId);
        });

        /// <summary>Run by the palette's Plot button: asks for the point of beginning (new deed) and draws in one Undo step.</summary>
        [CommandMethod("BRIGHTSTEP_DPL", "DEEDPLOTDRAW", CommandFlags.Modal | CommandFlags.NoHistory)]
        public void DeedPlotDraw() => Guard(doc =>
        {
            var st = DeedPalette.Current;
            var ed = doc.Editor; var db = doc.Database;
            if (st == null || st.Calls.Count == 0) { AcApp.ShowAlertDialog("There are no calls to plot. Paste the deed text in the Deed Plotter palette and click Read calls."); return; }
            var k = Dwg.DrawingUnitsPerFoot(db, st.Settings, out var why);
            if (k == null) { AcApp.ShowAlertDialog(why); return; }
            var calls = st.Calls.Select(c => c.Clone()).ToList();
            var plot = Plotter.Plot(calls, st.Settings);
            if (plot.SegmentCall.Count == 0) { AcApp.ShowAlertDialog("Nothing can be drawn yet: every call needs a bearing and a distance (curves: two of radius, arc, delta, chord and a direction). Fix the Check rows first."); return; }

            // replot in place when the palette came from DEEDEDIT and that polyline still exists
            ObjectId oldId = ObjectId.Null; Point3d pob; string layer = null;
            if (!st.EditingId.IsNull && !st.EditingId.IsErased)
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var old = tr.GetObject(st.EditingId, OpenMode.ForRead) as Polyline;
                    var rec = old == null ? null : Dwg.ReadRecord(tr, old);
                    if (rec != null) { oldId = st.EditingId; layer = old.Layer; }
                }
            if (!oldId.IsNull) pob = new Point3d(st.PobX, st.PobY, 0);
            else
            {
                DeedPalette.ClearPreview();
                var pr = ed.GetPoint(new PromptPointOptions("\nPoint of beginning (click, or type x,y): "));
                if (pr.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                pob = pr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            }
            DeedPalette.ClearPreview();

            var parse = new ParseResult { Calls = calls, DeedAreaSqFt = st.DeedAreaSqFt };
            var rows = Report.Rows(plot, parse);
            ObjectId newId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                if (!oldId.IsNull)
                {
                    var old = (Polyline)tr.GetObject(oldId, OpenMode.ForWrite);
                    foreach (var pid in Dwg.ReadParts(tr, db, old)) tr.GetObject(pid, OpenMode.ForWrite).Erase();
                    old.Erase();
                }
                layer ??= Dwg.NextDeedLayer(tr, db, st.Name);
                Dwg.Layer(tr, db, layer, 7);
                Dwg.Layer(tr, db, Product.LayerText, 7);
                Dwg.Layer(tr, db, Product.LayerGap, 1);
                var parts = new List<Handle>();
                void Add(Entity e) { ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }

                var pl = Dwg.MakePolyline(plot, pob, k.Value);
                pl.Layer = layer;
                Add(pl);

                double perimDu = plot.Perimeter * k.Value;
                double h = LabelHeight(db, perimDu);
                bool outsideLeft = Plotter.SignedArea(plot.Vertices) < 0;
                for (int sgi = 0; sgi < plot.SegmentCall.Count; sgi++)
                {
                    int ci = plot.SegmentCall[sgi];
                    var c = calls[ci];
                    var a = pl.GetPoint3dAt(sgi);
                    var b = sgi + 1 < pl.NumberOfVertices ? pl.GetPoint3dAt(sgi + 1) : pl.GetPoint3dAt(0);
                    plot.Curves.TryGetValue(ci, out var sol);
                    string text = Report.Label(c, sol, st.Settings);
                    if (st.Settings.CallNumbers) text = "(" + (ci + 1) + ") " + text;
                    var mt = Dwg.Label(a, b, pl.GetBulgeAt(sgi), text, h, outsideLeft);
                    mt.Layer = Product.LayerText;
                    Add(mt); parts.Add(mt.Handle);
                }
                if (!plot.Closed && plot.MisclosureDist > 0)
                {
                    var end = new Point3d(pob.X + plot.EndX * k.Value, pob.Y + plot.EndY * k.Value, pob.Z);
                    var gap = new Line(end, pob) { Layer = Product.LayerGap };
                    Add(gap); parts.Add(gap.Handle);
                }
                var ext = pl.GeometricExtents;
                var table = Dwg.ClosureTable(db, new Point3d(ext.MaxPoint.X + 6 * h, ext.MaxPoint.Y, pob.Z), rows, h,
                    "Closure: " + (string.IsNullOrWhiteSpace(st.Name) ? layer : st.Name.Trim()));
                table.Layer = Product.LayerText;
                Add(table); parts.Add(table.Handle);

                var rec = new DeedRecord { Name = st.Name ?? "", SourceText = st.SourceText ?? "", Settings = st.Settings.Clone(), Calls = calls,
                    DeedAreaSqFt = st.DeedAreaSqFt, PobX = pob.X, PobY = pob.Y };
                Dwg.WriteRecord(tr, pl, rec, parts);
                newId = pl.ObjectId;
                tr.Commit();
            }
            DeedPalette.Plotted(newId, pob);
            int checks = calls.Count(c => !c.IsOk);
            ed.WriteMessage("\nDeed plotted on layer " + layer + ": " + plot.SegmentCall.Count + " calls drawn" +
                (plot.NotDrawn > 0 ? ", " + plot.NotDrawn + " not drawn" : "") + (checks > 0 ? ", " + checks + " need checking" : "") + ". " +
                string.Join("; ", rows.Where(r => r.label == "Misclosure" || r.label == "Precision" || r.label == "Computed area").Select(r => r.label + " " + r.value)) +
                ". One Undo removes it.");
        });

        /// <summary>0.1 inch on paper at DIMSCALE; with DIMSCALE 1 the text is sized to the tract (1/150 of its perimeter).</summary>
        static double LabelHeight(Database db, double perimeterDu)
        {
            double paper = db.Insunits == UnitsValue.Meters ? 0.0025 : 0.1 / 12.0;
            double ds = db.Dimscale;
            if (ds > 1) return paper * ds;
            return Math.Max(perimeterDu / 150.0, 1e-3);
        }

        [CommandMethod("BRIGHTSTEP_DPL", "DEEDWRITE", CommandFlags.Modal)]
        public void DeedWrite() => Guard(doc =>
        {
            var ed = doc.Editor; var db = doc.Database;
            var k = Dwg.DrawingUnitsPerFoot(db, new Settings(), out var why);
            if (k == null) { AcApp.ShowAlertDialog(why); return; }
            var o = new PromptEntityOptions("\nSelect a closed polyline (the tract): ");
            o.SetRejectMessage("\nThat isn't a polyline."); o.AddAllowedClass(typeof(Polyline), true);
            var r = ed.GetEntity(o);
            if (r.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            var verts = new List<Vertex>(); var pts = new List<Point3d>(); double rot = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var pl = (Polyline)tr.GetObject(r.ObjectId, OpenMode.ForRead);
                int n = pl.NumberOfVertices;
                bool closedByPoint = n > 2 && pl.GetPoint2dAt(0).GetDistanceTo(pl.GetPoint2dAt(n - 1)) < 1e-6;
                if (!pl.Closed && !closedByPoint) { AcApp.ShowAlertDialog("That polyline is open. DEEDWRITE describes a closed tract: close it (PEDIT, Close) and run DEEDWRITE again."); return; }
                if (closedByPoint && !pl.Closed) n--;
                // the record's own conversion when the polyline is a plotted deed (meter drawings use the foot type it was plotted with)
                var rec = Dwg.ReadRecord(tr, pl);
                if (rec != null) { rot = rec.Settings.RotationDeg; k = Dwg.DrawingUnitsPerFoot(db, rec.Settings, out _) ?? k; }
                for (int i = 0; i < n; i++)
                {
                    var p = pl.GetPoint3dAt(i);
                    pts.Add(p);
                    verts.Add(new Vertex(p.X / k.Value, p.Y / k.Value, pl.GetBulgeAt(i)));
                }
            }
            if (verts.Count < 3) { AcApp.ShowAlertDialog("A tract needs three or more corners."); return; }
            var pp = new PromptPointOptions("\nPoint of beginning: click a corner, or press Enter for the polyline's first corner: ") { AllowNone = true };
            var pr = ed.GetPoint(pp);
            if (pr.Status != PromptStatus.OK && pr.Status != PromptStatus.None) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            int start = 0;
            if (pr.Status == PromptStatus.OK)
            {
                var w = pr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                start = Enumerable.Range(0, pts.Count).OrderBy(i => new Point2d(pts[i].X, pts[i].Y).GetDistanceTo(new Point2d(w.X, w.Y))).First();
            }
            var text = Writer.Describe(verts, start, new Writer.Options { RotationDeg = rot });
            var kw = new PromptKeywordOptions("\nPut the description [MText/Clipboard] <Clipboard>: ", "MText Clipboard") { AllowNone = true };
            var kr = ed.GetKeywords(kw);
            if (kr.Status != PromptStatus.OK && kr.Status != PromptStatus.None) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            if (kr.Status == PromptStatus.OK && kr.StringResult == "MText")
            {
                var at = ed.GetPoint("\nTop-left corner of the description text: ");
                if (at.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                double perim = 0;
                for (int i = 0; i < pts.Count; i++) perim += pts[i].DistanceTo(pts[(i + 1) % pts.Count]);
                double h = LabelHeight(db, perim);
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    Dwg.Layer(tr, db, Product.LayerText, 7);
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var mt = new MText { Contents = text.Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}").Replace("\n", "\\P"), TextHeight = h, Width = 80 * h,
                        Location = at.Value.TransformBy(ed.CurrentUserCoordinateSystem), Attachment = AttachmentPoint.TopLeft, Layer = Product.LayerText };
                    ms.AppendEntity(mt); tr.AddNewlyCreatedDBObject(mt, true);
                    tr.Commit();
                }
                ed.WriteMessage("\nDescription placed as MText (" + verts.Count + " calls). One Undo removes it.");
            }
            else
            {
                System.Windows.Clipboard.SetText(text);
                ed.WriteMessage("\nDescription copied to the clipboard (" + verts.Count + " calls). Paste it into your document.");
            }
        });
    }
}
