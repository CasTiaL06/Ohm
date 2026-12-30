using System.Runtime.InteropServices;
using BatteryTray.Core;

namespace BatteryTray.Ui;

/// <summary>
/// Keeps the time the strip spends under the taskbar as short as possible. When the taskbar is clicked, Explorer puts it
/// above the strip and that cannot be prevented; what can be shortened is how long it stays so. This thread does nothing
/// else, so a busy UI thread (drawing the panel, a scan result) no longer delays the answer.
///
/// It also notices at once when the window in front becomes fullscreen or stops being it. A browser playing a video full
/// screen only resizes its window: no foreground change, no taskbar event, so before this the strip stayed over the video,
/// and later stayed away, until the next 2 s look.
///
/// It listens to documented, out-of-context WinEvents only (nothing is injected into any program): the z-order changes made
/// by Explorer's own process, the foreground window, and moves/resizes of the foreground window. It sleeps between events: no timer, no polling. A raise is
/// z-order only and follows the same rules as <see cref="TaskbarIndicatorWindow"/>, which stays as the second line.
/// </summary>
internal sealed class TaskbarStripGuard : IDisposable
{
    private const uint EventForeground = 0x0003, EventReorder = 0x8004, EventLocation = 0x800B;
    private const uint WmQuit = 0x0012;

    private readonly IntPtr _strip, _shell, _desktop;
    private readonly TaskbarRaisePolicy _policy;
    private Native.WinEventProc? _callback;   // kept alive for the native hooks
    private readonly Func<IntPtr> _foreground;
    private readonly Func<IntPtr, bool> _coversMonitor;
    private readonly Action? _fullscreenChanged;
    private readonly Func<bool> _trayIconHeld;
    private int _dragRaises;   // guard thread only, like the next two
    private long _dragStarted, _dragLast;
    private IntPtr _locationHook;   // guard thread only, like the next two
    private int _locationPid;
    private bool _fullscreen;
    private long _eventTick;
    private uint _threadId;
    private int _raises;
    private volatile bool _stopping, _raising, _errorLogged;

    /// <summary>Same meaning as the option: never raise over a fullscreen window.</summary>
    public volatile bool HideInFullscreen = true;
    public volatile bool Diagnostics;

    public int Raises => Volatile.Read(ref _raises);
    public IntPtr Shell => _shell;

    /// <param name="fullscreenChanged">Called on the guard thread when the foreground window starts or stops covering the monitor.</param>
    /// <param name="foreground">Tests only: which window counts as the foreground one.</param>
    /// <param name="coversMonitor">Tests only: when that window counts as fullscreen.</param>
    /// <param name="trayIconHeld">Tests only: when a tray icon counts as being dragged.</param>
    public TaskbarStripGuard(IntPtr strip, IntPtr shell, TaskbarRaisePolicy policy, Action? fullscreenChanged = null,
        Func<IntPtr>? foreground = null, Func<IntPtr, bool>? coversMonitor = null, Func<bool>? trayIconHeld = null)
    {
        (_strip, _shell, _policy, _fullscreenChanged) = (strip, shell, policy, fullscreenChanged);
        _foreground = foreground ?? (() => Native.ForegroundIdentity().Handle);
        _coversMonitor = coversMonitor ?? (_ => Native.ForegroundFullscreenState(_strip, false).Fullscreen);
        _trayIconHeld = trayIconHeld ?? Native.TrayIconHeld;
        _desktop = GetDesktopWindow();
        new Thread(Run) { IsBackground = true, Name = "Ohm taskbar strip", Priority = ThreadPriority.Highest }.Start();
    }

    /// <summary>The panel was shown or hidden: raises in the next 1.5 s belong to that.</summary>
    public void NoteInteraction() => Volatile.Write(ref _eventTick, Environment.TickCount64);

    private void Run()
    {
        var hooks = new List<IntPtr>();
        try
        {
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);   // creates the message queue, so the quit message cannot get lost
            Volatile.Write(ref _threadId, GetCurrentThreadId());
            _callback = OnEvent;
            hooks.Add(Native.HookForegroundChanges(_callback));
            hooks.Add(Native.HookProcessEvents(_shell, EventReorder, _callback));
            if (hooks.Contains(IntPtr.Zero)) Log.Write("Taskbar strip guard: a hook could not be installed; the slower checks stay active.");
            Check(foreground: false);
            FollowForeground();
            while (!_stopping && GetMessage(out var message, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref message);
        }
        catch (Exception ex) { Log.Error("Taskbar strip guard", ex); }
        finally
        {
            foreach (var hook in hooks) Native.Unhook(hook);
            Native.Unhook(_locationHook);
        }
    }

    /// <summary>Listens to moves and resizes of the program in front, and only of that one.</summary>
    private void FollowForeground()
    {
        IntPtr window = _foreground();
        int pid = Native.ProcessOf(window);
        if (pid != _locationPid)
        {
            Native.Unhook(_locationHook);
            _locationHook = pid == 0 || pid == Environment.ProcessId ? IntPtr.Zero : Native.HookProcessEvents(window, EventLocation, _callback!);
            _locationPid = pid;
        }
        LookForFullscreen(window);
    }

    private void LookForFullscreen(IntPtr window)
    {
        bool now = _coversMonitor(window);
        if (now == _fullscreen) return;
        _fullscreen = now;
        _fullscreenChanged?.Invoke();
    }

    private void OnEvent(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
    {
        // Explorer also reports reordered child windows; only the desktop's own children (top-level windows) matter here.
        if (_stopping || eventId == EventReorder && hwnd != _desktop) return;
        try
        {
            if (eventId == EventLocation)
            {
                // Also sent for the text cursor, child windows and every step of a drag: one comparison, then a few cheap calls.
                if (objectId == 0 && hwnd == _foreground()) LookForFullscreen(hwnd);
                return;
            }
            if (eventId == EventForeground) NoteInteraction();
            LogFinishedDrag();
            Check(eventId == EventForeground);
            if (eventId == EventForeground) FollowForeground();
            else LookForFullscreen(_foreground());   // the taskbar came back above a fullscreen window, or went below it
        }
        catch (Exception ex)
        {
            // An exception must never leave a native callback.
            if (!_errorLogged) { _errorLogged = true; Log.Error("Taskbar strip guard", ex); }
        }
    }

    private void Check(bool foreground)
    {
        // In a drag the strip is left under the taskbar. Letting the button go may cause no further event, so this looks
        // again every 30 ms; the first look after the drag puts the strip back.
        while ((CheckOnce(foreground) || _dragStarted != 0 && _policy.IsDragging(Environment.TickCount64, _trayIconHeld())) && !_stopping) Thread.Sleep((int)TaskbarRaisePolicy.DragRetryMs);
        LogFinishedDrag();
    }

    /// <summary>One line per drag or click on the taskbar.</summary>
    private void LogFinishedDrag()
    {
        if (_dragRaises == 0 && _dragStarted == 0 || _policy.IsDragging(Environment.TickCount64, _trayIconHeld())) return;
        if (Diagnostics)
            Log.Write($"Taskbar guard: {_dragRaises} raises while a mouse button was held on the taskbar or its icons, strip hidden={(_dragLast > _dragStarted ? _dragLast - _dragStarted : 0)} ms.");
        _dragRaises = 0;
        _dragStarted = _dragLast = 0;
    }

    /// <returns>True when the strip is left covered during a drag and has to be looked at again.</returns>
    private bool CheckOnce(bool foreground)
    {
        if (_raising) return false;   // an event delivered while our own raise is still running
        var health = Native.TaskbarWindowHealth(_strip, _shell);
        if (!health.BehindShell || !health.Valid || !health.Visible || health.CloakResult != 0 || health.Cloak != 0) return false;
        if (Native.IsTaskbarShellTransition(Native.ForegroundIdentity().Class)) return false;
        if (HideInFullscreen && Native.ForegroundFullscreenState(_strip, false).Fullscreen) return false;
        if (Native.TaskbarPreviewOverlaps(_strip, Native.WindowRect(_strip))) return false;
        long now = Environment.TickCount64;
        bool dragging = _policy.IsDragging(now, _trayIconHeld());
        if (dragging && !_policy.TryRaiseInDrag())
        {
            if (_dragStarted == 0) _dragStarted = now;
            _dragLast = now;
            return true;
        }
        if (!dragging && !_policy.TryRaise(now, TaskbarRaisePolicy.IsEventDriven(now, Volatile.Read(ref _eventTick)), out _)) return false;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        int error;
        _raising = true;
        try { error = Native.RaiseTaskbarWindow(_strip, quiet: true); }
        finally { _raising = false; }
        Interlocked.Increment(ref _raises);
        if (dragging) _dragRaises++;
        else if (Diagnostics)
            Log.Write($"Taskbar guard raise: noticed by {(foreground ? "foreground" : "z-order")}, took {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms, error={error}.");
        return false;
    }

    public void Dispose()
    {
        _stopping = true;
        uint id = Volatile.Read(ref _threadId);
        if (id != 0) PostThreadMessage(id, WmQuit, IntPtr.Zero, IntPtr.Zero);   // not started yet: the thread sees _stopping by itself
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }

    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message message, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);
}
