using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

internal static class SettingsDialog
{
    public static DockPanel Build(Window dialog, PanelWindow owner, bool autoHeight = true)
    {
        dialog.Owner = owner;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        dialog.WindowStyle = WindowStyle.None;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.AllowsTransparency = true;
        dialog.ShowInTaskbar = false;
        dialog.Background = Brushes.Transparent;
        dialog.FontFamily = owner.FontFamily;
        dialog.FontSize = owner.FontSize;
        dialog.UseLayoutRounding = true;
        dialog.MaxHeight = Math.Max(240, owner.MaxHeight - 24);
        if (owner.ActualWidth > 0)
            dialog.Width = Math.Min(dialog.Width, owner.ActualWidth);
        if (autoHeight) dialog.SizeToContent = SizeToContent.Height;
        dialog.SetResourceReference(Control.ForegroundProperty, "Text.Primary");

        var root = new DockPanel { Margin = new Thickness(16) };
        var surface = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = root };
        surface.SetResourceReference(Border.BackgroundProperty, "Settings.DialogSurface");
        surface.SetResourceReference(Border.BorderBrushProperty, "Divider");
        dialog.Content = surface;
        // Opaque surface (nothing behind may show through), dimmed panel behind, short fade/scale-in.
        surface.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, 1);
        surface.RenderTransform = scale;
        if (Motion.Enabled)
        {
            surface.Opacity = 0;
            scale.ScaleX = scale.ScaleY = 0.97;
        }
        dialog.Loaded += (_, _) =>
        {
            owner.DimBehindDialog(true);
            if (!Motion.Enabled) return;
            Motion.Run(surface, UIElement.OpacityProperty, 0, 1, 90, Motion.Out); // short: two texts on top of each other are hard to look at
            Motion.Run(scale, ScaleTransform.ScaleXProperty, 0.97, 1, 170, Motion.Out);
            Motion.Run(scale, ScaleTransform.ScaleYProperty, 0.97, 1, 170, Motion.Out);
        };
        // Leaving: dialog and dimming fade together, then the window really closes. WPF forgets DialogResult when a
        // close is cancelled, so it is kept here; a second close during the fade changes nothing.
        bool leaving = false, faded = false, closed = false;
        dialog.Closing += (_, e) =>
        {
            if (faded || !Motion.Enabled || !dialog.IsVisible) return;
            e.Cancel = true;
            if (leaving) return;
            leaving = true;
            bool? result = dialog.DialogResult;
            surface.IsHitTestVisible = false;
            owner.DimBehindDialog(false);
            Motion.Run(surface, UIElement.OpacityProperty, null, 0, 110, Motion.Out, () =>
            {
                faded = true;
                if (closed) return; // Ohm itself is closing and did not wait
                if (result is bool value) dialog.DialogResult = value;
                else dialog.Close();
            });
        };
        dialog.Closed += (_, _) =>
        {
            closed = true;
            owner.DimBehindDialog(false);
        };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        string closeLabel = L.T("Close", "Close");
        var close = new Button { Content = "×", FontSize = 20, Style = (Style)owner.FindResource("PanelAction"),
            ToolTip = closeLabel, IsCancel = true, Focusable = true, Margin = new Thickness(8, 0, 0, 0) };
        close.SetResourceReference(Control.ForegroundProperty, "Text.Primary");   // a button does not inherit it: the cross was black on dark
        System.Windows.Automation.AutomationProperties.SetName(close, closeLabel);
        close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        var title = new TextBlock { Text = dialog.Title, FontSize = 19, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        title.MouseLeftButtonDown += (_, _) => dialog.DragMove();
        header.Children.Add(title);
        return root;
    }

    public static Border Card(PanelWindow owner, UIElement content, Thickness padding) =>
        new() { Child = content, Padding = padding, Style = (Style)owner.FindResource("Group") };

    public static ToggleButton Switch(PanelWindow owner, string caption, bool state = false)
    {
        var toggle = new ToggleButton { IsChecked = state, Style = (Style)owner.FindResource("Switch"), Focusable = true };
        System.Windows.Automation.AutomationProperties.SetName(toggle, caption);
        return toggle;
    }

    public static ScrollViewer Scroll(UIElement body) =>
        new() { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
}
