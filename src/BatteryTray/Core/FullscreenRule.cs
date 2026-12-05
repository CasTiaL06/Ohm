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
