using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// For receivers with one device behind one channel: finds the channel, checks that asking is allowed, opens it, runs the
/// questions and closes it. The questions get the transport as a function, so --selftest runs them without a device.
/// </summary>
internal static class SingleChannel
{
    /// <summary>Writes a request and waits for the first report that <paramref name="isReply"/> accepts. Null: none came in time.</summary>
    internal delegate byte[]? Ask(byte[] request, Func<byte[], bool> isReply, TimeSpan timeout);

    /// <summary>The device's row, or nothing when its receiver is not plugged in.</summary>
    internal static IEnumerable<DeviceEntry> Row(IStandaloneProvider provider, IReadOnlyList<HidCollection> collections, ushort vid, ushort pid,
        string key, string name, DeviceKind kind, Func<HidCollection, bool> isChannel, Func<HidCollection, Ask, BatteryReading> questions,
        bool live = false, string origin = "Dongle")
    {
        var claimed = collections.Where(c => c.Vid == vid && c.Pid == pid).ToList();
        if (claimed.Count == 0) return [];
        return
        [
            new DeviceEntry
            {
                Key = key,
                DisplayName = name,
                HardwareId = Known.Id(vid, pid),
                ProviderName = provider.Name,
                Reading = Read(claimed.Where(isChannel).OrderByDescending(HidRequest.IsVendor).FirstOrDefault(), questions),
                IsConnected = true,
                IsLive = live,
                Kind = kind,
                Origin = origin,
            },
        ];
    }

    private static BatteryReading Read(HidCollection? channel, Func<HidCollection, Ask, BatteryReading> questions)
    {
        if (channel is null) return BatteryReading.NoData(L.T("não achei o canal de bateria deste aparelho", "couldn’t find this device’s battery channel"));
        if (HidRequest.BatteryQueryRestriction(channel) is { } restriction) return BatteryReading.NoData(restriction);

        using var session = HidRequest.Open(new[] { channel });
        if (session is null) return BatteryReading.NoData(L.T("o canal de bateria não abriu", "the battery channel didn’t open"));
        return questions(channel, (request, isReply, timeout) => session.Ask(channel, request, isReply, timeout));
    }
}
