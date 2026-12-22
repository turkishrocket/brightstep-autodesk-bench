using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CopyMonitorCheck.Core
{
    /// <summary>Plain-words reason texts for paired rows.</summary>
    public static class Text
    {
        public static string Reason(Row r, Delta d, LengthUnit u, double tolFt, double tolDeg, bool moved, bool renamed)
        {
            var parts = new List<string>();
            if (moved)
            {
                if (r.Kind == Kind.Level)
                    parts.Add("Source level is " + Len(Math.Abs(d.Up), u) + (d.Up > 0 ? " higher" : " lower") + " in the link");
                else if (r.Kind == Kind.Grid && r.CopyPose != null && r.CopyPose.Arc)
                {
                    var bits = new List<string>();
                    if (d.Plan > tolFt) bits.Add("center moved " + Plan(d, u));
                    if (Math.Abs(d.RadiusChange) > tolFt) bits.Add("radius " + Len(Math.Abs(d.RadiusChange), u) + (d.RadiusChange > 0 ? " larger" : " smaller"));
                    parts.Add("Source grid " + string.Join(", ", bits));
                }
                else if (r.Kind == Kind.Grid)
                {
                    var bits = new List<string>();
                    if (d.Plan > tolFt) bits.Add("is " + Plan(d, u));
                    if (Math.Abs(d.TurnDeg) > tolDeg) bits.Add("turned " + Turn(d.TurnDeg));
                    parts.Add("Source grid " + string.Join(" and ", bits));
                }
                else
                {
                    var bits = new List<string>();
                    if (d.Plan > tolFt) bits.Add(Plan(d, u));
                    if (Math.Abs(d.Up) > tolFt) bits.Add(Len(Math.Abs(d.Up), u) + (d.Up > 0 ? " up" : " down"));
                    bool onlyTurn = bits.Count == 0;
                    if (Math.Abs(d.TurnDeg) > tolDeg) bits.Add("turned " + Turn(d.TurnDeg));
                    parts.Add((onlyTurn ? "Source " : "Source moved ") + string.Join(", ", bits));
                }
            }
            if (renamed) parts.Add("Renamed in the link: '" + r.OldName + "' -> '" + r.NewName + "'");
            if (parts.Count == 0) return "In step with " + r.SourceName + " in " + r.LinkFile;
            return string.Join("; ", parts);
        }

        public static string Len(double ft, LengthUnit u) => Units.Format(ft, u) + " " + Units.Label(u);

        /// <summary>"0.333 ft east", "0.300 ft east, 0.400 ft north": a component is named when it shows at the display precision, the larger one always.</summary>
        public static string Plan(Delta d, LengthUnit u)
        {
            double half = 0.5 * Math.Pow(10, -Units.Decimals(u));
            double e = Units.FromFeet(d.East, u), n = Units.FromFeet(d.North, u);
            var bits = new List<string>();
            bool eBig = Math.Abs(d.East) >= Math.Abs(d.North);
            if (Math.Abs(e) >= half || eBig) bits.Add(Len(Math.Abs(d.East), u) + (d.East >= 0 ? " east" : " west"));
            if (Math.Abs(n) >= half || !eBig) bits.Add(Len(Math.Abs(d.North), u) + (d.North >= 0 ? " north" : " south"));
            return string.Join(", ", bits);
        }

        public static string Turn(double deg) => Units.Deg(Math.Abs(deg)) + (deg > 0 ? " counter-clockwise" : " clockwise");
    }

    /// <summary>The run record (SPEC "Storage"): one text field on one DataStorage element. Tab-separated lines; strings escaped.</summary>
    public sealed class RunRecord
    {
        public sealed class Item
        {
            public string HostUid = "", LinkUid = "", SourceUid = "", HostName = "", SourceName = "", Code = "";
            public Kind Kind;
            public Status Status;
            public double[] CopyPose = new double[0], SourcePose = new double[0];
        }

        public sealed class Free
        {
            public string LinkUid = "", SourceUid = "", Name = "";
            public Kind Kind;
        }

        /// <summary>CMC2 (22 Dec QA r1 fix): CMC1 records could hold unconfirmed first-run guesses as pairs, so they are not read.</summary>
        public const string Magic = "CMC2";
        public string ModelGuid { get; set; } = "";
        public string Date { get; set; } = "";
        public string User { get; set; } = "";
        public double TolFt { get; set; } = Tolerances.DefaultDistanceFt;
        public double TolDeg { get; set; } = Tolerances.DefaultAngleDeg;
        public List<Item> Rows { get; } = new List<Item>();
        public List<Free> NotCopied { get; } = new List<Free>();

        public static RunRecord From(CheckResult r, string modelGuid, string date, string user)
        {
            var rec = new RunRecord { ModelGuid = modelGuid, Date = date, User = user, TolFt = r.TolFt, TolDeg = r.TolDeg };
            foreach (var x in r.Rows)
            {
                // A lost monitor is reported once, not stored again (m5).
                if (x.Code == Reasons.NoLongerMonitored) continue;
                // Stored pairs: OK/Changed rows (already from a stored pair), First run rows only when the user confirmed them,
                // and a pair this run could not use (link unloaded ...); never a one-to-one clash or an unconfirmed guess.
                string src = x.Status == Status.Ok || x.Status == Status.Changed ? x.SourceUid
                    : x.Status == Status.FirstRun ? (x.Confirmed ? x.SourceUid : "")
                    : x.KeptSourceUid;
                rec.Rows.Add(new Item
                {
                    HostUid = x.HostUid, LinkUid = x.LinkUid, SourceUid = src, HostName = x.HostName, SourceName = x.SourceName, Code = x.Code,
                    Kind = x.Kind, Status = x.Status, CopyPose = x.CopyPose?.ToArray(x.Kind) ?? new double[0], SourcePose = x.SourcePose?.ToArray(x.Kind) ?? new double[0],
                });
            }
            foreach (var n in r.NotCopied) rec.NotCopied.Add(new Free { LinkUid = n.LinkUid, SourceUid = n.SourceUid, Name = n.Name, Kind = n.Kind });
            return rec;
        }

        public string Serialize()
        {
            var sb = new StringBuilder(Magic).Append('\n');
            sb.Append(string.Join("\t", "M", E(ModelGuid), E(Date), E(User), Num.D(TolFt), Num.D(TolDeg))).Append('\n');
            foreach (var x in Rows)
                sb.Append(string.Join("\t", "R", E(x.HostUid), E(x.LinkUid), E(x.SourceUid), x.Kind.ToString(), x.Status.ToString(), E(x.Code), E(x.HostName), E(x.SourceName),
                    Arr(x.CopyPose), Arr(x.SourcePose))).Append('\n');
            foreach (var n in NotCopied) sb.Append(string.Join("\t", "N", E(n.LinkUid), E(n.SourceUid), n.Kind.ToString(), E(n.Name))).Append('\n');
            return sb.ToString();
        }

        /// <summary>Strict: anything unexpected throws FormatException (the caller ignores the record with a note).</summary>
        public static RunRecord Parse(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
            if (lines.Count < 2 || lines[0] != Magic) throw new FormatException("not a Copy Monitor Check run record");
            var m = lines[1].Split('\t');
            if (m.Length != 6 || m[0] != "M") throw new FormatException("bad header");
            var rec = new RunRecord { ModelGuid = U(m[1]), Date = U(m[2]), User = U(m[3]), TolFt = D(m[4]), TolDeg = D(m[5]) };
            foreach (var l in lines.Skip(2))
            {
                var f = l.Split('\t');
                if (f[0] == "R" && f.Length == 11)
                    rec.Rows.Add(new Item
                    {
                        HostUid = U(f[1]), LinkUid = U(f[2]), SourceUid = U(f[3]), Kind = En<Kind>(f[4]), Status = En<Status>(f[5]), Code = U(f[6]),
                        HostName = U(f[7]), SourceName = U(f[8]), CopyPose = ParseArr(f[9]), SourcePose = ParseArr(f[10]),
                    });
                else if (f[0] == "N" && f.Length == 5)
                    rec.NotCopied.Add(new Free { LinkUid = U(f[1]), SourceUid = U(f[2]), Kind = En<Kind>(f[3]), Name = U(f[4]) });
                else throw new FormatException("bad line");
            }
            return rec;
        }

        static T En<T>(string s) where T : struct => Enum.TryParse<T>(s, false, out var v) && Enum.IsDefined(typeof(T), v) ? v : throw new FormatException("bad value " + s);
        static double D(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : throw new FormatException("bad number");
        static string Arr(double[] a) => string.Join(";", a.Select(Num.D));
        static double[] ParseArr(string s) => s.Length == 0 ? new double[0] : s.Split(';').Select(D).ToArray();

        static string E(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s ?? "")
            {
                if (ch == '\\') sb.Append("\\\\"); else if (ch == '\t') sb.Append("\\t"); else if (ch == '\n') sb.Append("\\n"); else if (ch == '\r') sb.Append("\\r"); else sb.Append(ch);
            }
            return sb.ToString();
        }

        static string U(string s)
        {
            var sb = new StringBuilder();
            for (int k = 0; k < s.Length; k++)
            {
                if (s[k] != '\\') { sb.Append(s[k]); continue; }
                if (++k >= s.Length) throw new FormatException("bad escape");
                sb.Append(s[k] == 't' ? '\t' : s[k] == 'n' ? '\n' : s[k] == 'r' ? '\r' : s[k] == '\\' ? '\\' : throw new FormatException("bad escape"));
            }
            return sb.ToString();
        }
    }

    public sealed class SinceRow
    {
        public string Event { get; set; } = "";
        public Kind Kind { get; set; }
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
    }

    /// <summary>Since last run (SPEC story 3): at most one row per host element, plus one per new not-copied level or grid.</summary>
    public static class Since
    {
        public const string NoRecord = "No remembered run yet: the next run will show what changed since this one (keep Remember this run checked).";
        public const string OtherModel = "The remembered run belongs to another model (a copied file?), so it was ignored.";
        public const string Unreadable = "The remembered run could not be read, so it was ignored.";

        /// <summary>The stored text as a record of THIS model, or null with the note to show (none, unreadable, another model).</summary>
        public static RunRecord? Usable(string? text, string modelGuid, out string note)
        {
            note = "";
            if (string.IsNullOrEmpty(text)) { note = NoRecord; return null; }
            RunRecord rec;
            try { rec = RunRecord.Parse(text!); } catch (FormatException) { note = Unreadable; return null; }
            if (!string.Equals(rec.ModelGuid, modelGuid, StringComparison.OrdinalIgnoreCase)) { note = OtherModel; return null; }
            return rec;
        }

        public static List<SinceRow> Compare(RunRecord? old, CheckResult now)
        {
            var list = new List<SinceRow>();
            if (old == null) return list;
            var was = new Dictionary<string, RunRecord.Item>(StringComparer.Ordinal);
            foreach (var x in old.Rows) if (!was.ContainsKey(x.HostUid) && x.Code != Reasons.NoLongerMonitored) was[x.HostUid] = x;
            var isNow = new Dictionary<string, Row>(StringComparer.Ordinal);
            foreach (var r in now.Rows) if (r.Code != Reasons.NoLongerMonitored && !isNow.ContainsKey(r.HostUid)) isNow[r.HostUid] = r;

            foreach (var x in was.Values)
                if (!isNow.ContainsKey(x.HostUid))
                    list.Add(new SinceRow { Event = "Lost monitor", Kind = x.Kind, Name = x.HostName, Text = x.HostName + " no longer watches the link" });
            foreach (var r in now.Rows)
            {
                if (r.Code == Reasons.NoLongerMonitored || !isNow.TryGetValue(r.HostUid, out var me) || !ReferenceEquals(me, r)) continue;
                if (!was.TryGetValue(r.HostUid, out var x)) { list.Add(new SinceRow { Event = "Started monitoring", Kind = r.Kind, Name = r.HostName, Text = r.HostName + ": " + r.Reason }); continue; }
                if (r.Code == Reasons.SourceDeleted && x.Code != Reasons.SourceDeleted) { list.Add(new SinceRow { Event = "Source deleted", Kind = r.Kind, Name = r.HostName, Text = r.HostName + ": " + Reasons.SourceDeleted }); continue; }
                // A confirmed first run that is OK now is the expected outcome, not a change.
                if (r.Status != x.Status && !(x.Status == Status.FirstRun && r.Status == Status.Ok)) { list.Add(new SinceRow { Event = "Status changed", Kind = r.Kind, Name = r.HostName, Text = r.HostName + ": " + Word(x.Status) + " -> " + Word(r.Status) + " (" + r.Reason + ")" }); continue; }
                if (Moved(r.Kind, x.CopyPose, r.CopyPose, now) || Moved(r.Kind, x.SourcePose, r.SourcePose, now))
                    list.Add(new SinceRow { Event = "Moved", Kind = r.Kind, Name = r.HostName, Text = r.HostName + ": the copy or its source moved since the last run (" + r.Reason + ")" });
            }
            var oldFree = new HashSet<string>(old.NotCopied.Select(n => n.LinkUid + "\n" + n.SourceUid), StringComparer.Ordinal);
            var oldPaired = new HashSet<string>(old.Rows.Where(x => x.SourceUid.Length > 0).Select(x => x.LinkUid + "\n" + x.SourceUid), StringComparer.Ordinal);
            foreach (var n in now.NotCopied)
            {
                var k = n.LinkUid + "\n" + n.SourceUid;
                if (!oldFree.Contains(k) && !oldPaired.Contains(k))
                    list.Add(new SinceRow { Event = "New not copied", Kind = n.Kind, Name = n.Name, Text = (n.Kind == Kind.Level ? "Level " : "Grid ") + n.Name + " in " + n.LinkFile + " has no copy here" });
            }
            return list;
        }

        /// <summary>Both poses known and different beyond the tolerance (a pose that appears or disappears is a status change, not a move).</summary>
        static bool Moved(Kind k, double[] oldArr, Pose? now, CheckResult r)
        {
            if (now == null || oldArr.Length == 0) return false;
            var o = Pose.FromArray(k, oldArr);
            if (o == null) return false;
            var d = Drift.Of(k, o, now, r.TolFt);
            return !d.Within(r.TolFt, r.TolDeg) || d.EndsDiffer;
        }

        public static string Word(Status s) => s == Status.Ok ? "OK" : s == Status.Changed ? "Changed" : s == Status.FirstRun ? "First run" : "Check";
    }
}
