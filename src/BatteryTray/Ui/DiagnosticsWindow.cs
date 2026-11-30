using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class DiagnosticsWindow : Window
{
    public DiagnosticsWindow(PanelWindow owner, IEnumerable<DeviceEntry> devices)
    {
        Title = L.T("Device diagnostics", "Device diagnostics");
        Width = 490;
        var root = SettingsDialog.Build(this, owner, autoHeight: false);
        Height = Math.Min(420, MaxHeight);
        var picker = new ComboBox { DisplayMemberPath = nameof(DeviceEntry.DisplayName), ItemsSource = devices.ToList(),
            Style = (Style)owner.FindResource("SettingsChoice"), Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(picker, Dock.Top);
        root.Children.Add(picker);
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        var report = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            Style = (Style)owner.FindResource("SettingsField"), Padding = new Thickness(12),
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(report);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is DeviceEntry device) report.Text = DeviceDiagnostics.Describe(device);
        };
        picker.SelectedIndex = picker.Items.Count > 0 ? 0 : -1;

        Add("Copy report", () => Clipboard.SetText(report.Text));
        Add("Save report", () =>
        {
            var picker = new Microsoft.Win32.SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = "Ohm-diagnostics.txt" };
            if (picker.ShowDialog(this) == true) File.WriteAllText(picker.FileName, report.Text);
        });
        Add("Export taskbar log", () =>
        {
            var save = new Microsoft.Win32.SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = "Ohm-taskbar-log.txt" };
            if (save.ShowDialog(this) == true) File.WriteAllText(save.FileName, Log.ExportTaskbar());
        });

        void Add(string label, Action action)
        {
            var button = new Button { Content = L.T(label, label), Style = (Style)owner.FindResource("OutlineButton"),
                Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex)
                {
                    Log.Error("DeviceDiagnostics", ex);
                    MessageBox.Show(this, L.T("Could not save or copy the report.", "Could not save or copy the report."));
                }
            };
            actions.Children.Add(button);
        }
    }
}
