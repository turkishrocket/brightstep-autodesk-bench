using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KeyPlan.Core
{
    /// <summary>A sheet-space box (feet), as Viewport.GetBoxOutline / title block bounding box give it.</summary>
    public readonly struct Box
    {
        public readonly double MinX, MinY, MaxX, MaxY;
        public Box(double minX, double minY, double maxX, double maxY) { MinX = Math.Min(minX, maxX); MinY = Math.Min(minY, maxY); MaxX = Math.Max(minX, maxX); MaxY = Math.Max(minY, maxY); }
        public double CX => (MinX + MaxX) / 2;
        public double CY => (MinY + MaxY) / 2;
        public Box MovedTo(double cx, double cy) { double hx = (MaxX - MinX) / 2, hy = (MaxY - MinY) / 2; return new Box(cx - hx, cy - hy, cx + hx, cy + hy); }
        /// <summary>Overlap with a real area (touching edges do not count).</summary>
        public bool Overlaps(Box o, double tol = 1e-6) => MinX < o.MaxX - tol && o.MinX < MaxX - tol && MinY < o.MaxY - tol && o.MinY < MaxY - tol;
        public bool Inside(Box o, double tol = 1e-6) => MinX >= o.MinX - tol && MinY >= o.MinY - tol && MaxX <= o.MaxX + tol && MaxY <= o.MaxY + tol;
    }

    public static class Placement
    {
        /// <summary>Story 2 placement checks: outside the title block, or overlapping another viewport (named). Never moves anything.</summary>
        public static List<string> Checks(Box ours, IList<Box> titleBlocks, IList<(string Name, Box Box)> others)
        {
            var c = new List<string>();
            if (titleBlocks.Count == 0) c.Add("This sheet has no title block, so check where the key plan sits.");
            else if (!titleBlocks.Any(t => ours.Inside(t))) c.Add("The key plan sits outside the title block.");
            foreach (var o in others.Where(o => ours.Overlaps(o.Box)))
                c.Add("The key plan overlaps " + o.Name + ".");
            return c;
        }

        public static bool SameSpot(double x0, double y0, double x1, double y1) => Math.Abs(x0 - x1) <= Geo.Inch256 && Math.Abs(y0 - y1) <= Geo.Inch256;
    }

    /// <summary>What we made for one sheet, kept in our own DataStorage element. UniqueIds; empty = none.</summary>
    public sealed class Record
    {
        public string Sheet = "", Copy = "", Viewport = "", Fill = "", FillHash = "", CropHash = "";
        /// <summary>UniqueId of the key plan view this record's copy and fill were made from (QA r1 M1). Empty in a record from an
        /// older build: then it is treated as made from another key plan (never touched, listed).</summary>
        public string Key = "";
        /// <summary>UniqueId of the filled region type our fill was drawn with (QA r2 m3). Empty in an older record: type not compared.</summary>
        public string FillType = "";
        /// <summary>The sheet's copy or viewport was deleted by the user: listed, never recreated unless asked.</summary>
        public bool RemovedByUser;
        /// <summary>QA r4 M1: UniqueIds of every element the copy owned right after we made it (Duplicate with detailing + our
        /// fill), comma separated. Only these and the recorded fill are ours to delete with the copy. OwnedKnown false = a record
        /// from an older build: then everything in the copy but our fill counts as the user's.</summary>
        public string Owned = "";
        public bool OwnedKnown;
        /// <summary>QA r5 m1: fingerprint of the key plan's own annotations (Rerun.NotesHash) when this record's copy was made.
        /// Empty = an older record (not compared).</summary>
        public string KeyNotes = "";
        /// <summary>QA r6 M1: full shape fingerprint of our fill as Revit gave it back (Rerun.ShapeSig: every edge's kind, ends, and
        /// for curves the mid point, centre and radius). Empty = an older record (only FillHash compared).</summary>
        public string FillSig = "";

        /// <summary>The snapshot as uid -&gt; content fingerprint (QA r5 M1). Entries are "uid~sig"; an r4 entry with no "~" has an
        /// empty fingerprint, which never counts as unchanged.</summary>
        public Dictionary<string, string> OwnedSigs()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var e in Owned.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int t = e.IndexOf('~');
                d[t < 0 ? e : e.Substring(0, t)] = t < 0 ? "" : e.Substring(t + 1);
            }
            return d;
        }

        public HashSet<string> OwnedSet() => new HashSet<string>(OwnedSigs().Keys, StringComparer.Ordinal);

        /// <summary>The snapshot text from the items the new copy holds: "uid~sig,uid~sig".</summary>
        public static string Snapshot(IEnumerable<Item> items) => string.Join(",", items.Where(i => i.Uid.Length > 0).Select(i => i.Uid + "~" + i.Sig));

        public Record Clone() => (Record)MemberwiseClone();

        public string Serialize() => string.Join("|", new[] { Sheet, Copy, Viewport, Fill, FillHash, CropHash, RemovedByUser ? "1" : "0", Key, FillType, OwnedKnown ? "=" + Owned : "", KeyNotes, FillSig }.Select(Esc));
        public static Record? Parse(string line)
        {
            var f = line.Split('|');
            if (f.Length < 7) return null;
            return new Record { Sheet = Un(f[0]), Copy = Un(f[1]), Viewport = Un(f[2]), Fill = Un(f[3]), FillHash = Un(f[4]), CropHash = Un(f[5]), RemovedByUser = f[6] == "1", Key = f.Length > 7 ? Un(f[7]) : "", FillType = f.Length > 8 ? Un(f[8]) : "",
                OwnedKnown = f.Length > 9 && f[9].StartsWith("=", StringComparison.Ordinal), Owned = f.Length > 9 && f[9].StartsWith("=", StringComparison.Ordinal) ? Un(f[9].Substring(1)) : "",
                KeyNotes = f.Length > 10 ? Un(f[10]) : "", FillSig = f.Length > 11 ? Un(f[11]) : "" };
        }
        public static string SerializeAll(IEnumerable<Record> rs) => string.Join("\n", rs.Where(r => r.Sheet.Length > 0).OrderBy(r => r.Sheet, StringComparer.Ordinal).Select(r => r.Serialize()));
        public static Dictionary<string, Record> ParseAll(string? text)
        {
            var d = new Dictionary<string, Record>(StringComparer.Ordinal);
            foreach (var l in (text ?? "").Split('\n'))
                if (Parse(l.TrimEnd('\r')) is Record r && r.Sheet.Length > 0) d[r.Sheet] = r;
            return d;
        }
        static string Esc(string s) => (s ?? "").Replace("%", "%25").Replace("|", "%7C").Replace("\n", "%0A");
        static string Un(string s) => s.Replace("%0A", "\n").Replace("%7C", "|").Replace("%25", "%");
    }

    /// <summary>One element owned by a view, as the host reads it (QA r4).</summary>
    public sealed class Item
    {
        public string Uid = "", Id = "", Kind = "";
        /// <summary>Draws a hatch: a filled region, detail item or detail group.</summary>
        public bool Hatch;
        /// <summary>QA r5 M1: content fingerprint (Rerun.Fingerprint of category, type, position, box, text, shape as the host
        /// reads them). Empty = could not be read: never counts as unchanged.</summary>
        public string Sig = "";
        /// <summary>Our marker role on the element ("fill", "copy"), or "".</summary>
        public string Role = "";
    }

    /// <summary>What a rerun finds for one sheet (read from the model by the host).</summary>
    public sealed class Found
    {
        public bool CopyExists, ViewportExists, FillExists;
        /// <summary>Hash of the fill as it is now (FilledRegion.GetBoundaries), when it exists.</summary>
        public string CurrentFillHash = "";
        /// <summary>The copy (or the reference view) is editable now (workshared: not borrowed by someone else).</summary>
        public bool Editable = true;
        /// <summary>Reference sheet only: the number of another sheet whose fill we drew in the key plan when the key plan sat on
        /// that sheet (the user moved the key plan here). Empty = none.</summary>
        public string KeyFillFromSheet = "";
        /// <summary>The number of another sheet whose key plan copy (ours) is now placed on this sheet. Empty = none.</summary>
        public string ForeignCopyFrom = "";
        /// <summary>UniqueId of the type of our fill as it is now (QA r2 m3). Empty = not read.</summary>
        public string CurrentFillType = "";
        /// <summary>QA r6 M1: Rerun.ShapeSig of the fill as it is now. Empty = not read.</summary>
        public string CurrentFillSig = "";
        /// <summary>The number of the sheet the key plan is placed on now (QA r2 m1).</summary>
        public string KeyPlanSheet = "";
    }

    public enum Act
    {
        /// <summary>Make the copy, place it, draw the fill.</summary>
        Create,
        /// <summary>QA r7 M1 (CEO, final): our fill's boundary is not the shown area now. Nothing deleted or redrawn: Check, the old
        /// fill is selected for the user to delete, then Run adds the new one.</summary>
        ShownChanged,
        /// <summary>No fill yet (none was needed last time, or none now): draw it.</summary>
        Draw,
        /// <summary>Nothing to do.</summary>
        Keep,
        /// <summary>The user changed our fill: kept as it is, Check.</summary>
        KeepEdited,
        /// <summary>The user deleted our fill: not redrawn, Check.</summary>
        FillDeletedByUser,
        /// <summary>The user deleted our copy or its viewport: listed, nothing made.</summary>
        RemovedByUser,
        /// <summary>Someone else has it borrowed: nothing written, Check.</summary>
        NotEditable,
        /// <summary>Our copy here was made from another key plan: nothing written, nothing placed, Check (Remove to replace).</summary>
        OtherKeyPlan,
        /// <summary>The user moved the key plan or one of our copies between sheets: nothing written, Check naming the sheet.</summary>
        SheetChanged,
    }

    public static class Rerun
    {
        /// <summary>
        /// The ownership rule (spec "Rerun and ownership"). Only our elements are ever touched; a user's edit or delete wins.
        /// rec null = never made for this sheet. newHash empty = no fill should be drawn now.
        /// </summary>
        public static Act Decide(Record? rec, Found f, string newHash, bool recreateRemoved, bool isReferenceSheet, string keyUid)
        {
            if (!f.Editable) return Act.NotEditable;
            if (rec != null && rec.Key != keyUid) return Act.OtherKeyPlan;
            if (Changed(rec, f, isReferenceSheet).Length > 0) return Act.SheetChanged;
            if (rec == null)
                return isReferenceSheet ? (newHash.Length > 0 ? Act.Draw : Act.Keep) : Act.Create;
            if (!isReferenceSheet && (rec.RemovedByUser || !f.CopyExists || !f.ViewportExists))
                return recreateRemoved ? Act.Create : Act.RemovedByUser;
            if (rec.Fill.Length == 0)
                return newHash.Length > 0 ? Act.Draw : Act.Keep;
            if (!f.FillExists) return Act.FillDeletedByUser;
            // QA r7 M1 (CEO, final): the add-in never deletes or replaces anything. An existing fill is compared with the shown
            // area now: same = Done, different = Check (we select it, the user deletes it). The fingerprint only picks the wording.
            return ExistingFill(rec, f.CurrentFillHash, f.CurrentFillType, f.CurrentFillSig, newHash);
        }

        /// <summary>QA r7 M1: what to say about a fill that exists. Never a write.</summary>
        public static Act ExistingFill(Record rec, string currentHash, string currentType, string currentSig, string newHash)
        {
            if (newHash.Length == 0 || currentHash != newHash) return Act.ShownChanged;
            return FillEdited(rec, currentHash, currentType, currentSig) ? Act.KeepEdited : Act.Keep;
        }

        /// <summary>Our fill differs from what we drew: its boundary, or its type (QA r2 m3: a type change counts too, kept on rerun).
        /// QA r6 M1: and its full shape (an edge turned into an arc with the same ends keeps FillHash, not ShapeSig). A shape that
        /// can't be read now counts as changed.</summary>
        public static bool FillEdited(Record rec, string currentHash, string currentType, string currentSig = "") =>
            currentHash != rec.FillHash || (rec.FillType.Length > 0 && currentType.Length > 0 && currentType != rec.FillType)
            || (rec.FillSig.Length > 0 && (currentSig.Length == 0 || currentSig != rec.FillSig));

        /// <summary>QA r6 M1: one region boundary edge as the host reads it. Kind = "line", "arc" or another curve type name;
        /// Points = start, end, then for any non-line the mid point (Evaluate(0.5, normalized)) and for an arc its centre; Radius
        /// for an arc (0 otherwise).</summary>
        public sealed class Edge
        {
            public string Kind = "line";
            public List<P3> Points = new List<P3>();
            public double Radius;
        }

        /// <summary>QA r6 M1: a full shape fingerprint of a region boundary: per loop, per edge its kind, every point and radius,
        /// rounded to 1/256 in. Unlike Geo.Hash (start points only) a straight edge and an arc with the same ends differ.</summary>
        public static string ShapeSig(IEnumerable<IEnumerable<Edge>> loops)
        {
            static string N(double x) => Math.Round(x * 3072.0).ToString(CultureInfo.InvariantCulture);
            var parts = new List<string?>();
            foreach (var loop in loops)
            {
                parts.Add("loop");
                foreach (var e in loop)
                    parts.Add(e.Kind + ":" + string.Join(";", e.Points.Select(p => N(p.X) + "," + N(p.Y) + "," + N(p.Z))) + ":" + N(e.Radius));
            }
            return Fingerprint(parts);
        }

        /// <summary>QA r6 M2: the parameter values of an element as sig parts (id=value, sorted by id), so a label driven by a
        /// parameter ("ZONE A" to "ZONE B") changes the fingerprint even when its box does not move.</summary>
        public static IEnumerable<string> ParamParts(IEnumerable<(long Id, string Value)> ps) =>
            ps.OrderBy(p => p.Id).ThenBy(p => p.Value, StringComparer.Ordinal).Select(p => "P" + p.Id.ToString(CultureInfo.InvariantCulture) + "=" + p.Value);

        /// <summary>
        /// QA r2 M1: filled regions in the key plan view that we did not draw for the sheet the key plan is on (a hatch the user
        /// drew, or our fill carried over when the user duplicated a key plan). Revit copies them into every copy, so every sheet
        /// would show two hatched areas. Ours = the fill named in a record with no copy (the key plan's own sheet). Never deleted.
        /// </summary>
        public static List<string> StrayFills(IEnumerable<string> regionUidsInKey, IEnumerable<Record> records)
        {
            var ours = new HashSet<string>(records.Where(r => r.Copy.Length == 0 && r.Fill.Length > 0).Select(r => r.Fill), StringComparer.Ordinal);
            return regionUidsInKey.Where(u => !ours.Contains(u)).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>The run note and the row text for stray fills (n &gt; 0); names = their element ids as the user can find them.</summary>
        public static string StrayNote(IList<string> names, string keyPlan) =>
            "Your key plan " + keyPlan + " has " + names.Count + (names.Count == 1 ? " filled region or detail item" : " filled regions or detail items") + " we didn't draw (id "
            + string.Join(", ", names) + "). We never delete them, but they show in every key plan copy as well as each sheet's own fill. If they aren't meant for every sheet, delete them from the key plan, delete the copies (Remove Key Plans selects them) and Run.";

        public static string StrayRow(int n) =>
            "The key plan holds " + n + (n == 1 ? " filled region or detail item" : " filled regions or detail items") + " we didn't draw, so this sheet may show " + (n == 1 ? "it" : "them") + " beside its own fill (see the note).";

        /// <summary>
        /// QA r3 M1: filled regions inside OUR copy for this sheet that are not this sheet's recorded fill (carried in when the copy
        /// was made while the key plan held a user hatch, or drawn by the user in the copy). Never deleted; the row is Check.
        /// </summary>
        public static List<string> CopyStrays(IEnumerable<string> regionUidsInCopy, Record? rec)
        {
            string own = rec?.Fill ?? "";
            return regionUidsInCopy.Where(u => u.Length > 0 && u != own).Distinct(StringComparer.Ordinal).ToList();
        }

        public static string CopyStrayRow(IList<string> ids) =>
            "This sheet's key plan copy holds " + ids.Count + (ids.Count == 1 ? " filled region or detail item" : " filled regions or detail items") + " copied in from the key plan (id "
            + string.Join(", ", ids) + "), so " + (ids.Count == 1 ? "it shows" : "they show") + " beside this sheet's own fill. We never delete " + (ids.Count == 1 ? "it" : "them")
            + ": if " + (ids.Count == 1 ? "it isn't" : "they aren't") + " meant for this sheet, delete " + (ids.Count == 1 ? "it" : "them") + " from this sheet's key plan copy.";

        /// <summary>QA r4 M1/m1: anything inside our copy that we did not make (not in the snapshot taken when we made the copy, not
        /// our recorded fill). Any kind: text, dimensions, regions, detail items, groups. The user's; never deleted.</summary>
        public static List<Item> UserItems(IEnumerable<Item> ownedByCopy, Record rec)
        {
            var snap = rec.OwnedKnown ? rec.OwnedSet() : new HashSet<string>(StringComparer.Ordinal);
            return ownedByCopy.Where(i => i.Uid.Length > 0 && i.Uid != rec.Fill && !snap.Contains(i.Uid))
                .GroupBy(i => i.Uid, StringComparer.Ordinal).Select(g => g.First()).ToList();
        }

        /// <summary>QA r5 M1: items we put in the copy (in the snapshot) whose content fingerprint is not the recorded one: the user
        /// edited them (or the fingerprint can't be read, either side). They are the user's now; never deleted. Our recorded fill
        /// is judged by Rerun.FillEdited instead (it may be redrawn after the snapshot).</summary>
        public static List<Item> EditedItems(IEnumerable<Item> ownedByCopy, Record rec)
        {
            if (!rec.OwnedKnown) return new List<Item>();
            var sigs = rec.OwnedSigs();
            return ownedByCopy.Where(i => i.Uid.Length > 0 && i.Uid != rec.Fill && sigs.TryGetValue(i.Uid, out var s) && (s.Length == 0 || i.Sig.Length == 0 || s != i.Sig))
                .GroupBy(i => i.Uid, StringComparer.Ordinal).Select(g => g.First()).ToList();
        }

        /// <summary>Hatches (filled regions, detail items, detail groups) the copy got from the key plan when we made it, unedited:
        /// ours to delete with the copy, but they show beside the sheet's fill, so the row is Check.</summary>
        public static List<Item> CarriedHatches(IEnumerable<Item> ownedByCopy, Record rec)
        {
            if (!rec.OwnedKnown) return new List<Item>();
            var snap = rec.OwnedSet();
            var edited = new HashSet<string>(EditedItems(ownedByCopy, rec).Select(i => i.Uid), StringComparer.Ordinal);
            return ownedByCopy.Where(i => i.Hatch && i.Uid.Length > 0 && i.Uid != rec.Fill && snap.Contains(i.Uid) && !edited.Contains(i.Uid))
                .GroupBy(i => i.Uid, StringComparer.Ordinal).Select(g => g.First()).ToList();
        }

        /// <summary>QA r6 m1: neutral wording. Items we didn't make are "added"; items we made whose fingerprint differs "differ from
        /// what we drew" (a user's edit, or Revit itself, e.g. a dimension value after a wall moved).</summary>
        static string ItemList(IList<Item> items, IList<Item> edited, IList<string> dependentViews)
        {
            var parts = items.Select(i => i.Kind + " " + i.Id + " added")
                .Concat(edited.Select(i => i.Kind + " " + i.Id + " differs from what we drew"))
                .Concat(dependentViews.Select(d => "dependent view " + d)).ToList();
            int n = parts.Count;
            return n + (n == 1 ? " item" : " items") + " not as we made " + (n == 1 ? "it" : "them") + " (" + string.Join(", ", parts) + ")";
        }

        /// <summary>The run row for a copy holding the user's items (Check).</summary>
        public static string UserItemsRow(IList<Item> items, IList<string> dependentViews) => UserItemsRow(items, new List<Item>(), dependentViews);

        public static string UserItemsRow(IList<Item> items, IList<Item> edited, IList<string> dependentViews) =>
            "This sheet's key plan copy holds " + ItemList(items, edited, dependentViews) + ". We never change or delete them.";

        /// <summary>A content fingerprint: SHA-256 of the parts (as the host reads them), first 16 bytes in hex. Any null part =
        /// unreadable = "" (never counts as unchanged).</summary>
        public static string Fingerprint(IEnumerable<string?> parts)
        {
            var list = parts.ToList();
            if (list.Any(p => p == null)) return "";
            using var sha = System.Security.Cryptography.SHA256.Create();
            var b = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\u001f", list.Select(p => p!.Length + ":" + p))));
            var sb = new StringBuilder();
            for (int i = 0; i < 16; i++) sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>QA r5 m1: one fingerprint of the key plan's own annotations (every item it owns but our fills). "?" = some item
        /// can't be read: then it never counts as unchanged.</summary>
        public static string NotesHash(IEnumerable<Item> keyItems)
        {
            var mine = keyItems.Where(i => i.Role != "fill" && i.Uid.Length > 0).GroupBy(i => i.Uid, StringComparer.Ordinal).Select(g => g.First()).ToList();
            if (mine.Any(i => i.Sig.Length == 0)) return "?";
            return Fingerprint(mine.OrderBy(i => i.Uid, StringComparer.Ordinal).Select(i => i.Uid + "~" + i.Sig));
        }

        /// <summary>The key plan's notes differ from those recorded when this sheet's copy was made. Older records = not compared.</summary>
        public static bool KeyNotesChanged(Record? rec, string currentNotesHash) =>
            rec != null && rec.Copy.Length > 0 && rec.KeyNotes.Length > 0 && (rec.KeyNotes == "?" || currentNotesHash == "?" || rec.KeyNotes != currentNotesHash);

        public const string KeyNotesRow = "Key plan notes changed since the copies were made. To refresh, delete the old copies (Remove Key Plans selects them) and Run.";

        /// <summary>QA r6 stop rule: the copy we recorded for a sheet no longer exists, so the record is dropped and the run treats
        /// the sheet as new.</summary>
        public static string CopyGoneRow(string sheet) => "What we made for " + sheet + " earlier was deleted, so we forgot it and treat this sheet as new.";

        /// <summary>A plain word for an element kind, from its BuiltInCategory name; else the category name; else "element".</summary>
        public static string Kind(string builtInCategory, string categoryName) => builtInCategory switch
        {
            "OST_TextNotes" => "text note",
            "OST_FilledRegion" => "filled region",
            "OST_MaskingRegion" => "masking region",
            "OST_DetailComponents" => "detail item",
            "OST_IOSDetailGroups" => "detail group",
            "OST_Dimensions" => "dimension",
            "OST_Lines" => "detail line",
            "OST_GenericAnnotation" => "annotation symbol",
            "OST_InsulationLines" => "insulation",
            _ => categoryName.Length > 0 ? categoryName.ToLowerInvariant() : "element",
        };

        /// <summary>Categories whose elements draw a hatch on the key plan (QA r4 m1), besides FilledRegion.</summary>
        public static bool HatchCategory(string builtInCategory) =>
            builtInCategory == "OST_FilledRegion" || builtInCategory == "OST_MaskingRegion" || builtInCategory == "OST_DetailComponents" || builtInCategory == "OST_IOSDetailGroups";

        /// <summary>Any stray fill in the key plan makes every row Check (never Done).</summary>
        public static Status WithStray(Status s, int strayCount) => strayCount > 0 && s == Status.Done ? Status.Check : s;

        /// <summary>Why a sheet counts as changed by the user (QA r1 M2), or "". Each case would otherwise give a second key plan or
        /// a stale fill on a Done row.</summary>
        public static string Changed(Record? rec, Found f, bool isReferenceSheet)
        {
            if (f.ForeignCopyFrom.Length > 0)
                return "The key plan copy we made for " + f.ForeignCopyFrom + " is placed on this sheet, so nothing was changed here. Move it back or delete it, then run again.";
            if (isReferenceSheet && rec != null && rec.Copy.Length > 0)
                return "This sheet held a copy we placed and now holds the key plan itself, so nothing was changed here. Use Remove Key Plans on this sheet to select what we made there, delete it, then Run.";
            if (isReferenceSheet && rec == null && f.KeyFillFromSheet.Length > 0)
                return "The key plan was moved here from " + f.KeyFillFromSheet + " and still shows the fill for that sheet, so nothing new was drawn. Use Remove Key Plans on " + f.KeyFillFromSheet + " to select what we made there, delete it, then Run.";
            if (!isReferenceSheet && rec != null && rec.Copy.Length == 0)
                return "The key plan was moved off this sheet" + (f.KeyPlanSheet.Length > 0 ? " to " + f.KeyPlanSheet : "") + "; the fill we drew for this sheet is still in it, so nothing was changed. Use Remove Key Plans on this sheet to select what we made there, delete it, then Run.";
            return "";
        }

        /// <summary>QA r7 m2: our copy stayed but its viewport was deleted, so it was placed again (an add).</summary>
        public static string PlacedAgainRow(string sheet) =>
            "The key plan viewport on " + sheet + " was deleted, so we placed it again. To leave this sheet out, uncheck it under More options.";

        public static string Say(Act a, string sheet, string detail = "") => a switch
        {
            Act.OtherKeyPlan => "The key plan on " + sheet + " was made from another key plan" + (detail.Length > 0 ? " (" + detail + ")" : "") + ", so nothing was changed or added. To replace it, use Remove Key Plans on this sheet to select what we made there, delete it, then Run.",
            Act.SheetChanged => detail,
            Act.KeepEdited => "The fill on " + sheet + " differs from what we drew, so we left it as it is.",
            Act.ShownChanged => "The shown area on " + sheet + " changed since we drew its fill. We never delete or redraw anything: select the old fill (we selected it for you), delete it, then Run.",
            Act.FillDeletedByUser => "The fill on " + sheet + " was deleted, so we didn't draw it again.",
            Act.RemovedByUser => "The key plan copy or its viewport on " + sheet + " was deleted, so nothing was made here.",
            Act.NotEditable => sheet + " or its key plan is borrowed by someone else, so nothing was changed on it.",
            _ => "",
        };

        /// <summary>The Status a sheet ends with after the action (plan status, made worse by ownership outcomes).</summary>
        public static Status Final(Status planned, Act a) => a switch
        {
            Act.RemovedByUser => Status.Skipped,
            Act.KeepEdited or Act.ShownChanged or Act.FillDeletedByUser or Act.NotEditable or Act.OtherKeyPlan or Act.SheetChanged => Status.Check,
            _ => planned,
        };
    }

    /// <summary>QA r6 stop rule: Remove Key Plans only reads. The host gives what exists; nothing is ever deleted.</summary>
    public interface IRemoveHost
    {
        /// <summary>The sheet's number, or "" when the sheet is gone.</summary>
        string SheetNumber(string sheetUid);
        /// <summary>Our marked copy view: its name and element id, or null when it no longer exists.</summary>
        (string Name, string Id)? Copy(string uid);
        /// <summary>Our marked fill: its element id, or null when it no longer exists.</summary>
        string? Fill(string uid);
        /// <summary>Never called by Remover (the Revit adapter throws). Kept so a fake can prove zero deletes.</summary>
        void Delete(string uid);
    }

    /// <summary>One thing Remove Key Plans lists and selects.</summary>
    public sealed class Listed
    {
        public string Sheet = "", What = "", Name = "", Id = "", Uid = "";
        public override string ToString() => Sheet + ": " + What + (Name.Length > 0 ? " \"" + Name + "\"" : "") + " (id " + Id + ")";
    }

    public static class Remover
    {
        public const string NoDeleteLine = "We don't delete anything; select these and press Delete if you want them gone.";

        /// <summary>Our copies (and our fills in the key plan itself) per sheet, all sheets or one. Records whose copy is gone are
        /// skipped here and dropped on the next Run. Reads only.</summary>
        public static List<Listed> List(IEnumerable<Record> records, string? onlySheetUid, IRemoveHost h)
        {
            var list = new List<Listed>();
            foreach (var r in records.OrderBy(r => r.Sheet, StringComparer.Ordinal))
            {
                if (onlySheetUid != null && r.Sheet != onlySheetUid) continue;
                var sheet = h.SheetNumber(r.Sheet);
                if (sheet.Length == 0) sheet = "a deleted sheet";
                if (r.Copy.Length > 0)
                {
                    if (h.Copy(r.Copy) is (string name, string id)) list.Add(new Listed { Sheet = sheet, What = "key plan copy", Name = name, Id = id, Uid = r.Copy });
                }
                else if (r.Fill.Length > 0 && h.Fill(r.Fill) is string fid)
                    list.Add(new Listed { Sheet = sheet, What = "fill we drew in the key plan", Id = fid, Uid = r.Fill });
            }
            return list.OrderBy(l => l.Sheet, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Message(IList<Listed> l) => l.Count == 0
            ? "Nothing made by this add-in was found here."
            : "Selected " + l.Count + (l.Count == 1 ? " item" : " items") + " this add-in made:\n" + string.Join("\n", l.Select(x => x.ToString())) + "\n\n" + NoDeleteLine;
    }

    /// <summary>Copy names and the result counts line.</summary>
    public static class Names
    {
        /// <summary>"&lt;key plan&gt; - &lt;sheet number&gt;", with the characters Revit refuses in view names (\ : { } [ ] | ; &lt; &gt; ? ` ~) made "-".</summary>
        public static string CopyName(string keyPlan, string sheetNumber)
        {
            var sb = new StringBuilder(keyPlan + " - " + sheetNumber);
            for (int i = 0; i < sb.Length; i++) if ("\\:{}[]|;<>?`~".IndexOf(sb[i]) >= 0) sb[i] = '-';
            return sb.ToString();
        }

        /// <summary>A unique copy name: "Key Plan - A101", then "Key Plan - A101 (2)" when the name is taken.</summary>
        public static string Unique(string wanted, ICollection<string> taken)
        {
            if (!taken.Contains(wanted)) return wanted;
            for (int i = 2; ; i++) { var n = wanted + " (" + i + ")"; if (!taken.Contains(n)) return n; }
        }

        /// <summary>More options: skip sheets whose number starts with any of these (comma separated, case-insensitive).</summary>
        public static bool Skipped(string sheetNumber, string prefixes) =>
            (prefixes ?? "").Split(',').Select(p => p.Trim()).Where(p => p.Length > 0)
                .Any(p => (sheetNumber ?? "").StartsWith(p, StringComparison.OrdinalIgnoreCase));

        public static string Counts(int done, int check, int skipped) =>
            done + " done, " + check + " to check, " + skipped + " skipped";
    }
}
