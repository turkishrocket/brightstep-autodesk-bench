using System;
using System.Collections.Generic;
using System.Linq;

namespace CopyMonitorCheck.Core
{
    /// <summary>Every Check reason the product prints (guard test: none of them can end as OK; each is quoted in the help page).</summary>
    public static class Reasons
    {
        public const string Both = "Monitors a link and this model at once: can't compare";
        public const string Other = "Not measured in v1 (only levels, grids and fixtures are)";
        public const string MultiSegment = "Multi-segment grid: not measured in v1";
        public const string HostGone = "The fixture's host is gone";
        public const string NoLink = "Revit reports no link for this monitor";
        public const string ManyLinks = "Watches {0} links: can't tell which one";
        public const string NotALink = "The monitored id is not a link instance";
        public const string Nested = "Nested link: not compared in v1";
        public const string NotLoaded = "Link not loaded: can't compare";
        public const string LinkUnread = "The link could not be read";
        public const string Mirrored = "Mirrored link: can't compare";
        public const string Geometry = "This element's position could not be read";
        public const string SourceGeometry = "The source's position could not be read";
        public const string Shape = "Grid changed between straight and curved";
        public const string Several = "Several link elements sit here: can't tell which one this copy watches";
        public const string RenamedOrMoved = "A different link {0} sits exactly here: renamed or moved?";
        public const string CantTell = "Can't tell which element in {0} this copy watches";
        public const string FixtureNotMatched = "Moved or not matched; run once when the models agree to start tracking";
        public const string OneToOne = "Another copy points to the same link element";
        public const string NoLongerMonitored = "No longer monitored";
        public const string LocalNotFound = "The monitored element in this model was not found";
        public const string LocalMany = "Monitors {0} elements in this model: can't tell which one";

        public static readonly string[] AllCheck =
        {
            Both, Other, MultiSegment, HostGone, NoLink, ManyLinks, NotALink, Nested, NotLoaded, LinkUnread, Mirrored, Geometry, SourceGeometry,
            Shape, Several, RenamedOrMoved, CantTell, FixtureNotMatched, OneToOne, NoLongerMonitored, LocalNotFound, LocalMany,
        };

        /// <summary>The one Changed row with no numbers.</summary>
        public const string SourceDeleted = "Source deleted in the link";

        /// <summary>First run rows (no stored pair): the proposal is shown, never OK.</summary>
        public const string FirstRunExact = "First run: lines up with {0} (unconfirmed)";
        public const string FirstRunName = "First run: same name, {0} apart (unconfirmed)";
        public const string FirstRunNameTurned = "First run: same name, turned {0} (unconfirmed)";
        public const string FirstRunSummary = "{0} rows are on their first run: they become OK or Changed from the next run once confirmed (Confirm first run).";
    }

    /// <summary>Pairs each monitoring host element with its source (SPEC "Pairing") and measures the drift. Unsure = Check, never a better number.</summary>
    public static class Checker
    {
        public static CheckResult Run(CheckInput i)
        {
            var res = new CheckResult { TolFt = i.TolFt, TolDeg = i.TolDeg, Unit = i.Unit };
            var stored = new Dictionary<string, RunRecord.Item>(StringComparer.Ordinal);
            if (i.Last != null) foreach (var it in i.Last.Rows) if (it.HostUid.Length > 0 && !stored.ContainsKey(it.HostUid)) stored[it.HostUid] = it;
            var usedLinks = new Dictionary<string, LinkDoc>(StringComparer.Ordinal);
            var seenHosts = new HashSet<string>(StringComparer.Ordinal);

            foreach (var c in i.Copies)
            {
                if (!seenHosts.Add(c.UniqueId)) continue; // each host element once
                stored.TryGetValue(c.UniqueId, out var st);
                var r = new Row { Kind = c.Kind, HostUid = c.UniqueId, HostId = c.Id, HostName = c.Name, CopyPose = c.Pose };
                res.Rows.Add(r);
                if (c.MonitorsLink && c.MonitorsLocal) { Check(r, Reasons.Both); continue; }
                if (!c.MonitorsLink && !c.MonitorsLocal) { Check(r, Reasons.NoLongerMonitored); continue; }
                if (c.MonitorsLocal) { r.Local = true; LocalRow(i, c, r); continue; }

                // Step 1: exactly one id, a loaded, readable, not nested, not mirrored link instance.
                var ids = c.LinkIds.Distinct().ToList();
                if (ids.Count == 0) { Check(r, Reasons.NoLink); continue; }
                if (ids.Count > 1) { Check(r, string.Format(Reasons.ManyLinks, ids.Count)); continue; }
                if (!i.Links.TryGetValue(ids[0], out var L)) { Check(r, Reasons.NotALink); continue; }
                r.LinkUid = L.UniqueId; r.LinkFile = L.FileName; r.LinkInstance = L.InstanceName; r.LinkId = L.Id;
                if (st != null && st.LinkUid == L.UniqueId) r.KeptSourceUid = st.SourceUid;
                if (L.Nested) { Check(r, Reasons.Nested); continue; }
                if (!L.Loaded) { Check(r, Reasons.NotLoaded); r.Details = StoredDetails(st); continue; }
                if (L.Total == null || L.Elements == null) { Check(r, Reasons.LinkUnread); r.Details = L.ReadError; continue; }
                if (!(L.Total.Determinant > 0)) { Check(r, Reasons.Mirrored); continue; }
                usedLinks[L.UniqueId] = L;
                if (c.Kind == Kind.Other) { Check(r, Reasons.Other); continue; }
                if (c.MultiSegment) { Check(r, Reasons.MultiSegment); continue; }
                if (c.HostGone) { Check(r, Reasons.HostGone); continue; }
                if (c.Pose == null) { Check(r, Reasons.Geometry); continue; }

                // Step 2: the stored pair.
                if (st != null && st.LinkUid == L.UniqueId && st.SourceUid.Length > 0)
                {
                    var src = L.Elements.FirstOrDefault(e => e.UniqueId == st.SourceUid);
                    if (src == null || src.Kind != c.Kind)
                    {
                        r.Status = Status.Changed; r.Code = Reasons.SourceDeleted; r.Reason = Reasons.SourceDeleted;
                        r.SourceUid = st.SourceUid; r.SourceName = st.SourceName; r.PairedBy = PairedBy.LastRun;
                        continue;
                    }
                    Pair(i, r, c, src, L.Total, PairedBy.LastRun);
                    continue;
                }

                // Step 3: exact unique coincidence.
                var cands = L.Elements.Where(e => e.Kind == c.Kind && (c.Kind != Kind.Fixture || e.Category == c.Category)).ToList();
                var scored = new List<(Elem E, Delta? D)>();
                foreach (var e in cands) scored.Add((e, e.Pose == null ? null : Drift.Of(c.Kind, c.Pose, e.Pose.In(L.Total, c.Kind), i.TolFt)));
                var within = scored.Where(s => s.D != null && s.D.Within(i.TolFt, i.TolDeg)).Select(s => s.E).ToList();
                var near = scored.Where(s => s.D != null && s.D.Within(Tolerances.UniqueFactor * i.TolFt, Tolerances.UniqueFactor * i.TolDeg)).Select(s => s.E).ToList();
                bool named = c.Kind == Kind.Level || c.Kind == Kind.Grid;
                string word = c.Kind == Kind.Level ? "level" : "grid";
                if (within.Count >= 2 || (within.Count == 1 && near.Count >= 2)) { Check(r, Reasons.Several); r.Details = Nearest(scored); continue; }
                if (within.Count == 1)
                {
                    var s = within[0];
                    // Renamed in place, or a neighbour moved onto this spot while the copy's own source moved away? Can't tell: Check.
                    // A different name at the copy's exact spot: renamed in place, or another one moved here? Can't tell without a stored pair: Check.
                    if (named && s.Name != c.Name)
                    { Check(r, string.Format(Reasons.RenamedOrMoved, word)); r.Details = Nearest(scored); continue; }
                    Pair(i, r, c, s, L.Total, PairedBy.Exact);
                    FirstRun(r, i);
                    continue;
                }
                if (!named) { Check(r, Reasons.FixtureNotMatched); r.Details = Nearest(scored); continue; }

                // Step 4: levels and grids, the unique same name (exact, ordinal), and no other candidate near the copy.
                var byName = cands.Where(e => e.Name == c.Name).ToList();
                if (byName.Count == 1)
                {
                    var n = byName[0];
                    if (near.Any(x => !ReferenceEquals(x, n))) { Check(r, string.Format(Reasons.RenamedOrMoved, word)); r.Details = Nearest(scored); continue; }
                    Pair(i, r, c, n, L.Total, PairedBy.Name);
                    FirstRun(r, i);
                    continue;
                }
                // Step 5.
                Check(r, string.Format(Reasons.CantTell, L.FileName)); r.Details = Nearest(scored);
            }

            // Step 6: one-to-one (First run proposals count too). The shared source is watched, so it is not "Not copied" (m6).
            var watched = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in res.Rows.Where(r => r.Status != Status.Check && r.SourceUid.Length > 0 && !r.Local).GroupBy(r => r.LinkUid + "\n" + r.SourceUid).Where(g => g.Count() > 1))
                watched.Add(g.Key);
            foreach (var g in res.Rows.Where(r => r.Status != Status.Check && r.SourceUid.Length > 0 && !r.Local).GroupBy(r => r.LinkUid + "\n" + r.SourceUid).Where(g => g.Count() > 1))
                foreach (var r in g) { var keep = r.SourceName; Check(r, Reasons.OneToOne); r.KeptSourceUid = ""; r.Details = "Both point to: " + keep; }
            foreach (var g in res.Rows.Where(r => r.Status != Status.Check && r.SourceUid.Length > 0 && r.Local).GroupBy(r => r.SourceUid).Where(g => g.Count() > 1))
                foreach (var r in g) { Check(r, Reasons.OneToOne); r.KeptSourceUid = ""; }

            // Lost monitors: in the remembered run, not monitoring now, element still here.
            if (i.Last != null)
                foreach (var it in i.Last.Rows)
                    if (!seenHosts.Contains(it.HostUid) && i.StillHere.TryGetValue(it.HostUid, out var nowName) && seenHosts.Add(it.HostUid))
                    {
                        var r = new Row { Kind = it.Kind, HostUid = it.HostUid, HostName = nowName, LinkUid = it.LinkUid };
                        Check(r, Reasons.NoLongerMonitored);
                        res.Rows.Add(r);
                    }

            // Not copied: levels and grids of each link read for at least one row, that no row is paired with.
            foreach (var L in usedLinks.Values.OrderBy(l => l.FileName, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.InstanceName, StringComparer.Ordinal))
            {
                var paired = new HashSet<string>(res.Rows.Where(r => r.LinkUid == L.UniqueId && r.Status != Status.Check && r.SourceUid.Length > 0).Select(r => r.SourceUid), StringComparer.Ordinal);
                foreach (var k in watched) if (k.StartsWith(L.UniqueId + "\n", StringComparison.Ordinal)) paired.Add(k.Substring(L.UniqueId.Length + 1));
                foreach (var e in L.Elements!.Where(e => (e.Kind == Kind.Level || e.Kind == Kind.Grid) && !paired.Contains(e.UniqueId))
                             .OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.Ordinal))
                    res.NotCopied.Add(new NotCopied { LinkUid = L.UniqueId, LinkFile = L.FileName, LinkInstance = L.InstanceName, SourceUid = e.UniqueId, Kind = e.Kind, Name = e.Name });
            }
            res.LinksRead = usedLinks.Count;
            return res;
        }

        /// <summary>"Confirm first run": the picked First run rows (all of them when none is picked) are confirmed, so their pairs are stored with
        /// the remembered run. Returns how many rows it confirmed. Never changes a row's status or numbers.</summary>
        public static int Confirm(CheckResult res, ICollection<string>? hostUids)
        {
            var pick = hostUids != null && res.Rows.Any(r => r.Status == Status.FirstRun && hostUids.Contains(r.HostUid));
            int n = 0;
            foreach (var r in res.Rows)
                if (r.Status == Status.FirstRun && !r.Confirmed && (!pick || hostUids!.Contains(r.HostUid))) { r.Confirmed = true; n++; }
            return n;
        }

        static void LocalRow(CheckInput i, HostCopy c, Row r)
        {
            var ids = c.LocalIds.Distinct().ToList();
            if (ids.Count > 1) { Check(r, string.Format(Reasons.LocalMany, ids.Count)); return; }
            if (ids.Count == 0 || !i.Local.TryGetValue(ids[0], out var src) || src.Kind != c.Kind) { Check(r, Reasons.LocalNotFound); return; }
            r.LinkFile = "This model"; r.LinkInstance = "";
            if (c.Kind == Kind.Other) { Check(r, Reasons.Other); return; }
            if (c.MultiSegment) { Check(r, Reasons.MultiSegment); return; }
            if (c.HostGone) { Check(r, Reasons.HostGone); return; }
            if (c.Pose == null) { Check(r, Reasons.Geometry); return; }
            Pair(i, r, c, src, Xform.Identity, PairedBy.Local);
        }

        static void Pair(CheckInput i, Row r, HostCopy c, Elem src, Xform t, PairedBy by)
        {
            r.SourceUid = src.UniqueId; r.SourceName = src.Name; r.PairedBy = by;
            if (src.Pose == null) { Check(r, Reasons.SourceGeometry); r.KeptSourceUid = src.UniqueId; return; }
            var sp = src.Pose.In(t, c.Kind);
            var d = Drift.Of(c.Kind, c.Pose!, sp, i.TolFt);
            if (d.ShapeDiffers) { Check(r, Reasons.Shape); r.KeptSourceUid = src.UniqueId; return; }
            r.SourcePose = sp;
            r.Up = c.Kind == Kind.Grid ? (double?)null : d.Up;
            r.East = c.Kind == Kind.Level ? (double?)null : d.East;
            r.North = c.Kind == Kind.Level ? (double?)null : d.North;
            r.TurnDeg = c.Kind == Kind.Level || (c.Kind == Kind.Grid && c.Pose!.Arc) ? (double?)null : d.TurnDeg;
            r.RadiusChange = c.Kind == Kind.Grid && c.Pose!.Arc ? d.RadiusChange : (double?)null;
            // Names: levels and grids from a link only (local monitors watch a differently named element by nature; fixture names are type names).
            bool renamed = !r.Local && (c.Kind == Kind.Level || c.Kind == Kind.Grid) && src.Name != c.Name;
            bool moved = !d.Within(i.TolFt, i.TolDeg);
            if (renamed) { r.OldName = c.Name; r.NewName = src.Name; }
            if (d.EndsDiffer) r.Note = "Ends differ (extents only)";
            r.Status = moved || renamed ? Status.Changed : Status.Ok;
            r.Code = moved && renamed ? "moved+renamed" : moved ? "moved" : renamed ? "renamed" : "ok";
            r.Reason = Text.Reason(r, d, i.Unit, i.TolFt, i.TolDeg, moved, renamed);
        }

        /// <summary>No stored pair: keep the proposed pair and its numbers, but the row is First run (never OK, never Changed).</summary>
        static void FirstRun(Row r, CheckInput i)
        {
            if (r.Status == Status.Check) return;
            r.Status = Status.FirstRun;
            if (r.PairedBy == PairedBy.Exact) { r.Code = "first-run-exact"; r.Reason = string.Format(Reasons.FirstRunExact, r.SourceName); return; }
            r.Code = "first-run-name";
            double dist = r.Kind == Kind.Level ? Math.Abs(r.Up ?? 0) : Math.Sqrt(Math.Pow(r.East ?? 0, 2) + Math.Pow(r.North ?? 0, 2));
            r.Reason = dist <= i.TolFt && r.TurnDeg.HasValue
                ? string.Format(Reasons.FirstRunNameTurned, Text.Turn(r.TurnDeg.Value))
                : string.Format(Reasons.FirstRunName, Text.Len(dist, i.Unit));
        }

        static void Check(Row r, string reason)
        {
            r.Status = Status.Check; r.Code = reason; r.Reason = reason;
            r.East = r.North = r.Up = r.TurnDeg = r.RadiusChange = null;
            r.SourceUid = ""; r.SourceName = ""; r.PairedBy = PairedBy.None; r.SourcePose = null; r.OldName = r.NewName = ""; r.Note = "";
        }

        static string StoredDetails(RunRecord.Item? st) =>
            st == null || st.SourceUid.Length == 0 ? "" : "Last run: watched " + (st.SourceName.Length > 0 ? st.SourceName : st.SourceUid) + " (" + st.Status + ").";

        /// <summary>The 3 nearest candidates, as text for the Details pane (never in the drift columns).</summary>
        static string Nearest(List<(Elem E, Delta? D)> scored) =>
            "Nearest in the link: " + string.Join("; ", scored.Where(s => s.D != null).OrderBy(s => s.D!.Plan + Math.Abs(s.D.Up) + Math.Abs(s.D.RadiusChange)).Take(3)
                .Select(s => (s.E.Name.Length > 0 ? s.E.Name : s.E.UniqueId))) + (scored.Count == 0 ? "none of this kind" : "");
    }
}
