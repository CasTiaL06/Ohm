using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryTray.Core;
using RectPx = System.Drawing.Rectangle;

namespace BatteryTray.Ui;

internal sealed class TaskbarIndicatorWindow : Window
{
    // Right edge fixed, like the window itself: a wider row grows to the left and never pushes the percentages aside.
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private IReadOnlyList<TaskbarDevice> _rows = [];
    private readonly List<Size> _sizes = new();
    private TaskbarIndicatorSettings? _options;
    private (IntPtr Shell, RectPx Bar, int Anchor, RectPx[] Occupied)? _layout;   // last verified layout, null = none
    private string _anchorSource = "";
    private Native.PixelRect _bounds;
    private static int _layoutWorker, _helperRuns;
    private static readonly SemaphoreSlim HelperSlot = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private long _nextDesktopRecovery, _nextScan, _scanMsTotal, _scanMsMax, _foregroundTick, _interactionTick;
    private DateTime? _lastLayoutUtc;
    private readonly Dictionary<string, long> _logTimes = new();

    private IntPtr _hwnd, _foregroundHook;
    private Native.WinEventProc? _foregroundProc;   // kept alive for the native hook
    private readonly DispatcherTimer _settle = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(TaskbarRaisePolicy.SettleOffsetsMs[0]) };
    private readonly TaskbarRaisePolicy _raise = new();
    private TaskbarStripGuard? _guard;
    private int _settleStep;
    private bool _inTransition, _fullscreenHidden;
    private bool? _lastFullscreen;
    private long _needFreshLayoutSince, _layoutStampTick;
    private IntPtr[] _shellHooks = [];
    private IntPtr _hookedShell;
    private Process? _shellProcess;   // its end is the earliest sign that the taskbar is gone
    private Native.WinEventProc? _shellProc;
    // Event-driven scans: a foreground change (app opened/closed/switched) starts a short burst of scans, and a
    // pending side change is confirmed every ~200 ms. No scan runs faster than that and none runs when nothing happens.
    private const int FirstScanDelayMs = 120, BurstGapMs = 150, ConfirmGapMs = 200, BurstScans = 3, MaxConfirmScans = 6, ProbeFrames = 8, WatchMs = 15_000, WatchGapMs = 250;
    private readonly DispatcherTimer _scanSoon = new(DispatcherPriority.Normal);
    private int _burstScans, _confirmScans, _framesLeft;
    private bool _framesHooked;
    private string _lastForegroundClass = "";

    private int? _lastCloak;
    private bool _scanning, _closed;
    private readonly TaskbarPlacementState _state = new();
    private readonly TaskbarFit _fit = new();
    private IReadOnlyList<TaskbarFitLevel> _levels = [new(0, false, [])];
    private TaskbarFitLevel? _drawnLevel, _placedLevel;
    private bool _refit;   // other devices or options: choose the width at once
    private bool _nativeVisibilityLost, _shellUnavailable;
    private int _width, _height, _failures, _failedTotal, _scans, _recoverScans;
    private long _recoverUntil;       // after a display change: no back-off, quick looks, until the first settled placement
    private long _watchUntil;         // after an Explorer restart: the tray icons come back one by one, so look more often
    private long _leftNotBefore;      // right after that restart the tray is still moving: no short stop beside Start
    private bool _requireSettled;
    private string? _preference;
    private string _lastDecisionKey = "", _freshReason = "first valid layout";

    public TaskbarIndicatorWindow(Action openPanel)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Content = _items;

        SourceInitialized += (_, _) =>
        {
            Native.MakeToolWindow(this, noActivate: true);
            Native.KeepFromMinimizing(this, () => Place(cause: "restored"));
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WindowMessages);
            int result = Native.ExcludeTaskbarWindowFromPeek(_hwnd);
            if (result != 0) LogHealth("peek attribute", $"HRESULT=0x{result:X8}; hwnd={_hwnd}.", critical: true);
        };
        _items.MouseLeftButtonUp += (_, _) =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(openPanel));
        };
        _timer.Tick += (_, _) => Scan();
        _settle.Tick += (_, _) => SettleProbe();
        _scanSoon.Tick += (_, _) =>
        {
            _scanSoon.Stop();
            if (!_closed && !_scanning && Environment.TickCount64 >= _nextScan) Scan();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            _settle.Stop();
            _scanSoon.Stop();
            StopFrameProbe();
            _guard?.Dispose();
            _guard = null;
            foreach (var hook in _shellHooks) Native.Unhook(hook);
            _shellHooks = [];
            _shellProcess?.Dispose();
            Native.Unhook(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }


    public void Update(IReadOnlyList<TaskbarDevice> rows, TaskbarIndicatorSettings options)
    {
        if (ReferenceEquals(_options, options) && _rows.Count == rows.Count &&
            rows.Select((row, i) => row with { Percent = _rows[i].Percent }).SequenceEqual(_rows))
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Percent == _rows[i].Percent) continue;
                var line = (StackPanel)_items.Children[i];
                string value = FormatPercent(rows[i]);
                ((TextBlock)line.Children[^1]).Text = value;
                line.ToolTip = $"{rows[i].Name} · {value}";
            }
            _rows = rows;
            MeasureLevels();   // another device may have the lowest battery now
        }
        else
        {
            _options = options;
            _rows = rows;
            _items.Children.Clear();
            _sizes.Clear();
            foreach (var row in rows)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(_items.Children.Count == 0 ? 0 : options.Spacing, 0, 0, 0),
                    Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
                var color = row.Low ? Color.FromRgb(255, 105, 115) : Colors.WhiteSmoke;
                var ink = new SolidColorBrush(color);
                line.Opacity = row.Inactive ? 0.65 : 1;
                if (options.ShowDeviceIcons)
                {
                    line.Children.Add(Glyph(Icons.For(row.Kind), options.IconSize));
                    // Next to the device icon, never instead of it: a bolt alone does not say which device is charging.
                    if (row.Charging && options.ShowChargingIcon) line.Children.Add(Glyph(Icons.Bolt, Math.Ceiling(options.IconSize * 0.75)));

                    Viewbox Glyph(Geometry shape, double size) => new()
                    {
                        Width = size, Height = size, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                        Child = new System.Windows.Shapes.Path { Data = shape, Fill = ink, Width = 20, Height = 20 },
                    };
                }
                string value = FormatPercent(row);
                var label = new TextBlock { Text = L.Code == "tr" ? "%100" : "100%", Foreground = ink, FontSize = options.TextSize,
                    FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                label.MinWidth = label.DesiredSize.Width;
                label.Text = value;
                line.Children.Add(label);
                line.ToolTip = $"{row.Name} · {value}";
                _items.Children.Add(line);
                line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _sizes.Add(line.DesiredSize);
            }
            if (rows.Count == 0)
            {
                var empty = new TextBlock { Text = L.T("Sem dados", "No battery data"), FontSize = options.TextSize,
                    Foreground = Brushes.WhiteSmoke, Margin = new Thickness(4, 0, 4, 0) };
                _items.Children.Add(empty);
                empty.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _sizes.Add(empty.DesiredSize);
            }
            _refit = true;
            MeasureLevels();
        }
        if (!_timer.IsEnabled)
        {
            _timer.Start();
            InstallForegroundHook();
            Scan();
        }
        // New content, new width: resize in the same step. Left to the 2 s look, plugging in the headset drew the bolt first
        // and widened the window 2 s later, so the percentage jumped to the right and back (2026-12-26).
        else if (IsVisible && (_refit || !ReferenceEquals(_drawnLevel, _placedLevel))) Place(cause: "content");
    }

    private double Spacing(bool tight) => tight ? Math.Min(_options!.Spacing, TaskbarFit.TightSpacing) : _options!.Spacing;

    private void MeasureLevels()
    {
        _levels = _rows.Count == 0
            ? [new(_sizes[0].Width, false, [])]
            : TaskbarFit.Levels(_rows.Select((_, i) => (_sizes[i].Width - (i == 0 ? 0 : Spacing(false)),
                ((StackPanel)_items.Children[i]).Children.OfType<Viewbox>().Count())).ToArray(), _rows.Select(row => row.Percent).ToArray(), Spacing(false));
        DrawLevel();
    }

    /// <summary>Shows the devices of the current level with its spacing.</summary>
    private void DrawLevel()
    {
        var level = _levels[Math.Min(_fit.Level, _levels.Count - 1)];
        if (ReferenceEquals(level, _drawnLevel)) return;
        _drawnLevel = level;
        for (int i = 0; i < _rows.Count; i++)
        {
            var line = (StackPanel)_items.Children[i];
            line.Visibility = level.Shown.Contains(i) ? Visibility.Visible : Visibility.Collapsed;
            line.Margin = new Thickness(i == level.Shown[0] ? 0 : Spacing(level.Tight), 0, 0, 0);
            foreach (var icon in line.Children.OfType<Viewbox>())
                icon.Margin = new Thickness(0, 0, level.Tight ? TaskbarFit.TightIconGap : TaskbarFit.IconGap, 0);
        }
    }

    private static string FormatPercent(TaskbarDevice row) =>
        row.Percent is int n ? (L.Code == "tr" ? $"%{n}" : $"{n}%") : "—";

    private async void Scan()
    {
        if (_closed) return;
        Place(cause: "scan-tick");
        if (_scanning || Environment.TickCount64 < _nextScan || Native.IsTaskbarShellTransition(Native.ForegroundIdentity().Class) ||
            ReadBar() is not { } geometry) return;

        _scanning = true;
        long started = Environment.TickCount64;
        TaskbarScanResult? scan = null;
        string? failure = null;
        bool interrupted = false;
        try
        {
            scan = await ReadLayoutAsync(geometry, _lifetime.Token);
            if (_closed) return;
            if (scan is null) failure = "the scan returned nothing (helper busy or unreadable output)";
            else if (!scan.IsValid) { failure = scan.Failure ?? "the scan found no usable taskbar layout"; scan = null; }
            else if (ReadBar() != geometry) { failure = "the taskbar geometry changed during the scan"; scan = null; }
            else if (Native.IsTaskbarShellTransition(Native.ForegroundIdentity().Class)) { failure = "a shell transition was running during the scan"; scan = null; interrupted = true; }
        }
        catch (Exception ex)
        {
            if (!_closed) failure = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally { _scanning = false; }
        if (_closed) return;

        long elapsed = Environment.TickCount64 - started;
        _scans++;
        _scanMsTotal += elapsed;
        _scanMsMax = Math.Max(_scanMsMax, elapsed);
        if (_options?.PlacementDiagnostics == true && _scans % 50 == 0)
            Log.Write($"Taskbar scan stats: scans={_scans}, failed={_failedTotal}, avg={_scanMsTotal / _scans} ms, max={_scanMsMax} ms, helper runs={Volatile.Read(ref _helperRuns)}.");

        if (scan is not null)
        {
            _layout = (geometry.Shell, geometry.Bar, scan.Anchor, scan.Rectangles());
            _anchorSource = scan.Source;
            _lastLayoutUtc = DateTime.UtcNow;
            _layoutStampTick = Environment.TickCount64;
            _failures = 0;
            Place(verified: true, cause: "scan-result");
            ScheduleFollowUp();
            return;
        }
        _burstScans = 0;

        // A failed scan proves nothing: it neither confirms nor cancels a pending move.
        _failedTotal++;
        if (!_state.Placed && Environment.TickCount64 < _recoverUntil || Environment.TickCount64 < _watchUntil)
        {
            // Explorer is rebuilding the taskbar after a display change: failures are expected, so no back-off.
            _nextScan = 0;
            RequestScanSoon(250);
            LogHealth("layout scan failed", $"{failure}; display change recovery, retrying in 250 ms,", critical: true);
            return;
        }
        if (_needFreshLayoutSince != 0 && Environment.TickCount64 - _needFreshLayoutSince <= StripShowGate.MaxWaitMs)
        {
            // Fullscreen just ended and the taskbar is still coming back: look again shortly, no back-off yet.
            _nextScan = 0;
            RequestScanSoon(150);
            LogHealth("layout scan failed", $"{failure}; fullscreen just ended, retrying in 150 ms,", critical: true);
            return;
        }
        if (interrupted)
        {
            // Alt+Tab or Task View opened meanwhile. Explorer is fine, so no back-off: its end is a foreground change, which scans again.
            LogHealth("layout scan failed", $"{failure}; looking again when it ends,", critical: true);
            return;
        }
        // Otherwise only slow the next attempt down so a stuck Explorer is not hammered.
        _failures++;
        _nextScan = Environment.TickCount64 + Math.Min(60_000, 4_000 << Math.Min(_failures - 1, 4));
        LogHealth("layout scan failed", $"{failure}; attempt {_failures}, next try in {(_nextScan - Environment.TickCount64) / 1000} s,", critical: true);
    }

    private static string Stamp() => DateTime.Now.ToString("HH:mm:ss.fff");

    /// <summary>
    /// The only place that decides where the window is and whether it is visible.
    /// <paramref name="verified"/> is true only right after a fresh successful scan;
    /// that is the only input that can move the strip to another side.
    /// </summary>
    /// <param name="cause">Who asked (scan-tick, scan-result, foreground, taskbar-event, display-change, panel, frame, settle); only used in diagnostics.</param>
    private void Place(bool verified = false, string cause = "scan-tick")
    {
        if (_closed) return;
        var foreground = Native.ForegroundIdentity();
        // Win+Tab, window previews, flyouts: leave everything exactly as it is.
        if (Native.IsTaskbarShellTransition(foreground.Class))
        {
            if (!_inTransition && DiagOn) Log.Write($"Taskbar shell transition started: class={foreground.Class}; the strip is left as it is. {StripState(foreground.Handle)}");
            _inTransition = true;
            return;
        }
        if (_inTransition)
        {
            _inTransition = false;
            if (DiagOn) Log.Write($"Taskbar shell transition ended: foreground class={foreground.Class}; checking the strip's z-order. {StripState(foreground.Handle)}");
        }

        var cached = _layout;
        var bar = cached is { Shell: var simulated, Bar: var simulatedBar } && simulated == IntPtr.Zero
            ? (IntPtr.Zero, simulatedBar) : ReadBar();
        // Fullscreen first: a fullscreen app hides the taskbar, so ReadBar() is then null and the early return below would
        // keep the strip on top of the video or game. The check is by geometry (see FullscreenRule), not by program.
        bool simulatedShell = cached is { Shell: var simulatedHandle } && simulatedHandle == IntPtr.Zero;
        if (!simulatedShell && _options?.HideInFullscreen == true)
        {
            var (fullscreen, detail) = Native.ForegroundFullscreenState(this, DiagOn);
            if (DiagOn && fullscreen != _lastFullscreen)
                Log.Write($"Taskbar t={Stamp()} fullscreen={(fullscreen ? "ON" : "OFF")}, noticed by {cause}; {detail}");
            _lastFullscreen = fullscreen;
            if (fullscreen)
            {
                _fullscreenHidden = true;
                HideWithReason("a fullscreen window covers the monitor");
                return;
            }
        }
        if (_fullscreenHidden)
        {
            _fullscreenHidden = false;
            _needFreshLayoutSince = Environment.TickCount64;   // the tray may have changed meanwhile: show only after one fresh layout
            // A back-off from before would block that layout, and the strip came back after 2-3 s (seen 2026-12-22, quick Alt+Tab).
            _nextScan = 0;
            _failures = 0;
            RequestScanSoon(30);
            if (DiagOn) Log.Write($"Taskbar t={Stamp()} fullscreen ended ({cause}); waiting for a fresh layout before showing (at most {StripShowGate.MaxWaitMs} ms).");
        }
        if (bar is not { } current)
        {
            // Only a taskbar window that no longer exists counts as gone (Explorer closed or restarting). The strip then
            // stood alone on the wallpaper for 2 s (seen 2026-12-29). Hidden or cloaked for a moment: leave it alone.
            bool gone = FindWindow("Shell_TrayWnd", null) == IntPtr.Zero;
            if (!_shellUnavailable)
            {
                Log.Write($"Taskbar shell temporarily unavailable; {(gone ? "it is gone" : "keeping the window state")}.");
                _recoverUntil = Environment.TickCount64 + 10_000;
            }
            _shellUnavailable = true;
            if (gone) HideWithReason("the taskbar is gone");
            if (Environment.TickCount64 < _recoverUntil && !_scanSoon.IsEnabled)
            {
                _nextScan = 0;
                RequestScanSoon(150);   // notice its return before the next 2 s look
            }
            return;
        }
        if (_shellUnavailable)
        {
            Log.Write("Taskbar shell available again.");
            RequestScanSoon(100);
        }
        _shellUnavailable = false;
        EnsureShellHooks(current.Item1);

        // No layout verified for this exact taskbar yet (first start, resolution/DPI change,
        // Explorer restart): never guess. Stay hidden, or leave an already visible strip alone
        // only while it still lies inside the bar.
        bool snapshotValid = cached is { } known && (known.Shell, known.Bar) == current;
        if (!snapshotValid)
        {
            if (cached is { } stale)
            {
                Log.Write($"Taskbar geometry changed: {stale.Bar} → {current.Item2}; waiting for a verified layout.");
                _layout = null;
                _nextScan = 0;
                _failures = 0;
                _recoverUntil = Environment.TickCount64 + 8000;
                _recoverScans = 0;
                _requireSettled = true;
                RequestScanSoon(100);   // do not wait for the 2 s timer or an old back-off
                if (stale.Shell != current.Item1)
                {
                    _watchUntil = Environment.TickCount64 + WatchMs;
                    _leftNotBefore = Environment.TickCount64 + 5000;
                    HideWithReason("Explorer restarted; waiting for the new taskbar");
                }
            }
            _state.Invalidate(_requireSettled);
            _freshReason = "taskbar geometry changed";
            if (IsVisible && !InsideBar(current.Item2)) HideWithReason("window left the taskbar and no layout is verified yet");
            return;
        }
        var layout = cached!.Value;

        var handle = new WindowInteropHelper(this);
        IntPtr hwnd = handle.Handle == IntPtr.Zero ? handle.EnsureHandle() : handle.Handle;
        var health = Native.TaskbarWindowHealth(hwnd, layout.Shell);
        if (!health.Valid)
        {
            LogHealth("invalid HWND", $"hwnd={hwnd}; reopening through tray controller.", critical: true);
            Close();
            return;
        }
        if (IsVisible && Native.RestoreIfMinimized(hwnd)) Log.Write($"Taskbar strip was still minimized; restored ({cause}).");
        EnsureGuard(hwnd, layout.Shell);
        if (health.CloakResult != 0)
        {
            LogHealth("cloak query", $"HRESULT=0x{health.CloakResult:X8}; hwnd={hwnd}, foreground={foreground}.", critical: true);
            if (IsVisible) return;
        }
        else if (_lastCloak != health.Cloak)
        {
            if (_lastCloak.HasValue || health.Cloak != 0)
                Log.Write($"Taskbar cloak changed: hwnd={hwnd}; cloak={health.Cloak}; native={health.Visible}; foreground={foreground}; bounds={_bounds}.");
            _lastCloak = health.Cloak;
        }
        if (health.CloakResult == 0 && health.Cloak != 0)
        {
            long now = Environment.TickCount64;
            if ((health.Cloak & 2) != 0 && now >= _nextDesktopRecovery)
            {
                _nextDesktopRecovery = now + 4000;
                bool recovered = Native.RecoverTaskbarDesktop(hwnd, layout.Shell);
                if (recovered) Log.Write($"Taskbar desktop recovered: hwnd={hwnd}; foreground={foreground}.");
                else LogHealth("desktop deferred", $"hwnd={hwnd}; cloak={health.Cloak}; foreground={foreground}.", critical: true);
            }
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        int height = (int)Math.Ceiling(_sizes.Max(size => size.Height) * dpi.DpiScaleY);
        int gap = (int)Math.Ceiling(4 * dpi.DpiScaleX);
        string preference = _options?.Placement ?? "auto";
        int fitBefore = _fit.Level;
        if (verified || _refit || !_state.Placed)
        {
            int available = TaskbarPlacement.WidestFree(layout.Bar, layout.Anchor, layout.Occupied, height, gap);
            _fit.Observe(available, _levels.Select(level => (int)Math.Ceiling(level.Width * dpi.DpiScaleX)).ToArray(), 2 * gap, _refit || !_state.Placed);
            if (_fit.Level != fitBefore)
                Log.Write($"Taskbar strip width: level {fitBefore} → {_fit.Level} of {_levels.Count - 1}, {_levels[_fit.Level].Shown.Count} of {_rows.Count} devices; {available} px is the widest free space.");
        }
        _refit = false;
        DrawLevel();
        _placedLevel = _drawnLevel;
        int width = (int)Math.Ceiling(_levels[Math.Min(_fit.Level, _levels.Count - 1)].Width * dpi.DpiScaleX);
        if (width != _width || height != _height || preference != _preference)
        {
            // New content or preference: an event, not a flicker. Decide afresh.
            _state.Invalidate(_requireSettled);
            if (_width != 0) _freshReason = "strip size or placement preference changed";
            _width = width;
            _height = height;
            _preference = preference;
        }

        var room = TaskbarPlacement.Measure(layout.Bar, layout.Anchor, layout.Occupied, width, height, gap);
        string hideReason = "no room on either side";
        if (verified || !_state.Placed)
        {
            var roomy = TaskbarPlacement.Measure(layout.Bar, layout.Anchor, layout.Occupied, width + 2 * gap, height, gap);
            var before = _state.Side;
            var decision = _state.Observe(room, roomy, preference, Environment.TickCount64);
            RecordDecision(layout, room, width, height, before, decision);
            if (decision.Reason.Length > 0) hideReason = decision.Reason;
        }

        if (_state.Side is not { } side)
        {
            HideWithReason(hideReason);
            return;
        }
        if (!IsVisible && side == TaskbarSide.Left && preference == "auto" && Environment.TickCount64 < _leftNotBefore)
        {
            _state.Invalidate();   // the next look decides afresh
            return;
        }
        // While a move is only pending, the strip keeps its last verified position.
        RectPx target = (side == TaskbarSide.Right ? room.Right : room.Left) ??
            (IsVisible ? RectPx.FromLTRB(_bounds.Left, _bounds.Top, _bounds.Right, _bounds.Bottom) : RectPx.Empty);
        if (target.IsEmpty) return;

        var bounds = new Native.PixelRect(target.Left, target.Top, target.Right, target.Bottom);
        if (!IsVisible)
        {
            if (StripShowGate.MustWaitForLayout(_needFreshLayoutSince, _layoutStampTick, Environment.TickCount64))
            {
                // Asked again on every frame while waiting: restarting the timer each time would only postpone the scan.
                if (!_scanSoon.IsEnabled || _scanSoon.Interval.TotalMilliseconds > 30) RequestScanSoon(30);
                return;
            }
            _needFreshLayoutSince = 0;
            // Keep WPF's own idea of the window in step with the target so the first
            // frame can never appear anywhere else.
            Left = bounds.Left / dpi.DpiScaleX;
            Top = bounds.Top / dpi.DpiScaleY;
            Width = bounds.Width / dpi.DpiScaleX;
            Height = bounds.Height / dpi.DpiScaleY;
            int initial = Native.PlaceTaskbarWindow(hwnd, bounds, reveal: false, raise: false);
            if (initial != 0)
            {
                LogHealth("position failure", $"SetWindowPos={initial}; hwnd={hwnd}; bounds={bounds}.", critical: true);
                return;
            }
            Show();
            Log.Write($"Taskbar t={Stamp()} shown ({cause}): side={side}, bounds={bounds}, dpi={dpi.PixelsPerInchX:0}.");
            health = Native.TaskbarWindowHealth(hwnd, layout.Shell);
        }
        if (!health.Visible && !_nativeVisibilityLost)
            Log.Write($"Taskbar native visibility lost: hwnd={hwnd}; foreground={foreground}; bounds={bounds}.");
        _nativeVisibilityLost = !health.Visible;
        if ((!health.Visible || health.BehindShell) && Native.TaskbarPreviewOverlaps(hwnd, bounds)) return;
        // Raise above the shell only when a probe proves the taskbar is above the strip (GW_HWNDPREV walk),
        // and only through TaskbarRaisePolicy. Exact same bounds and already visible: z-order call only.
        bool behind = health.CloakResult == 0 && health.BehindShell;
        bool raise = false;
        if (behind)
        {
            long now = Environment.TickCount64;
            bool byEvent = TaskbarRaisePolicy.IsEventDriven(now, Math.Max(_foregroundTick, _interactionTick));
            bool contention = false;
            raise = _raise.IsDragging(now, Native.TrayIconHeld()) ? _raise.TryRaiseInDrag() : _raise.TryRaise(now, byEvent, out contention);
            if (contention)
                LogHealth("z-order contention", byEvent
                    ? "60 raises tied to foreground/panel events in 10 s; pausing event-driven raises for 1 s."
                    : "the taskbar was put back above the strip 10 times in 10 s without any foreground change; pausing those raises for 4 s.", critical: true);
        }
        var actual = Native.WindowRect(this);
        bool moved = _bounds != bounds || actual != bounds || !health.Visible;
        if (moved || raise)
        {
            string reason = !health.Visible ? "native window hidden" : _bounds != bounds ? "bounds changed" :
                moved ? "window rect differs from target" : "taskbar was above the strip";
            long since = _foregroundTick == 0 ? -1 : Environment.TickCount64 - _foregroundTick;
            int error = moved ? Native.PlaceTaskbarWindow(hwnd, bounds, reveal: !health.Visible, raise: raise) : Native.RaiseTaskbarWindow(hwnd);
            // Seen 252 times on 2026-12-25 without a known cause: where the window really was, and whether the correction held.
            string really = moved && _bounds == bounds && actual != bounds ? $" found at {actual}, after the call {Native.WindowRect(this)};" : "";
            LogHealth(error == 0 ? "placement" : "position failure",
                $"reason={reason};{really} {_bounds} → {bounds}; side={side}, hwnd={hwnd}, shell={layout.Shell}, foreground={foreground}, WPF={IsVisible}, native={health.Visible}, cloak={health.Cloak}, dwm=0x{health.CloakResult:X8}, behindShell={health.BehindShell}, raised={raise}, setWindowPos={(moved ? "move" : "z-order only")}, msSinceForegroundChange={since}, error={error}, dpi={dpi.PixelsPerInchX:0}.",
                critical: error != 0, everyCall: error == 0);
            if (error != 0) return;
            _nativeVisibilityLost = false;
            _bounds = bounds;
        }
    }

    private bool DiagOn => _options?.PlacementDiagnostics == true;

    /// <summary>Diagnostics only: tells DWM cloak, taskbar-above-strip and foreground-window-above-strip apart.</summary>
    private string StripState(IntPtr foregroundWindow)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        var health = Native.TaskbarWindowHealth(hwnd, _layout?.Shell ?? IntPtr.Zero);
        return $"strip: native={health.Visible}, cloak={health.Cloak}, dwm=0x{health.CloakResult:X8}, taskbarAboveStrip={health.BehindShell}, foregroundWindowAboveStrip={Native.IsAbove(foregroundWindow, hwnd)}.";
    }

    /// <summary>"" for other programs; for Ohm's own windows the window type (never a title).</summary>
    private string OwnWindowRole(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return "";
        if (handle == new WindowInteropHelper(this).Handle) return "strip";
        var app = System.Windows.Application.Current;
        if (app is null) return "";
        foreach (Window window in app.Windows)
            if (new WindowInteropHelper(window).Handle == handle) return window.GetType().Name;
        return "";
    }

    /// <summary>
    /// Explorer puts the taskbar back on top of the topmost band when the foreground window changes, which hides the strip.
    /// So a foreground change (documented WinEvent, no injection) schedules a few short probes instead of waiting for the
    /// 2 s scan timer. A probe only acts when the strip really is behind the taskbar; otherwise it does nothing.
    /// </summary>
    private void InstallForegroundHook()
    {
        if (_foregroundHook != IntPtr.Zero) return;
        _foregroundProc = OnForegroundChanged;
        _foregroundHook = Native.HookForegroundChanges(_foregroundProc);
        if (_foregroundHook == IntPtr.Zero) LogHealth("foreground hook", "SetWinEventHook failed; falling back to the 2 s timer only.", critical: true);
    }

    private void OnForegroundChanged(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            if (_closed) return;
            RaiseIfBehindNow();   // first thing: shortest possible time under the taskbar
            _foregroundTick = Environment.TickCount64;
            if (DiagOn)
            {
                var current = Native.ForegroundIdentity();
                string role = OwnWindowRole(current.Handle);
                string name = role.Length > 0 ? $"{current.Class} (Ohm {role})" : current.Class;
                if (name != _lastForegroundClass) { _lastForegroundClass = name; Log.Write($"Taskbar foreground changed: class={name}."); }
            }
            Place(cause: "foreground");   // first look right away
            StartFrameProbe();  // then one look per frame for ~130 ms: Explorer raises the taskbar a few ms after this event
            _settleStep = 0;
            _settle.Stop();
            _settle.Interval = TimeSpan.FromMilliseconds(TaskbarRaisePolicy.SettleOffsetsMs[0]);
            _settle.Start();
            // The taskbar buttons usually changed too: look at the layout soon, a few times, instead of waiting for the 2 s timer.
            _burstScans = BurstScans;
            _confirmScans = 0;
            _scanSoon.Stop();
            _scanSoon.Interval = TimeSpan.FromMilliseconds(FirstScanDelayMs);
            _scanSoon.Start();
        }
        catch (Exception ex) { LogHealth("foreground hook", $"{ex.GetType().Name}: {ex.Message}", critical: true); }
    }

    /// <summary>
    /// Fast path of the foreground event. When Explorer activates the taskbar (tray icon or taskbar click) it puts it
    /// above the strip, and that cannot be prevented. The only thing left is how long the strip stays covered, so the
    /// z-order is fixed here before any logging or layout work. Same rules as Place(): never over Task View or
    /// previews, never while cloaked, rate-limited by TaskbarRaisePolicy, z-order only (no move, no resize, no activation).
    /// </summary>
    private void RaiseIfBehindNow()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible || _layout is not { } layout) return;
        if (_options?.HideInFullscreen == true && Native.ForegroundIsFullscreen(this)) return;   // never raise over a fullscreen window
        var foreground = Native.ForegroundIdentity();
        if (Native.IsTaskbarShellTransition(foreground.Class)) return;
        var health = Native.TaskbarWindowHealth(_hwnd, layout.Shell);
        if (!health.Valid || !health.Visible || health.CloakResult != 0 || health.Cloak != 0 || !health.BehindShell) return;
        if (Native.TaskbarPreviewOverlaps(_hwnd, _bounds)) return;
        long now = Environment.TickCount64;
        if (!(_raise.IsDragging(now, Native.TrayIconHeld()) ? _raise.TryRaiseInDrag() : _raise.TryRaise(now, true, out _))) return;   // we are inside a foreground event
        int error = Native.RaiseTaskbarWindow(_hwnd);
        if (DiagOn)
            LogHealth("fast raise", $"taskbar was above the strip at the foreground event; setWindowPos=z-order only, error={error}, foreground class={foreground.Class}.", everyCall: true);
    }

    /// <summary>The window in front started or stopped covering the monitor: hide or come back now instead of at the next 2 s look.</summary>
    private void OnFullscreenChanged()
    {
        if (_closed) return;
        try
        {
            Place(cause: "window-resize");
            StartFrameProbe();   // the taskbar itself comes back a few frames later
        }
        catch (Exception ex) { LogHealth("fullscreen event", $"{ex.GetType().Name}: {ex.Message}", critical: true); }
    }

    private void EnsureGuard(IntPtr hwnd, IntPtr shell)
    {
        if (shell == IntPtr.Zero) return;   // simulated layout in tests
        if (_guard?.Shell != shell)
        {
            _guard?.Dispose();   // Explorer restarted: new taskbar window
            _guard = new TaskbarStripGuard(hwnd, shell, _raise,
                fullscreenChanged: () => Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(OnFullscreenChanged)));
        }
        _guard.HideInFullscreen = _options?.HideInFullscreen == true;
        _guard.Diagnostics = DiagOn;
    }

    /// <summary>
    /// Fullscreen enter/exit usually changes no foreground window, but it hides/shows the taskbar. Listening to that
    /// (show/hide/cloak of the taskbar window only) makes the strip react at once instead of at the next 2 s look.
    /// Re-installed when Explorer restarts (new taskbar window). The 2 s look stays as the safety net.
    /// </summary>
    private void EnsureShellHooks(IntPtr shell)
    {
        if (shell == IntPtr.Zero || shell == _hookedShell) return;
        foreach (var hook in _shellHooks) Native.Unhook(hook);
        _shellProc = OnTaskbarVisibility;
        _shellHooks = Native.HookWindowVisibility(shell, _shellProc);
        _hookedShell = shell;
        _shellProcess?.Dispose();
        _shellProcess = null;
        try
        {
            _shellProcess = Process.GetProcessById(Native.ProcessOf(shell));
            _shellProcess.Exited += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => Place(cause: "explorer-exit")));
            _shellProcess.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            LogHealth("explorer watch", $"{ex.GetType().Name}; the 2 s look notices a restart.", critical: true);
        }
    }

    private void OnTaskbarVisibility(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            if (_closed || objectId != 0 || hwnd != _hookedShell) return;
            if (DiagOn) Log.Write($"Taskbar t={Stamp()} taskbar window visibility event 0x{eventId:X}; checking the fullscreen state now.");
            Place(cause: "taskbar-event");
            StartFrameProbe();   // a fullscreen window that is just leaving may still cover the monitor for a frame or two
            _settleStep = 0;
            _settle.Stop();
            _settle.Interval = TimeSpan.FromMilliseconds(TaskbarRaisePolicy.SettleOffsetsMs[0]);
            _settle.Start();
        }
        catch (Exception ex) { LogHealth("shell hook", $"{ex.GetType().Name}: {ex.Message}", critical: true); }
    }

    private void RequestScanSoon(int ms)
    {
        if (_closed) return;
        _scanSoon.Stop();
        _scanSoon.Interval = TimeSpan.FromMilliseconds(ms);
        _scanSoon.Start();
    }

    /// <summary>WM_DISPLAYCHANGE is broadcast to every top-level window: look at the taskbar again right away.</summary>
    private IntPtr WindowMessages(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x007E && !_closed) // WM_DISPLAYCHANGE
        {
            if (DiagOn) Log.Write("Taskbar display change message received; looking at the taskbar again.");
            _recoverUntil = Environment.TickCount64 + 8000;
            _recoverScans = 0;
            _failures = 0;
            _nextScan = 0;
            Place(cause: "display-change");
            RequestScanSoon(150);
        }
        return IntPtr.Zero;
    }

    /// <summary>The panel was shown or hidden (Windows may have re-raised the taskbar): check the z-order now, nothing else.</summary>
    internal void ProbeZOrder()
    {
        if (_closed) return;
        _interactionTick = Environment.TickCount64;   // raises in the next 1.5 s belong to this panel event
        _guard?.NoteInteraction();
        Place(cause: "panel");
        StartFrameProbe();
    }

    /// <summary>After a verified scan: keep looking every ~150-200 ms while a foreground burst or a pending side change is open (bounded).</summary>
    private void ScheduleFollowUp()
    {
        int gap;
        if (_burstScans > 0) { _burstScans--; gap = BurstGapMs; }
        else if ((_state.Pending || _fit.Pending) && _confirmScans < MaxConfirmScans) { _confirmScans++; gap = ConfirmGapMs; }
        else if (!_state.Placed && Environment.TickCount64 < _recoverUntil && _recoverScans < 40) { _recoverScans++; gap = BurstGapMs; }
        else
        {
            if (!_state.Pending && !_fit.Pending) _confirmScans = 0;
            if (_state.Placed) _requireSettled = false;
            if (Environment.TickCount64 >= _watchUntil) return;
            gap = WatchGapMs;
        }
        _scanSoon.Stop();
        _scanSoon.Interval = TimeSpan.FromMilliseconds(gap);
        _scanSoon.Start();
    }

    private void StartFrameProbe()
    {
        _framesLeft = ProbeFrames;
        if (_framesHooked) return;
        System.Windows.Media.CompositionTarget.Rendering += OnFrame;
        _framesHooked = true;
    }

    private void StopFrameProbe()
    {
        if (!_framesHooked) return;
        System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
        _framesHooked = false;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (_closed || --_framesLeft < 0) { StopFrameProbe(); return; }
        Place(cause: "frame");   // z-order only when a look proves the taskbar is above the strip; otherwise nothing
    }

    private void SettleProbe()
    {
        _settle.Stop();
        if (_closed) return;
        Place(cause: "settle");
        var offsets = TaskbarRaisePolicy.SettleOffsetsMs;
        if (++_settleStep >= offsets.Length) return;
        _settle.Interval = TimeSpan.FromMilliseconds(offsets[_settleStep] - offsets[_settleStep - 1]);
        _settle.Start();
    }

    /// <summary>Side changes, first placement and "no room" are always logged (rare); per-scan detail only with diagnostics on.</summary>
    private void RecordDecision((IntPtr Shell, RectPx Bar, int Anchor, RectPx[] Occupied) layout, TaskbarRoom room,
        int width, int height, TaskbarSide? before, TaskbarPlacementState.Decision decision)
    {
        string detail = $"bar={layout.Bar}, anchor={layout.Anchor} ({(_anchorSource.Length > 0 ? _anchorSource : "simulated")}), " +
            $"occupied={layout.Occupied.Length}, need={width}x{height}px, free={room.Describe()}, " +
            $"right={(room.Right is null ? "no" : "fits")}, left={(room.Left is null ? "no" : "fits")}.";
        if (decision.Changed)
        {
            string why = decision.Reason == "first valid layout" ? _freshReason : decision.Reason;
            _freshReason = "first valid layout";
            Log.Write($"Taskbar side {before?.ToString() ?? "none"} → {decision.Side?.ToString() ?? "hidden"}: {why}; {detail}");
            return;
        }
        if (decision.Side is null && decision.Reason.Length > 0 && decision.Reason != TaskbarPlacementState.WaitingSettled)
        {
            LogHealth("no placement", $"{decision.Reason}; {detail}", critical: true);
            return;
        }
        if (_options?.PlacementDiagnostics != true) return;
        string key = $"{decision.Side}|{decision.Reason}|{room.Describe()}|{width}x{height}";
        if (key == _lastDecisionKey) return;
        _lastDecisionKey = key;
        Log.Write($"Taskbar layout: side={decision.Side?.ToString() ?? "none"}{(decision.Reason.Length > 0 ? ", " + decision.Reason : "")}; {detail}");
    }

    private bool InsideBar(RectPx bar)
    {
        var window = Native.WindowRect(this);
        var rect = RectPx.FromLTRB(window.Left, window.Top, window.Right, window.Bottom);
        return !rect.IsEmpty && RectPx.Intersect(bar, rect) == rect;
    }

    private void HideWithReason(string reason)
    {
        if (!IsVisible) return;
        Log.Write($"Taskbar t={Stamp()} hidden: {reason}; hwnd={_hwnd}; bounds={_bounds}.");
        Hide();
    }

    private void LogHealth(string kind, string detail, bool critical = false, bool everyCall = false)
    {
        if (!critical && _options?.PlacementDiagnostics != true) return;
        long now = Environment.TickCount64;
        if (!everyCall && _logTimes.TryGetValue(kind, out long previous) && now - previous < (critical ? 60000 : 2000)) return;
        _logTimes[kind] = now;
        Log.Write($"Taskbar {kind}: {detail} Last valid layout: {(_lastLayoutUtc is { } at ? at.ToString("O") : "never")}.");
    }

    private static (IntPtr Shell, RectPx Bar)? ReadBar()
    {
        IntPtr shell = FindWindow("Shell_TrayWnd", null);
        if (shell == IntPtr.Zero || !GetWindowRect(shell, out var raw)) return null;
        var shellHealth = Native.TaskbarWindowHealth(shell, IntPtr.Zero);
        if (!shellHealth.Visible || shellHealth.CloakResult == 0 && shellHealth.Cloak != 0) return null;
        var bar = RectPx.FromLTRB(raw.Left, raw.Top, raw.Right, raw.Bottom);
        if (System.Windows.Forms.Screen.PrimaryScreen is not { } primary) return null;
        var monitor = primary.Bounds;
        bar = RectPx.Intersect(bar, monitor);
        return bar.Height >= 18 && bar.Width >= monitor.Width / 2 ? (shell, bar) : null;
    }

    private static async Task<TaskbarScanResult?> ReadLayoutAsync((IntPtr Shell, RectPx Bar) geometry, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        if (Interlocked.CompareExchange(ref _layoutWorker, 1, 0) == 0)
        {
            var scan = Task.Run(() =>
            {
                try { return ReadLayout(geometry); }
                finally { Interlocked.Exchange(ref _layoutWorker, 0); }
            });
            try { return await scan.WaitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException("In-process UI Automation timed out.");
            }
        }

        // A call stuck inside UIA owns the single in-process slot. Further scans use one
        // disposable process, which can be stopped if Explorer stalls again. The caller
        // backs off after each failure, so this cannot spawn processes in a tight loop.
        if (!HelperSlot.Wait(0)) return null;
        try
        {
            Interlocked.Increment(ref _helperRuns);
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, AppInfo.Id + ".exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            var (shell, bar) = geometry;
            foreach (string arg in new[] { "--taskbar-layout-scan", shell.ToInt64().ToString(),
                bar.X.ToString(), bar.Y.ToString(), bar.Width.ToString(), bar.Height.ToString() })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start UI Automation helper.");
            try
            {
                string json = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0) throw new InvalidOperationException("UI Automation helper failed.");
                return TaskbarScanResult.Parse(json);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException("UI Automation helper timed out.");
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(); await process.WaitForExitAsync(); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
            }
        }
        finally { HelperSlot.Release(); }
    }

    internal static void RunLayoutScan(string[] args)
    {
        if (args.Length != 6 || !long.TryParse(args[1], out long shell) ||
            !int.TryParse(args[2], out int x) || !int.TryParse(args[3], out int y) ||
            !int.TryParse(args[4], out int width) || !int.TryParse(args[5], out int height) ||
            ReadBar() != (new IntPtr(shell), new RectPx(x, y, width, height)))
        {
            Console.WriteLine(TaskbarScanResult.Failed("the helper did not see the same taskbar geometry").ToJson());
            return;
        }

        Console.WriteLine(ReadLayout((new IntPtr(shell), new RectPx(x, y, width, height))).ToJson());
    }

    private static (IntPtr Shell, AutomationElement Element)? _taskbarElement; // used by one scan at a time (_layoutWorker)

    /// <summary>
    /// The buttons and fields on the taskbar, read fresh every time, but without live elements and through one kept element
    /// for the taskbar itself. With live ones and a new FromHandle per scan, every scan left 20 to 29 KB behind in Explorer
    /// and about 5 KB here (measured 2026-12-24): both grew for as long as the strip was on.
    /// </summary>
    private static AutomationElementCollection TaskbarControls(IntPtr shell)
    {
        // Outside the cache request: an element that is not live cannot be searched.
        if (_taskbarElement is not { } taskbar || taskbar.Shell != shell)
            _taskbarElement = taskbar = (shell, AutomationElement.FromHandle(shell));
        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        try
        {
            using (cache.Activate()) return taskbar.Element.FindAll(TreeScope.Descendants, condition);
        }
        catch
        {
            _taskbarElement = null; // ask Windows for the taskbar again next time
            throw;
        }
    }

    private static TaskbarScanResult ReadLayout((IntPtr Shell, RectPx Bar) geometry)
    {
        var (shell, bar) = geometry;
        var occupied = new List<RectPx>();
        int? trayLeft = null, chevronLeft = null;
        string trayNote = "TrayNotifyWnd not found";
        IntPtr tray = FindWindowEx(shell, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var trayRect))
        {
            var trayBounds = RectPx.Intersect(bar, RectPx.FromLTRB(trayRect.Left, trayRect.Top, trayRect.Right, trayRect.Bottom));
            if (!trayBounds.IsEmpty && trayBounds.Width < bar.Width / 2)
            {
                occupied.Add(trayBounds);
                trayLeft = trayBounds.Left;
                trayNote = $"TrayNotifyWnd at {trayBounds}";
            }
            else trayNote = $"TrayNotifyWnd rejected ({trayBounds})";
        }
        var controls = TaskbarControls(shell);
        int visibleControls = 0;
        foreach (AutomationElement control in controls)
        {
            if (control.Cached.IsOffscreen) continue;
            var r = control.Cached.BoundingRectangle;
            if (r.IsEmpty) continue;
            var candidate = RectPx.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top),
                (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
            if (!candidate.IntersectsWith(bar)) continue;
            string id = control.Cached.AutomationId;
            if (candidate.Left > bar.Left + bar.Width / 2 &&
                (id.Contains("Chevron", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("HiddenIcons", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("OverflowButton", StringComparison.OrdinalIgnoreCase)))
                chevronLeft = Math.Min(chevronLeft ?? int.MaxValue, candidate.Left);
            occupied.Add(candidate);
            visibleControls++;
        }
        // Two different failures, reported separately: nothing visible at all, or no tray anchor.
        if (visibleControls == 0)
        {
            _taskbarElement = null; // ask Windows for the taskbar again next time
            return TaskbarScanResult.Failed($"Explorer reported no visible taskbar controls ({controls.Count} found, {trayNote})");
        }
        bool useChevron = chevronLeft is int caret && (trayLeft is null || caret <= trayLeft + 24);
        int? anchor = useChevron ? chevronLeft : trayLeft;
        if (anchor is not int x)
            return TaskbarScanResult.Failed($"tray anchor not found ({trayNote}; no hidden-icons button among {visibleControls} visible controls)");
        return TaskbarScanResult.Success(x, useChevron ? "hidden-icons button" : "tray window", occupied);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WinRect rect);
}
