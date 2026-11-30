using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class DesktopBatteryWindow : Window
{
    private readonly Settings _settings;
    private readonly WrapPanel _rows = new();
    private readonly DispatcherTimer _visibilityCheck = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private static readonly TaskbarIndicatorSettings Selection = new() { MaximumDevices = 12 };
    private IReadOnlyList<TaskbarDevice> _previous = Array.Empty<TaskbarDevice>();
    private bool _closed;
    private bool _reposition;

    public DesktopBatteryWindow(Settings settings)
    {
        _settings = settings;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = false;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        var card = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 10, 7), Child = _rows };
        card.SetResourceReference(Border.BackgroundProperty, "Window.Tint");
        Content = card;
        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true, clickThrough: _settings.DesktopWidgetClickThrough);
        _visibilityCheck.Tick += (_, _) => UpdateVisibility();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PlaceAgain);
        Closed += (_, _) =>
        {
            _closed = true;
            _visibilityCheck.Stop();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        };
        MouseLeftButtonDown += (_, _) =>
        {
            if (_settings.DesktopWidgetLocked || _settings.DesktopWidgetClickThrough) return;
            DragMove();
            var rect = Native.WindowRect(this);
            _settings.DesktopWidgetX = rect.Left;
            _settings.DesktopWidgetY = rect.Top;
            _settings.Save();
        };
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(PlaceAgain);

    private void PlaceAgain()
    {
        _reposition = true;
        UpdateVisibility();
    }

    internal static IReadOnlyList<TaskbarDevice> SelectRows(IEnumerable<DeviceEntry> devices, Settings settings) =>
        TaskbarIndicator.Select(devices, Selection, settings.LowBatteryThreshold, DateTime.UtcNow, settings, desktop: true);

    public void Update(IReadOnlyList<TaskbarDevice> rows, bool optionsChanged)
    {
        if (optionsChanged)
        {
            Topmost = _settings.DesktopWidgetTopmost;
            Opacity = _settings.DesktopWidgetOpacity / 100d;
            _rows.LayoutTransform = new ScaleTransform(_settings.DesktopWidgetScale / 100d, _settings.DesktopWidgetScale / 100d);
            _rows.Orientation = _settings.DesktopWidgetVertical ? Orientation.Vertical : Orientation.Horizontal;
            if (new WindowInteropHelper(this).Handle != IntPtr.Zero)
                Native.MakeToolWindow(this, noActivate: true, clickThrough: _settings.DesktopWidgetClickThrough);
        }
        if (optionsChanged || !_previous.SequenceEqual(rows))
        {
            _rows.Children.Clear();
            foreach (var row in rows)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 3, 5, 3), ToolTip = row.Name };
                var icon = new System.Windows.Shapes.Path { Width = 20, Height = 20, Data = Icons.For(row.Kind) };
                icon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Text.Secondary");
                item.Children.Add(new Viewbox { Width = 16, Height = 16, Child = icon });
                string value = row.Percent is int p ? $"{p}%" : "—";
                var number = new TextBlock { Text = row.Charging ? $"⚡ {value}" : value, Margin = new Thickness(6, 0, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left, FontWeight = FontWeights.SemiBold };
                number.SetResourceReference(TextBlock.ForegroundProperty, row.Charging ? "Charge.Light" : row.Low ? "Level.Alert" : "Text.Primary");
                item.Children.Add(number);
                _rows.Children.Add(item);
            }
            _previous = rows;
            _reposition = true;
        }
        if (_settings.DesktopWidgetHideFullscreen && rows.Count > 0) _visibilityCheck.Start();
        else _visibilityCheck.Stop();
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (_closed) return;
        if (_previous.Count == 0 || (_settings.DesktopWidgetHideFullscreen && Native.ForegroundIsFullscreen()))
        {
            if (IsVisible) Hide();
            return;
        }
        if (!_reposition && IsVisible) return;
        _reposition = false;
        new WindowInteropHelper(this).EnsureHandle();
        var work = _settings.DesktopWidgetX is int x && _settings.DesktopWidgetY is int y
            ? Native.MonitorAt(x, y).Work : Native.PrimaryWorkArea();
        var dpi = VisualTreeHelper.GetDpi(this);
        MaxWidth = Math.Max(1, work.Width / dpi.DpiScaleX);
        MaxHeight = Math.Max(1, work.Height / dpi.DpiScaleY);
        var content = (FrameworkElement)Content;
        content.Measure(new Size(MaxWidth, MaxHeight));
        int width = (int)Math.Ceiling(content.DesiredSize.Width * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(content.DesiredSize.Height * dpi.DpiScaleY);
        int left = Math.Clamp(_settings.DesktopWidgetX ?? work.Left + 20, work.Left, Math.Max(work.Left, work.Right - width));
        int top = Math.Clamp(_settings.DesktopWidgetY ?? work.Bottom - height - 20, work.Top, Math.Max(work.Top, work.Bottom - height));
        Native.MoveWindowTo(this, left, top);
        if (!IsVisible) Show();
    }
}
