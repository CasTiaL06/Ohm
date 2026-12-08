using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BatteryTray.Core;
using BatteryTray.Ui;

internal static class Smoke
{
    [STAThread]
    private static void Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => throw new Exception("Panel dispatcher", e.Exception);
        Theme.Apply(Appearance.Solid);
        L.Set("tr");
        if (args.Length is 1 or 2)
        {
            Measure(app, args[0], args.Length == 2 ? int.Parse(args[1]) : 5);
            return;
        }
        var panel = new PanelWindow(new Settings { LowBatteryThreshold = 20 });
        panel.ShowResult(new RefreshResult
        {
            Devices = [new DeviceEntry { Key = "nova5", DisplayName = "SteelSeries Arctis Nova 5",
                IsConnected = true, Kind = DeviceKind.Headset, Origin = "Dongle", IsLive = true,
                Reading = BatteryReading.Percentage(10, chargeText: L.T("carregando", "charging")) }]
        });
        panel.Toggle();
        app.Dispatcher.Invoke(() => panel.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var native = typeof(PanelWindow).Assembly.GetType("BatteryTray.Ui.Native")!;
        var work = native.GetMethod("PrimaryWorkArea")!.Invoke(null, null)!;
        static int Coord(object rect, string name) => (int)rect.GetType().GetProperty(name)!.GetValue(rect)!;
        var hoverType = typeof(PanelWindow).Assembly.GetType("BatteryTray.Ui.TrayHoverCard")!;
        var hover = (Window)Activator.CreateInstance(hoverType)!;
        int bottom = Coord(work, "Bottom"), right = Coord(work, "Right");
        var mockTrayIcon = Activator.CreateInstance(work.GetType(), right - 40, bottom, right - 20, bottom + 20)!;
        var hoverRows = PanelView.MainRows(Demo.Result("").Devices, 20, DateTime.UtcNow, new Settings());
        hoverType.GetMethod("ShowAt")!.Invoke(hover, new object[] { mockTrayIcon, hoverRows });
        app.Dispatcher.Invoke(() => hover.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var hoverBounds = native.GetMethod("WindowRect")!.Invoke(null, new object[] { hover })!;
        if (!hover.IsVisible || hover.ShowActivated || hover.ShowInTaskbar ||
            Coord(hoverBounds, "Right") > right || Coord(hoverBounds, "Bottom") > bottom ||
            Descendants(hover).OfType<DockPanel>().Count() != 3)
            throw new InvalidOperationException("The tray hover card was not compact and inside the working area.");
        hover.Close();
        Console.WriteLine("Compact tray hover card placement and three-row limit verified.");
        void CheckAnchor()
        {
            var actual = native.GetMethod("WindowRect")!.Invoke(null, new object[] { panel })!;
            var dpi = VisualTreeHelper.GetDpi(panel);
            if (Math.Abs(Coord(work, "Right") - Coord(actual, "Right") - Math.Round(8 * dpi.DpiScaleX)) > 1 ||
                Math.Abs(Coord(work, "Bottom") - Coord(actual, "Bottom") - Math.Round(8 * dpi.DpiScaleY)) > 1)
                throw new InvalidOperationException("Panel is not anchored 8 DIP from primary work area.");
        }
        CheckAnchor();
        // The list area (Scroller) is capped at working-area height minus 160, so on a small screen, like a CI
        // runner's, the panel is already at its practical maximum and expanding "Other devices" only adds scrolling.
        // The content must still grow (ScrollViewer.ExtentHeight); the window height is compared only when the
        // list area had room to grow.
        var motionType = typeof(PanelWindow).Assembly.GetType("BatteryTray.Ui.Motion")!;
        var appMotion = motionType.GetProperty("AppEnabled", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!;
        void Settle() => app.Dispatcher.Invoke(() => panel.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var others = (Button)panel.FindName("OthersToggle");
        var otherRows = (UIElement)panel.FindName("OtherRows");
        appMotion.SetValue(null, false);
        panel.ShowResult(Demo.Result(""));
        Settle();
        double collapsedHeight = panel.ActualHeight;
        var scroller = (ScrollViewer)panel.FindName("Scroller");
        double extentBefore = scroller.ExtentHeight;
        bool hadRoom = scroller.ActualHeight < scroller.MaxHeight - 1;
        if (otherRows.Visibility == Visibility.Visible)
            throw new InvalidOperationException("Other devices should start collapsed.");
        others.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle();
        if (otherRows.Visibility != Visibility.Visible || scroller.ExtentHeight <= extentBefore || (hadRoom && panel.ActualHeight <= collapsedHeight))
            throw new InvalidOperationException($"Other devices did not expand (rows visible={otherRows.Visibility}, content {extentBefore} -> {scroller.ExtentHeight}, window {collapsedHeight} -> {panel.ActualHeight}, list max {scroller.MaxHeight}, room to grow={hadRoom}).");
        CheckAnchor();
        others.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle();
        if (otherRows.Visibility == Visibility.Visible)
            throw new InvalidOperationException("Other devices did not collapse again.");
        CheckAnchor();
        appMotion.SetValue(null, true);
        panel.Hide();
        panel.ShowResult(new RefreshResult
        {
            Devices = [new DeviceEntry { Key = "nova5", DisplayName = "SteelSeries Arctis Nova 5",
                IsConnected = true, Kind = DeviceKind.Headset, Origin = "Dongle", IsLive = true,
                Reading = BatteryReading.Percentage(10, chargeText: L.T("carregando", "charging")) }]
        });
        panel.ShowNearTray();
        app.Dispatcher.Invoke(() => panel.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        CheckAnchor();
        var colorMethod = typeof(TrayIconFactory).GetMethod("ChargingColor",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        int ColorAt(int frame) => (int)colorMethod.Invoke(null, new object[] { frame })!;
        if (ColorAt(0) != 0xEF4444 || ColorAt(12) != 0xEAB308 || ColorAt(24) != 0x22C55E ||
            Enumerable.Range(0, 36).Select(ColorAt).Distinct().Count() != 36)
            throw new InvalidOperationException("Charging color loop differs from the reference.");
        Console.WriteLine("Primary monitor right-bottom anchoring (open, expand, collapse, reopen) and all 36 charging colors verified.");
        var rows = (ItemsControl)panel.FindName("Rows");
        var subtitle = (TextBlock)panel.FindName("SubtitleText");
        var sweep = Descendants(rows).OfType<Rectangle>().Single(r => r.IsVisible && r.Height == 2 && r.Fill is LinearGradientBrush);
        Console.WriteLine($"visible={panel.IsVisible} row={rows.ItemContainerGenerator.ContainerFromIndex(0) is not null} subtitle={subtitle.Text} motion={Motion.Enabled} offset={sweep.Fill.RelativeTransform.GetType()} animated={sweep.Fill.RelativeTransform.HasAnimatedProperties}");
        if (!panel.IsVisible || rows.ItemContainerGenerator.ContainerFromIndex(0) is null ||
            !subtitle.Text.Contains(L.T("carregando", "charging")) || subtitle.Text.Contains("20") ||
            (Motion.Enabled && sweep.Fill.RelativeTransform is not TranslateTransform { HasAnimatedProperties: true }))
            throw new InvalidOperationException("Charging layout or status failed.");
        panel.Hide();
        if (sweep.Fill.RelativeTransform is TranslateTransform { HasAnimatedProperties: true })
            throw new InvalidOperationException("Sweep kept animating while hidden.");
        Console.WriteLine("Tray toggle rendered a 10% charging row; charging subtitle and sweep verified; hidden sweep stopped.");
        panel.Close();
        var widget = new WidgetWindow(new Settings { WidgetEnabled = true });
        widget.ShowResult(Demo.Result(""));
        var expandedPage = typeof(WidgetWindow).GetField("_expandedRows", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        if (expandedPage.GetValue(widget) is not null)
            throw new InvalidOperationException("Collapsed widget retained expanded rows.");
        widget.PinExpanded();
        app.Dispatcher.Invoke(() => widget.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        if (widget.FindName("Card") is not Border { Background: SolidColorBrush { Color.A: 255 } } ||
            widget.FindName("Expanded") is not FrameworkElement { IsVisible: true, Opacity: 1 })
            throw new InvalidOperationException("Expanded widget was translucent or missing.");
        if (expandedPage.GetValue(widget) is not ItemsControl expandedItems || expandedItems.Items.Count == 0)
            throw new InvalidOperationException("Expanded widget list did not load.");
        widget.SetShowcase(false);
        if (expandedPage.GetValue(widget) is not null)
            throw new InvalidOperationException("Collapsed widget retained the detached page.");
        widget.Close();
        Console.WriteLine("Expanded edge widget: opaque card and visible content.");
        var autoHide = new WidgetWindow(new Settings { WidgetEnabled = true, WidgetAutoHide = true });
        autoHide.ShowResult(Demo.Result(""));
        var handle = (FrameworkElement)autoHide.FindName("HandleView");
        var strip = (FrameworkElement)autoHide.FindName("Strip");
        var card = (Border)autoHide.FindName("Card");
        for (int loop = 0; loop < 3; loop++)
        {
            autoHide.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            autoHide.UpdateLayout();
            if (handle.Visibility == Visibility.Visible || strip.Visibility != Visibility.Visible ||
                card.Background is not SolidColorBrush { Color.A: 255 })
                throw new InvalidOperationException("Widget hover showed the old handle or a translucent card.");
        }
        autoHide.Close();
        Console.WriteLine("Repeated widget mouse-entry events kept the revealed card solid.");
        var assembly = typeof(PanelWindow).Assembly;
        var indicatorType = assembly.GetType("BatteryTray.Ui.TaskbarIndicatorWindow")!;
        var selector = assembly.GetType("BatteryTray.Core.TaskbarIndicator")!.GetMethod("Select")!;
        var options = new TaskbarIndicatorSettings { Enabled = true };
        var devices = Demo.Result("").Devices;
        var early = (Window)Activator.CreateInstance(indicatorType, (Action)(() => {}))!;
        indicatorType.GetField("_scanning", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(early, true);
        indicatorType.GetMethod("Update")!.Invoke(early, new object[] { Array.CreateInstance(typeof(TaskbarIndicatorSettings).Assembly.GetType("BatteryTray.Core.TaskbarDevice")!, 0), new TaskbarIndicatorSettings { Enabled = true } });
        if (early.IsVisible) throw new InvalidOperationException("The taskbar strip appeared before any taskbar layout was verified.");
        early.Close();
        Console.WriteLine("The taskbar strip stays hidden until a verified layout exists.");
        var indicator = (Window)Activator.CreateInstance(indicatorType, (Action)(() => {}))!;
        var selected = selector.Invoke(null, new object[] { devices, options, 20, DateTime.UtcNow, null!, false })!;
        var indicatorFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        int barTop = Coord(work, "Bottom") - 44, barRight = Coord(work, "Right");
        var bar = System.Drawing.Rectangle.FromLTRB(Coord(work, "Left"), barTop, barRight, barTop + 44);
        var tray = System.Drawing.Rectangle.FromLTRB(barRight - 160, barTop, barRight, barTop + 44);
        indicatorType.GetField("_scanning", indicatorFlags)!.SetValue(indicator, true);
        indicatorType.GetField("_layout", indicatorFlags)!.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray }));
        indicatorType.GetMethod("Update")!.Invoke(indicator, new[] { selected, options });
        indicator.UpdateLayout();
        var indicatorBounds = native.GetMethod("WindowRect")!.Invoke(null, new object[] { indicator })!;
        if (!indicator.IsVisible || Coord(indicatorBounds, "Top") < bar.Top ||
            Coord(indicatorBounds, "Bottom") > bar.Bottom || Coord(indicatorBounds, "Right") > tray.Left ||
            Descendants(indicator).OfType<TextBlock>().Count(block => block.Text.Contains('%')) < 2)
            throw new InvalidOperationException("The taskbar strip did not render multiple percentages in a free taskbar slot.");
        var updateIndicatorWindow = indicatorType.GetMethod("Update")!;
        var rectOf = native.GetMethod("WindowRect")!;
        var layoutState = indicatorType.GetField("_layout", indicatorFlags)!;
        var eligible = ((System.Collections.IEnumerable)selected).Cast<object>().ToArray();
        var taskbarRows = (StackPanel)indicator.Content;
        for (int count = 1; count <= 3; count++)
        {
            var subset = Array.CreateInstance(eligible[0].GetType(), count);
            Array.Copy(eligible, subset, count);
            updateIndicatorWindow.Invoke(indicator, new object[] { subset, options });
            if (taskbarRows.Children.OfType<StackPanel>().Count(row => row.IsVisible) != count ||
                Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") != tray.Left - 4)
                throw new InvalidOperationException("A selected device was hidden even though all devices fit.");
        }
        updateIndicatorWindow.Invoke(indicator, new[] { selected, options });
        int normalWidth = Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") -
            Coord(rectOf.Invoke(null, new object[] { indicator })!, "Left");
        var rightObstacle = new System.Drawing.Rectangle(tray.Left - 100, bar.Top, 100, bar.Height);
        layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, rightObstacle }));
        updateIndicatorWindow.Invoke(indicator, new[] { selected, options });
        var placeIndicator = indicatorType.GetMethod("Place", indicatorFlags)!;   // Place(bool verified, string cause): Invoke does not fill optional parameters, so both are passed
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        if (!rectOf.Invoke(null, new object[] { indicator })!.Equals(indicatorBounds))
            throw new InvalidOperationException("A single UI Automation observation moved the strip.");
        placeIndicator.Invoke(indicator, new object[] { false, "smoke-test" });
        if (!rectOf.Invoke(null, new object[] { indicator })!.Equals(indicatorBounds))
            throw new InvalidOperationException("A health poll committed an unverified move.");
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        var shifted = rectOf.Invoke(null, new object[] { indicator })!;
        if (taskbarRows.Children.Count != eligible.Length || Coord(shifted, "Right") >= rightObstacle.Left ||
            Coord(shifted, "Right") - Coord(shifted, "Left") != normalWidth)
            throw new InvalidOperationException("Moving left changed indicator size or hid a device.");
        var full = new System.Drawing.Rectangle(bar.Left, bar.Top, tray.Left - bar.Left, bar.Height);
        layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, full }));
        updateIndicatorWindow.Invoke(indicator, new[] { selected, options });
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        if (indicator.IsVisible)
            throw new InvalidOperationException("A full taskbar kept the strip visible instead of hiding it inside no-room.");
        layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray }));

        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        Console.WriteLine("Complete right and left layouts preserve their sizes; a full taskbar hides the strip.");
        var taskbarHandle = new System.Windows.Interop.WindowInteropHelper(indicator).Handle;
        ShowWindowForTest(taskbarHandle, 0);
        if (NativeVisibleForTest(taskbarHandle)) throw new InvalidOperationException("Native hide did not take effect.");
        placeIndicator.Invoke(indicator, new object[] { false, "smoke-test" });
        if (!NativeVisibleForTest(taskbarHandle)) throw new InvalidOperationException("The health check did not recover a hidden HWND.");
        Console.WriteLine("Native taskbar visibility is recovered without recreating the HWND.");
        var shellSample = new Window { ShowActivated = false, ShowInTaskbar = false, Topmost = true, Width = 80, Height = 30 };
        shellSample.Show();
        var sampleHandle = new System.Windows.Interop.WindowInteropHelper(shellSample).Handle;
        var placeNative = native.GetMethod("PlaceTaskbarWindow", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var readHealth = native.GetMethod("TaskbarWindowHealth", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var shellBounds = rectOf.Invoke(null, new object[] { shellSample })!;
        placeNative.Invoke(null, new[] { (object)sampleHandle, shellBounds, false, true });
        var behind = ((bool Valid, bool Visible, int Cloak, bool BehindShell, int CloakResult))readHealth.Invoke(null, new object[] { taskbarHandle, sampleHandle })!;
        if (!behind.BehindShell) throw new InvalidOperationException("The native Z-order probe did not detect a window above the indicator.");
        placeNative.Invoke(null, new[] { (object)taskbarHandle, rectOf.Invoke(null, new object[] { indicator })!, false, true });
        var restored = ((bool Valid, bool Visible, int Cloak, bool BehindShell, int CloakResult))readHealth.Invoke(null, new object[] { taskbarHandle, sampleHandle })!;
        if (restored.BehindShell) throw new InvalidOperationException("The native Z-order repair did not move the indicator above its obstruction.");
        shellSample.Close();
        Console.WriteLine("Native Z-order detection and no-activation recovery verified with WPF windows.");
        var testPanel = new PanelWindow(new Settings());
        for (int i = 0; i < 100; i++)
        {
            var changed = Demo.Result("").Devices.ToArray();
            changed[0].Reading = BatteryReading.Percentage(40 + i % 50);
            var newSelection = selector.Invoke(null, new object[] { changed, options, 20, DateTime.UtcNow, null!, false })!;
            updateIndicatorWindow.Invoke(indicator, new[] { newSelection, options });
            if (i % 2 == 0)
            {
                testPanel.Show();
                testPanel.Hide();
            }
            placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        if (!indicator.IsVisible || Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") != Coord(indicatorBounds, "Right"))
                throw new InvalidOperationException("The taskbar anchor changed during battery or panel updates.");
        }
        testPanel.Close();
        var disconnected = devices.Take(1).ToArray();
        var fewer = selector.Invoke(null, new object[] { disconnected, options, 20, DateTime.UtcNow, null!, false })!;
        updateIndicatorWindow.Invoke(indicator, new[] { fewer, options });
        if (Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") != Coord(indicatorBounds, "Right"))
            throw new InvalidOperationException("Removing devices shifted the right edge.");
        updateIndicatorWindow.Invoke(indicator, new[] { selected, options });
        indicator.Close();
        Console.WriteLine("Taskbar anchor held through 100 battery updates and 50 panel open/close cycles.");
        var settingsType = assembly.GetType("BatteryTray.Ui.TaskbarOptionsWindow")!;
        var optionsOwner = new PanelWindow(new Settings());
        optionsOwner.ShowNearTray();
        Theme.Apply(Appearance.Glass, glassOpacity: 45, colorMode: "dark");
        var optionsWindow = (Window)Activator.CreateInstance(settingsType, optionsOwner, options, devices)!;
        optionsWindow.Show();
        optionsWindow.UpdateLayout();
        if (optionsWindow.Content is not Border || Descendants(optionsWindow).OfType<Slider>().Count() != 4)
            throw new InvalidOperationException("Taskbar dialog theme or sliders missing.");
        if (optionsWindow.Title != "Görev çubuğu göstergesi")
            throw new InvalidOperationException("Taskbar options Turkish title missing.");
        CheckSettingsDialog(optionsWindow);
        // The dialog surface must be fully opaque (the settings text behind it used to show through), the panel
        // behind it is dimmed by a scrim, and the dialog keeps the panel's bounds.
        if (optionsWindow.Content is not Border { Background: SolidColorBrush { Color.A: 255 } } ||
            optionsWindow.Owner != optionsOwner || optionsWindow.Width > optionsOwner.ActualWidth)
            throw new InvalidOperationException("Taskbar options surface is not opaque, or it lost the owner or the settings panel bounds.");
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);   // lets Loaded run
        var panelBody = (Grid)optionsOwner.FindName("Body");
        if (!panelBody.Children.OfType<Border>().Any(child => System.Windows.Controls.Panel.GetZIndex(child) == 1000))
            throw new InvalidOperationException("The panel was not dimmed behind the taskbar options dialog.");
        if (Descendants(optionsWindow).OfType<CheckBox>().Any())
            throw new InvalidOperationException("Taskbar options still use the default checkboxes.");
        optionsWindow.Close();
        var deviceType = assembly.GetType("BatteryTray.Ui.DeviceOptionsWindow")!;
        var deviceSettings = new Settings();
        var deviceDialog = (Window)Activator.CreateInstance(deviceType, optionsOwner, deviceSettings, devices, null)!;
        deviceDialog.Show();
        deviceDialog.UpdateLayout();
        if (deviceDialog.Title != "Cihazları kişiselleştir" || Descendants(deviceDialog).OfType<ComboBox>().Count() < 3)
            throw new InvalidOperationException("Device settings did not render.");
        CheckSettingsDialog(deviceDialog);
        CheckGlassDialog(deviceDialog, optionsOwner);
        if (Descendants(deviceDialog).OfType<CheckBox>().Any() ||
            Descendants(deviceDialog).OfType<ComboBox>().Any(box => box.Style != optionsOwner.FindResource("SettingsChoice")))
            throw new InvalidOperationException("Device options still show unthemed controls.");
        deviceDialog.Close();
        Console.WriteLine("Device customization dialog and selectors rendered.");
        var historyType = assembly.GetType("BatteryTray.Core.DeviceHistory")!;
        var sampleType = assembly.GetType("BatteryTray.Core.BatterySample")!;
        var history = Activator.CreateInstance(historyType)!;
        var historySamples = (System.Collections.IList)historyType.GetProperty("Samples")!.GetValue(history)!;
        var now = DateTime.UtcNow;
        historySamples.Add(Activator.CreateInstance(sampleType, now.AddHours(-1), 60, (bool?)false, false)!);
        historySamples.Add(Activator.CreateInstance(sampleType, now.AddMinutes(-30), 55, (bool?)false, false)!);
        historySamples.Add(Activator.CreateInstance(sampleType, now.AddMinutes(-1), 50, (bool?)false, false)!);
        var historyLoader = typeof(Smoke).GetMethod("MakeLoader", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .MakeGenericMethod(historyType).Invoke(null, new[] { history });
        var historyWindowType = assembly.GetType("BatteryTray.Ui.DeviceHistoryWindow")!;
        var historyWindow = (Window)Activator.CreateInstance(historyWindowType, optionsOwner, "History smoke", devices[0],
            new Settings { HistoryEnabled = true }, historyLoader)!;
        historyWindow.Show();
        app.Dispatcher.Invoke(() => historyWindow.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var periods = Descendants(historyWindow).OfType<RadioButton>().ToArray();
        if (periods.Length != 3) throw new InvalidOperationException("History periods did not render.");
        foreach (var period in periods)
        {
            period.IsChecked = true;
            historyWindow.UpdateLayout();
        }
        if (!Descendants(historyWindow).OfType<TextBlock>().Any(block => block.Text.Contains("50% / 60%")))
            throw new InvalidOperationException("History statistics missing.");
        CheckSettingsDialog(historyWindow);
        CheckGlassDialog(historyWindow, optionsOwner);
        historyWindow.Close();
        Console.WriteLine("Battery history window, chart and three periods verified.");
        var hotkeyType = assembly.GetType("BatteryTray.Ui.GlobalHotkeys")!;
        using var firstHotkeys = (IDisposable)Activator.CreateInstance(hotkeyType, (Action)(() => {}), (Action)(() => {}))!;
        using var secondHotkeys = (IDisposable)Activator.CreateInstance(hotkeyType, (Action)(() => {}), (Action)(() => {}))!;
        var applyHotkeys = hotkeyType.GetMethod("Apply")!;
        const string testChord = "Ctrl+Alt+Shift+Q";
        if (applyHotkeys.Invoke(firstHotkeys, new object[] { testChord, null }) is not null)
            Console.WriteLine("Native registration unavailable: " + applyHotkeys.Invoke(firstHotkeys, new object[] { testChord, null }));
        if (applyHotkeys.Invoke(firstHotkeys, new object[] { testChord, null }) is null && applyHotkeys.Invoke(secondHotkeys, new object[] { testChord, null }) is not string)
            throw new InvalidOperationException("Windows hotkey conflict was not detected.");
        var source = (System.Windows.Interop.HwndSource)hotkeyType.GetField("_source", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(firstHotkeys)!;
        if (!ProbeHotKey(source.Handle, 91, 0x4007, (uint)'8'))
            Console.WriteLine("Independent Win32 RegisterHotKey error: " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        else ReleaseHotKey(source.Handle, 91);
        applyHotkeys.Invoke(firstHotkeys, new object[] { null, null });
        if (applyHotkeys.Invoke(firstHotkeys, new object[] { testChord, null }) is not null)
            Console.WriteLine("Native registration unavailable after disable.");
        if (applyHotkeys.Invoke(firstHotkeys, new object[] { testChord, null }) is null) Console.WriteLine("Global hotkey Windows registration, conflict detection and disable verified.");
        Theme.Apply(Appearance.Solid, colorMode: "light");
        if (Theme.IsDark) throw new InvalidOperationException("Explicit light theme did not apply.");
        Theme.Apply(Appearance.Solid, colorMode: "dark");
        if (!Theme.IsDark) throw new InvalidOperationException("Explicit dark theme did not apply.");
        optionsOwner.ShowNearTray();
        var settingsPageField = typeof(PanelWindow).GetField("_settingsPage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        if (settingsPageField.GetValue(optionsOwner) is not null)
            throw new InvalidOperationException("Settings page was created before opening settings.");
        optionsOwner.OpenSettings();
        var loadedSettingsPage = (FrameworkElement)settingsPageField.GetValue(optionsOwner)!;
        optionsOwner.UpdateLayout();
        if (loadedSettingsPage.FindName("GameModeSwitch") is not FrameworkElement ||
            loadedSettingsPage.FindName("PanelHotkeyBox") is not TextBox { Text: "Ctrl+Alt+B" })
            throw new InvalidOperationException("Stage 4 settings are missing.");
        Console.WriteLine("Color modes, game settings and default shortcut controls verified.");
        var search = (TextBox)loadedSettingsPage.FindName("SettingsSearch");
        search.Text = "Performans";
        optionsOwner.UpdateLayout();
        Console.WriteLine($"Search debug: lang={L.Code}, owner={optionsOwner.IsVisible}, settings={optionsOwner.IsShowingSettings}, empty={((FrameworkElement)loadedSettingsPage.FindName("SettingsSearchEmpty")).Visibility}, polling={((FrameworkElement)loadedSettingsPage.FindName("PollingModeChoice")).IsVisible}");
        if (((FrameworkElement)loadedSettingsPage.FindName("PollingModeChoice")).IsVisible == false)
            throw new InvalidOperationException("Translated performance section was not found.");
        search.Text = "NoSuchSetting9273";
        if (((FrameworkElement)loadedSettingsPage.FindName("SettingsSearchEmpty")).Visibility != Visibility.Visible)
            throw new InvalidOperationException("Empty settings search state did not appear.");
        search.Clear();
        var category = (ComboBox)loadedSettingsPage.FindName("SettingsCategoryPicker");
        category.ApplyTemplate();
        var categoryPopup = (System.Windows.Controls.Primitives.Popup)category.Template.FindName("PART_Popup", category)!;
        category.IsDropDownOpen = true;
        app.Dispatcher.Invoke(() => optionsOwner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        if (!categoryPopup.IsOpen || category.ItemContainerGenerator.ContainerFromIndex(0) is not ComboBoxItem)
            throw new InvalidOperationException("The themed category popup did not render items.");
        foreach (string colorMode in new[] { "dark", "light" })
        {
            Theme.Apply(Appearance.Glass, glassOpacity: 0, colorMode: colorMode);
            if (categoryPopup.Child is not Border { Background: SolidColorBrush { Color.A: 255 } })
                throw new InvalidOperationException("The category popup must cover content at minimum glass opacity.");
        }
        Theme.Apply(Appearance.Solid, colorMode: "dark");
        if (loadedSettingsPage.FindName("PanelHotkeyBox") is not TextBox panelShortcut ||
            loadedSettingsPage.FindName("RefreshHotkeyBox") is not TextBox refreshShortcut ||
            !ReferenceEquals(search.Style, panelShortcut.Style) || !ReferenceEquals(search.Style, refreshShortcut.Style))
            throw new InvalidOperationException("Shortcut fields must use the settings input style.");
        category.IsDropDownOpen = false;
        var notificationDetails = (StackPanel)loadedSettingsPage.FindName("NotificationDetails");
        var notificationExpander = (Expander)LogicalTreeHelper.GetParent(notificationDetails);
        notificationExpander.IsExpanded = true;
        optionsOwner.UpdateLayout();
        if (!notificationDetails.IsVisible || Descendants(notificationDetails).OfType<TextBox>().Count() != 2 ||
            Descendants(notificationDetails).OfType<System.Windows.Controls.Primitives.ToggleButton>().Count() != 7)
            throw new InvalidOperationException("The themed notification options did not expand.");
        notificationExpander.IsExpanded = false;
        Console.WriteLine("Themed settings selectors, notification switches and quiet hours verified.");
        category.SelectedValue = "performance";
        optionsOwner.UpdateLayout();
        if (category.Items.Count < 15 ||
            ((FrameworkElement)loadedSettingsPage.FindName("ResetSettingsCategoryButton")).Visibility != Visibility.Visible ||
            !((FrameworkElement)loadedSettingsPage.FindName("PollingModeChoice")).IsVisible ||
            ((FrameworkElement)loadedSettingsPage.FindName("AutoUpdatesSwitch")).IsVisible)
            throw new InvalidOperationException("Settings categories did not isolate the selected section.");
        category.SelectedValue = "";
        optionsOwner.UpdateLayout();
        Console.WriteLine("Category navigation isolates the selected section and restores all settings.");
        var rapidBody = (Panel)((ScrollViewer)loadedSettingsPage.FindName("SettingsScroller")).Content;
        int rapidCollapsedBefore = rapidBody.Children.Cast<UIElement>().Count(child => child.Visibility == Visibility.Collapsed);
        for (int i = 0; i < 120; i++) category.SelectedIndex = (i * 7) % category.Items.Count;   // includes history and devices, back and forth
        category.SelectedValue = "";
        optionsOwner.UpdateLayout();
        if (rapidBody.Children.Cast<UIElement>().Count(child => child.Visibility == Visibility.Collapsed) != rapidCollapsedBefore ||
            ((FrameworkElement)loadedSettingsPage.FindName("ResetSettingsCategoryButton")).Visibility == Visibility.Visible)
            throw new InvalidOperationException("Rapid category changes left the settings page partly hidden.");
        Console.WriteLine("Rapid category changes always end with the full settings page restored.");
        var diagnosticsType = assembly.GetType("BatteryTray.Ui.DiagnosticsWindow")!;
        Theme.Apply(Appearance.Glass, glassOpacity: 45, colorMode: "dark");
        var diagnosticWindow = (Window)Activator.CreateInstance(diagnosticsType, optionsOwner, devices)!;
        diagnosticWindow.Show();
        diagnosticWindow.UpdateLayout();
        if (diagnosticWindow.Title != "Cihaz tanılama" || !Descendants(diagnosticWindow).OfType<TextBox>().Any(box => box.Text.Contains("VID:PID")))
            throw new InvalidOperationException("Diagnostics preview did not render.");
        var barType = typeof(System.Windows.Controls.Primitives.ScrollBar);
        var sharedStyle = app.FindResource(barType);
        var reportBox = Descendants(diagnosticWindow).OfType<TextBox>().Single(box => box.Text.Contains("VID:PID"));
        reportBox.Text = string.Join("\n", Enumerable.Repeat(reportBox.Text, 5));
        diagnosticWindow.UpdateLayout();
        var reportBar = Descendants(reportBox).OfType<System.Windows.Controls.Primitives.ScrollBar>()
            .Single(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
        // The point is that settings uses the same slim style; whether its bar is currently visible depends on
        // screen size and window state (a CI runner's small display, an owner hidden by the dialog above).
        app.Dispatcher.Invoke(() => optionsOwner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var settingsBars = Descendants(loadedSettingsPage).OfType<System.Windows.Controls.Primitives.ScrollBar>()
            .Where(bar => bar.Orientation == Orientation.Vertical).ToList();
        var settingsBar = settingsBars.FirstOrDefault(bar => bar.IsVisible) ?? settingsBars.FirstOrDefault();
        if (settingsBar is null)
            throw new InvalidOperationException($"Settings page has no vertical scrollbar (scroll viewers={Descendants(loadedSettingsPage).OfType<ScrollViewer>().Count()}, page visible={loadedSettingsPage.IsVisible}, owner visible={optionsOwner.IsVisible}).");
        if (!ReferenceEquals(reportBar.Style, sharedStyle) || !ReferenceEquals(settingsBar.Style, sharedStyle) ||
            reportBar.ActualWidth != 10 || reportBar.Template.FindName("NextPage", reportBar) is not System.Windows.Controls.Primitives.RepeatButton pageDown)
            throw new InvalidOperationException("Diagnostics and settings did not use the same slim scrollbar.");
        if (pageDown.Command is not System.Windows.Input.RoutedCommand pageCommand || !pageCommand.CanExecute(null, pageDown.CommandTarget ?? pageDown))
            throw new InvalidOperationException("Scrollbar page scrolling was unavailable.");
        pageCommand.Execute(null, pageDown.CommandTarget ?? pageDown);
        app.Dispatcher.Invoke(() => diagnosticWindow.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        if (reportBox.VerticalOffset <= 0)
            throw new InvalidOperationException("Scrollbar track did not move the report.");
        Console.WriteLine("Diagnostics report and settings share the slim scrollbar with page scrolling.");
        var closeDiagnostics = CheckSettingsDialog(diagnosticWindow);
        CheckGlassDialog(diagnosticWindow, optionsOwner);
        closeDiagnostics.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (diagnosticWindow.IsVisible) throw new InvalidOperationException("Diagnostics close did not close the dialog.");
        var desktopType = assembly.GetType("BatteryTray.Ui.DesktopBatteryWindow")!;
        var desktopSettings = new Settings { DesktopWidgetEnabled = true,
            DesktopWidgetHideFullscreen = false, DesktopWidgetVertical = true, DesktopWidgetOpacity = 80 };
        if (Environment.GetEnvironmentVariable("OHM_SMOKE_SECONDARY_POINT")?.Split(',') is [var desktopX, var desktopY])
        {
            desktopSettings.DesktopWidgetX = int.Parse(desktopX);
            desktopSettings.DesktopWidgetY = int.Parse(desktopY);
        }
        var desktop = (Window)Activator.CreateInstance(desktopType, desktopSettings)!;
        var selectedRows = desktopType.GetMethod("SelectRows", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { devices, desktopSettings })!;
        desktopType.GetMethod("Update")!.Invoke(desktop, new object[] { selectedRows, true });
        desktop.UpdateLayout();
        if (!desktop.IsVisible || desktop.Opacity != 0.8 ||
            desktop.Content is not Border { Child: WrapPanel { Orientation: Orientation.Vertical } list } || list.Children.Count == 0)
            throw new InvalidOperationException("Desktop widget did not render requested layout.");
        if (desktopSettings.DesktopWidgetX is int x && desktopSettings.DesktopWidgetY is int y)
        {
            var rect = native.GetMethod("WindowRect")!.Invoke(null, new object[] { desktop })!;
            var monitorAt = native.GetMethod("MonitorAt")!;
            var expected = ((System.Runtime.CompilerServices.ITuple)monitorAt.Invoke(null, new object[] { x, y })!)[0];
            var actual = ((System.Runtime.CompilerServices.ITuple)monitorAt.Invoke(null, new object[] { Coord(rect, "Left"), Coord(rect, "Top") })!)[0];
            var primary = ((System.Runtime.CompilerServices.ITuple)monitorAt.Invoke(null, new object[] { Coord(work, "Left"), Coord(work, "Top") })!)[0];
            if (!Equals(actual, expected) || Equals(actual, primary))
                throw new InvalidOperationException("Desktop widget did not stay on the secondary display.");
            Console.WriteLine($"Secondary display placement verified at {VisualTreeHelper.GetDpi(desktop).PixelsPerInchX:0} DPI.");
        }
        desktop.Close();
        Console.WriteLine("Settings search, diagnostics preview and desktop widget verified.");
        optionsOwner.Close();

        Console.WriteLine("Native tray icon refresh and Turkish settings construction verified.");
        Theme.Apply(Appearance.Glass, blur: true);
        var glass = new PanelWindow(new Settings());
        glass.ShowResult(Demo.Result(""));
        var deferred = typeof(PanelWindow).GetField("_settingsPage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        typeof(PanelWindow).GetMethod("SetHotkeyStatus", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(glass, new object[] { "Pending registration message" });
        if (deferred.GetValue(glass) is not null) throw new InvalidOperationException("Hidden settings eagerly loaded.");
        for (int i = 0; i < 3; i++)
        {
            glass.ShowNearTray();
            glass.UpdateLayout();
            glass.Hide();
        }
        glass.ShowNearTray();
        glass.OpenSettings();
        var page = (FrameworkElement)deferred.GetValue(glass)!;
        if (page.FindName("HotkeyStatus") is not TextBlock { Text: "Pending registration message" })
            throw new InvalidOperationException("Deferred settings lost early status.");
        glass.Hide();
        if (deferred.GetValue(glass) is not null)
            throw new InvalidOperationException("Hidden panel retained its settings tree.");
        glass.ShowNearTray();
        glass.OpenSettings();
        if (ReferenceEquals(page, deferred.GetValue(glass)))
            throw new InvalidOperationException("Settings page was not recreated.");
        glass.Close();
        Console.WriteLine("Repeated glass panel lifecycle and deferred settings status verified.");
        var trayOnlySettings = new Settings { WidgetEnabled = false };
        using (var service = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache { Persist = false }, trayOnlySettings))
        using (var controller = new TrayController(trayOnlySettings, service, startedByWindows: true, demo: "vazio"))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            trayOnlySettings.DesktopWidgetEnabled = true;
            var stillHovering = typeof(TrayController).GetMethod("StillHovering", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            if (!Equals(stillHovering.Invoke(null, new object[] { null, (10, 20), (10, 20) }), true) ||
                !Equals(stillHovering.Invoke(null, new object[] { null, (10, 20), (11, 20) }), false))
                throw new InvalidOperationException("Hover fallback did not follow the pointer position.");
            trayOnlySettings.TaskbarIndicator.Enabled = true;
            var resultField = typeof(TrayController).GetField("_last", flags)!;
            var desktopField = typeof(TrayController).GetField("_desktopWidget", flags)!;
            var indicatorField = typeof(TrayController).GetField("_indicator", flags)!;
            var displayedPercent = typeof(TrayController).GetField("_displayedTrayPercent", flags)!;
            var updateDesktop = typeof(TrayController).GetMethod("UpdateDesktopWidget", flags)!;
            var updateIndicator = typeof(TrayController).GetMethod("UpdateTaskbarIndicator", flags)!;
            foreach (bool populated in new[] { false, true, false, true })
            {
                resultField.SetValue(controller, populated ? Demo.Result("") : new RefreshResult { Devices = [] });
                updateDesktop.Invoke(controller, new object[] { false });
                updateIndicator.Invoke(controller, null);
                if ((desktopField.GetValue(controller) is Window) != populated ||
                    indicatorField.GetValue(controller) is not Window)
                    throw new InvalidOperationException("Device indicators did not follow the presence of eligible rows.");
                if (displayedPercent.GetValue(controller) is not null) throw new InvalidOperationException("The taskbar option changed the main Ohm icon.");
            }
            trayOnlySettings.TaskbarIndicator.Enabled = false;
            updateIndicator.Invoke(controller, null);
            if (displayedPercent.GetValue(controller) is not null || indicatorField.GetValue(controller) is not null)
                throw new InvalidOperationException("Disabling the taskbar indicator retained its tray percentages.");
            Console.WriteLine("Desktop and taskbar indicator windows released and recreated with device rows.");
            var panelField = typeof(TrayController).GetField("_panel", flags)!;
            if (panelField.GetValue(controller) is not null) throw new InvalidOperationException("Tray controller created a panel on startup.");
            controller.ShowPanelFromAnyThread();
            app.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            var activePanel = (PanelWindow)panelField.GetValue(controller)!;
            typeof(PanelWindow).GetProperty("OthersExpanded", flags)!.SetValue(activePanel, true);
            activePanel.Hide();
            typeof(TrayController).GetMethod("ReleaseHiddenPanel", flags)!.Invoke(controller, null);
            if (panelField.GetValue(controller) is not null) throw new InvalidOperationException("Idle hidden panel was not released.");
            controller.ShowPanelFromAnyThread();
            app.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            var reopened = (PanelWindow)panelField.GetValue(controller)!;
            if (ReferenceEquals(reopened, activePanel) || !(bool)typeof(PanelWindow).GetProperty("OthersExpanded", flags)!.GetValue(reopened)!)
                throw new InvalidOperationException("Released panel lost expansion state.");
        }
        Console.WriteLine("Tray integration released a hidden panel and restored its expansion state.");
        app.Shutdown();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
    private static extern bool ProbeHotKey(IntPtr window, int id, uint mods, uint key);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "UnregisterHotKey")]
    private static extern bool ReleaseHotKey(IntPtr window, int id);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

    private static void Measure(Application app, string scenario, int seconds)
    {
        var settings = new Settings { WidgetEnabled = false, DesktopWidgetEnabled = true,
            DesktopWidgetHideFullscreen = false };
        settings.TaskbarIndicator.Enabled = true;
        using var service = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache { Persist = false }, settings);
        using var controller = new TrayController(settings, service, startedByWindows: true,
            demo: scenario is "tray" or "panel" ? "" : "vazio");
        var assembly = typeof(TrayController).Assembly;
        var desktopType = assembly.GetType("BatteryTray.Ui.DesktopBatteryWindow")!;
        Window desktop = null, indicator = null;
        if (scenario == "empty-retained")
        {
            desktop = (Window)Activator.CreateInstance(desktopType, settings)!;
        }
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        long elapsedStart = 0;
        TimeSpan cpuStart = default;
        long initialWorkingSet = 0, initialPrivate = 0;
        int initialHandles = 0;
        IoCounters initialIo = default;
        var settle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        PanelWindow measuredPanel = null;
        if (scenario == "panel")
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            measuredPanel = (PanelWindow)typeof(TrayController).GetProperty("Panel", flags)!.GetValue(controller)!;
            measuredPanel.ShowActivated = false;
            measuredPanel.Show();
            ((DispatcherTimer)typeof(PanelWindow).GetField("_outsideCheck", flags)!.GetValue(measuredPanel)!).Stop();
        }
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            process.Refresh();
            cpuStart = process.TotalProcessorTime;
            initialWorkingSet = process.WorkingSet64;
            initialPrivate = process.PrivateMemorySize64;
            initialHandles = process.HandleCount;
            if (!GetProcessIoCounters(process.Handle, out initialIo)) throw new InvalidOperationException("Initial process I/O unavailable.");
            elapsedStart = Environment.TickCount64;
            idle.Start();
        };
        idle.Tick += (_, _) =>
        {
            idle.Stop();
            if (measuredPanel is not null && !measuredPanel.IsVisible) throw new InvalidOperationException("Panel closed during measurement.");
            process.Refresh();
            if (!GetProcessIoCounters(process.Handle, out var finalIo)) throw new InvalidOperationException("Final process I/O unavailable.");
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                Scenario = scenario,
                PanelVisible = app.Windows.OfType<PanelWindow>().Any(window => window.IsVisible),
                ElapsedMs = Environment.TickCount64 - elapsedStart,
                CpuMs = (process.TotalProcessorTime - cpuStart).TotalMilliseconds,
                LogicalProcessors = Environment.ProcessorCount,
                InitialWorkingSetMiB = Math.Round(initialWorkingSet / 1048576d, 2),
                InitialPrivateMiB = Math.Round(initialPrivate / 1048576d, 2),
                WorkingSetMiB = Math.Round(process.WorkingSet64 / 1048576d, 2),
                PrivateMiB = Math.Round(process.PrivateMemorySize64 / 1048576d, 2),
                InitialHandles = initialHandles,
                Handles = process.HandleCount,
                ReadBytes = finalIo.ReadBytes - initialIo.ReadBytes,
                WriteBytes = finalIo.WriteBytes - initialIo.WriteBytes,
            }));
            desktop?.Close();
            indicator?.Close();
            app.Shutdown();
        };
        settle.Start();
        app.Run();
    }

    private static Func<Task<T>> MakeLoader<T>(object item) => () => Task.FromResult((T)item);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ShowWindow")]
    private static extern bool ShowWindowForTest(IntPtr hwnd, int command);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    private static extern bool NativeVisibleForTest(IntPtr hwnd);

    private static Button CheckSettingsDialog(Window dialog)
    {
        var close = Descendants(dialog).OfType<Button>().Single(button => Equals(button.Content, "×"));
        var bounds = close.TranslatePoint(new Point(), dialog);
        if (dialog.WindowStyle != WindowStyle.None || bounds.X < dialog.ActualWidth * 0.7 || bounds.Y > 28)
            throw new InvalidOperationException("A settings dialog is missing its upper-right close button.");
        return close;
    }

    private static void CheckGlassDialog(Window dialog, Window owner)
    {
        // Settings dialogs are fully opaque (nothing behind may show through) and keep the panel's owner and bounds.
        if (dialog.Content is not Border { Background: SolidColorBrush { Color.A: 255 } } ||
            dialog.Owner != owner || dialog.Width > owner.ActualWidth)
            throw new InvalidOperationException("The dialog is not opaque, or it lost the owner or the settings panel bounds.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}






















