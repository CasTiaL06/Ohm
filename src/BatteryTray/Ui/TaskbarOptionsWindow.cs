using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class TaskbarOptionsWindow : Window
{
    private readonly ListBox _devices = new() { Height = 150 };
    private readonly List<(string Key, DockPanel Row, ToggleButton Visible, ToggleButton Pinned)> _deviceRows = new();
    public TaskbarIndicatorSettings? Result { get; private set; }

    public TaskbarOptionsWindow(PanelWindow owner, TaskbarIndicatorSettings options, IEnumerable<DeviceEntry> devices)
    {
        Title = L.T("Taskbar indicator", "Taskbar indicator");
        Width = 424;
        var root = SettingsDialog.Build(this, owner, autoHeight: false);
        Height = Math.Min(600, MaxHeight);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        var body = new StackPanel();
        root.Children.Add(SettingsDialog.Scroll(body));
        var enabled = Flag("Show taskbar indicator", options.Enabled);
        var pinnedOnly = Flag("Only pinned devices", options.PinnedOnly);
        var low = Flag("Color low battery red", options.UseLowColor);
        var fullscreen = Flag("Hide in fullscreen", options.HideInFullscreen);
        var inactive = Flag("Show inactive devices", options.ShowInactive);
        var unknown = Flag("Show devices without a battery reading", options.ShowUnknown);
        var icons = Flag("Show device icons", options.ShowDeviceIcons);
        var chargeIcon = Flag("Show charging symbol", options.ShowChargingIcon);
        var diagnostics = Flag("Log taskbar placement changes", options.PlacementDiagnostics);
        var placement = new ComboBox { Style = (Style)owner.FindResource("SettingsChoice"), SelectedValuePath = "Tag" };
        foreach (var (key, label) in new[] { ("auto", "Automatic placement"), ("right", "Prefer right"), ("left", "Prefer left") })
            placement.Items.Add(new ComboBoxItem { Tag = key, Content = L.T(label, label) });
        placement.SelectedValue = options.Placement;
        body.Children.Add(placement);
        var iconSize = Number("Icon size", options.IconSize, 10, 24);
        var textSize = Number("Text size", options.TextSize, 10, 22);
        var spacing = Number("Device spacing", options.Spacing, 4, 28);
        var maximum = Number("Maximum devices", options.MaximumDevices, 1, 12);
        body.Children.Add(ButtonFor("Reset category", () =>
        {
            Result = new TaskbarIndicatorSettings();
            DialogResult = true;
        }));

        var known = devices.Where(d => d.IsSupported).DistinctBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        var keys = options.Order.Concat(known.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
        body.Children.Add(new TextBlock { Text = L.T("Devices", "Devices"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 5) });
        foreach (string key in keys)
        {
            if (!known.TryGetValue(key, out var device)) continue;
            var row = new DockPanel { Margin = new Thickness(4) };
            var show = SettingsDialog.Switch(owner, device.DisplayName, !options.Hidden.Contains(key));
            show.Margin = new Thickness(8, 0, 0, 0);
            string pinned = L.T("Pinned", "Pinned");
            var pin = SettingsDialog.Switch(owner, $"{device.DisplayName} · {pinned}", options.Pinned.Contains(key));
            pin.Margin = new Thickness(0);
            DockPanel.SetDock(show, Dock.Right);
            DockPanel.SetDock(pin, Dock.Right);
            row.Children.Add(show);
            row.Children.Add(pin);
            var pinLabel = new TextBlock { Text = pinned, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(pinLabel, Dock.Right);
            row.Children.Add(pinLabel);
            row.Children.Add(new TextBlock { Text = device.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = device.DisplayName, Margin = new Thickness(0, 0, 8, 0) });
            _devices.Items.Add(row);
            _deviceRows.Add((key, row, show, pin));
        }
        _devices.BorderThickness = new Thickness(0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_devices, ScrollBarVisibility.Disabled);
        var containerStyle = new Style(typeof(ListBoxItem));
        containerStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        _devices.ItemContainerStyle = containerStyle;
        _devices.SetResourceReference(BackgroundProperty, "Card.Fill");
        _devices.SetResourceReference(ForegroundProperty, "Text.Primary");
        body.Children.Add(_devices);
        var move = new StackPanel { Orientation = Orientation.Horizontal };
        move.Children.Add(ButtonFor("Move up", () => Move(-1)));
        move.Children.Add(ButtonFor("Move down", () => Move(1)));
        body.Children.Add(move);
        var cancel = ButtonFor("Cancel", () => DialogResult = false);
        actions.Children.Add(cancel);
        var save = ButtonFor("Save", () =>
        {
            var result = new TaskbarIndicatorSettings
            {
                Enabled = On(enabled), PinnedOnly = On(pinnedOnly), UseLowColor = On(low),
                HideInFullscreen = On(fullscreen), ShowInactive = On(inactive), ShowUnknown = On(unknown),
                ShowDeviceIcons = On(icons), ShowChargingIcon = On(chargeIcon), MaximumDevices = (int)maximum.Value,
                Placement = placement.SelectedValue as string ?? "auto", PlacementDiagnostics = On(diagnostics),
                IconSize = (int)iconSize.Value, TextSize = (int)textSize.Value, Spacing = (int)spacing.Value,
                Order = _deviceRows.Select(row => row.Key).Concat(options.Order.Where(key => !known.ContainsKey(key))).ToList(),
                Hidden = new HashSet<string>(options.Hidden.Where(key => !known.ContainsKey(key)), StringComparer.OrdinalIgnoreCase),
                Pinned = new HashSet<string>(options.Pinned.Where(key => !known.ContainsKey(key)), StringComparer.OrdinalIgnoreCase),
            };
            foreach (var row in _deviceRows)
            {
                if (!On(row.Visible)) result.Hidden.Add(row.Key);
                if (On(row.Pinned)) result.Pinned.Add(row.Key);
            }
            Result = result;
            DialogResult = true;
        });
        save.IsDefault = true;
        save.Style = (Style)owner.FindResource("AccentButton");
        actions.Children.Add(save);

        ToggleButton Flag(string label, bool state)
        {
            string caption = L.T(label, label);
            var box = new ToggleButton { IsChecked = state, Style = (Style)owner.FindResource("Switch") };
            System.Windows.Automation.AutomationProperties.SetName(box, caption);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
            body.Children.Add(new Border { Style = (Style)owner.FindResource("Group"), Child = row, Padding = new Thickness(10, 7, 10, 2),
                Margin = new Thickness(0, 0, 5, 4) });
            return box;
        }

        Slider Number(string label, int value, int min, int max)
        {
            var caption = new TextBlock { Margin = new Thickness(0, 5, 0, 0) };
            string name = L.T(label, label);
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true };
            slider.Style = (Style)owner.FindResource("AccentSlider");
            caption.Text = $"{name} · {(int)slider.Value}";
            slider.ValueChanged += (_, _) => caption.Text = $"{name} · {(int)slider.Value}";
            System.Windows.Automation.AutomationProperties.SetName(slider, name);
            body.Children.Add(caption);
            body.Children.Add(slider);
            return slider;
        }
    }

    private void Move(int step)
    {
        int from = _devices.SelectedIndex, to = from + step;
        if (from < 0 || to < 0 || to >= _deviceRows.Count) return;
        var row = _deviceRows[from];
        _deviceRows.RemoveAt(from);
        _deviceRows.Insert(to, row);
        _devices.Items.RemoveAt(from);
        _devices.Items.Insert(to, row.Row);
        _devices.SelectedIndex = to;
    }

    private static bool On(ToggleButton box) => box.IsChecked == true;

    private Button ButtonFor(string label, Action action)
    {
        var button = new Button { Content = L.T(label, label), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 4, 6, 0) };
        button.Style = (Style)Owner.FindResource("OutlineButton");
        button.Click += (_, _) => action();
        return button;
    }
}
