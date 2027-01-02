using BatteryTray.Core;
using BatteryTray.Interop;
using BatteryTray.Providers;

namespace BatteryTray.Diag;

/// <summary>
/// Readings that Joule corrected between 0.2.4 and 0.2.7 and that Ohm took over in 0.3.1. Nobody here owns these devices.
/// The channels and replies are the ones Joule's users captured; each check fails with the code Ohm had before.
/// </summary>
internal static partial class SelfTest
{
    private const string NoChannel = "não achei o canal de bateria deste aparelho", NotOpened = "o canal de bateria não abriu";

    private static bool NoNumber(BatteryReading? r) => r is { Status: ReadingStatus.NoData, Percent: null, Level: null };

    private static void JouleFixTests()
    {
        HidRequest.NewReading(listenOnly: false, allowedDevices: []);
        HyperXFixTests();
        G535FixTests();
        SteelSeriesFixTests();
        M900Tests();
        DualShock4FixTests();
        AulaReceiverTests();
    }

    private static void HyperXFixTests()
    {
        static HidCollection Hx(ushort pid, int mi, ushort page, ushort usage) => new()
            { Path = $@"\\?\hid#vid_03f0&pid_{pid:x4}&mi_{mi:D2}&col03#x", Vid = 0x03F0, Pid = pid, UsagePage = page, Usage = usage, InputLen = 20, OutputLen = 20 };
        static string? Detail(params HidCollection[] all) => new HyperXProvider().Discover(all).Single().Reading.Detail;

        Check("HyperX Cloud II 018B: the channel on interface 3 is found", Detail(Hx(0x018B, 3, 0xFF90, 0x0303)) == NotOpened);
        Check("HyperX Cloud II 018B: its other channels are left alone", Detail(Hx(0x018B, 3, 0xFF00, 1), Hx(0x018B, 3, 0x000C, 1)) == NoChannel);
        Check("HyperX Cloud II 0696: still found on interface 0", HyperXProvider.IsChannel(Hx(0x0696, 0, 0xFF90, 0x0303)));
        Check("HyperX Cloud Alpha 2: still only on interface 2", HyperXProvider.IsChannel(Hx(0x08BE, 2, 0xFF13, 0xFF00)) && !HyperXProvider.IsChannel(Hx(0x08BE, 3, 0xFF13, 0xFF00)));
        Check("HyperX Cloud Alpha: only FF43/0202 on interface 3 is asked, not the first channel of interface 0",
            Detail(Hx(0x098D, 0, 0x000C, 1), Hx(0x098D, 3, 0xFF43, 0x0202)) == NotOpened && Detail(Hx(0x098D, 0, 0x000C, 1), Hx(0x098D, 3, 0x000C, 1)) == NoChannel);

        // Before each reply the receiver sends a cut one, one with a wrong second byte and two of its own reports.
        static (BatteryReading? Reading, FakeDevice Device) Alpha(byte connection, byte? charging, byte level)
        {
            var device = new FakeDevice(q =>
            {
                byte cmd = q[2];
                byte[][] noise = [B(0x21, 0xBB, cmd), B(0x21, 0x00, cmd, 0x01), B(0x21, 0xBB, 0x24, 0x01), B(0x21, 0xBB, 0x25, 0x02)];
                byte? value = cmd switch { 0x03 => connection, 0x0C => charging, _ => level };
                return value is { } v ? [.. noise, B(0x21, 0xBB, cmd, v)] : noise;
            });
            return (HyperXProvider.AlphaWireless((q, isReply) => device.Ask(q, isReply, TimeSpan.FromSeconds(1))), device);
        }

        var (on, onDevice) = Alpha(2, 1, 73);
        Check("HyperX Cloud Alpha: 73 % and charging, although the receiver sends other 21 reports in between; three questions, none repeated",
            on is { Percent: 73, ConfirmedCharging: true } && onDevice.WasAsked("21 BB 03", "21 BB 0C", "21 BB 0B"));
        Check("HyperX Cloud Alpha: in use, and no answer about charging is not \"not charging\"",
            Alpha(2, 0, 73).Reading is { Percent: 73, ChargingStateKnown: true, ConfirmedCharging: false } && Alpha(2, null, 73).Reading is { Percent: 73, ChargingStateKnown: false });
        Check("HyperX Cloud Alpha: only connection 2 is on; anything else gives no number and no further question",
            new byte[] { 0, 1, 3 }.All(c => Alpha(c, 0, 73) is (null, { Asked.Count: 1 })));
        Check("HyperX Cloud Alpha: 150 is not a level", NoNumber(Alpha(2, 0, 150).Reading));
    }

    private static void G535FixTests()
    {
        static HidCollection G535(ushort page, ushort usage, int output) => new()
            { Path = $@"\\?\hid#vid_046d&pid_0ac4#{page:x4}", Vid = 0x046D, Pid = 0x0AC4, UsagePage = page, Usage = usage, InputLen = 20, OutputLen = output };
        Check("Logitech G535: the question goes to FF43/0202", LogitechProvider.IsHeadsetChannel(G535(0xFF43, 0x0202, 20)));
        Check("Logitech G535: 000C/0001 and a channel without output are left alone",
            !LogitechProvider.IsHeadsetChannel(G535(0x000C, 0x0001, 20)) && !LogitechProvider.IsHeadsetChannel(G535(0xFF43, 0x0202, 0)));
    }

    private static void SteelSeriesFixTests()
    {
        Check("Arctis 7: 0 is a headset that is off, not 0 %", SteelSeriesProvider.Arctis7(B(0x06, 0x18, 0), 0x12AD) is null
            && SteelSeriesProvider.Arctis7(B(0x06, 0x18, 1), 0x12AD) is { Percent: 1 });
        Check("Aerox: no level is no data with a reason, on the cable too", new byte[] { 0x00, 0x80 }.All(level =>
            SteelSeriesProvider.Aerox(B(0xD2, level), 0x1838) is var r && NoNumber(r) && r!.Detail == "o mouse não informou o nível"));
        Check("Aerox: level 1 is a real 0 % and 21 is 100 %", SteelSeriesProvider.Aerox(B(0xD2, 1), 0x1838) is { Status: ReadingStatus.Ok, Percent: 0 }
            && SteelSeriesProvider.Aerox(B(0xD2, 21), 0x1838) is { Percent: 100 });
        var pro = new byte[16]; pro[6] = 9; pro[15] = 8;
        Check("SteelSeries: a value above the highest level is no data, not 100 %", NoNumber(SteelSeriesProvider.Aerox(B(0xD2, 22), 0x1838)) && NoNumber(SteelSeriesProvider.Rival(B(255, 0, 0), 0x1830))
            && NoNumber(SteelSeriesProvider.Arctis7Plus(B(0xB0, 0x03, 5, 0), 0x220E)) && NoNumber(SteelSeriesProvider.Nova7(B(0xB0, 0, 62, 3), 0x2202)) && NoNumber(SteelSeriesProvider.NovaPro(pro, 0x12E0)));
        Check("SteelSeries: the highest levels are still 100 %", SteelSeriesProvider.Arctis7Plus(B(0xB0, 0x03, 4, 0), 0x220E)?.Percent == 100 && SteelSeriesProvider.Nova7(B(0xB0, 0, 4, 3), 0x2202)?.Percent == 100);

        // The whole reply of the capture in Joule #74, while SteelSeries GG showed 14 %.
        static byte[] Omni(byte level, byte state) => B(0x01, 0xB0, 0, 0, 4, 2, level, 0, 0x0A, 1, 0, 0x0A, 5, 0, 8, state, 3);
        var spec = SteelSeriesProvider.SpecFor(0x2290)!;
        Check("Arctis Nova Pro Omni: 14 % in the published capture, not charging", SteelSeriesProvider.NovaProOmni(Omni(14, 8), 0x2290) is { Percent: 14, ChargingStateKnown: true, ConfirmedCharging: false });
        Check("Arctis Nova Pro Omni: on the cable, off, an unknown state and an impossible level", SteelSeriesProvider.NovaProOmni(Omni(14, 2), 0x2290) is { ConfirmedCharging: true }
            && SteelSeriesProvider.NovaProOmni(Omni(14, 1), 0x2290) is null && SteelSeriesProvider.NovaProOmni(Omni(14, 5), 0x2290) is { Percent: 14, ChargingStateKnown: false }
            && NoNumber(SteelSeriesProvider.NovaProOmni(Omni(101, 8), 0x2290)));
        Check("Arctis Nova Pro Omni: asks 01 B0 and takes only the reply that repeats it", spec.Request.SequenceEqual(B(0x01, 0xB0)) && spec.IsReply(Omni(14, 8))
            && !spec.IsReply(B(0x01, 0x20, 0, 0, 4, 2, 14)) && !spec.IsReply(B(0x01)));
        HidCollection omni = new() { Path = @"\\?\hid#vid_1038&pid_2290&mi_03#omni", Vid = 0x1038, Pid = 0x2290, UsagePage = 0xFFC0, Usage = 1, InputLen = 64, OutputLen = 64 };
        int sent = HidRequest.Sent;
        Check("Arctis Nova Pro Omni: without permission nothing is sent and Ohm asks for it",
            new SteelSeriesProvider().Discover([omni]).Single() is { Kind: DeviceKind.Headset, DisplayName: "SteelSeries Arctis Nova Pro Omni" } row && NoNumber(row.Reading)
            && HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(omni)) && HidRequest.Sent == sent);
    }

    private static void M900Tests()
    {
        Eq("M900 Pro 8K: 83 % in the published capture", 83, AttackSharkProvider.ParsePercent(Hex("03 30 40 01 53")));
        Null("M900 Pro 8K: above 100 is not a level", AttackSharkProvider.ParsePercent(B(0x03, 0x30, 0x40, 0x01, 101)));
        static HidCollection Receiver(ushort pid) => new() { Path = "r", Vid = 0x1D57, Pid = pid, UsagePage = 0x000A, InputLen = 5 };
        Check("M900 Pro 8K: its receiver is listened to, like the one of the R1, and has a name and an icon",
            AttackSharkProvider.IsBatteryChannel(Receiver(0xFA65)) && AttackSharkProvider.IsBatteryChannel(Receiver(0xFA60)) && !AttackSharkProvider.IsBatteryChannel(Receiver(0xFA61))
            && ProviderRegistry.CreateDefault().Resolve(0x1D57, 0xFA65)?.Name == "AttackShark" && Known.Kind(0x1D57, 0xFA65) == DeviceKind.Mouse && Known.Name(0x1D57, 0xFA65) == "M900 Pro 8K");
        Check("M900 Pro 8K: nobody checked it on the cable, so charging is not known; the R1 is as before",
            AttackSharkProvider.StateOf(Hex("03 30 40 01 53")) is null && AttackSharkProvider.StateOf(Hex("03 10 40 00 07")) == PlugState.Unplugged && AttackSharkProvider.StateOf(null) == PlugState.Unplugged);
    }

    private static void DualShock4FixTests()
    {
        static DualSenseProvider.PadStatus? Cable(int status) { var r = new byte[64]; r[0] = 0x01; r[30] = (byte)status; return DualShock4Provider.ParseStatus(r); }
        static DualSenseProvider.PadStatus? Radio(int status) { var r = new byte[547]; r[0] = 0x11; r[32] = (byte)status; return DualShock4Provider.ParseStatus(r); }
        Check("DualShock 4: full on the cable is level 11, and only that is \"full\"", Cable(0x1B) is { Percent: 100, State: DualSenseProvider.ChargeState.Full }
            && Cable(0x1A) is { Percent: 100, State: DualSenseProvider.ChargeState.Charging });
        Check("DualShock 4: charging levels are as before", Enumerable.Range(0, 10).All(level => Cable(0x10 | level) is { State: DualSenseProvider.ChargeState.Charging } s && s.Percent == level * 10 + 5));
        Check("DualShock 4: the other values on the cable, the two charging errors included, give no number", Enumerable.Range(12, 4).All(level => Cable(0x10 | level) is null));
        Check("DualShock 4: without the cable level 8 is full, in steps of an eighth",
            Enumerable.Range(0, 11).Select(level => Radio(level)?.Percent).SequenceEqual(new int?[] { 0, 12, 25, 37, 50, 62, 75, 87, 100, 100, 100 })
            && Enumerable.Range(0, 11).All(level => Radio(level)?.State == DualSenseProvider.ChargeState.Discharging));
        Check("DualShock 4: without the cable 11 to 15 is not a level", Enumerable.Range(11, 5).All(level => Radio(level) is null));
    }

    /// <summary>The F75 receiver has the vendor ID of the Compx mice. Both readers took it, so it got two rows and the mouse question.</summary>
    private static void AulaReceiverTests()
    {
        static HidCollection Receiver(ushort pid, int mi, ushort page, ushort usage, int length, Guid container) => new()
            { Path = $@"\\?\hid#vid_3554&pid_{pid:x4}&mi_{mi:D2}#{page:x4}", Vid = 0x3554, Pid = pid, UsagePage = page, Usage = usage, InputLen = length, OutputLen = length, ContainerId = container };
        static List<DeviceEntry> Rows(params HidCollection[] all) => // the same walk as a full reading
            ProviderRegistry.CreateDefault().StandaloneProviders.Where(p => p is AulaF75Provider or CompxProvider).SelectMany(p => p.Discover(all)).ToList();

        HidRequest.NewReading(listenOnly: false, allowedDevices: []);
        int sent = HidRequest.Sent;
        Guid keyboard = Guid.NewGuid(), mouse = Guid.NewGuid();
        HidCollection[] f75 = [Receiver(0xFA09, 0, 0x0001, 6, 9, keyboard), Receiver(0xFA09, 1, 0xFF02, 2, 20, keyboard)];
        HidCollection[] vxe = [Receiver(0xF58A, 0, 0x0001, 2, 9, mouse), Receiver(0xF58A, 1, 0xFF02, 2, 17, mouse)];

        var alone = Rows(f75);
        Report("AULA F75: its receiver is one row, the keyboard", alone is [{ Key: "aula:f75", ProviderName: "AULA F75", Kind: DeviceKind.Keyboard }], string.Join(" | ", alone.Select(r => $"{r.Key} {r.DisplayName}")));
        Check("AULA F75: still one row if the receiver also has a channel shaped like the one of the mice", Rows([.. f75, Receiver(0xFA09, 1, 0xFF02, 2, 17, keyboard)]) is [{ Key: "aula:f75" }]);
        var registry = ProviderRegistry.CreateDefault();
        Check("AULA F75: no other reader takes the receiver", registry.Resolve(0x3554, 0xFA09) is null
            && registry.StandaloneProviders.Where(p => p.Handles(0x3554, 0xFA09)).Select(p => p.Name).SequenceEqual(["AULA F75"]));

        static bool IsVxe(DeviceEntry r, HidCollection[] vxe) => r is { Key: "compx:3554:F58A", DisplayName: "VXE R1 PRO MAX", ProviderName: "Compx", Kind: DeviceKind.Mouse, HardwareId: "3554:F58A" }
            && NoNumber(r.Reading) && r.Reading.Detail == L.T("Precisa de permissão para ler a bateria", "Needs permission to read the battery")
            && HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(vxe[1]));
        Check("VXE R1 PRO MAX: same row, name, key and permission as before, alone and next to an F75",
            Rows(vxe) is [var only] && IsVxe(only, vxe) && Rows([.. f75, .. vxe]) is { Count: 2 } both && IsVxe(both.Single(r => r.Key != "aula:f75"), vxe));
        var reply = new byte[16]; reply[0] = 0x04; reply[4] = 4; reply[5] = 65; reply[15] = CompxProvider.Checksum(reply);
        Check("VXE R1 PRO MAX: same channel, same question, same answer", CompxProvider.BatteryChannels(vxe).Single() == vxe[1]
            && Convert.ToHexString(CompxProvider.BuildPayload(0x04)) == "04000000000000000000000000000049" && CompxProvider.IsBatteryFrame(reply)
            && CompxProvider.ParseBattery(reply) is { Percent: 65, ChargingStateKnown: true, ConfirmedCharging: false });
        Check("the other receivers of the same vendor stay with the mice",
            Enumerable.Range(0, 0x10000).Where(pid => !new CompxProvider().Handles(0x3554, (ushort)pid)).SequenceEqual([0xFA09]));
        Check("AULA F75 and VXE: nothing was sent without permission", HidRequest.Sent == sent);
    }
}
