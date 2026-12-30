namespace BatteryTray.Core;

/// <summary>One way to draw the strip. <paramref name="Shown"/>: the device rows that are drawn, by index.</summary>
internal sealed record TaskbarFitLevel(double Width, bool Tight, IReadOnlyList<int> Shown);

/// <summary>
/// Only for a taskbar with no room on either side (one aligned to the left, with many windows): the strip gets narrower
/// instead of vanishing. First less space between the devices, then fewer devices, the lowest battery last to go.
/// Like <see cref="TaskbarPlacementState"/> it only acts on repeated, settled looks, so an animation changes nothing.
/// </summary>
internal sealed class TaskbarFit
{
    public const double TightSpacing = 6, TightIconGap = 2, IconGap = 4;
    public const int ShrinkObservations = 2, GrowObservations = 3;

    private int _count, _target = -1, _seen = -1;

    public int Level { get; private set; }

    /// <summary>A change is waiting for confirmation: callers may look again sooner.</summary>
    public bool Pending => _target >= 0;

    /// <param name="lines">Width of each device row without the space before it, and how many icons it has.</param>
    /// <returns>From the full strip to the narrowest one, each narrower than the one before.</returns>
    public static IReadOnlyList<TaskbarFitLevel> Levels(IReadOnlyList<(double Width, int Icons)> lines, IReadOnlyList<int?> percents, double spacing)
    {
        var all = Enumerable.Range(0, lines.Count).ToArray();
        var levels = new List<TaskbarFitLevel> { new(lines.Sum(line => line.Width) + spacing * Math.Max(0, lines.Count - 1), false, all) };
        var lowestFirst = all.OrderBy(i => percents[i] ?? 101).ThenBy(i => i).ToArray();
        for (int count = lines.Count; count >= 1; count--)
        {
            var shown = lowestFirst.Take(count).Order().ToArray();
            double width = shown.Sum(i => lines[i].Width - lines[i].Icons * (IconGap - TightIconGap)) + Math.Min(spacing, TightSpacing) * (count - 1);
            if (width < levels[^1].Width) levels.Add(new(width, true, shown));
        }
        return levels;
    }

    /// <param name="available">The widest free space in the taskbar, in pixels.</param>
    /// <param name="widths">Pixel width of every level.</param>
    /// <param name="spare">Extra room needed before the strip grows again, so it does not flap.</param>
    /// <param name="fresh">Nothing is placed yet, or the devices changed: decide at once.</param>
    public int Observe(int available, IReadOnlyList<int> widths, int spare, bool fresh)
    {
        int Widest(int margin)
        {
            for (int i = 0; i < widths.Count; i++) if (widths[i] + margin <= available) return i;
            return widths.Count - 1;   // not even the narrowest fits: the placement hides the strip
        }
        if (fresh || Level >= widths.Count)
        {
            ClearPending();
            return Level = Widest(0);
        }
        bool tooWide = widths[Level] > available;
        int want = tooWide ? Widest(0) : Math.Min(Level, Widest(spare));
        if (want == Level) { ClearPending(); return Level; }
        if (_target != want || _seen != available) _count = 0;
        (_target, _seen) = (want, available);
        if (++_count >= (tooWide ? ShrinkObservations : GrowObservations)) { Level = want; ClearPending(); }
        return Level;
    }

    private void ClearPending() => (_count, _target, _seen) = (0, -1, -1);
}