using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Windows;
using FireAlarmCalcs.Core;
using Autodesk.AutoCAD.Geometry;
using Panel = FireAlarmCalcs.Core.Panel;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace FireAlarmCalcs.AutoCAD
{
    public sealed class MapRow { public string Block { get; set; } public int Count { get; set; } public string Row { get; set; } }
    public sealed class DevRow
    {
        public string Name { get; set; } public string Type { get; set; } = "NAC appliance";
        public string Standby { get; set; } public string Alarm { get; set; } public string MinV { get; set; } public string Setting { get; set; }
        /// <summary>maker; model; data sheet; revision/date; page</summary>
        public string Source { get; set; }
    }
    public sealed class PanelRow
    {
        public string Name { get; set; } public string Circuits { get; set; } public string Standby { get; set; } public string Alarm { get; set; } public string CurrentSource { get; set; }
        public string NacA { get; set; } public string StartV { get; set; } public string VoltsSource { get; set; } public string ChargerAh { get; set; }
    }
    public sealed class LoadRow
    {
        public string Panel { get; set; } public string Name { get; set; } public string Qty { get; set; } = "1"; public string Standby { get; set; } public string Alarm { get; set; }
        /// <summary>maker; model; data sheet; revision/date; page</summary>
        public string Source { get; set; }
    }
    public sealed class NacRow { public string Circuit { get; set; } public string Length { get; set; } public string Wire { get; set; } public string Allowance { get; set; } }
    public sealed class LineRow { public string Text { get; set; } public string Status { get; set; } public List<string> Keys { get; set; } = new List<string>(); }

    /// <summary>The FACALCS palette. Light colours only. Every edit is saved (inputs only) and everything is counted again.</summary>
    internal static class Palette
    {
        static PaletteSet _ps; static View _view;
        public static void Show(Document doc)
        {
            if (_ps == null)
            {
                _ps = new PaletteSet("Fire Alarm Calcs", new Guid("3c7f2a91-5d0e-4b6a-8e2f-0f4d9a1c6b27")) { MinimumSize = new System.Drawing.Size(460, 420) };
                _view = new View();
                _ps.AddVisual("Fire alarm", _view);
                AcApp.DocumentManager.DocumentActivated += (s, e) => { Hook(e.Document); if (_ps.Visible) _view.Load(); };
            }
            Hook(doc);
            _ps.Visible = true;
            _view.Load();
        }
        public static void Refresh() { if (_ps != null && _ps.Visible) _view.Load(); }

        // ---------- QA M2: any drawing change marks the shown result stale ----------
        /// <summary>Count of database changes seen; a result is stale when it rose after the result was counted.</summary>
        internal static long Changes;
        /// <summary>True while we write our own setup Xrecord (palette input save): that recounts at once, not a stale result.</summary>
        internal static bool OwnWrite;
        static readonly HashSet<Database> _hooked = new HashSet<Database>();
        static void Hook(Document d)
        {
            if (d == null || _hooked.Contains(d.Database)) return;
            var db = d.Database;
            _hooked.Add(db);
            // a zoom (our highlight, or the user's) rewrites the active viewport record: not a drawing change
            db.ObjectModified += (s, e) => { if (!(e.DBObject is ViewportTableRecord) && !(e.DBObject is ViewTableRecord)) Changed(); };
            db.ObjectAppended += (s, e) => Changed();
            db.ObjectErased += (s, e) => Changed();
            d.BeginDocumentClose += (s, e) => _hooked.Remove(db);
        }
        static void Changed()
        {
            if (OwnWrite) return;
            Changes++;
            if (_ps != null && _ps.Visible) _view.Dispatcher.BeginInvoke(new Action(() => _view.MarkStale()));
        }
    }

    internal sealed class View : UserControl
    {
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), Muted = new SolidColorBrush(Color.FromRgb(0x5f, 0x63, 0x68)),
            Amber = new SolidColorBrush(Color.FromRgb(0x8a, 0x4b, 0x00)), Green = new SolidColorBrush(Color.FromRgb(0x1e, 0x6b, 0x35)), Red = new SolidColorBrush(Color.FromRgb(0xa1, 0x26, 0x1b));
        static readonly string[] Types = { "SLC device", "NAC appliance", "Panel/power supply load", "Other" };

        readonly StackPanel _hero = new StackPanel();
        readonly ObservableCollection<MapRow> _map = new ObservableCollection<MapRow>();
        readonly ObservableCollection<DevRow> _devs = new ObservableCollection<DevRow>();
        readonly ObservableCollection<PanelRow> _panels = new ObservableCollection<PanelRow>();
        readonly ObservableCollection<NacRow> _nacs = new ObservableCollection<NacRow>();
        readonly ObservableCollection<LineRow> _result = new ObservableCollection<LineRow>();
        readonly ObservableCollection<LineRow> _checks = new ObservableCollection<LineRow>();
        readonly ObservableCollection<string> _rowChoices = new ObservableCollection<string>();
        readonly TextBox _batteries = new TextBox(), _tag = new TextBox(), _hours = new TextBox(), _spare = new TextBox(), _allow = new TextBox(), _words = new TextBox();
        readonly ComboBox _edition = new ComboBox(), _wire = new ComboBox();
        readonly TextBox _margin = new TextBox(), _project = new TextBox(), _designer = new TextBox();
        readonly ObservableCollection<LoadRow> _loads = new ObservableCollection<LoadRow>();
        readonly ObservableCollection<MapRow> _other = new ObservableCollection<MapRow>();
        readonly Expander _otherBox = new Expander { Margin = new Thickness(0, 6, 0, 0) };
        long _countedAtChange = -1;
        bool _staleShown;
        readonly CheckBox _voice = new CheckBox { Content = "Voice evacuation system (alarm 15 min)" }, _nested = new CheckBox { Content = "Count blocks nested one level down" },
            _frozen = new CheckBox { Content = "Count blocks on off or frozen layers" }, _xref = new CheckBox { Content = "Count blocks inside xrefs" };
        readonly TextBlock _officeInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray };
        DrawingSetup _setup = new DrawingSetup(); Dictionary<string, ObjectId> _ids = new Dictionary<string, ObjectId>();
        bool _loading;
        readonly List<DataGrid> _grids = new List<DataGrid>();

        public View()
        {
            Background = Brushes.White;
            var root = new DockPanel { Margin = new Thickness(6) };
            var top = new StackPanel();
            top.Children.Add(_hero);
            var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            actions.Children.Add(Btn("Count again", () => Run(Product.CmdMain)));
            actions.Children.Add(Btn("Place tables", () => Run(Product.CmdTables)));
            actions.Children.Add(Btn("Save Excel", () => Run(Product.CmdExcel)));
            top.Children.Add(actions);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            var tabs = new TabControl { Background = Brushes.White };
            tabs.Items.Add(new TabItem { Header = "Devices", Content = DevicesTab() });
            tabs.Items.Add(new TabItem { Header = "Circuits", Content = CircuitsTab() });
            tabs.Items.Add(new TabItem { Header = "Result", Content = LinesGrid(_result, true) });
            tabs.Items.Add(new TabItem { Header = "Checks", Content = LinesGrid(_checks, false) });
            root.Children.Add(tabs);
            Content = root;
        }

        static Button Btn(string text, Action a) { var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3, 10, 3) }; b.Click += (s, e) => a(); return b; }
        static TextBlock Note(string t) => new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 4, 0, 4) };
        static void Run(string cmd) { var d = AcApp.DocumentManager.MdiActiveDocument; d?.SendStringToExecute("_." + cmd + " ", true, false, false); }

        DataGrid Grid(System.Collections.IEnumerable src, bool readOnly)
        {
            var g = MakeGrid(src, readOnly); _grids.Add(g); return g;
        }
        static DataGrid MakeGrid(System.Collections.IEnumerable src, bool readOnly)
        {
            return new DataGrid { ItemsSource = src, AutoGenerateColumns = false, IsReadOnly = readOnly, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                Background = Brushes.White, RowBackground = Brushes.White, AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(0xf5, 0xf7, 0xfa)), Foreground = Ink,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, MaxHeight = 260, Margin = new Thickness(0, 2, 0, 2) };
        }
        static DataGridTextColumn Col(string h, string path, bool star = false) => new DataGridTextColumn { Header = h, Binding = new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = star ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto };

        UIElement DevicesTab()
        {
            var sp = new StackPanel();
            sp.Children.Add(Note("Block names that look like fire alarm devices (name or layer has a filter word, see Details), with their count. Pick the device row for each, or \"" + DrawingSetup.NotFireAlarm + "\"."));
            var mg = Grid(_map, false);
            mg.Columns.Add(new DataGridTextColumn { Header = "Block", Binding = new Binding("Block"), IsReadOnly = true });
            mg.Columns.Add(new DataGridTextColumn { Header = "Count", Binding = new Binding("Count"), IsReadOnly = true });
            mg.Columns.Add(new DataGridComboBoxColumn { Header = "Device row", ItemsSource = _rowChoices, SelectedItemBinding = new Binding("Row") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            mg.RowEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(SaveSetup));
            sp.Children.Add(mg);
            var og = Grid(_other, false);
            og.Columns.Add(new DataGridTextColumn { Header = "Block", Binding = new Binding("Block"), IsReadOnly = true });
            og.Columns.Add(new DataGridTextColumn { Header = "Count", Binding = new Binding("Count"), IsReadOnly = true });
            og.Columns.Add(new DataGridComboBoxColumn { Header = "Device row (to count it)", ItemsSource = _rowChoices, SelectedItemBinding = new Binding("Row") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            og.RowEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(SaveSetup));
            var ob = new StackPanel(); ob.Children.Add(Note("Blocks whose name and layer have none of your filter words. Not counted. Pick a device row to count one; blocks on a layout (paper space) are never counted.")); ob.Children.Add(og);
            _otherBox.Content = ob;
            sp.Children.Add(_otherBox);

            sp.Children.Add(new TextBlock { Text = "My device table", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            sp.Children.Add(Note("Currents in mA from each device's data sheet, one row per setting (candela). Source = maker; model; data sheet; revision or date; page. A row without a full source can't be saved. We ship no current values."));
            var dg = Grid(_devs, false); dg.CanUserAddRows = true;
            dg.Columns.Add(Col("Device", "Name"));
            dg.Columns.Add(new DataGridComboBoxColumn { Header = "Type", ItemsSource = Types, SelectedItemBinding = new Binding("Type") });
            dg.Columns.Add(Col("Standby mA", "Standby")); dg.Columns.Add(Col("Alarm mA", "Alarm")); dg.Columns.Add(Col("Min V", "MinV")); dg.Columns.Add(Col("Setting", "Setting"));
            dg.Columns.Add(Col("Source", "Source", true));
            sp.Children.Add(dg);
            var bp = new DockPanel(); bp.Children.Add(new TextBlock { Text = "Battery sizes Ah: ", VerticalAlignment = VerticalAlignment.Center }); bp.Children.Add(_batteries);
            sp.Children.Add(bp);
            var acts = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            acts.Children.Add(Btn("Save device table", SaveOffice));
            acts.Children.Add(Btn("Open...", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = "Device table (*.json)|*.json" };
                if (d.ShowDialog() == true) { var err = Office.Load(d.FileName); if (err != null) AcApp.ShowAlertDialog(err); Load(true); }
            }));
            acts.Children.Add(Btn("Save as...", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = "Device table (*.json)|*.json", FileName = "office-device-table.json" };
                if (d.ShowDialog() == true) SaveOffice(d.FileName);
            }));
            sp.Children.Add(acts); sp.Children.Add(_officeInfo);
            return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        UIElement CircuitsTab()
        {
            var sp = new StackPanel();
            var tp = new DockPanel(); tp.Children.Add(new TextBlock { Text = "Circuit attribute tag (e.g. CIRCUIT): ", VerticalAlignment = VerticalAlignment.Center }); tp.Children.Add(_tag);
            _tag.LostFocus += (s, e) => SaveSetup();
            sp.Children.Add(tp);
            sp.Children.Add(Note("No circuit attribute in your blocks? Assign: select the devices of one circuit and type its name. An assigned circuit wins over the attribute."));
            sp.Children.Add(Btn("Assign circuit...", () => Run(Product.CmdAssign)));
            sp.Children.Add(new TextBlock { Text = "Panels", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            sp.Children.Add(Note("Circuits: names or prefix rules, comma-separated (N1-*, L1). Currents in mA, NAC rating per circuit in A, NAC voltage at end of battery discharge in V, each with its source (maker; model; data sheet; revision; page). HCAI PIN 63 uses 20.4 V as an example: type your panel's own value. Charger max Ah from the panel data sheet."));
            var pg = Grid(_panels, false); pg.CanUserAddRows = true;
            pg.Columns.Add(Col("Panel", "Name")); pg.Columns.Add(Col("Circuits", "Circuits")); pg.Columns.Add(Col("Standby mA", "Standby")); pg.Columns.Add(Col("Alarm mA", "Alarm"));
            pg.Columns.Add(Col("Current source", "CurrentSource")); pg.Columns.Add(Col("NAC A", "NacA")); pg.Columns.Add(Col("NAC start V", "StartV")); pg.Columns.Add(Col("Voltage source", "VoltsSource"));
            pg.Columns.Add(Col("Charger max Ah", "ChargerAh"));
            pg.RowEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(SaveSetup));
            sp.Children.Add(pg);
            sp.Children.Add(new TextBlock { Text = "Other loads on a panel's battery", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            sp.Children.Add(Note("Aux / 24 V outputs and power supply loads that are not blocks in the plan: relays, duct detectors, door holders. Panel = the panel name above. Currents in mA each, with their source (maker; model; data sheet; revision; page)."));
            var lg = Grid(_loads, false); lg.CanUserAddRows = true;
            lg.Columns.Add(Col("Panel", "Panel")); lg.Columns.Add(Col("Load", "Name")); lg.Columns.Add(Col("Qty", "Qty")); lg.Columns.Add(Col("Standby mA", "Standby")); lg.Columns.Add(Col("Alarm mA", "Alarm"));
            lg.Columns.Add(Col("Source", "Source", true));
            lg.RowEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(SaveSetup));
            sp.Children.Add(lg);
            sp.Children.Add(new TextBlock { Text = "NACs", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            sp.Children.Add(Note("Length to the last appliance, typed (ft or m, the drawing's unit) or read from a picked route polyline. Blank wire or allowance = the Details default."));
            var ng = Grid(_nacs, false);
            ng.Columns.Add(new DataGridTextColumn { Header = "NAC", Binding = new Binding("Circuit"), IsReadOnly = true });
            ng.Columns.Add(Col("Length", "Length"));
            ng.Columns.Add(new DataGridComboBoxColumn { Header = "Wire", ItemsSource = WireTable.Default.Select(w => w.Key).ToList(), SelectedItemBinding = new Binding("Wire") });
            ng.Columns.Add(Col("Allowance %", "Allowance"));
            ng.RowEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(SaveSetup));
            sp.Children.Add(ng);
            sp.Children.Add(Btn("Pick length of the selected NAC", () => { if (ng.SelectedItem is NacRow n) { Commands.PendingNac = n.Circuit; Run(Product.CmdLength); } }));
            sp.Children.Add(DetailsBox());
            return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        UIElement DetailsBox()
        {
            var ex = new Expander { Header = "Details", Margin = new Thickness(0, 8, 0, 0) };
            var sp = new StackPanel();
            DockPanel Line(string label, UIElement c) { var d = new DockPanel { Margin = new Thickness(0, 2, 0, 2) }; d.Children.Add(new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center }); d.Children.Add(c); return d; }
            foreach (var e in Editions.Supported) _edition.Items.Add(e);
            foreach (var w in WireTable.Default) _wire.Items.Add(w.Key);
            sp.Children.Add(Line("Project", _project)); sp.Children.Add(Line("Designer", _designer));
            sp.Children.Add(Line("Code edition", _edition)); sp.Children.Add(Note(Editions.NotCovered));
            sp.Children.Add(Line("Standby hours", _hours)); sp.Children.Add(_voice); sp.Children.Add(Line("Battery margin % (20 or more)", _margin));
            sp.Children.Add(Line("Spare % on allowed drop", _spare)); sp.Children.Add(Line("Default wire", _wire)); sp.Children.Add(Line("Default allowance %", _allow));
            sp.Children.Add(Line("Filter words", _words)); sp.Children.Add(_nested); sp.Children.Add(_frozen); sp.Children.Add(_xref);
            sp.Children.Add(Note("Check your adopted code edition. " + Product.Responsibility));
            foreach (var t in new[] { _hours, _spare, _allow, _words, _margin, _project, _designer }) t.LostFocus += (s, e) => SaveSetup();
            foreach (var c in new[] { _voice, _nested, _frozen, _xref }) { c.Checked += (s, e) => SaveSetup(); c.Unchecked += (s, e) => SaveSetup(); }
            _edition.SelectionChanged += (s, e) => SaveSetup(); _wire.SelectionChanged += (s, e) => SaveSetup();
            ex.Content = sp; return ex;
        }

        DataGrid LinesGrid(ObservableCollection<LineRow> src, bool status)
        {
            var g = Grid(src, true); g.MaxHeight = double.PositiveInfinity;
            if (status) g.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding("Status") });
            g.Columns.Add(new DataGridTextColumn { Header = status ? "Result (click a row: highlight and zoom)" : "Not counted or not proven (click: highlight and zoom)", Binding = new Binding("Text"), Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } } });
            g.SelectionChanged += (s, e) => { if (g.SelectedItem is LineRow r) Highlight.Show(_ids, r.Keys); };
            return g;
        }

        // ---------- load / save ----------
        public void Load() => Load(false);

        /// <summary>reloadOffice false keeps unsaved edits in the device table grid (an edit elsewhere recounts only).</summary>
        public void Load(bool reloadOffice)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            // a grid still in an edit must commit before its rows are replaced (WPF refuses a reset during EditItem)
            foreach (var g in _grids) { try { g.CommitEdit(DataGridEditingUnit.Row, true); } catch (InvalidOperationException) { g.CancelEdit(DataGridEditingUnit.Row); } }
            _loading = true;
            try
            {
                _countedAtChange = Palette.Changes; _staleShown = false;
                var (r, setup, ids, blocks) = Commands.Count(doc);
                _setup = setup; _ids = ids;
                var office = Office.Tables;
                _rowChoices.Clear(); _rowChoices.Add(""); _rowChoices.Add(DrawingSetup.NotFireAlarm); foreach (var d in office.Devices) _rowChoices.Add(d.Name);
                _map.Clear();
                foreach (var n in r.CandidateNames)
                    _map.Add(new MapRow { Block = n, Count = blocks.Count(b => b.EffectiveName == n), Row = setup.Mapping.TryGetValue(n, out var v) ? v : "" });
                if (reloadOffice || _devs.Count == 0) {
                _devs.Clear();
                foreach (var d in office.Devices) _devs.Add(new DevRow { Name = d.Name, Type = Types[(int)d.Type], Standby = Fmt.N(d.StandbyMa, 3), Alarm = Fmt.N(d.AlarmMa, 3), MinV = Fmt.N(d.MinVolts, 2), Setting = d.Setting, Source = Src(d.Citation) });
                if (office.Devices.Count == 0) { var e = JsonFile.ExampleRow(); _devs.Add(new DevRow { Name = e.Name, Type = Types[(int)e.Type], Standby = "0", Alarm = "100", MinV = "16", Setting = e.Setting, Source = "example, not a real device: replace this row" }); }
                _batteries.Text = string.Join(", ", office.BatteriesAh.Select(b => Fmt.N(b, 1)));
                _officeInfo.Text = "Device table file: " + Office.PathInUse; }
                _panels.Clear();
                foreach (var p in setup.Panels) _panels.Add(new PanelRow { Name = p.Name, Circuits = p.Circuits, Standby = Fmt.N(p.StandbyMa, 3), Alarm = Fmt.N(p.AlarmMa, 3), CurrentSource = Src(p.CurrentCitation),
                    NacA = Fmt.N(p.NacRatingA, 2), StartV = Fmt.N(p.NacStartVolts, 2), VoltsSource = Src(p.VoltsCitation), ChargerAh = Fmt.N(p.MaxChargerAh, 1) });
                _loads.Clear();
                foreach (var p in setup.Panels) foreach (var l in p.OtherLoads ?? new List<OtherLoad>())
                    _loads.Add(new LoadRow { Panel = p.Name, Name = l.Name, Qty = l.Qty.ToString(), Standby = Fmt.N(l.StandbyMa, 3), Alarm = Fmt.N(l.AlarmMa, 3), Source = Src(l.Citation) });
                _other.Clear();
                foreach (var kv in r.NotMatched) _other.Add(new MapRow { Block = kv.Key, Count = kv.Value, Row = "" });
                _otherBox.Header = "Other blocks not matched: " + r.NotMatched.Count + " names, " + r.NotMatchedTotal + " blocks (show)";
                _nacs.Clear();
                foreach (var c in r.Counted.Where(c => c.Row.Type == DeviceType.NacAppliance).Select(c => c.Circuit).Distinct().OrderBy(c => c))
                {
                    var n = setup.Nacs.FirstOrDefault(x => Circuit.Normalize(x.Circuit) == c);
                    _nacs.Add(new NacRow { Circuit = c, Length = Fmt.N(n?.Length, 1), Wire = n?.Wire ?? "", Allowance = Fmt.N(n?.AllowancePct, 0) });
                }
                var s = setup.Settings;
                _tag.Text = s.CircuitTag; _hours.Text = Fmt.N(s.StandbyHours, 0); _voice.IsChecked = s.VoiceEvac; _margin.Text = Fmt.N(s.MarginPct, 0);
                _edition.SelectedItem = s.Edition; _project.Text = s.Project ?? ""; _designer.Text = s.Designer ?? "";
                _spare.Text = Fmt.N(s.SparePct, 0); _wire.SelectedItem = s.DefaultWire; _allow.Text = Fmt.N(s.DefaultAllowancePct, 0); _words.Text = s.FilterWords;
                _nested.IsChecked = s.IncludeNested; _frozen.IsChecked = s.IncludeOffFrozen; _xref.IsChecked = s.IncludeXrefs;

                _hero.Children.Clear();
                if (r.Panels.Count == 0) _hero.Children.Add(new TextBlock { Text = r.CandidateNames.Count == 0 ? "No fire alarm blocks found. Check the filter words under Details." : "Pick device rows, then add a panel on the Circuits tab.", FontSize = 15, TextWrapping = TextWrapping.Wrap });
                foreach (var p in r.Panels)
                    _hero.Children.Add(new TextBlock { Text = Report.Hero(p), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = p.Status == Status.Pass ? Green : p.Status == Status.Check ? Red : Amber });
                if (r.NotCountedDevices > 0 || r.Checks.Count > 0)
                    _hero.Children.Add(new TextBlock { Text = "Not counted: " + r.NotCountedDevices + " devices. " + r.Checks.Count + " checks (Checks tab).", Foreground = Amber, FontWeight = FontWeights.SemiBold });
                var outOfDate = Commands.OutOfDateTables(doc, r.Fingerprint);
                if (outOfDate > 0) _hero.Children.Add(new TextBlock { Text = outOfDate + " placed table(s) show an older count. Count again marks them STALE; Place tables replaces them.", Foreground = Red, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                _hero.Children.Add(new TextBlock { Text = s.CodeLine + ". Counted " + r.CountedAt.ToString("HH:mm") + ".", Foreground = Muted, TextWrapping = TextWrapping.Wrap });

                _result.Clear();
                foreach (var p in r.Panels)
                {
                    _result.Add(new LineRow { Status = Calc.Word(p.Status), Text = Report.Hero(p) + (p.Why.Length > 0 ? " (" + p.Why + ")" : ""), Keys = p.Lines.SelectMany(l => l.Keys).ToList() });
                    foreach (var l in p.Lines) _result.Add(new LineRow { Status = "", Text = "  " + l.RowName + ": " + l.Qty + " x " + Fmt.N(l.StandbyMaEach, 2) + " / " + Fmt.N(l.AlarmMaEach, 2) + " mA = " + Fmt.N(l.StandbyA, 4) + " / " + Fmt.N(l.AlarmA, 4) + " A", Keys = l.Keys });
                    _result.Add(new LineRow { Status = "", Text = "  Standby " + Fmt.N(p.StandbyA, 4) + " A x " + Fmt.N(s.StandbyHours, 0) + " h = " + Fmt.N(p.StandbyAh, 3) + " Ah; alarm " + Fmt.N(p.AlarmA, 4) + " A x " + Fmt.N(s.AlarmHours * 60, 0) + " min = " + Fmt.N(p.AlarmAh, 3) + " Ah; x " + Fmt.N(1 + s.MarginPct / 100, 2) + " = " + Fmt.N(p.RequiredAh, 2) + " Ah" });
                }
                foreach (var n in r.Nacs)
                    _result.Add(new LineRow { Status = Calc.Word(n.Status), Keys = n.Keys, Text = "NAC " + n.Circuit + " (" + n.Panel + "): " + n.Devices + " appliances, " + Fmt.N(n.AlarmA, 3) + " A, " + (n.Length != null ? Fmt.N(n.Length.Value, 0) + " " + r.Unit : "no length") + ", " + n.Wire +
                        (n.DropV != null ? ", drop " + Fmt.N(n.DropV.Value, 2) + " V" : "") + (n.EndV != null ? ", end " + Fmt.N(n.EndV.Value, 2) + " V" : "") + (n.MinV != null ? " (min " + Fmt.N(n.MinV.Value, 1) + " V)" : "") + (n.Why.Length > 0 ? ". " + n.Why : "") });
                _checks.Clear();
                foreach (var c in r.Checks) _checks.Add(new LineRow { Text = c.Text, Keys = c.Keys });
                foreach (var b in r.Excluded.GroupBy(b => b.EffectiveName)) _checks.Add(new LineRow { Text = "(you marked " + b.Count() + " " + b.Key + " as not fire alarm: not counted)", Keys = b.Select(x => x.Key).ToList() });
            }
            finally { _loading = false; }
        }

        /// <summary>QA M2: after any drawing change the hero never keeps a PASS: it says the result is out of date.</summary>
        public void MarkStale()
        {
            if (_staleShown || _loading || Palette.Changes <= _countedAtChange) return;
            _staleShown = true;
            _hero.Children.Clear();
            _hero.Children.Add(new TextBlock { Text = "Drawing changed: count again", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Red, TextWrapping = TextWrapping.Wrap });
            _hero.Children.Add(new TextBlock { Text = "The results below are from before the change. Press Count again.", Foreground = Muted, TextWrapping = TextWrapping.Wrap });
            var old = _result.ToList(); _result.Clear();
            _result.Add(new LineRow { Status = "CHECK", Text = "Drawing changed after this count: count again." });
            foreach (var row in old) _result.Add(new LineRow { Status = row.Status == "PASS" ? "CHECK" : row.Status, Text = row.Text, Keys = row.Keys });
        }

        static string Src(Citation c) => c == null || new[] { c.Maker, c.Model, c.DataSheet, c.Revision, c.Page }.All(string.IsNullOrWhiteSpace) ? "" : string.Join("; ", new[] { c.Maker, c.Model, c.DataSheet, c.Revision, c.Page });
        static Citation Cit(string s)
        {
            var p = (s ?? "").Split(';').Select(x => x.Trim()).ToList();
            while (p.Count < 5) p.Add("");
            return new Citation { Maker = p[0], Model = p[1], DataSheet = p[2], Revision = p[3], Page = string.Join("; ", p.Skip(4).Where(x => x.Length > 0)) };
        }
        /// <summary>The Length cell still shows exactly what Load put there (the stored length at 1 dp).</summary>
        bool LengthUnchanged(NacRow n)
        {
            var x = _setup.Nacs.FirstOrDefault(y => Circuit.Normalize(y.Circuit) == Circuit.Normalize(n.Circuit));
            return (n.Length ?? "").Trim() == Fmt.N(x?.Length, 1);
        }
        static double? Num(string s) => Fmt.TryNum(s, out var v) ? v : (double?)null;

        void SaveSetup()
        {
            if (_loading) return;
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            var s = _setup;
            // QA M1: every typed number is checked at input; one out of range = nothing saved, the old values come back.
            var bad = new List<string>();
            void Chk(string what, string text, Func<double?, string> range)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                var v = Num(text); if (v == null) { bad.Add(what + ": \"" + text + "\" is not a number"); return; }
                var e = range(v); if (e != null) bad.Add(what + " " + e);
            }
            foreach (var p in _panels.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
            {
                Chk("Panel " + p.Name + " standby mA", p.Standby, Ranges.For(Field.PanelStandbyMa)); Chk("Panel " + p.Name + " alarm mA", p.Alarm, Ranges.For(Field.PanelAlarmMa));
                Chk("Panel " + p.Name + " NAC A", p.NacA, Ranges.Amps); Chk("Panel " + p.Name + " NAC start V", p.StartV, Ranges.StartVolts); Chk("Panel " + p.Name + " charger max Ah", p.ChargerAh, Ranges.Ah);
            }
            foreach (var l in _loads.Where(l => !string.IsNullOrWhiteSpace(l.Name) || !string.IsNullOrWhiteSpace(l.Panel)))
            {
                if (!_panels.Any(p => string.Equals((p.Name ?? "").Trim(), (l.Panel ?? "").Trim(), StringComparison.OrdinalIgnoreCase))) bad.Add("Other load " + l.Name + ": panel \"" + l.Panel + "\" is not in the panel list");
                if (!int.TryParse((l.Qty ?? "1").Trim(), out var q) || q < 1) bad.Add("Other load " + l.Name + ": quantity must be a whole number, 1 or more");
                else Chk("Other load " + l.Name + " quantity", l.Qty, Ranges.For(Field.OtherLoadQty));
                Chk("Other load " + l.Name + " standby mA", l.Standby, Ranges.For(Field.OtherLoadStandbyMa)); Chk("Other load " + l.Name + " alarm mA", l.Alarm, Ranges.For(Field.OtherLoadAlarmMa));
            }
            var unit0 = Units.LengthUnit((int)doc.Database.Insunits);
            foreach (var n in _nacs)
            {
                Chk("NAC " + n.Circuit + " allowance %", n.Allowance, Ranges.For(Field.AllowancePct));
                if (!string.IsNullOrWhiteSpace(n.Length) && !LengthUnchanged(n))
                {
                    var len = Units.ParseLength(n.Length, unit0);
                    if (len == null) bad.Add("NAC " + n.Circuit + " length: \"" + n.Length + "\" is not a length in " + unit0);
                    else { var e = Ranges.Check(Ranges.LengthField(unit0), len); if (e != null) bad.Add("NAC " + n.Circuit + " length " + e); }
                }
            }
            Chk("Standby hours", _hours.Text, v => Ranges.Check(Field.StandbyHours, v) ?? (v < Editions.MinStandbyHours ? "is below " + Fmt.N(Editions.MinStandbyHours, 0) + " h (" + Editions.Nfpa2019 + " " + Editions.HoursClause + ")" : null));
            Chk("Battery margin %", _margin.Text, v => Ranges.Check(Field.MarginPct, v) ?? (v < Editions.MinMarginPct ? "is below " + Fmt.N(Editions.MinMarginPct, 0) + "% (" + Editions.Nfpa2019 + " " + Editions.MarginClause + ")" : null));
            Chk("Spare %", _spare.Text, Ranges.For(Field.SparePct)); Chk("Default allowance %", _allow.Text, Ranges.For(Field.AllowancePct));
            if (bad.Count > 0) { AcApp.ShowAlertDialog("Not saved. These values are out of range:\n" + string.Join("\n", bad.Take(15))); Load(false); return; }
            foreach (var m in _map) { if (string.IsNullOrEmpty(m.Row)) s.Mapping.Remove(m.Block); else s.Mapping[m.Block] = m.Row; }
            foreach (var m in _other) if (!string.IsNullOrEmpty(m.Row) && !m.Block.Contains(" [layout ") && !m.Block.StartsWith("(anonymous)")) s.Mapping[m.Block] = m.Row;
            s.Panels = _panels.Where(p => !string.IsNullOrWhiteSpace(p.Name)).Select(p => new Panel { Name = p.Name.Trim(), Circuits = p.Circuits ?? "", StandbyMa = Num(p.Standby), AlarmMa = Num(p.Alarm), CurrentCitation = Cit(p.CurrentSource),
                NacRatingA = Num(p.NacA), NacStartVolts = Num(p.StartV), VoltsCitation = Cit(p.VoltsSource), MaxChargerAh = Num(p.ChargerAh) }).ToList();
            foreach (var p in s.Panels)
                p.OtherLoads = _loads.Where(l => string.Equals((l.Panel ?? "").Trim(), p.Name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(l.Name))
                    .Select(l => new OtherLoad { Name = l.Name.Trim(), Qty = int.TryParse((l.Qty ?? "1").Trim(), out var q) ? q : 1, StandbyMa = Num(l.Standby), AlarmMa = Num(l.Alarm), Citation = Cit(l.Source) }).ToList();
            var unit = Units.LengthUnit((int)doc.Database.Insunits);
            foreach (var n in _nacs)
            {
                var x = s.Nac(n.Circuit);
                // r1 m4: the grid shows the length at 1 dp; an untouched cell keeps the picked length and its route.
                if (!LengthUnchanged(n))
                {
                    var typed = Units.ParseLength(n.Length, unit);
                    x.Length = typed; x.LengthSource = typed == null ? "" : "typed"; x.RouteHandle = "";
                }
                x.Wire = n.Wire ?? ""; x.AllowancePct = Num(n.Allowance);
            }
            var st = s.Settings;
            st.CircuitTag = (_tag.Text ?? "").Trim(); st.StandbyHours = Num(_hours.Text) ?? 24; st.VoiceEvac = _voice.IsChecked == true;
            st.MarginPct = Num(_margin.Text) ?? Editions.MinMarginPct; st.SparePct = Num(_spare.Text) ?? 0;
            st.DefaultWire = _wire.SelectedItem as string ?? st.DefaultWire; st.DefaultAllowancePct = Num(_allow.Text) ?? 0;
            st.Edition = _edition.SelectedItem as string ?? Editions.Nfpa2019; st.Project = (_project.Text ?? "").Trim(); st.Designer = (_designer.Text ?? "").Trim();
            st.FilterWords = string.IsNullOrWhiteSpace(_words.Text) ? new CalcSettings().FilterWords : _words.Text;
            st.IncludeNested = _nested.IsChecked == true; st.IncludeOffFrozen = _frozen.IsChecked == true; st.IncludeXrefs = _xref.IsChecked == true;
            Palette.OwnWrite = true;
            try { Commands.SaveSetup(doc, s); } finally { Palette.OwnWrite = false; }
            Load(false);
        }

        void SaveOffice() => SaveOffice(Office.PathInUse);
        void SaveOffice(string path)
        {
            var t = new OfficeTables();
            foreach (var d in _devs.Where(d => !string.IsNullOrWhiteSpace(d.Name)))
                t.Devices.Add(new DeviceRow { Name = d.Name.Trim(), Type = (DeviceType)Math.Max(0, Array.IndexOf(Types, d.Type)), StandbyMa = Num(d.Standby), AlarmMa = Num(d.Alarm), MinVolts = Num(d.MinV), Setting = d.Setting ?? "", Citation = Cit(d.Source) });
            foreach (var part in (_batteries.Text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)) t.BatteriesAh.Add(Num(part) ?? double.NaN);
            var problems = Office.Save(t, path);
            if (problems != null) { AcApp.ShowAlertDialog("The device table was not saved:\n" + string.Join("\n", problems.Take(15))); return; }
            Load(true);
        }
    }

    /// <summary>Transient highlight of the blocks behind a row, and a zoom to them. Nothing is written to the drawing.</summary>
    internal static class Highlight
    {
        static readonly List<Entity> _shown = new List<Entity>();
        public static void Show(Dictionary<string, ObjectId> ids, List<string> keys)
        {
            var doc = AcApp.DocumentManager.MdiActiveDocument; if (doc == null) return;
            var tm = TransientManager.CurrentTransientManager;
            foreach (var e in _shown) { tm.EraseTransient(e, new IntegerCollection()); e.Dispose(); }
            _shown.Clear();
            if (keys == null || keys.Count == 0) return;
            Extents3d? ext = null;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var h in keys.Select(k => k.Split('/')[0]).Distinct())
                {
                    if (!ids.TryGetValue(h, out var id) || id.IsErased) continue;
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity; if (e == null) continue;
                    var c = (Entity)e.Clone(); c.ColorIndex = 1;
                    tm.AddTransient(c, TransientDrawingMode.Highlight, 128, new IntegerCollection());
                    _shown.Add(c);
                    try { var x = e.GeometricExtents; if (ext == null) ext = x; else { var v = ext.Value; v.AddExtents(x); ext = v; } } catch (Autodesk.AutoCAD.Runtime.Exception) { }
                }
            }
            if (ext == null) return;
            var ed = doc.Editor;
            using (var view = ed.GetCurrentView())
            {
                var mn = ext.Value.MinPoint; var mx = ext.Value.MaxPoint;
                double w = Math.Max(mx.X - mn.X, 1) * 1.6, hgt = Math.Max(mx.Y - mn.Y, 1) * 1.6;
                double ratio = view.Width / Math.Max(view.Height, 1e-9);
                if (w / hgt > ratio) hgt = w / ratio; else w = hgt * ratio;
                view.CenterPoint = new Autodesk.AutoCAD.Geometry.Point2d((mn.X + mx.X) / 2, (mn.Y + mx.Y) / 2);
                view.Width = w; view.Height = hgt;
                ed.SetCurrentView(view);
            }
        }
    }
}
