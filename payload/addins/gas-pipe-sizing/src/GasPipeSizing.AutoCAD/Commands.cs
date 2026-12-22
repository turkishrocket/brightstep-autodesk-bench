using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Brightstep.Licensing;
using GasPipeSizing.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(GasPipeSizing.AutoCAD.Commands))]

namespace GasPipeSizing.AutoCAD
{
    /// <summary>
    /// GASSIZE: one command, one window. Size reads the drawing in a transaction that is never committed and writes
    /// nothing. Write labels and Place schedule each change the drawing in one Transaction (one Undo). GA AutoCAD .NET only.
    /// </summary>
    public class Commands
    {
        static ILicenseCheck _license;
        static readonly Dictionary<string, Choices> _byDrawing = new Dictionary<string, Choices>(StringComparer.OrdinalIgnoreCase);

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

        [CommandMethod("BRIGHTSTEP_GPS", "GASSIZE", CommandFlags.Modal)]
        public void Run()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            try
            {
                var db = doc.Database; var ed = doc.Editor;
                if (!db.TileMode && Convert.ToInt32(AcApp.GetSystemVariable("CVPORT")) == 1) { AcApp.ShowAlertDialog(Product.PaperSpace); return; }
                int dbIns = (int)db.Insunits;
                string unitsNote = Product.UnitsNote(dbIns);
                var c = Prepare(doc);
                // QA r2 M3: a drawing with no unit uses only the unit the user picked (0 = not picked: the sizer refuses)
                int Ins() => Units.Known(dbIns) ? dbIns : c.Unit;
                SizeResult result = null;
                while (true)
                {
                    var win = new SizeWindow(c, result, unitsNote, r => SaveCsv(doc, r));
                    if (AcApp.ShowModalWindow(win) != true) return;
                    switch (win.Action)
                    {
                        case Next.PickMeter:
                            {
                                var o = new PromptPointOptions("\nClick the meter (the open end where the gas enters; Endpoint snap): ");
                                var p = ed.GetPoint(o);
                                if (p.Status == PromptStatus.OK)
                                {
                                    var w = p.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                                    c.HasMeter = true; c.MeterX = w.X; c.MeterY = w.Y; c.MeterZ = w.Z; result = null;
                                }
                                break;
                            }
                        case Next.Size:
                            {
                                var no = Refusal(); if (no != null) { AcApp.ShowAlertDialog(no); break; }
                                result = Size(db, c, Ins());
                                break;
                            }
                        case Next.ShowSection:
                            if (result != null && win.Row >= 0 && win.Row < result.Sections.Count)
                            {
                                var s = result.Sections[win.Row];
                                var path = s.PathToMeter.Select(id => result.Sections.First(x => x.Id == id)).ToList();
                                Show(doc, result, path.SelectMany(x => x.Handles).ToList(), path.Min(x => x.MinX), path.Min(x => x.MinY), path.Max(x => x.MaxX), path.Max(x => x.MaxY),
                                    "Section " + s.Id + " (" + s.From + " to " + s.To + "): " + (s.Sized ? s.Size : "not sized") + ", highlighted with its path to the meter");
                            }
                            break;
                        case Next.ShowCheck:
                            if (result != null && win.Row >= 0 && win.Row < result.Checks.Count)
                            {
                                var k = result.Checks[win.Row];
                                Show(doc, result, k.Handles.ToList(), k.MinX, k.MinY, k.MaxX, k.MaxY, k.Reason);
                            }
                            break;
                        case Next.WriteLabels:
                            {
                                var no = Refusal(); if (no != null) { AcApp.ShowAlertDialog(no); break; }
                                result = Size(db, c, Ins());   // stateless: sized again from the drawing as it is now
                                if (!result.CanWrite) { AcApp.ShowAlertDialog("Nothing was written: the drawing changed and something now needs a fix (see Checks)."); break; }
                                WriteLabels(doc, result, c, Ins());
                                return;   // the command ends here so Undo removes exactly this write
                            }
                        case Next.PlaceSchedule:
                            {
                                var no = Refusal(); if (no != null) { AcApp.ShowAlertDialog(no); break; }
                                result = Size(db, c, Ins());
                                if (!result.CanWrite) { AcApp.ShowAlertDialog("Nothing was placed: the drawing changed and something now needs a fix (see Checks)."); break; }
                                PlaceSchedule(doc, result, c, Ins());
                                return;   // one Undo step
                            }
                        default: return;
                    }
                }
            }
            catch (System.Exception ex)
            {
                var status = ex is Autodesk.AutoCAD.Runtime.Exception ae ? ae.ErrorStatus.ToString() : "";
                AcApp.ShowAlertDialog(Product.NothingChanged(status, ex.Message));
            }
        }

        /// <summary>Choices for this drawing: layers (gas layers checked by default), the saved name map.</summary>
        static Choices Prepare(Document doc)
        {
            var db = doc.Database;
            List<string> names; Dictionary<string, double> map;
            int unit;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction()) { names = Reader.LayerNames(tr, db); map = Dwg.ReadMap(tr, db); unit = Dwg.ReadUnit(tr, db); }
            string key = doc.Name ?? "";
            if (!_byDrawing.TryGetValue(key, out var c)) { c = new Choices { Map = map, Unit = unit }; _byDrawing[key] = c; }
            var was = c.Layers.ToDictionary(l => l.Name, l => l.On, StringComparer.OrdinalIgnoreCase);
            c.Layers = names.Where(n => !n.Equals(Product.Layer, StringComparison.OrdinalIgnoreCase))
                .Select(n => new LayerView { Name = n, On = was.TryGetValue(n, out var on) ? on : NameMap.DefaultGasLayer(n) }).ToList();
            return c;
        }

        /// <summary>Reads everything again, drawing-wide, in a transaction that is never committed, and sizes it.</summary>
        static SizeResult Size(Database db, Choices c, int ins)
        {
            var layers = c.Layers.Where(l => l.On).Select(l => l.Name).ToList();
            SizeInput input; List<Dwg.Label> labels;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            { input = Reader.Read(tr, db, layers); labels = Dwg.Labels(tr, db); }
            var opt = new SizeOptions { Insunits = ins, HasMeter = c.HasMeter, MeterX = c.MeterX, MeterY = c.MeterY, MeterZ = c.MeterZ, HeatingValue = c.HeatingValue, ExtraFeet = c.ExtraFeet, NameMap = c.Map, LabelPrefix = c.Prefix };
            var r = Sizer.Run(input, opt);
            // labels the user edited by hand are kept: say what the new size is (information, TCP r5 lesson)
            foreach (var l in labels.Where(x => x.Edited))
            {
                var sec = r.Sections.FirstOrDefault(s => s.Handles.Contains(l.Piece));
                r.Checks.Add(new CheckRow { Reason = "Label edited by hand (\"" + l.Contents + "\"): it is kept" + (sec != null && sec.Sized ? ", new size " + sec.Size : ""), Handles = new[] { l.Id.Handle.ToString() }, MinX = sec?.LabelX ?? 0, MinY = sec?.LabelY ?? 0, MaxX = sec?.LabelX ?? 0, MaxY = sec?.LabelY ?? 0 });
            }
            return r;
        }

        /// <summary>Zooms to the box and highlights the entities until Enter; nothing is written.</summary>
        static void Show(Document doc, SizeResult r, List<string> handles, double x0, double y0, double x1, double y1, string what)
        {
            var db = doc.Database; var ed = doc.Editor;
            double pad = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.15, 48 / r.InchesPerUnit);
            Zoom(ed, new Point3d(x0 - pad, y0 - pad, 0), new Point3d(x1 + pad, y1 + pad, 0));
            var ids = new List<ObjectId>();
            foreach (var h in handles.Distinct())
            {
                var hex = (h ?? "").Split(':')[0];
                if (!long.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) continue;
                if (db.TryGetObjectId(new Handle(v), out var id) && !id.IsErased) ids.Add(id);
            }
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) e.Highlight();
                ed.UpdateScreen();
                var o = new PromptKeywordOptions("\n" + what + ". Press Enter to go back: ") { AllowNone = true };
                o.Keywords.Add("Back"); o.Keywords.Default = "Back";
                ed.GetKeywords(o);
                foreach (var id in ids) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) e.Unhighlight();
            }
        }

        static void Zoom(Editor ed, Point3d min, Point3d max)
        {
            using (var view = ed.GetCurrentView())
            {
                var wcs2dcs = (Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) *
                               Matrix3d.Displacement(view.Target - Point3d.Origin) *
                               Matrix3d.PlaneToWorld(view.ViewDirection)).Inverse();
                var a = min.TransformBy(wcs2dcs); var b = max.TransformBy(wcs2dcs);
                double w = Math.Abs(b.X - a.X), h = Math.Abs(b.Y - a.Y);
                double ratio = view.Width / view.Height;
                if (w / Math.Max(h, 1e-9) > ratio) h = w / ratio; else w = h * ratio;
                view.CenterPoint = new Point2d((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                view.Width = Math.Max(w, 1e-6); view.Height = Math.Max(h, 1e-6);
                ed.SetCurrentView(view);
            }
        }

        static string SaveCsv(Document doc, SizeResult r)
        {
            var name = string.IsNullOrEmpty(doc.Database.Filename) ? "Drawing" : Path.GetFileNameWithoutExtension(doc.Database.Filename);
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = name + " Gas Pipe Sizing.csv", Title = "Save the gas pipe sizing" };
            var dir = string.IsNullOrEmpty(doc.Database.Filename) ? "" : Path.GetDirectoryName(doc.Database.Filename);
            if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
            if (dlg.ShowDialog() != true) return null;
            try { File.WriteAllText(dlg.FileName, Report.Csv(r, name + ".dwg", DateTime.Now), new System.Text.UTF8Encoding(true)); return "Saved " + dlg.FileName; }
            catch (System.Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return "Could not save " + dlg.FileName + ": " + ex.Message + " (is it open in Excel?)"; }
        }

        static double TextHeight(Database db, Choices c, int ins) => c.TextHeight * (db.Dimscale > 0 ? db.Dimscale : 1) / Units.InchesPerUnit(ins);

        /// <summary>One size label per section, mid-section and parallel to it, on layer G-GAS-SIZE, in one transaction
        /// (one Undo). Our unedited labels are replaced; a label edited by hand is kept and no new label is put on its section.</summary>
        static void WriteLabels(Document doc, SizeResult r, Choices c, int ins)
        {
            var db = doc.Database; var ed = doc.Editor;
            using (var tr0 = db.TransactionManager.StartOpenCloseTransaction())
                if (Dwg.LayerLocked(tr0, db)) { AcApp.ShowAlertDialog("The layer " + Product.Layer + " is locked. Unlock it and write the labels again.\nNothing was changed."); return; }
            double h = TextHeight(db, c, ins);
            int written = 0, replaced = 0, kept = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layer = Dwg.EnsureLayer(tr, db); Dwg.EnsureRegApp(tr, db);
                var keepPieces = new HashSet<string>();
                foreach (var l in Dwg.Labels(tr, db))
                {
                    if (l.Edited) { kept++; keepPieces.Add(l.Piece); continue; }
                    ((Entity)tr.GetObject(l.Id, OpenMode.ForWrite)).Erase(); replaced++;
                }
                var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                foreach (var s in r.Sections)
                {
                    if (!s.Sized || s.Handles.Any(keepPieces.Contains)) continue;
                    var text = Report.LabelText(s, c.Prefix);
                    var contents = Dwg.Esc(text);
                    double off = h * 0.75;
                    var at = new Point3d(s.LabelX - Math.Sin(s.LabelAngle) * off, s.LabelY + Math.Cos(s.LabelAngle) * off, s.LabelZ);
                    var mt = new MText { Contents = contents, TextHeight = h, Location = at, Attachment = AttachmentPoint.BottomCenter, Rotation = s.LabelAngle, LayerId = layer };
                    mt.SetDatabaseDefaults(db); mt.LayerId = layer; mt.TextHeight = h;
                    space.AppendEntity(mt); tr.AddNewlyCreatedDBObject(mt, true);
                    mt.XData = Dwg.LabelXdata(mt.Contents, s.Handles.FirstOrDefault());
                    written++;
                }
                Dwg.WriteMap(tr, db, c.Map);
                if (!Units.Known((int)db.Insunits)) Dwg.WriteUnit(tr, db, c.Unit);
                tr.Commit();
            }
            ed.WriteMessage("\n" + written + " size labels written on layer " + Product.Layer + (replaced > 0 ? " (" + replaced + " old labels replaced)" : "") + (kept > 0 ? "; " + kept + " labels you edited were kept" : "") + ". UNDO removes this in one step.");
        }

        /// <summary>Places (or replaces in place) the "Gas Pipe Sizing" table in one transaction: one Undo removes it.</summary>
        static void PlaceSchedule(Document doc, SizeResult r, Choices c, int ins)
        {
            var db = doc.Database; var ed = doc.Editor;
            Point3d? old = null; ObjectId oldId;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                oldId = Dwg.RecordedTable(tr, db);
                if (!oldId.IsNull && tr.GetObject(oldId, OpenMode.ForRead) is Table ot) old = ot.Position;
                if (Dwg.LayerLocked(tr, db)) { AcApp.ShowAlertDialog("The layer " + Product.Layer + " is locked. Unlock it and place the schedule again.\nNothing was changed."); return; }
            }
            Point3d at;
            if (old.HasValue) at = old.Value;
            else
            {
                var pr = ed.GetPoint("\nTop-left corner of the gas pipe sizing schedule: ");
                if (pr.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                at = pr.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            }
            double h = TextHeight(db, c, ins);
            var rows = new List<string[]> { new[] { "GAS PIPE SIZING" }, new[] { Report.Hero(r) }, new[] { Report.Basis(r) }, Report.Header };
            rows.AddRange(Report.SectionRows(r));
            rows.Add(new[] { "Check the result against your local code and utility." });
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layer = Dwg.EnsureLayer(tr, db);
                if (!oldId.IsNull && tr.GetObject(oldId, OpenMode.ForWrite) is Table prev) prev.Erase();
                var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var t = new Table(); t.SetDatabaseDefaults(db); t.LayerId = layer; t.Position = at;
                space.AppendEntity(t); tr.AddNewlyCreatedDBObject(t, true);
                Fill(t, rows, h, new double[] { 7, 14, 14, 9, 24, 10, 8, 7, 10, 7 });
                Dwg.WriteTable(tr, db, t.Handle.ToString());
                Dwg.WriteMap(tr, db, c.Map);
                if (!Units.Known((int)db.Insunits)) Dwg.WriteUnit(tr, db, c.Unit);
                tr.Commit();
            }
            ed.WriteMessage("\nGas pipe sizing schedule " + (old.HasValue ? "replaced" : "placed") + " on layer " + Product.Layer + ". UNDO removes it in one step.");
        }

        static void Fill(Table t, List<string[]> rows, double h, double[] widthsInH)
        {
            int cols = widthsInH.Length;
            t.SetSize(rows.Count, cols);
            for (int c = 0; c < cols; c++) t.Columns[c].Width = widthsInH[c] * h;
            for (int r = 0; r < rows.Count; r++)
            {
                t.Rows[r].Height = h * 2.2;
                if (rows[r].Length == 1 && r > 0) t.MergeCells(CellRange.Create(t, r, 0, r, cols - 1));
                for (int c = 0; c < cols; c++)
                {
                    t.SetTextHeight(r, c, r == 0 ? h * 1.5 : h);
                    t.SetTextString(r, c, c < rows[r].Length ? Dwg.Esc(rows[r][c] ?? "") : "");
                }
            }
            t.GenerateLayout();
        }
    }
}
