using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// ASUS ROG mouse paired with the ROG Omni receiver (0B05:1ACE), collection FF01 with 64-byte reports. One question:
///   03 12 07  the reply repeats the three bytes; level (1..100) in byte 5, byte 10 other than 0 = charging
/// Level 0, or FF AA in place of the command: the mouse sleeps or is off.
///
/// The receiver can also say which mouse is paired. That is not a battery question, so the row has the receiver's name.
///
/// Format (only the format, no copied code): Joule, from two captures of Armoury Crate (62 % and 73 %), and G-Helper, which
/// asks the same question and also reads the charging byte. Not tested in Ohm.
/// </summary>
public sealed class RogOmniProvider : IStandaloneProvider
{
    private const ushort Vid = 0x0B05, Pid = 0x1ACE;
    private static readonly byte[] AskBattery = { 0x03, 0x12, 0x07 };

    public string Name => "ROG Omni";

    public bool Handles(ushort vid, ushort pid) => vid == Vid && pid == Pid;

    internal static bool IsChannel(HidCollection c) =>
        c.Vid == Vid && c.Pid == Pid && c.UsagePage == 0xFF01 && c.InputLen >= 64 && c.OutputLen >= 64;

    public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections) =>
        SingleChannel.Row(this, collections, Vid, Pid, "asus:rog-omni", "ASUS ROG (Omni Receiver)", DeviceKind.Mouse, IsChannel, (_, ask) => Question(ask));

    internal static BatteryReading Question(SingleChannel.Ask ask)
    {
        if (ask(AskBattery, IsReply, TimeSpan.FromSeconds(1)) is not { } r)
            return BatteryReading.NoData(L.T("o mouse não respondeu; pode estar dormindo, mexa nele e atualize", "the mouse didn’t answer; it may be asleep, move it and refresh"));
        if (r[1] == 0xFF || r[5] == 0)
            return BatteryReading.NoData(L.T("dormindo ou desligado; mexa no aparelho e atualize", "asleep or off; move the device and refresh"));
        return r[5] > 100
            ? BatteryReading.NoData(L.T("o aparelho mandou um valor fora da faixa", "the device sent an out-of-range value"))
            : BatteryReading.WithCharging(r[5], r[10] != 0);
    }

    private static bool IsReply(byte[] r) =>
        r.Length >= 11 && r[0] == 0x03 && (r[1] == 0x12 && r[2] == 0x07 || r[1] == 0xFF && r[2] == 0xAA);
}
