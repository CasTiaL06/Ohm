namespace BatteryTray.Core;

/// <summary>
/// Decides when a mouse that did not answer is asked again. A wireless mouse switches its radio off after about ten
/// seconds without movement and then answers nothing (measured on a VXE R1 PRO MAX, 2026-12-22: 5 ms while awake, no
/// answer at all after 12 s of rest). A moving pointer means it is awake, so one question is worth asking then.
/// The pointer can also belong to another mouse or a touchpad: every attempt without an answer doubles the wait.
/// </summary>
internal sealed class WakeRead
{
    internal static readonly TimeSpan FirstGap = TimeSpan.FromSeconds(30), LongestGap = TimeSpan.FromMinutes(15);
    private (int X, int Y)? _pointer;
    private DateTime _nextUtc;
    private int _attempts;

    /// <summary>One look. True = the pointer moved since the last look and a question is allowed now.</summary>
    public bool ShouldRead((int X, int Y) pointer, bool allowed, DateTime nowUtc)
    {
        bool moved = _pointer is { } before && before != pointer;
        _pointer = pointer;
        if (!moved || !allowed || nowUtc < _nextUtc) return false;
        double gap = FirstGap.TotalSeconds * Math.Pow(2, Math.Min(_attempts++, 10));
        _nextUtc = nowUtc + TimeSpan.FromSeconds(Math.Min(gap, LongestGap.TotalSeconds));
        return true;
    }

    /// <summary>Nobody is waiting any more: the next silent mouse is asked at its first movement.</summary>
    public void Reset() { _pointer = null; _nextUtc = default; _attempts = 0; }
}