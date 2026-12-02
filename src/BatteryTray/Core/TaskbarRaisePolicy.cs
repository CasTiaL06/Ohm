namespace BatteryTray.Core;

/// <summary>
/// Limits how often the strip may be put back above the taskbar. A raise only happens when a probe has proven the
/// taskbar is above the strip; this policy keeps two windows that both want to be on top from turning into a loop.
///
/// Two kinds of raise are counted separately:
/// - tied to an event: within 1.5 s of a foreground change or a panel show/hide, i.e. something the user or Windows
///   just did (every tray-icon click causes a few). Generous cap: 60 per 10 s, then a 1 s pause.
/// - unexplained: no such event. A real fight over the top position looks like this, because the strip never
///   changes the foreground window. Strict cap: 10 per 10 s, then a 4 s pause.
/// A pause of one kind never blocks the other, so a real click always gets its raise.
/// </summary>
internal sealed class TaskbarRaisePolicy
{
    public const long MinGapMs = 120, WindowMs = 10_000, EventAttributionMs = 1_500;
    public const long UnexplainedCooldownMs = 4_000, EventCooldownMs = 1_000;
    public const int MaxUnexplained = 10, MaxEventDriven = 60;

    /// <summary>After a foreground change: 8 frame-rate checks right away (see the window), then these later checks (ms), then nothing until the next change.</summary>
    public static readonly int[] SettleOffsetsMs = [150, 400, 1000];

    private readonly Queue<long> _unexplained = new(), _eventDriven = new();
    private long _last = long.MinValue / 2, _unexplainedBlockedUntil = long.MinValue / 2, _eventBlockedUntil = long.MinValue / 2;

    /// <summary>True when <paramref name="lastEventTick"/> (0 = never) is at most 1.5 s before <paramref name="now"/>.</summary>
    public static bool IsEventDriven(long now, long lastEventTick) =>
        lastEventTick > 0 && now - lastEventTick >= 0 && now - lastEventTick <= EventAttributionMs;

    public bool TryRaise(long now, bool eventDriven, out bool enteredCooldown)
    {
        enteredCooldown = false;
        if (now - _last < MinGapMs) return false;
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
