using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Brightstep.Licensing;
using FireTruckTurning.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(FireTruckTurning.AutoCAD.Commands))]

namespace FireTruckTurning.AutoCAD
{
    /// <summary>
    /// FIRETRUCK (draw a turn), FIRETRUCKUPDATE (recompute every turn), FIRETRUCKVEHICLE (vehicle library).
    /// GA AutoCAD .NET only. Each command that changes the drawing does it in one Transaction (one Undo step).
    /// </summary>
    public class Commands
    {
        static ILicenseCheck _license;
        const string Group = "BRIGHTSTEP_FTT";
        /// <summary>Added to the clearance: obstacle curves are read as chords within 0.1 in; this keeps them on the safe side.</summary>
        internal const double ReadPadFt = 0.01;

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

        static void Guard(Action<Document, int> body)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            try
            {
                var no = Refusal(); if (no != null) { AcApp.ShowAlertDialog(no); return; }
                var db = doc.Database;
                if (!db.TileMode && Convert.ToInt32(AcApp.GetSystemVariable("CVPORT")) == 1) { AcApp.ShowAlertDialog(Product.PaperSpace); return; }
                int ins = (int)db.Insunits;
                if (!Units.Known(ins)) { AcApp.ShowAlertDialog(Product.Unitless); return; }
                body(doc, ins);
            }
            catch (System.Exception ex)
            {
                var status = ex is Autodesk.AutoCAD.Runtime.Exception ae ? ae.ErrorStatus.ToString() : "";
                AcApp.ShowAlertDialog("Nothing was changed. The reason: " + (status.Length > 0 ? "AutoCAD reported \"" + status + "\". " : "") + ex.Message);
            }
        }

        // ---------- vehicle library ----------
        internal static string LibraryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Brightstep", Product.Id, "vehicles.json");

        internal static List<Vehicle> LoadLibrary(out string problem)
        {
            problem = null;
            var r = new List<Vehicle>();
            if (!File.Exists(LibraryPath)) return r;
            try
            {
                foreach (var m in VehicleJson.ReadArray(File.ReadAllText(LibraryPath)))
                {
                    var errs = new List<string>();
                    var v = Vehicle.FromMap(m, errs);
                    if (v != null) r.Add(v); else problem = "A vehicle in " + LibraryPath + " was left out: " + errs[0];
                }
            }
            catch (FormatException ex) { problem = "The vehicle library " + LibraryPath + " could not be read (" + ex.Message + "). Nothing in it was used."; }
            return r;
        }

        internal static void SaveLibrary(List<Vehicle> list)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath));
            string tmp = LibraryPath + ".tmp";
            File.WriteAllText(tmp, VehicleJson.WriteArray(list.Select(v => v.ToMap())));
            if (File.Exists(LibraryPath)) File.Replace(tmp, LibraryPath, null); else File.Move(tmp, LibraryPath);
        }

        static Vehicle _current;

        [CommandMethod(Group, Product.CmdVehicle, CommandFlags.Modal)]
        public void VehicleCmd() => Guard((doc, ins) =>
        {
            var v = VehicleForm.Show(_current, Units.IsMetric(ins));
            if (v != null) { _current = v; doc.Editor.WriteMessage("\nVehicle: " + v.Name); }
        });

        static Vehicle CurrentVehicle(Document doc, int ins)
        {
            if (_current != null) return _current;
            var lib = LoadLibrary(out string problem);
            if (problem != null) doc.Editor.WriteMessage("\n" + problem);
            if (lib.Count == 1) return _current = lib[0];
            _current = VehicleForm.Show(lib.Count > 0 ? lib[0] : null, Units.IsMetric(ins));
            return _current;
        }

        // ---------- FIRETRUCK ----------
        static string _lastCurb = "", _lastWall = "";
        static double _clearanceFt, _outlineFt = 20;

        [CommandMethod(Group, Product.CmdTurn, CommandFlags.Modal)]
        public void Turn() => Guard((doc, ins) =>
        {
            var ed = doc.Editor; var db = doc.Database;
            var v = CurrentVehicle(doc, ins);
            if (v == null) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            var checks = new List<CheckLine>();
            if (VehicleCheck.Derive(v, checks) == null) { AcApp.ShowAlertDialog("Fix the vehicle data first (FIRETRUCKVEHICLE):\n" + string.Join("\n", checks.Where(c => c.Blocks).Select(c => c.Text))); return; }
            ed.WriteMessage("\nVehicle: " + v.Name);
            foreach (var c in checks) ed.WriteMessage("\n" + c);

            var t = new TurnInputs { VehicleJson = v.ToJson(), ClearanceFt = _clearanceFt, OutlineEveryFt = _outlineFt };
            // Path or corner.
            while (true)
            {
                var po = new PromptEntityOptions("\nPick the path the front axle center follows, near its start [Corner/Vehicle/Details]: ");
                po.SetRejectMessage("\nPick a polyline, line or arc.");
                po.AddAllowedClass(typeof(Polyline), true); po.AddAllowedClass(typeof(Line), true); po.AddAllowedClass(typeof(Arc), true);
                po.Keywords.Add("Corner"); po.Keywords.Add("Vehicle"); po.Keywords.Add("Details");
                var pr = ed.GetEntity(po);
                if (pr.Status == PromptStatus.Keyword)
                {
                    if (pr.StringResult == "Vehicle") { var nv = VehicleForm.Show(v, Units.IsMetric(ins)); if (nv != null) { _current = v = nv; t.VehicleJson = v.ToJson(); ed.WriteMessage("\nVehicle: " + v.Name); } continue; }
                    if (pr.StringResult == "Details") { if (!Details(ed, ins, t)) return; continue; }
                    // Corner.
                    var e1 = ed.GetEntity(Opts("\nPick the entry lane center line (a line): "));
                    if (e1.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                    var e2 = ed.GetEntity(Opts("\nPick the exit lane center line (a line): "));
                    if (e2.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                    var ro = new PromptDoubleOptions("\nFront axle turn radius in drawing units, or Enter for the tightest the truck can hold: ") { AllowNone = true, AllowNegative = false, AllowZero = false };
                    var rr = ed.GetDouble(ro);
                    if (rr.Status == PromptStatus.Cancel) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                    t.Mode = "corner"; t.EntryHandle = e1.ObjectId.Handle.ToString(); t.ExitHandle = e2.ObjectId.Handle.ToString();
                    t.RadiusFt = rr.Status == PromptStatus.OK ? rr.Value * Units.FeetPerDrawingUnit(ins) : 0;
                    break;
                }
                if (pr.Status != PromptStatus.OK) { ed.WriteMessage("\n" + Product.Cancelled); return; }
                t.Mode = "path"; t.PathHandle = pr.ObjectId.Handle.ToString();
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var c = (Curve)tr.GetObject(pr.ObjectId, OpenMode.ForRead);
                    var pick = pr.PickedPoint.TransformBy(ed.CurrentUserCoordinateSystem);
                    t.Reverse = c.StartPoint.DistanceTo(pick) > c.EndPoint.DistanceTo(pick);
                }
                break;
            }

            // Obstacle layers.
            t.CurbLayers = AskLayers(ed, db, "curb (the wheels may not cross; the body may overhang)", _lastCurb);
            if (t.CurbLayers == null) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            t.WallLayers = AskLayers(ed, db, "wall (the body may not cross: buildings, gates, posts, dumpster enclosures)", _lastWall);
            if (t.WallLayers == null) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            _lastCurb = t.CurbLayers; _lastWall = t.WallLayers;

            var tp = ed.GetPoint(new PromptPointOptions("\nPlace the vehicle data table, or Enter for no table: ") { AllowNone = true });
            if (tp.Status == PromptStatus.Cancel) { ed.WriteMessage("\n" + Product.Cancelled); return; }
            if (tp.Status == PromptStatus.OK) { var w = tp.Value.TransformBy(ed.CurrentUserCoordinateSystem); t.HasTable = true; t.TableX = w.X; t.TableY = w.Y; }

            using (var tr = db.TransactionManager.StartTransaction())
            {
                Dwg.Layers(tr, db); Dwg.RegApp(tr, db);
                Dwg.WriteTurn(tr, db, t);
                var outcome = Draw(tr, db, ins, t, out string pathProblem);
                tr.Commit();
                Report(ed, outcome, pathProblem, Units.IsMetric(ins));
            }
        });

        static PromptEntityOptions Opts(string msg)
        {
            var o = new PromptEntityOptions(msg);
            o.SetRejectMessage("\nPick a line (the lane center line).");
            o.AddAllowedClass(typeof(Line), true);
            return o;
        }

        static bool Details(Editor ed, int ins, TurnInputs t)
        {
            double k = Units.FeetPerDrawingUnit(ins);
            var c = ed.GetDouble(new PromptDoubleOptions("\nClearance buffer around the swept path, drawing units <" + (t.ClearanceFt / k).ToString("0.###", CultureInfo.InvariantCulture) + ">: ") { AllowNone = true, AllowNegative = false, AllowZero = true });
            if (c.Status == PromptStatus.Cancel) return false;
            if (c.Status == PromptStatus.OK) t.ClearanceFt = _clearanceFt = c.Value * k;
            var o = ed.GetDouble(new PromptDoubleOptions("\nTruck outline every (drawing units, 0 = start and end only) <" + (t.OutlineEveryFt / k).ToString("0.###", CultureInfo.InvariantCulture) + ">: ") { AllowNone = true, AllowNegative = false, AllowZero = true });
            if (o.Status == PromptStatus.Cancel) return false;
            if (o.Status == PromptStatus.OK) t.OutlineEveryFt = _outlineFt = o.Value * k;
            return true;
        }

        /// <summary>Layers by picking one object on each; Enter keeps the last choice; "None" clears. Null = canceled.</summary>
        static string AskLayers(Editor ed, Database db, string what, string last)
        {
            string shown = string.IsNullOrEmpty(last) ? "none" : last.Replace("|", ", ");
            var so = new PromptSelectionOptions { MessageForAdding = "\nSelect one object on each " + what + " layer, or Enter to keep <" + shown + ">: " };
            var sr = ed.GetSelection(so);
            if (sr.Status == PromptStatus.Cancel) return null;
            if (sr.Status != PromptStatus.OK) return last ?? "";
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                foreach (var id in sr.Value.GetObjectIds())
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e != null && !e.Layer.StartsWith("C-TURN-", StringComparison.OrdinalIgnoreCase)) names.Add(e.Layer);
                }
            ed.WriteMessage("\n" + (names.Count == 0 ? "No layers" : string.Join(", ", names)));
            return string.Join("|", names);
        }

        // ---------- FIRETRUCKUPDATE ----------
        [CommandMethod(Group, Product.CmdUpdate, CommandFlags.Modal)]
        public void Update() => Guard((doc, ins) =>
        {
            var ed = doc.Editor; var db = doc.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var turns = Dwg.ReadTurns(tr, db);
                if (turns.Count == 0) { ed.WriteMessage("\nThis drawing has no fire truck turns yet. Run " + Product.CmdTurn + " first."); return; }
                Dwg.Layers(tr, db); Dwg.RegApp(tr, db);
                int i = 0;
                foreach (var t in turns)
                {
                    i++;
                    Dwg.EraseTurnObjects(tr, db, t.Id);
                    var o = Draw(tr, db, ins, t, out string problem);
                    ed.WriteMessage("\nTurn " + i + ": " + (problem != null ? "CHECK: " + problem : o?.Hero));
                }
                tr.Commit();
            }
        });

        // ---------- compute and draw ----------
        static TurnOutcome Draw(Transaction tr, Database db, int ins, TurnInputs t, out string problem)
        {
            problem = null;
            double k = Units.FeetPerDrawingUnit(ins);
            bool metric = Units.IsMetric(ins);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var errs = new List<string>();
            Vehicle v = null;
            try { var maps = VehicleJson.ReadArray(t.VehicleJson); if (maps.Count == 1) v = Vehicle.FromMap(maps[0], errs); }
            catch (FormatException ex) { errs.Add(ex.Message); }
            if (v == null) { problem = "the stored vehicle data could not be read; the turn is not drawn."; CheckNote(tr, db, ms, t, k, problem); return null; }

            Dwg.Frame f;
            DrivePath path;
            if (t.Mode == "corner")
            {
                var a = Dwg.FromHandle(db, t.EntryHandle); var b = Dwg.FromHandle(db, t.ExitHandle);
                if (a.IsNull || b.IsNull) { problem = "a lane line of this corner turn was erased; the turn is not drawn."; CheckNote(tr, db, ms, t, k, problem); return null; }
                var ca = (Curve)tr.GetObject(a, OpenMode.ForRead); var cb = (Curve)tr.GetObject(b, OpenMode.ForRead);
                f = new Dwg.Frame { K = k, Origin = ca.StartPoint };
                var checks = new List<CheckLine>();
                var truck = VehicleCheck.Derive(v, checks);
                if (truck == null) { problem = "the vehicle data has a Check: " + checks.First(c => c.Blocks).Text; CheckNote(tr, db, ms, t, k, problem); return null; }
                var e0 = f.In(ca.StartPoint); var e1 = f.In(ca.EndPoint); var x0 = f.In(cb.StartPoint); var x1 = f.In(cb.EndPoint);
                // Side decides which lock gives the tightest radius.
                DrivePath.CornerTurn(e0, e1, x0, x1, 10, 1, 1, out string err0, out bool left);
                if (err0 != null) { problem = err0; CheckNote(tr, db, ms, t, k, problem); return null; }
                double rf = t.RadiusFt > 0 ? t.RadiusFt : truck.MinFrontRadius(left);
                double len = truck.FOH + truck.L + truck.ROH;
                path = DrivePath.CornerTurn(e0, e1, x0, x1, rf, len, 2 * len, out string err, out _);
                if (path == null) { problem = err; CheckNote(tr, db, ms, t, k, problem); return null; }
            }
            else
            {
                var id = Dwg.FromHandle(db, t.PathHandle);
                if (id.IsNull) { problem = "its path was erased; the turn is not drawn."; CheckNote(tr, db, ms, t, k, problem); return null; }
                var c = (Curve)tr.GetObject(id, OpenMode.ForRead);
                f = new Dwg.Frame { K = k, Origin = c.StartPoint };
                path = Dwg.PathOf(c, f, out string why);
                if (path == null) { problem = why; CheckNote(tr, db, ms, t, k, problem); return null; }
                if (t.Reverse) path = path.Reversed();
            }

            var obstacles = ReadObstacles(tr, db, f, t, out int leftOut);
            var outcome = FireTruckTurning.Core.Turn.Compute(v, path, obstacles, new TurnSettings { ClearanceFt = t.ClearanceFt + ReadPadFt, OutlineEveryFt = t.OutlineEveryFt }, metric);
            if (outcome.Truck == null || outcome.Sweep == null) { problem = outcome.Hero; CheckNote(tr, db, ms, t, k, problem); return outcome; }
            if (leftOut > 0) outcome.Checks.Add(new CheckLine { Blocks = false, Text = leftOut + " object(s) on the obstacle layers are not curves (blocks are read by their lines; text, hatches, solids and xrefs are not) and were left out." });

            // Envelope + light hatch.
            var loops = new List<ObjectId>();
            foreach (var p in outcome.Sweep.Body) loops.Add(Dwg.Add(tr, ms, Dwg.Poly(Geo.FromPath(p), f, true), Product.LayerEnvelope, t.Id));
            Dwg.HatchLoops(tr, ms, loops, Product.LayerEnvelope, t.Id, 4, 80);
            // Wheel tracks.
            foreach (var trk in outcome.Sweep.Tracks) if (trk.Count > 1) Dwg.Add(tr, ms, Dwg.Poly(trk, f, false), Product.LayerWheels, t.Id);
            // Outlines and the arrow at the last drawn pose.
            foreach (var o in outcome.Sweep.Outlines) Dwg.Add(tr, ms, Dwg.Poly(o, f, true), Product.LayerVehicle, t.Id);
            var poses = outcome.Track.Poses;
            if (poses.Count > 1)
            {
                var last = poses[poses.Count - 1];
                double a = outcome.Truck.W / 2;
                var tip = last.F + last.H * (outcome.Truck.FOH + a);
                var arrow = Dwg.Poly(new[] { tip, last.F + last.H * outcome.Truck.FOH + last.H.Left * a * 0.6, last.F + last.H * outcome.Truck.FOH - last.H.Left * a * 0.6 }, f, true);
                Dwg.Add(tr, ms, arrow, Product.LayerVehicle, t.Id);
            }
            double txt = f.Len(metric ? 0.5 * Units.FtPerM : 1.5);
            // Stop mark.
            if (!outcome.Track.Complete && poses.Count > 0)
            {
                var at = poses[poses.Count - 1].F;
                var circ = new Circle(f.Out(at), Vector3d.ZAxis, f.Len(outcome.Truck.W / 2 + 1)) { Color = Color.FromColorIndex(ColorMethod.ByAci, 1) };
                Dwg.Add(tr, ms, circ, Product.LayerConflict, t.Id);
                var m = new MText { Location = f.Out(at + new V2(outcome.Truck.W, outcome.Truck.W)), TextHeight = txt, Contents = outcome.Track.StopMessage(metric), Width = txt * 30 };
                m.Color = Color.FromColorIndex(ColorMethod.ByAci, 1);
                Dwg.Add(tr, ms, m, Product.LayerConflict, t.Id);
            }
            // Conflicts: red overlap hatch, red pieces, numbered marks.
            int n = 0;
            foreach (var c in outcome.Conflicts.Conflicts)
            {
                n++;
                var ov = new List<ObjectId>();
                foreach (var p in c.Overlap) ov.Add(Dwg.Add(tr, ms, Dwg.Poly(Geo.FromPath(p), f, true), Product.LayerConflict, t.Id));
                Dwg.HatchLoops(tr, ms, ov, Product.LayerConflict, t.Id, 1, 40);
                V2 mark = default; bool has = false;
                foreach (var p in c.InsidePieces)
                {
                    var pts = Geo.FromPath(p);
                    if (pts.Count < 2) continue;
                    var pl = Dwg.Poly(pts, f, false); pl.ConstantWidth = f.Len(0.25);
                    Dwg.Add(tr, ms, pl, Product.LayerConflict, t.Id);
                    if (!has) { mark = pts[pts.Count / 2]; has = true; }
                }
                if (!has && c.Overlap.Count > 0) { var pts = Geo.FromPath(c.Overlap[0]); mark = pts[0]; has = true; }
                if (has)
                {
                    Dwg.Add(tr, ms, new Circle(f.Out(mark), Vector3d.ZAxis, txt) { Color = Color.FromColorIndex(ColorMethod.ByAci, 1) }, Product.LayerConflict, t.Id);
                    Dwg.Add(tr, ms, new DBText { Position = f.Out(mark + new V2(txt * k * 1.2, 0)), Height = txt, TextString = n.ToString(CultureInfo.InvariantCulture) }, Product.LayerConflict, t.Id);
                }
            }
            if (t.HasTable) Table(tr, db, ms, t, outcome, v, metric, txt);
            return outcome;
        }

        static List<Obstacle> ReadObstacles(Transaction tr, Database db, Dwg.Frame f, TurnInputs t, out int leftOut)
        {
            leftOut = 0;
            var curb = new HashSet<string>(t.CurbLayers.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            var wall = new HashSet<string>(t.WallLayers.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            var r = new List<Obstacle>();
            if (curb.Count == 0 && wall.Count == 0) return r;
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var skip = new HashSet<string> { t.PathHandle, t.EntryHandle, t.ExitHandle };
            foreach (ObjectId id in ms)
            {
                if (id.IsErased) continue;
                var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null || Dwg.TurnIdOf(e) != null) continue;
                bool isCurb = curb.Contains(e.Layer), isWall = wall.Contains(e.Layer);
                if (!isCurb && !isWall) continue;
                if (skip.Contains(e.Handle.ToString())) continue;
                // A layer picked as both: tested as a wall (the stricter test also covers the wheels).
                var kind = isWall ? ObstacleKind.Wall : ObstacleKind.Curb;
                var curves = new List<Curve>();
                if (e is Curve c0) curves.Add(c0);
                else if (e is BlockReference br)
                {
                    var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    if (btr.IsFromExternalReference || btr.IsFromOverlayReference) { leftOut++; continue; } // xrefs are not read in v1
                    Explode(br, curves, 0, ref leftOut);
                }
                else { leftOut++; continue; }
                foreach (var c in curves)
                {
                    if (Dwg.ObstaclePoints(c, f, out var pts, out bool closed))
                        r.Add(new Obstacle { Id = e.Handle.ToString(), Layer = e.Layer, Kind = kind, Closed = closed, Points = pts });
                    else leftOut++;
                }
            }
            return r;
        }

        static void Explode(BlockReference br, List<Curve> into, int depth, ref int leftOut)
        {
            if (depth > 4) { leftOut++; return; }
            var parts = new DBObjectCollection();
            try { br.Explode(parts); } catch (Autodesk.AutoCAD.Runtime.Exception) { leftOut++; return; }
            foreach (DBObject o in parts)
            {
                if (o is Curve c) into.Add(c);
                else if (o is BlockReference inner) Explode(inner, into, depth + 1, ref leftOut);
                else if (!(o is DBText) && !(o is MText) && !(o is AttributeDefinition)) leftOut++;
            }
        }

        static void CheckNote(Transaction tr, Database db, BlockTableRecord ms, TurnInputs t, double k, string problem)
        {
            var at = t.HasTable ? new Point3d(t.TableX, t.TableY, 0) : Point3d.Origin;
            var m = new MText { Location = at, TextHeight = 1.5 / k, Contents = "CHECK: fire truck turn not drawn: " + problem, Width = 45 / k };
            m.Color = Color.FromColorIndex(ColorMethod.ByAci, 1);
            Dwg.Add(tr, ms, m, Product.LayerConflict, t.Id);
        }

        static void Table(Transaction tr, Database db, BlockTableRecord ms, TurnInputs t, TurnOutcome o, Vehicle v, bool metric, double h)
        {
            var rows = FireTruckTurning.Core.Turn.TableRows(v, o.Truck, metric, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            rows.Insert(0, new[] { "Result", o.Hero });
            int i = 0;
            foreach (var c in o.Conflicts.Conflicts)
            {
                i++;
                rows.Add(new[] { "Conflict " + i, c.Obstacle.Kind + " on layer " + c.Obstacle.Layer + ", station " + Units.Station(c.S0, metric) + " to " + Units.Station(c.S1, metric) + ", " + Units.Show(c.Depth, metric) + " inside" });
            }
            foreach (var nr in o.Conflicts.Near.Take(10))
                rows.Add(new[] { "Closest clear", nr.Obstacle.Kind + " on layer " + nr.Obstacle.Layer + ": " + Units.Show(nr.Clearance, metric) + " clear" });
            if (t.ClearanceFt > 0) rows.Add(new[] { "Clearance buffer", Units.Show(t.ClearanceFt, metric) });
            foreach (var c in o.Checks) rows.Add(new[] { c.Blocks ? "Check" : "Note", c.Text });

            var tb = new Table();
            tb.SetDatabaseDefaults(db);
            tb.TableStyle = db.Tablestyle;
            tb.Position = new Point3d(t.TableX, t.TableY, 0);
            tb.SetSize(rows.Count + 1, 2);
            for (int r = 0; r < rows.Count + 1; r++) tb.Rows[r].Height = h * 1.8;
            tb.Columns[0].Width = h * 14; tb.Columns[1].Width = h * 34;
            tb.Cells[0, 0].TextString = "FIRE TRUCK TURNING";
            tb.Cells[0, 0].TextHeight = h * 1.2;
            for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < 2; c++) { tb.Cells[r + 1, c].TextString = rows[r][c]; tb.Cells[r + 1, c].TextHeight = h; }
            var heroColor = o.Verdict == Verdict.Ok ? (short)3 : o.Verdict == Verdict.Conflicts ? (short)30 : (short)1;
            tb.Cells[1, 1].ContentColor = Color.FromColorIndex(ColorMethod.ByAci, heroColor);
            Dwg.Add(tr, ms, tb, Product.LayerTable, t.Id);
            tb.GenerateLayout();
        }

        static void Report(Editor ed, TurnOutcome o, string problem, bool metric)
        {
            if (problem != null) { ed.WriteMessage("\nCHECK: " + problem); AcApp.ShowAlertDialog("Not drawn: " + problem); return; }
            ed.WriteMessage("\n" + o.Hero);
            int i = 0;
            foreach (var c in o.Conflicts.Conflicts)
                ed.WriteMessage("\n  " + (++i) + ". " + c.Obstacle.Kind + " on " + c.Obstacle.Layer + ", station " + Units.Station(c.S0, metric) + " to " + Units.Station(c.S1, metric) + ", " + Units.Show(c.Depth, metric) + " inside");
            foreach (var c in o.Checks) ed.WriteMessage("\n  " + c);
            AcApp.ShowAlertDialog(o.Hero);
        }
    }
}
