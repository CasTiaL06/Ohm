namespace BatteryTray.Core;

/// <summary>
/// An unsupported HID device whose every collection reports the same vendor and the same product string (written by
/// the device itself) as a device that already has a provider is another interface of that product (for example the
/// extra device that appears when a charging cable is plugged in). It is not listed a second time. Two physical
/// devices of a supported model are both supported rows, so they are never merged by this rule.
/// </summary>
internal static class CompanionRule
{
    /// <summary>
    /// Keys of the collections that may make a companion: they belong to a device with a provider AND their
    /// device-reported product string equals the model name of a supported row. A generic string shared by different
    /// models ("USB Receiver") is never equal to a model name, so it can never hide an unrelated unsupported device.
    /// </summary>
    public static HashSet<string> SupportedKeys(IEnumerable<(ushort Vendor, ushort Product, string? Name)> collections,
        Func<ushort, ushort, bool> hasProvider, IEnumerable<string> supportedNames)
    {
        var names = new HashSet<string>(supportedNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>();
        foreach (var (vendor, pid, name) in collections)
            if (!string.IsNullOrWhiteSpace(name) && names.Contains(name.Trim()) && hasProvider(vendor, pid)) keys.Add(Key(vendor, name));
        return keys;
    }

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
