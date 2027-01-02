using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// ASUS ROG Pelta headset through its 2.4 GHz receiver (0B05:1B84), collection FF00 with 64-byte reports. Two questions per
/// reading, one after the other; each reply repeats the three bytes of its question:
///   CC 12 07  level (1..100) in byte 6
///   CC 12 08  byte 5: 1 = charging, 0 = not charging
/// FF AA in place of the command, or in bytes 5 and 6: the receiver does not reach the headset.
///
/// The headset also reports by itself: CC 12 08 when the cable goes in or out, and CC 12 09 with the level in byte 5. For
/// these Ohm only listens.
///
/// Format (only the format, no copied code): Joule, checked there on a real headset, and G-Helper, which asks the same two
/// questions. Not tested in Ohm.
/// </summary>
public sealed class RogPeltaProvider : IStandaloneProvider, IChargeEventSource
{
    private const ushort Vid = 0x0B05, Pid = 0x1B84;
    private const string DeviceKey = "asus:rog-pelta";
    private static readonly TimeSpan AskTimeout = TimeSpan.FromMilliseconds(1500);
    private static readonly byte[] AskLevel = { 0xCC, 0x12, 0x07 };
    private static readonly byte[] AskCharging = { 0xCC, 0x12, 0x08 };

    private readonly ChargeEventListener _listener;
    private readonly object _gate = new();
    private bool? _lastCharging;
    private DateTime? _cableMovedUtc;

    public RogPeltaProvider() : this(null, null) { }

    /// <summary>With a fake report source, for --selftest.</summary>
    internal RogPeltaProvider(Func<HidCollection, Action<byte[]>, IReportSource?>? open, Func<string, bool>? isOpen) =>
        _listener = new ChargeEventListener(IsChannel, Hear, open, isOpen);

    public string Name => "ROG Pelta";

    public bool Handles(ushort vid, ushort pid) => vid == Vid && pid == Pid;

    internal static bool IsChannel(HidCollection c) =>
        c.Vid == Vid && c.Pid == Pid && c.UsagePage == 0xFF00 && c.InputLen >= 64 && c.OutputLen >= 64;

    public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections) =>
        SingleChannel.Row(this, collections, Vid, Pid, DeviceKey, "ROG Pelta", DeviceKind.Headset, IsChannel, (_, ask) => Questions(ask),
            live: IsListening && _listener.Announced?.Level is not null);

    internal BatteryReading Questions(SingleChannel.Ask ask)
    {
        if (ask(AskLevel, r => IsReply(r, AskLevel), AskTimeout) is not { } level)
            return BatteryReading.NoData(L.T("não respondeu; ligue o fone e atualize", "didn’t answer; turn the headset on and refresh"));
        if (IsOutOfReach(level))
            return BatteryReading.NoData(L.T("fone desligado ou longe do receptor; ligue e atualize", "headset off or far from the receiver; turn it on and refresh"));
        if (level[6] is 0 or > 100)
            return BatteryReading.NoData(L.T("o fone não informou a bateria", "the headset didn’t report its battery"));

        var answer = ask(AskCharging, r => IsReply(r, AskCharging), AskTimeout);
        bool? charging = answer is null || IsOutOfReach(answer) ? null : answer[5] switch { 0x01 => true, 0x00 => false, _ => null };
        lock (_gate) _lastCharging ??= charging; // the listener hears this reply too: a starting point, not news
        // The same rule as for the levels the headset sends by itself, otherwise the two would announce "charging" and "full" in turns.
        return charging == true && level[6] == 100
            ? BatteryReading.Percentage(100, chargeText: L.T("carga completa", "fully charged"), confirmedCharging: false)
            : BatteryReading.WithCharging(level[6], charging);
    }

    private static bool IsReply(byte[] r, byte[] question) =>
        r.Length >= 7 && r[0] == question[0] && (r[1] == question[1] && r[2] == question[2] || r[1] == 0xFF && r[2] == 0xAA);

    private static bool IsOutOfReach(byte[] r) => r[1] == 0xFF && r[2] == 0xAA || r[5] == 0xFF && r[6] == 0xAA;

    // --- what the headset reports by itself ---

    /// <summary>What a report announces, or null = something else.</summary>
    internal static Announcement? Announced(byte[] r)
    {
        if (r.Length < 7 || r[0] != 0xCC || r[1] != 0x12) return null;
        return (r[2], r[5]) switch
        {
            (0x08, 0x01) => new Announcement(Charging: true),
            (0x08, 0x00) => new Announcement(Charging: false),
            (0x09, >= 1 and <= 100) => new Announcement(Percent: r[5]),
            _ => null,
        };
    }

    /// <summary>
    /// The listener also hears the replies to "are you charging?", Ohm's own and those to Armoury Crate, and they look like the
    /// report for a moved cable. Only a state other than the last one heard is news, and only that one means the cable moved.
    /// </summary>
    private Announcement? Hear(byte[] report)
    {
        var heard = Announced(report);
        if (heard?.Charging is not { } charging) return heard;
        lock (_gate)
        {
            if (_lastCharging == charging) return null;
            if (_lastCharging is not null) _cableMovedUtc = DateTime.UtcNow;
            _lastCharging = charging;
        }
        return heard;
    }

    public event Action? ChargeChanged
    {
        add => _listener.Changed += value;
        remove => _listener.Changed -= value;
    }

    public void EnsureListening(IReadOnlyList<HidCollection> collections)
    {
        // After a pause the first state heard is only the starting point: nobody saw the cable move.
        if (!_listener.IsListening) lock (_gate) _lastCharging = null;
        _listener.Ensure(collections);
    }

    public void StopListening() => _listener.Stop();
    public bool IsListening => _listener.IsListening;
    public ushort VendorId => Vid;
    public DateTime? LastAnnouncementUtc { get { lock (_gate) return _cableMovedUtc; } }

    public DeviceAnnouncements? Latest(string deviceKey) =>
        string.Equals(deviceKey, DeviceKey, StringComparison.OrdinalIgnoreCase) ? _listener.Announced : null;
}
