using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Windows;
using DeedPlotter.Core;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DeedPlotter.AutoCAD
{
    /// <summary>What the Plot button hands to DEEDPLOTDRAW.</summary>
    internal sealed class DeedState
    {
        public List<Call> Calls = new List<Call>();
        public Settings Settings = new Settings();
        public string Name = "", SourceText = "";
        public double? DeedAreaSqFt;
        public ObjectId EditingId = ObjectId.Null;
        public double PobX, PobY;
    }

    /// <summary>One grid row: strings, so the grid edits them directly. Status and Check are read-only.</summary>
    public sealed class CallRow : INotifyPropertyChanged
    {
        internal Call Call;
        internal Settings S;
        public event PropertyChangedEventHandler PropertyChanged;
        public int No { get; set; }
        public string Type { get => Call.Tie ? "Tie" : Call.Kind == CallKind.Curve ? "Curve" : "Line"; set => Set(Edit.Column.Type, value); }
        public string Bearing { get => Call.Azimuth == null ? "" : Angles.FormatBearing(Call.Azimuth.Value); set => Set(Edit.Column.Bearing, value); }
        public string Distance { get => N(Call.Distance); set => Set(Edit.Column.Distance, value); }
        public string Unit { get => Units.Short(Call.Unit, S); set => Set(Edit.Column.Unit, value); }
        public string Radius { get => N(Call.Radius); set => Set(Edit.Column.Radius, value); }
        public string Arc { get => N(Call.Arc); set => Set(Edit.Column.Arc, value); }
        public string Delta { get => Call.DeltaDeg == null ? "" : Angles.FormatDms(Call.DeltaDeg.Value); set => Set(Edit.Column.Delta, value); }
        public string Chord { get => N(Call.Chord); set => Set(Edit.Column.Chord, value); }
        public string Direction { get => Call.Right == null ? "" : Call.Right.Value ? "Right" : "Left"; set => Set(Edit.Column.Direction, value); }
        public string Status => Call.Status;
        public string Check => Call.CheckText;
        public string Words => Call.EndWords;
        internal Action Changed;
        void Set(Edit.Column col, string v) { Edit.Apply(Call, col, v, S); Changed?.Invoke(); }
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        static string N(double? v) => v == null ? "" : v.Value.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The DEEDPLOT palette (SPEC Stories 1-5). Light colors only.</summary>
    internal static class DeedPalette
    {
        static PaletteSet _ps; static DeedView _view;
        static Autodesk.AutoCAD.DatabaseServices.Polyline _preview;

        public static DeedState Current => _view?.State();

        public static void Show(Document doc, DeedRecord rec, ObjectId editing)
        {
            if (_ps == null)
            {
                _ps = new PaletteSet("Deed Plotter", new Guid("c2a7e9f4-1b38-4d65-8e0a-95f3d71b2c64")) { MinimumSize = new System.Drawing.Size(520, 560) };
                _view = new DeedView();
                _ps.AddVisual("Deed", _view);
                _ps.StateChanged += (s, e) => { if (e.NewState == StateEventIndex.Hide) ClearPreview(); };
                AcApp.DocumentManager.DocumentToBeDeactivated += (s, e) => ClearPreview();
            }
            _ps.Visible = true;
            _view.Load(doc, rec, editing);
        }

        public static void Plotted(ObjectId id, Point3d pob) => _view?.Plotted(id, pob);

        /// <summary>The live preview of the current calls (TransientManager), from the point of beginning used last.</summary>
        public static void Preview(PlotResult p, Point3d origin, double k)
        {
            ClearPreview();
            if (p == null || p.SegmentCall.Count == 0) return;
            try
            {
                _preview = Dwg.MakePolyline(p, origin, k);
                _preview.ColorIndex = 4;
                TransientManager.CurrentTransientManager.AddTransient(_preview, TransientDrawingMode.DirectShortTerm, 128, new IntegerCollection());
            }
            catch (System.Exception) { _preview = null; }
        }

        public static void ClearPreview()
        {
            if (_preview == null) return;
            try { TransientManager.CurrentTransientManager.EraseTransient(_preview, new IntegerCollection()); } catch (System.Exception) { }
            _preview.Dispose(); _preview = null;
        }
    }

    internal sealed class DeedView : UserControl
    {
        readonly ObservableCollection<CallRow> _rows = new ObservableCollection<CallRow>();
        readonly TextBox _text, _name, _rotation; readonly DataGrid _grid; readonly TextBlock _status, _leftOutText;
        readonly Expander _leftOut; readonly ComboBox _vara, _foot; readonly CheckBox _numbers;
        Settings _s = new Settings();
        double? _deedArea; ObjectId _editing = ObjectId.Null; Point3d? _pob; Document _doc;
        static readonly Brush Amber = new SolidColorBrush(Color.FromRgb(0x8a, 0x4b, 0x00));

        public DeedView()
        {
            Background = Brushes.White;
            var root = new DockPanel { Margin = new Thickness(6), LastChildFill = true };

            var top = new StackPanel();
            var nameRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            nameRow.Children.Add(new TextBlock { Text = "Deed name (optional): ", VerticalAlignment = VerticalAlignment.Center });
            _name = new TextBox { ToolTip = "Used in the layer name of the second and later deeds (V-DEED-2 SMITH) and the closure table title" };
            nameRow.Children.Add(_name);
            top.Children.Add(nameRow);
            var srcButtons = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            srcButtons.Children.Add(Btn("Read calls", ReadCalls, "Split the text into calls"));
            srcButtons.Children.Add(Btn("Open PDF or image...", OpenFile, "Read a typed or printed deed on this PC (Windows OCR). Handwriting isn't read."));
            top.Children.Add(srcButtons);
            _text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 130,
                IsInactiveSelectionHighlightEnabled = true, ToolTip = "Paste the legal description here (from a typed PDF, an e-mail or a title report), then click Read calls" };
            top.Children.Add(_text);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            var bottom = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            _leftOut = new Expander { Header = "Left out (0)", Margin = new Thickness(0, 0, 0, 4) };
            _leftOutText = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Amber };
            _leftOut.Content = new ScrollViewer { Content = _leftOutText, MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            bottom.Children.Add(_leftOut);
            var rowButtons = new WrapPanel();
            rowButtons.Children.Add(Small("Add row", () => Insert(new Call { Kind = CallKind.Line, Unit = DistUnit.Feet })));
            rowButtons.Children.Add(Small("Delete row", () => { if (_grid.SelectedItem is CallRow r) { _rows.Remove(r); Renumber(); } }));
            rowButtons.Children.Add(Small("Move up", () => Move(-1)));
            rowButtons.Children.Add(Small("Move down", () => Move(1)));
            bottom.Children.Add(rowButtons);

            var details = new Expander { Header = "Details", Margin = new Thickness(0, 4, 0, 0) };
            var dp = new StackPanel();
            var rotRow = new DockPanel();
            rotRow.Children.Add(new TextBlock { Text = "Basis of bearing rotation (degrees, + = clockwise): ", VerticalAlignment = VerticalAlignment.Center });
            _rotation = new TextBox { Text = "0", Width = 90 };
            _rotation.LostFocus += (s, e) => { var v = ParseRotation(_rotation.Text); if (v == null) { _rotation.Text = "0"; v = 0; } _s.RotationDeg = v.Value; Changed(); };
            rotRow.Children.Add(_rotation);
            dp.Children.Add(rotRow);
            _vara = new ComboBox { ItemsSource = new[] { "Vara: Texas (33 1/3 in)", "Vara: California (33 in)" }, SelectedIndex = 0, Margin = new Thickness(0, 4, 0, 0) };
            _vara.SelectionChanged += (s, e) => { _s.Vara = _vara.SelectedIndex == 1 ? VaraKind.California : VaraKind.Texas; Changed(); };
            dp.Children.Add(_vara);
            _foot = new ComboBox { ItemsSource = new[] { "Meters to feet: international foot (0.3048 m)", "Meters to feet: US survey foot (1200/3937 m)" }, SelectedIndex = 0, Margin = new Thickness(0, 4, 0, 0) };
            _foot.SelectionChanged += (s, e) => { _s.Foot = _foot.SelectedIndex == 1 ? FootKind.UsSurvey : FootKind.International; Changed(); };
            dp.Children.Add(_foot);
            _numbers = new CheckBox { Content = "Number the calls on the labels", Margin = new Thickness(0, 4, 0, 0) };
            _numbers.Checked += (s, e) => _s.CallNumbers = true; _numbers.Unchecked += (s, e) => _s.CallNumbers = false;
            dp.Children.Add(_numbers);
            dp.Children.Add(Small("Save CSV...", SaveCsv));
            dp.Children.Add(Small("About", () => AcApp.ShowAlertDialog(Product.AboutText(typeof(DeedView).Assembly.GetName().Version.ToString(3)))));
            details.Content = dp;
            bottom.Children.Add(details);

            _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
            bottom.Children.Add(_status);
            var plot = new Button { Content = "Plot", FontWeight = FontWeights.Bold, Padding = new Thickness(18, 5, 18, 5), HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Click the point of beginning: the tract, labels and closure table are drawn (one Undo step)" };
            plot.Click += (s, e) => RunPlot();
            bottom.Children.Add(plot);
            bottom.Children.Add(new TextBlock { Text = Product.NotASurvey, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

            _grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = _rows, CanUserAddRows = false, CanUserSortColumns = false, SelectionMode = DataGridSelectionMode.Single,
                HeadersVisibility = DataGridHeadersVisibility.Column, Background = Brushes.White, RowBackground = Brushes.White, MinHeight = 120,
                AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(0xf5, 0xf7, 0xfa)) };
            _grid.Columns.Add(new DataGridTextColumn { Header = "#", Binding = new Binding("No"), IsReadOnly = true });
            _grid.Columns.Add(new DataGridComboBoxColumn { Header = "Type", ItemsSource = new[] { "Line", "Curve", "Tie" }, SelectedItemBinding = new Binding("Type") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
            _grid.Columns.Add(Col("Bearing", "Bearing", "Line: the bearing. Curve: the chord bearing (empty = tangent to the course before, marked Check)"));
            _grid.Columns.Add(Col("Distance", "Distance", null));
            _grid.Columns.Add(Col("Unit", "Unit", "feet, chains, links, rods, varas or meters"));
            _grid.Columns.Add(Col("Radius", "Radius", null));
            _grid.Columns.Add(Col("Arc", "Arc", null));
            _grid.Columns.Add(Col("Delta", "Delta", null));
            _grid.Columns.Add(Col("Chord", "Chord", null));
            _grid.Columns.Add(new DataGridComboBoxColumn { Header = "Left/Right", ItemsSource = new[] { "", "Left", "Right" }, SelectedItemBinding = new Binding("Direction") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } });
            var st = new DataGridTextColumn { Header = "Status", Binding = new Binding("Status"), IsReadOnly = true };
            var stStyle = new Style(typeof(TextBlock));
            var trig = new DataTrigger { Binding = new Binding("Status"), Value = "Check" };
            trig.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xc0, 0x1c, 0x1c))));
            trig.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            stStyle.Triggers.Add(trig);
            st.ElementStyle = stStyle;
            _grid.Columns.Add(st);
            _grid.Columns.Add(new DataGridTextColumn { Header = "Check", Binding = new Binding("Check"), IsReadOnly = true });
            _grid.Columns.Add(new DataGridTextColumn { Header = "Words", Binding = new Binding("Words"), IsReadOnly = true });
            _grid.SelectionChanged += (s, e) => Highlight();
            root.Children.Add(_grid);
            Content = root;
        }

        static DataGridTextColumn Col(string header, string path, string tip)
        {
            var c = new DataGridTextColumn { Header = header, Binding = new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus } };
            if (tip != null) c.HeaderStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) { Setters = { new Setter(ToolTipProperty, tip) } };
            return c;
        }
        static Button Btn(string text, Action a, string tip) { var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3) }; b.Click += (s, e) => a(); return b; }
        static Button Small(string text, Action a) { var b = new Button { Content = text, Margin = new Thickness(0, 4, 6, 0), Padding = new Thickness(8, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Left }; b.Click += (s, e) => a(); return b; }

        static double? ParseRotation(string t)
        {
            t = (t ?? "").Trim(); if (t.Length == 0) return 0;
            bool neg = t.StartsWith("-"); if (neg || t.StartsWith("+")) t = t.Substring(1);
            var v = Angles.ParseAngleCell(t);
            return v == null ? (double?)null : neg ? -v.Value : v.Value;
        }

        public void Load(Document doc, DeedRecord rec, ObjectId editing)
        {
            _doc = doc; _editing = editing; _pob = null;
            if (rec == null) { Refresh(); return; }
            _s = rec.Settings.Clone();
            _name.Text = rec.Name; _text.Text = rec.SourceText; _deedArea = rec.DeedAreaSqFt;
            _rotation.Text = _s.RotationDeg.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _vara.SelectedIndex = _s.Vara == VaraKind.California ? 1 : 0; _foot.SelectedIndex = _s.Foot == FootKind.UsSurvey ? 1 : 0; _numbers.IsChecked = _s.CallNumbers;
            _pob = new Point3d(rec.PobX, rec.PobY, 0);
            Fill(rec.Calls, new List<string>());
            _status.Text = "Editing a plotted deed: Plot redraws it in place (one Undo step).\n" + _status.Text;
        }

        public DeedState State()
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            return new DeedState { Calls = _rows.Select(r => r.Call.Clone()).ToList(), Settings = _s.Clone(), Name = _name.Text ?? "", SourceText = _text.Text ?? "",
                DeedAreaSqFt = _deedArea, EditingId = _editing, PobX = _pob?.X ?? 0, PobY = _pob?.Y ?? 0 };
        }

        public void Plotted(ObjectId id, Point3d pob) { _editing = id; _pob = pob; _status.Text = "Plotted. Edit the table and click Plot to redraw it in place (one Undo step)."; }

        void ReadCalls()
        {
            if (_rows.Count > 0 && MessageBox.Show("Replace the call table with the calls read from the text? Your edits in the table are lost.", "Deed Plotter",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            var r = Parser.Parse(_text.Text ?? "", _s);
            _deedArea = r.DeedAreaSqFt;
            if (r.Calls.Count == 0) { _rows.Clear(); _leftOutText.Text = string.Join("\n", r.LeftOut); _status.Text = "No calls found. A call looks like \"thence N 45°30'15\" E, 123.45 feet\". Check the text, or add rows by hand."; return; }
            Fill(r.Calls, r.LeftOut);
        }

        void Fill(List<Call> calls, List<string> leftOut)
        {
            _rows.Clear();
            foreach (var c in calls) Insert(c, false);
            _leftOut.Header = "Left out (" + leftOut.Count + ")";
            _leftOutText.Text = string.Join("\n\n", leftOut);
            _leftOut.IsExpanded = leftOut.Count > 0;
            Renumber();
        }

        void Insert(Call c, bool refresh = true)
        {
            var row = new CallRow { Call = c, S = _s };
            row.Changed = () => Dispatcher.BeginInvoke(new Action(Changed), System.Windows.Threading.DispatcherPriority.Background);
            int at = refresh && _grid.SelectedIndex >= 0 ? _grid.SelectedIndex + 1 : _rows.Count;
            _rows.Insert(at, row);
            if (refresh) Renumber();
        }

        void Move(int d)
        {
            int i = _grid.SelectedIndex; int j = i + d;
            if (i < 0 || j < 0 || j >= _rows.Count) return;
            _rows.Move(i, j); _grid.SelectedIndex = j; Renumber();
        }

        void Renumber() { for (int i = 0; i < _rows.Count; i++) _rows[i].No = i + 1; Changed(); }

        /// <summary>After any edit: recheck every row, refresh the grid, the status line and the preview.</summary>
        void Changed()
        {
            foreach (var r in _rows) r.S = _s;
            var calls = _rows.Select(r => r.Call).ToList();
            var p = Plotter.Plot(calls, _s);
            foreach (var r in _rows) r.Refresh();
            Refresh(p);
        }

        void Refresh(PlotResult p = null)
        {
            if (p == null) p = Plotter.Plot(_rows.Select(r => r.Call).ToList(), _s);
            int checks = _rows.Count(r => !r.Call.IsOk);
            if (_rows.Count == 0) { _status.Text = "Paste the legal description above and click Read calls."; DeedPalette.ClearPreview(); return; }
            var parse = new ParseResult { Calls = _rows.Select(r => r.Call).ToList(), DeedAreaSqFt = _deedArea };
            var rows = Report.Rows(p, parse);
            _status.Text = _rows.Count + " calls" + (checks > 0 ? ", " + checks + " need checking (red rows)" : ", all OK") + ".  " +
                string.Join("   ", rows.Where(x => x.label == "Misclosure" || x.label == "Precision" || x.label == "Computed area" || x.label == "Difference").Select(x => x.label + ": " + x.value));
            _status.Foreground = checks > 0 ? Amber : Brushes.Black;
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var k = Dwg.DrawingUnitsPerFoot(doc.Database, _s, out _);
            if (k == null) return;
            var origin = _pob ?? (Point3d)AcApp.GetSystemVariable("VIEWCTR");
            DeedPalette.Preview(p, origin, k.Value);
        }

        void Highlight()
        {
            if (!(_grid.SelectedItem is CallRow r)) return;
            var t = _text.Text ?? "";
            if (r.Call.SourceLength > 0 && r.Call.SourceIndex + r.Call.SourceLength <= t.Length)
            {
                _text.Select(r.Call.SourceIndex, r.Call.SourceLength);
                var line = _text.GetLineIndexFromCharacterIndex(r.Call.SourceIndex);
                if (line >= 0) _text.ScrollToLine(line);
            }
        }

        void RunPlot()
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            _grid.CommitEdit(DataGridEditingUnit.Row, true);
            if (_rows.Count == 0) { _status.Text = "No calls yet: paste the text and click Read calls."; return; }
            doc.SendStringToExecute("\x03\x03" + "DEEDPLOTDRAW ", true, false, false);
        }

        void SaveCsv()
        {
            if (_rows.Count == 0) return;
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = (string.IsNullOrWhiteSpace(_name.Text) ? "deed" : _name.Text.Trim()) + " calls.csv", Title = "Save call table and closure" };
            if (dlg.ShowDialog() != true) return;
            var calls = _rows.Select(r => r.Call.Clone()).ToList();
            var p = Plotter.Plot(calls, _s);
            try { File.WriteAllText(dlg.FileName, Report.Csv(calls, p, new ParseResult { Calls = calls, DeedAreaSqFt = _deedArea }, _s), new System.Text.UTF8Encoding(true)); _status.Text = "Saved " + dlg.FileName; }
            catch (IOException ex) { _status.Text = "Could not save: " + ex.Message; }
        }

        async void OpenFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Deed (*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp)|*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp", Title = "Open a typed or printed deed" };
            if (dlg.ShowDialog() != true) return;
            IOcrReader ocr;
            try
            {
                var dir = Path.GetDirectoryName(typeof(DeedView).Assembly.Location);
                var asm = Assembly.LoadFrom(Path.Combine(dir, "Brightstep.DeedPlotter.Ocr.dll"));
                ocr = (IOcrReader)Activator.CreateInstance(asm.GetType("DeedPlotter.Ocr.WindowsOcrReader", true));
            }
            catch (System.Exception) { _status.Text = Product.OcrUnavailable; return; }
            _status.Text = "Reading " + Path.GetFileName(dlg.FileName) + " on this PC...";
            try
            {
                var file = dlg.FileName;
                var text = await Task.Run(() => ocr.ReadFile(file));
                if (string.IsNullOrWhiteSpace(text)) { _status.Text = "No text was found in " + Path.GetFileName(file) + ". Handwritten deeds aren't read: type or paste the text instead."; return; }
                _text.Text = text;
                _status.Text = "Read from " + Path.GetFileName(file) + ". Check the text against the page (scans can misread digits), then click Read calls.";
            }
            catch (System.Exception ex) { _status.Text = "Could not read " + Path.GetFileName(dlg.FileName) + ": " + (ex.InnerException ?? ex).Message + "\n" + Product.OcrUnavailable; }
        }
    }
}
