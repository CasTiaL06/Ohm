using BatteryTray.Core;
using BatteryTray.Interop;
using BatteryTray.Providers;

namespace BatteryTray.Diag;

/// <summary>The devices added in 0.3.1. Nobody here owns one, so the rules are checked against published captures and imitated devices.</summary>
internal static partial class SelfTest
{
    private static void RunNewDeviceTests()
    {
        RogPeltaTests();
        RogOmniTests();
        GameSirTests();
        BeiyingTests();
        SwitchProTests();
        JouleFixTests();
        NewDeviceGateTests();
    }

    /// <summary>Hands over everything a device sends after a question; like the real transport, only a report the provider accepts gets through.</summary>
    private sealed class FakeDevice(Func<byte[], byte[][]> answer)
    {
        public List<byte[]> Asked { get; } = [];

        public byte[]? Ask(byte[] request, Func<byte[], bool> isReply, TimeSpan timeout)
        {
            Asked.Add(request);
            return timeout > TimeSpan.Zero ? answer(request).FirstOrDefault(isReply) : null;
        }

        public bool WasAsked(params string[] requests) => Asked.Select(r => Convert.ToHexString(r)).SequenceEqual(requests.Select(r => r.Replace(" ", "")));
    }

    private static byte[] Report(int length, params int[] start)
    {
        var report = new byte[length];
        B(start).CopyTo(report, 0);
        return report;
    }

    private static void RogPeltaTests()
    {
        static byte[] Level(int level) => Report(64, 0xCC, 0x12, 0x07, 0, 0, 5, level, 20, 1);
        static byte[] Charge(int state) => Report(64, 0xCC, 0x12, 0x08, 0, 0, state);
        static byte[] Refused() => Report(64, 0xCC, 0xFF, 0xAA);
        static (BatteryReading Reading, FakeDevice Device) Read(byte[]? level, byte[]? charge)
        {
            // Another report comes first each time, as when Armoury Crate talks to the headset too.
            var other = Report(64, 0xCC, 0x12, 0x13, 0, 0, 1, 99);
            var device = new FakeDevice(q => (q[2] == 0x07 ? level : charge) is { } r ? [other, r] : [other]);
            return (new RogPeltaProvider().Questions(device.Ask), device);
        }

        var (idle, idleDevice) = Read(Level(64), Charge(0));
        Check("ROG Pelta: 64 %, not charging, with exactly the two known questions", idle is { Percent: 64, ChargingStateKnown: true, ConfirmedCharging: false, ChargeText: null }
            && idleDevice.WasAsked("CC 12 07", "CC 12 08"));
        Check("ROG Pelta: charging", Read(Level(64), Charge(1)).Reading is { Percent: 64, ConfirmedCharging: true, IsCharging: true });
        Check("ROG Pelta: 100 % on the cable is full, not \"charging\" again after every reading",
            Read(Level(100), Charge(1)).Reading is { Percent: 100, ConfirmedCharging: false, ChargingStateKnown: true, ChargeText: "carga completa" });
        Check("ROG Pelta: without a usable answer about charging the level stays and the state is unknown",
            new[] { null, Charge(2), Refused(), Report(64, 0xCC, 0x12, 0x08, 0, 0, 0xFF, 0xAA) }.All(charge =>
                Read(Level(35), charge).Reading is { Percent: 35, ChargingStateKnown: false, ConfirmedCharging: false }));
        Check("ROG Pelta: headset off (both error forms) or silent gives no number and no second question",
            new[] { null, Refused(), Report(64, 0xCC, 0x12, 0x07, 0, 0, 0xFF, 0xAA) }.All(level =>
                Read(level, Charge(0)) is ({ Status: ReadingStatus.NoData, Percent: null }, { Asked.Count: 1 })));
        Check("ROG Pelta: 0, 101 and a cut reply are not a level",
            new[] { Level(0), Level(101), Level(50)[..6] }.All(level => Read(level, Charge(0)).Reading is { Status: ReadingStatus.NoData, Percent: null }));

        Check("ROG Pelta: its own reports are the cable (08) and the level (09); nothing else is understood",
            RogPeltaProvider.Announced(Charge(1)) == new Announcement(Charging: true) && RogPeltaProvider.Announced(Charge(0)) == new Announcement(Charging: false)
            && RogPeltaProvider.Announced(Report(64, 0xCC, 0x12, 0x09, 0, 0, 77)) == new Announcement(Percent: 77)
            && new[] { Charge(2), Level(64), Refused(), Charge(1)[..6], Report(64, 0xCC, 0x12, 0x09, 0, 0, 0), Report(64, 0xCC, 0x12, 0x09, 0, 0, 101),
                Report(64, 0xCD, 0x12, 0x08, 0, 0, 1), Report(64, 0xCC, 0x12, 0x08, 0, 0, 0xFF, 0xAA), [] }.All(r => RogPeltaProvider.Announced(r) is null));

        ChargeFakeSource? source = null;
        var pelta = new RogPeltaProvider((_, feed) => source = new ChargeFakeSource(feed), _ => false);
        var channel = new HidCollection { Path = "pelta", Vid = 0x0B05, Pid = 0x1B84, UsagePage = 0xFF00, Usage = 1, InputLen = 64, OutputLen = 64 };
        using var service = new ReadingService(ProviderRegistry.ForTest(pelta), new ReadingCache { Persist = false }, new Settings());
        int raised = 0, sent = HidRequest.Sent;
        pelta.ChargeChanged += () => raised++;
        pelta.EnsureListening([channel]);
        for (int i = 0; i < 4; i++) source!.Feed(Charge(0));
        Check("ROG Pelta: the replies to our own questions, heard by the listener too, are not a moved cable and cause no repaint each time",
            pelta.IsListening && raised == 1 && pelta.LastAnnouncementUtc is null && !service.IsCableSideEffect("0B05:1B84"));

        var state = new RefreshResult { Devices = [new DeviceEntry { Key = "asus:rog-pelta", DisplayName = "ROG Pelta", HardwareId = "0B05:1B84", IsConnected = true,
            Kind = DeviceKind.Headset, Reading = BatteryReading.Percentage(76, observedUtc: DateTime.UtcNow.AddMinutes(-1), confirmedCharging: false) }] };
        source!.Feed(Charge(1));
        state = service.RefreshLive(state, passive: true, bluetooth: false)!;
        bool plugged = state.Devices[0].Reading is { Percent: 76, ConfirmedCharging: true } && service.IsCableSideEffect("0B05:1B84") && !service.IsCableSideEffect("1038:2232");
        source.Feed(Report(64, 0xCC, 0x12, 0x09, 0, 0, 77));
        state = service.RefreshLive(state, passive: true, bluetooth: false)!;
        bool higher = state.Devices[0] is { IsLive: true, Reading: { Percent: 77, ConfirmedCharging: true } };
        source.Feed(Charge(0));
        state = service.RefreshLive(state, passive: true, bluetooth: false)!;
        Check("ROG Pelta: cable in, one percent more and cable out reach the row without a question",
            plugged && higher && state.Devices[0].Reading is { Percent: 77, ConfirmedCharging: false, ChargeText: null } && HidRequest.Sent == sent
            && pelta.Latest("steelseries:2232") is null);

        var moved = pelta.LastAnnouncementUtc;
        source.DeviceLost = true;
        var lost = source;
        pelta.EnsureListening([channel]);
        source.Feed(Charge(1));
        Check("ROG Pelta: after the receiver was away, the first state heard is a starting point and not a moved cable",
            !ReferenceEquals(lost, source) && moved is not null && pelta.LastAnnouncementUtc == moved && pelta.Latest("asus:rog-pelta")?.Charge is { Charging: true });

        var started = new RogPeltaProvider((_, feed) => source = new ChargeFakeSource(feed), _ => false);
        started.EnsureListening([channel]);
        var full = started.Questions(new FakeDevice(q => [q[2] == 0x07 ? Level(100) : Charge(1)]).Ask);
        source.Feed(Charge(1));
        bool quiet = full.ChargeText == "carga completa" && started.Latest("asus:rog-pelta") is null && started.LastAnnouncementUtc is null;
        source.Feed(Charge(0));
        Check("ROG Pelta: started with a full headset on the cable, our own reply does not turn \"full\" into \"charging\"; unplugging is still news",
            quiet && started.Latest("asus:rog-pelta")?.Charge is { Charging: false } && started.LastAnnouncementUtc is not null);
    }

    private static void RogOmniTests()
    {
        static byte[] Reply(int level, int charging = 0) => Report(64, 0x03, 0x12, 0x07, 0, 0, level, 3, 0, 0, 0, charging);
        static (BatteryReading Reading, FakeDevice Device) Read(params byte[][] reports)
        {
            var device = new FakeDevice(_ => reports);
            return (RogOmniProvider.Question(device.Ask), device);
        }

        var (first, device) = Read(Report(64, 0x03, 0x12, 0x00, 0, 0, 88), Reply(62));
        Check("ROG Omni: 62 % as in the capture, one known question, another reply before it is skipped",
            first is { Percent: 62, ChargingStateKnown: true, ConfirmedCharging: false } && device.WasAsked("03 12 07"));
        Check("ROG Omni: 73 % and charging", Read(Reply(73, 1)).Reading is { Percent: 73, ConfirmedCharging: true });
        Check("ROG Omni: a sleeping mouse (level 0, FF AA or silence), a value above 100 and a cut reply give no number",
            new[] { new[] { Reply(0) }, [Report(64, 0x03, 0xFF, 0xAA)], [], [Reply(101)], [Reply(62)[..10]] }
                .All(reports => Read(reports) is ({ Status: ReadingStatus.NoData, Percent: null }, { Asked.Count: 1 })));
    }

    private static void GameSirTests()
    {
        static byte[] State(int level, bool leadingZero = false)
        {
            var r = new byte[leadingZero ? 65 : 64];
            int start = leadingZero ? 1 : 0;
            r[start] = 0x12;
            r[start + 36] = (byte)level;
            return r;
        }

        var ids = new FakeDevice(_ => [State(58)]);
        var noIds = new FakeDevice(_ => [State(48, leadingZero: true)]);
        Check("GameSir Cyclone 2: 58 % and 48 % as in the captures, with and without report ids; charging is unknown",
            GameSirProvider.Question(ids.Ask, 64) is { Percent: 58, ChargingStateKnown: false, ChargeText: null } && ids.WasAsked("0F F2")
            && GameSirProvider.Question(noIds.Ask, 65) is { Percent: 48 } && noIds.WasAsked("00 0F F2"));
        Check("GameSir Cyclone 2: the lone 0 seen in the middle of the stream is skipped",
            GameSirProvider.Question(new FakeDevice(_ => [State(0), State(58)]).Ask, 64) is { Percent: 58 });
        var otherId = State(58); otherId[0] = 0x10;
        Check("GameSir Cyclone 2: other reports, values out of range, a cut report and silence give no number",
            new[] { new[] { State(0) }, [State(101)], [otherId], [State(58)[..36]], [[]], [] }
                .All(reports => GameSirProvider.Question(new FakeDevice(_ => reports).Ask, 64) is { Status: ReadingStatus.NoData, Percent: null }));
    }

    /// <summary>
    /// A keyboard on the 8K receiver that follows the published rules by itself: it adds up its own sums, confirms every frame,
    /// checks ours and sends its next frame only after the last one was confirmed.
    /// </summary>
    private sealed class FakeKeyboard(params byte[][] messages)
    {
        private readonly Queue<byte[]> _toSend = new();
        private readonly byte[] _question = new byte[56];
        private byte[]? _unconfirmed;
        private int _count = 3; // its own count, unrelated to ours

        public List<byte[]> Written { get; } = [];
        public List<string> Mistakes { get; } = [];
        public bool Asleep { get; init; }
        /// <summary>Says nothing more after this many frames of its own.</summary>
        public int FramesBeforeSilence { get; init; } = int.MaxValue;
        public bool Damaged { get; init; }
        public bool EverythingConfirmed => _toSend.Count == 0 && _unconfirmed is null;
        private int _sent;

        public byte[]? Ask(byte[] request, Func<byte[], bool> isReply, TimeSpan timeout)
        {
            Written.Add(request);
            var reports = Asleep ? [] : Hear(request);
            return timeout > TimeSpan.Zero ? reports.FirstOrDefault(isReply) : null;
        }

        private List<byte[]> Hear(byte[] f)
        {
            if (f.Length != 20 || f[0] != 0x09 || f[1] != 0x66 || (f[3] & 0x7F) is < 1 or > 5) { Mistakes.Add("not a frame"); return []; }
            int length = f[4] & 0x7F, part = f[3] & 0x7F;
            if (f[5 + length] != Add(f, 1, 5 + length)) Mistakes.Add($"sum of frame {Written.Count}");
            switch (length)
            {
                case 14:
                    Array.Copy(f, 5, _question, (part - 1) * 14, 14);
                    return [Receipt(f)];
                case 8:
                    if (f[12] != (byte)(0xFF - Add(_question, 0, 56))) Mistakes.Add("sum of the question");
                    if (_question[0] != 0x09 || _question[1] != 0x87 || _question[4] != 0x01 || _question.Sum(b => b) != 0x91) Mistakes.Add("the question");
                    foreach (var message in messages) QueueMessage(message);
                    return [Receipt(f), .. Next()];
                default:
                    if (_unconfirmed is null || !f.SequenceEqual(Receipt(_unconfirmed))) Mistakes.Add($"receipt {Written.Count}");
                    _unconfirmed = null;
                    return [.. Next()];
            }
        }

        private void QueueMessage(byte[] start)
        {
            var message = new byte[56];
            start.CopyTo(message, 0);
            for (int part = 1; part <= 4; part++) _toSend.Enqueue(Frame(part, message[((part - 1) * 14)..(part * 14)]));
            _toSend.Enqueue(Frame(5, new byte[7]));
        }

        private IEnumerable<byte[]> Next()
        {
            if (_toSend.Count == 0 || _sent == FramesBeforeSilence) yield break;
            _sent++;
            _unconfirmed = _toSend.Dequeue();
            yield return _unconfirmed;
        }

        private byte[] Frame(int part, byte[] data)
        {
            var f = new byte[20];
            f[0] = 0x09; f[1] = 0x66; f[2] = 0x05; f[3] = (byte)part; f[4] = (byte)data.Length;
            if (_count / 4 % 2 == 1) f[2] += 0x80;
            if (_count / 2 % 2 == 1) f[3] += 0x80;
            if (_count % 2 == 1) f[4] += 0x80;
            _count = (_count + 1) % 8;
            data.CopyTo(f, 5);
            f[5 + data.Length] = (byte)(Add(f, 1, 5 + data.Length) + (Damaged ? 1 : 0));
            return f;
        }

        private static byte[] Receipt(byte[] f)
        {
            byte[] r = [f[0], f[1], f[2], f[3], (byte)(f[4] >= 0x80 ? 0x80 : 0), .. new byte[15]];
            r[5] = Add(r, 1, 5);
            return r;
        }

        private static byte Add(byte[] bytes, int from, int to) => (byte)(bytes[from..to].Sum(b => b) % 256);
    }

    private static void BeiyingTests()
    {
        byte[] at96 = Hex("87 00 00 01 00 02 60 00"), at41Charging = Hex("87 00 00 01 00 02 29 10"), noLevel = Hex("87 00 00 01 00 01 00 00"), ownReport = Hex("FE 05 28 10");
        string zeros = string.Concat(Enumerable.Repeat("00", 14));

        var awake = new FakeKeyboard(at96);
        var reading = BeiyingReceiverProvider.Exchange(awake.Ask);
        Check("8K receiver: 96 % on battery, as GS HUB showed it", reading is { Percent: 96, ChargingStateKnown: true, ConfirmedCharging: false });
        Check("8K receiver: the question is byte for byte the published one, worked out by hand",
            awake.Written.Take(5).Select(f => Convert.ToHexString(f)).SequenceEqual([
                "096605018E" + "0987000001000000000000000000" + "8B", "096605820E" + zeros + "FB", "096605838E" + zeros + "7C", "096685040E" + zeros + "FD",
                "0966850588" + "00000000000000" + "6EE6" + "000000000000"]));
        Check("8K receiver: ten writes, every frame of the keyboard confirmed, no wrong sum or count",
            awake.Written.Count == 10 && awake.EverythingConfirmed && awake.Mistakes.Count == 0);

        Check("8K receiver: the charging flag", BeiyingReceiverProvider.Exchange(new FakeKeyboard(at41Charging).Ask) is { Percent: 41, ConfirmedCharging: true });
        var between = new FakeKeyboard(ownReport, at96);
        Check("8K receiver: a report of the keyboard's own in between is confirmed too, and the answer to our question wins",
            BeiyingReceiverProvider.Exchange(between.Ask) is { Percent: 96, ConfirmedCharging: false } && between.Written.Count == 15 && between.EverythingConfirmed && between.Mistakes.Count == 0);
        Check("8K receiver: when only the keyboard's own report comes, its level is used",
            BeiyingReceiverProvider.Exchange(new FakeKeyboard(ownReport).Ask) is { Percent: 40, ConfirmedCharging: true });

        var asleep = new FakeKeyboard(at96) { Asleep = true };
        Check("8K receiver: a sleeping keyboard gets a single frame and shows no number",
            BeiyingReceiverProvider.Exchange(asleep.Ask) is { Status: ReadingStatus.NoData, Percent: null } && asleep.Written.Count == 1);
        Check("8K receiver: an answer that breaks off after its first part keeps the level",
            BeiyingReceiverProvider.Exchange(new FakeKeyboard(at96) { FramesBeforeSilence = 1 }.Ask) is { Percent: 96 });
        var damaged = new FakeKeyboard(at96) { Damaged = true };
        Check("8K receiver: a damaged answer is neither shown nor confirmed",
            BeiyingReceiverProvider.Exchange(damaged.Ask) is { Status: ReadingStatus.NoData, Percent: null } && damaged.Written.Count == 5);
        var starting = new FakeKeyboard(noLevel);
        Check("8K receiver: \"no level yet\", 0 and 101 are not a level, and the exchange still ends properly",
            BeiyingReceiverProvider.Exchange(starting.Ask) is { Status: ReadingStatus.NoData, Detail: "o teclado respondeu sem o nível da bateria" } && starting.EverythingConfirmed
            && new[] { "87 00 00 01 00 02 00 00", "87 00 00 01 00 02 65 00", "FE 05 00 00", "FE 05 65 00" }.All(m =>
                BeiyingReceiverProvider.Exchange(new FakeKeyboard(Hex(m)).Ask) is { Status: ReadingStatus.NoData, Percent: null }));
        var endless = new FakeKeyboard(Enumerable.Repeat(ownReport, 50).ToArray());
        BeiyingReceiverProvider.Exchange(endless.Ask);
        Check("8K receiver: a keyboard that never stops talking cannot use up the questions of the other devices",
            endless.Written.Count == BeiyingReceiverProvider.MaxWrites && BeiyingReceiverProvider.MaxWrites * 2 < HidRequest.MaxAsks);
    }

    private static void SwitchProTests()
    {
        static byte[] Full(int battery, byte id = 0x30) => Report(49, id, 0x5A, battery);
        static string? Text(byte[] r) => SwitchProProvider.Parse(r) is { } p ? $"{p.Level} {p.Power}" : null;
        Check("Switch Pro: the five steps and their charging states, as Linux and SDL read them",
            new (int Byte, string? Text)[]
            {
                (0x00, "EMPTY Unplugged"), (0x20, "LOW Unplugged"), (0x40, "MEDIUM Unplugged"), (0x60, "MEDIUM Unplugged"), (0x80, "FULL Unplugged"),
                (0x31, "LOW Charging"), (0x51, "MEDIUM Charging"), (0x91, "FULL Charging"), (0x81, "FULL Full"), (0x41, "MEDIUM Unplugged"),
                (0xA0, null), (0xE0, null),
            }.All(c => Text(Full(c.Byte)) == c.Text));
        Check("Switch Pro: only the two full reports count, never the simple one without a battery or a cut one",
            Text(Full(0x40, 0x21)) == "MEDIUM Unplugged" && Text(Full(0x40, 0x3F)) is null && Text(Full(0x40, 0x81)) is null && Text(Full(0x40)[..12]) is null && Text([]) is null);

        var bluetooth = new HidCollection { Path = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009", Vid = 0x057E, Pid = 0x2009, UsagePage = 1, Usage = 5, InputLen = 362 };
        var cable = new HidCollection { Path = @"\\?\hid#vid_057e&pid_2009#7&1", Vid = 0x057E, Pid = 0x2009, UsagePage = 1, Usage = 4, InputLen = 64 };
        static BatteryReading Read(byte[]? report, params HidCollection[] pads) =>
            SwitchProProvider.Read(pads, (_, isValid, _) => report is not null && isValid(report) ? report : null);
        Check("Switch Pro: the level comes as a step, never as a percentage, with the connection it came through",
            Read(Full(0x40), bluetooth) is { Status: ReadingStatus.Ok, Level: "MEDIUM", Percent: null, Origin: "Bluetooth", ChargingStateKnown: true, IsCharging: false }
            && Read(Full(0x31), cable) is { Level: "LOW", Percent: null, Origin: "Cabo", ConfirmedCharging: true, IsCharging: true }
            && Read(Full(0x81), cable) is { Level: "FULL", ChargeText: "carga completa", IsCharging: false });
        Check("Switch Pro: in the simple mode there is no value but a reason; without a controller it is disconnected",
            Read(Full(0x40, 0x3F), bluetooth) is { Status: ReadingStatus.NoData, Level: null, Origin: "Bluetooth", Detail: { } why } && why.Contains("Steam")
            && Read(null, cable) is { Status: ReadingStatus.NoData, Origin: "Cabo" } && Read(null).Status == ReadingStatus.Disconnected);
        Check("Switch Pro: of two controllers the one that answers is shown, with a note",
            SwitchProProvider.Read([cable, bluetooth], (pad, _, _) => pad == bluetooth ? Full(0x60) : null) is { Level: "MEDIUM", Origin: "Bluetooth", Detail: "2 controles; mostrando o primeiro" });
        Check("Switch Pro: the row is found as a joystick or a gamepad, never as a mouse or keyboard",
            SwitchProProvider.IsPad(cable) && SwitchProProvider.IsPad(bluetooth)
            && new ushort[] { 2, 6 }.All(usage => !SwitchProProvider.IsPad(new HidCollection { Path = "x", UsagePage = 1, Usage = usage })));

        var now = DateTime.UtcNow;
        DeviceEntry Entry(int battery) => new() { Key = "nintendo:switch-pro", DisplayName = "Switch Pro Controller", IsConnected = true, Kind = DeviceKind.Gamepad, Reading = Read(Full(battery), bluetooth) };
        DeviceRowView Row(int battery) => PanelView.Row(Entry(battery), 20, now);
        Check("a stepped level that is low warns, but not while the device charges",
            Row(0x20) is { IsLow: true, IsCharging: false, BandCount: 1 } && BatteryAlertPolicy.CanWarnLow(Entry(0x20), now)
            && Row(0x31) is { IsLow: false, IsCharging: true, ChargeText: "carregando", BandCount: 1 } && !BatteryAlertPolicy.CanWarnLow(Entry(0x31), now)
            && Row(0x40) is { IsLow: false, BandCount: 2, ChargeText: null } && Row(0x81) is { BandCount: 3, IsCharging: false, ChargeText: "carga completa" });
        Check("an Xbox controller, which never says whether it charges, is shown as before",
            PanelView.Row(new DeviceEntry { Key = "x", DisplayName = "Xbox", IsConnected = true, Reading = BatteryReading.Coarse("LOW") }, 20, now) is { IsLow: true, IsCharging: false, ChargeText: null }
            && !BatteryReading.Coarse("LOW").ChargingStateKnown);
    }

    private static void NewDeviceGateTests()
    {
        HidCollection Channel(ushort vid, ushort pid, ushort page, ushort usage, int length, string path = "new-device") =>
            new() { Path = path, Vid = vid, Pid = pid, UsagePage = page, Usage = usage, InputLen = length, OutputLen = length };
        (IStandaloneProvider Provider, HidCollection Channel, DeviceKind Kind)[] asking =
        [
            (new RogPeltaProvider(), Channel(0x0B05, 0x1B84, 0xFF00, 1, 64), DeviceKind.Headset),
            (new RogOmniProvider(), Channel(0x0B05, 0x1ACE, 0xFF01, 1, 64), DeviceKind.Mouse),
            (new GameSirProvider(), Channel(0x3537, 0x100B, 0xFF00, 1, 64), DeviceKind.Gamepad),
            (new BeiyingReceiverProvider(), Channel(0x372E, 0x106C, 0xFF60, 0x61, 20), DeviceKind.Keyboard),
        ];
        int sent = HidRequest.Sent;
        foreach (var (provider, channel, kind) in asking)
        {
            string name = provider.Name, consent = HidRequest.ConsentKey(channel);
            DeviceEntry Only(params HidCollection[] collections) => provider.Discover(collections).Single();
            bool Silent(DeviceEntry row, string reason) => row.Reading is { Status: ReadingStatus.NoData, Percent: null, Level: null } && row.Reading.Detail == reason && HidRequest.Sent == sent;

            HidRequest.NewReading(listenOnly: false, allowedDevices: []);
            Check($"{name}: its receiver alone makes the row, nothing else does", !provider.Discover([]).Any() && !provider.Discover([Channel(0x1234, 0x5678, 0xFF00, 1, 64)]).Any()
                && provider.Handles(channel.Vid, channel.Pid) && !provider.Handles(channel.Vid, (ushort)(channel.Pid + 1)));
            var asksFirst = Only(channel);
            Check($"{name}: without permission nothing is sent and Ohm asks for it", Silent(asksFirst, "Precisa de permissão para ler a bateria") && HidRequest.WaitingConsent.ContainsKey(consent)
                && asksFirst is { IsConnected: true, IsLive: false } && asksFirst.Origin == (provider is GameSirProvider ? "USB" : "Dongle")
                && asksFirst.Kind == kind && asksFirst.ProviderName == name && asksFirst.HardwareId == channel.HardwareId);
            var wrong = Only(Channel(channel.Vid, channel.Pid, 0x0001, 0x06, channel.InputLen, "new-device-keys"));
            Check($"{name}: the keyboard, mouse and other channels of the same receiver are left alone", Silent(wrong, "não achei o canal de bateria deste aparelho")
                && !HidRequest.WaitingConsent.Keys.Any(k => k == HidRequest.ConsentKey(Channel(channel.Vid, channel.Pid, 1, 6, 64, "new-device-keys"))));
            HidRequest.NewReading(listenOnly: true, allowedDevices: [consent]);
            Check($"{name}: \"listen only\" sends nothing", Silent(Only(channel), "A consulta ativa está desligada neste modo."));
            HidRequest.NewReading(listenOnly: false, allowedDevices: [consent]);
            Check($"{name}: with permission, a channel that does not open is a reason and not a number", Silent(Only(channel), "o canal de bateria não abriu"));
        }
        HidRequest.NewReading(listenOnly: false, allowedDevices: []);

        var pad = Channel(0x3537, 0x100B, 0x0001, 5, 64, "gamesir-pad");
        var vendor = Channel(0x3537, 0x100B, 0xFF00, 1, 64, "gamesir-vendor");
        new GameSirProvider().Discover([pad, vendor]).Single();
        Check("GameSir: with two possible channels the maker's own is used", HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(vendor)) && !HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(pad)));

        var registry = ProviderRegistry.CreateDefault();
        Check("new devices: each id belongs to exactly one provider", asking.All(a => registry.StandaloneProviders.Count(p => p.Handles(a.Channel.Vid, a.Channel.Pid)) == 1
                && registry.Resolve(a.Channel.Vid, a.Channel.Pid) is null)
            && registry.Resolve(0x057E, 0x2009)?.Name == "Switch Pro" && !registry.StandaloneProviders.Any(p => p.Handles(0x057E, 0x2009))
            && registry.StandaloneProviders.Select(p => p.Name).Concat(registry.HidProviders.Select(p => p.Name)).GroupBy(n => n).All(g => g.Count() == 1));
        Check("Switch Pro: name and icon are known before the first reading", Known.Kind(0x057E, 0x2009) == DeviceKind.Gamepad && Known.Name(0x057E, 0x2009) == "Switch Pro Controller");
        var news = Changes.All.Where(c => c is { Version: "0.3.1", Group: ChangeGroup.Devices }).ToList();
        Check("new devices: the update screen thanks everyone, says that they are untested, and does so in Turkish and Spanish too",
            news.Count == 7 && news.All(c => c.TextEn.EndsWith("not yet tested in Ohm") && (c.CreditEn.StartsWith("Thanks, @") || c.TitleEn == "M900 Pro 8K")) // nobody is named for the M900 in Joule
            && news.SelectMany(c => new[] { c.TextEn, c.CreditEn }).Where(text => text.Length > 0).All(text => Turkish.Of(text) != text && Spanish.Of(text) != text));
        var corrected = Changes.All.Where(c => c is { Version: "0.3.1", Group: ChangeGroup.Fixes }).ToList();
        Check("corrected readings: the update screen says that they are untested, in Turkish and Spanish too",
            corrected.Count == 7 && corrected.All(c => c.TextEn.EndsWith("ot yet tested in Ohm") && Turkish.Of(c.TextEn) != c.TextEn && Spanish.Of(c.TextEn) != c.TextEn));
    }
}
