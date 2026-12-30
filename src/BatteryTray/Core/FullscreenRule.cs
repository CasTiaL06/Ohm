namespace BatteryTray.Core;

/// <summary>
/// "Fullscreen" = the foreground window's rectangle covers the whole monitor it is on. A maximised window stops at the
/// work area (the taskbar stays visible), so it never matches; exclusive fullscreen, borderless fullscreen and browser
/// F11/video fullscreen all do. Judged per monitor, by geometry only, never by program name.
/// </summary>
internal static class FullscreenRule
{
    public static bool Covers(int left, int top, int right, int bottom, int monitorLeft, int monitorTop, int monitorRight, int monitorBottom) =>
        monitorRight > monitorLeft && monitorBottom > monitorTop
        && left <= monitorLeft && top <= monitorTop && right >= monitorRight && bottom >= monitorBottom;
}

/// <summary>
/// Screenshot tools cover the whole monitor while the person picks an area. That is not a game or a video: hiding for it
/// removed the taskbar indicator from the very screenshot being taken (measured with Snipping Tool, 2026-12-22).
/// </summary>
internal static class CaptureTools
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
        { "SnippingTool", "ScreenClippingHost", "ScreenSketch", "ShareX", "Greenshot", "Lightshot", "flameshot", "PicPick" };

    public static bool Contains(string processName) => Names.Contains(processName);
}

/// <summary>
/// After fullscreen the tray may have changed (a 28 px jump was reported when the strip came back at the old place and
/// then moved). The strip waits for one fresh layout before it shows again, but never longer than 1.5 s.
/// </summary>
internal static class StripShowGate
{
    public const long MaxWaitMs = 1_500;

    public static bool MustWaitForLayout(long needFreshSince, long layoutStamp, long now) =>
        needFreshSince != 0 && layoutStamp < needFreshSince && now - needFreshSince <= MaxWaitMs;
}
