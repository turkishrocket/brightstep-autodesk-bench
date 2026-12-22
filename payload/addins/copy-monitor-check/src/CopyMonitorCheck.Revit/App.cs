using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Brightstep.Licensing;
using CopyMonitorCheck.Core;
using Units = CopyMonitorCheck.Core.Units;
using RevitApp = Autodesk.Revit.ApplicationServices.Application;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace CopyMonitorCheck.Revit
{
    public sealed class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                try { app.CreateRibbonTab(Product.TabName); } catch (Exception) { /* tab exists (another Brightstep add-in) */ }
                var panel = app.GetRibbonPanels(Product.TabName).FirstOrDefault(p => p.Name == Product.PanelName) ?? app.CreateRibbonPanel(Product.TabName, Product.PanelName);
                if (panel.GetItems().Any(i => i.Name == Product.RunButtonId)) return Result.Succeeded;
                var asm = Assembly.GetExecutingAssembly().Location;
                var ctx = new ContextualHelp(ContextualHelpType.Url, Web.HelpUrl());
                var run = new PushButtonData(Product.RunButtonId, "Check\nCopy/Monitor", asm, typeof(RunCommand).FullName)
                {
                    ToolTip = "Lists every copied level, grid and fixture that watches a linked model: OK, Changed or Check, how far and which way its source moved, renames and deletions, and what changed since the last run.",
                    LargeImage = Icon(32, 0), Image = Icon(16, 0),
                };
                run.SetContextualHelp(ctx);
                panel.AddItem(run);
                var help = new PushButtonData(Product.HelpButtonId, "Help", asm, typeof(AboutCommand).FullName)
                { ToolTip = "Help, version, support, privacy policy and end user license agreement.", AvailabilityClassName = typeof(AlwaysAvailable).FullName, LargeImage = Icon(32, 1), Image = Icon(16, 1) };
                help.SetContextualHelp(ctx);
                panel.AddItem(help);
            }
            catch (Exception) { /* a ribbon problem must never stop Revit from starting */ }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        /// <summary>Drawn icons (a monitored triangle; help), so the bundle needs no image files.</summary>
        static BitmapSource Icon(int size, int variant)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                double s = size;
                var ink = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0xBF));
                var green = new SolidColorBrush(Color.FromRgb(0x1A, 0x7F, 0x37));
                var pen = new Pen(ink, Math.Max(1, s / 14));
                if (variant == 1)
                {
                    dc.DrawEllipse(Brushes.White, pen, new Point(s / 2, s / 2), s * 0.4, s * 0.4);
                    dc.DrawEllipse(ink, null, new Point(s / 2, s * 0.72), s * 0.06, s * 0.06);
                    dc.DrawLine(pen, new Point(s / 2, s * 0.28), new Point(s / 2, s * 0.58));
                }
                else
                {
                    var tri = new StreamGeometry();
                    using (var g = tri.Open())
                    {
                        g.BeginFigure(new Point(s * 0.5, s * 0.12), true, true);
                        g.LineTo(new Point(s * 0.9, s * 0.82), true, false);
                        g.LineTo(new Point(s * 0.1, s * 0.82), true, false);
                    }
                    dc.DrawGeometry(Brushes.White, pen, tri);
                    if (variant == 0) dc.DrawGeometry(null, new Pen(green, Math.Max(1, s / 14)), tri.Clone() is StreamGeometry t2 ? Shift(t2, s * 0.06) : tri);
                    dc.DrawEllipse(variant == 2 ? green : ink, null, new Point(s * 0.5, s * 0.58), s * 0.09, s * 0.09);
                }
            }
            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            bmp.Freeze();
            return bmp;
        }

        static Geometry Shift(Geometry g, double d) { g.Transform = new TranslateTransform(d, d); return g; }
    }

    /// <summary>The license check every command runs first. Refused = read-only: the table still shows, nothing is remembered or exported.</summary>
    internal static class Gate
    {
        static ILicenseCheck? _license;

        static ILicenseCheck NewCheck(Func<string?> userId) => new EntitlementLicenseCheck(
            userId,
            new AutodeskEntitlementClient(),
            FileRecordStore.ForProduct(Product.AppDataFolder),
            new SystemClock(),
            new LicenseOptions { AppId = Product.MarketplaceAppId, Product = Product.AppDataFolder, TrialDays = 14, SigningSalt = Product.SigningSalt });

        public static bool Licensed(ExternalCommandData data, out string? note)
        {
            var app = data.Application.Application;
            _license ??= NewCheck(() => RevitApp.IsLoggedIn ? app.LoginUserId : null);
            LicenseResult lic;
            try { lic = _license.Check(); }
            catch (Exception) { lic = new LicenseResult(LicenseState.LicensedOffline, 0, Product.LicenseCheckFailed); }
            note = lic.State == LicenseState.Trial || lic.Message == Product.LicenseCheckFailed ? lic.Message : null;
            if (lic.MayRun) return true;
            var d = new TaskDialog(Product.Name) { MainInstruction = Product.TrialEnded(lic.Message), CommonButtons = TaskDialogCommonButtons.Close };
            d.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Buy " + Product.Name, "Opens the Autodesk Marketplace page in your browser.");
            if (d.Show() == TaskDialogResult.CommandLink1) Web.Open(Product.BuyUrl);
            note = "Read-only: your trial has ended, so nothing is remembered or exported.";
            return false;
        }

        public static Document? Project(ExternalCommandData data)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument)
            {
                TaskDialog.Show(Product.Name, "Open a project first. " + Product.Name + " works on projects, not families.");
                return null;
            }
            return doc;
        }

        public static void Own(Window w, ExternalCommandData data)
        {
            try { new System.Windows.Interop.WindowInteropHelper(w).Owner = data.Application.MainWindowHandle; } catch (Exception) { }
        }
    }

    public sealed class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication a, CategorySet c) => true;
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class AboutCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements) { Web.ShowAbout(); return Result.Succeeded; }
    }

    internal static class Web
    {
        /// <summary>Opens a page, file or folder with the user's default program (the add-in itself makes no request).</summary>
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
                var local = Path.GetFullPath(Path.Combine(dir, "..", "Help", "CopyMonitorCheck.html"));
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
