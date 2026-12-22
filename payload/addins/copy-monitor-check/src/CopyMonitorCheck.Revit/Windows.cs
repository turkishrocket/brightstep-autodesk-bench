using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CopyMonitorCheck.Core;
using Units = CopyMonitorCheck.Core.Units;
using Color = System.Windows.Media.Color;
using TextBox = System.Windows.Controls.TextBox;
using Binding = System.Windows.Data.Binding;

namespace CopyMonitorCheck.Revit
{
    internal static class Ui
    {
        public static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
        public static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x1A, 0x7F, 0x37));
        public static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xB0, 0x1E, 0x1E));
        public static readonly Brush Amber = new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x00));
        public static readonly Brush AmberBack = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xDB));
        public static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(0x1F, 0x4E, 0x99));
        public static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A));

        public static TextBlock Text(string s, double size = 12, Brush? fg = null, bool bold = false) => new TextBlock
        { Text = s, FontSize = size, Foreground = fg ?? Ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };

        public static Button Button(string s, bool primary = false) => new Button
        { Content = s, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), MinWidth = 90, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, IsDefault = primary };

        public static Border Banner(string s) => new Border
        { Background = AmberBack, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 4), Child = Text(s, 12, Amber) };
    }

    /// <summary>One row in the result grid.</summary>
    public sealed class RowView
    {
        public string Status { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Host { get; set; } = "";
        public string Link { get; set; } = "";
        public string Source { get; set; } = "";
        public string Reason { get; set; } = "";
        internal Row? Row { get; set; }
    }

    /// <summary>The result (SPEC stories 1-6): counts, one table, Details (row details, not copied, since last run, tolerances), export,
    /// show source, and the "Remember this run" checkbox (checked by default; the only model write, done after the window closes).</summary>
    internal sealed class ResultWindow : Window
    {
        public ReportInput Input { get; }
        public bool Remember => _remember.IsChecked == true;
        readonly CheckInput _check;
        readonly UIDocument _uidoc;
        readonly DataGrid _grid;
        readonly TextBlock _hero = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        readonly TextBlock _tolLine = Ui.Text("", 12, Ui.Grey);
        readonly TextBox _detail = Box(90), _notCopied = Box(140), _since = Box(140);
        readonly TextBox _tolMm = new TextBox { Width = 70 }, _tolDeg = new TextBox { Width = 70 };
        readonly TextBlock _tolError = Ui.Text("", 12, Ui.Red);
        readonly CheckBox _remember = new CheckBox { Content = "Remember this run", Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly Button _showSource;
        readonly Button _confirm;
        readonly TextBlock _firstRun = Ui.Text("", 12, Ui.Blue);
        readonly HashSet<string> _confirmed = new HashSet<string>(StringComparer.Ordinal);
        readonly bool _canRemember;

        static TextBox Box(double h) => new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), MaxHeight = h, MinHeight = 40, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        public ResultWindow(ReportInput input, CheckInput check, bool licensed, string? licNote, string cannotRemember, UIDocument uidoc)
        {
            Input = input; _check = check; _uidoc = uidoc;
            Title = Product.FullName;
            Width = 1100; Height = 680; MinWidth = 700; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
            var root = new DockPanel { Margin = new Thickness(16) };

            var top = new StackPanel();
            top.Children.Add(_hero);
            top.Children.Add(_tolLine);
            top.Children.Add(Ui.Text(Report.SinceLine(input), 12, input.Since.Count > 0 ? Ui.Amber : Ui.Grey));
            top.Children.Add(_firstRun);
            if (!string.IsNullOrEmpty(licNote)) top.Children.Add(Ui.Banner(licNote!));
            if (input.UnitNote.Length > 0) top.Children.Add(Ui.Banner(input.UnitNote));
            if (cannotRemember.Length > 0) top.Children.Add(Ui.Banner("Run not remembered (" + cannotRemember + "). The report is complete; the next run just can't compare with this one."));
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            _remember.IsChecked = cannotRemember.Length == 0;
            _remember.IsEnabled = cannotRemember.Length == 0;
            _remember.ToolTip = "Saves this run in the model (one hidden data element, one Undo step) so the next run can show what changed. Uncheck it and nothing is written.";
            DockPanel.SetDock(_remember, Dock.Left);
            bottom.Children.Add(_remember);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var export = Ui.Button("Export Excel and PDF...", true); export.IsEnabled = licensed;
            _showSource = Ui.Button("Show source"); _showSource.IsEnabled = false;
            _showSource.ToolTip = "Shows the linked model this copy watches (Revit can't select an element inside a link).";
            _canRemember = cannotRemember.Length == 0;
            _confirm = Ui.Button("Confirm first run");
            _confirm.ToolTip = "Confirms the picked First run rows (all of them when none is picked): they are remembered with this run and become OK or Changed from the next run. Check their numbers first.";
            _confirm.Click += (s, e) => OnConfirm();
            var close = Ui.Button("Close"); close.IsCancel = true;
            export.Click += (s, e) => OnExport();
            _showSource.Click += (s, e) => OnShowSource();
            close.Click += (s, e) => Close();
            buttons.Children.Add(_confirm); buttons.Children.Add(export); buttons.Children.Add(_showSource); buttons.Children.Add(close);
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            var det = new Expander { Header = "Details", Margin = new Thickness(0, 6, 0, 0) };
            var dp = new StackPanel();
            dp.Children.Add(Ui.Text("Selected row", 12, null, true)); dp.Children.Add(_detail);
            dp.Children.Add(Ui.Text("Not copied: link levels and grids with no copy here (information only, not counted)", 12, null, true)); dp.Children.Add(_notCopied);
            dp.Children.Add(Ui.Text("Since last run", 12, null, true)); dp.Children.Add(_since);
            var tolRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            tolRow.Children.Add(Ui.Text("Tolerance (mm) ")); tolRow.Children.Add(_tolMm);
            tolRow.Children.Add(Ui.Text("   Angle tolerance (\u00B0) ")); tolRow.Children.Add(_tolDeg);
            var recheck = Ui.Button("Check again"); recheck.Click += (s, e) => OnRecheck();
            tolRow.Children.Add(recheck);
            dp.Children.Add(tolRow); dp.Children.Add(_tolError);
            det.Content = new ScrollViewer { Content = dp, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            DockPanel.SetDock(det, Dock.Bottom);
            root.Children.Add(det);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended, HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Margin = new Thickness(0, 10, 0, 0), Background = Brushes.White, CanUserAddRows = false,
            };
            var statusStyle = new Style(typeof(TextBlock));
            statusStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            foreach (var (word, brush) in new[] { ("OK", Ui.Green), ("Changed", Ui.Red), ("Check", Ui.Amber), ("First run", Ui.Blue), ("First run, confirmed", Ui.Blue) })
            {
                var t = new DataTrigger { Binding = new Binding("Status"), Value = word };
                t.Setters.Add(new Setter(TextBlock.ForegroundProperty, brush));
                statusStyle.Triggers.Add(t);
            }
            var wrap = new Style(typeof(TextBlock)); wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            _grid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding("Status"), Width = 120, ElementStyle = statusStyle });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Kind", Binding = new Binding("Kind"), Width = 90 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Element here", Binding = new Binding("Host"), Width = 140 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Link", Binding = new Binding("Link"), Width = 170 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Source", Binding = new Binding("Source"), Width = 120 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "What changed", Binding = new Binding("Reason"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), ElementStyle = wrap });
            _grid.SelectionChanged += (s, e) => OnSelect();
            root.Children.Add(_grid);
            Content = root;

            _tolMm.Text = Units.Num(Units.FromFeet(input.Result.TolFt, LengthUnit.Millimeters), 3);
            _tolDeg.Text = Units.Num(input.Result.TolDeg, 4);
            Fill();
        }

        void Fill()
        {
            var r = Input.Result;
            int ok = r.Count(Status.Ok), ch = r.Count(Status.Changed), check = r.Count(Status.Check);
            _hero.Inlines.Clear();
            _hero.Inlines.Add(new System.Windows.Documents.Run(ok + " OK") { Foreground = Ui.Green });
            _hero.Inlines.Add(new System.Windows.Documents.Run("   " + ch + " Changed") { Foreground = ch > 0 ? Ui.Red : Ui.Grey });
            _hero.Inlines.Add(new System.Windows.Documents.Run("   " + check + " Check") { Foreground = check > 0 ? Ui.Amber : Ui.Grey });
            int first = r.Count(Status.FirstRun);
            if (first > 0) _hero.Inlines.Add(new System.Windows.Documents.Run("   " + first + " First run") { Foreground = Ui.Blue });
            _hero.Inlines.Add(new System.Windows.Documents.Run("   of " + r.Rows.Count + " monitored elements, " + r.LinksRead + " link" + (r.LinksRead == 1 ? "" : "s") + " read") { Foreground = Ui.Grey, FontSize = 14, FontWeight = FontWeights.Normal });
            _tolLine.Text = Report.ToleranceLine(r.TolFt, r.TolDeg, r.Unit) + ". Directions in project north, lengths in " + Units.Label(r.Unit) + ". "
                + Input.When.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ".";
            _grid.ItemsSource = r.Rows.Select(x => new RowView
            {
                Status = Report.StatusWord(x), Kind = Report.KindWord(x), Host = x.HostName, Link = x.LinkFile + (x.LinkInstance.Length > 0 ? " : " + x.LinkInstance : ""),
                Source = x.SourceName, Reason = x.Reason + (x.Note.Length > 0 ? " (" + x.Note + ")" : ""), Row = x,
            }).ToList();
            _notCopied.Text = r.NotCopied.Count == 0 ? "None." : string.Join("\n", r.NotCopied.Select(n => (n.Kind == Kind.Level ? "Level " : "Grid ") + n.Name + " in " + n.LinkFile + " has no copy here"));
            _since.Text = Input.SinceNote.Length > 0 ? Input.SinceNote : Input.Since.Count == 0 ? "No changes." : string.Join("\n", Input.Since.Select(s => s.Event + ": " + s.Text));
            _detail.Text = "";
            int unconfirmed = r.Rows.Count(x => x.Status == Status.FirstRun && !x.Confirmed);
            _firstRun.Text = first == 0 ? "" : Report.FirstRunLine(r) + " A First run row is a proposed pair, not a result: its numbers are shown unconfirmed."
                + (first > unconfirmed ? " " + (first - unconfirmed) + " confirmed." : "");
            _confirm.IsEnabled = _canRemember && unconfirmed > 0;
            _confirm.Visibility = first > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void OnConfirm()
        {
            var picked = _grid.SelectedItems.OfType<RowView>().Where(v => v.Row != null).Select(v => v.Row!.HostUid).ToList();
            Checker.Confirm(Input.Result, picked);
            foreach (var x in Input.Result.Rows) if (x.Confirmed) _confirmed.Add(x.HostUid + "\n" + x.SourceUid);
            _remember.IsChecked = true;
            Fill();
        }

        void OnSelect()
        {
            if (_grid.SelectedItems.Count != 1 || !(_grid.SelectedItem is RowView v) || v.Row == null) { _showSource.IsEnabled = false; return; }
            var x = v.Row; var u = Input.Result.Unit;
            string L(double? d) => d.HasValue ? Units.Format(d.Value, u) + " " + Units.Label(u) : "-";
            _detail.Text = Report.StatusWord(x) + ": " + x.Reason
                + (x.PairedBy != PairedBy.None ? "\nPaired " + Report.By(x.PairedBy) + " with " + x.SourceName : "")
                + (x.HasNumbers ? "\nEast " + L(x.East) + ", north " + L(x.North) + ", up " + L(x.Up) + (x.TurnDeg.HasValue ? ", turned " + Units.Deg(x.TurnDeg.Value) : "") + (x.RadiusChange.HasValue ? ", radius " + L(x.RadiusChange) : "") : "")
                + (x.Note.Length > 0 ? "\n" + x.Note : "") + (x.Details.Length > 0 ? "\n" + x.Details : "");
            _showSource.IsEnabled = x.Status != Status.Check && x.SourceUid.Length > 0 && (x.Local || x.LinkId != 0);
            Show(x.HostUid);
        }

        /// <summary>SPEC story 5: select and show the host copy.</summary>
        void Show(string uid)
        {
            try
            {
                var e = _uidoc.Document.GetElement(uid);
                if (e == null) return;
                _uidoc.Selection.SetElementIds(new List<ElementId> { e.Id });
                _uidoc.ShowElements(e.Id);
            }
            catch (Exception) { /* a view that can't show it: the selection still marks it */ }
        }

        void OnShowSource()
        {
            if (!(_grid.SelectedItem is RowView v) || v.Row == null) return;
            if (v.Row.Local) { Show(v.Row.SourceUid); return; }
            try
            {
                var id = new ElementId(v.Row.LinkId);
                if (_uidoc.Document.GetElement(id) == null) return;
                _uidoc.Selection.SetElementIds(new List<ElementId> { id });
                _uidoc.ShowElements(id);
            }
            catch (Exception) { }
        }

        void OnRecheck()
        {
            _tolError.Text = "";
            if (Units.HasDecimalComma(_tolMm.Text) || Units.HasDecimalComma(_tolDeg.Text)) { _tolError.Text = Units.DecimalCommaMessage; return; }
            if (!Units.TryParse(_tolMm.Text, out var mm) || mm <= 0 || mm > 1000) { _tolError.Text = "Tolerance must be a number of millimeters above 0 and at most 1000."; return; }
            if (!Units.TryParse(_tolDeg.Text, out var deg) || deg <= 0 || deg > 10) { _tolError.Text = "Angle tolerance must be a number of degrees above 0 and at most 10."; return; }
            _check.TolFt = Units.ToFeet(mm, LengthUnit.Millimeters); _check.TolDeg = deg;
            Input.Result = Checker.Run(_check);
            foreach (var x in Input.Result.Rows) if (x.Status == Status.FirstRun && _confirmed.Contains(x.HostUid + "\n" + x.SourceUid)) x.Confirmed = true; // keep earlier confirmations of the same pair only
            Input.Since = Since.Compare(_check.Last, Input.Result);
            Fill();
        }

        void OnExport()
        {
            var stem = Report.FileStem(Input.ProjectName, Input.When);
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = stem + ".xlsx", Filter = "Excel workbook (*.xlsx)|*.xlsx", OverwritePrompt = true, AddExtension = true, DefaultExt = ".xlsx" };
            if (dlg.ShowDialog(this) != true) return;
            var xlsx = dlg.FileName;
            var pdf = Path.ChangeExtension(xlsx, ".pdf");
            bool writePdf = true;
            if (File.Exists(pdf))
            {
                var td = new TaskDialog(Product.Name) { MainInstruction = "Replace " + Path.GetFileName(pdf) + "?", MainContent = "A PDF with this name is already in that folder.", CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No };
                writePdf = td.Show() == TaskDialogResult.Yes;
            }
            try
            {
                Xlsx.WriteFile(xlsx, Export.Sheets(Input));
                if (writePdf) Pdf.WriteFile(pdf, Input);
            }
            catch (Exception ex) { TaskDialog.Show(Product.Name, "Could not write the file (is it open in Excel or a PDF reader?).\n\n" + ex.Message); return; }
            var done = new TaskDialog(Product.Name) { MainInstruction = "Saved", MainContent = Path.GetFileName(xlsx) + (writePdf ? "\n" + Path.GetFileName(pdf) : "") + "\nin " + Path.GetDirectoryName(xlsx), CommonButtons = TaskDialogCommonButtons.Close };
            done.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Open the folder");
            if (done.Show() == TaskDialogResult.CommandLink1) Web.Open(Path.GetDirectoryName(xlsx)!);
        }
    }
}
