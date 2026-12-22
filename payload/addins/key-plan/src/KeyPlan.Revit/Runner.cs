using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using KeyPlan.Core;

namespace KeyPlan.Revit
{
    /// <summary>One result row (story 3).</summary>
    internal sealed class Row
    {
        public long SheetId;
        public string Sheet = "";
        public Status Status;
        public string Shown = "";
        public string Reason = "";
        public List<ElementId> Select = new List<ElementId>(); // QA r7 M1: old fills for the user to delete
    }

    internal sealed class RunOptions
    {
        public HashSet<long>? Sheets;            // null = all sheets
        public string SkipPrefixes = "";
        public ElementId? FillTypeId;            // null = ours
    }

    /// <summary>Key plan candidates: plan views placed on a sheet that are not our copies (story 1).</summary>
    internal static class Candidates
    {
        public static Dictionary<ElementId, Viewport> Placed(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()
                .GroupBy(v => v.ViewId).ToDictionary(g => g.Key, g => g.First());

        public static List<View> List(Document doc)
        {
            var placed = Placed(doc);
            return new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<View>()
                .Where(v => !v.IsTemplate && placed.ContainsKey(v.Id) && !Mark.Is(v, "copy"))
                .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<ViewSheet> Sheets(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(s => !s.IsTemplate && !s.IsPlaceholder)
                .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static class Runner
    {
        /// <summary>
        /// Plans every sheet and, when write is true, applies it inside the caller's transaction. Each sheet is its own
        /// SubTransaction: a failure rolls that sheet back whole and becomes a Check row (nothing half-written).
        /// </summary>
        public static List<Row> Run(Document doc, View key, RunOptions o, bool write, int revitYear, List<string> notes)
        {
            Planner.FrameRule = () => Product.CropFrameFor(revitYear);
            var rows = new List<Row>();
            var placed = Candidates.Placed(doc);
            var refVp = placed[key.Id];
            var refSheet = (ViewSheet)doc.GetElement(refVp.SheetId);
            var keyShown = Planner.ShownArea(Read.View(doc, key));
            var keyCropHash = Geo.Hash(keyShown.Area);
            if (!keyShown.Proven) notes.Add("Key plan " + key.Name + ": " + string.Join(" ", keyShown.Checks));

            var records = Mark.Records(doc);
            // QA r6 stop rule: Remove only lists; the user deletes. A recorded copy that no longer exists (or our fill in the key
            // plan for a sheet the key plan is not on) = record dropped, the row says so, and the sheet is treated as new.
            var gone = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in records.Values.ToList())
            {
                bool copyGone = r.Copy.Length > 0 && !(doc.GetElement(r.Copy) is View cv && cv.IsValidObject && Mark.Is(cv, "copy"));
                bool keyFillGone = r.Copy.Length == 0 && r.Sheet != refSheet.UniqueId && !(r.Fill.Length > 0 && doc.GetElement(r.Fill) is FilledRegion kf && Mark.Is(kf, "fill"));
                if (copyGone || keyFillGone) { records.Remove(r.Sheet); gone.Add(r.Sheet); }
            }
            var copies = Mark.All(doc, "copy").OfType<View>().ToList();
            var ourCopyIds = new HashSet<ElementId>(copies.Select(c => c.Id));
            var fillsInKey = new HashSet<string>(new FilteredElementCollector(doc, key.Id).OfClass(typeof(FilledRegion)).Cast<FilledRegion>()
                .Where(r => r.OwnerViewId == key.Id && Mark.Is(r, "fill")).Select(Read.FillHash));
            // QA r2 M1: any filled region in the key plan we did not draw for its own sheet shows in every copy. Note + Check, never deleted.
            // QA r4 m1: detail items and detail groups draw hatches too, so they count as well as filled regions.
            var keyItems = Read.Items(doc, key);
            var regionsInKey = keyItems.Where(i => i.Hatch).ToList();
            var keyNotes = Rerun.NotesHash(keyItems); // QA r5 m1
            var stray = Rerun.StrayFills(regionsInKey.Select(r => r.Uid), records.Values);
            if (stray.Count > 0)
                notes.Add(Rerun.StrayNote(regionsInKey.Where(r => stray.Contains(r.Uid)).Select(r => r.Id).Distinct().ToList(), key.Name));
            ElementId? typeId = null;
            bool cropNoteDone = false;

            foreach (var sheet in Candidates.Sheets(doc))
            {
                if (o.Sheets != null && !o.Sheets.Contains(sheet.Id.Value)) continue;
                var row = new Row { SheetId = sheet.Id.Value, Sheet = sheet.SheetNumber + " - " + sheet.Name };
                if (Names.Skipped(sheet.SheetNumber, o.SkipPrefixes)) { row.Status = Status.Skipped; row.Reason = "Skipped: its number starts with a prefix you listed."; rows.Add(row); continue; }
                bool isRef = sheet.Id == refSheet.Id;
                string goneNote = gone.Contains(sheet.UniqueId) ? Rerun.CopyGoneRow(sheet.SheetNumber) : "";

                var mains = sheet.GetAllPlacedViews().Select(id => doc.GetElement(id) as View)
                    .Where(v => v != null && Read.IsMainPlan(v!) && v!.Id != key.Id && !ourCopyIds.Contains(v.Id)).Cast<View>().ToList();
                records.TryGetValue(sheet.UniqueId, out var rec);
                if (mains.Count == 0)
                {
                    row.Status = Status.Skipped;
                    row.Reason = (goneNote.Length > 0 ? goneNote + " " : "") + "No plan on this sheet." + (rec != null && !isRef ? " The key plan we placed here earlier is left as it is." : "");
                    rows.Add(row);
                    continue;
                }

                // The clip is the copy's own crop when the copy exists (the user may have changed it), else the key plan's.
                var copy = rec == null || rec.Copy.Length == 0 ? null : doc.GetElement(rec.Copy) as View;
                var target = isRef ? key : copy;
                var clip = target != null && target.Id != key.Id ? Planner.ShownArea(Read.View(doc, target)) : keyShown;
                var plan = Planner.Plan(mains.Select(v => Read.View(doc, v)).ToList(), clip);
                row.Shown = plan.ShownText;
                var reasons = new List<string>(plan.Checks);
                if (goneNote.Length > 0) reasons.Add(goneNote);
                if (!isRef && rec != null && rec.CropHash.Length > 0 && rec.CropHash != keyCropHash && !cropNoteDone)
                {
                    notes.Add("The key plan's crop changed since the copies were made. Copies keep their own crop; to copy it again, delete the old copies (Remove Key Plans selects them) and Run.");
                    cropNoteDone = true;
                }

                var vp = rec == null || rec.Viewport.Length == 0 ? null : doc.GetElement(rec.Viewport) as Viewport;
                var fill = rec == null || rec.Fill.Length == 0 ? null : doc.GetElement(rec.Fill) as FilledRegion;
                // QA r1 M2: our copy of another sheet placed here, or the key plan moved here still showing another sheet's fill.
                string foreignFrom = sheet.GetAllPlacedViews().Where(id => ourCopyIds.Contains(id) && (copy == null || id != copy.Id))
                    .Select(id => SheetNumber(doc, Mark.Read(doc.GetElement(id))?.Data ?? "")).FirstOrDefault() ?? "";
                string keyFillFrom = !isRef || rec != null ? "" : records.Values
                    .Where(r => r.Sheet != sheet.UniqueId && r.Copy.Length == 0 && r.Key == key.UniqueId && r.Fill.Length > 0 && doc.GetElement(r.Fill) is FilledRegion)
                    .Select(r => SheetNumber(doc, r.Sheet)).FirstOrDefault() ?? "";
                var found = new Found
                {
                    ForeignCopyFrom = foreignFrom,
                    KeyFillFromSheet = keyFillFrom,
                    CopyExists = copy != null && Mark.Is(copy, "copy"),
                    ViewportExists = vp != null && vp.SheetId == sheet.Id && copy != null && vp.ViewId == copy.Id,
                    FillExists = fill != null && Mark.Is(fill, "fill"),
                    CurrentFillHash = fill != null && Mark.Is(fill, "fill") ? Read.FillHash(fill) : "",
                    CurrentFillType = fill != null && Mark.Is(fill, "fill") ? TypeUid(doc, fill.GetTypeId()) : "",
                    CurrentFillSig = fill != null && Mark.Is(fill, "fill") ? Read.FillSig(fill) : "",
                    KeyPlanSheet = refSheet.SheetNumber,
                    Editable = Read.Editable(doc, sheet.Id) && (target == null || Read.Editable(doc, target.Id)),
                };
                var act = Rerun.Decide(rec, found, plan.Fill.Count > 0 ? plan.FillHash : "", true, isRef, key.UniqueId);
                var status = Rerun.Final(plan.Status, act);
                var said = Rerun.Say(act, sheet.SheetNumber, act == Act.SheetChanged ? Rerun.Changed(rec, found, isRef)
                    : act == Act.OtherKeyPlan ? ((rec!.Key.Length > 0 ? doc.GetElement(rec.Key) as View : null)?.Name ?? "") : "");
                if (said.Length > 0) reasons.Add(said);
                if (act == Act.ShownChanged && fill != null) row.Select.Add(fill.Id);

                if (write && act != Act.Keep && act != Act.KeepEdited && act != Act.ShownChanged && act != Act.FillDeletedByUser && act != Act.NotEditable && act != Act.RemovedByUser
                    && act != Act.OtherKeyPlan && act != Act.SheetChanged)
                {
                    // QA r1 M3: our fill type gets its own SubTransaction, committed before this sheet's starts, so a sheet that
                    // rolls back can never take the type (and every later sheet) with it.
                    if (typeId == null)
                    {
                        try
                        {
                            using var tt = new SubTransaction(doc);
                            tt.Start();
                            var t = o.FillTypeId ?? Write.FillType(doc);
                            if (tt.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit rolled the fill type back");
                            typeId = t;
                        }
                        catch (Exception e)
                        {
                            row.Status = Status.Check; row.Reason = "Revit didn't accept our filled region type (" + e.Message + "), so nothing was changed on this sheet.";
                            rows.Add(row); continue;
                        }
                    }
                    using (var st = new SubTransaction(doc))
                    {
                        st.Start();
                        try
                        {
                            rec = rec == null ? new Record { Sheet = sheet.UniqueId } : rec.Clone(); // records change only after Commit
                            rec.Key = key.UniqueId;
                            if (act == Act.Create)
                            {
                                bool reuse = copy != null && Mark.Is(copy, "copy");
                                Act? kept = null; // QA r7 M1: an existing fill in the reused copy is never deleted or changed
                                if (!reuse)
                                {
                                    if (!key.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing)) // QA r1 m4
                                    {
                                        st.RollBack(); row.Status = Status.Skipped; row.Shown = plan.ShownText; row.Reason = "Revit can't copy the key plan with its detailing, so nothing was made here."; rows.Add(row); continue;
                                    }
                                    copy = Write.Copy(doc, key, sheet, fillsInKey);
                                }
                                else if (fill != null && Mark.Is(fill, "fill"))
                                    kept = Rerun.ExistingFill(rec, Read.FillHash(fill), TypeUid(doc, fill.GetTypeId()), Read.FillSig(fill), plan.Fill.Count > 0 ? plan.FillHash : "");
                                else if (rec.Fill.Length > 0)
                                    kept = Act.FillDeletedByUser;
                                if (!Viewport.CanAddViewToSheet(doc, sheet.Id, copy!.Id))
                                {
                                    // Revit's own rule for this sheet: nothing made here.
                                    st.RollBack(); row.Status = Status.Skipped; row.Shown = plan.ShownText; row.Reason = "Revit can't add a view to this sheet."; rows.Add(row); continue;
                                }
                                vp = Write.Place(doc, sheet, copy, refVp);
                                doc.Regenerate(); // box outline and centre read below must be current
                                rec.Copy = copy.UniqueId; rec.Viewport = vp.UniqueId; rec.RemovedByUser = false; rec.CropHash = keyCropHash;
                                if (reuse) reasons.Add(Rerun.PlacedAgainRow(sheet.SheetNumber)); // QA r7 m2
                                if (kept != null)
                                {
                                    status = Rerun.Final(status, kept.Value);
                                    var k = Rerun.Say(kept.Value, sheet.SheetNumber); if (k.Length > 0) reasons.Add(k);
                                    if (kept == Act.ShownChanged) row.Select.Add(fill!.Id);
                                }
                                else
                                {
                                rec.Fill = ""; rec.FillHash = ""; rec.FillType = ""; rec.FillSig = "";
                                if (plan.Fill.Count > 0) { var f = Write.Fill(doc, copy, typeId, plan.Fill, sheet.UniqueId); rec.Fill = f.UniqueId; rec.FillHash = Read.FillHash(f); rec.FillType = TypeUid(doc, typeId); rec.FillSig = Read.FillSig(f); }
                                }
                                if (!reuse)
                                {
                                    // QA r4 M1: what the new copy holds now is all ours; anything added later is the user's.
                                    doc.Regenerate();
                                    // QA r5 M1: with each element's content fingerprint, so an edit later makes it the user's.
                                    rec.Owned = Record.Snapshot(Read.Items(doc, copy)); rec.OwnedKnown = true; rec.KeyNotes = keyNotes;
                                }
                            }
                            else if (act == Act.Draw) // QA r7 M1: only adds a missing fill, never deletes
                            {
                                rec.Fill = ""; rec.FillHash = ""; rec.FillType = ""; rec.FillSig = "";
                                if (plan.Fill.Count > 0 && target != null)
                                {
                                    var f = Write.Fill(doc, target, typeId, plan.Fill, sheet.UniqueId); rec.Fill = f.UniqueId; rec.FillHash = Read.FillHash(f); rec.FillType = TypeUid(doc, typeId); rec.FillSig = Read.FillSig(f);
                                    if (target.Id == key.Id) fillsInKey.Add(rec.FillHash); // copies made later in this run must not carry it
                                }
                            }
                            if (st.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit rolled the change back");
                            records[sheet.UniqueId] = rec;
                        }
                        catch (Exception e)
                        {
                            if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                            status = Status.Check;
                            reasons.Add("Revit didn't accept the change on this sheet (" + e.Message + "), so nothing was changed on it.");
                            records.TryGetValue(sheet.UniqueId, out rec);
                        }
                    }
                }

                // Placement checks (story 2), on the viewport as it is now.
                if (!isRef && vp != null && vp.IsValidObject && vp.SheetId == sheet.Id)
                {
                    var ours = Read.Outline(vp.GetBoxOutline());
                    var tbs = new FilteredElementCollector(doc, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()
                        .Select(t => t.get_BoundingBox(sheet)).Where(b => b != null).Select(b => new Box(b!.Min.X, b.Min.Y, b.Max.X, b.Max.Y)).ToList();
                    var others = sheet.GetAllViewports().Select(id => doc.GetElement(id) as Viewport).Where(x => x != null && x.Id != vp.Id)
                        .Select(x => ((doc.GetElement(x!.ViewId) as View)?.Name ?? "a view", Read.Outline(x.GetBoxOutline()))).ToList();
                    // QA r4 m2: schedules placed on the sheet count as content we must not cover (title block revision schedules are part of the title block).
                    foreach (var si in new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                    {
                        if (si.IsTitleblockRevisionSchedule) continue;
                        var bb = si.get_BoundingBox(sheet);
                        if (bb != null) others.Add(((doc.GetElement(si.ScheduleId) as View)?.Name ?? "a schedule", new Box(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)));
                    }
                    var pc = Placement.Checks(ours, tbs, others);
                    var c0 = vp.GetBoxCenter(); var cr = refVp.GetBoxCenter();
                    if (!Placement.SameSpot(c0.X, c0.Y, cr.X, cr.Y)) reasons.Add("You moved the key plan on this sheet; it stays where you put it.");
                    if (pc.Count > 0) { reasons.AddRange(pc); if (status == Status.Done) status = Status.Check; }
                }
                reasons.AddRange(plan.Notes);
                if (stray.Count > 0) { reasons.Add(Rerun.StrayRow(stray.Count)); status = Rerun.WithStray(status, stray.Count); }
                // QA r3 M1 + r4 M1/m1: inside our copy for this sheet, hatches copied in from the key plan, and anything the user
                // added (any kind) or a dependent view, make the row Check, named. Never deleted.
                if (!isRef && rec != null && rec.Copy.Length > 0 && doc.GetElement(rec.Copy) is View copyNow && copyNow.IsValidObject && Mark.Is(copyNow, "copy"))
                {
                    var inCopy = Read.Items(doc, copyNow);
                    var carried = Rerun.CarriedHatches(inCopy, rec);
                    if (carried.Count > 0) { reasons.Add(Rerun.CopyStrayRow(carried.Select(i => i.Id).ToList())); status = Rerun.WithStray(status, carried.Count); }
                    var user = Rerun.UserItems(inCopy, rec);
                    var edited = Rerun.EditedItems(inCopy, rec); // QA r5 M1
                    var deps = Read.Dependents(doc, copyNow);
                    if (user.Count + edited.Count + deps.Count > 0) { reasons.Add(Rerun.UserItemsRow(user, edited, deps)); status = Rerun.WithStray(status, user.Count + edited.Count + deps.Count); }
                }
                // QA r5 m1: the key plan's notes changed since this copy was made (no auto-refresh in v1).
                if (!isRef && Rerun.KeyNotesChanged(rec, keyNotes) && status == Status.Done) { status = Status.Check; reasons.Add(Rerun.KeyNotesRow); }
                row.Status = status;
                row.Reason = string.Join(" ", reasons.Where(r => r.Length > 0));
                rows.Add(row);
            }
            if (write) Mark.SaveRecords(doc, records.Values);
            return rows;
        }

        static string TypeUid(Document doc, ElementId? id) =>
            id == null || id == ElementId.InvalidElementId ? "" : doc.GetElement(id)?.UniqueId ?? "";

        static string SheetNumber(Document doc, string sheetUid) =>
            (sheetUid.Length > 0 ? doc.GetElement(sheetUid) as ViewSheet : null)?.SheetNumber ?? "another sheet";

        /// <summary>
        /// Remove Key Plans (QA r6 stop rule): LIST-ONLY. Lists our copies per sheet (and our fills in the key plan itself), all
        /// sheets or one, for the command to select. Never deletes and never writes: records of copies the user then deletes are
        /// dropped by the next Run.
        /// </summary>
        public static List<Listed> ListOurs(Document doc, ViewSheet? only) =>
            Remover.List(Mark.Records(doc).Values, only?.UniqueId, new RemoveHost(doc));

        sealed class RemoveHost : IRemoveHost
        {
            readonly Document doc;
            public RemoveHost(Document d) { doc = d; }
            public string SheetNumber(string uid) => (uid.Length > 0 ? doc.GetElement(uid) as ViewSheet : null)?.SheetNumber ?? "";
            public (string Name, string Id)? Copy(string uid) =>
                doc.GetElement(uid) is View v && v.IsValidObject && Mark.Is(v, "copy") ? (v.Name, v.Id.Value.ToString()) : ((string, string)?)null;
            public string? Fill(string uid) => doc.GetElement(uid) is FilledRegion f && f.IsValidObject && Mark.Is(f, "fill") ? f.Id.Value.ToString() : null;
            public void Delete(string uid) => throw new InvalidOperationException("Remove Key Plans never deletes anything.");
        }
    }
}
