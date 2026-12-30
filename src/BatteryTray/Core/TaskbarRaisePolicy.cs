namespace BatteryTray.Core;

/// <summary>
/// Limits how often the strip may be put back above the taskbar. A raise only happens when a probe has proven the
/// taskbar is above the strip; this policy keeps two windows that both want to be on top from turning into a loop.
///
/// Three kinds of raise are counted separately:
/// - tied to an event: within 1.5 s of a foreground change or a panel show/hide, i.e. something the user or Windows
///   just did (every tray-icon click causes a few). Generous cap: 60 per 10 s, then a 1 s pause.
/// - unexplained: no such event. A real fight over the top position looks like this, because the strip never
///   changes the foreground window. Strict cap: 10 per 10 s, then a 4 s pause.
/// - while a tray icon is dragged: Explorer raises the taskbar about 100 times a second for as long as the drag lasts.
///   Answering each one kept the strip visible but flickering (1700 raises in 16 s, 2026-12-26), so after 3 raises the
///   strip stays under the taskbar until the drag is over (user decision). A click causes 1 or 2 and is not affected.
/// A pause of one kind never blocks the other, so a real click always gets its raise.
/// The 120 ms spacing is only for unexplained raises: one click can make Explorer raise the taskbar twice in a row,
/// and waiting there left the strip covered for those 120 ms.
/// Used by the UI thread and by TaskbarStripGuard's thread.
/// </summary>
internal sealed class TaskbarRaisePolicy
{
    public const long MinGapMs = 120, WindowMs = 10_000, EventAttributionMs = 1_500;
    public const long UnexplainedCooldownMs = 4_000, EventCooldownMs = 1_000;
    public const int MaxUnexplained = 10, MaxEventDriven = 60;
    public const long DragRetryMs = 30, DragGraceMs = 300;
    public const int MaxDrag = 3;

    /// <summary>After a foreground change: 8 frame-rate checks right away (see the window), then these later checks (ms), then nothing until the next change.</summary>
    public static readonly int[] SettleOffsetsMs = [150, 400, 1000];

    private readonly Queue<long> _unexplained = new(), _eventDriven = new();
    private long _dragUntil = long.MinValue / 2;
    private int _dragRaises;
    private long _last = long.MinValue / 2, _unexplainedBlockedUntil = long.MinValue / 2, _eventBlockedUntil = long.MinValue / 2;

    /// <summary>True when <paramref name="lastEventTick"/> (0 = never) is at most 1.5 s before <paramref name="now"/>.</summary>
    public static bool IsEventDriven(long now, long lastEventTick) =>
        lastEventTick > 0 && now - lastEventTick >= 0 && now - lastEventTick <= EventAttributionMs;

    /// <summary>
    /// True while a tray icon is dragged and for 0.3 s after the button is let go: Explorer raises the taskbar once more
    /// when it drops the icon.
    /// </summary>
    /// <param name="held">The mouse button is down and the taskbar or its hidden-icons menu is in front.</param>
    public bool IsDragging(long now, bool held)
    {
        if (held)
        {
            if (now >= Volatile.Read(ref _dragUntil)) Volatile.Write(ref _dragRaises, 0);   // a new drag
            Volatile.Write(ref _dragUntil, now + DragGraceMs);
        }
        return now < Volatile.Read(ref _dragUntil);
    }

    public bool TryRaise(long now, bool eventDriven, out bool enteredCooldown)
    {
        lock (_unexplained) return TryRaiseLocked(now, eventDriven, out enteredCooldown);
    }

    /// <summary>A raise during a drag: the first three only. Leaves the other two counts and the 120 ms spacing alone.</summary>
    public bool TryRaiseInDrag()
    {
        lock (_unexplained)
        {
            if (_dragRaises >= MaxDrag) return false;
            _dragRaises++;
            return true;
        }
    }

    private bool TryRaiseLocked(long now, bool eventDriven, out bool enteredCooldown)
    {
        enteredCooldown = false;
        if (!eventDriven && now - _last < MinGapMs) return false;
        var queue = eventDriven ? _eventDriven : _unexplained;
        if (now < (eventDriven ? _eventBlockedUntil : _unexplainedBlockedUntil)) return false;
        while (queue.Count > 0 && now - queue.Peek() > WindowMs) queue.Dequeue();
        if (queue.Count >= (eventDriven ? MaxEventDriven : MaxUnexplained))
        {
            long until = now + (eventDriven ? EventCooldownMs : UnexplainedCooldownMs);
            if (eventDriven) _eventBlockedUntil = until; else _unexplainedBlockedUntil = until;
            queue.Clear();
            enteredCooldown = true;
            return false;
        }
        queue.Enqueue(now);
        _last = now;
        return true;
    }
}
