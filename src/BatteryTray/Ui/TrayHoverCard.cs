using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal sealed class TrayHoverCard : Window
{
    private readonly StackPanel _body = new();

    public TrayHoverCard()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 232;
        SizeToContent = SizeToContent.Height;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 12;
        SetResourceReference(ForegroundProperty, "Text.Primary");
        var frame = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 8, 11, 8),
            BorderThickness = new Thickness(1), Child = _body };
        frame.SetResourceReference(Border.BackgroundProperty, "Settings.PopupSurface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Divider");
        Content = frame;
        SourceInitialized += (_, _) => Native.MakeToolWindow(this, noActivate: true, clickThrough: true);
    }

    public void ShowAt(Native.PixelRect icon, IReadOnlyList<DeviceRowView> rows)
    {
        _body.Children.Clear();
        var heading = new TextBlock { Text = AppInfo.Name, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 5) };
        _body.Children.Add(heading);
        if (rows.Count == 0)
            _body.Children.Add(Caption(L.T("Nenhum aparelho com bateria", "No device with battery")));
        foreach (var row in rows.Take(3))
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            string value = row.ValueKind switch
            {
                ValueKind.Percent => L.Code == "tr" ? $"%{row.Percent}" : $"{row.Percent}%",
                ValueKind.Band => row.BandLabel,
                _ => L.T("no cabo", "wired"),
            };
            var reading = new TextBlock { Text = row.IsCharging ? $"⚡ {value}" : value, Margin = new Thickness(8, 0, 0, 0),
                FontWeight = FontWeights.SemiBold };
            reading.SetResourceReference(TextBlock.ForegroundProperty,
                row.IsStale ? "Text.Secondary" : row.IsCharging ? "Charge.Light" : row.IsLow ? "Level.Alert" : "Text.Primary");
            DockPanel.SetDock(reading, Dock.Right);
            line.Children.Add(reading);
            line.Children.Add(new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            _body.Children.Add(line);
        }
        if (rows.Count > 3) _body.Children.Add(Caption(L.T($"+{rows.Count - 3} outros", $"+{rows.Count - 3} more")));

        var work = Native.MonitorAt((icon.Left + icon.Right) / 2, (icon.Top + icon.Bottom) / 2).Work;
        if (work.Width <= 0 || work.Height <= 0) return;
        new WindowInteropHelper(this).EnsureHandle();
        if (!IsVisible) Native.MoveWindowTo(this, work.Left, work.Top);
        var dpi = VisualTreeHelper.GetDpi(this);
        double width = Math.Min(Width, work.Width / dpi.DpiScaleX);
        MaxWidth = width;
        MaxHeight = work.Height / dpi.DpiScaleY;
        ((UIElement)Content).Measure(new Size(width, MaxHeight));
        int widthPx = (int)Math.Round(width * dpi.DpiScaleX);
        int heightPx = Math.Min(work.Height, (int)Math.Ceiling(((UIElement)Content).DesiredSize.Height * dpi.DpiScaleY));
        int gap = (int)Math.Ceiling(6 * dpi.DpiScaleY);
        int x = Math.Clamp((icon.Left + icon.Right - widthPx) / 2, work.Left, Math.Max(work.Left, work.Right - widthPx));
        int y = icon.Top - gap - heightPx;
        if (y < work.Top) y = icon.Bottom + gap;
        y = Math.Clamp(y, work.Top, work.Bottom - heightPx);
        Native.PlaceWindow(this, new Native.PixelRect(x, y, x + widthPx, y + heightPx));
        if (!IsVisible) Show();
    }

    private static TextBlock Caption(string text)
    {
        var caption = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Text.Secondary");
        return caption;
    }
}
