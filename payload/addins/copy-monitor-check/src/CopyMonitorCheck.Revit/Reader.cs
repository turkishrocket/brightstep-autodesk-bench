using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Revit
{
    /// <summary>Reads monitoring host elements, link instances and their levels, grids and fixtures into host-free Core types. Read only.</summary>
    internal static class Reader
    {
        public static Vec3 V(XYZ p) => new Vec3(p.X, p.Y, p.Z);
        public static Xform X(Transform t) => new Xform(V(t.Origin), V(t.BasisX), V(t.BasisY), V(t.BasisZ));
        public static long Id(ElementId id) => id.Value;

        public static CheckInput Read(Document doc)
        {
            var input = new CheckInput();
            var multiSegIds = MultiSegmentGridIds(doc);
            var linkCats = new Dictionary<long, HashSet<long>>(); // link instance id -> fixture categories its copies use
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                bool link, local;
                try { link = e.IsMonitoringLinkElement(); local = e.IsMonitoringLocalElement(); }
                catch (Exception) { continue; }
                if (!link && !local) continue;
                var c = new HostCopy { UniqueId = e.UniqueId, Id = Id(e.Id), Name = SafeName(e), MonitorsLink = link, MonitorsLocal = local };
                try { if (link) c.LinkIds = e.GetMonitoredLinkElementIds().Select(Id).ToList(); } catch (Exception) { }
                try { if (local) c.LocalIds = e.GetMonitoredLocalElementIds().Select(Id).ToList(); } catch (Exception) { }
                Describe(e, c);
                c.MultiSegment = e is MultiSegmentGrid || multiSegIds.Contains(c.Id);
                if (e is FamilyInstance fi) c.HostGone = HostedWithoutHost(fi);
                input.Copies.Add(c);
                if (c.Kind == Kind.Fixture)
                    foreach (var lid in c.LinkIds) { if (!linkCats.TryGetValue(lid, out var set)) linkCats[lid] = set = new HashSet<long>(); if (long.TryParse(c.Category, out var cat)) set.Add(cat); }
                if (local)
                    foreach (var lid in c.LocalIds)
                    {
                        if (input.Local.ContainsKey(lid)) continue;
                        var t = doc.GetElement(new ElementId(lid));
                        if (t == null) continue;
                        var te = new Elem { UniqueId = t.UniqueId, Id = lid, Name = SafeName(t) };
                        Describe(t, te);
                        input.Local[lid] = te;
                    }
            }
            var wanted = new HashSet<long>(input.Copies.SelectMany(c => c.LinkIds));
            foreach (RevitLinkInstance inst in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                long id = Id(inst.Id);
                if (!wanted.Contains(id)) continue;
                var type = doc.GetElement(inst.GetTypeId()) as RevitLinkType;
                var L = new LinkDoc { Id = id, UniqueId = inst.UniqueId, FileName = type?.Name ?? "", InstanceName = inst.Name ?? "", Nested = type != null && type.IsNestedLink };
                try
                {
                    L.State = type == null ? "" : type.GetLinkedFileStatus().ToString();
                    L.Total = X(inst.GetTotalTransform());
                    var ld = inst.GetLinkDocument();
                    L.Loaded = ld != null;
                    if (ld != null && !L.Nested) L.Elements = Elements(ld, linkCats.TryGetValue(id, out var cats) ? cats : new HashSet<long>());
                }
                catch (Exception ex) { L.ReadError = ex.Message; L.Elements = null; }
                input.Links[id] = L;
            }
            return input;
        }

        /// <summary>Levels and grids (all), fixtures only of the categories the host's copies use.</summary>
        static List<Elem> Elements(Document ld, HashSet<long> fixtureCats)
        {
            var list = new List<Elem>();
            var multi = MultiSegmentGridIds(ld);
            foreach (Level lv in new FilteredElementCollector(ld).OfClass(typeof(Level)))
            { var e = new Elem { UniqueId = lv.UniqueId, Id = Id(lv.Id), Name = SafeName(lv) }; Describe(lv, e); list.Add(e); }
            foreach (Grid g in new FilteredElementCollector(ld).OfClass(typeof(Grid)))
            {
                var e = new Elem { UniqueId = g.UniqueId, Id = Id(g.Id), Name = SafeName(g) };
                Describe(g, e);
                if (multi.Contains(e.Id)) e.Pose = null; // a segment of a multi-segment grid is never a match
                list.Add(e);
            }
            foreach (var cat in fixtureCats)
                foreach (FamilyInstance fi in new FilteredElementCollector(ld).OfClass(typeof(FamilyInstance)).OfCategoryId(new ElementId(cat)))
                { var e = new Elem { UniqueId = fi.UniqueId, Id = Id(fi.Id), Name = SafeName(fi) }; Describe(fi, e); list.Add(e); }
            return list;
        }

        /// <summary>Kind, category and pose. Pose null = unreadable (Check).</summary>
        static void Describe(Element e, Elem c)
        {
            try
            {
                switch (e)
                {
                    case Level lv:
                        c.Kind = Kind.Level; c.Pose = Pose.Level(lv.ProjectElevation); break;
                    case Grid g:
                        c.Kind = Kind.Grid;
                        var crv = g.Curve;
                        if (crv is Line ln) c.Pose = Pose.Line(V(ln.GetEndPoint(0)), V(ln.GetEndPoint(1)));
                        else if (crv is Arc arc) c.Pose = Pose.ArcGrid(V(arc.Center), arc.Radius, V(arc.GetEndPoint(0)), V(arc.GetEndPoint(1)));
                        else c.Pose = null;
                        break;
                    case FamilyInstance fi:
                        c.Kind = Kind.Fixture;
                        c.Category = fi.Category == null ? "" : Id(fi.Category.Id).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (NotAFixture(fi)) { c.Kind = Kind.Other; c.Pose = null; break; }
                        if (fi.Location is LocationPoint lp) c.Pose = Pose.Fixture(V(lp.Point), lp.Rotation); else c.Pose = null;
                        break;
                    default:
                        c.Kind = Kind.Other; c.Pose = null; break;
                }
            }
            catch (Exception) { c.Pose = null; }
        }

        /// <summary>Columns, framing, doors and windows are copy/monitor targets too, but v1 measures fixtures only: kind Other (Check).</summary>
        static bool NotAFixture(FamilyInstance fi)
        {
            var cat = fi.Category == null ? 0 : Id(fi.Category.Id);
            return cat == (long)BuiltInCategory.OST_StructuralColumns || cat == (long)BuiltInCategory.OST_Columns || cat == (long)BuiltInCategory.OST_StructuralFraming
                || cat == (long)BuiltInCategory.OST_Doors || cat == (long)BuiltInCategory.OST_Windows || cat == 0;
        }

        static bool HostedWithoutHost(FamilyInstance fi)
        {
            try { return fi.Symbol?.Family?.FamilyPlacementType == FamilyPlacementType.OneLevelBasedHosted && fi.Host == null; }
            catch (Exception) { return false; }
        }

        static HashSet<long> MultiSegmentGridIds(Document doc)
        {
            var set = new HashSet<long>();
            try
            {
                foreach (MultiSegmentGrid m in new FilteredElementCollector(doc).OfClass(typeof(MultiSegmentGrid)))
                    foreach (var id in m.GetGridIds()) set.Add(Id(id));
            }
            catch (Exception) { }
            return set;
        }

        static string SafeName(Element e) { try { return e.Name ?? ""; } catch (Exception) { return ""; } }

        /// <summary>The model's display length unit. A US survey feet model shows US survey feet (exact 1200/3937 m).</summary>
        public static (LengthUnit Unit, string Note) ModelUnit(Document doc)
        {
            ForgeTypeId id;
            try { id = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId(); }
            catch (Exception) { return (LengthUnit.Feet, ""); }
            if (id == UnitTypeId.Meters || id == UnitTypeId.Centimeters || id == UnitTypeId.Decimeters || id == UnitTypeId.MetersCentimeters) return (LengthUnit.Meters, "");
            if (id == UnitTypeId.Millimeters) return (LengthUnit.Millimeters, "");
            if (id == UnitTypeId.UsSurveyFeet) return (LengthUnit.UsSurveyFeet, Report.SurveyFeetNote);
            return (LengthUnit.Feet, "");
        }
    }
}
