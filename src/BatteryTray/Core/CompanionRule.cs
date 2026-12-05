namespace BatteryTray.Core;

/// <summary>
/// An unsupported HID device whose every collection reports the same vendor and the same product string (written by
/// the device itself) as a device that already has a provider is another interface of that product (for example the
/// extra device that appears when a charging cable is plugged in). It is not listed a second time. Two physical
/// devices of a supported model are both supported rows, so they are never merged by this rule.
/// </summary>
internal static class CompanionRule
{
    public static string Key(ushort vendor, string product) => $"{vendor:X4}|{product.Trim().ToLowerInvariant()}";

    public static bool IsCompanion(IEnumerable<(ushort Vendor, string? Product)> group, ISet<string> supported)
    {
        bool any = false;
        foreach (var (vendor, product) in group)
        {
            if (string.IsNullOrWhiteSpace(product) || !supported.Contains(Key(vendor, product))) return false;
            any = true;
        }
        return any;
    }
}
