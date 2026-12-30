namespace BatteryTray.Core;

/// <summary>
/// Tells from the percentage alone whether a device is being charged. Most Bluetooth devices, and some others, never say
/// it. Only a clear climb counts: at least <see cref="Clear"/> points after the first step up. That first step alone can be
/// a reading that wavers, a device that counts in tens, or a battery that was charged or changed somewhere else.
/// </summary>
internal sealed class ChargeTrend
{
    /// <summary>Points up or down that mean something. Below that, readings waver on their own.</summary>
    internal const int Clear = 5;

    private int _low, _firstStep = -1;

    /// <summary>The highest level of the current climb; -1 before the first reading.</summary>
    public int High { get; private set; } = -1;

    /// <summary>
    /// Adds the newest level. True: it climbed and is still at the top. False: it fell. Null: not clear, for example a
    /// level that does not move or the first point below the top.
    /// </summary>
    public bool? Add(int percent)
    {
        bool fell = High >= 0 && (percent < _low || High - percent >= Clear);
        if (High < 0 || fell)
        {
            (_low, High, _firstStep) = (percent, percent, -1);
            return fell ? false : null;
        }
        if (percent > High)
        {
            High = percent;
            if (_firstStep < 0) _firstStep = percent;
        }
        return percent == High && _firstStep >= 0 && High - _firstStep >= Clear ? true : null;
    }
}
