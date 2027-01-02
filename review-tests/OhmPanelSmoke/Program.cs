using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BatteryTray.Core;
using BatteryTray.Ui;

internal static class Smoke
{
    /// <summary>The panel closes when the person clicks elsewhere, which can happen while this test runs. Same switch the app uses under its own dialogs.</summary>
    private static void KeepOpen(PanelWindow panel) =>
        typeof(PanelWindow).GetField("_taskbarOptionsOpen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(panel, true);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--resizer"])
        {
            // Stands in for a browser going fullscreen: a hidden 2-pixel-high window whose width is set from the command line.
            IntPtr window = CreateWindowForTest(0x08000080, "Static", "", 0x80000000, 0, 0, 20, 2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Console.WriteLine(window);
            while (Console.ReadLine() is { } width) SetWindowPosForTest(window, IntPtr.Zero, 0, 0, int.Parse(width), 2, 0x0014);
            return;
        }
        // The settings page saves on every change. Without its own folder this test overwrote the real profile (2026-12-22).
        string testData = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ohm-smoke-" + Guid.NewGuid().ToString("N"));
        AppContext.SetData(AppPaths.TestDirKey, testData);
        if (!string.Equals(AppPaths.DataDir, testData, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The UI test must not use the real settings folder.");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { System.IO.Directory.Delete(testData, true); } catch { } };
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => throw new Exception("Panel dispatcher", e.Exception);
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;   // as in Ohm's own Main
        Theme.Apply(Appearance.Solid);
        L.Set("tr");
        if (args.Length is 1 or 2)
        {
            Measure(app, args[0], args.Length == 2 ? int.Parse(args[1]) : 5);
            return;
        }
        // Settings that another program has open for a moment are waited for, and a file that cannot be read is kept under
        // another name. Before, the next save wrote the defaults over it.
        string settingsFile = System.IO.Path.Combine(testData, "settings.json");
        string[] KeptAside() => System.IO.Directory.GetFiles(testData, "settings.unreadable-*.json");
        System.IO.Directory.CreateDirectory(testData);
        System.IO.File.WriteAllText(settingsFile, "{\"lowBatteryThreshold\": 33}");
        var openElsewhere = new System.IO.FileStream(settingsFile, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None);
        System.Threading.Tasks.Task.Delay(400).ContinueWith(_ => openElsewhere.Dispose());
        if (Settings.Load().LowBatteryThreshold != 33 || KeptAside().Length != 0)
            throw new InvalidOperationException("Settings that were busy for a moment were replaced by the defaults.");
        System.IO.File.WriteAllText(settingsFile, "{\"lowBatteryThreshold\": 33, \"PanelFontSize\": \"large\"}");
        Settings.Load().Save();
        if (KeptAside() is not [var kept] || !System.IO.File.ReadAllText(kept).Contains("large"))
            throw new InvalidOperationException("Settings that could not be read were lost.");
        Settings.Load().Save();
        if (KeptAside().Length != 1) throw new InvalidOperationException("Readable settings were put aside.");
        System.IO.File.Delete(kept);
        System.IO.File.Delete(settingsFile);
        Console.WriteLine("Settings wait for a busy file, and a file that cannot be read is kept.");
        int TrayInk(int? percent, bool charging)
        {
            using var mark = TrayIconFactory.DrawMark(32, System.Drawing.Color.White, TrayIconFactory.Level(percent, charging));
            int ink = 0;
            for (int y = 11; y < 21; y++) for (int x = 6; x < 24; x++) if (mark.GetPixel(x, y).A > 127) ink++;
            return ink;
        }
        if (TrayInk(null, false) != 0 || TrayInk(1, false) == 0 || TrayInk(1, false) >= TrayInk(50, false) || TrayInk(50, false) >= TrayInk(100, false)
            || TrayIconFactory.Level(93, false) != 90 || TrayIconFactory.Level(100, false) != 100
            || TrayIconFactory.Level(93, true) != TrayIconFactory.Charging || TrayIconFactory.Level(null, true) != TrayIconFactory.Charging)
            throw new InvalidOperationException("The tray battery must fill with the percentage and show the bolt only while charging.");
        Console.WriteLine("Tray battery fills with the percentage and shows the bolt only while charging.");
        // First open: the welcome window is measured and moved before Show(), and Loaded can arrive while it is still
        // hidden. Activating it there threw "Cannot call DragMove or Activate before a Window is shown".
        // It throws inside a window message, so it arrives through DispatcherUnhandledException above.
        var welcome = new OnboardingWindow();
        typeof(WizardWindow).GetMethod("ShowOnPrimary", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(welcome, null);
        app.Dispatcher.Invoke(() => welcome.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        if (!welcome.IsVisible || !welcome.IsLoaded) throw new InvalidOperationException("The welcome window did not open.");
        welcome.Close();
        Console.WriteLine("Welcome window opens on the primary monitor without an exception.");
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
        Border Fill(int row) => Descendants(rows.ItemContainerGenerator.ContainerFromIndex(row)).OfType<Border>().Single(b => b.Name == "LevelFill");
        Path Bolt(int row) => Descendants(rows.ItemContainerGenerator.ContainerFromIndex(row)).OfType<Path>().Single(b => b.Name == "Bolt");
        Color Resource(string key) => ((SolidColorBrush)app.Resources[key]).Color;
        if (!panel.IsVisible || !Bolt(0).IsVisible || ((SolidColorBrush)Fill(0).Background).Color != Resource("Battery.Charge"))
            throw new InvalidOperationException("A charging device at 10 % must be green with a bolt.");
        appMotion.SetValue(null, false);
        DeviceEntry Level(string key, int percent, DateTime? at = null) => new() { Key = key, DisplayName = key, IsConnected = true,
            Kind = DeviceKind.Mouse, Origin = "Dongle", Reading = BatteryReading.Percentage(percent, observedUtc: at) };
        panel.ShowResult(new RefreshResult { Devices = [Level("a", 1), Level("b", 40), Level("c", 80, DateTime.UtcNow.AddHours(-2)), Level("d", 100)] });
        Settle();
        double[] fills = Enumerable.Range(0, 4).Select(i => Fill(i).ActualWidth).ToArray();
        string[] colors = ["Battery.Low", "Battery.Fill", "Battery.Stale", "Battery.Fill"];
        if (fills[0] < 12 || Math.Abs(fills[1] - fills[3] * 0.4) > 1.5 || Math.Abs(fills[2] - fills[3] * 0.8) > 1.5 ||
            Enumerable.Range(0, 4).Any(i => ((SolidColorBrush)Fill(i).Background).Color != Resource(colors[i]) || Bolt(i).IsVisible))
            throw new InvalidOperationException($"The battery fill must follow the level and the state: {string.Join(", ", fills)}.");
        appMotion.SetValue(null, true);
        panel.Hide();
        Console.WriteLine($"Panel batteries: fill widths {string.Join(", ", fills.Select(w => w.ToString("0")))} for 1, 40, 80 and 100 %; colors for low, normal, old and charging verified.");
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
        // The open card draws the batteries of the main panel: same colors, fill by level, bolt only while charging, time left.
        appMotion.SetValue(null, false);
        Border CardFill(int row) => Descendants(expandedItems.ItemContainerGenerator.ContainerFromIndex(row)).OfType<Border>().Single(b => b.Name == "LevelFill");
        Path CardBolt(int row) => Descendants(expandedItems.ItemContainerGenerator.ContainerFromIndex(row)).OfType<Path>().Single(b => b.Name == "Bolt");
        var onCable = new DeviceEntry { Key = "e", DisplayName = "e", IsConnected = true, Kind = DeviceKind.Headset, Origin = "Dongle",
            Reading = BatteryReading.Percentage(50, chargeText: L.T("carregando", "charging")) };
        widget.ShowResult(new RefreshResult { Devices = [Level("a", 1), Level("b", 40), onCable, Level("c", 80, DateTime.UtcNow.AddHours(-2)), Level("d", 100)] });
        app.Dispatcher.Invoke(() => widget.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        double[] cardFills = Enumerable.Range(0, 5).Select(i => CardFill(i).ActualWidth).ToArray();
        string[] cardColors = ["Battery.Low", "Battery.Fill", "Battery.Charge", "Battery.Stale", "Battery.Fill"];
        if (cardFills[0] < 12 || Math.Abs(cardFills[1] - cardFills[4] * 0.4) > 1.5 || Math.Abs(cardFills[3] - cardFills[4] * 0.8) > 1.5 ||
            Enumerable.Range(0, 5).Any(i => ((SolidColorBrush)CardFill(i).Background).Color != Resource(cardColors[i]) || CardBolt(i).IsVisible != (i == 2)))
            throw new InvalidOperationException($"The open edge card must draw the level and the state like the panel: {string.Join(", ", cardFills)}.");
        widget.SetRates(new Dictionary<string, BatteryRates> { ["b"] = new(2, null) });
        if (((RowItem)expandedItems.Items[1]).Detail is not { } timeLeft || !timeLeft.Contains("20"))
            throw new InvalidOperationException("The open edge card must show the measured time left.");
        appMotion.SetValue(null, true);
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
        // Letting the button go ends the mouse capture at once (LostMouseCapture), which made the end of a drag look like a click.
        var movable = new WidgetWindow(new Settings { WidgetEnabled = true });
        int panelAsked = 0, placeSaved = 0;
        bool captured = false;
        movable.OpenPanelRequested += () => panelAsked++;
        movable.PositionChanged += () => placeSaved++;
        movable.ShowResult(Demo.Result(""));
        app.Dispatcher.Invoke(() => movable.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        void Press(RoutedEvent what) => movable.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
            System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = what });
        foreach (bool drag in new[] { false, true })
        {
            panelAsked = placeSaved = 0;
            Press(UIElement.MouseLeftButtonDownEvent);
            captured = movable.IsMouseCaptured;
            if (drag) typeof(WidgetWindow).GetField("_dragging", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(movable, true);   // what moving by 5 pixels does
            Press(UIElement.MouseLeftButtonUpEvent);
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (panelAsked != (drag ? 0 : 1) || placeSaved != (drag ? 1 : 0))
                throw new InvalidOperationException($"Edge widget {(drag ? "drag" : "click")}: panel asked for {panelAsked} times, position saved {placeSaved} times.");
        }
        movable.Close();
        Console.WriteLine(captured ? "Dragging the edge widget only moves it; a click opens the panel."
            : "Edge widget drag and click told apart (no mouse capture on this desktop, so without LostMouseCapture).");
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
        // The scan of the real taskbar runs every 2 s. Live elements, and asking for the taskbar anew each time, stayed in
        // memory for as long as the strip was on, in Explorer and here (2026-12-24).
        IntPtr realTaskbar = FindWindowForTest("Shell_TrayWnd", null);
        if (realTaskbar == IntPtr.Zero) Console.WriteLine("Taskbar scan not checked: there is no taskbar on this desktop.");
        else
        {
            var scanFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var scanMethod = indicatorType.GetMethod("TaskbarControls", scanFlags)!;
            var keptField = indicatorType.GetField("_taskbarElement", scanFlags)!;
            System.Windows.Automation.AutomationElementCollection ScanTaskbar() => (System.Windows.Automation.AutomationElementCollection)
                System.Threading.Tasks.Task.Run(() => scanMethod.Invoke(null, new object[] { realTaskbar })).Result!;
            System.Windows.Automation.AutomationElement KeptTaskbar() => ((ValueTuple<IntPtr, System.Windows.Automation.AutomationElement>)keptField.GetValue(null)!).Item2;
            var scanned = ScanTaskbar();
            var firstTaskbar = KeptTaskbar();
            bool live = scanned.Count > 0;
            try { if (live) _ = scanned[0].Current.IsEnabled; } catch (InvalidOperationException) { live = false; }
            ScanTaskbar();
            if (live || !ReferenceEquals(firstTaskbar, KeptTaskbar()))
                throw new InvalidOperationException("The taskbar scan holds live elements, or asks for the taskbar again every time.");
            Console.WriteLine($"Taskbar scan: {scanned.Count} controls, none of them live, through one kept taskbar element.");
        }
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
        // The bolt used to replace the device icon, so nobody could tell which device was charging (2026-12-25).
        {
            var stripRowType = eligible[0].GetType();
            var kind = stripRowType.GetProperty("Kind")!.GetValue(eligible[0])!;
            double percentEdge = 0;
            int oldLeft = 0;
            foreach (bool charging in new[] { false, true })
            {
                var one = Array.CreateInstance(stripRowType, 1);
                one.SetValue(Activator.CreateInstance(stripRowType, "smoke", "Smoke", kind, 50, charging, false, false, 0), 0);
                updateIndicatorWindow.Invoke(indicator, new object[] { one, options });
                var shapes = Descendants(taskbarRows).OfType<System.Windows.Shapes.Path>().Select(path => path.Data).ToArray();
                if (shapes.Length != (charging ? 2 : 1) || !ReferenceEquals(shapes[0], Icons.For((DeviceKind)kind)) ||
                    charging && !ReferenceEquals(shapes[1], Icons.Bolt))
                    throw new InvalidOperationException($"Taskbar strip, charging={charging}: expected the device icon{(charging ? " and the bolt" : " alone")}, found {shapes.Length} icons.");
                // At once, without waiting for the next look at the taskbar: wider to the left, the percentage stays where it is.
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var text = Descendants(taskbarRows).OfType<TextBlock>().Single();
                double edge = text.PointToScreen(new Point(text.ActualWidth, 0)).X;
                int left = Coord(rectOf.Invoke(null, new object[] { indicator })!, "Left");
                if (charging && (Math.Abs(edge - percentEdge) > 1 || left >= oldLeft))
                    throw new InvalidOperationException($"Plugging in moved the percentage from {percentEdge:0.0} to {edge:0.0}, window left edge {oldLeft} to {left}.");
                (percentEdge, oldLeft) = (edge, left);
            }
            Console.WriteLine("The taskbar strip keeps the device icon while charging and adds the bolt.");
        }
        updateIndicatorWindow.Invoke(indicator, new[] { selected, options });
        int normalWidth =Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") -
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
        // No room on either side (a taskbar aligned to the left): narrower beside the tray, hidden only when nothing fits.
        void Look(int freePixels, int times)
        {
            var buttons = System.Drawing.Rectangle.FromLTRB(bar.Left, bar.Top, tray.Left - 8 - freePixels, bar.Bottom);
            layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, buttons }));
            for (int i = 0; i < times; i++) placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        int Rows() => taskbarRows.Children.OfType<StackPanel>().Count(row => row.Visibility == Visibility.Visible);   // IsVisible is false in a hidden window
        int StripWidth() { var r = rectOf.Invoke(null, new object[] { indicator })!; return Coord(r, "Right") - Coord(r, "Left"); }
        Look(normalWidth + 40, 4);
        if (!indicator.IsVisible || StripWidth() != normalWidth || Rows() != eligible.Length) throw new InvalidOperationException("The strip did not come back at full size.");
        var widths = new List<string>();
        for (int free = normalWidth - 2; free > 30; free -= 10)
        {
            Look(free, 3);
            if (!indicator.IsVisible) { widths.Add($"{free}: hidden"); break; }
            var placed = rectOf.Invoke(null, new object[] { indicator })!;
            double drawn = taskbarRows.Children.OfType<StackPanel>().Where(row => row.IsVisible).Sum(row => row.DesiredSize.Width);
            double drawnPixels = drawn * VisualTreeHelper.GetDpi(indicator).DpiScaleX;
            if (Coord(placed, "Right") != tray.Left - 4 || StripWidth() > free || Rows() < 1 || drawnPixels > StripWidth() + 0.5)
                throw new InvalidOperationException($"{free} px free: strip {StripWidth()} px wide, drawn {drawnPixels:0.0} px, {Rows()} devices, right edge {Coord(placed, "Right")} instead of {tray.Left - 4}.");
            widths.Add($"{free}: {StripWidth()} px, {Rows()} devices");
        }
        if (indicator.IsVisible || Rows() != 1) throw new InvalidOperationException($"The strip was not reduced to one device before it was hidden: visible={indicator.IsVisible}, {Rows()} devices; {string.Join("; ", widths)}.");
        Look(normalWidth + 40, 6);
        if (!indicator.IsVisible || StripWidth() != normalWidth || Rows() != eligible.Length) throw new InvalidOperationException("The strip did not grow back to full size.");
        Console.WriteLine($"Filling taskbar aligned to the left ({normalWidth} px): {string.Join("; ", widths)}.");
        // A centered taskbar: at full size directly left of the first button, following it, and back when there is room.
        foreach (int start in new[] { bar.Left + 500, bar.Left + 478 })
        {
            layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, System.Drawing.Rectangle.FromLTRB(start, bar.Top, tray.Left - 60, bar.Bottom) }));
            for (int i = 0; i < 2; i++) placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
            var beside = rectOf.Invoke(null, new object[] { indicator })!;
            if (!indicator.IsVisible || Coord(beside, "Right") != start - 4 || StripWidth() != normalWidth || Rows() != eligible.Length)
                throw new InvalidOperationException($"The strip is not at full size directly left of the Start button at {start}: {beside}.");
        }
        layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, System.Drawing.Rectangle.FromLTRB(bar.Left + 520, bar.Top, tray.Left - normalWidth - 40, bar.Bottom) }));
        for (int i = 0; i < 3; i++) placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
        if (Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") != tray.Left - 4) throw new InvalidOperationException("The strip did not return from the Start button to the tray.");
        Console.WriteLine("Centered taskbar: the strip moves directly left of the Start button at full size, follows it and returns.");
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
        // A small window clicked over a fullscreen video: the video counts while it covers the area and is above the taskbar.
        // The sample window stands in for the video, the indicator for the taskbar, the sample's own bounds for the monitor.
        var coversTaskbar = native.GetMethod("CoversTaskbar", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        bool StillFullscreen(object area) => (bool)coversTaskbar.Invoke(null, new[] { (object)sampleHandle, taskbarHandle, area })!;
        if (StillFullscreen(shellBounds)) throw new InvalidOperationException("A window below the taskbar counted as fullscreen: the strip would stay away after Alt+Tab.");
        placeNative.Invoke(null, new[] { (object)sampleHandle, shellBounds, false, true });
        if (!StillFullscreen(shellBounds)) throw new InvalidOperationException("A window covering the taskbar did not count as fullscreen.");
        int Edge(string side) => (int)shellBounds.GetType().GetProperty(side)!.GetValue(shellBounds)!;
        var widerArea = Activator.CreateInstance(shellBounds.GetType(), Edge("Left"), Edge("Top"), Edge("Right") + 1, Edge("Bottom"))!;
        if (StillFullscreen(widerArea)) throw new InvalidOperationException("A window smaller than the monitor counted as fullscreen.");
        ShowWindowForTest(sampleHandle, 0);
        if (StillFullscreen(shellBounds)) throw new InvalidOperationException("A hidden window counted as fullscreen.");
        ShowWindowForTest(sampleHandle, 8);   // SW_SHOWNA
        placeNative.Invoke(null, new[] { (object)taskbarHandle, rectOf.Invoke(null, new object[] { indicator })!, false, true });
        Console.WriteLine("A fullscreen window behind the front window counts only while it covers the monitor and the taskbar.");
        // The guard thread: the sample window stands in for the taskbar and is put on top again and again while the
        // time until the strip is back above it is measured.
        var guardType = assembly.GetType("BatteryTray.Ui.TaskbarStripGuard")!;
        var guard = Activator.CreateInstance(guardType, taskbarHandle, sampleHandle, Activator.CreateInstance(assembly.GetType("BatteryTray.Core.TaskbarRaisePolicy")!), null, null, null, null)!;
        guardType.GetField("HideInFullscreen")!.SetValue(guard, false);
        guardType.GetMethod("NoteInteraction")!.Invoke(guard, null);
        bool Covered() => ((bool Valid, bool Visible, int Cloak, bool BehindShell, int CloakResult))readHealth.Invoke(null, new object[] { taskbarHandle, sampleHandle })!
            is { BehindShell: true };
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        System.Threading.Thread.Sleep(100);
        // Timed on its own thread, from the moment SetWindowPos returns. The guard can be done before that, so this only
        // catches a late or missing raise; it is not the latency itself (measured separately, see docs/TASKBAR-ZORDER-TR.md).
        double[] TimeGuard(bool uiBusy)
        {
            var times = new List<double>();
            for (int i = 0; i < 20; i++)
            {
                guardType.GetMethod("NoteInteraction")!.Invoke(guard, null);
                var measured = System.Threading.Tasks.Task.Run(() =>
                {
                    placeNative.Invoke(null, new[] { (object)sampleHandle, shellBounds, false, true });
                    long since = System.Diagnostics.Stopwatch.GetTimestamp();
                    while (Covered() && System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds < 500) System.Threading.Thread.SpinWait(200);
                    return System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds;
                });
                while (!measured.IsCompleted)
                {
                    app.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    if (uiBusy) System.Threading.Thread.Sleep(20);   // the UI thread answers nothing meanwhile
                }
                times.Add(measured.Result);
            }
            times.Sort();
            return times.ToArray();
        }
        var idle = TimeGuard(uiBusy: false);
        var busy = TimeGuard(uiBusy: true);
        // A raise is counted a moment after the strip is back on top (about 2 ms), so the last one may not be counted yet.
        for (int wait = 0; wait < 50 && (int)guardType.GetProperty("Raises")!.GetValue(guard)! < 40; wait++)
        {
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            System.Threading.Thread.Sleep(10);
        }
        ((IDisposable)guard).Dispose();
        Console.WriteLine($"Strip guard, UI idle: back on top after {idle[10]:0.00} ms (median), {idle[18]:0.00} ms (19 of 20), {idle[^1]:0.00} ms (longest).");
        Console.WriteLine($"Strip guard, UI busy: back on top after {busy[10]:0.00} ms (median), {busy[18]:0.00} ms (19 of 20), {busy[^1]:0.00} ms (longest). raises={guardType.GetProperty("Raises")!.GetValue(guard)}");
        if (idle.Concat(busy).Any(ms => ms >= 500) || (int)guardType.GetProperty("Raises")!.GetValue(guard)! < 40)
            throw new InvalidOperationException("The strip guard missed a time the taskbar went above the strip.");
        if (idle[10] > 16) throw new InvalidOperationException("The strip guard takes longer than one frame to put the strip back.");
        // A tray icon being dragged: the stand-in taskbar goes on top 300 times in a row, with no foreground event. The
        // ordinary rules allow 10 of those in 10 s and must still do so when nothing is dragged.
        (int Raises, int StillCovered, double Back, bool Disturbed) RunDrag(bool held)
        {
            bool button = held;
            using var dragGuard = (IDisposable)Activator.CreateInstance(guardType, taskbarHandle, sampleHandle,
                Activator.CreateInstance(assembly.GetType("BatteryTray.Core.TaskbarRaisePolicy")!), null, null, null, (Func<bool>)(() => Volatile.Read(ref button)))!;
            guardType.GetField("HideInFullscreen")!.SetValue(dragGuard, false);
            System.Threading.Thread.Sleep(150);
            int covered = 0;
            var pushing = System.Threading.Tasks.Task.Run(() =>
            {
                for (int i = 0; i < 300; i++)
                {
                    placeNative.Invoke(null, new[] { (object)sampleHandle, shellBounds, false, true });
                    long since = System.Diagnostics.Stopwatch.GetTimestamp();
                    while (System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds < 8) System.Threading.Thread.SpinWait(200);
                    if (Covered()) covered++;
                }
            });
            while (!pushing.IsCompleted) app.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            pushing.GetAwaiter().GetResult();
            System.Threading.Thread.Sleep(200);
            int raises = (int)guardType.GetProperty("Raises")!.GetValue(dragGuard)!;
            if (held && !Covered()) throw new InvalidOperationException("The strip came back while the icon was still held.");
            Volatile.Write(ref button, false);   // let go; no further z-order event follows
            long released = System.Diagnostics.Stopwatch.GetTimestamp();
            while (held && Covered() && System.Diagnostics.Stopwatch.GetElapsedTime(released).TotalMilliseconds < 2000)
            {
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);   // SetWindowPos from the guard waits for this thread
                System.Threading.Thread.Sleep(5);
            }
            if (held && Covered()) throw new InvalidOperationException("The strip stayed under the taskbar after a tray icon was dragged.");
            bool disturbed = (long)guardType.GetField("_eventTick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(dragGuard)! != 0;
            return (raises, covered, System.Diagnostics.Stopwatch.GetElapsedTime(released).TotalMilliseconds, disturbed);
        }
        var dragged = RunDrag(held: true);
        // Another window coming to the front (someone uses the PC) allows 60 raises for 1.5 s, by design: measure again then.
        var undragged = RunDrag(held: false);
        for (int again = 0; again < 4 && undragged.Disturbed; again++) undragged = RunDrag(held: false);
        placeNative.Invoke(null, new[] { (object)taskbarHandle, rectOf.Invoke(null, new object[] { indicator })!, false, true });
        Console.WriteLine($"Tray icon drag, 300 times above the strip: raises={dragged.Raises}, covered={dragged.StillCovered}, back {dragged.Back:0} ms after letting go; without a drag: raises={undragged.Raises}, covered={undragged.StillCovered}.");
        if (dragged.Raises > 3 || dragged.StillCovered < 295 || dragged.Back > 600) throw new InvalidOperationException("The strip flickers while a tray icon is dragged, or comes back late.");
        if (undragged.Raises > 12) throw new InvalidOperationException("The limit on raises without a drag is gone.");
        // Fullscreen by resize only, as a browser does it: another process resizes a tiny hidden window that stands in
        // for the program in front; wider than 100 px stands in for "covers the monitor". Nothing shows on the screen.
        using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--resizer")
            { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!)
        {
            var front = (IntPtr)long.Parse(other.StandardOutput.ReadLine()!);
            var noticed = new System.Threading.AutoResetEvent(false);
            int Width(IntPtr window) { GetWindowRectForTest(window, out var r); return r.Right - r.Left; }
            var follower = (IDisposable)Activator.CreateInstance(guardType, taskbarHandle, sampleHandle,
                Activator.CreateInstance(assembly.GetType("BatteryTray.Core.TaskbarRaisePolicy")!),
                (Action)(() => noticed.Set()), (Func<IntPtr>)(() => front), (Func<IntPtr, bool>)(window => Width(window) > 100), null)!;
            System.Threading.Thread.Sleep(150);
            var resizeTimes = new List<double>();
            for (int i = 0; i < 20; i++)
            {
                long since = System.Diagnostics.Stopwatch.GetTimestamp();
                other.StandardInput.WriteLine(i % 2 == 0 ? "300" : "20");
                if (!noticed.WaitOne(1000)) throw new InvalidOperationException($"Entering or leaving fullscreen was not noticed (step {i}).");
                resizeTimes.Add(System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds);
            }
            other.StandardInput.WriteLine("25");
            if (noticed.WaitOne(200)) throw new InvalidOperationException("An ordinary resize counted as a fullscreen change.");
            follower.Dispose();
            other.StandardInput.Close();
            resizeTimes.Sort();
            Console.WriteLine($"Fullscreen by resize noticed after {resizeTimes[10]:0.0} ms (median), {resizeTimes[^1]:0.0} ms (longest) of 20.");
            if (resizeTimes[10] > 50) throw new InvalidOperationException("Noticing fullscreen takes too long.");
        }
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
        // Just after an Explorer restart the right side can look full for a moment: wait instead of flashing beside Start.
        {
            var placed = layoutState.GetValue(indicator)!;
            var state = indicatorType.GetField("_state", indicatorFlags)!.GetValue(indicator)!;
            var leftNotBefore = indicatorType.GetField("_leftNotBefore", indicatorFlags)!;
            indicator.Hide();
            state.GetType().GetMethod("Invalidate")!.Invoke(state, new object[] { false });
            leftNotBefore.SetValue(indicator, Environment.TickCount64 + 60_000);
            layoutState.SetValue(indicator, (IntPtr.Zero, bar, tray.Left, new[] { tray, new System.Drawing.Rectangle(tray.Left - 100, bar.Top, 100, bar.Height) }));
            placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
            if (indicator.IsVisible) throw new InvalidOperationException("The strip flashed beside Start right after an Explorer restart.");
            layoutState.SetValue(indicator, placed);
            placeIndicator.Invoke(indicator, new object[] { true, "smoke-test" });
            if (!indicator.IsVisible || Coord(rectOf.Invoke(null, new object[] { indicator })!, "Right") != Coord(indicatorBounds, "Right"))
                throw new InvalidOperationException("The strip did not come back on the right after an Explorer restart.");
            leftNotBefore.SetValue(indicator, 0L);
        }
        // Minimized by another program (seen 2026-12-30): back at once, same place and size, and nothing else activated.
        var minimizable = new WidgetWindow(new Settings { WidgetEnabled = true });
        minimizable.ShowResult(Demo.Result(""));
        minimizable.Show();
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        foreach (var victim in new Window[] { indicator, minimizable })
        {
            var minimizedHandle = new System.Windows.Interop.WindowInteropHelper(victim).Handle;
            for (int round = 0; round < 5; round++)
            {
                var placeBefore = rectOf.Invoke(null, new object[] { victim })!;
                ShowWindowForTest(minimizedHandle, 7);   // SW_SHOWMINNOACTIVE
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var placeAfter = rectOf.Invoke(null, new object[] { victim })!;
                if (victim.WindowState != WindowState.Normal || !victim.IsVisible || victim.IsActive || !placeBefore.Equals(placeAfter))
                    throw new InvalidOperationException($"{victim.GetType().Name} stayed minimized or moved: {victim.WindowState}, {placeBefore} to {placeAfter}.");
            }
        }
        minimizable.Close();
        Console.WriteLine("Taskbar strip and edge widget come back at once after being minimized.");
        // Explorer restarted: the layout belongs to a taskbar window that is not there any more.
        var staleLayout = layoutState.GetValue(indicator)!;
        layoutState.SetValue(indicator, (new IntPtr(0x7FFFFFF0), bar, tray.Left, new[] { tray }));
        placeIndicator.Invoke(indicator, new object[] { false, "smoke-test" });
        if (indicator.IsVisible)
            throw new InvalidOperationException("The strip stayed on screen for a taskbar that no longer exists.");
        layoutState.SetValue(indicator, staleLayout);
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
        // A saved dialog stays saved while it fades out, also when Esc comes on top of it.
        var modal = (Window)Activator.CreateInstance(settingsType, optionsOwner, options, devices)!;
        modal.ContentRendered += (_, _) => { modal.DialogResult = true; if (modal.IsVisible) modal.Close(); };
        if (modal.ShowDialog() != true || modal.IsVisible)
            throw new InvalidOperationException("The dialog lost its result while fading out.");
        if (app.TryFindResource(typeof(ToolTip)) is not Style)
            throw new InvalidOperationException("Tooltips still use the white box of Windows.");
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
            new Settings { HistoryEnabled = true }, historyLoader, new BatteryRates(5.5, 40))!;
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
        if (!Descendants(historyWindow).OfType<TextBlock>().Any(block => block.Text.Contains("kaldı") || block.Text.Contains("dolar")) ||
            Descendants(historyWindow).OfType<TextBlock>().Any(block => block.Text.Contains("· —")))
            throw new InvalidOperationException("The history window lacks the time left of the panel, or shows a row without a value.");
        CheckSettingsDialog(historyWindow);
        CheckGlassDialog(historyWindow, optionsOwner);
        historyWindow.Close();
        Console.WriteLine("Battery history window, chart and three periods verified.");
        var leftPanel = new PanelWindow(new Settings());
        leftPanel.ShowResult(Demo.Result(""));
        leftPanel.SetRates(Demo.Result("").Devices.ToDictionary(d => d.Key, _ => new BatteryRates(5.5, 40)));
        leftPanel.ShowNearTray();
        KeepOpen(leftPanel);
        app.Dispatcher.Invoke(() => leftPanel.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        int leftShown = Descendants(leftPanel).OfType<TextBlock>().Count(block => block.IsVisible && block.Text.EndsWith("kaldı", StringComparison.Ordinal));
        if (leftShown == 0) throw new InvalidOperationException("The time left did not appear on the panel rows.");
        // LEFT SHOT
        leftPanel.SetRates(new Dictionary<string, BatteryRates>());
        app.Dispatcher.Invoke(() => leftPanel.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        if (Descendants(leftPanel).OfType<TextBlock>().Any(block => block.IsVisible && block.Text.EndsWith("kaldı", StringComparison.Ordinal)))
            throw new InvalidOperationException("The time left must disappear with the history.");
        leftPanel.Close();
        Console.WriteLine($"Time left appears on {leftShown} panel rows and leaves with the history.");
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
        KeepOpen(optionsOwner);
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
        FrameworkElement Part(string name) => (FrameworkElement)loadedSettingsPage.FindName(name);
        void Click(FrameworkElement button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            optionsOwner.UpdateLayout();
        }
        var settingsMenu = (Border)Part("SettingsMenu");
        var settingsBody = (Panel)((ScrollViewer)Part("SettingsScroller")).Content;
        var settingsTitle = (TextBlock)Part("SettingsTitle");
        var menuRows = Descendants(settingsMenu).OfType<Button>().ToList();
        // A section is shown when anything after its header is visible (the header itself hides when the page title repeats it).
        string[] VisibleSections()
        {
            var shown = new List<string>();
            string current = "";
            foreach (UIElement item in settingsBody.Children)
            {
                if (item == Part("SettingsMenu") || item == Part("ResetSettingsCategoryButton")) continue;
                if (item is TextBlock { Tag: string tag }) current = tag;
                else if (item.Visibility == Visibility.Visible && !shown.Contains(current)) shown.Add(current);
            }
            return shown.ToArray();
        }
        void CheckMenu(string when)
        {
            if (!settingsMenu.IsVisible || !search.IsVisible || VisibleSections().Length != 0 || settingsTitle.Text != "Ayarlar" ||
                Part("ResetSettingsCategoryButton").Visibility == Visibility.Visible)
                throw new InvalidOperationException($"The settings menu is not clean {when}: {string.Join(",", VisibleSections())}.");
        }
        CheckMenu("on opening");
        var pages = new (string Key, string Title, string[] Sections, bool Reset)[]
        {
            ("devices", "Cihazlar", ["devices", "history"], true),
            ("notifications", "Bildirimler", ["notifications", "game"], true),
            ("appearance", "Görünüm", ["appearance"], true),
            ("indicators", "Pil göstergeleri", ["tray", "edge", "taskbar", "desktop"], true),
            ("general", "Genel", ["general", "language", "shortcuts", "updates"], false),
            ("advanced", "Gelişmiş", ["reading", "performance", "diagnostics", "backup", "advanced"], false),
        };
        if (!menuRows.Select(row => (string)row.Tag).SequenceEqual(pages.Select(page => page.Key).Append("about")))
            throw new InvalidOperationException("The settings menu does not list the expected pages.");
        var reachable = pages.SelectMany(page => page.Sections).Append("about").Order();
        if (!reachable.SequenceEqual(settingsBody.Children.OfType<TextBlock>().Where(header => header.Tag is string).Select(header => (string)header.Tag).Order()))
            throw new InvalidOperationException("A settings section belongs to no page.");
        void OpenPage(string key) => Click(menuRows.Single(row => (string)row.Tag == key));
        for (int round = 0; round < 10; round++)
            foreach (var expected in pages)
            {
                OpenPage(expected.Key);
                if (settingsTitle.Text != expected.Title || settingsMenu.IsVisible || search.IsVisible || !VisibleSections().SequenceEqual(expected.Sections) ||
                    (Part("ResetSettingsCategoryButton").Visibility == Visibility.Visible) != expected.Reset)
                    throw new InvalidOperationException($"Settings page {expected.Key}: title={settingsTitle.Text}, sections={string.Join(",", VisibleSections())}.");
                if (settingsBody.Children.OfType<TextBlock>().Any(header => header.Tag is string && header.IsVisible && header.Text == expected.Title))
                    throw new InvalidOperationException($"Settings page {expected.Key} repeats its title.");
                Click(Part("BackButton"));
                CheckMenu($"after {expected.Key}");
            }
        Console.WriteLine("Settings menu opens each page with only its sections; back returns to a clean menu (10 rounds).");

        // Accent color: every swatch is stored and repaints at once; low and charging never change; text stays readable in both themes.
        {
            OpenPage("appearance");
            var accentSettings = (Settings)typeof(PanelWindow).GetField("_settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(optionsOwner)!;
            var palette = (StackPanel)Part("AccentPalette");
            Color ThemeColor(string key) => ((SolidColorBrush)app.Resources[key]).Color;
            Color[] Fixed() => [ThemeColor("Battery.Low"), ThemeColor("Battery.Charge")];
            string oldMode = accentSettings.ColorMode, oldAppearance = accentSettings.Appearance;
            accentSettings.Appearance = "solid";
            foreach (string mode in new[] { "light", "dark" })
            {
                accentSettings.ColorMode = mode;
                Theme.Apply(accentSettings);
                var untouched = Fixed();
                Color normal = ThemeColor("Battery.Fill"), surface = mode == "dark" ? Color.FromRgb(0x24, 0x24, 0x24) : Color.FromRgb(0xF3, 0xF3, 0xF3);
                var seen = new HashSet<Color> { normal };
                foreach (RadioButton swatch in palette.Children.OfType<RadioButton>().Reverse())
                {
                    if (!swatch.IsVisible || swatch.TranslatePoint(new Point(swatch.ActualWidth, 0), palette).X > ((FrameworkElement)palette.Parent).ActualWidth + 6)
                        throw new InvalidOperationException($"Accent swatch {swatch.Tag} is not fully visible.");
                    swatch.IsChecked = true;
                    string saved = System.IO.File.ReadAllText(System.IO.Path.Combine(testData, "settings.json"));
                    if (accentSettings.AccentColor != (string)swatch.Tag || !saved.Contains($"\"AccentColor\": \"{swatch.Tag}\""))
                        throw new InvalidOperationException($"Accent {swatch.Tag} was not stored.");
                    if (((TextBlock)Part("AccentName")).Text != System.Windows.Automation.AutomationProperties.GetName(swatch))
                        throw new InvalidOperationException($"Accent {swatch.Tag} is not named.");
                    if (!Fixed().SequenceEqual(untouched)) throw new InvalidOperationException($"Accent {swatch.Tag} changed the low or charging color.");
                    if (ThemeColor("Battery.Fill") != ThemeColor("Accent.Text") || Theme.Contrast(ThemeColor("Accent.Text"), surface) < 4.5 ||
                        Theme.Contrast(ThemeColor("Accent"), ThemeColor("Accent.Foreground")) < 4.5)
                        throw new InvalidOperationException($"Accent {swatch.Tag} is not readable in the {mode} theme.");
                    if ((string)swatch.Tag is not ("default" or "windows") && !seen.Add(ThemeColor("Battery.Fill")))
                        throw new InvalidOperationException($"Accent {swatch.Tag} looks like another one.");
                }
                if (ThemeColor("Battery.Fill") != normal) throw new InvalidOperationException("The default accent did not come back.");
            }
            (accentSettings.ColorMode, accentSettings.Appearance) = (oldMode, oldAppearance);
            Theme.Apply(Appearance.Solid, colorMode: "dark");
            Click(Part("BackButton"));
            Console.WriteLine($"Accent color: {palette.Children.Count} choices stored, applied and readable in both themes; low and charging stay fixed.");
        }

        search.Text = "Performans";
        optionsOwner.UpdateLayout();
        if (!Part("PollingModeChoice").IsVisible || settingsMenu.IsVisible)
            throw new InvalidOperationException("Translated performance section was not found.");
        search.Text = "lisans";
        optionsOwner.UpdateLayout();
        if (!Part("AboutButton").IsVisible) throw new InvalidOperationException("Search did not find the about entry.");
        var hiddenMatch = Descendants(Part("NotificationDetails")).OfType<TextBlock>().FirstOrDefault()?.Text
            ?? ((TextBlock)((DockPanel)((Border)((StackPanel)Part("NotificationDetails")).Children[0]).Child).Children[1]).Text;
        search.Text = hiddenMatch;
        optionsOwner.UpdateLayout();
        if (!Part("NotificationDetails").IsVisible) throw new InvalidOperationException("Search did not open the options that hold the match.");
        search.Text = "NoSuchSetting9273";
        if (Part("SettingsSearchEmpty").Visibility != Visibility.Visible)
            throw new InvalidOperationException("Empty settings search state did not appear.");
        Click(Part("BackButton"));
        if (search.Text.Length != 0 || !optionsOwner.IsShowingSettings) throw new InvalidOperationException("Back did not leave the search results.");
        CheckMenu("after a search");
        Console.WriteLine("Settings search spans every page, opens hidden matches and returns to the menu.");

        OpenPage("advanced");
        var autoRead = (ComboBox)Part("AutoReadChoice");
        var autoSettings = (Settings)typeof(PanelWindow).GetField("_settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(optionsOwner)!;
        if (!autoRead.IsVisible || autoRead.SelectedValue as string != "5" || autoSettings.AutoReadMinutes != 5)
            throw new InvalidOperationException("Automatic refresh must be offered and start at 5 minutes.");
        autoRead.SelectedValue = "1";
        if (autoSettings.AutoReadMinutes != 1) throw new InvalidOperationException("Choosing every minute was not stored.");
        if (!System.IO.File.Exists(System.IO.Path.Combine(testData, "settings.json"))) throw new InvalidOperationException("The choice was not saved in the test folder.");
        autoRead.SelectedValue = "5";
        Console.WriteLine("Automatic refresh is offered in the battery reading page and stores the choice.");
        var choice = (ComboBox)Part("PollingModeChoice");
        choice.ApplyTemplate();
        var choicePopup = (System.Windows.Controls.Primitives.Popup)choice.Template.FindName("PART_Popup", choice)!;
        // A click elsewhere while this runs takes the mouse capture and Windows closes the list: open it again.
        for (int attempt = 0; attempt < 3 && !choicePopup.IsOpen; attempt++)
        {
            choice.IsDropDownOpen = true;
            app.Dispatcher.Invoke(() => optionsOwner.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        }
        if (!choicePopup.IsOpen || choice.ItemContainerGenerator.ContainerFromIndex(0) is not ComboBoxItem)
            throw new InvalidOperationException("The themed choice popup did not render items.");
        foreach (string colorMode in new[] { "dark", "light" })
        {
            Theme.Apply(Appearance.Glass, glassOpacity: 0, colorMode: colorMode);
            if (choicePopup.Child is not Border { Background: SolidColorBrush { Color.A: 255 } })
                throw new InvalidOperationException("The choice popup must cover content at minimum glass opacity.");
        }
        Theme.Apply(Appearance.Solid, colorMode: "dark");
        choice.IsDropDownOpen = false;
        if (Part("PanelHotkeyBox") is not TextBox panelShortcut || Part("RefreshHotkeyBox") is not TextBox refreshShortcut ||
            !ReferenceEquals(search.Style, panelShortcut.Style) || !ReferenceEquals(search.Style, refreshShortcut.Style))
            throw new InvalidOperationException("Shortcut fields must use the settings input style.");
        Click(Part("BackButton"));
        OpenPage("notifications");
        int switchesOn = 0;
        foreach (var item in Descendants(settingsBody).OfType<System.Windows.Controls.Primitives.ToggleButton>().Where(item => item.IsVisible && Motion.GetSwitch(item)))
        {
            var knob = (System.Windows.Shapes.Ellipse)item.Template.FindName("Knob", item);
            double at = (knob.RenderTransform as TranslateTransform)?.X ?? 0;
            if (Math.Abs(at - (item.IsChecked == true ? 20 : 0)) > 0.5)
                throw new InvalidOperationException($"The knob of {item.Name} is at {at} while the switch is {(item.IsChecked == true ? "on" : "off")}.");
            if (item.IsChecked == true) switchesOn++;
        }
        if (switchesOn < 3) throw new InvalidOperationException("The notifications page should open with switches that are on.");
        Console.WriteLine("Switches that are on open with the knob on the right.");
        var reminder = (System.Windows.Controls.Primitives.ToggleButton)Part("ChargeReminderSwitch");
        if (!reminder.IsVisible || reminder.IsChecked == true || Part("ChargeReminderDetails").IsVisible)
            throw new InvalidOperationException("The unplug reminder must be offered, off, with its level hidden.");
        reminder.IsChecked = true;
        Click(reminder);
        optionsOwner.UpdateLayout();
        ((Slider)Part("ChargeReminderSlider")).Value = 85;
        if (!autoSettings.ChargeReminderEnabled || !Part("ChargeReminderDetails").IsVisible || autoSettings.ChargeReminderLevel != 85 ||
            ((TextBlock)Part("ChargeReminderValue")).Text != "85%")
            throw new InvalidOperationException("The unplug reminder level was not shown or stored.");
        var unplugNotice = new Notice("k", "Kulaklık", DeviceKind.Headset, NoticeKind.Unplug, "80%", Percent: 80);
        if (unplugNotice.State != "80% · Fişten çekebilirsin" || unplugNotice.Balloon.Title != "Şarj yeterli")
            throw new InvalidOperationException("The unplug reminder text is not Turkish.");
        Console.WriteLine("Unplug reminder is off at first, shows its level when on and stores it.");
        var notificationDetails = (StackPanel)Part("NotificationDetails");
        var notificationExpander = (Expander)LogicalTreeHelper.GetParent(notificationDetails);
        notificationExpander.IsExpanded = true;
        optionsOwner.UpdateLayout();
        if (!notificationDetails.IsVisible || Descendants(notificationDetails).OfType<TextBox>().Count() != 2 ||
            Descendants(notificationDetails).OfType<System.Windows.Controls.Primitives.ToggleButton>().Count() != 7)
            throw new InvalidOperationException("The themed notification options did not expand.");
        notificationExpander.IsExpanded = false;
        Console.WriteLine("Themed settings selectors, notification switches and quiet hours verified.");

        // What TrayController does when a theme change recreates the panel.
        typeof(PanelWindow).GetMethod("OpenSettings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(string)])!
            .Invoke(optionsOwner, ["appearance"]);
        optionsOwner.UpdateLayout();
        if (settingsTitle.Text != "Görünüm") throw new InvalidOperationException("Settings did not reopen on the requested page.");
        // SHOTS
        optionsOwner.OpenSettings();
        optionsOwner.UpdateLayout();
        CheckMenu("after opening settings again");
        Console.WriteLine("Settings can reopen on a page, and open on the menu otherwise.");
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
        var closeDeadline = DateTime.UtcNow.AddSeconds(2); // it fades out first
        while (diagnosticWindow.IsVisible && DateTime.UtcNow < closeDeadline)
            app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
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
            // Right-click menu: devices on top, then the commands; settings open from it.
            {
                resultField.SetValue(controller, Demo.Result(""));
                var fillMenu = typeof(TrayController).GetMethod("FillMenu", flags)!;
                var notifyIcon = (System.Windows.Forms.NotifyIcon)typeof(TrayController).GetField("_tray", flags)!.GetValue(controller)!;
                var menu = notifyIcon.ContextMenuStrip!;
                fillMenu.Invoke(controller, null);
                var expectedRows = PanelView.MainRows(Demo.Result("").Devices, trayOnlySettings.LowBatteryThreshold, DateTime.UtcNow, trayOnlySettings);
                var items = menu.Items.Cast<System.Windows.Forms.ToolStripItem>().ToList();
                string[] commands = items.Where(item => item is not System.Windows.Forms.ToolStripSeparator).Select(item => item.Text!).TakeLast(5).ToArray();
                if (items[0].Text != expectedRows[0].Name || !items[0].AccessibleName!.Contains(PanelView.ValueText(expectedRows[0])) ||
                    !commands.SequenceEqual(new[] { "Paneli aç", "Şimdi yenile", "Pil özetini kopyala", "Ayarlar", "Çıkış" }))
                    throw new InvalidOperationException("Tray menu content: " + string.Join(" | ", items.Select(item => item.Text)));
                foreach (string mode in new[] { "dark", "light" })
                {
                    Theme.Apply(Appearance.Solid, colorMode: mode);
                    fillMenu.Invoke(controller, null);
                    var filled = menu.PreferredSize;
                    menu.Show(new System.Drawing.Point(right - 10, bottom - 10), System.Windows.Forms.ToolStripDropDownDirection.AboveLeft);
                    app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    if (!menu.Visible || menu.Bounds.Right > right || menu.Bounds.Bottom > bottom || menu.Size != filled || menu.Height < 200)
                        throw new InvalidOperationException($"Tray menu placement: {menu.Bounds}, expected size {filled}.");
                    var cut = menu.Items.Cast<System.Windows.Forms.ToolStripItem>().FirstOrDefault(item => item is not System.Windows.Forms.ToolStripSeparator && (item.Width < 220 || item.Bounds.Right > menu.ClientSize.Width));
                    if (cut is not null) throw new InvalidOperationException($"Tray menu cuts \"{cut.Text}\": {cut.Bounds} in {menu.ClientSize}.");
                    using var picture = new System.Drawing.Bitmap(menu.Width, menu.Height);
                    menu.DrawToBitmap(picture, new System.Drawing.Rectangle(System.Drawing.Point.Empty, menu.Size));
                    float background = picture.GetPixel(menu.Width / 2, 2).GetBrightness();
                    if (mode == "dark" ? background > 0.3f : background < 0.8f) throw new InvalidOperationException($"Tray menu ignores the {mode} theme.");
                    // MENU SHOT
                    menu.Close();
                }
                Theme.Apply(Appearance.Solid, colorMode: "dark");
                fillMenu.Invoke(controller, null);
                menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Single(item => item.Text == "Ayarlar").PerformClick();
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var fromMenu = (PanelWindow)typeof(TrayController).GetField("_panel", flags)!.GetValue(controller)!;
                if (!fromMenu.IsVisible || !fromMenu.IsShowingSettings) throw new InvalidOperationException("The tray menu did not open settings.");
                fromMenu.Hide();
                typeof(TrayController).GetMethod("ReleaseHiddenPanel", flags)!.Invoke(controller, null);
                resultField.SetValue(controller, new RefreshResult { Devices = [] });
                fillMenu.Invoke(controller, null);
                if (menu.Items[0].Enabled || menu.Items[0].Text != L.T("Nenhum aparelho com bateria", "No device with battery"))
                    throw new InvalidOperationException("The tray menu has no empty state.");
                Console.WriteLine("Tray menu lists devices and commands, follows both themes, fits above the taskbar and opens settings.");
            }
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
            Console.WriteLine("Tray integration released a hidden panel and restored its expansion state.");
            // "Allow" while a full reading is running: that one started without the permission, so one more must follow it.
            // The demo reading takes 1.5 s and asks no device.
            var waiting = (System.Collections.Concurrent.ConcurrentDictionary<string, string>)typeof(BatteryTray.Interop.HidRequest)
                .GetField("_waiting", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
            var turns = typeof(TrayController).GetField("_turns", flags)!.GetValue(controller)!;
            var fullTurn = typeof(ReadingTurns).GetField("_full", flags)!;
            bool Reading() => (int)fullTurn.GetValue(turns)! != 0;
            void WaitUntil(Func<bool> done, string otherwise)
            {
                for (long until = Environment.TickCount64 + 10000; !done(); System.Threading.Thread.Sleep(10))
                {
                    if (Environment.TickCount64 > until) throw new InvalidOperationException(otherwise);
                    app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                }
            }
            WaitUntil(() => !Reading(), "The reading at start did not end.");
            const string testDevice = "0000:0000/smoke-test";
            waiting[testDevice] = "0000:0000";
            var beforeReading = resultField.GetValue(controller);
            typeof(TrayController).GetMethod("BeginRefresh", flags)!.Invoke(controller, new object[] { false });
            if (!Reading()) throw new InvalidOperationException("The reading did not start.");
            typeof(TrayController).GetMethod("Allow", flags)!.Invoke(controller, new object[] { testDevice });
            waiting.TryRemove(testDevice, out _);
            WaitUntil(() => !ReferenceEquals(beforeReading, resultField.GetValue(controller)), "The reading did not end.");
            if (!trayOnlySettings.AskAllowedDevices.Contains(testDevice) || !Reading())
                throw new InvalidOperationException("A permission given during a reading was not followed by another reading.");
            WaitUntil(() => !Reading(), "The reading after the permission did not end.");
        }
        Console.WriteLine("A permission given during a reading is saved and followed by exactly one more reading.");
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

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr CreateWindowForTest(uint exStyle, string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowForTest(string type, string title);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    private static extern bool SetWindowPosForTest(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    private struct TestRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowRect")]
    private static extern bool GetWindowRectForTest(IntPtr hwnd, out TestRect rect);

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






















