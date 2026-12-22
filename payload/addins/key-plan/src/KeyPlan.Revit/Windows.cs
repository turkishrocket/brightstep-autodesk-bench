using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KeyPlan.Core;
using Binding = System.Windows.Data.Binding;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using WpfColor = System.Windows.Media.Color;

namespace KeyPlan.Revit
{
    /// <summary>
    /// Story 1, first screen: "Key plan view: [list]  [Run]". More options (closed by default): which sheets (all checked),
    /// skip sheet numbers starting with, fill type, add key plans again where you removed them. Light theme only.
    /// </summary>
    internal sealed class StartWindow : Window
    {
        public View? Picked;
        public RunOptions Options { get; } = new RunOptions();

        public StartWindow(Document doc, List<View> candidates, View? prePicked)
        {
            Title = Product.FullName; Width = 560; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
            Background = Brushes.White; Foreground = Brushes.Black; FontSize = 12; ResizeMode = ResizeMode.NoResize;
            var placed = Candidates.Placed(doc);
            var root = new StackPanel { Margin = new Thickness(14) };
            root.Children.Add(new TextBlock { Text = "Key plan view", FontSize = 16, FontWeight = FontWeights.SemiBold });
            root.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 6),
                Text = "Pick the key plan you placed on one sheet. We put a copy at the same spot on every sheet that shows a plan, with the area that sheet shows filled in." });
            var pick = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var v in candidates)
            {
                var sheet = placed.TryGetValue(v.Id, out var vp) ? doc.GetElement(vp.SheetId) as ViewSheet : null;
                pick.Items.Add(v.Name + (sheet != null ? "   (on " + sheet.SheetNumber + ")" : ""));
            }
            pick.SelectedIndex = prePicked != null ? candidates.FindIndex(c => c.Id == prePicked.Id) : candidates.FindIndex(c => c.Name.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0);
            root.Children.Add(pick);

            // More options
            var more = new Expander { Header = "More options", IsExpanded = false, Margin = new Thickness(0, 0, 0, 8) };
            var mp = new StackPanel { Margin = new Thickness(8, 4, 0, 0) };
            mp.Children.Add(new TextBlock { Text = "Sheets (all checked)" });
            var sheetList = new StackPanel();
            var sheetBoxes = new List<(CheckBox Box, long Id)>();
            foreach (var s in Candidates.Sheets(doc))
            {
                var cb = new CheckBox { Content = s.SheetNumber + " - " + s.Name, IsChecked = true, Margin = new Thickness(0, 1, 0, 1) };
                sheetBoxes.Add((cb, s.Id.Value)); sheetList.Children.Add(cb);
            }
            mp.Children.Add(new ScrollViewer { Content = sheetList, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 6) });
            mp.Children.Add(new TextBlock { Text = "Skip sheets whose number starts with (comma separated, for example G, A0)" });
            var prefixes = new TextBox { Margin = new Thickness(0, 2, 0, 6) };
            mp.Children.Add(prefixes);
            mp.Children.Add(new TextBlock { Text = "Fill type" });
            var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().Where(t => !t.IsMasking && t.Name != Product.FillTypeName)
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var fillType = new ComboBox { Margin = new Thickness(0, 2, 0, 6) };
            fillType.Items.Add(Product.FillTypeName + " (ours, editable in Revit)");
            foreach (var t in types) fillType.Items.Add(t.Name);
            fillType.SelectedIndex = 0;
            mp.Children.Add(fillType);
            more.Content = mp;
            root.Children.Add(more);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var run = new Button { Content = "Run", Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), IsCancel = true };
            run.IsEnabled = pick.SelectedIndex >= 0;
            pick.SelectionChanged += (a, b) => run.IsEnabled = pick.SelectedIndex >= 0;
            run.Click += (a, b) =>
            {
                Picked = candidates[pick.SelectedIndex];
                var chosen = sheetBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.Id).ToList();
                Options.Sheets = chosen.Count == sheetBoxes.Count ? null : new HashSet<long>(chosen);
                Options.SkipPrefixes = prefixes.Text ?? "";
                Options.FillTypeId = fillType.SelectedIndex > 0 ? types[fillType.SelectedIndex - 1].Id : null;
                DialogResult = true;
            };
            buttons.Children.Add(run); buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;
        }
    }

    /// <summary>Runs a queued action in Revit's API context (modeless window clicks).</summary>
    internal sealed class Pending : IExternalEventHandler
    {
        public Action<UIApplication>? Do;
        public void Execute(UIApplication app)
        {
            var a = Do; Do = null;
            try { a?.Invoke(app); }
            catch (Exception e) { TaskDialog.Show(Product.Name, "That did not finish: " + e.Message); }
        }
        public string GetName() => Product.Name;
    }

    /// <summary>Story 3: the modeless result window. Counts on top, one row per sheet (Done / Check / Skipped), click opens the sheet.</summary>
    internal sealed class ResultWindow : Window
    {
        static ResultWindow? _open;
        readonly ExternalEvent _ev;
        readonly Pending _pending;

        internal sealed class RowView
        {
            public Row R { get; set; } = null!;
            public string Result => R.Status.ToString();
            public string Sheet => R.Sheet;
            public string Shown => R.Shown;
            public string Reason => R.Reason;
        }

        public static void ShowFor(UIApplication app, List<Row> rows, List<string> top)
        {
            try { _open?.Close(); } catch (Exception) { }
            var p = new Pending();
            var w = new ResultWindow(rows, top, p, ExternalEvent.Create(p));
            Gate.Own(w, app);
            _open = w;
            w.Show();
        }

        ResultWindow(List<Row> rows, List<string> top, Pending pending, ExternalEvent ev)
        {
            _pending = pending; _ev = ev;
            Title = Product.FullName; Width = 980; Height = 600; ShowInTaskbar = false;
            Background = Brushes.White; Foreground = Brushes.Black; FontSize = 12; ResizeMode = ResizeMode.CanResizeWithGrip;
            Closed += (a, b) => { try { _ev.Dispose(); } catch (Exception) { } if (_open == this) _open = null; };
            var root = new DockPanel { Margin = new Thickness(12) };
            var head = new StackPanel();
            var counts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            counts.Children.Add(Big(rows.Count(r => r.Status == Status.Done) + " Done", WpfColor.FromRgb(0x1A, 0x7F, 0x37)));
            counts.Children.Add(Big(rows.Count(r => r.Status == Status.Check) + " Check", WpfColor.FromRgb(0xA8, 0x60, 0x00)));
            counts.Children.Add(Big(rows.Count(r => r.Status == Status.Skipped) + " Skipped", WpfColor.FromRgb(0x55, 0x55, 0x55)));
            head.Children.Add(counts);
            foreach (var t in top) head.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 2) });
            head.Children.Add(new TextBlock { Text = "Click a row to open the sheet.", Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 6) });
            DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var close = new Button { Content = "Close", Padding = new Thickness(12, 3, 12, 3) };
            close.Click += (a, b) => Close();
            buttons.Children.Add(close);
            DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);

            var shown = new ObservableCollection<RowView>(rows.OrderBy(r => r.Status == Status.Check ? 0 : r.Status == Status.Done ? 1 : 2).Select(r => new RowView { R = r }));
            var grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, ItemsSource = shown, SelectionMode = DataGridSelectionMode.Single,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                Background = Brushes.White, RowBackground = Brushes.White, AlternatingRowBackground = new SolidColorBrush(WpfColor.FromRgb(0xF6, 0xF8, 0xFA)),
            };
            var wrap = new Style(typeof(TextBlock));
            wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            grid.Columns.Add(new DataGridTextColumn { Header = "Result", Binding = new Binding("Result"), Width = 70 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Sheet", Binding = new Binding("Sheet"), Width = 200, ElementStyle = wrap });
            grid.Columns.Add(new DataGridTextColumn { Header = "Shown views", Binding = new Binding("Shown"), Width = 220, ElementStyle = wrap });
            grid.Columns.Add(new DataGridTextColumn { Header = "Why", Binding = new Binding("Reason"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), ElementStyle = wrap });
            grid.SelectionChanged += (a, b) => { if (grid.SelectedItem is RowView rv) Open(rv.R.SheetId); };
            root.Children.Add(grid);
            Content = root;
        }

        static TextBlock Big(string text, WpfColor c) => new TextBlock { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c), Margin = new Thickness(0, 0, 18, 0) };

        void Open(long sheetId)
        {
            _pending.Do = app =>
            {
                var uidoc = app.ActiveUIDocument;
                if (uidoc?.Document.GetElement(new ElementId(sheetId)) is ViewSheet s) uidoc.RequestViewChange(s);
            };
            _ev.Raise();
        }
    }
}
