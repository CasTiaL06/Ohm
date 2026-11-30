using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class DeviceOptionsWindow : Window
{
    public DeviceOptionsWindow(PanelWindow owner, Settings settings, IEnumerable<DeviceEntry> devices, string? deviceKey = null)
    {
        Title = L.T("Customize devices", "Customize devices");
        Width = 410;
        var root = SettingsDialog.Build(this, owner);
        var body = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
        var picker = new ComboBox { DisplayMemberPath = nameof(DeviceEntry.DisplayName), Style = (Style)owner.FindResource("SettingsChoice"),
            ItemsSource = devices.DistinctBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToArray() };
        body.Children.Add(picker);
        var name = new TextBox();
        Add("Display name", name);
        var choices = new[] { new CategoryChoice(null, L.T("Automatic category", "Automatic category")) }
            .Concat(Enum.GetValues<DeviceKind>().Select(kind => new CategoryChoice(kind, L.T(kind.ToString(), kind.ToString())))).ToArray();
        var category = new ComboBox { ItemsSource = choices, DisplayMemberPath = nameof(CategoryChoice.Label) };
        Add("Device category", category);
        var icon = new ComboBox { ItemsSource = choices, DisplayMemberPath = nameof(CategoryChoice.Label) };
        Add("Device icon", icon);
        var accent = new TextBox { MaxLength = 7 };
        Add("Device accent (#RRGGBB)", accent);
        var order = new TextBox { MaxLength = 2 };
        Add("Panel position (blank for automatic)", order);
        var threshold = new Slider { Minimum = 0, Maximum = 99, TickFrequency = 1, IsSnapToTickEnabled = true,
            Style = (Style)owner.FindResource("AccentSlider") };
        var thresholdLabel = Add("Device alert threshold", threshold);
        threshold.ValueChanged += (_, _) => thresholdLabel.Text = threshold.Value == 0
            ? L.T("Use default battery threshold", "Use default battery threshold")
            : $"{L.T("Device alert threshold", "Device alert threshold")} · {(int)threshold.Value}%";
        var hidden = Flag("Hide device");
        var pinned = Flag("Pin device to panel");
        var muted = Flag("Mute device notifications");
        var excluded = Flag("Exclude from tray battery calculation");
        var taskbarExcluded = Flag("Exclude from taskbar indicator");
        var historyExcluded = Flag("Do not record battery history");
        var desktopExcluded = Flag("Exclude from desktop widget");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(SettingsDialog.Scroll(body));
        var cancel = new Button { Content = L.T("Cancel", "Cancel"), Style = (Style)owner.FindResource("OutlineButton") };
        var save = new Button { Content = L.T("Save", "Save"), Style = (Style)owner.FindResource("AccentButton"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not DeviceEntry d) return;
            var preference = settings.PreferencesFor(d.Key);
            name.Text = preference?.Name ?? "";
            name.ToolTip = d.DisplayName;
            category.SelectedItem = choices.FirstOrDefault(choice => choice.Kind == preference?.Category) ?? choices[0];
            icon.SelectedItem = choices.FirstOrDefault(choice => choice.Kind == preference?.Icon) ?? choices[0];
            accent.Text = preference?.Accent ?? "";
            order.Text = preference?.Order?.ToString() ?? "";
            threshold.Value = preference?.AlertThreshold ?? 0;
            hidden.IsChecked = preference?.Hidden == true;
            pinned.IsChecked = preference?.Pinned == true;
            muted.IsChecked = preference?.MuteNotifications == true;
            excluded.IsChecked = preference?.ExcludeFromTray == true;
            taskbarExcluded.IsChecked = preference?.ExcludeFromTaskbar == true;
            historyExcluded.IsChecked = preference?.ExcludeFromHistory == true;
            desktopExcluded.IsChecked = preference?.ExcludeFromDesktop == true;
        };
        var selected = picker.Items.Cast<DeviceEntry>().FirstOrDefault(d => string.Equals(d.Key, deviceKey, StringComparison.OrdinalIgnoreCase));
        if (selected is not null) picker.SelectedItem = selected;
        else picker.SelectedIndex = picker.Items.Count == 0 ? -1 : 0;
        save.IsEnabled = picker.Items.Count > 0;
        cancel.Click += (_, _) => DialogResult = false;
        save.Click += (_, _) =>
        {
            if (picker.SelectedItem is not DeviceEntry d) return;
            string color = accent.Text.Trim();
            if (color.Length > 0 && RowItem.DeviceAccent(color) is null)
            {
                accent.ToolTip = L.T("Enter a color like #61F2D8", "Enter a color like #61F2D8");
                accent.Focus();
                return;
            }
            int position = 0;
            if (!string.IsNullOrWhiteSpace(order.Text) && (!int.TryParse(order.Text, out position) || position is < 1 or > 99))
            {
                order.ToolTip = L.T("Enter a position from 1 to 99", "Enter a position from 1 to 99");
                order.Focus();
                return;
            }
            settings.DevicePreferences[d.Key] = new DevicePreferences
            {
                Name = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim(),
                Category = (category.SelectedItem as CategoryChoice)?.Kind,
                Icon = (icon.SelectedItem as CategoryChoice)?.Kind,
                Accent = color.Length == 0 ? null : color,
                Order = position == 0 ? null : position,
                AlertThreshold = threshold.Value > 0 ? (int)threshold.Value : null,
                Hidden = hidden.IsChecked == true, Pinned = pinned.IsChecked == true,
                MuteNotifications = muted.IsChecked == true, ExcludeFromTray = excluded.IsChecked == true,
                ExcludeFromTaskbar = taskbarExcluded.IsChecked == true,
                ExcludeFromHistory = historyExcluded.IsChecked == true,
                ExcludeFromDesktop = desktopExcluded.IsChecked == true,
            };
            DialogResult = true;
        };

        TextBlock Add(string label, UIElement control)
        {
            var caption = new TextBlock { Text = L.T(label, label), Margin = new Thickness(0, 9, 0, 4) };
            if (control is TextBox field) field.Style = (Style)owner.FindResource("SettingsField");
            if (control is ComboBox choice) choice.Style = (Style)owner.FindResource("SettingsChoice");
            System.Windows.Automation.AutomationProperties.SetName(control, caption.Text);
            body.Children.Add(caption);
            body.Children.Add(control);
            return caption;
        }

        System.Windows.Controls.Primitives.ToggleButton Flag(string label)
        {
            string caption = L.T(label, label);
            var box = SettingsDialog.Switch(owner, caption);
            var row = new DockPanel();
            DockPanel.SetDock(box, Dock.Right);
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            var card = SettingsDialog.Card(owner, row, new Thickness(10, 7, 10, 7));
            card.Margin = new Thickness(0, 4, 0, 0);
            body.Children.Add(card);
            return box;
        }
    }

    private sealed record CategoryChoice(DeviceKind? Kind, string Label);
}
