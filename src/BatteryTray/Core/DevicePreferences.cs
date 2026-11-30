namespace BatteryTray.Core;

public sealed class DevicePreferences
{
    public string? Name { get; set; }
    public DeviceKind? Category { get; set; }
    public DeviceKind? Icon { get; set; }
    public string? Accent { get; set; }
    public int? Order { get; set; }
    public bool Hidden { get; set; }
    public bool Pinned { get; set; }
    public bool MuteNotifications { get; set; }
    public bool ExcludeFromTray { get; set; }
    public bool ExcludeFromTaskbar { get; set; }
    public bool ExcludeFromHistory { get; set; }
    public bool ExcludeFromDesktop { get; set; }
    public int? AlertThreshold { get; set; }
}
