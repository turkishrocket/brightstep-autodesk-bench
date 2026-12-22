using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyPlan.Clipper2Lib;

namespace KeyPlan.Core
{
    /// <summary>
    /// What H0 proves about the frame of ViewCropRegionShapeManager.GetCropShape() for a Revit year. Until a host run proves it,
    /// every year is Unproven: both readings are computed, and they must agree with each other or with the scope box, else Check.
    /// </summary>
    public enum CropFrame { Unproven, Model, CropBoxTransform }

    /// <summary>One plan view as the host reads it (the shape Revit really gives: crop loops in "the coordinate frame of the view").</summary>
    public sealed class ViewArea
    {
        public string Name = "";
        public string Level = "";
        public bool CropActive;
        /// <summary>GetCropShape() loops, points exactly as Revit returns them (arcs already cut into chords).</summary>
        public List<List<P3>> CropLoops = new List<List<P3>>();
        /// <summary>View.CropBox.Transform.</summary>
        public Frame CropTransform = Frame.Identity;
        /// <summary>ViewCropRegionShapeManager.Split.</summary>
        public bool Split;
        /// <summary>The crop had an arc (cut into chords at 1/64 in).</summary>
        public bool HadArcs;
        /// <summary>The crop could not be read (GetCropShape threw or gave nothing).</summary>
        public string? ReadError;
        /// <summary>Scope box name and its 8 corners in model coordinates, when one is assigned.</summary>
        public string? ScopeBox;
        public List<P3>? ScopeBoxCorners;
    }

    public enum Status { Done, Check, Skipped }

    /// <summary>The area one view shows, in model XY, and whether it is proven.</summary>
    public sealed class Shown
    {
        public PathsD Area = new PathsD();
        public bool Proven;
        public List<string> Checks = new List<string>();
        public List<string> Notes = new List<string>();
    }

    public sealed class SheetPlan
    {
        public Status Status;
        /// <summary>Loops for FilledRegion.Create in model XY (empty = no fill).</summary>
        public PathsD Fill = new PathsD();
        public string FillHash = "";
        public List<string> Checks = new List<string>();
        public List<string> Notes = new List<string>();
        public string ShownText = "";
        /// <summary>Share of the union outside the key plan crop, in percent (0 when none).</summary>
        public double OutsidePercent;
        public string Reason => string.Join(" ", Checks.Concat(Notes));
    }

    /// <summary>Every Check sentence the add-in can write, in one place (guard test: a row is Done only when none applies).</summary>
    public static class Why
    {
        public static string NoCrop(string view) => view + " has no crop: it shows the whole level, so we can't fill its area.";
        public static string FrameUnproven(string view) => view + ": we couldn't prove where Revit puts this crop (it's rotated and has no scope box to compare with), so check the fill.";
        public static string FrameDisagree(string view) => view + ": the crop and its scope box don't line up either way we read the crop, so check the fill.";
        public static string ScopeMismatch(string view, string box) => view + ": the crop does not match scope box " + box + ", so check the fill (we drew the crop).";
        public static string SplitCrop(string view) => view + " has a split crop: the fill is the union of its pieces, so check it.";
        public static string CantRead(string view, string why) => view + ": the crop could not be read (" + why + ").";
        public static string TwoPlans(IEnumerable<string> views) => views.Count() + " plans on this sheet (" + string.Join(", ", views) + "): the fill shows all their areas.";
        public static string Outside(double pct) => "Part of the shown area is outside the key plan (" + pct.ToString("0.#", CultureInfo.InvariantCulture) + "%).";
        public const string AllOutside = "The shown area is outside the key plan, so nothing is filled.";
        public const string KeyPlanUnproven = "The key plan's own crop isn't proven (see the note at the top), so check the fill.";
        public const string Simplified = "Where crops nearly touch, the fill was simplified (Revit can't draw edges under 1/24 in), so check it.";
        public const string BadShape = "The filled area is too fine for Revit to draw (edges under 1/24 in), so nothing is filled.";
        public const string NoArea = "No plan on this sheet has a crop we can read, so nothing is filled.";
        public static string Arcs(string view) => view + ": curved crop edges are drawn as short straight lines (within 1/64 in).";
    }

    public static class Planner
    {
        /// <summary>Set from H0 per Revit year (Product.CropFrameFor). Tests change it to prove both branches.</summary>
        public static Func<CropFrame> FrameRule = () => CropFrame.Unproven;

        static PathsD Read(ViewArea v, bool viaTransform) =>
            Geo.Union(Geo.Paths(v.CropLoops.Select(l => l.Select(p => viaTransform ? v.CropTransform.OfPoint(p) : p))));

        /// <summary>The area one view shows in model XY, with the spec's Check rules (crop off, frame unproven, scope box, split).</summary>
        public static Shown ShownArea(ViewArea v)
        {
            var s = new Shown();
            if (!v.CropActive) { s.Checks.Add(Why.NoCrop(v.Name)); return s; }
            if (v.ReadError != null || v.CropLoops.Count == 0 || v.CropLoops.All(l => l.Count < 3))
            { s.Checks.Add(Why.CantRead(v.Name, v.ReadError ?? "no crop shape")); return s; }

            var model = Read(v, false);
            var viaT = Read(v, true);
            PathsD? box = null;
            if (v.ScopeBoxCorners != null && v.ScopeBoxCorners.Count >= 3)
                box = Geo.Union(Geo.Paths(new[] { Geo.Hull(v.ScopeBoxCorners) }));

            bool agree = Geo.Near(model, viaT, Geo.Inch256);
            var rule = FrameRule();
            bool proven;
            if (rule == CropFrame.Model) { s.Area = model; proven = true; }
            else if (rule == CropFrame.CropBoxTransform) { s.Area = viaT; proven = true; }
            else if (agree) { s.Area = model; proven = true; }
            else if (box != null)
            {
                bool m = Geo.Near(model, box, Geo.Inch16), t = Geo.Near(viaT, box, Geo.Inch16);
                if (m && !t) { s.Area = model; proven = true; }
                else if (t && !m) { s.Area = viaT; proven = true; }
                else { s.Area = model; proven = false; s.Checks.Add(Why.FrameDisagree(v.Name)); }
            }
            else { s.Area = model; proven = false; s.Checks.Add(Why.FrameUnproven(v.Name)); }

            if (box != null && proven && !Geo.Near(s.Area, box, Geo.Inch16) && !s.Checks.Any())
            { s.Checks.Add(Why.ScopeMismatch(v.Name, v.ScopeBox ?? "")); proven = false; }
            if (v.Split) { s.Checks.Add(Why.SplitCrop(v.Name)); proven = false; }
            if (v.HadArcs) s.Notes.Add(Why.Arcs(v.Name));
            s.Proven = proven && s.Checks.Count == 0;
            return s;
        }

        /// <summary>
        /// One sheet: union of the shown areas of its main plans, clipped to the key plan's crop. Done only when every read is
        /// proven, there is exactly one plan, nothing is outside the key plan and the fill is valid for Revit.
        /// </summary>
        public static SheetPlan Plan(IList<ViewArea> mainPlans, Shown keyPlan)
        {
            var r = new SheetPlan();
            var names = mainPlans.Select(v => string.IsNullOrEmpty(v.Level) || v.Name.Contains(v.Level) ? v.Name : v.Name + " (" + v.Level + ")").ToList();
            r.ShownText = string.Join("; ", names);
            if (mainPlans.Count == 0) { r.Status = Status.Skipped; r.Notes.Add("No plan on this sheet."); return r; }

            var areas = new PathsD();
            bool allProven = true;
            foreach (var v in mainPlans)
            {
                var s = ShownArea(v);
                r.Checks.AddRange(s.Checks);
                r.Notes.AddRange(s.Notes);
                allProven &= s.Proven;
                areas.AddRange(s.Area);
            }
            if (mainPlans.Count >= 2) r.Checks.Add(Why.TwoPlans(names));
            if (!keyPlan.Proven) r.Checks.Add(Why.KeyPlanUnproven);

            var union = Geo.Union(areas);
            double ua = Geo.Area(union);
            if (ua <= 1e-9)
            {
                if (!r.Checks.Any()) r.Checks.Add(Why.NoArea);
                r.Status = Status.Check;
                return r;
            }
            var clipped = keyPlan.Area.Count == 0 ? new PathsD() : Geo.Intersect(union, keyPlan.Area);
            double ca = Geo.Area(clipped);
            r.OutsidePercent = Math.Max(0, (ua - ca) / ua * 100);
            if (ca <= 1e-9) { r.Checks.Add(Why.AllOutside); r.Status = Status.Check; return r; }
            if (ua - ca > 1e-6) r.Checks.Add(Why.Outside(r.OutsidePercent));

            var fill = Geo.Clean(clipped);
            if (Geo.Invalid(fill) != null) { r.Checks.Add(Why.BadShape); r.Status = Status.Check; return r; }
            if (Math.Abs(Geo.Area(fill) - ca) > 1e-4 || !Geo.Near(fill, clipped, Geo.Inch64)) r.Checks.Add(Why.Simplified); // shape, not only area (QA r1 m7)
            r.Fill = fill;
            r.FillHash = Geo.Hash(fill);
            r.Status = allProven && keyPlan.Proven && r.Checks.Count == 0 ? Status.Done : Status.Check;
            return r;
        }
    }
}
