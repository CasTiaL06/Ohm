using System.Drawing;
using System.Text.Json;

namespace BatteryTray.Core;

/// <summary>
/// The strip lives only inside the taskbar: left of the tray anchor, or directly
/// left of the Start button on a centered taskbar. There is no third place (it used to be "above the bar",
/// which put it over the clock).
/// </summary>
internal enum TaskbarSide { Right, Left }

/// <summary>Free taskbar space for a strip of a given size. A side is null when the strip does not fit there.</summary>
internal sealed record TaskbarRoom(Rectangle? Right, Rectangle? Left, IReadOnlyList<(int From, int To)> Free)
{
    public static readonly TaskbarRoom None = new(null, null, []);

    public string Describe() => Free.Count == 0 ? "none"
        : string.Join(" ", Free.Select(span => $"[{span.From}..{span.To}]={span.To - span.From}px"));
}

internal static class TaskbarPlacement
{
    /// <summary>
    /// Free horizontal spans inside the bar, left of <paramref name="anchor"/>, that a
    /// width x height strip can use without touching any occupied rectangle
    /// (each padded by <paramref name="gap"/>). Pure geometry, physical pixels.
    /// </summary>
    public static TaskbarRoom Measure(Rectangle bar, int anchor, IEnumerable<Rectangle> occupied,
        int width, int height, int gap)
    {
        if (width <= 0 || height <= 0 || height > bar.Height || anchor <= bar.Left || anchor > bar.Right)
            return TaskbarRoom.None;

        int y = bar.Top + (bar.Height - height) / 2;
        int start = bar.Left + gap, limit = anchor - gap;
        if (limit - start < width) return TaskbarRoom.None;

        var blocked = occupied
            .Where(rect => rect.Bottom > y && rect.Top < y + height)
            .Select(rect => (From: rect.Left - gap, To: rect.Right + gap))
            .Where(span => span.To > start && span.From < limit)
            .OrderBy(span => span.From)
            .ToArray();

        var free = new List<(int From, int To)>();
        int cursor = start;
        foreach (var span in blocked)
        {
            if (span.From > cursor) free.Add((cursor, Math.Min(span.From, limit)));
            cursor = Math.Max(cursor, span.To);
            if (cursor >= limit) break;
        }
        if (cursor < limit) free.Add((cursor, limit));

        Rectangle? right = null, left = null;
        if (free.Count > 0 && free[^1].To == limit && free[^1].To - free[^1].From >= width)
            right = new Rectangle(limit - width, y, width, height);
        // Left: against the buttons that follow the free space, so on a centered taskbar right beside Start and not at
        // the far end (user decision, 2026-12-26). A taskbar aligned to the left has no such space.
        var beforeButtons = free.Where(span => span.To < limit && span.To - span.From >= width)
            .OrderByDescending(span => span.To - span.From).Take(1).ToArray();
        if (beforeButtons.Length > 0) left = new Rectangle(beforeButtons[0].To - width, y, width, height);
        else if (right is not null) left = new Rectangle(free[^1].From, y, width, height);
        return new TaskbarRoom(right, left, free);
    }

    /// <summary>The side to use when nothing is placed yet: right unless the user prefers left.</summary>
    public static TaskbarSide? Prefer(TaskbarRoom room, string preference) =>
        preference == "left" && room.Left is not null ? TaskbarSide.Left
        : room.Right is not null ? TaskbarSide.Right
        : room.Left is not null ? TaskbarSide.Left
        : null;

    /// <summary>The widest free space in the bar, on either side: what the strip can use without getting narrower.</summary>
    public static int WidestFree(Rectangle bar, int anchor, IEnumerable<Rectangle> occupied, int height, int gap) =>
        Measure(bar, anchor, occupied, 1, height, gap).Free.Select(span => span.To - span.From).DefaultIfEmpty(0).Max();
}

/// <summary>
/// Decides which side the strip is on. It only ever sees fresh, verified
/// layouts: a failed or skipped scan is simply not reported, so it neither
/// counts as proof nor wipes a pending decision. Moving needs repeated
/// agreement (hysteresis in both directions) and a pending decision expires
/// if it is not confirmed in time.
/// </summary>
internal sealed class TaskbarPlacementState
{
    public const int LeaveObservations = 2;   // current side is full
    public const int ReturnObservations = 3;  // back to the preferred right side, with spare room
    public const long PendingWindowMs = 30_000;
    public const string WaitingSettled = "waiting for a settled layout";

    public readonly record struct Decision(TaskbarSide? Side, bool Changed, string Reason);

    private bool _pending;
    private TaskbarSide? _target;
    private int _count;
    private long _since;
    private string? _signature, _firstSignature;
    private bool _needSettled;

    public TaskbarSide? Side { get; private set; }

    /// <summary>A move to another side (or hiding) is waiting for confirmation: callers may confirm sooner than the normal scan period.</summary>
    public bool Pending => _pending;

    /// <summary>True once a first valid side was chosen since the last <see cref="Invalidate"/>.</summary>
    public bool Placed { get; private set; }

    /// <summary>
    /// Forget everything: next verified layout is a fresh first placement (size, preference or taskbar geometry changed).
    /// <paramref name="requireSettled"/>: after a display change Explorer's layout is still moving (stale or half-built
    /// results, anchor jumping by tens of pixels), so the first placement waits for two identical looks.
    /// </summary>
    public void Invalidate(bool requireSettled = false)
    {
        Side = null;
        Placed = false;
        _needSettled = requireSettled;
        _firstSignature = null;
        ClearPending();
    }

    /// <param name="room">Room for the current strip size.</param>
    /// <param name="roomy">Room for the strip plus spare margin; used to come back to the right side without flapping.</param>
    public Decision Observe(TaskbarRoom room, TaskbarRoom roomy, string preference, long now)
    {
        if (!Placed)
        {
            if (_needSettled)
            {
                string look = room.Describe() + "|" + roomy.Describe();
                if (_firstSignature != look)
                {
                    _firstSignature = look;
                    return new Decision(null, false, WaitingSettled);
                }
            }
            var first = TaskbarPlacement.Prefer(room, preference);
            if (first is null) return new Decision(null, false, "no room on either side");
            Side = first;
            Placed = true;
            _needSettled = false;
            ClearPending();
            return new Decision(first, true, "first valid layout");
        }

        var current = Side;
        TaskbarSide? want;
        string why;
        bool returning = false;
        if (current is null)
        {
            want = TaskbarPlacement.Prefer(roomy, preference);
            why = "room is available again";
        }
        else if (Fits(room, current.Value))
        {
            returning = current == TaskbarSide.Left && preference != "left" && roomy.Right is not null;
            want = returning ? TaskbarSide.Right : current;
            why = "right side has spare room again";
        }
        else
        {
            want = TaskbarPlacement.Prefer(room, preference);
            why = current == TaskbarSide.Right ? "right side is full" : "left side is full";
        }

        if (want == current)
        {
            ClearPending();
            return new Decision(current, false, "");
        }

        if (!_pending || _target != want || now - _since > PendingWindowMs)
        {
            _pending = true;
            _target = want;
            _count = 0;
            _since = now;
            _signature = null;
        }
        // Count only settled looks: if the free space differs from the previous look the taskbar is still
        // moving (button animation, tray change), so confirmation starts over. This is what lets looks come
        // quickly (~200 ms apart) without a transient state moving the strip.
        string signature = room.Describe() + "|" + roomy.Describe();
        if (_signature is not null && _signature != signature)
        {
            _count = 0;
            _since = now;
        }
        _signature = signature;
        int needed = returning ? ReturnObservations : LeaveObservations;
        if (++_count < needed)
            return new Decision(current, false, $"{why}; waiting for confirmation {_count}/{needed} (target {want?.ToString() ?? "hidden"})");

        Side = want;
        ClearPending();
        return new Decision(want, true, why);
    }

    private static bool Fits(TaskbarRoom room, TaskbarSide side) =>
        side == TaskbarSide.Right ? room.Right is not null : room.Left is not null;

    private void ClearPending()
    {
        _pending = false;
        _target = null;
        _count = 0;
        _signature = null;
    }
}

/// <summary>
/// Result of one UI Automation scan of the taskbar, as plain integers so the
/// helper process can hand it over as JSON. <see cref="Failure"/> says why a scan
/// produced no usable layout; a failed scan is never a valid layout.
/// </summary>
internal sealed record TaskbarScanResult(int Anchor, string Source, int[][] Occupied, string? Failure = null)
{
    public bool IsValid => Failure is null && Anchor > 0 && Occupied is { Length: > 0 };

    public static TaskbarScanResult Failed(string reason) => new(0, "", [], reason);

    public static TaskbarScanResult Success(int anchor, string source, IEnumerable<Rectangle> occupied) =>
        new(anchor, source, occupied.Select(r => new[] { r.Left, r.Top, r.Right, r.Bottom }).ToArray());

    public Rectangle[] Rectangles() =>
        (Occupied ?? []).Where(a => a is { Length: 4 }).Select(a => Rectangle.FromLTRB(a[0], a[1], a[2], a[3])).ToArray();

    public string ToJson() => JsonSerializer.Serialize(this);

    public static TaskbarScanResult? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<TaskbarScanResult>(json); }
        catch (JsonException) { return null; }
    }
}
