using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DeedPlotter.Core
{
    /// <summary>
    /// Splits a metes-and-bounds description into calls (SPEC Stories 2, Decisions "Formats read"). Reads a small set of
    /// known forms exactly; anything else becomes a Check note or a "Left out" line. Never drops text with a digit.
    /// </summary>
    public static class Parser
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string NumRx = @"(?<![\d.,/])(?:\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?|\.\d+)(?![\d/])";
        const string UnitRx = @"(?:feet|foot|ft\.?|chains?|chs?\.?|links?|lks?\.?|rods?|poles?|perch(?:es)?|varas?|vrs?\.?|meters?|metres?|m(?![A-Za-z])|'(?!'))";
        static readonly Regex Split = new Regex(@"\bthence\b|;", O);
        static readonly Regex Dist = new Regex("(?<n>" + NumRx + @")\s*(?<u>" + UnitRx + ")(?![A-Za-z])", O);
        static readonly Regex DistOfNoUnit = new Regex(@"\b(?:distance|length)\s+of\s+(?<n>" + NumRx + ")(?!\\s*" + UnitRx + ")", O);
        static readonly Regex AnyNum = new Regex(NumRx + @"(?:/\d+)?|\d+/\d+", O);
        static readonly Regex WordNumber = new Regex(@"\b(?:one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred|thousand)\b(?:[\s-]+(?:and\s+)?\w+){0,6}?\s+(?:feet|foot|chains?|links?|rods?|poles?|perches|varas?|meters?|metres?)\b", O);
        static readonly Regex IsCurve = new Regex(@"\bradius\b|\bR\s*=|along\s+(?:the\s+arc\s+of\s+)?(?:a|an|said|the)\s+(?:\w+\s+)?curve|(?<!beginning\s+of\s+(?:a|the)\s+)\bcurve\s+to\s+the\s+(?:left|right)|\b(?:left|right)[\s-]+hand\s+curve|\bcurving\s+(?:to\s+the\s+)?(?:left|right)", O);
        static readonly Regex Direction = new Regex(@"\bcurve\s+to\s+the\s+(?<d>left|right)|\bcurving\s+(?:to\s+the\s+)?(?<d>left|right)|\b(?<d>left|right)[\s-]+hand\s+curve|\bto\s+the\s+(?<d>left|right)\b", O);
        static readonly Regex Concave = new Regex(@"\bconcave\b", O);
        static readonly Regex Radius = new Regex(@"(?:\bradius(?:\s+of)?|\bR\s*=)\s*:?\s*(?<n>" + NumRx + @")\s*(?<u>" + UnitRx + ")?", O);
        static readonly Regex ArcLen = new Regex(@"(?:\barc\s+(?:length|distance)(?:\s+of)?|(?<!chord\s)\blength\s+of|\bL\s*=|\ban\s+arc\s+of)\s*:?\s*(?<n>" + NumRx + @")\s*(?<u>" + UnitRx + ")?", O);
        static readonly Regex Delta = new Regex(@"(?:\bcentral\s+angle(?:\s+of)?|\bdelta(?:\s+angle)?(?:\s+of)?\s*=?|Δ\s*=?|\bD\s*=)\s*:?\s*" + Angles.AngleRx, O);
        static readonly Regex ChordBrgKey = new Regex(@"\bchord\s+(?:bearing\s+(?:of\s+)?|(?:of\s+which\s+|which\s+)?bears\s+|bearing\s+)|\bCB\s*=\s*", O);
        static readonly Regex ChordLen = new Regex(@"(?:\bchord\s+(?:length|distance)(?:\s+of)?|\bchord\s+of|\bCH\s*=|\bC\s*=)\s*:?\s*(?<n>" + NumRx + @")\s*(?<u>" + UnitRx + ")?", O);
        static readonly Regex AfterChordBrg = new Regex(@"\G\s*,?\s*(?:(?:and|with)\s+)?(?:(?:a\s+)?(?:chord\s+)?(?:distance|length)\s+of\s+|for\s+)?(?<n>" + NumRx + @")\s*(?<u>" + UnitRx + ")?", O);
        static readonly Regex Containing = new Regex(@"\bcontaining\s+(?:an?\s+area\s+of\s+)?(?<a>" + NumRx + @")\s*(?<au>acres?|ac\.?|square\s+feet|sq\.?\s*ft\.?)(?:\s*[,(]?\s*(?:or\s+)?(?<b>" + NumRx + @")\s*(?<bu>acres?|ac\.?|square\s+feet|sq\.?\s*ft\.?)\s*\)?)?(?:,?\s*more\s+or\s+less)?", O);
        static readonly Regex PobEnd = new Regex(@"\bto\s+(?:the\s+)?(?:true\s+|actual\s+)?(?:point|place)\s+of\s+beginning\b|\bto\s+the\s+(?:T\.?)?P\.?O\.?B\b", O);

        sealed class Seg { public int Start; public string Text; }

        public static ParseResult Parse(string text, Settings settings = null)
        {
            settings ??= new Settings();
            var r = new ParseResult();
            var t = Angles.Normalize(text ?? "");
            // 1. The "containing X acres" clause: read it, then blank it (same length, so source offsets stay right).
            var cm = Containing.Match(t);
            if (cm.Success)
            {
                double? sq = AreaSqFt(cm.Groups["a"].Value, cm.Groups["au"].Value);
                if (cm.Groups["b"].Success)
                {
                    var b = AreaSqFt(cm.Groups["b"].Value, cm.Groups["bu"].Value);
                    // prefer the acreage statement; if both are given and disagree, keep both visible
                    if (IsAcres(cm.Groups["b"].Value + " " + cm.Groups["bu"].Value) && !IsAcres(cm.Groups["au"].Value)) sq = b;
                }
                r.DeedAreaSqFt = sq;
                r.DeedAreaText = cm.Value.Trim();
                t = t.Substring(0, cm.Index) + new string(' ', cm.Length) + t.Substring(cm.Index + cm.Length);
            }
            // 2. Split on "thence" and ";".
            var segs = new List<Seg>();
            int last = 0;
            foreach (Match m in Split.Matches(t))
            {
                segs.Add(new Seg { Start = last, Text = t.Substring(last, m.Index - last) });
                last = m.Index + m.Length;
            }
            segs.Add(new Seg { Start = last, Text = t.Substring(last) });

            foreach (var s in segs)
            {
                var trimmed = s.Text.Trim(' ', '\n', '\t', ',', '.', ':');
                if (trimmed.Length == 0) continue;
                bool curve = IsCurve.IsMatch(s.Text);
                var brg = Angles.FindBearing(s.Text);
                if (!curve && brg == null && !Dist.IsMatch(s.Text))
                {
                    r.LeftOut.Add(Collapse(trimmed));
                    continue;
                }
                var call = curve ? ParseCurve(s.Text) : ParseLine(s.Text, brg);
                int lead = s.Text.Length - s.Text.TrimStart().Length;
                call.Source = Collapse(s.Text.Trim());
                call.SourceIndex = s.Start + lead;
                call.SourceLength = s.Text.Trim().Length;
                r.Calls.Add(call);
            }
            // 3. Missing units: the deed's most common unit, marked Check.
            var units = r.Calls.Where(c => c.Unit != DistUnit.None).GroupBy(c => c.Unit).OrderByDescending(g => g.Count()).ToList();
            r.DefaultUnit = units.Count > 0 ? units[0].Key : DistUnit.Feet;
            foreach (var c in r.Calls.Where(c => c.Unit == DistUnit.None && (c.Distance != null || c.Radius != null || c.Arc != null || c.Chord != null)))
            {
                c.Unit = r.DefaultUnit;
                c.ParserNotes.Add("no unit written: used " + Units.Short(r.DefaultUnit, settings) + ", the deed's most common unit");
            }
            foreach (var c in r.Calls.Where(c => c.Unit == DistUnit.None)) c.Unit = r.DefaultUnit;
            // 4. Ties: every call up to one that ends "to the point of beginning" when more calls follow.
            for (int i = 0; i < r.Calls.Count - 1; i++)
                if (PobEnd.IsMatch(r.Calls[i].Source))
                {
                    for (int j = 0; j <= i; j++) r.Calls[j].Tie = true;
                }
            return r;
        }

        static bool IsAcres(string u) => u.TrimStart().StartsWith("ac", StringComparison.OrdinalIgnoreCase) || u.IndexOf("acre", StringComparison.OrdinalIgnoreCase) >= 0;
        static double? AreaSqFt(string n, string u)
        {
            var v = Num(n); if (v == null) return null;
            return IsAcres(u) ? v * 43560.0 : v;
        }

        static string Collapse(string s) => Regex.Replace(s, @"\s+", " ").Trim();

        internal static double? Num(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            return double.TryParse(s.Replace(",", ""), NumberStyles.Float, Inv, out var v) ? v : (double?)null;
        }

        /// <summary>Spans used by the parser; numbers outside them before the last one are "not used".</summary>
        sealed class Used
        {
            public readonly List<(int a, int b)> Spans = new List<(int, int)>();
            public void Add(int i, int len) { if (len > 0) Spans.Add((i, i + len)); }
            public bool Covers(int i) => Spans.Any(s => i >= s.a && i < s.b);
            public int End => Spans.Count == 0 ? 0 : Spans.Max(s => s.b);
        }

        static Call ParseLine(string text, Angles.Found brg)
        {
            var c = new Call { Kind = CallKind.Line };
            var used = new Used();
            if (brg != null)
            {
                used.Add(brg.Index, brg.Length);
                if (brg.Problem != null) c.ParserNotes.Add("bearing \"" + brg.Text.Trim() + "\": " + brg.Problem);
                else c.Azimuth = brg.Azimuth;
                var second = Angles.FindBearing(text, brg.Index + brg.Length);
                if (second != null) { c.ParserNotes.Add("more than one bearing in this call"); used.Add(second.Index, second.Length); }
            }
            var ds = Dist.Matches(text).Cast<Match>().Where(m => !used.Covers(m.Index)).ToList();
            var dists = new List<(double v, DistUnit u, int i, int len)>();
            foreach (var m in ds)
            {
                var u = Units.Parse(m.Groups["u"].Value);
                var v = Num(m.Groups["n"].Value);
                if (v == null || u == DistUnit.None) continue;
                // chains followed by links: one distance (5 chains 25 links = 5.25 chains)
                if (dists.Count > 0 && u == DistUnit.Links && dists[dists.Count - 1].u == DistUnit.Chains)
                {
                    var p = dists[dists.Count - 1];
                    var gap = text.Substring(p.i + p.len, m.Index - (p.i + p.len));
                    if (Regex.IsMatch(gap, @"^\s*(?:,|and)?\s*$", O))
                    {
                        dists[dists.Count - 1] = (p.v + v.Value / 100.0, DistUnit.Chains, p.i, m.Index + m.Length - p.i);
                        continue;
                    }
                }
                dists.Add((v.Value, u, m.Index, m.Length));
            }
            if (dists.Count > 0)
            {
                c.Distance = dists[0].v; c.Unit = dists[0].u;
                foreach (var d in dists) used.Add(d.i, d.len);
                if (dists.Count > 1) c.ParserNotes.Add("more than one distance in this call: used the first");
            }
            else
            {
                var nu = DistOfNoUnit.Match(text);
                if (nu.Success) { c.Distance = Num(nu.Groups["n"].Value); used.Add(nu.Index, nu.Length); }
            }
            Finish(c, text, used);
            return c;
        }

        static Call ParseCurve(string text)
        {
            var c = new Call { Kind = CallKind.Curve };
            var used = new Used();
            var unitsSeen = new List<DistUnit>();
            double? Len(Match m)
            {
                var v = Num(m.Groups["n"].Value);
                var u = m.Groups["u"].Success ? Units.Parse(m.Groups["u"].Value) : DistUnit.None;
                if (u != DistUnit.None) unitsSeen.Add(u);
                used.Add(m.Index, m.Length);
                return v == null ? null : (double?)v.Value;
            }
            // chord bearing first, so "chord bears N.. E 38.27 feet" is not read as anything else
            var ck = ChordBrgKey.Match(text);
            if (ck.Success)
            {
                var b = Angles.FindBearing(text, ck.Index + ck.Length);
                if (b != null && text.Substring(ck.Index + ck.Length, b.Index - (ck.Index + ck.Length)).Trim().Length == 0)
                {
                    used.Add(ck.Index, b.Index + b.Length - ck.Index);
                    if (b.Problem != null) c.ParserNotes.Add("chord bearing: " + b.Problem); else c.Azimuth = b.Azimuth;
                    var after = AfterChordBrg.Match(text, b.Index + b.Length);
                    if (after.Success && !ChordLen.IsMatch(text)) c.Chord = Len(after);
                }
            }
            var rm = Radius.Match(text); if (rm.Success && !used.Covers(rm.Index)) c.Radius = Len(rm);
            var am = ArcLen.Match(text); if (am.Success && !used.Covers(am.Index)) c.Arc = Len(am);
            var chm = ChordLen.Match(text); if (chm.Success && !used.Covers(chm.Index)) c.Chord = Len(chm);
            var dm = Delta.Match(text);
            if (dm.Success && !used.Covers(dm.Index))
            {
                used.Add(dm.Index, dm.Length);
                var v = Angles.ParseAngleCell(text.Substring(dm.Groups["d"].Index, dm.Index + dm.Length - dm.Groups["d"].Index));
                if (v == null || v.Value <= 0 || v.Value >= 360) c.ParserNotes.Add("central angle \"" + dm.Value.Trim() + "\" not read");
                else c.DeltaDeg = v;
            }
            var dir = Direction.Match(text);
            if (dir.Success) { c.Right = dir.Groups["d"].Value.Equals("right", StringComparison.OrdinalIgnoreCase); used.Add(dir.Index, dir.Length); }
            else if (Concave.IsMatch(text)) c.ParserNotes.Add("\"concave\" direction: set left or right");
            // a bearing that is not the chord bearing (tangent bearing, radial bearing): not used
            foreach (var b in AllBearings(text)) if (!used.Covers(b.Index)) { c.ParserNotes.Add("a bearing in this curve call was not used: " + b.Text.Trim()); used.Add(b.Index, b.Length); }
            if (unitsSeen.Count > 0)
            {
                c.Unit = unitsSeen[0];
                if (unitsSeen.Distinct().Count() > 1) c.ParserNotes.Add("mixed units in this curve call");
            }
            Finish(c, text, used);
            return c;
        }

        static IEnumerable<Angles.Found> AllBearings(string text)
        {
            int i = 0;
            while (i < text.Length)
            {
                var b = Angles.FindBearing(text, i);
                if (b == null) yield break;
                yield return b;
                i = b.Index + Math.Max(1, b.Length);
            }
        }

        /// <summary>End words, and Check notes for numbers the parser did not use or numbers written in words.</summary>
        static void Finish(Call c, string text, Used used)
        {
            int end = used.End;
            foreach (Match m in AnyNum.Matches(text))
                if (!used.Covers(m.Index) && m.Index < end)
                    c.ParserNotes.Add("number not used: " + m.Value);
            if (WordNumber.IsMatch(text)) c.ParserNotes.Add("a number written in words: type it in");
            var sb = new StringBuilder();
            for (int i = 0; i < text.Length; i++) sb.Append(used.Covers(i) ? ' ' : text[i]);
            c.EndWords = Collapse(Regex.Replace(sb.ToString(), @"^[\s,.:]+|[\s,.:]+$", ""));
            c.EndWords = Regex.Replace(c.EndWords, @"\s+([,.])", "$1").Trim(' ', ',', '.');
            if (Regex.IsMatch(c.EndWords, @"^(?:(?:a|the|and|of|distance|length|for|along|with|,|\s)+)$", O)) c.EndWords = "";
        }
    }
}
