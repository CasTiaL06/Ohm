namespace BatteryTray.Core;

/// <summary>
/// Limits how often the strip may be put back above the taskbar. A raise only happens when a probe has
/// proven the taskbar is above the strip; this policy just keeps two windows that both want to be on top
/// from turning into a tight loop (at most 10 raises per 10 s, then a 4 s cool-down).
/// </summary>
internal sealed class TaskbarRaisePolicy
{
    public const long MinGapMs = 120, WindowMs = 10_000, CooldownMs = 4_000;
    public const int MaxPerWindow = 10;

    /// <summary>After a foreground change: 8 frame-rate checks right away (see the window), then these later checks (ms), then nothing until the next change.</summary>
    public static readonly int[] SettleOffsetsMs = [150, 400, 1000];

    private readonly Queue<long> _recent = new();
    private long _last = long.MinValue / 2, _blockedUntil = long.MinValue / 2;

    public bool TryRaise(long now, out bool enteredCooldown)
    {
        enteredCooldown = false;
        if (now < _blockedUntil || now - _last < MinGapMs) return false;
        while (_recent.Count > 0 && now - _recent.Peek() > WindowMs) _recent.Dequeue();
        if (_recent.Count >= MaxPerWindow)
        {
            _blockedUntil = now + CooldownMs;
            _recent.Clear();
            enteredCooldown = true;
            return false;
        }
        _recent.Enqueue(now);
        _last = now;
        return true;
    }
}
