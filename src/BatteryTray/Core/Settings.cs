using System.Text.Json;
using System.Text.Json.Serialization;

namespace BatteryTray.Core;

public sealed class Settings
{
    [JsonPropertyName("devices")]
    public Dictionary<string, DevicePreferences> DevicePreferences { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    internal DevicePreferences? PreferencesFor(string key) =>
        DevicePreferences.GetValueOrDefault(key) ?? DevicePreferences.GetValueOrDefault(ReadingService.ModelKey(key));
    public bool HistoryEnabled { get; set; }
    public int HistoryRetentionDays { get; set; } = 30;
    public string? PanelHotkey { get; set; } = "Ctrl+Alt+B";
    public string? RefreshHotkey { get; set; }
    public bool GameMode { get; set; }
    public bool AutoGameMode { get; set; }
    public bool GameCriticalAlerts { get; set; }
    public bool OpenPanelOnWindowsStartup { get; set; }
    public bool SilentWindowsStartup { get; set; } = true;
    public bool AnimationsEnabled { get; set; } = true;
    public string ColorMode { get; set; } = "system";
    public bool CompactPanel { get; set; }
    public int PanelFontSize { get; set; } = 14;
    public bool AutoUpdateChecks { get; set; } = true;
    public bool DesktopWidgetEnabled { get; set; }
    public bool DesktopWidgetVertical { get; set; }
    public bool DesktopWidgetLocked { get; set; }
    public bool DesktopWidgetTopmost { get; set; }
    public bool DesktopWidgetClickThrough { get; set; }
    public bool DesktopWidgetHideFullscreen { get; set; } = true;
    public int DesktopWidgetOpacity { get; set; } = 90;
    public int DesktopWidgetScale { get; set; } = 100;
    public int? DesktopWidgetX { get; set; }
    public int? DesktopWidgetY { get; set; }
    public string PollingMode { get; set; } = "balanced";
    public int CustomPollingSeconds { get; set; } = 60;
    public bool ChargingDevicesFirst { get; set; }
    public int DisconnectedVisibleMinutes { get; set; }
    internal int BluetoothPollingSeconds => PollingMode switch
    {
        "performance" => 180,
        "fast" => 30,
        "custom" => Math.Clamp(CustomPollingSeconds, 15, 600),
        _ => 60,
    };

    [JsonPropertyName("lowBatteryThreshold")]
    public int LowBatteryThreshold { get; set; } = 20;

    [JsonPropertyName("alertsEnabled")]
    public bool AlertsEnabled { get; set; } = true;

    public bool NotifyConnected { get; set; } = true;
    public bool NotifyDisconnected { get; set; } = true;
    public bool NotifyCharging { get; set; } = true;
    public bool NotifyChargeStopped { get; set; } = true;
    public bool NotifyChargeComplete { get; set; } = true;
    public bool NotifyCritical { get; set; } = true;
    public bool NotificationsMuted { get; set; }
    public int? QuietStartMinute { get; set; }
    public int? QuietEndMinute { get; set; }

    [JsonPropertyName("deferNotificationsInFullScreen")]
    public bool DeferNotificationsInFullScreen { get; set; } = true;

    /// <summary>
    /// Listener passivo permanente para dispositivos que so respondem quando o
    /// software do fabricante pergunta (ex.: Rapoo). Nao e' polling: e' um unico
    /// handle aberto, escutando.
    /// </summary>
    [JsonPropertyName("passiveListenersEnabled")]
    public bool PassiveListenersEnabled { get; set; } = true;

    /// <summary>"So escutar": a porta de escrita recusa toda pergunta, ate nas marcas permitidas (camada de seguranca, 2026-11-12).</summary>
    [JsonPropertyName("listenOnly")]
    public bool ListenOnly { get; set; }

    /// <summary>Marcas (VID em hex, ex. "046D") que a pessoa deixou o Ohm perguntar a bateria. Marca nao testada fora daqui nao recebe pergunta.</summary>
    [JsonPropertyName("askAllowedVids")]
    public List<string> AskAllowedDevices { get; set; } = new();

    [JsonPropertyName("showUnsupported")]
    public bool ShowUnsupported { get; set; } = true;

    /// <summary>"glass" (vidro tingido), "system" (Mica) ou "solid".</summary>
    [JsonPropertyName("appearance")]
    public string Appearance { get; set; } = "glass";

    /// <summary>Opacidade da pelicula do vidro tingido, em %. 50 = TintedGlass do Windhawk.</summary>
    [JsonPropertyName("glassOpacity")]
    public int GlassOpacity { get; set; } = 30; // desfoque ligado por padrao: o borrado ja separa o texto do fundo

    [JsonPropertyName("widgetEnabled")]
    public bool WidgetEnabled { get; set; } = true;

    [JsonPropertyName("taskbarIndicator")]
    public TaskbarIndicatorSettings TaskbarIndicator { get; set; } = new();

    [JsonPropertyName("trayMonochrome")]
    public bool TrayMonochrome { get; set; }

    [JsonPropertyName("trayAnimateCharging")]
    public bool TrayAnimateCharging { get; set; } = true;

    public bool TrayShowPercentage { get; set; }
    public string? TrayDeviceKey { get; set; }
    public int TrayLowLimit { get; set; } = 20;
    public int TrayMediumLimit { get; set; } = 50;
    public double TrayAnimationSeconds { get; set; } = 3.6;

    /// <summary>"right" ou "left".</summary>
    [JsonPropertyName("widgetSide")]
    public string WidgetSide { get; set; } = "right";

    [JsonPropertyName("widgetAutoHide")]
    public bool WidgetAutoHide { get; set; } = true;

    /// <summary>Monitor do widget (nome do dispositivo, ex. \\.\DISPLAY2). Vazio = o principal.</summary>
    [JsonPropertyName("widgetMonitor")]
    public string WidgetMonitor { get; set; } = "";

    /// <summary>Altura do widget como fracao da area de trabalho (0..1), a partir do topo.</summary>
    [JsonPropertyName("widgetOffset")]
    public double WidgetOffset { get; set; } = 0.44;

    /// <summary>Cor da alca do widget: "joule" (a do app), "windows", "white", "neutral" ou "#RRGGBB".</summary>
    [JsonPropertyName("widgetHandleColor")]
    public string WidgetHandleColor { get; set; } = "joule";

    /// <summary>Aviso de conectar/desconectar (e de bateria baixa): "widget", "windows" ou "off".</summary>
    [JsonPropertyName("notifyPlace")]
    public string NotifyPlace { get; set; } = "widget";

    /// <summary>Os cinco toques dos avisos (conectou, achei, nao achei, bateria baixa, desconectou).</summary>
    [JsonPropertyName("notifySound")]
    public bool NotifySound { get; set; } = true;

    /// <summary>Vidro tingido com desfoque do fundo (so com "Efeitos de transparencia" ligado).</summary>
    [JsonPropertyName("glassBlur")]
    public bool GlassBlur { get; set; } = true;

    /// <summary>Idioma da interface: "auto" (o do Windows), "pt", "en", "fr" ou "ru". Vale ao abrir o app.</summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = "auto";

    /// <summary>Versao da ultima abertura: muda depois de uma atualizacao e abre a tela de apoio (Core.Changes).</summary>
    [JsonPropertyName("lastVersion")]
    public string LastVersion { get; set; } = "";

    /// <summary>Contador da tela de apoio: aparelhos que ja apareceram com bateria (chaves). So neste PC, nunca enviado.</summary>
    [JsonPropertyName("devicesSeen")]
    public List<string> DevicesSeen { get; set; } = new();

    /// <summary>Contador da tela de apoio: avisos de bateria baixa mostrados. So neste PC, nunca enviado.</summary>
    [JsonPropertyName("lowAlerts")]
    public int LowAlerts { get; set; }

    /// <summary>A pessoa ja viu as boas-vindas da beta (fechou por Comecar, Pular ou Esc).</summary>
    [JsonPropertyName("onboardingDone")]
    public bool OnboardingDone { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string ExportBackup()
    {
        var backup = JsonSerializer.SerializeToNode(new SettingsBackup(1, this), Options)!.AsObject();
        var preferences = backup[nameof(SettingsBackup.Preferences)]!.AsObject();
        preferences.Remove("askAllowedVids"); // HID authorizations belong to the local installation.
        return backup.ToJsonString(Options);
    }

    public static Settings ImportBackup(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid settings document.");
        Settings? imported;
        if (document.RootElement.TryGetProperty(nameof(SettingsBackup.Version), out _))
        {
            var backup = JsonSerializer.Deserialize<SettingsBackup>(json, Options);
            if (backup is not { Version: 1 }) throw new JsonException("Unsupported settings backup version.");
            imported = backup.Preferences;
        }
        else
        {
            if (!document.RootElement.TryGetProperty("lowBatteryThreshold", out _) &&
                !document.RootElement.TryGetProperty("appearance", out _) &&
                !document.RootElement.TryGetProperty("language", out _))
                throw new JsonException("Unrecognized settings backup.");
            imported = JsonSerializer.Deserialize<Settings>(json, Options);
        }
        if (imported is null) throw new JsonException("Missing settings.");
        return Normalize(imported);
    }

    internal void ReplaceStoredPreferences(Settings current)
    {
        // Imports and resets preserve local permissions and installation metadata.
        AskAllowedDevices = current.AskAllowedDevices.ToList();
        ListenOnly = current.ListenOnly;
        OnboardingDone = current.OnboardingDone;
        LastVersion = current.LastVersion;
        DevicesSeen = current.DevicesSeen.ToList();
        LowAlerts = current.LowAlerts;
        AppPaths.EnsureDir();
        AppPaths.WriteAtomic(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Options));
    }

    private sealed record SettingsBackup(int Version, Settings Preferences);

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile));
                if (s is not null) return Normalize(s);
            }
        }
        catch (Exception ex) { Log.Error("Settings.Load", ex); }
        return new Settings();
    }

    private static Settings Normalize(Settings s)
    {
        s.LowBatteryThreshold = Math.Clamp(s.LowBatteryThreshold, 1, 99);
        s.GlassOpacity = Math.Clamp(s.GlassOpacity, 20, 95);
        s.WidgetOffset = Math.Clamp(double.IsFinite(s.WidgetOffset) ? s.WidgetOffset : 0.44, 0, 1);
        s.WidgetHandleColor = HandleColor(s.WidgetHandleColor);
        s.TaskbarIndicator ??= new TaskbarIndicatorSettings();
        s.TaskbarIndicator.Normalize();
        s.HistoryRetentionDays = Math.Clamp(s.HistoryRetentionDays, 7, 90);
        s.DesktopWidgetOpacity = Math.Clamp(s.DesktopWidgetOpacity, 25, 100);
        s.DesktopWidgetScale = Math.Clamp(s.DesktopWidgetScale, 75, 150);
        if (s.QuietStartMinute is < 0 or >= 1440) s.QuietStartMinute = null;
        if (s.QuietEndMinute is < 0 or >= 1440) s.QuietEndMinute = null;
        s.CustomPollingSeconds = Math.Clamp(s.CustomPollingSeconds, 15, 600);
        s.DisconnectedVisibleMinutes = Math.Clamp(s.DisconnectedVisibleMinutes, 0, 15);
        if (s.PollingMode is not ("performance" or "balanced" or "fast" or "custom")) s.PollingMode = "balanced";
        s.PanelFontSize = Math.Clamp(s.PanelFontSize, 12, 18);
        if (s.ColorMode is not ("system" or "light" or "dark")) s.ColorMode = "system";
        s.DevicePreferences = (s.DevicePreferences ?? new()).Where(pair => pair.Value is not null)
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase);
        foreach (var device in s.DevicePreferences.Values)
        {
            if (device.AlertThreshold is < 1 or > 99) device.AlertThreshold = null;
            if (device.Order is < 1 or > 99) device.Order = null;
            if (device.Category is { } category && !Enum.IsDefined(category)) device.Category = null;
            if (device.Icon is { } icon && !Enum.IsDefined(icon)) device.Icon = null;
        }
        s.TrayLowLimit = Math.Clamp(s.TrayLowLimit, 1, 98);
        s.TrayMediumLimit = Math.Clamp(s.TrayMediumLimit, s.TrayLowLimit + 1, 99);
        s.TrayAnimationSeconds = Math.Clamp(double.IsFinite(s.TrayAnimationSeconds) ? s.TrayAnimationSeconds : 3.6, 2, 8);
        s.DevicesSeen ??= [];
        s.AskAllowedDevices ??= [];
        if (s.NotifyPlace is not ("widget" or "windows" or "off")) s.NotifyPlace = "widget";
        if (s.Appearance is not ("glass" or "system" or "solid")) s.Appearance = "glass";
        return s;
    }

    /// <summary>O settings.json pode ser editado a mao: valor estranho volta para a cor do app.</summary>
    public static string HandleColor(string? value) =>
        value is "joule" or "windows" or "white" or "neutral"
        || (value is { Length: 7 } && value[0] == '#' && value[1..].All(Uri.IsHexDigit))
            ? value : "joule";

    public void Save()
    {
        try
        {
            AppPaths.EnsureDir();
            AppPaths.WriteAtomic(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception ex) { Log.Error("Settings.Save", ex); }
    }
}
