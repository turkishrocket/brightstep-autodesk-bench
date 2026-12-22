using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KeyPlan.Core;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Brightstep.Licensing;
using RevitApp = Autodesk.Revit.ApplicationServices.Application;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace KeyPlan.Revit
{
    public sealed class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                try { app.CreateRibbonTab(Product.TabName); } catch (Exception) { /* tab exists */ }
                var panel = app.GetRibbonPanels(Product.TabName).FirstOrDefault(p => p.Name == Product.PanelName) ?? app.CreateRibbonPanel(Product.TabName, Product.PanelName);
                if (panel.GetItems().Any(i => i.Name == Product.RunButtonId)) return Result.Succeeded;
                var asm = Assembly.GetExecutingAssembly().Location;
                var ctx = new ContextualHelp(ContextualHelpType.Url, Web.HelpUrl());
                PushButtonData B(string id, string text, Type cmd, string tip, int icon)
                {
                    var b = new PushButtonData(id, text, asm, cmd.FullName) { ToolTip = tip, LargeImage = Icon(32, icon), Image = Icon(16, icon) };
                    b.SetContextualHelp(ctx);
                    return b;
                }
                panel.AddItem(B(Product.RunButtonId, "Key\nPlans", typeof(RunCommand),
                    "Puts a copy of your key plan on every sheet that shows a plan, at the same spot as the one you placed, with the area that sheet shows filled in. Rerun to update. One Undo removes a run.", 0));
                panel.AddItem(B(Product.RemoveButtonId, "Remove\nKey Plans", typeof(RemoveCommand),
                    "Lists and selects the key plan copies this add-in made (all sheets, or the sheet you have open). It never deletes anything: press Delete yourself if you want them gone.", 1));
                var help = new PushButtonData(Product.HelpButtonId, "Help", asm, typeof(AboutCommand).FullName)
                { ToolTip = "Help, version, support, privacy policy and end user license agreement.", AvailabilityClassName = typeof(AlwaysAvailable).FullName, LargeImage = Icon(32, 3), Image = Icon(16, 3) };
                panel.AddItem(help);
            }
            catch (Exception) { /* a ribbon problem must never stop Revit from starting */ }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        /// <summary>Drawn icons (a plan outline with one part filled), so the bundle needs no image files.</summary>
        static BitmapSource Icon(int size, int variant)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                double s = size;
                var ink = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0xBF));
                var green = new SolidColorBrush(Color.FromRgb(0x1A, 0x7F, 0x37));
                var red = new SolidColorBrush(Color.FromRgb(0xC0, 0x20, 0x20));
                var pen = new Pen(ink, Math.Max(1, s / 16));
                dc.DrawRectangle(Brushes.White, pen, new Rect(s * 0.12, s * 0.2, s * 0.76, s * 0.6));
                dc.DrawRectangle(variant == 1 ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9F, 0xB8, 0xE0)), pen, new Rect(s * 0.5, s * 0.2, s * 0.38, s * 0.6));
                if (variant == 1) dc.DrawLine(new Pen(red, Math.Max(1.5, s / 10)), new Point(s * 0.55, s * 0.3), new Point(s * 0.85, s * 0.7));
                if (variant == 3) dc.DrawEllipse(null, new Pen(green, Math.Max(1.5, s / 10)), new Point(s * 0.3, s * 0.5), s * 0.12, s * 0.12);
            }
            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            bmp.Freeze();
            return bmp;
        }
    }

    /// <summary>The license check every command runs first, and the shared checks on the document.</summary>
    internal static class Gate
    {
        static ILicenseCheck? _license;

        static ILicenseCheck NewCheck(Func<string?> userId) => new EntitlementLicenseCheck(
            userId,
            new AutodeskEntitlementClient(),
            FileRecordStore.ForProduct(Product.AppDataFolder),
            new SystemClock(),
            new LicenseOptions { AppId = Product.MarketplaceAppId, Product = Product.AppDataFolder, TrialDays = 14, SigningSalt = Product.SigningSalt });

        /// <summary>Licence state; when refused, shows the buy dialog and returns false (the caller then runs read-only).</summary>
        public static bool Licensed(ExternalCommandData data, out string? note)
        {
            var app = data.Application.Application;
            _license ??= NewCheck(() => RevitApp.IsLoggedIn ? app.LoginUserId : null);
            LicenseResult lic;
            try { lic = _license.Check(); }
            catch (Exception) { lic = new LicenseResult(LicenseState.LicensedOffline, 0, Product.LicenseCheckFailed); }
            note = lic.State == LicenseState.Trial || lic.Message == Product.LicenseCheckFailed ? lic.Message : null;
            if (lic.MayRun) return true;
            var d = new TaskDialog(Product.Name) { MainInstruction = Product.TrialEnded(lic.Message), MainContent = "You can still see what each sheet would get, but nothing is placed or drawn.", CommonButtons = TaskDialogCommonButtons.Close };
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Buy " + Product.Name, "Opens the Autodesk Marketplace page in your browser.");
            if (d.Show() == TaskDialogResult.CommandLink1) Web.Open(Product.BuyUrl);
            note = "Read-only: your trial has ended, so nothing was placed or drawn.";
            return false;
        }

        public static Document? Project(ExternalCommandData data)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument)
            {
                TaskDialog.Show(Product.Name, "Open a project first. Key Plan works on projects, not families.");
                return null;
            }
            return doc;
        }

        public static void Own(Window w, UIApplication app)
        {
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = app.MainWindowHandle; } catch (Exception) { }
        }
    }

    /// <summary>
    /// Key Plans (stories 1-4): pick the key plan view, Run. Every write sits in one Transaction inside one TransactionGroup,
    /// assimilated: one Undo removes the run. A refused licence runs read-only (rows shown, nothing written).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class RunCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = Gate.Project(data);
            if (doc == null) return Result.Cancelled;
            var candidates = Candidates.List(doc);
            if (candidates.Count == 0)
            {
                TaskDialog.Show(Product.Name, "Place your key plan view on one sheet first, where you want it on every sheet. Then run Key Plans again.");
                return Result.Cancelled;
            }
            var w = new StartWindow(doc, candidates, PrePick(data.Application.ActiveUIDocument, candidates));
            Gate.Own(w, data.Application);
            if (w.ShowDialog() != true || w.Picked == null) return Result.Cancelled;
            var key = w.Picked;
            if (!key.CropBoxActive)
            {
                TaskDialog.Show(Product.Name, "Turn on the crop of " + key.Name + " first, so we know the area the key plan shows. Then run Key Plans again.");
                return Result.Cancelled;
            }
            bool licensed = Gate.Licensed(data, out var note);
            int year = YearOf(data.Application.Application.VersionNumber);
            try
            {
                var notes = new List<string>();
                List<Row> rows;
                using (var tg = new TransactionGroup(doc, Product.RunTransactionName))
                {
                    tg.Start();
                    using (var t = new Transaction(doc, Product.RunTransactionName))
                    {
                        t.Start();
                        rows = Runner.Run(doc, key, w.Options, licensed, year, notes);
                        if (!licensed) t.RollBack();
                        else if (t.Commit() != TransactionStatus.Committed)
                        {
                            // Revit refused the run (a failure dialog was cancelled): nothing was changed, so no row may say Done.
                            licensed = false;
                            notes.Add("Revit rolled this run back, so nothing was changed. The rows show what each sheet would get.");
                            foreach (var r in rows.Where(r => r.Status == KeyPlan.Core.Status.Done)) r.Status = KeyPlan.Core.Status.Check;
                        }
                    }
                    if (licensed) tg.Assimilate(); else tg.RollBack();
                }
                if (!string.IsNullOrWhiteSpace(note)) notes.Insert(0, note!);
                if (licensed) notes.Add("One Undo removes this run.");
                // QA r7 M1: fills whose shown area changed are selected for the user to delete; we never delete them.
                var toSelect = rows.SelectMany(r => r.Select).Where(id => doc.GetElement(id) != null).Distinct().ToList();
                if (toSelect.Count > 0) { data.Application.ActiveUIDocument.Selection.SetElementIds(toSelect); notes.Add("We selected " + toSelect.Count + " old fill(s) whose shown area changed. Press Delete to remove them, then Run."); }
                ResultWindow.ShowFor(data.Application, rows, notes);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                TaskDialog.Show(Product.Name, "It did not finish: " + e.Message + "\nNothing in the model was changed. Please write to " + Product.SupportEmail + ".");
            }
            return Result.Succeeded;
        }

        static int YearOf(string v) => int.TryParse(v, out var y) ? y : 0;

        /// <summary>Story 1: the active view is a sheet with exactly one small plan viewport selected: that view is pre-picked.</summary>
        static View? PrePick(UIDocument? uidoc, List<View> candidates)
        {
            try
            {
                if (uidoc?.ActiveView is ViewSheet)
                {
                    var sel = uidoc.Selection.GetElementIds().Select(id => uidoc.Document.GetElement(id)).OfType<Viewport>().ToList();
                    if (sel.Count == 1) return candidates.FirstOrDefault(c => c.Id == sel[0].ViewId);
                }
            }
            catch (Exception) { }
            return null;
        }
    }

    /// <summary>Remove Key Plans (story 5, QA r6 stop rule): LIST-ONLY. Lists our copies (sheet, view name, id) and selects them so
    /// the user can delete them. Never deletes and never changes the model (read-only command, no transaction).</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class RemoveCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = Gate.Project(data);
            if (doc == null) return Result.Cancelled;
            var sheet = doc.ActiveView as ViewSheet;
            var d = new TaskDialog(Product.Name) { MainInstruction = "Remove key plans", MainContent = "We list the key plan copies this add-in made and select them. " + Remover.NoDeleteLine, CommonButtons = TaskDialogCommonButtons.Cancel };
            if (sheet != null) d.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "On this sheet (" + sheet.SheetNumber + ")");
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "On all sheets");
            var pick = d.Show();
            if (pick != TaskDialogResult.CommandLink1 && pick != TaskDialogResult.CommandLink2) return Result.Cancelled;
            try
            {
                var listed = Runner.ListOurs(doc, pick == TaskDialogResult.CommandLink1 ? sheet : null);
                var ids = listed.Select(l => doc.GetElement(l.Uid)?.Id).Where(id => id != null).Cast<ElementId>().ToList();
                if (ids.Count > 0) data.Application.ActiveUIDocument.Selection.SetElementIds(ids);
                TaskDialog.Show(Product.Name, Remover.Message(listed));
            }
            catch (Exception e) { TaskDialog.Show(Product.Name, "Nothing was selected: " + e.Message); }
            return Result.Succeeded;
        }
    }

    public sealed class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication app, CategorySet selected) => true;
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class AboutCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) { Web.ShowAbout(); return Result.Succeeded; }
    }

    internal static class Web
    {
        /// <summary>Opens a page or file with the user's default program (the add-in itself makes no request).</summary>
        public static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception) { TaskDialog.Show(Product.Name, "Could not open it. The address is:\n" + url); }
        }

        public static string HelpUrl()
        {
            try
            {
                var dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
                var local = Path.GetFullPath(Path.Combine(dir, "..", "Help", "KeyPlan.html"));
                if (File.Exists(local)) return local;
            }
            catch (Exception) { }
            return Product.SupportUrl;
        }

        public static void ShowAbout()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            var d = new TaskDialog(Product.Name) { MainInstruction = Product.FullName, MainContent = Product.AboutText(v == null ? "" : v.Major + "." + v.Minor + "." + v.Build), CommonButtons = TaskDialogCommonButtons.Close };
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Help");
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Support", Product.SupportUrl);
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Privacy policy", Product.PrivacyUrl);
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "End user license agreement", Product.EulaUrl);
            switch (d.Show())
            {
                case TaskDialogResult.CommandLink1: Open(HelpUrl()); break;
                case TaskDialogResult.CommandLink2: Open(Product.SupportUrl); break;
                case TaskDialogResult.CommandLink3: Open(Product.PrivacyUrl); break;
                case TaskDialogResult.CommandLink4: Open(Product.EulaUrl); break;
            }
        }
    }
}
