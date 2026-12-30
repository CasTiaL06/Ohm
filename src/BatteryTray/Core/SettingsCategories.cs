namespace BatteryTray.Core;

internal static class SettingsCategories
{
    private static readonly Dictionary<string, string[]> Properties = new()
    {
        ["taskbar"] = [nameof(Settings.TaskbarIndicator)],
        ["devices"] = [nameof(Settings.DevicePreferences), nameof(Settings.ChargingDevicesFirst), nameof(Settings.DisconnectedVisibleMinutes)],
        ["history"] = [nameof(Settings.HistoryEnabled), nameof(Settings.HistoryRetentionDays)],
        ["updates"] = [nameof(Settings.AutoUpdateChecks)],
        ["desktop"] = [nameof(Settings.DesktopWidgetEnabled), nameof(Settings.DesktopWidgetVertical), nameof(Settings.DesktopWidgetLocked),
            nameof(Settings.DesktopWidgetTopmost), nameof(Settings.DesktopWidgetClickThrough), nameof(Settings.DesktopWidgetHideFullscreen),
            nameof(Settings.DesktopWidgetOpacity), nameof(Settings.DesktopWidgetScale), nameof(Settings.DesktopWidgetX), nameof(Settings.DesktopWidgetY)],
        ["reading"] = [nameof(Settings.AutoReadMinutes)],
        ["performance"] = [nameof(Settings.PollingMode), nameof(Settings.CustomPollingSeconds)],
        ["tray"] = [nameof(Settings.TrayMonochrome), nameof(Settings.TrayAnimateCharging), nameof(Settings.TrayShowPercentage),
            nameof(Settings.TrayDeviceKey), nameof(Settings.TrayLowLimit), nameof(Settings.TrayMediumLimit), nameof(Settings.TrayAnimationSeconds)],
        ["notifications"] = [nameof(Settings.NotifyPlace), nameof(Settings.NotifySound), nameof(Settings.DeferNotificationsInFullScreen),
            nameof(Settings.AlertsEnabled), nameof(Settings.LowBatteryThreshold), nameof(Settings.NotifyConnected), nameof(Settings.NotifyDisconnected),
            nameof(Settings.NotifyCharging), nameof(Settings.NotifyChargeStopped), nameof(Settings.NotifyChargeComplete),
            nameof(Settings.NotifyCritical), nameof(Settings.ChargeReminderEnabled), nameof(Settings.ChargeReminderLevel), nameof(Settings.NotificationsMuted), nameof(Settings.QuietStartMinute), nameof(Settings.QuietEndMinute)],
        ["general"] = [nameof(Settings.SilentWindowsStartup), nameof(Settings.OpenPanelOnWindowsStartup)],
        ["language"] = [nameof(Settings.Language)],
        ["game"] = [nameof(Settings.GameMode), nameof(Settings.AutoGameMode), nameof(Settings.GameCriticalAlerts)],
        ["shortcuts"] = [nameof(Settings.PanelHotkey), nameof(Settings.RefreshHotkey)],
        ["appearance"] = [nameof(Settings.Appearance), nameof(Settings.GlassOpacity), nameof(Settings.GlassBlur),
            nameof(Settings.ColorMode), nameof(Settings.AccentColor), nameof(Settings.AnimationsEnabled), nameof(Settings.CompactPanel), nameof(Settings.PanelFontSize)],
        ["edge"] = [nameof(Settings.WidgetEnabled), nameof(Settings.WidgetSide), nameof(Settings.WidgetAutoHide),
            nameof(Settings.WidgetHandleColor), nameof(Settings.WidgetMonitor), nameof(Settings.WidgetOffset)],
    };

    public static bool CanReset(string category) => Properties.ContainsKey(category);

    public static void Reset(Settings settings, string category)
    {
        if (!Properties.TryGetValue(category, out var names)) return;
        var defaults = new Settings();
        foreach (var name in names)
        {
            var property = typeof(Settings).GetProperty(name)!;
            property.SetValue(settings, property.GetValue(defaults));
        }
    }
}
