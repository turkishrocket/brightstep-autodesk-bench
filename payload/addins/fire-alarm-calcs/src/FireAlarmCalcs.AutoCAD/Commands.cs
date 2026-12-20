using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Brightstep.Licensing;
using FireAlarmCalcs.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(FireAlarmCalcs.AutoCAD.Commands))]

namespace FireAlarmCalcs.AutoCAD
{
    /// <summary>The office tables file (devices with citations, battery sizes). Default path in the user's AppData; the palette can open another.</summary>
    internal static class Office
    {
        public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Brightstep", Product.Id, "office-device-table.json");
        public static string PathInUse = DefaultPath;
        static OfficeTables _t;
        static DateTime _stamp;
        /// <summary>QA r3 m8: the shared file is read again whenever it changed on disk (a colleague's save is seen at the next count).</summary>
        public static OfficeTables Tables { get { if (_t == null || Stamp(PathInUse) != _stamp) Load(PathInUse); return _t; } }
        static DateTime Stamp(string path) { try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; } catch (IOException) { return DateTime.MinValue; } catch (UnauthorizedAccessException) { return DateTime.MinValue; } }

        public static string Load(string path)
        {
            PathInUse = path; _stamp = Stamp(path);
            try { _t = File.Exists(path) ? JsonFile.Read<OfficeTables>(File.ReadAllText(path)) ?? new OfficeTables() : new OfficeTables(); return null; }
            catch (System.Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.Serialization.SerializationException)
            { _t = new OfficeTables(); return "Could not read " + path + ": " + ex.Message; }
        }

        /// <summary>Saves; returns the problems (nothing saved) or null.</summary>
        public static List<string> Save(OfficeTables t, string path)
        {
            var p = JsonFile.OfficeProblems(t);
            if (p.Count > 0) return p;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var ms = new MemoryStream()) { JsonFile.SaveOffice(t, ms); File.WriteAllBytes(path, ms.ToArray()); }
            _t = t; PathInUse = path; _stamp = Stamp(path);
            return null;
        }
    }

    /// <summary>
    /// FACALCS opens the palette (Devices, Circuits, Result, Checks). The palette's buttons run the other commands, so
    /// every drawing change is a command: FACALCSASSIGN (circuit XData, one Undo), FACALCSLENGTH (NAC length from a
    /// polyline, setup only), FACALCSTABLES (native tables, one Undo), FACALCSEXCEL. Count only reads.
    /// </summary>
    public class Commands
    {
        static ILicenseCheck _license;
        /// <summary>The NAC the palette asks a length for (set before FACALCSLENGTH runs).</summary>
        internal static string PendingNac = "";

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
                body(doc);
            }
            catch (System.Exception ex)
            {
                var status = ex is Autodesk.AutoCAD.Runtime.Exception ae ? ae.ErrorStatus.ToString() : "";
                AcApp.ShowAlertDialog("Nothing was changed. The reason: " + (status.Length > 0 ? "AutoCAD reported \"" + status + "\". " : "") + ex.Message);
            }
        }

        /// <summary>One read of the whole drawing and the calculation. Writes nothing (SPEC H4).</summary>
        internal static (Result result, DrawingSetup setup, Dictionary<string, ObjectId> ids, List<BlockInstance> blocks) Count(Document doc)
        {
            var db = doc.Database;
            var ids = new Dictionary<string, ObjectId>();
            List<BlockInstance> blocks; DrawingSetup setup; Dictionary<string, double?> routes;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                blocks = Dwg.ReadBlocks(tr, db, ids);
                setup = Dwg.ReadSetup(tr, db);
                routes = ReadRoutes(tr, db, setup);
            }
            var office = Office.Tables;
            var r = Calc.Run(blocks, setup, office, (int)db.Insunits, routes);
            r.CountedAt = DateTime.Now; r.Fingerprint = Calc.Fingerprint(blocks, setup, office, (int)db.Insunits, routes);
            return (r, setup, ids, blocks);
        }

        /// <summary>QA r3 M2: every picked route (by its stored handle) read again now, in ft or m. Erased, not a curve, or a
        /// drawing whose units cannot be read = null (Check).</summary>
        internal static Dictionary<string, double?> ReadRoutes(Transaction tr, Database db, DrawingSetup setup)
        {
            var d = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase);
            var factor = Units.PolylineFactor((int)db.Insunits);
            foreach (var n in setup.Nacs ?? new List<NacInput>())
            {
                var h = n.Route; if (h.Length == 0 || d.ContainsKey(h)) continue;
                d[h] = null;
                if (factor == null) continue;
                long v;
                try { v = Convert.ToInt64(h, 16); } catch (FormatException) { continue; } catch (OverflowException) { continue; }
                if (!db.TryGetObjectId(new Handle(v), out var id) || id.IsNull || id.IsErased || !id.IsValid) continue;
                if (tr.GetObject(id, OpenMode.ForRead, false) is Curve c)
                    d[h] = Math.Round((c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam)) * factor.Value, 6);
            }
            return d;
        }

        /// <summary>Our placed tables whose count no longer matches the drawing (read only). QA M2.</summary>
        internal static int OutOfDateTables(Document doc, string fingerprint)
        {
            var db = doc.Database; int n = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                foreach (var id in Dwg.OurTables(tr, db)) { var (fp, stale) = Dwg.TableTag((Table)tr.GetObject(id, OpenMode.ForRead)); if (fp != fingerprint && !stale) n++; }
            return n;
        }

        /// <summary>FACALCS (a command, one Undo step): every placed table made before a later edit gets a STALE title and
        /// every status cell CHECK, so an old PASS can never plot after a revision (QA M2). Returns how many were marked.</summary>
        static int MarkStaleTables(Document doc, string fingerprint)
        {
            var db = doc.Database; int n = 0;
            if (OutOfDateTables(doc, fingerprint) == 0) return 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                if (Dwg.LayerLocked(tr, db)) return 0;
                foreach (var id in Dwg.OurTables(tr, db))
                {
                    var t = (Table)tr.GetObject(id, OpenMode.ForRead);
                    var (fp, stale) = Dwg.TableTag(t);
                    if (fp == fingerprint || stale) continue;
                    t.UpgradeOpen();
                    for (int r = 0; r < t.Rows.Count; r++)
                        for (int c = 0; c < t.Columns.Count; c++)
                        {
                            if (r == 0 && c > 0) continue;
                            var old = t.Cells[r, c].TextString ?? "";
                            var now = r == 0 ? Report.StaleTitle + " (was: " + old + ")" : Report.StaleCell(old);
                            if (now != old) t.Cells[r, c].TextString = Dwg.Esc(now);
                        }
                    Dwg.TagTable(tr, db, t, fp, true);
                    n++;
                }
                tr.Commit();
            }
            return n;
        }

        internal static void SaveSetup(Document doc, DrawingSetup s)
        {
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction()) { Dwg.WriteSetup(tr, doc.Database, s); tr.Commit(); }
        }

        [CommandMethod("BRIGHTSTEP_FAC", "FACALCS", CommandFlags.Modal)]
        public void Main() => Guard(doc =>
        {
            var (r, _, _, _) = Count(doc);
            var n = MarkStaleTables(doc, r.Fingerprint);
            if (n > 0) doc.Editor.WriteMessage("\n" + n + " placed table(s) were made before the drawing changed: marked STALE, every row CHECK. Place tables again.");
            Palette.Show(doc);
        });

        [CommandMethod("BRIGHTSTEP_FAC", "FACALCSASSIGN", CommandFlags.Modal)]
        public void Assign() => Guard(doc =>
        {
            var ed = doc.Editor; var db = doc.Database;
            var sel = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\nSelect the devices on one circuit: " }, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") }));
            if (sel.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            var name = ed.GetString(new PromptStringOptions("\nCircuit name for " + sel.Value.Count + " devices (e.g. N1-2; blank removes the assignment): ") { AllowSpaces = true });
            if (name.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var id in sel.Value.GetObjectIds()) Dwg.SetCircuit(tr, db, id, name.StringResult);
                tr.Commit();
            }
            var c = Circuit.Normalize(name.StringResult);
            ed.WriteMessage(c.Length == 0 ? "\nRemoved the assigned circuit from " + sel.Value.Count + " blocks." : "\nAssigned circuit " + c + " to " + sel.Value.Count + " blocks. One Undo removes it.");
            Palette.Refresh();
        });

        [CommandMethod("BRIGHTSTEP_FAC", "FACALCSLENGTH", CommandFlags.Modal)]
        public void Length() => Guard(doc =>
        {
            var ed = doc.Editor; var db = doc.Database;
            var nac = PendingNac;
            if (string.IsNullOrWhiteSpace(nac))
            {
                var s = ed.GetString(new PromptStringOptions("\nNAC circuit name: ") { AllowSpaces = true });
                if (s.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(s.StringResult)) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                nac = s.StringResult;
            }
            PendingNac = "";
            var factor = Units.PolylineFactor((int)db.Insunits);
            if (factor == null) { AcApp.ShowAlertDialog("This drawing's units (INSUNITS) are not inches, feet, millimeters, centimeters or meters, so a drawn length can't be read safely. Type the length on the Circuits tab, or set the units with UNITS."); return; }
            var opt = new PromptEntityOptions("\nPick the wire route polyline or line of NAC " + Circuit.Normalize(nac) + ": ");
            opt.SetRejectMessage("\nA polyline, line or arc, please."); opt.AddAllowedClass(typeof(Curve), false);
            var pr = ed.GetEntity(opt);
            if (pr.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            double len;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var c = (Curve)tr.GetObject(pr.ObjectId, OpenMode.ForRead);
                len = c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam);
            }
            var unit = Units.LengthUnit((int)db.Insunits);
            DrawingSetup setup;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction()) setup = Dwg.ReadSetup(tr, db);
            var n = setup.Nac(nac);
            n.Length = Math.Round(len * factor.Value, 2); n.LengthSource = "polyline " + pr.ObjectId.Handle; n.RouteHandle = pr.ObjectId.Handle.ToString();
            var lenErr = Ranges.Check(Ranges.LengthField(Units.LengthUnit((int)db.Insunits)), n.Length);
            if (lenErr != null) { AcApp.ShowAlertDialog("Not saved. NAC " + n.Circuit + " length " + lenErr + ". Pick the route again, or type the length on the Circuits tab."); return; }
            using (var tr = db.TransactionManager.StartTransaction()) { Dwg.WriteSetup(tr, db, setup); tr.Commit(); }
            ed.WriteMessage("\nNAC " + n.Circuit + ": " + Fmt.N(n.Length.Value, 1) + " " + unit + " from the picked route.");
            Palette.Refresh();
        });

        [CommandMethod("BRIGHTSTEP_FAC", "FACALCSTABLES", CommandFlags.Modal)]
        public void Tables() => Guard(doc =>
        {
            var ed = doc.Editor; var db = doc.Database;
            var (r, setup, _, _) = Count(doc);
            if (r.Panels.Count == 0) { AcApp.ShowAlertDialog("No panel yet. Add a panel on the Circuits tab first."); return; }
            Point3d at; ObjectId space;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                if (Dwg.LayerLocked(tr, db)) { AcApp.ShowAlertDialog("Layer " + Product.Layer + " is locked. Unlock it and try again. Nothing was changed."); return; }
                var old = Dwg.OurTables(tr, db);
                var first = old.Select(id => (Table)tr.GetObject(id, OpenMode.ForRead)).FirstOrDefault();
                if (first != null) { at = first.Position; space = first.OwnerId; }
                else { at = Point3d.Origin; space = ObjectId.Null; }
            }
            if (space.IsNull)
            {
                var pp = ed.GetPoint("\nTop-left corner of the fire alarm tables (a layout sheet plots them with the set): ");
                if (pp.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                at = pp.Value.TransformBy(ed.CurrentUserCoordinateSystem); space = db.CurrentSpaceId;
            }
            double h = TextHeight(db, space);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var id in Dwg.OurTables(tr, db)) tr.GetObject(id, OpenMode.ForWrite).Erase();
                Dwg.Layer(tr, db);
                var btr = (BlockTableRecord)tr.GetObject(space, OpenMode.ForWrite);
                var y = at.Y;
                var sets = r.Panels.Select(p => Report.Battery(r, p)).ToList();
                sets.Add(Report.VoltageDrop(r)); sets.Add(Report.Legend(r));
                if (r.Checks.Count > 0) { var ch = new List<string[]> { new[] { "NOT COUNTED OR NOT PROVEN (" + r.Checks.Count + ")" } }; ch.AddRange(Report.Checks(r).Select(x => x.Take(3).ToArray())); sets.Add(ch); }
                foreach (var rows in sets)
                {
                    var t = new Table(); t.SetDatabaseDefaults(db); t.Layer = Product.Layer; t.Position = new Point3d(at.X, y, at.Z);
                    btr.AppendEntity(t); tr.AddNewlyCreatedDBObject(t, true);
                    Fill(t, rows, h);
                    Dwg.TagTable(tr, db, t, r.Fingerprint);
                    y -= t.Height + 3 * h;
                }
                tr.Commit();
            }
            Palette.Refresh();
            ed.WriteMessage("\nPlaced " + (r.Panels.Count + 2 + (r.Checks.Count > 0 ? 1 : 0)) + " tables on layer " + Product.Layer + ". A rerun replaces them in place. One Undo removes them.");
        });

        /// <summary>3/32 in (2.5 mm) on paper: real size on a layout; times DIMSCALE in model space.</summary>
        static double TextHeight(Database db, ObjectId space)
        {
            bool metric = db.Measurement == MeasurementValue.Metric;
            double h = metric ? 2.5 : 0.09375;
            if (space == SymbolUtilityServices.GetBlockModelSpaceId(db)) h *= db.Dimscale > 0 ? db.Dimscale : 1;
            return h;
        }

        static void Fill(Table t, List<string[]> rows, double h)
        {
            int cols = rows.Max(r => r.Length);
            t.SetSize(rows.Count, cols);
            for (int c = 0; c < cols; c++)
            {
                int longest = rows.Skip(1).Select(r => c < r.Length ? (r[c] ?? "").Length : 0).DefaultIfEmpty(0).Max();
                t.Columns[c].Width = Math.Max(6, Math.Min(40, longest + 2)) * h * 0.9;
            }
            if (cols > 1) t.MergeCells(CellRange.Create(t, 0, 0, 0, cols - 1));
            for (int r = 0; r < rows.Count; r++)
            {
                t.Rows[r].Height = h * 2.2;
                for (int c = 0; c < cols; c++)
                {
                    if (r == 0 && c > 0) continue;
                    t.SetTextHeight(r, c, r == 0 ? h * 1.4 : h);
                    t.SetTextString(r, c, c < rows[r].Length ? Dwg.Esc(rows[r][c] ?? "") : "");
                }
            }
            t.GenerateLayout();
        }

        [CommandMethod("BRIGHTSTEP_FAC", "FACALCSEXCEL", CommandFlags.Modal)]
        public void Excel() => Guard(doc =>
        {
            var (r, setup, _, _) = Count(doc);
            var db = doc.Database;
            var baseName = string.IsNullOrEmpty(db.Filename) ? "Drawing" : Path.GetFileNameWithoutExtension(db.Filename);
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = baseName + " Fire Alarm Calcs.xlsx", Title = "Save the fire alarm calculations" };
            var dir = string.IsNullOrEmpty(db.Filename) ? "" : Path.GetDirectoryName(db.Filename);
            if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
            if (dlg.ShowDialog() != true) return;
            try
            {
                using (var f = new FileStream(dlg.FileName, FileMode.Create, FileAccess.Write))
                    Report.Workbook(f, r, baseName + ".dwg", DateTime.Now, Office.Tables, setup.Panels);
                doc.Editor.WriteMessage("\nSaved " + dlg.FileName + ".");
            }
            catch (IOException ex) { AcApp.ShowAlertDialog("Could not save " + dlg.FileName + ": " + ex.Message + " (is it open in Excel?)"); }
        });
    }
}
