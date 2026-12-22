using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GasPipeSizing.Core;

namespace GasPipeSizing.AutoCAD
{
    public sealed class SecView { public string Id { get; set; } public string From { get; set; } public string To { get; set; } public string Length { get; set; } public string Serves { get; set; } public string Btuh { get; set; } public string Cfh { get; set; } public string Size { get; set; } public string Capacity { get; set; } public int Index { get; set; } }
    public sealed class AppView { public string Name { get; set; } public string Btuh { get; set; } public string Source { get; set; } public string Path { get; set; } }
    public sealed class CheckView { public string Kind { get; set; } public string Reason { get; set; } public string Length { get; set; } public int Index { get; set; } }
    public sealed class LayerView { public string Name { get; set; } public bool On { get; set; } }

    internal enum Next { Close, PickMeter, Size, ShowSection, ShowCheck, WriteLabels, PlaceSchedule }

    /// <summary>Choices kept for the AutoCAD session.</summary>
    internal sealed class Choices
    {
        public List<LayerView> Layers = new List<LayerView>();
        public bool HasMeter; public double MeterX, MeterY, MeterZ;
        public double HeatingValue = 1000, ExtraFeet = 0;
        public string Prefix = "G";
        /// <summary>Label text height in plotted inches (x DIMSCALE).</summary>
        public double TextHeight = 0.09375;
        public Dictionary<string, double> Map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public string MapText;
        /// <summary>The unit the user picked for a drawing with no unit (INSUNITS code; 0 = not picked). Saved in the
        /// drawing with the name map (QA r2 M3).</summary>
        public int Unit;
    }

    /// <summary>The GASSIZE window. First screen: gas layers, Click the meter, heating value, Size. Then the hero line,
    /// Sections, Appliances (Btu/h by block name) and Checks, and Write labels / Place schedule / Save CSV. Light only.
    /// It closes with a Next action the command carries out and opens again.</summary>
    internal sealed class SizeWindow : Window
    {
        public Next Action = Next.Close;
        public int Row = -1;
        readonly Choices _c; readonly SizeResult _r;
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), Muted = new SolidColorBrush(Color.FromRgb(0x5f, 0x63, 0x68)),
            Amber = new SolidColorBrush(Color.FromRgb(0x8a, 0x4b, 0x00)), Blue = new SolidColorBrush(Color.FromRgb(0x19, 0x5a, 0xaa)), Soft = new SolidColorBrush(Color.FromRgb(0xf5, 0xf7, 0xfa)),
            AmberBg = new SolidColorBrush(Color.FromRgb(0xff, 0xf4, 0xe0)), BlueBg = new SolidColorBrush(Color.FromRgb(0xea, 0xf2, 0xfb));
        ComboBox _unit;
        ListBox _layers; TextBox _hv, _extra, _prefix, _height, _map;

        public SizeWindow(Choices c, SizeResult r, string unitsNote, Func<SizeResult, string> saveCsv)
        {
            _c = c; _r = r;
            Title = Product.Name; Width = 940; Height = 680; MinWidth = 640; MinHeight = 460;
            Background = Brushes.White; Foreground = Ink; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
            var root = new DockPanel { Margin = new Thickness(12) };

            // hero
            var head = new Border { Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8), Background = r == null ? Soft : r.Blocked ? AmberBg : BlueBg, CornerRadius = new CornerRadius(6) };
            var hs = new StackPanel(); head.Child = hs;
            string heroText = r == null ? (c.HasMeter ? "Press Size to size every section from the meter." : "Click the meter, then press Size.") : Report.Hero(r);
            hs.Children.Add(new TextBlock { Text = heroText, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = r != null && r.Blocked ? Amber : Blue, TextWrapping = TextWrapping.Wrap });
            if (r != null) hs.Children.Add(new TextBlock { Text = Report.Basis(r), Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            else hs.Children.Add(new TextBlock { Text = GasTable.Conditions, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (unitsNote != null) hs.Children.Add(new TextBlock { Text = unitsNote, Foreground = Amber, TextWrapping = TextWrapping.Wrap });
            DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);

            // first screen: layers, meter, heating value, Size
            var top = new System.Windows.Controls.Grid { Margin = new Thickness(0, 0, 0, 8) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(new TextBlock { Text = "Gas layers (checked = read as gas pipe, any linetype)", Foreground = Muted });
            _layers = new ListBox { Height = r == null ? 150 : 80, Background = Brushes.White };
            foreach (var l in c.Layers) _layers.Items.Add(new CheckBox { Content = l.Name, IsChecked = l.On, Tag = l });
            left.Children.Add(_layers);
            top.Children.Add(left);
            var right = new StackPanel();
            var meterRow = new StackPanel { Orientation = Orientation.Horizontal };
            var pick = new Button { Content = "Click the meter", Padding = new Thickness(12, 4, 12, 4) };
            pick.Click += (s, e) => { if (Apply(false)) { Action = Next.PickMeter; DialogResult = true; } };
            meterRow.Children.Add(pick);
            meterRow.Children.Add(new TextBlock { Text = c.HasMeter ? "  Meter at " + c.MeterX.ToString("0.##", CultureInfo.InvariantCulture) + ", " + c.MeterY.ToString("0.##", CultureInfo.InvariantCulture) : "  No meter yet", VerticalAlignment = VerticalAlignment.Center, Foreground = c.HasMeter ? Ink : Amber });
            right.Children.Add(meterRow);
            var hvRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            hvRow.Children.Add(new TextBlock { Text = "Heating value ", VerticalAlignment = VerticalAlignment.Center });
            _hv = new TextBox { Text = c.HeatingValue.ToString("0.##", CultureInfo.InvariantCulture), Width = 70 };
            hvRow.Children.Add(_hv); hvRow.Children.Add(new TextBlock { Text = " Btu per cubic foot (ask your utility)", VerticalAlignment = VerticalAlignment.Center, Foreground = Muted });
            right.Children.Add(hvRow);
            if (unitsNote != null)
            {
                // QA r2 M3: a drawing with no unit is never read as inches; the user picks the unit (stored per drawing)
                var uRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                uRow.Children.Add(new TextBlock { Text = "Drawing unit ", VerticalAlignment = VerticalAlignment.Center });
                _unit = new ComboBox { Width = 130 };
                _unit.Items.Add(new ComboBoxItem { Content = "Pick one", Tag = 0 });
                foreach (var code in Units.Pickable) _unit.Items.Add(new ComboBoxItem { Content = Units.UnitWord(code), Tag = code });
                _unit.SelectedIndex = 0;
                for (int i = 0; i < _unit.Items.Count; i++) if ((int)((ComboBoxItem)_unit.Items[i]).Tag == c.Unit) _unit.SelectedIndex = i;
                uRow.Children.Add(_unit);
                right.Children.Add(uRow);
            }
            var size = new Button { Content = r == null ? "Size" : "Size again", IsDefault = true, Padding = new Thickness(20, 6, 20, 6), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, FontWeight = FontWeights.SemiBold };
            size.Click += (s, e) => { if (Apply(true)) { Action = Next.Size; DialogResult = true; } };
            right.Children.Add(size);
            System.Windows.Controls.Grid.SetColumn(right, 1); top.Children.Add(right);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            // bottom: Details + buttons
            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            bottom.Children.Add(Details());
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            Button B(string text) { var b = new Button { Content = text, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) }; buttons.Children.Add(b); return b; }
            if (r != null)
            {
                var write = B("Write labels"); write.IsEnabled = r.CanWrite;
                write.ToolTip = r.CanWrite ? "One size label per section on layer " + Product.Layer : "Fix the items on the Checks tab first";
                write.Click += (s, e) => { if (Apply(true)) { Action = Next.WriteLabels; DialogResult = true; } };
                var place = B("Place schedule"); place.IsEnabled = r.CanWrite;
                place.Click += (s, e) => { if (Apply(true)) { Action = Next.PlaceSchedule; DialogResult = true; } };
                var csv = B("Save CSV");
                csv.Click += (s, e) => { var msg = saveCsv(r); if (msg != null) MessageBox.Show(this, msg, Product.Name); };
            }
            var close = B("Close"); close.IsCancel = true;
            bottom.Children.Add(buttons);
            DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

            // tabs
            var tabs = new TabControl { Background = Brushes.White };
            if (r != null)
            {
                var secs = r.Sections.Select((s, i) => { var x = Report.SectionRow(r, s); return new SecView { Id = x[0], From = x[1], To = x[2], Length = x[3], Serves = x[4], Btuh = x[5], Cfh = x[6], Size = x[7], Capacity = x[8], Index = i }; }).ToList();
                var g1 = Grid(secs, new[] { ("Id", "Section"), ("From", "From"), ("To", "To"), ("Length", "Length (ft)"), ("Serves", "Serves"), ("Btuh", "Btu/h"), ("Cfh", "cfh"), ("Size", "Size"), ("Capacity", "Capacity (cfh)") });
                g1.MouseDoubleClick += (s, e) => { if (g1.SelectedItem is SecView v) { Row = v.Index; Action = Next.ShowSection; DialogResult = true; } };
                tabs.Items.Add(new TabItem { Header = "Sections (" + r.Sections.Count + ")", Content = Wrap(g1, "Double-click a row to see the section and its path to the meter in the drawing.") });
            }
            tabs.Items.Add(new TabItem { Header = "Appliances" + (r != null ? " (" + r.Appliances.Count + ")" : ""), Content = Appliances() });
            if (r != null)
            {
                var checks = r.Checks.Select((k, i) => new CheckView { Kind = k.Blocking ? "Fix" : "Note", Reason = k.Reason, Length = k.Length > 0 ? Report.Feet(k.Length / 12) : "", Index = i }).ToList();
                var g2 = Grid(checks, new[] { ("Kind", ""), ("Reason", "Not sized or worth a look"), ("Length", "Length") }, 1);
                g2.MouseDoubleClick += (s, e) => { if (g2.SelectedItem is CheckView v) { Row = v.Index; Action = Next.ShowCheck; DialogResult = true; } };
                var ct = new TabItem { Header = "Checks (" + r.Checks.Count + ")", Content = Wrap(g2, "Fix rows stop Write labels until they are fixed; nothing in this list gets a size. Double-click a row to zoom to it, then fix the drawing and press Size again.") };
                tabs.Items.Add(ct);
                if (r.Blocked) tabs.SelectedItem = ct;
            }
            root.Children.Add(tabs);
            Content = root;
        }

        UIElement Appliances()
        {
            var d = new DockPanel();
            var sp = new StackPanel();
            if (_r != null && _r.Appliances.Count > 0)
            {
                var apps = _r.Appliances.Select(a => new AppView { Name = a.Name, Btuh = a.Known ? Report.Btu(a.Btuh) : "missing", Source = a.Known ? a.Source : "", Path = Report.Feet(a.PathLength / 12) }).ToList();
                var g = Grid(apps, new[] { ("Name", "Block"), ("Btuh", "Btu/h"), ("Source", "From"), ("Path", "From the meter") });
                g.MaxHeight = 160; sp.Children.Add(g);
            }
            sp.Children.Add(new TextBlock { Text = "Btu/h by block name, one per line (WH-1 = 199,000). Used when a block has no BTU, BTUH, BTU/H, INPUT, MBH or CFH attribute; an attribute always wins. Saved with the drawing when you write labels or place the schedule.", Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 2) });
            var missing = (_r?.Appliances.Where(a => !a.Known).Select(a => NameMap.Plain(a.Name)) ?? new string[0]).Concat(_r?.Unread ?? new List<string>());
            _map = new TextBox { Text = _c.MapText ?? NameMap.Format(_c.Map, missing), AcceptsReturn = true, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), Background = Brushes.White };
            sp.Children.Add(_map);
            d.Children.Add(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return d;
        }

        UIElement Details()
        {
            var ex = new Expander { Header = "Details: extra length, label prefix and text height", IsExpanded = false };
            var p = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            TextBox F(string label, string value, string unit)
            {
                p.Children.Add(new TextBlock { Text = label + " ", VerticalAlignment = VerticalAlignment.Center });
                var t = new TextBox { Text = value, Width = 60 }; p.Children.Add(t);
                p.Children.Add(new TextBlock { Text = " " + unit + "     ", VerticalAlignment = VerticalAlignment.Center, Foreground = Muted });
                return t;
            }
            _extra = F("Extra length for risers and fittings", _c.ExtraFeet.ToString("0.##", CultureInfo.InvariantCulture), "ft (added to the longest length)");
            _prefix = F("Label prefix", _c.Prefix, "");
            _height = F("Label text height", _c.TextHeight.ToString("0.#####", CultureInfo.InvariantCulture), "in plotted (x DIMSCALE)");
            p.Children.Add(new TextBlock { Text = "Join tolerance: 0.05 in (1 mm in metric drawings).", Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) });
            ex.Content = p;
            return ex;
        }

        static UIElement Wrap(UIElement grid, string hint)
        {
            var d = new DockPanel();
            var h = new TextBlock { Text = hint, Foreground = Muted, Margin = new Thickness(2, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(h, Dock.Top); d.Children.Add(h); d.Children.Add(grid); return d;
        }

        static DataGrid Grid<T>(List<T> items, (string path, string header)[] cols, int star = 0)
        {
            var g = new DataGrid
            {
                ItemsSource = items, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Single, Background = Brushes.White, RowBackground = Brushes.White, AlternatingRowBackground = Soft,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Foreground = Ink,
            };
            for (int i = 0; i < cols.Length; i++)
                g.Columns.Add(new DataGridTextColumn { Header = cols[i].header, Binding = new System.Windows.Data.Binding(cols[i].path), Width = i == star ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto });
            return g;
        }

        static bool Num(string s, out double v) => double.TryParse((s ?? "").Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Reads the inputs into the choices. False (with a message) when one cannot be read.</summary>
        bool Apply(bool full)
        {
            foreach (CheckBox cb in _layers.Items) ((LayerView)cb.Tag).On = cb.IsChecked == true;
            _c.MapText = _map.Text;
            if (_unit != null && _unit.SelectedItem is ComboBoxItem ui) _c.Unit = (int)ui.Tag;
            if (!full) return true;
            if (!_c.Layers.Any(l => l.On)) { MessageBox.Show(this, "Check at least one gas layer.", Product.Name); return false; }
            if (!Num(_hv.Text, out var hv) || hv <= 0) { MessageBox.Show(this, "Type the heating value in Btu per cubic foot (for example 1,000).", Product.Name); return false; }
            if (hv < Sizer.MinHeatingValue || hv > Sizer.MaxHeatingValue) { MessageBox.Show(this, "This tool sizes natural gas only: the heating value must be between 900 and 1,200 Btu per cubic foot (propane is about 2,500 and needs its own table).", Product.Name); return false; }
            if (!Num(_extra.Text, out var ex) || ex < 0) { MessageBox.Show(this, "Extra length must be 0 ft or more.", Product.Name); return false; }
            if (!Num(_height.Text, out var th) || th <= 0) { MessageBox.Show(this, "Label text height must be above 0.", Product.Name); return false; }
            var map = NameMap.Parse(_map.Text, out var problems);
            if (map == null) { MessageBox.Show(this, "The Btu/h list has a problem:\n" + string.Join("\n", problems.Take(8)), Product.Name); return false; }
            _c.HeatingValue = hv; _c.ExtraFeet = ex; _c.TextHeight = th; _c.Prefix = (_prefix.Text ?? "").Trim(); _c.Map = map;
            return true;
        }
    }
}
