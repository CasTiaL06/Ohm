using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// Nintendo Switch Pro Controller (057E:2009). Ohm only listens; nothing is sent to it.
///
/// In its full mode (reports 30 and 21) byte 2 carries the battery: bits 7-5 = level 0..4, bit 4 = charging, bit 0 = powered
/// over USB. These are steps, not percentages. Linux and SDL both call 2 a normal level (the oldest notes call it "low"), so
/// the low-battery warning starts at 1.
///
/// The controller starts in a simple mode without the battery. Only a program that writes to it switches the full mode on,
/// like Steam, and over the cable it also expects a handshake. Ohm does neither, so without such a program there is no value.
///
/// Format (only the format, no copied code): the Linux driver hid-nintendo and SDL. Checked by a Joule user over Bluetooth
/// with Steam open (byte 2 = 40); over the cable nobody checked it. Not tested in Ohm.
/// </summary>
public sealed class SwitchProProvider : IBatteryProvider
{
    private const ushort Vid = 0x057E, Pid = 0x2009;

    public string Name => "Switch Pro";

    public IReadOnlyList<(ushort Vid, ushort Pid)> SupportedIds { get; } = [(Vid, Pid)];

    public string LogicalKey(ushort vid, ushort pid) => "nintendo:switch-pro";

    public string DisplayName(ReadContext ctx) => "Switch Pro Controller";

    public BatteryReading Read(ReadContext ctx) => Read(ctx.Find(Vid, Pid).Where(IsPad).ToList(), HidOneShot.WaitForReport);

    /// <summary>Joystick (04) or gamepad (05), depending on the connection.</summary>
    internal static bool IsPad(HidCollection c) => c.UsagePage == 0x0001 && c.Usage is 0x0004 or 0x0005;

    internal static BatteryReading Read(IReadOnlyList<HidCollection> pads, Func<HidCollection, Func<byte[], bool>, TimeSpan, byte[]?> read)
    {
        if (pads.Count == 0)
            return BatteryReading.Disconnected(L.T("controle nao esta presente", "controller not present"));

        var pad = pads[0];
        var report = DualSenseProvider.ReadAvailablePadReport(pads, r => Parse(r) is not null, (candidate, isValid, timeout) =>
        {
            var heard = read(candidate, isValid, timeout);
            if (heard is not null) pad = candidate;
            return heard;
        });
        // Bluetooth HID devices carry this service id in their Windows path.
        string origin = pad.Path.Contains("{00001124-", StringComparison.OrdinalIgnoreCase) ? "Bluetooth" : "Cabo";

        if (report is null)
            return new BatteryReading
            {
                Status = ReadingStatus.NoData,
                Origin = origin,
                Detail = L.T("o controle só informa a bateria quando outro programa (como a Steam) está aberto",
                    "the controller only reports battery while another app (like Steam) is open"),
            };

        var (level, power) = Parse(report)!.Value;
        return BatteryReading.CoarseWithPlugState(level, power,
            pads.Count > 1 ? L.T($"{pads.Count} controles; mostrando o primeiro", $"{pads.Count} controllers; showing the first") : null, origin);
    }

    internal static (string Level, PlugState Power)? Parse(byte[] r)
    {
        if (r.Length < 13 || r[0] is not (0x30 or 0x21)) return null;
        string? level = (r[2] >> 5) switch { 0 => "EMPTY", 1 => "LOW", 2 or 3 => "MEDIUM", 4 => "FULL", _ => null };
        if (level is null) return null;
        bool charging = (r[2] & 0x10) != 0, powered = (r[2] & 0x01) != 0;
        return (level, charging ? PlugState.Charging : powered && level == "FULL" ? PlugState.Full : PlugState.Unplugged);
    }
}
