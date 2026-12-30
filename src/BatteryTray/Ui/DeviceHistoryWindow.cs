using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class DeviceHistoryWindow : Window
{
    private readonly BatteryChart _chart = new() { Height = 145, Margin = new Thickness(0, 10, 0, 8) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
    private readonly TextBlock _sessions = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    private readonly BatteryRates? _rates;   // the ones of the panel, so that both say the same time left
    private DeviceHistory? _history;
    private int _days = 1;
    private bool _closed;

    public DeviceHistoryWindow(PanelWindow owner, string name, DeviceEntry device, Settings settings, Func<Task<DeviceHistory>> load, BatteryRates? rates)
    {
        _rates = rates;
        Title = name;
        Width = 432;
        var root = SettingsDialog.Build(this, owner);
        var body = new StackPanel();
        root.Children.Add(SettingsDialog.Scroll(body));
        var status = device.EffectivePercent is int percent ? $"{percent}%" : T("No data right now.");
        string transport = Known.OriginLabel(device.Origin);
        var statusRow = new DockPanel();
        if (device.EffectivePercent is int copyPercent)
        {
            var copy = new Button { Content = T("Copy battery percentage"), Style = (Style)owner.FindResource("OutlineButton"),
                Margin = new Thickness(8, 0, 0, 0) };
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText($"{copyPercent}%"); }
                catch (Exception ex) { Log.Error("CopyBatteryPercentage", ex); }
            };
            DockPanel.SetDock(copy, Dock.Right);
            statusRow.Children.Add(copy);
        }
        statusRow.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(transport) ? status : $"{transport} · {status}",
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        var statusCard = SettingsDialog.Card(owner, statusRow, new Thickness(11, 8, 11, 8));
        statusCard.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(statusCard);
        bool recording = settings.HistoryEnabled && settings.PreferencesFor(device.Key)?.ExcludeFromHistory != true;
        var chartBody = new StackPanel();
        if (!recording) chartBody.Children.Add(new TextBlock { Text = T("Battery history recording is off."), Margin = new Thickness(0, 0, 0, 8),
            Style = (Style)owner.FindResource("Caption") });

        var periods = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (days, label) in new[] { (1, "24 hours"), (7, "7 days"), (30, "30 days") })
        {
            var button = new RadioButton { GroupName = "HistoryPeriod", Content = T(label), IsChecked = days == 1,
                Style = (Style)owner.FindResource("Segment"), Margin = new Thickness(0, 0, 2, 0) };
            button.Checked += (_, _) => { _days = days; Render(device); };
            periods.Children.Add(button);
        }
        chartBody.Children.Add(new Border { Style = (Style)owner.FindResource("SegmentTrack"), Child = periods });
        chartBody.Children.Add(_chart);
        // Dots in the colors of the chart: the accent color can be any, so no color is named.
        var legend = new WrapPanel();
        foreach (var (color, label) in new[] { ("Accent.Text", "Usage"), ("Charge.Light", "Charging"), ("Text.Secondary", "Unknown") })
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, color);
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
            item.Children.Add(dot);
            item.Children.Add(new TextBlock { Text = T(label), Style = (Style)owner.FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(item);
        }
        chartBody.Children.Add(legend);
        body.Children.Add(SettingsDialog.Card(owner, chartBody, new Thickness(12)));
        var stats = new StackPanel();
        stats.Children.Add(_summary);
        stats.Children.Add(_sessions);
        var statsCard = SettingsDialog.Card(owner, stats, new Thickness(12));
        statsCard.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(statsCard);
        _summary.Text = T("Loading battery history…");
        var loading = Start(load);
        if (loading.IsCompletedSuccessfully)
        {
            _history = loading.Result;
            Render(device); // before the first layout, so the window does not grow after it appeared
        }
        Closed += (_, _) => _closed = true;
        Loaded += async (_, _) =>
        {
            if (_history is not null) return;
            try
            {
                _history = await loading;
                if (!_closed) Render(device);
            }
            catch (Exception ex)
            {
                Log.Error("ReadHistory", ex);
                if (!_closed) _summary.Text = T("Battery history could not be loaded.");
            }
        };
    }

    private static async Task<DeviceHistory> Start(Func<Task<DeviceHistory>> load) => await load();

    private void Render(DeviceEntry device)
    {
        if (_history is not { } history) return;
        var now = DateTime.UtcNow;
        var start = now.AddDays(-_days);
        var samples = history.Samples.Where(sample => sample.At >= start && sample.At <= now).ToArray();
        _chart.Update(samples, start, now);
        var lastCharge = history.Samples.LastOrDefault(sample => sample.Charging == true)?.At;
        var lastReading = device.LastSuccessfulReadingUtc(history.LastReading);
        // Only what is known: a row with a dash says nothing.
        var lines = new List<string>();
        if (_rates is { } rates && PanelView.Remaining(PanelView.Row(device, 0, now), rates) is { Length: > 0 } remaining)
            lines.Add(char.ToUpper(remaining[0]) + remaining[1..]);
        if (BatteryHistory.Rate(samples, false) is { } usage) lines.Add($"{T("Average consumption")} · {usage:0.0}{T("% / h")}");
        if (lines.Count == 0) lines.Add(T("Collecting more data"));
        if (samples.Length > 0)
            lines.Add($"{T("Minimum / maximum")} · {samples.Min(sample => sample.Percent)}% / {samples.Max(sample => sample.Percent)}%");
        if (lastReading is not null) lines.Add($"{T("Last successful reading")} · {Date(lastReading)}");
        if (lastCharge is not null) lines.Add($"{T("Last observed charge")} · {Date(lastCharge)}");
        if (history.LastConnection is not null) lines.Add($"{T("Last detected connection")} · {Date(history.LastConnection)}");
        _summary.Text = string.Join(Environment.NewLine, lines);

        var sessions = new List<string>();
        for (int first = 0; first < samples.Length;)
        {
            int last = first;
            while (last + 1 < samples.Length && BatteryHistory.SameSession(samples[last], samples[last + 1])) last++;
            if (last > first && samples[first].Charging is bool isCharging)
                sessions.Add($"{T(isCharging ? "Charging session" : "Usage session")} · {Date(samples[first].At)} · {samples[first].Percent}% → {samples[last].Percent}%");
            first = last + 1;
        }
        _sessions.Text = sessions.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, sessions.TakeLast(6).Reverse());
    }

    private static string Date(DateTime? utc) => utc?.ToLocalTime().ToString("g") ?? "—";
    private static string T(string label) => L.T(label, label);

    private sealed class BatteryChart : FrameworkElement
    {
        private IReadOnlyList<BatterySample> _samples = Array.Empty<BatterySample>();
        private DateTime _from, _to;

        public void Update(IReadOnlyList<BatterySample> samples, DateTime from, DateTime to)
        {
            _samples = samples;
            _from = from;
            _to = to;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            const double left = 27;
            double width = Math.Max(1, ActualWidth - left - 4);
            double plotHeight = Math.Max(1, ActualHeight - 16);
            var divider = (Brush)FindResource("Divider");
            var text = (Brush)FindResource("Text.Secondary");
            var grid = new Pen(divider, 1);
            var dpi = VisualTreeHelper.GetDpi(this);
            for (int percent = 0; percent <= 100; percent += 25)
            {
                double y = 8 + (100 - percent) * plotHeight / 100;
                dc.DrawLine(grid, new Point(left, y), new Point(left + width, y));
                dc.DrawText(new FormattedText($"{percent}%", System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, text, dpi.PixelsPerDip), new Point(0, y - 5));
            }
            if (_samples.Count == 0) return;
            Point Plot(BatterySample sample) => new(left + (sample.At - _from).TotalSeconds /
                (_to - _from).TotalSeconds * width, 8 + (100 - sample.Percent) * plotHeight / 100);
            var activity = (Brush)FindResource("Accent.Text");
            var charge = (Brush)FindResource("Charge.Light");
            foreach (bool? mode in new bool?[] { false, true, null })
            {
                var ink = mode == true ? charge : mode == false ? activity : text;
                var path = new StreamGeometry();
                using (var figure = path.Open())
                {
                    for (int i = 0; i < _samples.Count; i++)
                    {
                        var sample = _samples[i];
                        if (sample.Charging != mode) continue;
                        var point = Plot(sample);
                        if (i > 0 && BatteryHistory.SameSession(_samples[i - 1], sample))
                        {
                            figure.BeginFigure(Plot(_samples[i - 1]), false, false);
                            figure.LineTo(point, true, false);
                        }
                        else if (i == _samples.Count - 1 || !BatteryHistory.SameSession(sample, _samples[i + 1]))
                            dc.DrawEllipse(ink, null, point, 2, 2);
                    }
                }
                path.Freeze();
                dc.DrawGeometry(null, new Pen(ink, 2), path);
            }
        }
    }
}
