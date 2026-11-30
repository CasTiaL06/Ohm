using System.Text.RegularExpressions;

namespace BatteryTray.Core;

internal static class DeviceDiagnostics
{
    public static string Describe(DeviceEntry device)
    {
        var reading = device.Reading;
        var ids = Regex.Matches(device.HardwareId, @"(?i)\b[0-9a-f]{4}:[0-9a-f]{4}\b")
            .Select(match => match.Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal).ToArray();
        string origin = string.IsNullOrWhiteSpace(device.Origin) ? T("Unknown") : Known.OriginLabel(device.Origin);
        string lastReading = device.LastSuccessfulReadingUtc()?.ToLocalTime().ToString("g") ?? "—";
        bool currentCharge = device.IsConnected && reading.Status == ReadingStatus.Ok && !reading.InvalidReportedPercent &&
            DateTime.UtcNow - reading.EffectiveObservedUtc <= PanelView.StaleAfter;
        return string.Join(Environment.NewLine, new[]
        {
            device.DisplayName,
            $"{T("Manufacturer")} · {(string.IsNullOrWhiteSpace(device.Manufacturer) ? "—" : device.Manufacturer)}",
            $"{T("Device category")} · {T(device.Kind.ToString())}",
            $"{T("Connection type")} · {origin}",
            $"VID:PID · {(ids.Length > 0 ? string.Join(", ", ids) : "—")}",
            $"{T("Battery provider")} · {(string.IsNullOrWhiteSpace(device.ProviderName) ? "—" : device.ProviderName)}",
            $"{T("Connected")} · {T(device.IsConnected ? "Yes" : "No")}",
            $"{T("Battery level")} · {(device.EffectivePercent is int p ? $"{p}%" : "—")}",
            $"{T("Charging status")} · {T(!currentCharge ? "Unknown" : reading.ConfirmedCharging ? "charging" : reading.ChargingStateKnown ? "Not charging" : "Unknown")}",
            $"{T("Last successful reading")} · {lastReading}",
            $"{T("Device status")} · {(reading.Status == ReadingStatus.Ok && device.IsConnected ? T("Reading available") : PanelView.Reason(device))}",
        });
    }

    private static string T(string value) => L.T(value, value);
}
