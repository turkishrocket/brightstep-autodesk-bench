using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FireTruckTurning.Core;

namespace FireTruckTurning.AutoCAD
{
    /// <summary>The vehicle form: the fields of the department's turning sheet, a live check of the computed radii against
    /// the sheet's own values, and the library (one JSON file per user). Save is possible only without a Check.</summary>
    internal sealed class VehicleForm : Window
    {
        sealed class Row { public string Key; public TextBox Box; public ComboBox Unit; }

        readonly List<Row> _rows = new List<Row>();
        readonly TextBox _name = new TextBox(), _source = new TextBox();
        readonly ComboBox _library = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
        readonly RadioButton _byCurb = new RadioButton { Content = "Curb-to-curb radius drives the turn (the value reviewers check)", IsChecked = true };
        readonly RadioButton _byAngle = new RadioButton { Content = "Tire angle drives the turn" };
        readonly TextBlock _result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        readonly Button _save = new Button { Content = "Save and use", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        readonly bool _metric;
        List<Vehicle> _lib;
        Vehicle _picked;

        public static Vehicle Show(Vehicle start, bool metric)
        {
            var f = new VehicleForm(start, metric);
            Autodesk.AutoCAD.ApplicationServices.Application.ShowModalWindow(f);
            return f._picked;
        }

        VehicleForm(Vehicle start, bool metric)
        {
            _metric = metric;
            Title = "Fire truck: your department's turning sheet";
            Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            Background = Brushes.White;
            var root = new StackPanel { Margin = new Thickness(14) };
            _lib = Commands.LoadLibrary(out string problem);
            root.Children.Add(new TextBlock { Text = "Vehicle library", FontWeight = FontWeights.SemiBold });
            _library.Items.Add("New vehicle (starts from the example)");
            foreach (var v in _lib) _library.Items.Add(v.Name);
            _library.SelectionChanged += (s, e) => Load(_library.SelectedIndex <= 0 ? Vehicle.Example() : _lib[_library.SelectedIndex - 1]);
            root.Children.Add(_library);
            if (problem != null) root.Children.Add(new TextBlock { Text = problem, Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap });

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            void AddRow(string label, UIElement a, UIElement b = null)
            {
                int r = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 6, 2) };
                Grid.SetRow(l, r); grid.Children.Add(l);
                if (a is FrameworkElement fa) fa.Margin = new Thickness(0, 2, 4, 2);
                Grid.SetRow(a, r); Grid.SetColumn(a, 1); if (b == null) Grid.SetColumnSpan(a, 2); grid.Children.Add(a);
                if (b != null) { Grid.SetRow(b, r); Grid.SetColumn(b, 2); grid.Children.Add(b); }
            }
            AddRow("Name", _name);
            AddRow("Source (printed in the table)", _source);
            foreach (var (key, label) in new[] {
                ("wheelbase", "Wheelbase"), ("frontOverhang", "Front overhang (axle to bumper face)"), ("rearOverhang", "Rear overhang"),
                ("bodyWidth", "Body width (widest, bumper included)"), ("frontTireWidth", "Front tire width, outside to outside"),
                ("rearTireWidth", "Rear tire width, outside to outside"), ("curbLeft", "Curb-to-curb radius, left"), ("curbRight", "Curb-to-curb radius, right"),
                ("angleLeft", "Outside tire turn angle, left (°)"), ("angleRight", "Outside tire turn angle, right (°)"),
                ("wallLeft", "Wall-to-wall radius, left (optional)"), ("wallRight", "Wall-to-wall radius, right (optional)") })
                AddField(AddRow, key, label);
            root.Children.Add(grid);
            root.Children.Add(_byCurb); root.Children.Add(_byAngle);

            var more = new Expander { Header = "Details", Margin = new Thickness(0, 6, 0, 0) };
            var g2 = grid; grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            foreach (var (key, label) in new[] {
                ("frontTrack", "Front track, tire center to center (empty = tire width - 12 in)"), ("tireLength", "Tire footprint length (empty = 40 in)"),
                ("rearTireSetWidth", "Rear tire set width per side (empty = 24 in)"), ("rearAxleSpacing", "Rear axle spacing, tandem (empty = 54 in; 0 = single)") })
                AddField(AddRow, key, label);
            more.Content = grid;
            root.Children.Add(more);
            root.Children.Add(_result);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            _save.Click += (s, e) => Save();
            buttons.Children.Add(_save); buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;
            _byCurb.Checked += (s, e) => Refresh(); _byAngle.Checked += (s, e) => Refresh();
            _name.TextChanged += (s, e) => Refresh();

            int idx = start == null ? -1 : _lib.FindIndex(x => x.Name == start.Name);
            _library.SelectedIndex = idx >= 0 ? idx + 1 : 0;
            if (idx < 0 && start != null) Load(start);
        }

        void AddField(Action<string, UIElement, UIElement> addRow, string key, string label)
        {
            var row = new Row { Key = key, Box = new TextBox() };
            row.Box.TextChanged += (s, e) => Refresh();
            if (!key.StartsWith("angle", StringComparison.Ordinal))
            {
                row.Unit = new ComboBox();
                foreach (var w in Units.LengthWords) row.Unit.Items.Add(w);
                row.Unit.SelectedItem = "in";
                row.Unit.SelectionChanged += (s, e) => Refresh();
            }
            _rows.Add(row);
            addRow(label, row.Box, row.Unit);
        }

        bool _loading;
        void Load(Vehicle v)
        {
            _loading = true;
            var m = v.ToMap();
            _name.Text = v.Name; _source.Text = v.Source;
            foreach (var r in _rows)
            {
                string s = m.TryGetValue(r.Key, out var x) ? x : "";
                if (r.Unit == null) { r.Box.Text = s; continue; }
                if (Length.TryParse(s, out var len) && len.IsSet) { r.Box.Text = len.Value.ToString("0.###", CultureInfo.InvariantCulture); r.Unit.SelectedItem = len.Unit; }
                else { r.Box.Text = ""; r.Unit.SelectedItem = r.Key.StartsWith("curb", StringComparison.Ordinal) || r.Key.StartsWith("wall", StringComparison.Ordinal) ? (_metric ? "m" : "ft") : (_metric ? "mm" : "in"); }
            }
            _byAngle.IsChecked = v.Drive == "angle"; _byCurb.IsChecked = v.Drive != "angle";
            _loading = false;
            Refresh();
        }

        /// <summary>Reads the form. Null when a field is not a number.</summary>
        Vehicle Read(List<string> errors)
        {
            var m = new Dictionary<string, string> { ["name"] = _name.Text.Trim(), ["source"] = _source.Text.Trim(), ["drive"] = _byAngle.IsChecked == true ? "angle" : "curb" };
            foreach (var r in _rows)
            {
                string t = r.Box.Text.Trim();
                if (t.Length == 0) { m[r.Key] = ""; continue; }
                if (!double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double d) || t.Length > 20)
                { errors.Add("\"" + t + "\" is not a number (use a point for decimals)."); m[r.Key] = ""; continue; }
                m[r.Key] = r.Unit == null ? d.ToString("0.###", CultureInfo.InvariantCulture) : d.ToString("0.####", CultureInfo.InvariantCulture) + " " + (string)r.Unit.SelectedItem;
            }
            return Vehicle.FromMap(m, errors);
        }

        void Refresh()
        {
            if (_loading) return;
            var errors = new List<string>();
            var v = Read(errors);
            var checks = new List<CheckLine>();
            Truck t = v == null ? null : VehicleCheck.Derive(v, checks);
            if (string.IsNullOrWhiteSpace(_name.Text)) errors.Add("Give the vehicle a name.");
            _result.Inlines.Clear();
            if (t != null)
            {
                string L(double ft) => Units.Show(ft, _metric);
                _result.Inlines.Add(new System.Windows.Documents.Run(
                    "Computed (left / right): curb-to-curb " + L(t.CurbToCurb(true)) + " / " + L(t.CurbToCurb(false)) +
                    ", wall-to-wall " + L(t.WallToWall(true)) + " / " + L(t.WallToWall(false)) +
                    ", inside " + L(t.Inside(true)) + " / " + L(t.Inside(false)) + ".\n"));
            }
            foreach (var e in errors) _result.Inlines.Add(new System.Windows.Documents.Run("Check: " + e + "\n") { Foreground = Brushes.DarkRed });
            foreach (var c in checks) _result.Inlines.Add(new System.Windows.Documents.Run(c + "\n") { Foreground = c.Blocks ? Brushes.DarkRed : new SolidColorBrush(Color.FromRgb(0x8a, 0x5a, 0x00)) });
            _save.IsEnabled = t != null && errors.Count == 0;
        }

        void Save()
        {
            var errors = new List<string>();
            var v = Read(errors);
            if (v == null || errors.Count > 0 || VehicleCheck.Derive(v, new List<CheckLine>()) == null) return;
            _lib.RemoveAll(x => x.Name == v.Name);
            _lib.Add(v);
            try { Commands.SaveLibrary(_lib); }
            catch (System.Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            { MessageBox.Show(this, "The vehicle is used for this session but could not be saved to " + Commands.LibraryPath + ": " + ex.Message); }
            _picked = v;
            DialogResult = true;
        }
    }
}
