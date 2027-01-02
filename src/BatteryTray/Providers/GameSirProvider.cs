using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// GameSir Cyclone 2 in XInput mode (3537:100B). One question, 0F F2, starts a stream of reports 12 with the level (1..100) in
/// byte 36; the first one is taken. Nothing in them is known to be the charging state, so none is shown.
///
/// XInput lists this controller too, but only ever as "wired": <see cref="XInputProvider"/> leaves it out.
///
/// Format (only the format, no copied code): Joule, from two captures (58 % and 48 %) and checked there on a real
/// controller. Not tested in Ohm.
/// </summary>
public sealed class GameSirProvider : IStandaloneProvider
{
    internal const ushort Vid = 0x3537, Pid = 0x100B;
    private const int LevelAt = 36;

    public string Name => "GameSir";

    public bool Handles(ushort vid, ushort pid) => vid == Vid && pid == Pid;

    internal static bool IsChannel(HidCollection c) =>
        c.Vid == Vid && c.Pid == Pid && HidRequest.CanAsk(c) && c.InputLen is 64 or 65 && c.OutputLen is 64 or 65;

    public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections) =>
        SingleChannel.Row(this, collections, Vid, Pid, "gamesir:cyclone2", "GameSir Cyclone 2", DeviceKind.Gamepad, IsChannel,
            (channel, ask) => Question(ask, channel.OutputLen), origin: "USB"); // the captures do not say whether receiver or cable

    internal static BatteryReading Question(SingleChannel.Ask ask, int outputLen)
    {
        // 65 = no report ids: Windows wants a 0 in front.
        byte[] request = outputLen == 65 ? [0x00, 0x0F, 0xF2] : [0x0F, 0xF2];
        return ask(request, r => ParsePercent(r) is not null, TimeSpan.FromSeconds(1)) is { } reply
            ? BatteryReading.Percentage(ParsePercent(reply)!.Value)
            : BatteryReading.NoData(L.T("não respondeu; ligue o aparelho e atualize", "didn’t answer; turn the device on and refresh"));
    }

    internal static int? ParsePercent(byte[] r)
    {
        int start = r.Length > 0 && r[0] == 0x00 ? 1 : 0;
        return r.Length > start + LevelAt && r[start] == 0x12 && r[start + LevelAt] is >= 1 and <= 100 ? r[start + LevelAt] : null;
    }
}
