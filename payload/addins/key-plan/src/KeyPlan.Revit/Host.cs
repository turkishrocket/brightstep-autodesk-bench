using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using KeyPlan.Clipper2Lib;
using KeyPlan.Core;

namespace KeyPlan.Revit
{
    /// <summary>Our marker on every element we make: Role = copy | fill | records, Data = sheet UniqueId (or the record text).</summary>
    internal static class Mark
    {
        static readonly Guid Id = new Guid(Product.MarkSchemaGuid);

        static Schema Make()
        {
            var s = Schema.Lookup(Id);
            if (s != null) return s;
            var b = new SchemaBuilder(Id);
            b.SetSchemaName("BrightstepKeyPlan");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetDocumentation("Made by Key Plan for Revit (Remove Key Plans lists and selects these).");
            b.AddSimpleField("Role", typeof(string));
            b.AddSimpleField("Data", typeof(string));
            return b.Finish();
        }

        public static (string Role, string Data)? Read(Element? e)
        {
            if (e == null || !e.IsValidObject) return null;
            var s = Schema.Lookup(Id);
            if (s == null) return null;
            var en = e.GetEntity(s);
            if (en == null || !en.IsValid()) return null;
            return (en.Get<string>("Role") ?? "", en.Get<string>("Data") ?? "");
        }

        public static bool Is(Element? e, string role) => Read(e)?.Role == role;

        public static void Set(Element e, string role, string data)
        {
            var en = new Entity(Make());
            en.Set("Role", role);
            en.Set("Data", data);
            e.SetEntity(en);
        }

        /// <summary>Every element in the model that carries our marker with this role.</summary>
        public static List<Element> All(Document doc, string role)
        {
            if (Schema.Lookup(Id) == null) return new List<Element>();
            var f = new ExtensibleStorageFilter(Id);
            return new FilteredElementCollector(doc).WherePasses(f).Where(e => Is(e, role)).ToList();
        }

        public static Dictionary<string, Record> Records(Document doc) =>
            Record.ParseAll(All(doc, "records").Select(e => Read(e)?.Data).FirstOrDefault());

        public static void SaveRecords(Document doc, IEnumerable<Record> recs)
        {
            var ds = All(doc, "records").FirstOrDefault() ?? DataStorage.Create(doc);
            Set(ds, "records", Record.SerializeAll(recs));
        }
    }

    /// <summary>Reads plan views into the host-free shape (ViewArea) exactly as Revit gives them.</summary>
    internal static class Read
    {
        /// <summary>QA r4 M1/m1: every element the view owns (OwnerViewId == view), any kind, as host-free Items.</summary>
        public static List<Item> Items(Document doc, View v)
        {
            var list = new List<Item>();
            foreach (var e in new FilteredElementCollector(doc).OwnedByView(v.Id).WhereElementIsNotElementType().ToElements())
            {
                if (e == null || e.OwnerViewId != v.Id) continue;
                string bic = "", name = "";
                try { var c = e.Category; if (c != null) { name = c.Name ?? ""; bic = c.BuiltInCategory.ToString(); } } catch (Exception) { }
                list.Add(new Item { Uid = e.UniqueId, Id = e.Id.Value.ToString(), Kind = e is FilledRegion && bic.Length == 0 ? "filled region" : Rerun.Kind(bic, name),
                    Hatch = e is FilledRegion || Rerun.HatchCategory(bic), Sig = Sig(doc, v, e, bic), Role = Mark.Read(e)?.Role ?? "" });
            }
            return list;
        }

        static string N(double x) => Math.Round(x * 3072.0).ToString(System.Globalization.CultureInfo.InvariantCulture); // 1/256 in
        static string Pt(XYZ? p) => p == null ? "-" : N(p.X) + "," + N(p.Y) + "," + N(p.Z);

        /// <summary>
        /// QA r5 M1: a content fingerprint of one element as the API gives it: category, type, location, box in the view, and per
        /// kind the text with its formatting and leaders, a region's boundary, a line's ends, a dimension's value. Rounded to
        /// 1/256 in. Anything that throws = "" (unreadable: the element never counts as unchanged).
        /// </summary>
        internal static string Sig(Document doc, View v, Element e, string bic)
        {
            try
            {
                var parts = new List<string?> { bic, e.GetType().Name, doc.GetElement(e.GetTypeId())?.UniqueId ?? "-" };
                switch (e.Location)
                {
                    case LocationPoint lp: parts.Add("p" + Pt(lp.Point)); try { parts.Add("r" + N(lp.Rotation)); } catch (Exception) { parts.Add("r-"); } break;
                    case LocationCurve lc: parts.Add("c" + Pt(lc.Curve.GetEndPoint(0)) + ";" + Pt(lc.Curve.GetEndPoint(1))); break;
                    default: parts.Add("l-"); break;
                }
                var bb = e.get_BoundingBox(v);
                parts.Add(bb == null ? "b-" : "b" + Pt(bb.Min) + ";" + Pt(bb.Max));
                if (e is TextNote tn)
                {
                    parts.Add("t" + tn.Text);
                    parts.Add("w" + N(tn.Width) + " " + Pt(tn.Coord) + " " + tn.HorizontalAlignment + " " + tn.VerticalAlignment);
                    var ft = tn.GetFormattedText();
                    parts.Add("f" + ft.GetBoldStatus() + ft.GetItalicStatus() + ft.GetUnderlineStatus() + ft.GetAllCapsStatus() + ft.GetSubscriptStatus() + ft.GetSuperscriptStatus());
                    foreach (var l in tn.GetLeaders()) { string ls; try { ls = Pt(l.Anchor) + ";" + Pt(l.Elbow) + ";" + Pt(l.End); } catch (Exception) { ls = "?"; } parts.Add("L" + ls); }
                }
                if (e is FilledRegion fr) parts.Add("g" + FillSig(fr)); // QA r6 M1: full shape, not start points
                if (e is IndependentTag tag) parts.Add("T" + tag.TagText); // QA r6 M2
                // QA r6 M2: every instance parameter value, so a label driven by a parameter changes the fingerprint.
                var ps = new List<(long, string)>();
                foreach (Parameter p in e.Parameters)
                {
                    if (p == null || !p.HasValue) continue;
                    if (p.Definition is InternalDefinition idf && idf.BuiltInParameter == BuiltInParameter.EDITED_BY) continue; // changes when anyone borrows it
                    string val = p.StorageType == StorageType.ElementId ? (p.AsElementId()?.Value.ToString() ?? "") : (p.AsString() ?? p.AsValueString() ?? "");
                    ps.Add((p.Id.Value, val));
                }
                parts.AddRange(Rerun.ParamParts(ps));
                if (e is CurveElement ce) { var ge = Edge(ce.GeometryCurve); parts.Add("k" + ge.Kind + string.Join(";", ge.Points.Select(x => N(x.X) + "," + N(x.Y) + "," + N(x.Z))) + ";" + N(ge.Radius) + ";" + ce.LineStyle?.UniqueId); }
                if (e is Dimension d) { parts.Add("d" + (d.NumberOfSegments == 0 ? d.ValueString : string.Join(";", d.Segments.Cast<DimensionSegment>().Select(x => x.ValueString)))); parts.Add("o" + d.ValueOverride); }
                if (e is Group g) parts.Add("m" + string.Join(";", g.GetMemberIds().Select(id => id.Value).OrderBy(x => x)));
                return Rerun.Fingerprint(parts);
            }
            catch (Exception) { return ""; }
        }

        /// <summary>Names of the dependent views of a view (QA r4 M1: deleting the view would delete them).</summary>
        public static List<string> Dependents(Document doc, View v) =>
            v.GetDependentViewIds().Select(id => doc.GetElement(id) as View).Select(d => d == null ? "" : d.Name + " (id " + d.Id.Value + ")").Where(n => n.Length > 0).ToList();

        public static bool IsMainPlan(View v) =>
            v is ViewPlan && !v.IsTemplate &&
            (v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.CeilingPlan || v.ViewType == ViewType.AreaPlan || v.ViewType == ViewType.EngineeringPlan);

        static P3 P(XYZ p) => new P3(p.X, p.Y, p.Z);

        public static ViewArea View(Document doc, View v)
        {
            var a = new ViewArea { Name = v.Name, Level = (v as ViewPlan)?.GenLevel?.Name ?? "" };
            try
            {
                a.CropActive = v.CropBoxActive;
                var t = v.CropBox.Transform;
                a.CropTransform = new KeyPlan.Core.Frame { Origin = P(t.Origin), BasisX = P(t.BasisX), BasisY = P(t.BasisY), BasisZ = P(t.BasisZ) };
                var mgr = v.GetCropRegionShapeManager();
                a.Split = mgr.Split;
                foreach (CurveLoop loop in mgr.GetCropShape())
                {
                    var pts = new List<P3>();
                    foreach (Curve c in loop)
                    {
                        if (c is Line) { pts.Add(P(c.GetEndPoint(0))); continue; }
                        a.HadArcs = true;
                        if (c is Arc arc)
                        {
                            // Chords within 1/64 in (Geo.Arc's rule), evaluated on Revit's own arc so its direction and plane are kept.
                            double sweep = Math.Abs(arc.GetEndParameter(1) - arc.GetEndParameter(0));
                            double step = arc.Radius > Geo.Inch64 ? 2 * Math.Acos(Math.Max(-1, 1 - Geo.Inch64 / arc.Radius)) : sweep;
                            int n = Math.Max(1, (int)Math.Ceiling(sweep / step));
                            for (int i = 0; i < n; i++) pts.Add(P(arc.Evaluate((double)i / n, true)));
                        }
                        else
                        {
                            // Splines and ellipses: Revit's own tessellation is not proven within 1/64 in, so the view is not read (Check).
                            throw new InvalidOperationException("a crop edge that is neither straight nor an arc");
                        }
                    }
                    if (pts.Count >= 3) a.CropLoops.Add(pts);
                }
            }
            catch (Exception e) { a.ReadError = e.Message; }

            try
            {
                var sbId = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.AsElementId();
                if (sbId != null && sbId != ElementId.InvalidElementId && doc.GetElement(sbId) is Element sb)
                {
                    var corners = new List<P3>();
                    var geo = sb.get_Geometry(new Options());
                    if (geo != null)
                        foreach (var g in geo)
                            if (g is Line l) { corners.Add(P(l.GetEndPoint(0))); corners.Add(P(l.GetEndPoint(1))); }
                    a.ScopeBox = sb.Name;
                    a.ScopeBoxCorners = corners.Count >= 3 ? corners : null;
                }
            }
            catch (Exception) { /* no scope box read: treated as none; the frame rule then needs the two readings to agree */ }
            return a;
        }

        public static Box Outline(Outline o) => new Box(o.MinimumPoint.X, o.MinimumPoint.Y, o.MaximumPoint.X, o.MaximumPoint.Y);

        public static bool Editable(Document doc, ElementId id)
        {
            if (!doc.IsWorkshared || id == null || id == ElementId.InvalidElementId) return true;
            try { return WorksharingUtils.GetCheckoutStatus(doc, id) != CheckoutStatus.OwnedByOtherUser; }
            catch (Exception) { return false; }
        }

        /// <summary>QA r6 M1: the full shape of a region (every edge's kind, ends, mid point, arc centre and radius).</summary>
        public static string FillSig(FilledRegion r)
        {
            try { return Rerun.ShapeSig(r.GetBoundaries().Select(loop => loop.Select(Edge))); }
            catch (Exception) { return ""; }
        }

        static Rerun.Edge Edge(Curve c)
        {
            var e = new Rerun.Edge { Kind = c is Line ? "line" : c is Arc ? "arc" : c.GetType().Name };
            e.Points.Add(P(c.GetEndPoint(0))); e.Points.Add(P(c.GetEndPoint(1)));
            if (!(c is Line)) e.Points.Add(P(c.Evaluate(0.5, true)));
            if (c is Arc a) { e.Points.Add(P(a.Center)); e.Radius = a.Radius; }
            return e;
        }

        public static string FillHash(FilledRegion r) =>
            Geo.Hash(r.GetBoundaries().Select(loop => loop.Select(c => P(c.GetEndPoint(0)))));
    }

    /// <summary>Writes our elements. Callers hold the transaction.</summary>
    internal static class Write
    {
        /// <summary>Our filled region type "Key Plan - Shown Area": made once from a non-masking type, a hatch pattern, never deleted by Remove.</summary>
        public static ElementId FillType(Document doc)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
            var found = all.FirstOrDefault(t => t.Name == Product.FillTypeName);
            if (found != null) return found.Id;
            var src = all.FirstOrDefault(t => !t.IsMasking) ?? all.First();
            var nt = (FilledRegionType)doc.GetElement(src.Duplicate(Product.FillTypeName).Id);
            var hatch = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .Where(f => { var p = f.GetFillPattern(); return p != null && !p.IsSolidFill && p.Target == FillPatternTarget.Drafting; })
                .OrderBy(f => f.Name.IndexOf("diagonal", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1).FirstOrDefault();
            try
            {
                if (hatch != null) nt.ForegroundPatternId = hatch.Id;
                nt.ForegroundPatternColor = new Color(0x40, 0x40, 0x40);
                nt.BackgroundPatternId = ElementId.InvalidElementId;
                nt.IsMasking = false;
            }
            catch (Exception) { }
            return nt.Id;
        }

        /// <summary>One filled region of the loops in the view, marked ours. Loops come from Geo.Clean (outer CCW, holes CW).</summary>
        public static FilledRegion Fill(Document doc, View view, ElementId typeId, PathsD loops, string sheetUid)
        {
            double z = (view as ViewPlan)?.GenLevel?.Elevation ?? 0;
            FilledRegion r;
            try { r = FilledRegion.Create(doc, typeId, view.Id, Loops(loops, z)); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) when (z != 0) { r = FilledRegion.Create(doc, typeId, view.Id, Loops(loops, 0)); }
            Mark.Set(r, "fill", sheetUid);
            return r;
        }

        static IList<CurveLoop> Loops(PathsD loops, double z)
        {
            var res = new List<CurveLoop>();
            foreach (var l in loops)
            {
                var cl = new CurveLoop();
                for (int i = 0; i < l.Count; i++)
                {
                    var a = l[i]; var b = l[(i + 1) % l.Count];
                    cl.Append(Line.CreateBound(new XYZ(a.x, a.y, z), new XYZ(b.x, b.y, z)));
                }
                res.Add(cl);
            }
            return res;
        }

        /// <summary>
        /// A copy of the key plan with detailing, named "&lt;key plan&gt; - &lt;sheet number&gt;", marked ours. Fills we drew in the key plan
        /// are duplicated with it: those copies (same boundary, in our new view) are deleted at once, so each copy holds only its own fill.
        /// </summary>
        public static View Copy(Document doc, View key, ViewSheet sheet, HashSet<string> ourFillHashesInKey)
        {
            var id = key.Duplicate(ViewDuplicateOption.WithDetailing);
            var copy = (View)doc.GetElement(id);
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));
            copy.Name = Names.Unique(Names.CopyName(key.Name, sheet.SheetNumber), taken);
            Mark.Set(copy, "copy", sheet.UniqueId);
            if (ourFillHashesInKey.Count > 0)
            {
                var dupes = new FilteredElementCollector(doc, copy.Id).OfClass(typeof(FilledRegion)).Cast<FilledRegion>()
                    .Where(r => r.OwnerViewId == copy.Id && Mark.Is(r, "fill") && ourFillHashesInKey.Contains(Read.FillHash(r))).Select(r => r.Id).ToList(); // only ours (QA r1 m3)
                if (dupes.Count > 0) doc.Delete(dupes);
            }
            return copy;
        }

        /// <summary>Places the copy at the reference box centre with the reference's rotation and viewport type.</summary>
        public static Viewport Place(Document doc, ViewSheet sheet, View copy, Viewport reference)
        {
            var c = reference.GetBoxCenter();
            var vp = Viewport.Create(doc, sheet.Id, copy.Id, c);
            try { if (vp.GetTypeId() != reference.GetTypeId()) vp.ChangeTypeId(reference.GetTypeId()); } catch (Exception) { }
            if (vp.Rotation != reference.Rotation) vp.Rotation = reference.Rotation;
            vp.SetBoxCenter(c);
            return vp;
        }
    }
}
