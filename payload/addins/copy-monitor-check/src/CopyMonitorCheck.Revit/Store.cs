using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using CopyMonitorCheck.Core;

namespace CopyMonitorCheck.Revit
{
    /// <summary>
    /// The run record (SPEC "Storage"): schema CopyMonitorCheck.Run on one DataStorage element, written only when "Remember this run"
    /// is checked, inside the caller's named transaction. Two users of a workshared model may each create one: we read the newest and
    /// write that one; nothing is ever deleted.
    /// </summary>
    internal static class Store
    {
        const string Field = "Run";
        const string DateField = "Date";

        static Schema GetSchema()
        {
            var guid = new Guid(Product.SchemaGuid);
            var s = Schema.Lookup(guid);
            if (s != null) return s;
            var b = new SchemaBuilder(guid);
            b.SetSchemaName(Product.SchemaName);
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Vendor);
            b.SetVendorId(Product.VendorId);
            b.SetDocumentation("Copy Monitor Check for Revit: the last remembered run (pairs, positions, tolerances).");
            b.AddSimpleField(Field, typeof(string));
            b.AddSimpleField(DateField, typeof(string));
            return b.Finish();
        }

        static List<(DataStorage El, string Text, string Date)> All(Document doc)
        {
            var list = new List<(DataStorage, string, string)>();
            var s = Schema.Lookup(new Guid(Product.SchemaGuid));
            if (s == null) return list;
            foreach (DataStorage ds in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)))
            {
                Entity e;
                try { e = ds.GetEntity(s); } catch (Exception) { continue; }
                if (e == null || !e.IsValid()) continue;
                list.Add((ds, e.Get<string>(Field) ?? "", e.Get<string>(DateField) ?? ""));
            }
            return list.OrderByDescending(x => x.Item3, StringComparer.Ordinal).ToList();
        }

        public static string Load(Document doc) { var a = All(doc); return a.Count == 0 ? "" : a[0].Text; }

        /// <summary>Inside a transaction.</summary>
        public static void Save(Document doc, RunRecord rec)
        {
            var a = All(doc);
            var ds = a.Count > 0 ? a[0].El : DataStorage.Create(doc);
            var e = new Entity(GetSchema());
            e.Set(Field, rec.Serialize());
            e.Set(DateField, rec.Date);
            ds.SetEntity(e);
        }

        /// <summary>Why we can't write now ("" = we can).</summary>
        public static string CannotSave(Document doc)
        {
            try
            {
                if (doc.IsReadOnly) return "this file is read-only";
                if (doc.IsLinked) return "this is a linked model";
                if (doc.IsModifiable) return "Revit is in the middle of another change";
                if (doc.IsWorkshared)
                {
                    var a = All(doc);
                    if (a.Count > 0)
                    {
                        var st = WorksharingUtils.GetCheckoutStatus(doc, a[0].El.Id, out string owner);
                        if (st == CheckoutStatus.OwnedByOtherUser) return "the run record is in use by " + (string.IsNullOrEmpty(owner) ? "another user" : owner);
                    }
                }
                return "";
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Key of this model: Document.CreationGUID (a record from another model is ignored).</summary>
        public static string ModelKey(Document doc) => doc.CreationGUID.ToString("N");
    }
}
