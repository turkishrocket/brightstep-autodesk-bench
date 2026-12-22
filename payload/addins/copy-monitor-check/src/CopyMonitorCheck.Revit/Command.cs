using System;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Revit
{
    /// <summary>Check Copy/Monitor: no inputs. Reads, pairs, shows one table. The only write is the optional run record, after the window
    /// closes, in one named transaction (one Undo step).</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class RunCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            bool licensed = Gate.Licensed(data, out var licNote);
            var doc = Gate.Project(data);
            if (doc == null) return Result.Cancelled;
            var uidoc = data.Application.ActiveUIDocument!;
            var (unit, unitNote) = Reader.ModelUnit(doc);
            var key = Store.ModelKey(doc);

            CheckInput input;
            try { input = Reader.Read(doc); }
            catch (Exception ex) { TaskDialog.Show(Product.Name, "Revit could not report the copy/monitor elements of this model, so nothing was checked.\n\n" + ex.Message); return Result.Cancelled; }
            input.Unit = unit;

            string text;
            try { text = Store.Load(doc); } catch (Exception) { text = ""; }
            var rec = Since.Usable(text, key, out var sinceNote);
            if (rec != null)
            {
                input.Last = rec; input.TolFt = rec.TolFt; input.TolDeg = rec.TolDeg;
                var now = input.Copies.Select(c => c.UniqueId).ToHashSet(StringComparer.Ordinal);
                foreach (var it in rec.Rows)
                {
                    if (now.Contains(it.HostUid) || input.StillHere.ContainsKey(it.HostUid)) continue;
                    Element? e = null;
                    try { e = doc.GetElement(it.HostUid); } catch (Exception) { }
                    if (e != null) input.StillHere[it.HostUid] = e.Name ?? it.HostName;
                }
            }

            var res = Checker.Run(input);
            if (res.Rows.Count == 0)
            {
                TaskDialog.Show(Product.Name, "Nothing in this model uses Copy/Monitor, so there is nothing to check.\n\nCopy/Monitor is on the Collaborate tab: copy levels, grids or fixtures from a linked model, then run this again.");
                return Result.Succeeded;
            }

            var when = DateTime.Now;
            string why = licensed ? Store.CannotSave(doc) : "read-only: your trial has ended";
            var ri = new ReportInput
            {
                ProjectName = SafeProjectName(doc), ModelFile = doc.Title, When = when, User = data.Application.Application.Username ?? "",
                RevitVersion = data.Application.Application.VersionNumber ?? "", Result = res, Since = Since.Compare(rec, res), SinceNote = sinceNote,
                LastRunDate = rec?.Date ?? "", UnitNote = unitNote,
            };
            var win = new ResultWindow(ri, input, licensed, licNote, why, uidoc);
            Gate.Own(win, data);
            win.ShowDialog();

            if (win.Remember && why.Length == 0)
            {
                var record = RunRecord.From(win.Input.Result, key, when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), ri.User);
                string fail = "";
                try
                {
                    using var t = new Transaction(doc, Product.TransactionRemember);
                    t.Start();
                    Store.Save(doc, record);
                    if (t.Commit() != TransactionStatus.Committed) fail = "Revit did not accept the change";
                }
                catch (Exception ex) { fail = ex.Message; }
                if (fail.Length > 0) TaskDialog.Show(Product.Name, "Run not remembered (" + fail + "). The next run can't show what changed since this one.");
            }
            return Result.Succeeded;
        }

        static string SafeProjectName(Document doc)
        {
            try { var n = doc.ProjectInformation?.Name; return string.IsNullOrWhiteSpace(n) || n == "Project Name" ? doc.Title : n!; } catch (Exception) { return doc.Title; }
        }
    }
}
