using BatteryTray.Core;
using BatteryTray.Interop;
using BatteryTray.Providers;

namespace BatteryTray.Diag;

/// <summary>
/// Testes das partes puras: parsing dos relatorios e traducao do XInput.
/// Existem porque essas sao exatamente as regras que impedem o app de mostrar
/// um valor errado, e nao dependem de o hardware estar plugado.
/// </summary>
internal static partial class SelfTest
{
    private static int _passed;
    private static int _failed;

    /// <summary>Os aparelhos de mentira da porta tem VID 0000: com licenca, para os testes do teto nao esbarrarem na camada de seguranca.</summary>

    public static int Run()
    {
        Console.WriteLine("=== self-test ===");
        Log.Silent = true; // aparelhos de mentira abaixo nao vao para o joule.log de verdade
        RunAtkTests();
        RunNewDeviceTests();

        // --- Cor da alca do widget: valor editado a mao no settings.json ---
        Check("alca: opcoes conhecidas e #RRGGBB passam", Settings.HandleColor("neutral") == "neutral" && Settings.HandleColor("#2dd4bf") == "#2dd4bf");
        Check("alca: lixo volta para a cor do app", Settings.HandleColor("#12345G") == "joule" && Settings.HandleColor("vidro") == "joule" && Settings.HandleColor(null) == "joule");

        // --- Attack Shark: 03 10 40 <flag> <n>, bateria = n * 10 ---
        Eq("shark 70%", 70, AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x40, 0x00, 0x07)));
        Eq("shark 100%", 100, AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x40, 0x01, 0x0A)));
        Eq("shark 0%", 0, AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x40, 0x00, 0x00)));
        Null("shark n>10 rejeitado", AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x40, 0x00, 0x0B)));
        Null("shark byte0 errado", AttackSharkProvider.ParsePercent(B(0x02, 0x10, 0x40, 0x00, 0x05)));
        Null("shark byte1 errado", AttackSharkProvider.ParsePercent(B(0x03, 0x11, 0x40, 0x00, 0x05)));
        Null("shark byte2 errado", AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x41, 0x00, 0x05)));
        Null("shark curto demais", AttackSharkProvider.ParsePercent(B(0x03, 0x10, 0x40)));
        Null("shark relatorio de mouse", AttackSharkProvider.ParsePercent(B(0x01, 0x00, 0xFF, 0x00, 0x02)));
        Eq("shark X11 em %", 64, AttackSharkProvider.ParsePercent(B(0x03, 0x55, 0x40, 0x01, 64)));
        Null("shark X11 sem flag 01 nao vale", AttackSharkProvider.ParsePercent(B(0x03, 0x55, 0x40, 0x00, 64)));
        Eq("shark X6 em dezenas", 80, AttackSharkProvider.ParsePercent(B(0x03, 0x85, 0x40, 0x01, 8)));
        Eq("shark V6 cheio (captura real)", 100, AttackSharkProvider.ParsePercent(B(0x03, 0x24, 0x41, 0x01, 0x64)));
        Eq("shark V6 evento 40 em %", 64, AttackSharkProvider.ParsePercent(B(0x03, 0x24, 0x40, 0x01, 64)));
        Null("shark V6 evento 41 so vale com 100", AttackSharkProvider.ParsePercent(B(0x03, 0x24, 0x41, 0x01, 80)));
        Null("shark evento 41 so vale no V6", AttackSharkProvider.ParsePercent(B(0x03, 0x55, 0x41, 0x01, 100)));
        Null("shark X3 sem escala conhecida", AttackSharkProvider.ParsePercent(B(0x03, 0x4D, 0x40, 0x01, 8)));

        // --- AJAZZ, Rapoo VT9, Lamzu ---
        var ajz = new byte[63]; ajz[0] = 0x30; ajz[7] = 58; ajz[8] = 1;
        Eq("ajazz percentual em [7]", 58, ChineseBrandsProvider.ParseAjazz(ajz).Percent);
        Check("ajazz carregando em [8]", ChineseBrandsProvider.ParseAjazz(ajz).ChargeText == "carregando");
        ajz[7] = 0xFF;
        Check("ajazz valor fora da faixa vira sem dado, nao 100%", ChineseBrandsProvider.ParseAjazz(ajz) is { Status: ReadingStatus.NoData, Percent: null });
        var rp = new byte[12]; rp[0] = 0x2A; rp[9] = 81;
        Eq("rapoo vt9 % depois do id", 81, ChineseBrandsProvider.ParseRapoo(rp)?.Percent);
        var lz = ChineseBrandsProvider.LamzuRequest(0x02);
        Check("lamzu pergunta 00 00 02 02 00 83", lz.Length == 64 && lz[2] == 0x02 && lz[3] == 0x02 && lz[5] == 0x83);
        var lzr = new byte[64]; lzr[0] = 0xA1; lzr[5] = 0x83; lzr[6] = 1; lzr[7] = 45;
        Eq("lamzu percentual em [7]", 45, ChineseBrandsProvider.ParseLamzu(lzr)?.Percent);
        lzr[0] = 0xA0;
        Check("lamzu pendente nao vale", ChineseBrandsProvider.ParseLamzu(lzr) is null);
        Check("chinesas handles", new ChineseBrandsProvider().Handles(0xA8A5, 0x2157) && new ChineseBrandsProvider().Handles(0x373E, 0x0047) && new ChineseBrandsProvider().Handles(0x24AE, 0x1205) && !new ChineseBrandsProvider().Handles(0x24AE, 0x1871));
        var lzShift = new byte[64]; Array.Copy(new byte[] { 0xA1, 0, 0, 0, 0, 0x83, 0, 61 }, 0, lzShift, 1, 8);
        Eq("wlmouse quadro deslocado um byte", 61, ChineseBrandsProvider.ParseLamzu(lzShift)?.Percent);

        // --- lote 3: GearHub, Incott, Bytech, K-Snake, G-Wolves xvi, Realtek 8K ---
        var gh = ChineseBrandsProvider.ParseGearHub(B(0x01, 0x00, 0x2D, 0x01, 0x00, 0x01)); // captura do OpenMouse
        Check("gearhub mouse 45%, teclado desligado", gh.Mouse?.Percent == 45 && gh.Keyboard is null);
        var gh2 = ChineseBrandsProvider.ParseGearHub(B(0x01, 0x50, 0x2D, 0x00, 0x00, 0x01));
        Check("gearhub teclado ligado tambem vira linha", gh2.Keyboard?.Percent == 80);
        var gh3 = ChineseBrandsProvider.ParseGearHub(B(0x00, 0x00, 0x37, 0x01, 0x00, 0x01));
        Check("gearhub bateria vale mesmo sem canRead", gh3.Mouse?.Percent == 55);
        Check("gearhub zeros nao viram bateria 0%", !ChineseBrandsProvider.IsGearHubStatus(new byte[64])
            && ChineseBrandsProvider.ParseGearHub(new byte[64]).Mouse is null);
        Check("incott 09 5F = 95%", IncottProvider.Parse(B(0x09, 0x5F, 0x10, 0x04, 0x00, 0x0F, 0x0F, 0x10)) == (95, false));
        Check("incott 09 E1 = carregando 97%", IncottProvider.Parse(B(0x09, 0xE1, 0x10, 0x04, 0x00, 0x0F, 0x0F, 0x10)) == (97, true));
        Check("incott outro relatorio", IncottProvider.Parse(B(0x01, 0x5F, 0x10)) is null);
        var bt = ChineseBrandsProvider.BytechRequest();
        Check("bytech pergunta 03 [soma] 50 00 02 4F 81", bt.Length == 64 && bt[0] == 0x03 && bt[1] == 0x22 && bt[4] == 0x02 && bt[6] == 0x81);
        var btr = new byte[63]; btr[3] = 0x02; btr[5] = 0xE4;
        Eq("bytech E4 = cheio", 100, ChineseBrandsProvider.ParseBytech(btr, wired: false)?.Percent);
        btr[5] = 0xC8;
        Check("bytech valor estranho nao vale", ChineseBrandsProvider.ParseBytech(btr, wired: false) is null);
        var ks = new byte[64]; ks[0] = 0x55; ks[1] = 0x30; ks[8] = 66; ks[9] = 1;
        Check("ksnake [8] % e [9] carregando", ChineseBrandsProvider.ParseKsnake(ks) is { Percent: 66, ChargeText: "carregando" });
        var gx = ChineseBrandsProvider.GwolvesXviRequest(wireless: true);
        Check("g-wolves xvi pergunta 00 02 8F 01", gx.Length == 65 && gx[2] == 0x02 && gx[3] == 0x8F && gx[4] == 0x01);
        var gxr = new byte[64]; gxr[0] = 0xA1; gxr[2] = 0x8F; gxr[4] = 1; gxr[5] = 73;
        Check("g-wolves xvi [5] % e [4] carregando", ChineseBrandsProvider.ParseGwolvesXvi(gxr) is { Percent: 73, ChargeText: "carregando" });
        var rt = new byte[63]; rt[0] = 0x06; rt[19] = 0x80 | 55;
        Check("realtek 8k [19] com bit 7 = carregando", ChineseBrandsProvider.ParseRealtek8k(rt) is { Percent: 55, ChargeText: "carregando" });
        rt[0] = 0x05;
        Check("realtek 8k outro comando nao vale", ChineseBrandsProvider.ParseRealtek8k(rt) is null);
        var cn = new ChineseBrandsProvider(); var cx = new CompxProvider();
        Check("lote 3 handles", cn.Handles(0x3151, 0x402D) && cn.Handles(0x372E, 0x1014) && cn.Handles(0xA8A5, 0x2255) && cn.Handles(0x0BDA, 0xFFE0)
                                && cn.Handles(0x3434, 0xD060) && cn.Handles(0x36A7, 0xA883) && !cn.Handles(0x36A7, 0xA887) && !cn.Handles(0x0BDA, 0xFFF1)
                                && cx.Handles(0x33E4, 0x3854) && cx.Handles(0x3770, 0x0200));
        bool gwolvesOverlap = Enumerable.Range(0, 0x10000).Any(p => cn.Handles(0x33E4, (ushort)p) && cx.Handles(0x33E4, (ushort)p));
        Check("g-wolves: nenhum PID em dois providers", !gwolvesOverlap && cn.Handles(0x33E4, 0x3517) && cn.Handles(0x33E4, 0x3817));

        // --- ATK/VXE: relatorio 0x08, checksum 0x55 - soma ---
        var atk = CompxProvider.BuildPayload(0x04);
        Check("atk pergunta de bateria", atk.Length == 16 && atk[0] == 0x04 && atk[15] == ((0x55 - 0x08 - 0x04) & 0xFF));
        var atkReply = new byte[16]; atkReply[0] = 0x04; atkReply[4] = 4; atkReply[5] = 77; atkReply[6] = 1; atkReply[15] = CompxProvider.Checksum(atkReply);
        Check("atk resposta valida", CompxProvider.IsBatteryFrame(atkReply));
        Eq("atk percentual", 77, CompxProvider.ParseBattery(atkReply).Percent);
        Check("atk carregando", CompxProvider.ParseBattery(atkReply).ChargeText == "carregando");
        var atkBad = (byte[])atkReply.Clone(); atkBad[5] = 78;
        Check("atk checksum errado rejeitado", !CompxProvider.IsBatteryFrame(atkBad));
        var atkHigh = (byte[])atkReply.Clone(); atkHigh[5] = 0xC8; atkHigh[15] = CompxProvider.Checksum(atkHigh);
        Check("atk valor fora da faixa vira sem dado, nao 100%", CompxProvider.ParseBattery(atkHigh) is { Status: ReadingStatus.NoData, Percent: null });
        Check("compx handles", new CompxProvider().Handles(0x373B, 0x1085) && new CompxProvider().Handles(0x3554, 0xFB56) && new CompxProvider().Handles(0x3710, 0x1234) && !new CompxProvider().Handles(0x3710, 0x5405) && new CompxProvider().Handles(0x260D, 0x1114));
        var zaopin = new CompxProvider().Discover(new[]
        {
            new HidCollection { Path = "zaopin", Vid = 0x3554, Pid = 0xF527, Product = "Z8D" },
        }).Single();
        Check("compx names confirmed zaopin receiver", zaopin.DisplayName == "Zaopin ZPW MAX (8K)");

        // --- AULA F75: the only emitted command is the documented battery getter. ---
        var aula = AulaF75Provider.BuildRequest();
        Check("aula request 13 4A with checksum", aula.Length == 20 && aula[0] == 0x13 && aula[1] == 0x4A && aula[19] == 0x5D);
        var aulaBattery = B(0x13, 0x4A, 0x01, 0x00, 0x02, 0x61, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xC2);
        Check("aula valid battery reply", AulaF75Provider.IsBatteryReply(aulaBattery));
        Eq("aula battery 97%", 97, AulaF75Provider.Decode(aulaBattery).Percent);
        var aulaWiredReply = B(0x13, 0x4A, 0x01, 0x00, 0x02, 0x64, 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xD4);
        Check("aula cable does not lie about 100%", AulaF75Provider.Decode(aulaWiredReply) is { Status: ReadingStatus.Charging, Percent: null });
        var aulaBad = (byte[])aulaBattery.Clone(); aulaBad[5] = 96;
        Check("aula bad checksum rejected", !AulaF75Provider.IsBatteryReply(aulaBad));
        var aulaHigh = (byte[])aulaBattery.Clone(); aulaHigh[5] = 101; aulaHigh[^1] = AulaF75Provider.Checksum(aulaHigh);
        Check("aula out-of-range level rejected", AulaF75Provider.Decode(aulaHigh) is { Status: ReadingStatus.NoData, Percent: null });
        var aulaProvider = new AulaF75Provider();
        Check("aula owns both IDs", aulaProvider.Handles(0x3554, 0xFA09) && aulaProvider.Handles(0x258A, 0x010C));
        var aulaWired = aulaProvider.Discover(new[]
        {
            new HidCollection { Path = "aula-wired", Vid = 0x258A, Pid = 0x010C, Product = "Gaming Keyboard" },
        }).Single();
        Check("aula wired shows cable state without inventing a percent", aulaWired.Reading is { Status: ReadingStatus.Charging, Percent: null } && aulaWired.Origin == "Cabo");

        // Confirmacao: o pico de um relatorio so (80, 90, 80 -- visto no log de 2026-10-22) nao troca o valor.
        var conf = new PassiveReportListener("t", _ => false, r => r[0], confirmReports: 2);
        conf.OnReport(B(80));
        Check("confirmar: primeiro valor entra direto", conf.Last?.Percent == 80);
        conf.OnReport(B(90));
        Check("confirmar: pico de um relatorio nao troca", conf.Last?.Percent == 80);
        conf.OnReport(B(80)); conf.OnReport(B(90));
        Check("confirmar: pico desfeito zera a contagem", conf.Last?.Percent == 80);
        conf.OnReport(B(90));
        Check("confirmar: dois seguidos trocam", conf.Last?.Percent == 90);
        var direct = new PassiveReportListener("t", _ => false, r => r[0]);
        direct.OnReport(B(80)); direct.OnReport(B(90));
        Check("sem confirmar troca na hora (Rapoo)", direct.Last?.Percent == 90);

        // --- Rapoo: BB B0 01 40 06 01 <bat>, percentual direto ---
        Eq("rapoo 75%", 75, RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x40, 0x06, 0x01, 0x4B)));
        Eq("rapoo 100%", 100, RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x40, 0x06, 0x01, 0x64)));
        Eq("rapoo 1%", 1, RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x40, 0x06, 0x01, 0x01)));
        Null("rapoo >100 rejeitado", RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x40, 0x06, 0x01, 0x65)));
        Null("rapoo byte0 errado", RapooProvider.ParsePercent(B(0xBA, 0xB0, 0x01, 0x40, 0x06, 0x01, 0x32)));
        Null("rapoo byte1 errado", RapooProvider.ParsePercent(B(0xBB, 0xB1, 0x01, 0x40, 0x06, 0x01, 0x32)));
        Null("rapoo byte3 errado", RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x41, 0x06, 0x01, 0x32)));
        Null("rapoo curto demais", RapooProvider.ParsePercent(B(0xBB, 0xB0, 0x01, 0x40, 0x06, 0x01)));

        // --- BlackShark V3: 02 02 60 .. 80 21 01 01 <bat>, captura real com 35% ---
        static byte[] Bs(byte cls = 0x21, byte sub = 0x01, byte arg = 0x01, byte bat = 0x23, int len = 64)
        {
            var r = new byte[len];
            r[0] = 0x02; r[1] = 0x02; r[2] = 0x60; r[6] = 0x05; r[9] = 0x80;
            if (len > 13) { r[10] = cls; r[11] = sub; r[12] = arg; r[13] = bat; }
            return r;
        }
        Eq("blackshark 35%", 35, BlackSharkProvider.ParsePercent(Bs()));
        Eq("blackshark 100%", 100, BlackSharkProvider.ParsePercent(Bs(bat: 100)));
        Null("blackshark >100 rejeitado", BlackSharkProvider.ParsePercent(Bs(bat: 101)));
        Null("blackshark outra classe (0x5C)", BlackSharkProvider.ParsePercent(Bs(cls: 0x5C)));
        Null("blackshark push (sub 02)", BlackSharkProvider.ParsePercent(Bs(sub: 0x02)));
        Null("blackshark curto demais", BlackSharkProvider.ParsePercent(Bs(len: 13)));
        var bsAsk = BlackSharkProvider.BuildRequest();
        Check("blackshark pergunta: 64 bytes, classe 21, XOR C7 (conferido no aparelho)", bsAsk.Length == 64 && bsAsk[10] == 0x21 && bsAsk[62] == 0xC7);

        // --- DualSense: relatorio 0x01 de 64 bytes (so o cabo), byte 53 = nivel + estado ---
        // O caso do controle real medido aqui: 0x29 = estado 2 (cheio), nivel 9.
        Eq("dualsense cheio no cabo", 100, DualSenseProvider.ParseStatus(Ds(0x29))?.Percent);
        Check("dualsense cheio marca estado", DualSenseProvider.ParseStatus(Ds(0x29))?.State == DualSenseProvider.ChargeState.Full);
        Eq("dualsense carregando 95%", 95, DualSenseProvider.ParseStatus(Ds(0x19))?.Percent);
        Check("dualsense carregando marca estado", DualSenseProvider.ParseStatus(Ds(0x19))?.State == DualSenseProvider.ChargeState.Charging);
        Eq("dualsense descarregando 95%", 95, DualSenseProvider.ParseStatus(Ds(0x09))?.Percent);
        Eq("dualsense nivel 0 vira 5%", 5, DualSenseProvider.ParseStatus(Ds(0x00))?.Percent);
        Eq("dualsense nivel 10 nao passa de 100", 100, DualSenseProvider.ParseStatus(Ds(0x0A))?.Percent);
        Null("dualsense nivel 11 rejeitado", DualSenseProvider.ParseStatus(Ds(0x0B))?.Percent);
        Null("dualsense estado anormal rejeitado", DualSenseProvider.ParseStatus(Ds(0xA5))?.Percent);
        Null("dualsense report id errado", DualSenseProvider.ParseStatus(WithId(Ds(0x29), 0x31))?.Percent);
        Null("dualsense curto demais", DualSenseProvider.ParseStatus(B(0x01, 0x00))?.Percent);
        // A checagem que impede o pior erro: por Bluetooth vem 78 bytes com o
        // byte 53 zerado -- sem o teste de comprimento isso viraria "5%".
        Null("dualsense relatorio de bluetooth rejeitado", DualSenseProvider.ParseStatus(BluetoothReport())?.Percent);
        // Bluetooth no modo completo (0x31, 78 bytes, byte 54): relatorio real de um envio de 2026-11-16.
        var dsBt = Hex("31 61 7F 7E 7F 7B 00 00 01 08 00 00 00 55 C2 64 1B 06 00 04 00 00 00 5E 02 15 1F 3E FF C4 D5 A6 4B 0E 84 C0 42 21 85 DF 96 1B 84 09 09 00 00 00 00 00 8D E1 A6 4B 09 00 00 79 81 C9 0E E0 52 59 A3 00 00 00 00 00 00 00 00 00 D6 15 94 3E");
        Eq("dualsense bluetooth 0x31 tem 78 bytes", 78, dsBt.Length);
        Eq("dualsense bluetooth 0x31 byte 54 = 0x09 vira 95%", 95, DualSenseProvider.ParseStatus(dsBt)?.Percent);
        Check("dualsense bluetooth mostra transporte bluetooth", DualSenseProvider.ReportOrigin(dsBt) == "Bluetooth");
        Check("dualsense USB mostra cabo", DualSenseProvider.ReportOrigin(new byte[] { 0x01 }) == "Cabo");
        Null("dualsense 0x31 curto rejeitado", DualSenseProvider.ParseStatus(dsBt[..64])?.Percent);
        var wiredPad = new HidCollection { Path = "wired", InputLen = 64 };
        var wirelessPad = new HidCollection { Path = "wireless", InputLen = 78 };
        var attempts = new List<(string Path, TimeSpan Timeout)>();
        var recovered = DualSenseProvider.ReadAvailablePadReport([wiredPad, wirelessPad],
            report => DualSenseProvider.ParseStatus(report) is not null, (pad, valid, timeout) =>
            {
                attempts.Add((pad.Path, timeout));
                return pad == wirelessPad && valid(dsBt) ? dsBt : null;
            });
        Check("dualsense tenta Bluetooth quando cabo nao responde",
            recovered == dsBt && attempts.Select(attempt => attempt.Path).SequenceEqual(["wired", "wireless"]));
        Check("dualsense reserva tempo para a segunda interface",
            attempts.Count == 2 && attempts[0].Timeout <= TimeSpan.FromSeconds(1)
            && attempts[1].Timeout <= TimeSpan.FromSeconds(2));
        attempts.Clear();
        DualSenseProvider.ReadAvailablePadReport([wiredPad, wirelessPad], _ => true, (pad, _, timeout) =>
        {
            attempts.Add((pad.Path, timeout));
            return Ds(0x29);
        });
        Check("dualsense para ao receber relatorio valido do cabo", attempts.Count == 1 && attempts[0].Path == "wired");

        var lowReading = BatteryReading.Percentage(10);
        var readAt = lowReading.EffectiveObservedUtc;
        var consoleA = Guid.NewGuid();
        var consoleB = Guid.NewGuid();
        HidCollection Pad(string path, Guid? container) => new()
        {
            Path = path, ContainerId = container, Vid = 0x054C, Pid = 0x0CE6, UsagePage = 1, Usage = 5,
        };
        var splitPads = ReadingService.ReadGroups(new DualSenseProvider(),
            [Pad("wired-a", consoleA), Pad("wireless-a", consoleA), Pad("wireless-b", consoleB)]).ToArray();
        Check("same-model DualSense devices separate by physical container",
            splitPads.Length == 2 && splitPads[0].Container == consoleA && splitPads[0].Group.Count == 2 &&
            splitPads[1].Container == consoleB && splitPads[1].Group.Count == 1);
        var freshPadPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WIRELESS-B" };
        Check("a DualSense arrival reads only the controller with a newly arrived HID interface",
            splitPads.Where(g => ReadingService.ReadOnArrival(new DualSenseProvider(), g.Group, freshPadPaths))
                .Select(g => g.Container).SequenceEqual(new Guid?[] { consoleB }));
        var mixedPads = ReadingService.ReadGroups(new DualSenseProvider(), [Pad("known", consoleA), Pad("unknown", null)]).ToArray();
        Check("DualSense with unknown identity does not merge identified controllers",
            mixedPads.Length == 2 && mixedPads.Any(g => g.Container == consoleA && g.Group.Single().Path == "known") &&
            mixedPads.Any(g => g.Container is null && g.Group.Single().Path == "unknown"));
        using (var padService = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache(), new Settings()))
        {
            padService.RememberForTest([Pad("pad-a", consoleA), Pad("pad-b", consoleB)]);
            var padsBefore = new RefreshResult
            {
                Devices = new[] { consoleA, consoleB }.Select(container => new DeviceEntry
                {
                    Key = $"dualsense:ps5@container:{container:N}", DisplayName = "DualSense",
                    HardwareId = "054C:0CE6", ContainerId = container, IsConnected = true, Reading = lowReading,
                }).ToList(),
            };
            var padsAfter = padService.MarkRemoved(padsBefore, ["pad-a"]);
            Check("removing one DualSense preserves the connected state of its identical sibling",
                padsAfter is not null && !padsAfter.Devices.Single(d => d.ContainerId == consoleA).IsConnected &&
                padsAfter.Devices.Single(d => d.ContainerId == consoleB).IsConnected);
            padService.RememberForTest([Pad("pad-a", consoleA), Pad("unidentified", null)]);
            var mixedBefore = new RefreshResult
            {
                Devices = [padsBefore.Devices[0], new DeviceEntry
                {
                    Key = "dualsense:ps5", DisplayName = "DualSense", HardwareId = "054C:0CE6",
                    IsConnected = true, Reading = lowReading,
                }],
            };
            var mixedAfter = padService.MarkRemoved(mixedBefore, ["unidentified"]);
            Check("removing an unidentified DualSense does not disconnect the identified controller",
                mixedAfter is not null && mixedAfter.Devices[0].IsConnected && !mixedAfter.Devices[1].IsConnected);
        }
        var padSettings = new Settings();
        padSettings.DevicePreferences["dualsense:ps5"] = new DevicePreferences { Name = "Legacy name" };
        var physicalPadKey = $"dualsense:ps5@container:{consoleA:N}";
        Check("DualSense inherits legacy model preferences until edited individually",
            padSettings.PreferencesFor(physicalPadKey)?.Name == "Legacy name");
        padSettings.DevicePreferences[physicalPadKey] = new DevicePreferences { Name = "First controller" };
        Check("DualSense per-device preferences override the model preference",
            padSettings.PreferencesFor(physicalPadKey)?.Name == "First controller" &&
            padSettings.PreferencesFor($"dualsense:ps5@container:{consoleB:N}")?.Name == "Legacy name");
        var categorySettings = new Settings { ColorMode = "light", TrayLowLimit = 31, TrayShowPercentage = true,
            LowBatteryThreshold = 25, Language = "tr" };
        SettingsCategories.Reset(categorySettings, "tray");
        Check("settings category reset restores only the selected category",
            categorySettings.TrayLowLimit == 20 && !categorySettings.TrayShowPercentage && categorySettings.ColorMode == "light" &&
            categorySettings.LowBatteryThreshold == 25 && categorySettings.Language == "tr");
        var recentSettings = new Settings { DisconnectedVisibleMinutes = 3 };
        var recent = new RecentDisconnects();
        var connectedResult = new RefreshResult { Devices = [new DeviceEntry
        {
            Key = "recent-mouse", DisplayName = "Test mouse", IsConnected = true, Reading = lowReading,
        }] };
        var missingResult = new RefreshResult { Devices = [] };
        recent.Update(connectedResult, missingResult, readAt, 3);
        Check("recent disconnection retains the last percentage without low or charging state",
            recent.Rows(recentSettings, readAt).ToArray() is [{ Percent: 10, IsStale: true, IsLow: false, IsCharging: false }]);
        Check("recent disconnection expires at the configured boundary",
            recent.Cull(readAt.AddMinutes(3), 3) && !recent.Rows(recentSettings, readAt.AddMinutes(3)).Any());
        recent.Update(connectedResult, missingResult, readAt, 3);
        recent.Update(missingResult, connectedResult, readAt.AddSeconds(1), 3);
        Check("reconnected device no longer has a disconnected row", !recent.Rows(recentSettings, readAt.AddSeconds(1)).Any());
        var liveTurns = new ReadingTurns();
        Check("full refresh blocks live reads", liveTurns.TryStartFull() && !liveTurns.TryStartLive());
        liveTurns.DeferLive(LiveRead.Passive);
        liveTurns.DeferLive(LiveRead.Bluetooth | LiveRead.Notify);
        liveTurns.DeferLive(LiveRead.Bluetooth);
        liveTurns.EndFull();
        Check("passive and Bluetooth changes coalesce after a full refresh",
            liveTurns.TakeDeferredLive() == (LiveRead.Passive | LiveRead.Bluetooth | LiveRead.Notify) &&
            liveTurns.TakeDeferredLive() == LiveRead.None && liveTurns.TryStartLive());
        var backup = new Settings { DesktopWidgetEnabled = true, PollingMode = "custom", CustomPollingSeconds = 900,
            TrayShowPercentage = true, QuietStartMinute = 1320 };
        backup.AskAllowedDevices.Add("local-approval");
        backup.DevicePreferences["BT:sample"] = new DevicePreferences { Name = "Work headset", ExcludeFromDesktop = true };
        var imported = Settings.ImportBackup(backup.ExportBackup());
        Check("portable settings backups omit local HID approvals",
            imported.AskAllowedDevices.Count == 0 && backup.AskAllowedDevices.Single() == "local-approval");
        Check("settings backup preserves device and UI preferences and normalizes intervals",
            imported.DesktopWidgetEnabled && imported.TrayShowPercentage && imported.QuietStartMinute == 1320 &&
            imported.BluetoothPollingSeconds == 600 &&
            imported.PreferencesFor("bt:SAMPLE") is { Name: "Work headset", ExcludeFromDesktop: true });
        Check("legacy settings backup is accepted with defaults",
            Settings.ImportBackup("""{"language":"tr","lowBatteryThreshold":21}""") is { Language: "tr", LowBatteryThreshold: 21 } older &&
            older.BluetoothPollingSeconds == 60);
        bool rejectedUnknownBackup = false;
        try { Settings.ImportBackup("""{"Version":99,"Preferences":{}}"""); }
        catch (System.Text.Json.JsonException) { rejectedUnknownBackup = true; }
        Check("settings backup rejects an unsupported version", rejectedUnknownBackup);
        var readingFallback = new DeviceEntry { Key = "fallback", DisplayName = "Example", Reading = BatteryReading.Percentage(101),
            IsConnected = true, Cache = new CachedReading { Percent = 55, TimestampUtc = readAt.AddMinutes(-12) } };
        Check("invalid readings do not replace the last successful device timestamp",
            readingFallback.LastSuccessfulReadingUtc() == readAt.AddMinutes(-12) &&
            readingFallback.LastSuccessfulReadingUtc(readAt.AddMinutes(-5)) == readAt.AddMinutes(-5));
        var diagnostic = DeviceDiagnostics.Describe(new DeviceEntry { Key = "private-serial-value", DisplayName = "Example",
            HardwareId = "1038:1234", Manufacturer = "Example vendor", IsConnected = true, Reading = lowReading });
        Check("diagnostic summary contains model identifiers without exposing the device key",
            diagnostic.Contains("1038:1234") && diagnostic.Contains("Example vendor") && !diagnostic.Contains("private-serial-value"));
        Check("global hotkey parser supports ordered modifiers and digits",
            Hotkey.TryParse("Ctrl+Alt+B", out var defaultHotkey) && defaultHotkey == new Hotkey(3, 'B') &&
            Hotkey.TryParse(" alt + shift + 7 ", out var alternateHotkey) && alternateHotkey == new Hotkey(5, '7'));
        Check("global hotkey parser rejects plain keys and duplicate modifiers",
            !Hotkey.TryParse("B", out _) && !Hotkey.TryParse("Ctrl+Ctrl+B", out _) && !Hotkey.TryParse("Ctrl+Esc", out _));
        var usageSamples = new[] { new BatterySample(readAt.AddHours(-1), 80, false),
            new BatterySample(readAt.AddMinutes(-30), 75, false), new BatterySample(readAt, 70, false) };
        Check("battery history estimates only with sufficient measured sessions",
            BatteryHistory.Rate(usageSamples, false) == 10 &&
            BatteryHistory.Rate(usageSamples.Take(2).ToArray(), false) is null &&
            BatteryHistory.Rate(usageSamples.Select(sample => sample with { Charging = null }).ToArray(), false) is null &&
            BatteryHistory.Rate([usageSamples[0], usageSamples[1] with { StartsSession = true }, usageSamples[2]], false) is null);
        var unplug = new ChargeReminder();
        bool unplugOnce = !unplug.Due("a", 70, false, 80, true) && !unplug.Due("a", 79, true, 80, true) && unplug.Due("a", 80, true, 80, true)
            && !unplug.Due("a", 79, true, 80, true) && !unplug.Due("a", 80, true, 80, true) && !unplug.Due("a", 95, true, 80, true);
        bool unplugAgain = !unplug.Due("a", 60, false, 80, true) && unplug.Due("a", 82, true, 80, true);
        Check("unplug reminder: once when the level is reached, not again while it wavers or keeps charging, again on the next charge", unplugOnce && unplugAgain);
        bool unplugHigh = !unplug.Due("b", 85, false, 80, true) && !unplug.Due("b", 86, true, 80, true) && !unplug.Due("c", 90, true, 80, true);
        bool unplugWaits = !unplug.Due("d", 78, true, 80, true) && !unplug.Due("d", 81, true, 80, false) && unplug.Due("d", 84, true, 80, true);
        bool unplugRaised = !unplug.Due("d", 85, true, 90, true) && unplug.Due("d", 90, true, 90, true);
        unplug.Due("e", 70, true, 80, true); unplug.KeepOnly(["a"]);
        Check("unplug reminder: silent when plugged in above the level or after a disconnect, waits for the end of a game, follows a raised level",
            unplugHigh && unplugWaits && unplugRaised && !unplug.Due("e", 85, true, 80, true));
        Check("unplug reminder is off by default, at 80 %", new Settings() is { ChargeReminderEnabled: false, ChargeReminderLevel: 80 });
        BatterySample Wave(int minutes, int percent) => new(readAt.AddMinutes(minutes), percent, false);
        Check("a wavering reading is not counted as consumption, and an unseen charge does not hide it",
            BatteryHistory.Rate([Wave(0, 60), Wave(30, 59), Wave(60, 60), Wave(90, 59), Wave(120, 60), Wave(150, 59)], false) is null
            && BatteryHistory.Rate([Wave(0, 60), Wave(30, 58), Wave(60, 59), Wave(90, 57), Wave(120, 56)], false) == 2
            && BatteryHistory.Rate([Wave(0, 60), Wave(30, 58), Wave(60, 56), Wave(90, 100), Wave(120, 98)], false) == 4);
        BatteryReading Nova5Read(byte percent, byte cable) => SteelSeriesProvider.Nova5(B(0xB0, 0x03, 0x03, percent, cable), 0x2232)!;
        DeviceEntry Now(BatteryReading reading, string origin = "Dongle", string key = "x") =>
            new() { Key = key, DisplayName = "x", IsConnected = true, Origin = origin, Reading = reading };
        bool? State(BatteryReading reading, string origin = "Dongle") => BatteryHistory.StateOf(Now(reading, origin));
        BatterySample FullNight(int minutes) => new(readAt.AddMinutes(minutes), 100, State(Nova5Read(100, 0x01)));
        Check("a night full on the cable is not recorded as use, so it does not stretch the time left",
            BatteryHistory.Rate([Wave(0, 60), Wave(60, 55), Wave(120, 50), FullNight(180), FullNight(240), FullNight(300), FullNight(360)], false) == 5
            && State(Nova5Read(90, 0x01)) == true && State(Nova5Read(100, 0x03)) == false && State(BatteryReading.Percentage(60)) is null);
        Check("a device that only says \"not charging\" may be full on the cable: at 100 %, or read through its own cable, that is not use",
            State(BatteryReading.WithCharging(100, false)) is null && State(BatteryReading.WithCharging(99, false)) == false
            && State(BatteryReading.WithCharging(80, false), "Cabo") is null && State(BatteryReading.WithCharging(80, true), "Cabo") == true
            && State(BatteryReading.WithCharging(80, null)) is null);
        BatterySample Plugged(int minutes, int percent) => new(readAt.AddMinutes(minutes), percent, true);
        Check("a device that keeps saying \"charging\" at 100 % does not make the next charge look slow",
            BatteryHistory.Rate([Plugged(0, 90), Plugged(15, 95), Plugged(30, 100), Plugged(90, 100), Plugged(150, 100)], true) == 20);
        var unplugLater = new ChargeReminder();
        Check("unplug reminder: a headset that became full during a game is announced after it, and an unplugged one is not",
            !unplugLater.Due("h", 79, Nova5Read(79, 0x01).OnCable, 80, false) && !unplugLater.Due("h", 100, Nova5Read(100, 0x01).OnCable, 80, false)
            && unplugLater.Due("h", 100, Nova5Read(100, 0x01).OnCable, 80, true)
            && !unplugLater.Due("i", 79, Nova5Read(79, 0x01).OnCable, 80, false) && !unplugLater.Due("i", 100, Nova5Read(100, 0x03).OnCable, 80, true));
        Check("unplug reminder: not next to a \"fully charged\" notice of the same reading, and not after it either; the next charge is reminded again",
            !unplugLater.Due("j", 60, true, 80, true) && !unplugLater.Due("j", 100, true, 80, true, saidFull: true) && !unplugLater.Due("j", 100, true, 80, true)
            && !unplugLater.Due("j", 70, false, 80, true) && unplugLater.Due("j", 81, true, 80, true));

        // Devices that never say whether they are charging (most Bluetooth ones): only the percentage tells.
        // One sample per quarter of an hour; the real level goes in a straight line, the device reports it in steps.
        List<BatterySample> Unsaid(int step, params (double Hours, int From, int To)[] legs)
        {
            var samples = new List<BatterySample>();
            foreach (var (hours, from, to) in legs)
                for (double h = 0; h < hours; h += 0.25)
                    samples.Add(new(readAt.AddHours(samples.Count * 0.25), (int)Math.Ceiling((from + (to - from) * h / hours) / step) * step, null));
            return samples;
        }
        var unsaidUse = Unsaid(10, (8, 100, 100), (10, 100, 60), (1.5, 60, 100), (10, 100, 60));
        Check("no charging state: use and charging are measured from the percentage, and a night at 100 % is not use",
            BatteryHistory.Rate(Unsaid(10, (10, 80, 40)), false, 10) == 4 && BatteryHistory.Rate(unsaidUse, false, 10) == 4
            && BatteryHistory.Rate(Unsaid(1, (5, 60, 45)), false, 10) is > 2.8 and < 3.3
            && BatteryHistory.Rate(Unsaid(10, (1.5, 40, 100), (5, 100, 100)), true) == 40);
        BatterySample[] Quarters(params int[] percents) => percents.Select((percent, i) => new BatterySample(readAt.AddMinutes(15 * i), percent, null)).ToArray();
        Check("no charging state: a wavering level, a battery that stays full and a single step measure nothing",
            BatteryHistory.Rate(Quarters(60, 59, 60, 59, 60, 59, 61, 59), false) is null
            && BatteryHistory.Rate(Quarters(100, 99, 98, 97, 100, 99, 97, 96, 100, 98, 97, 96), false) is null
            && BatteryHistory.Rate(Quarters(80, 80, 80, 80, 70, 70, 70, 70), false) is null
            && BatteryHistory.Rate(Quarters(40, 90, 91, 90, 91, 92, 91, 92), true) is null);
        var elsewhere = Unsaid(10, (5, 80, 60));
        elsewhere.Add(new(elsewhere[^1].At.AddHours(9), 70, null, StartsSession: true)); // the level Windows still had
        elsewhere.Add(new(elsewhere[^1].At.AddMinutes(1), 50, null)); // used with a phone meanwhile
        elsewhere.AddRange(Unsaid(10, (10, 50, 10)).Skip(1).Select(sample => sample with { At = sample.At.AddHours(13.75) }));
        Check("no charging state: use that happened with another device is not counted", BatteryHistory.Rate(elsewhere, false) == 4);
        Check("no charging state: hours without a drop count as slow use, so a quick drop before them does not make the battery look empty soon",
            BatteryHistory.Rate(Unsaid(1, (1, 90, 78), (10, 78, 77)), false) is > 0.7 and < 1.2);
        var climbing = Unsaid(10, (0.75, 40, 70));
        Check("no charging state: a clear climb counts as charging for half an hour; a jump that then wavers does not",
            BatteryHistory.IsClimbing(climbing, climbing[^1].At.AddMinutes(20)) && !BatteryHistory.IsClimbing(climbing, climbing[^1].At.AddMinutes(40))
            && !BatteryHistory.IsClimbing(Quarters(40, 90, 91, 90, 91), readAt.AddHours(1)) && !BatteryHistory.IsClimbing(Quarters(40, 50), readAt.AddMinutes(15))
            && !BatteryHistory.IsClimbing(climbing.Select(sample => sample with { Charging = false }).ToArray(), climbing[^1].At)
            && !BatteryHistory.IsClimbing(Quarters(40, 50, 60, 70, 65), readAt.AddHours(1)));

        var unsaid = new ChargeReminder();
        bool Unplug(string key, params int[] percents) => percents.Select(percent => unsaid.Due(key, percent, null, 80, true)).ToArray()[^1];
        Check("unplug reminder without a charging state: once when a clear climb reaches the level, again after the next charge",
            !Unplug("a", 60, 70) && Unplug("a", 80) && !Unplug("a", 90) && !Unplug("a", 80, 70, 80) && Unplug("a", 90)
            && !Unplug("b", 78, 79, 80, 81, 82, 83) && Unplug("b", 84) && !Unplug("b", 85));
        Check("unplug reminder without a charging state: silent for a battery charged elsewhere, a wavering level and a device connected above the level",
            !Unplug("c", 60, 95) && !Unplug("c", 96) && !Unplug("c", 95, 96) && !Unplug("c", 97)
            && !Unplug("d", 82, 81, 80, 79, 80) && !Unplug("d", 79, 80, 81) && !Unplug("e", 82, 87, 92) && !Unplug("e", 97));
        var byDevice = new ChargeReminder();
        bool Remind(BatteryReading reading, string origin, string key, double minutes, bool canShow = true) =>
            byDevice.Due(Now(reading, origin, key), readAt.AddMinutes(minutes), 80, canShow, saidFull: false);
        BatteryReading At(double minutes, int percent) => BatteryReading.Percentage(percent, observedUtc: readAt.AddMinutes(minutes));
        bool Hold(string key, params (double Minutes, double SeenAt, int Percent)[] readings) =>
            readings.Select(r => Remind(At(r.SeenAt, r.Percent), key.StartsWith("bt:") ? "Bluetooth" : "Dongle", key, r.Minutes)).ToArray()[^1];
        bool heldGame = !Remind(At(1, 60), "Bluetooth", "bt:1", 1) && !Remind(At(20, 70), "Bluetooth", "bt:1", 20) && !Remind(At(40, 80), "Bluetooth", "bt:1", 40, canShow: false);
        Check("unplug reminder: a Bluetooth level that Windows still holds counts, after a game and from before the connection; charged elsewhere meanwhile, it says nothing",
            heldGame && Remind(At(40, 80), "Bluetooth", "bt:1", 70)
            && !Hold("bt:2", (0, -600, 70), (10, 10, 80)) && Hold("bt:2", (25, 25, 90))
            && !Hold("bt:3", (0, -600, 60), (1, 1, 100)) && !Hold("bt:3", (30, 1, 100)) && !Hold("bt:3", (60, 60, 99)) && !Hold("bt:3", (62, 62, 100))
            && !Hold("usb", (0, -60, 70), (0, 0, 85), (5, 5, 92)));
        Check("unplug reminder: a device read through its own cable is plugged in, also when it says it is not charging",
            !Remind(BatteryReading.WithCharging(70, true), "Cabo", "wired", 0) && Remind(BatteryReading.WithCharging(85, false), "Cabo", "wired", 0)
            && !Remind(BatteryReading.WithCharging(70, true), "Dongle", "radio", 0) && !Remind(BatteryReading.WithCharging(85, false), "Dongle", "radio", 0));

        var windowsHolds = Now(At(-180, 60), "Bluetooth", "bt:1");
        Check("history: a Bluetooth level Windows holds is recorded as still there, but not right after connecting, and never as a new reading",
            BatteryHistory.Observe(windowsHolds, justConnected: true, readAt) is { Sample: null, ReadAt: null, ConnectedAt: not null }
            && BatteryHistory.Observe(windowsHolds, justConnected: false, readAt) is { ReadAt: null, ConnectedAt: null, Sample: { Percent: 60, Charging: null } } held && held.Sample.At == readAt
            && BatteryHistory.Observe(Now(At(-180, 60)), justConnected: false, readAt) is null
            && BatteryHistory.Observe(Now(At(-5, 60)), justConnected: false, readAt) is { Sample: not null, ReadAt: not null });
        DeviceRowView LeftRow(int percent, bool? charging, DateTime at) => PanelView.Row(new DeviceEntry { Key = "left", DisplayName = "x", IsConnected = true,
            Reading = BatteryReading.Percentage(percent, observedUtc: at, chargeText: charging == true ? "charging" : null, confirmedCharging: charging) }, 20, readAt);
        var leftRates = new BatteryRates(2, 30);
        string leftLanguage = L.Code;
        L.Set("tr");
        Check("time left: hours, days and minutes, time to full while charging; nothing for an old value, without a rate or beyond two months",
            PanelView.Remaining(LeftRow(60, false, readAt), leftRates) == "yaklaşık 30 sa kaldı"
            && PanelView.Remaining(LeftRow(60, false, readAt), new(1, null)) == "yaklaşık 2 gün kaldı"
            && PanelView.Remaining(LeftRow(2, false, readAt), leftRates) == "yaklaşık 60 dk kaldı"
            && PanelView.Remaining(LeftRow(80, true, readAt), leftRates) == "yaklaşık 40 dk sonra dolar"
            && PanelView.Remaining(LeftRow(100, true, readAt), leftRates) is null
            && PanelView.Remaining(LeftRow(60, false, readAt.AddHours(-1)), leftRates) is null
            && PanelView.Remaining(LeftRow(60, false, readAt), default) is null
            && PanelView.Remaining(LeftRow(60, false, readAt), new(0.01, null)) is null);
        Check("time left: steps of 5 hours from 10 hours on, single hours below, days from two days on",
            PanelView.Remaining(LeftRow(80, false, readAt), new(80 / 43.3, null)) == "yaklaşık 45 sa kaldı"
            && PanelView.Remaining(LeftRow(79, false, readAt), new(79 / 38.8, null)) == "yaklaşık 40 sa kaldı"
            && PanelView.Remaining(LeftRow(18, false, readAt), leftRates) == "yaklaşık 9 sa kaldı"
            && PanelView.Remaining(LeftRow(95, false, readAt), leftRates) == "yaklaşık 2 gün kaldı");
        string? HeldRow(double hours, int percent, BatteryRates rates, string origin = "Bluetooth", string key = "bt:1") =>
            PanelView.Remaining(PanelView.Row(Now(At(-60 * hours, percent), origin, key), 20, readAt), rates);
        BatteryRates Silent(double hours) => new(5, null, AtLevel: hours);
        Check("time left without a charging state: for a Bluetooth level Windows holds, the hours connected since then are taken off; after too long a silence nothing is said",
            HeldRow(0, 50, Silent(0.2)) == "yaklaşık 10 sa kaldı" && HeldRow(2, 50, Silent(2)) == "yaklaşık 8 sa kaldı" && HeldRow(5, 50, Silent(5)) is null
            && HeldRow(3, 10, Silent(3)) is null && HeldRow(2, 50, Silent(2), "Dongle", "x") is null);
        BatterySample[] nightOff = [new(readAt.AddHours(-12), 60, null), new(readAt.AddHours(-11.5), 50, null), new(readAt.AddHours(-11), 50, null),
            new(readAt.AddMinutes(-30), 50, null, StartsSession: true), new(readAt, 50, null)];
        Check("time left without a charging state: a night switched off is not taken off, only the hours connected at that level are",
            BatteryHistory.Rates(nightOff, readAt).AtLevel == 1 && HeldRow(11.5, 50, Silent(1)) == "yaklaşık 9 sa kaldı");
        Check("time left without a charging state: time to full while the level climbs, nothing for a device on its own cable that does not say",
            HeldRow(0, 80, new(2, 30, Climbing: true)) == "yaklaşık 40 dk sonra dolar" && HeldRow(0, 100, new(2, 30, Climbing: true)) is null
            && HeldRow(0, 80, new(2, 30), "Cabo", "x") is null && HeldRow(0, 80, new(2, 30, Climbing: true), "Cabo", "x") == "yaklaşık 40 dk sonra dolar");
        L.Set(leftLanguage);
        var historyDir = Path.Combine(Path.GetTempPath(), "ohm-history-test-" + Guid.NewGuid().ToString("N"));
        var historyFile = Path.Combine(historyDir, "history.json");
        try
        {
            var history = new BatteryHistory(historyFile);
            history.Record([new("pad", readAt.AddHours(-2), usageSamples[0].At, usageSamples[0]),
                new("pad", null, usageSamples[0].At.AddMinutes(1), usageSamples[0] with { At = usageSamples[0].At.AddMinutes(1) }),
                new("pad", null, usageSamples[1].At, usageSamples[1]), new("pad", null, usageSamples[2].At, usageSamples[2])],
                readAt.AddDays(-30));
            var reopened = new BatteryHistory(historyFile);
            var saved = reopened.Read("pad", readAt.AddDays(-30));
            Check("battery history survives reload and skips repeated samples",
                saved.Samples.SequenceEqual(usageSamples) && saved.LastConnection == readAt.AddHours(-2) && saved.LastReading == readAt);
            Check("battery history prunes records before retention cutoff",
                reopened.Read("pad", readAt.AddMinutes(-40)).Samples.Count == 2 &&
                new BatteryHistory(historyFile).Read("pad", readAt.AddDays(-30)).Samples.Count == 2);
            reopened.Record([new("late", null, readAt, new(readAt, 60, false))], readAt.AddDays(-30));
            reopened.Record([new("late", readAt.AddMinutes(60), null, null)], readAt.AddDays(-30)); // connected again, no value yet
            reopened.Record([new("late", null, readAt.AddMinutes(61), new(readAt.AddMinutes(61), 60, false))], readAt.AddDays(-30));
            reopened.Record([new("late", null, readAt.AddMinutes(80), new(readAt.AddMinutes(80), 59, false))], readAt.AddDays(-30));
            Check("the first value after a connection starts a session, also when it comes later than the connection",
                reopened.Read("late", readAt.AddDays(-30)).Samples.Select(sample => sample.StartsSession).SequenceEqual([false, true, false]));
            var savedRates = new BatteryHistory(historyFile).Rates(["pad", "unknown"], readAt);
            Check("rates are read back from the saved history, only for devices that have one", savedRates.Count == 1 && savedRates.ContainsKey("pad"));
            Check("time left waits for 10 % of measured use; the average consumption does not",
                BatteryHistory.Rate([Wave(0, 60), Wave(60, 55), Wave(120, 51)], false) == 4.5 && UseRate(51) is null && UseRate(50) == 5);
            double? UseRate(int lastPercent)
            {
                var use = new BatteryHistory(Path.Combine(historyDir, $"use-{lastPercent}.json"));
                foreach (var sample in new[] { Wave(0, 60), Wave(60, 55), Wave(120, lastPercent) })
                    use.Record([new("pad", null, sample.At, sample)], readAt.AddDays(-30));
                double? rate = use.Rates(["pad"], readAt)["pad"].Usage;
                use.Clear();
                return rate;
            }
            reopened.Clear();
            Check("battery history clear removes the persisted file", !File.Exists(historyFile) && reopened.Read("pad", readAt.AddDays(-30)).Samples.Count == 0);
            for (int minute = 0; minute < 15; minute++)
                reopened.Record([new("headset", null, readAt.AddMinutes(minute), null)], readAt.AddDays(-30));
            Check("frequent reading-only observations stay in memory before the save interval",
                reopened.Read("headset", readAt.AddDays(-30)).LastReading == readAt.AddMinutes(14) &&
                new BatteryHistory(historyFile).Read("headset", readAt.AddDays(-30)).LastReading == readAt);
            reopened.Record([new("headset", null, readAt.AddMinutes(15), null)], readAt.AddDays(-30));
            Check("frequent reading-only observations persist after the save interval",
                new BatteryHistory(historyFile).Read("headset", readAt.AddDays(-30)).LastReading == readAt.AddMinutes(15));
            reopened.Record([new("headset", null, readAt.AddMinutes(16), null)], readAt.AddDays(-30));
            reopened.Flush();
            Check("closing cleanly preserves the last battery reading before the save interval",
                new BatteryHistory(historyFile).Read("headset", readAt.AddDays(-30)).LastReading == readAt.AddMinutes(16));
            reopened.Record([new("headset", null, readAt.AddMinutes(17), null)], readAt.AddDays(-30));
            reopened.ReleaseCache();
            Check("releasing history memory saves pending reading timestamps",
                new BatteryHistory(historyFile).Read("headset", readAt.AddDays(-30)).LastReading == readAt.AddMinutes(17));
            File.WriteAllText(historyFile, "{");
            var damaged = new BatteryHistory(historyFile);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool rejected = false;
                try { damaged.Record([new("headset", null, readAt, null)], readAt.AddDays(-30)); }
                catch (System.Text.Json.JsonException) { rejected = true; }
                Check("a corrupt history file is preserved on every read attempt", rejected && File.ReadAllText(historyFile) == "{");
            }
        }
        finally
        {
            File.Delete(historyFile);
            File.Delete(historyFile + ".tmp");
            if (Directory.Exists(historyDir)) Directory.Delete(historyDir);
        }
        var backedUpQuiet = Settings.ImportBackup(new Settings { QuietStartMinute = 1500, QuietEndMinute = 390 }.ExportBackup());
        Check("settings backup rejects invalid quiet-hours times while keeping valid times",
            backedUpQuiet.QuietStartMinute is null && backedUpQuiet.QuietEndMinute == 390);
        Check("quiet hours include midnight and respect end boundary",
            BatteryAlertPolicy.InQuietHours(1320, 420, 0) &&
            BatteryAlertPolicy.InQuietHours(1320, 420, 1320) &&
            !BatteryAlertPolicy.InQuietHours(1320, 420, 420) &&
            !BatteryAlertPolicy.InQuietHours(null, 420, 10));
        int warnedStages = 0;
        Check("battery alerts cross 20, 10 and 5 once",
            BatteryAlertPolicy.CrossedThreshold(20, 20, ref warnedStages) == 20 &&
            BatteryAlertPolicy.CrossedThreshold(19, 20, ref warnedStages) is null &&
            BatteryAlertPolicy.CrossedThreshold(10, 20, ref warnedStages) == 10 &&
            BatteryAlertPolicy.CrossedThreshold(5, 20, ref warnedStages) == 5 &&
            BatteryAlertPolicy.CrossedThreshold(4, 20, ref warnedStages) is null);
        Check("battery alert hysteresis rearms only recovered thresholds",
            BatteryAlertPolicy.CrossedThreshold(6, 20, ref warnedStages) is null &&
            BatteryAlertPolicy.CrossedThreshold(8, 20, ref warnedStages) is null &&
            BatteryAlertPolicy.CrossedThreshold(5, 20, ref warnedStages) == 5 &&
            BatteryAlertPolicy.CrossedThreshold(13, 20, ref warnedStages) is null &&
            BatteryAlertPolicy.CrossedThreshold(10, 20, ref warnedStages) == 10);
        Check("tray color limits are independent of the notification threshold",
            new TrayBatteryState(25, false).ColorFor(30, 60) == 0xEF4444 &&
            new TrayBatteryState(55, false).ColorFor(30, 60) == 0xEAB308);
        var taskbarOptions = new TaskbarIndicatorSettings();
        var taskbar = new System.Drawing.Rectangle(0, 1040, 1920, 40);
        var weather = new System.Drawing.Rectangle(0, 1040, 148, 40);
        var crowdedRight = new System.Drawing.Rectangle(1580, 1040, 120, 40);
        var coveredBar = new System.Drawing.Rectangle(0, 1040, 1920, 40);
        var tbFree = TaskbarPlacement.Measure(taskbar, 1700, [weather], 160, 18, 4);
        var tbCrowded = TaskbarPlacement.Measure(taskbar, 1700, [weather, crowdedRight], 160, 18, 4);
        var tbCovered = TaskbarPlacement.Measure(taskbar, 1700, [coveredBar], 160, 18, 4);
        var tbRoomy = TaskbarPlacement.Measure(taskbar, 1700, [weather], 160 + 8, 18, 4);
        Check("taskbar free room: right slot beside the anchor, left slot beside the weather widget",
            tbFree.Right is { Right: 1696, Width: 160 } && tbFree.Left is { Left: 152, Width: 160 } &&
            TaskbarPlacement.Prefer(tbFree, "right") == TaskbarSide.Right &&
            TaskbarPlacement.Prefer(tbFree, "left") == TaskbarSide.Left);
        Check("taskbar crowded right side leaves only the left slot and keeps the strip size",
            tbCrowded.Right is null && tbCrowded.Left is { Right: 1576, Width: 160, Height: 18 } &&
            TaskbarPlacement.Prefer(tbCrowded, "right") == TaskbarSide.Left);
        Check("a fully covered or never-scanned taskbar never yields a position (no above-the-clock fallback)",
            tbCovered.Right is null && tbCovered.Left is null &&
            TaskbarPlacement.Prefer(tbCovered, "right") is null &&
            TaskbarPlacement.Measure(taskbar, 1700, [weather], 160, 41, 4).Right is null &&
            TaskbarPlacement.Measure(taskbar, 0, [weather], 160, 18, 4).Left is null &&
            Enum.GetNames<TaskbarSide>().SequenceEqual(["Right", "Left"]));
        Check("taskbar slots never overlap an obstacle at 100, 125 and 150 percent DPI",
            new[] { 1d, 1.25, 1.5 }.All(scale =>
            {
                int tbW = (int)(160 * scale), tbH = (int)(18 * scale), tbG = (int)Math.Ceiling(4 * scale);
                var tbObstacle = new System.Drawing.Rectangle(1200, 1040, 120, 40);
                var tbRoom = TaskbarPlacement.Measure(taskbar, 1700, [weather, tbObstacle], tbW, tbH, tbG);
                return tbRoom.Right is { } tbR && tbR.Left >= tbObstacle.Right + tbG && tbR.Right == 1700 - tbG &&
                       tbRoom.Left is { } tbL && tbL.Right <= tbObstacle.Left - tbG && tbL.Left >= weather.Right + tbG;
            }));

        long tbTick = 0;
        var tbState = new TaskbarPlacementState();
        Check("the first valid layout places immediately on the right, with no debounce",
            tbState.Observe(tbFree, tbRoomy, "right", tbTick) is { Side: TaskbarSide.Right, Changed: true } && tbState.Placed);
        Check("with no room anywhere the first placement stays unplaced and the strip is not shown",
            new TaskbarPlacementState().Observe(tbCovered, tbCovered, "right", 0) is { Side: null, Changed: false });
        Check("one verified obstruction cannot move the strip; two consecutive ones do",
            tbState.Observe(tbCrowded, tbCrowded, "right", tbTick += 2000) is { Side: TaskbarSide.Right, Changed: false } &&
            tbState.Observe(tbCrowded, tbCrowded, "right", tbTick += 2000) is { Side: TaskbarSide.Left, Changed: true });
        Check("failed scans are never reported, so they cannot reset a pending move",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "right", 0); s.Observe(tbCrowded, tbCrowded, "right", 1000); },
                s => s.Observe(tbCrowded, tbCrowded, "right", 9000).Side == TaskbarSide.Left));
        Check("a good scan in between cancels a pending move",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "right", 0); s.Observe(tbCrowded, tbCrowded, "right", 1000);
                         s.Observe(tbFree, tbRoomy, "right", 3000); },
                s => s.Observe(tbCrowded, tbCrowded, "right", 5000).Side == TaskbarSide.Right));
        Check("an unconfirmed move expires after thirty seconds instead of accumulating",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "right", 0); s.Observe(tbCrowded, tbCrowded, "right", 1000); },
                s => s.Observe(tbCrowded, tbCrowded, "right", 40_000).Side == TaskbarSide.Right));
        Check("return to the right needs spare room and three consecutive verified scans",
            tbState.Side == TaskbarSide.Left &&
            tbState.Observe(tbFree, tbCrowded, "right", tbTick += 2000).Side == TaskbarSide.Left &&
            tbState.Observe(tbFree, tbCrowded, "right", tbTick += 2000).Side == TaskbarSide.Left &&
            tbState.Observe(tbFree, tbRoomy, "right", tbTick += 2000).Side == TaskbarSide.Left &&
            tbState.Observe(tbFree, tbRoomy, "right", tbTick += 2000).Side == TaskbarSide.Left &&
            tbState.Observe(tbFree, tbRoomy, "right", tbTick += 2000).Side == TaskbarSide.Right);
        Check("a left preference never returns to the right",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "left", 0); },
                s => Enumerable.Range(1, 6).All(i => s.Observe(tbFree, tbRoomy, "left", i * 2000L).Side == TaskbarSide.Left)));
        Check("when both sides fill up the strip hides after two scans and returns after two scans",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "right", 0); },
                s => s.Observe(tbCovered, tbCovered, "right", 2000).Side == TaskbarSide.Right &&
                     s.Observe(tbCovered, tbCovered, "right", 4000).Side is null &&
                     s.Observe(tbFree, tbRoomy, "right", 6000).Side is null &&
                     s.Observe(tbFree, tbRoomy, "right", 8000).Side == TaskbarSide.Right));
        Check("changing the strip size or placement preference decides afresh",
            TbRun(s => { s.Observe(tbCrowded, tbCrowded, "right", 0); s.Invalidate(); },
                s => !s.Placed && s.Observe(tbFree, tbRoomy, "right", 2000) is { Side: TaskbarSide.Right, Changed: true }));
        static bool TbRun(Action<TaskbarPlacementState> arrange, Func<TaskbarPlacementState, bool> verify)
        {
            var subject = new TaskbarPlacementState();
            arrange(subject);
            return verify(subject);
        }
        var tbScan = TaskbarScanResult.Parse(TaskbarScanResult.Success(1700, "tray window", [weather, crowdedRight]).ToJson());
        var tbCrowdedB = TaskbarPlacement.Measure(taskbar, 1700, [weather, new System.Drawing.Rectangle(1560, 1040, 120, 40)], 160, 18, 4);
        Check("a layout that is still moving restarts the confirmation; a settled one moves the strip in two looks",
            TbRun(s => { s.Observe(tbFree, tbRoomy, "right", 0); s.Observe(tbCrowded, tbCrowded, "right", 150); },
                s => s.Pending && s.Observe(tbCrowdedB, tbCrowdedB, "right", 300).Side == TaskbarSide.Right
                     && s.Observe(tbCrowdedB, tbCrowdedB, "right", 450).Side == TaskbarSide.Left && !s.Pending));
        Check("return to the right takes three settled looks about 200 ms apart (about 0.6 s with the quick scans)",
            TbRun(s => { s.Observe(tbCrowded, tbCrowded, "right", 0); },
                s => s.Observe(tbFree, tbRoomy, "right", 200).Side == TaskbarSide.Left && s.Pending
                     && s.Observe(tbFree, tbRoomy, "right", 400).Side == TaskbarSide.Left
                     && s.Observe(tbFree, tbRoomy, "right", 600).Side == TaskbarSide.Right));
        Check("after a display change the first placement waits for two identical looks, so a half-built layout is never used",
            TbRun(s => s.Invalidate(requireSettled: true),
                s => s.Observe(tbFree, tbRoomy, "right", 0) is { Side: null, Reason: TaskbarPlacementState.WaitingSettled } && !s.Placed
                     && s.Observe(tbCrowded, tbCrowded, "right", 150) is { Side: null, Reason: TaskbarPlacementState.WaitingSettled }
                     && s.Observe(tbCrowded, tbCrowded, "right", 300) is { Side: TaskbarSide.Left, Changed: true } && s.Placed));
        Check("after a display change with no room anywhere, 'no room' is reported only for a settled layout",
            TbRun(s => s.Invalidate(requireSettled: true),
                s => s.Observe(tbCovered, tbCovered, "right", 0).Reason == TaskbarPlacementState.WaitingSettled
                     && s.Observe(tbCovered, tbCovered, "right", 150) is { Side: null, Reason: "no room on either side" }));
        // The user's taskbar of 2026-12-26: buttons from 452 to 1469, tray at 1583, 106 px free beside it, strip 114 px.
        var win11 = new System.Drawing.Rectangle(0, 1032, 1920, 48);
        var win11Buttons = new System.Drawing.Rectangle(452, 1032, 1017, 48);
        var win11Room = TaskbarPlacement.Measure(win11, 1583, [win11Buttons], 114, 18, 4);
        var win11Weather = TaskbarPlacement.Measure(win11, 1583, [new System.Drawing.Rectangle(0, 1032, 150, 48), win11Buttons], 114, 18, 4);
        var win10Room = TaskbarPlacement.Measure(win11, 1583, [new System.Drawing.Rectangle(0, 1032, 1469, 48)], 114, 18, 4);
        Check("a full right side puts the strip directly left of Start, not at the far left, also with the weather widget there",
            win11Room is { Right: null, Left: { Left: 334, Right: 448 } } && TaskbarPlacement.Prefer(win11Room, "auto") == TaskbarSide.Left
            && win11Weather.Left is { Right: 448 } && TaskbarPlacement.WidestFree(win11, 1583, [win11Buttons], 18, 4) == 444);
        Check("a taskbar aligned to the left has no place left of Start: the strip stays on the right and gets narrower",
            win10Room is { Right: null, Left: null } && TaskbarPlacement.WidestFree(win11, 1583, [new System.Drawing.Rectangle(0, 1032, 1469, 48)], 18, 4) == 106);
        // Two devices as on the real taskbar of 2026-12-26: 114 px, and 112, 106 and 90 px were free.
        var fitLevels = TaskbarFit.Levels([(51, 1), (51, 1)], [40, 76], 12);
        int[] fitWidths = fitLevels.Select(level => (int)level.Width).ToArray();
        Check("a narrower strip: closer together first, then only the lowest battery",
            fitWidths.SequenceEqual([114, 104, 49]) && fitLevels[1].Shown.SequenceEqual([0, 1]) && fitLevels[2].Shown.SequenceEqual([0])
            && TaskbarFit.Levels([(51, 1), (51, 1)], [80, 20], 12)[^1].Shown.SequenceEqual([1])
            && TaskbarFit.Levels([(51, 1), (51, 1)], [null, 90], 12)[^1].Shown.SequenceEqual([1])
            && TaskbarFit.Levels([(51, 1)], [50], 12).Select(level => level.Width).SequenceEqual([51d, 49d])
            && new[] { (112, 1), (106, 1), (90, 2), (10, 2), (150, 0) }.All(x => new TaskbarFit().Observe(x.Item1, fitWidths, 8, true) == x.Item2));
        var fitRun = new TaskbarFit();
        int[] fitSeen = new[] { 150, 112, 112, 120, 120, 120, 122, 122, 122, 90, 95, 95 }.Select(px => fitRun.Observe(px, fitWidths, 8, false)).ToArray();
        Check("the strip gets narrower after two equal looks and wider after three with spare room; a moving layout counts afresh",
            fitSeen.SequenceEqual([0, 0, 1, 1, 1, 1, 1, 1, 0, 0, 0, 2]) && !fitRun.Pending);

        byte[] cgPlug = new byte[65]; cgPlug[1] = 0xBB; cgPlug[2] = 0x01; cgPlug[3] = 0x03;     // captured: 00 BB 01 03 ...
        byte[] cgUnplug = new byte[65]; cgUnplug[1] = 0xBB; cgUnplug[2] = 0x03; cgUnplug[3] = 0x03; // captured: 00 BB 03 03 ...
        Check("Nova 5 charge announcement: exactly the two captured reports are understood, with or without the report id",
            SteelSeriesProvider.Nova5Announcement(cgPlug) == new Announcement(Charging: true) && SteelSeriesProvider.Nova5Announcement(cgUnplug) == new Announcement(Charging: false)
            && SteelSeriesProvider.Nova5Announcement(cgPlug[1..]) == new Announcement(Charging: true) && SteelSeriesProvider.Nova5Announcement(cgUnplug[1..]) == new Announcement(Charging: false)
            && SteelSeriesProvider.Nova5Announcement(new byte[] { 0x00, 0xBB, 0x02, 0x03 }) is null
            && SteelSeriesProvider.Nova5Announcement(new byte[] { 0x00, 0xBB, 0x01, 0x04 }) is null
            && SteelSeriesProvider.Nova5Announcement(new byte[] { 0x00, 0xB0, 0x01, 0x03 }) is null
            && SteelSeriesProvider.Nova5Announcement(new byte[] { 0x00, 0xBB }) is null && SteelSeriesProvider.Nova5Announcement([]) is null);
        var cgListener = new ChargeEventListener(_ => true, SteelSeriesProvider.Nova5Announcement);
        int cgRaised = 0;
        cgListener.Changed += () => cgRaised++;
        cgListener.Feed(cgPlug); cgListener.Feed(cgPlug); cgListener.Feed(new byte[] { 0x00, 0xBB, 0x02, 0x03 });
        bool cgAfterPlug = cgListener.Latest is { Charging: true } && cgRaised == 1;
        cgListener.Feed(cgUnplug);
        bool cgAfterUnplug = cgListener.Latest is { Charging: false } && cgRaised == 2;
        cgListener.Stop();
        Check("charge listener raises only when the announced state really changes, ignores unknown reports and forgets on stop",
            cgAfterPlug && cgAfterUnplug && cgListener.Latest is null && !cgListener.IsListening);
        var cgNow = DateTime.UtcNow;
        var cgRead = BatteryReading.Percentage(84, observedUtc: cgNow.AddMinutes(-2), confirmedCharging: false);
        var cgOnPlug = ChargeOverlay.Apply(cgRead, new ChargeEvent(true, cgNow.AddSeconds(-1)), cgNow);
        var cgOnUnplug = cgOnPlug is null ? null : ChargeOverlay.Apply(cgOnPlug, new ChargeEvent(false, cgNow), cgNow);
        Check("charging announced between reads flips the fresh reading with the same percentage, even when the percentage did not change",
            cgOnPlug is { Percent: 84, ConfirmedCharging: true, ChargingStateKnown: true } && !string.IsNullOrEmpty(cgOnPlug.ChargeText)
            && cgOnUnplug is { Percent: 84, ConfirmedCharging: false, ChargingStateKnown: true } && string.IsNullOrEmpty(cgOnUnplug.ChargeText)
            && cgRead.ConfirmedCharging == false);
        Check("an announcement never changes what it should not: newer real read, same state, no percentage, applied twice",
            ChargeOverlay.Apply(cgRead, new ChargeEvent(true, cgNow.AddMinutes(-3)), cgNow) is null
            && ChargeOverlay.Apply(cgRead, new ChargeEvent(false, cgNow), cgNow) is null
            && ChargeOverlay.Apply(BatteryReading.Coarse("FULL"), new ChargeEvent(true, cgNow), cgNow) is null
            && ChargeOverlay.Apply(BatteryReading.NoData("x"), new ChargeEvent(true, cgNow), cgNow) is null
            && ChargeOverlay.Apply(cgRead, null, cgNow) is null
            && cgOnPlug is not null && ChargeOverlay.Apply(cgOnPlug, new ChargeEvent(true, cgNow.AddSeconds(-1)), cgNow) is null);
        var cgEntry = new DeviceEntry { Key = "steelseries:2232", DisplayName = "Headset", Reading = cgRead, IsConnected = true, Kind = DeviceKind.Headset, Origin = "Dongle", ProviderName = "SteelSeries", HardwareId = "1038:2232", IsLive = false };
        var cgCopy = cgEntry.WithReading(cgOnPlug!);
        Check("a new entry is built for the changed reading, so old and new can still be compared",
            !ReferenceEquals(cgEntry, cgCopy) && cgEntry.Reading.ConfirmedCharging == false && cgCopy.Reading.ConfirmedCharging
            && cgCopy.Key == cgEntry.Key && cgCopy.IsConnected && cgCopy.Kind == DeviceKind.Headset && cgCopy.Origin == "Dongle" && cgCopy.HardwareId == "1038:2232");
        Check("the charge announcement is limited to the verified Nova 5 dongle and only that row",
            new SteelSeriesProvider().Latest("steelseries:2232") is null && new SteelSeriesProvider().Latest("steelseries:2253") is null
            && !new SteelSeriesProvider().IsListening);
        var cbNow = DateTime.UtcNow;
        var cbSources = new (ushort, DateTime?)[] { (0x1038, cbNow.AddSeconds(-1)) };
        Check("HID changes right after a device's own cable announcement are the cable, not a connection (same vendor, any other device id)",
            CableWindow.IsSideEffect(cbSources, "1038:2232", cbNow) && CableWindow.IsSideEffect(cbSources, "1038:2253", cbNow)
            && CableWindow.IsSideEffect(cbSources, "046D:C547, 1038:FFFF", cbNow));
        Check("a real connection is kept: other vendor, no announcement, announcement too old or in the future, empty ids",
            !CableWindow.IsSideEffect(cbSources, "046D:C547", cbNow)
            && !CableWindow.IsSideEffect(new (ushort, DateTime?)[] { (0x1038, null) }, "1038:2232", cbNow)
            && !CableWindow.IsSideEffect(new (ushort, DateTime?)[] { (0x1038, cbNow.AddSeconds(-9)) }, "1038:2232", cbNow)
            && !CableWindow.IsSideEffect(new (ushort, DateTime?)[] { (0x1038, cbNow.AddSeconds(5)) }, "1038:2232", cbNow)
            && !CableWindow.IsSideEffect(cbSources, "", cbNow) && !CableWindow.IsSideEffect(cbSources, null, cbNow)
            && !CableWindow.IsSideEffect(cbSources, "not-an-id, :", cbNow) && !CableWindow.IsSideEffect([], "1038:2232", cbNow));
        Check("repeated cable events from several sources of different vendors only cover their own vendor",
            CableWindow.IsSideEffect(new (ushort, DateTime?)[] { (0x1038, cbNow.AddSeconds(-20)), (0x046D, cbNow.AddSeconds(-2)) }, "046D:C547", cbNow)
            && !CableWindow.IsSideEffect(new (ushort, DateTime?)[] { (0x1038, cbNow.AddSeconds(-20)), (0x046D, cbNow.AddSeconds(-2)) }, "1038:2232", cbNow));
        var cbListener = new ChargeEventListener(_ => true, SteelSeriesProvider.Nova5Announcement);
        cbListener.Feed(cgPlug);
        var cbHeard = cbListener.LastHeardUtc;
        cbListener.Stop();
        Check("the announcement time survives a stopped or lost listener (so late Windows events are still explained), while the state does not",
            cbHeard is not null && cbListener.LastHeardUtc == cbHeard && cbListener.Latest is null);
        Check("the Nova 5 provider exposes its vendor and no announcement before one was heard",
            new SteelSeriesProvider() is { VendorId: 0x1038, LastAnnouncementUtc: null });
        Check("fullscreen = the foreground window covers its whole monitor: video, browser F11, borderless, 4:3 game; not a maximised or smaller window, not another monitor",
            FullscreenRule.Covers(0, 0, 1920, 1080, 0, 0, 1920, 1080) && FullscreenRule.Covers(-8, -8, 1928, 1088, 0, 0, 1920, 1080)
            && FullscreenRule.Covers(0, 0, 1280, 960, 0, 0, 1280, 960) && FullscreenRule.Covers(1920, 0, 3840, 1080, 1920, 0, 3840, 1080)
            && !FullscreenRule.Covers(-8, -8, 1928, 1040, 0, 0, 1920, 1080) && !FullscreenRule.Covers(0, 0, 1280, 960, 0, 0, 1920, 1080)
            && !FullscreenRule.Covers(0, 0, 1920, 1080, 1920, 0, 3840, 1080) && !FullscreenRule.Covers(0, 0, 0, 0, 0, 0, 0, 0));
        var cpSupported = new HashSet<string> { CompanionRule.Key(0x1038, "SteelSeries Arctis Nova 5") };
        Check("another interface of a supported product (same vendor, same device-reported product string) is not listed again; unknown products, other vendors and missing strings are",
            CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, "SteelSeries Arctis Nova 5"), (0x1038, " steelseries arctis nova 5 ") }, cpSupported)
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, "SteelSeries Arctis Nova 5"), (0x1038, "Other") }, cpSupported)
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x046D, "SteelSeries Arctis Nova 5") }, cpSupported)
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, null) }, cpSupported)
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, "") }, cpSupported)
            && !CompanionRule.IsCompanion(new (ushort, string?)[0], cpSupported) && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, "Mouse X") }, new HashSet<string>()));
        var fzNow = DateTime.UtcNow;
        var fzOld = BatteryReading.Percentage(60, observedUtc: fzNow.AddMinutes(-40), confirmedCharging: false);
        var fzPlugged = ChargeOverlay.Apply(fzOld, new ChargeEvent(true, fzNow.AddSeconds(-5)), fzNow);
        Check("a charging announcement counts even when the percentage is 40 minutes old; the percentage keeps its age and is still shown as old",
            fzPlugged is { Percent: 60, ConfirmedCharging: true } && fzPlugged.EffectiveObservedUtc == fzOld.EffectiveObservedUtc
            && fzNow - fzPlugged.EffectiveObservedUtc > PanelView.StaleAfter && ChargeFreshness.IsCurrent(fzPlugged, fzNow) && !ChargeFreshness.IsCurrent(fzOld, fzNow));
        var fzRow = PanelView.Row(new DeviceEntry { Key = "k", DisplayName = "Headset", Reading = fzPlugged!, IsConnected = true, Kind = DeviceKind.Headset }, 20, fzNow);
        var fzOldRow = PanelView.Row(new DeviceEntry { Key = "k", DisplayName = "Headset", Reading = fzOld, IsConnected = true, Kind = DeviceKind.Headset }, 20, fzNow);
        Check("the panel row keeps charging while the percentage is old, marked stale; an old reading with no announcement does not charge",
            fzRow is { IsCharging: true, IsStale: true } && fzOldRow is { IsCharging: false });
        var fzUnplugged = ChargeOverlay.Apply(fzPlugged!, new ChargeEvent(false, fzNow), fzNow);
        Check("an unplug announced long after the plug stops charging (the old 15-minute guard dropped it); an announcement expires after 12 h; a newer manual read wins",
            fzUnplugged is { ConfirmedCharging: false } && fzUnplugged.EffectiveObservedUtc == fzOld.EffectiveObservedUtc
            && ChargeFreshness.Announced(fzPlugged!, fzNow.AddHours(11)) && !ChargeFreshness.Announced(fzPlugged!, fzNow.AddHours(13))
            && ChargeOverlay.Apply(BatteryReading.Percentage(67, observedUtc: fzNow, confirmedCharging: true), new ChargeEvent(false, fzNow.AddSeconds(-5)), fzNow) is null);
        var cpKeys = CompanionRule.SupportedKeys(
            new (ushort, ushort, string?)[] { (0x1038, 0x2232, "SteelSeries Arctis Nova 5"), (0x046D, 0xC548, "USB Receiver"), (0x1038, 0x9999, "SteelSeries Arctis Nova 5") },
            (v, p) => (v == 0x1038 && p == 0x2232) || (v == 0x046D && p == 0xC548), new[] { "SteelSeries Arctis Nova 5", "Logitech G Pro" });
        Check("only a product string equal to a supported device's own model name makes a companion; a generic string such as 'USB Receiver' never hides another device",
            cpKeys.Count == 1 && cpKeys.Contains(CompanionRule.Key(0x1038, "SteelSeries Arctis Nova 5"))
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x046D, "USB Receiver") }, cpKeys)
            && !CompanionRule.IsCompanion(new (ushort, string?)[] { (0x1038, "SteelSeries Arctis Nova 5X") }, cpKeys));
        var rcCollection = new HidCollection { Path = "rc-1", Vid = 0x1038, Pid = 0x2232, UsagePage = 0xFF00, Usage = 0x01, InputLen = 65 };
        var rcMouse = new HidCollection { Path = "rc-m", Vid = 0x1038, Pid = 0x2232, UsagePage = 0x01, Usage = 0x02, InputLen = 8 };
        var rcSources = new List<ChargeFakeSource>();
        var rcListener = new ChargeEventListener(c => c.Pid == 0x2232, SteelSeriesProvider.Nova5Announcement,
            (_, feed) => { var source = new ChargeFakeSource(feed); rcSources.Add(source); return source; }, _ => false);
        rcListener.Ensure(new[] { rcMouse });
        bool rcNoMouse = rcSources.Count == 0 && !rcListener.IsListening;
        rcListener.Ensure(new[] { rcCollection }); rcListener.Ensure(new[] { rcCollection });
        rcSources[0].Feed(cgPlug);
        bool rcFirst = rcSources.Count == 1 && rcListener.IsListening && rcListener.Latest is { Charging: true };
        rcSources[0].DeviceLost = true;
        bool rcLost = !rcListener.IsListening;
        var rcHeard = rcListener.LastHeardUtc;
        rcListener.Ensure(new[] { rcCollection });
        bool rcReopened = rcSources.Count == 2 && rcSources[0].Disposed && rcListener.IsListening && rcListener.Latest is null && rcListener.LastHeardUtc == rcHeard;
        rcSources[1].Feed(cgUnplug);
        Check("passive charge listener after a reconnect: ignores mouse/keyboard collections, opens once, notices a lost device, opens again, forgets the old state, then follows the new announcements",
            rcNoMouse && rcFirst && rcLost && rcReopened && rcListener.Latest is { Charging: false });
        // --- Nova 5: percentage and on/off announced by the headset (captures of 2026-12-09) ---
        static byte[] Nv(byte kind, byte value, byte third) { var r = new byte[65]; r[1] = kind; r[2] = value; r[3] = third; return r; }
        Check("Nova 5 announcements: percentage B7 and power B9 as captured; other kinds, values out of range and other third bytes are ignored",
            SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x61, 0x03)) == new Announcement(Percent: 97)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x60, 0x02)) == new Announcement(Percent: 96)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x64, 0x03)) == new Announcement(Percent: 100)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB9, 0x02, 0x02)) == new Announcement(On: false)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB9, 0x03, 0x03)) == new Announcement(On: true)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB9, 0x03, 0x02)) == new Announcement(On: true)
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x65, 0x03)) is null && SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x00, 0x03)) is null
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB9, 0x01, 0x03)) is null && SteelSeriesProvider.Nova5Announcement(Nv(0xB7, 0x61, 0x00)) is null
            && SteelSeriesProvider.Nova5Announcement(Nv(0xB0, 0x03, 0x03)) is null);
        var nvNow = DateTime.UtcNow;
        DeviceEntry NvRow(BatteryReading r, bool on = true) => new() { Key = "steelseries:2232", DisplayName = "Headset", HardwareId = "1038:2232", Reading = r, IsConnected = on, Kind = DeviceKind.Headset };
        var nvRead = NvRow(BatteryReading.Percentage(97, observedUtc: nvNow.AddMinutes(-20), confirmedCharging: false));
        var nvPlug = new ChargeEvent(true, nvNow.AddMinutes(-10));
        var nv98 = AnnouncementOverlay.Apply(nvRead, new(nvPlug, new LevelEvent(98, nvNow.AddMinutes(-5)), null), nvNow, out bool nvP1);
        var nv100 = AnnouncementOverlay.Apply(nv98!, new(nvPlug, new LevelEvent(100, nvNow), null), nvNow, out _);
        var nv99 = AnnouncementOverlay.Apply(nv100!, new(nvPlug, new LevelEvent(99, nvNow.AddSeconds(1)), null), nvNow.AddSeconds(1), out _);
        var nvOut = AnnouncementOverlay.Apply(nv99!, new(new ChargeEvent(false, nvNow.AddSeconds(2)), new LevelEvent(99, nvNow.AddSeconds(1)), null), nvNow.AddSeconds(2), out _);
        Check("percentage while charging: 98 charging, 100 fully charged, 99 stays full (no repeated notices), unplugged clears it; the age is the announcement's",
            nv98 is { Reading: { Percent: 98, ConfirmedCharging: true, IsCharging: true }, IsLive: true } && !nvP1 && nv98.Reading.EffectiveObservedUtc == nvNow.AddMinutes(-5)
            && nv100 is { Reading: { Percent: 100, ConfirmedCharging: false, ChargingStateKnown: true } } && nv100.Reading.ChargeText == L.T("carga completa", "fully charged")
            && nv99 is { Reading: { Percent: 99, ConfirmedCharging: false } } && nv99.Reading.ChargeText == L.T("carga completa", "fully charged")
            && nvOut is { Reading: { Percent: 99, ConfirmedCharging: false, ChargeText: null } });
        Check("an announced percentage never replaces a newer real read, and is applied only once",
            AnnouncementOverlay.Apply(NvRow(BatteryReading.Percentage(90, observedUtc: nvNow, confirmedCharging: true)), new(nvPlug, new LevelEvent(98, nvNow.AddSeconds(-1)), null), nvNow, out _) is null
            && AnnouncementOverlay.Apply(nv98!, new(nvPlug, new LevelEvent(98, nvNow.AddMinutes(-5)), null), nvNow, out _) is null);
        var nvOffAt = new PowerEvent(false, nvNow);
        var nvOffRow = AnnouncementOverlay.Apply(nv98!, new(nvPlug, null, nvOffAt), nvNow.AddSeconds(1.6), out bool nvP2);
        Check("switched off: applied only after 1.5 s, a dropout that came back leaves the row alone, a newer read wins",
            AnnouncementOverlay.Apply(nv98!, new(nvPlug, null, nvOffAt), nvNow.AddSeconds(1), out _) is null
            && nvOffRow is { IsConnected: false, Reading.Status: ReadingStatus.Disconnected } && nvP2
            && AnnouncementOverlay.Apply(nv98!, new(nvPlug, null, new PowerEvent(true, nvNow.AddSeconds(1))), nvNow.AddSeconds(3), out _) is null
            && AnnouncementOverlay.Apply(NvRow(BatteryReading.Percentage(90, observedUtc: nvNow.AddSeconds(1))), new(null, null, nvOffAt), nvNow.AddSeconds(5), out _) is null
            && AnnouncementOverlay.Apply(nvOffRow, new(nvPlug, null, nvOffAt), nvNow.AddSeconds(9), out _) is null);
        var nvOnAt = new PowerEvent(true, nvNow.AddSeconds(20));
        var nvBack = AnnouncementOverlay.Apply(nvOffRow!, new(new ChargeEvent(false, nvNow.AddSeconds(20.1)), new LevelEvent(96, nvNow.AddSeconds(20.2)), nvOnAt), nvNow.AddSeconds(20.3), out bool nvP3);
        Check("switched on: comes back at once with the announced percentage; without one it waits 1.5 s and then shows no value; an unplugged receiver is not revived",
            nvBack is { IsConnected: true, Reading: { Percent: 96, ConfirmedCharging: false, ChargingStateKnown: true } } && nvP3
            && AnnouncementOverlay.Apply(nvOffRow!, new(null, new LevelEvent(98, nvNow.AddMinutes(-5)), nvOnAt), nvNow.AddSeconds(21), out _) is null
            && AnnouncementOverlay.Apply(nvOffRow!, new(null, new LevelEvent(98, nvNow.AddMinutes(-5)), nvOnAt), nvNow.AddSeconds(22), out _) is { IsConnected: true, Reading.Status: ReadingStatus.NoData }
            && AnnouncementOverlay.Apply(NvRow(BatteryReading.Disconnected("x"), on: false), new(nvPlug, new LevelEvent(98, nvNow.AddMinutes(1)), null), nvNow.AddMinutes(2), out _) is null);
        Action<byte[]>? nvFeed = null;
        var nvProvider = new SteelSeriesProvider((_, feed) => { nvFeed = feed; return new ChargeFakeSource(feed); }, _ => false);
        using (var nvService = new ReadingService(ProviderRegistry.ForTest(nvProvider), new ReadingCache { Persist = false }, new Settings()))
        {
            int nvRaised = 0;
            nvService.LiveValueChanged += () => Interlocked.Increment(ref nvRaised);
            nvProvider.EnsureListening(new[] { rcCollection });
            var nvState = new RefreshResult { Devices = new[] { NvRow(BatteryReading.Percentage(96, observedUtc: DateTime.UtcNow.AddMinutes(-1), confirmedCharging: false)) } };
            int nvSent = HidRequest.Sent;
            void NvLive(params byte[][] reports)
            {
                foreach (var r in reports) nvFeed!(r);
                nvState = nvService.RefreshLive(nvState, passive: true, bluetooth: false)!;
            }
            NvLive(Nv(0xBB, 0x01, 0x03));
            bool nvCharging = nvState.Devices[0].Reading is { Percent: 96, ConfirmedCharging: true } && nvState.PowerChanged.Count == 0
                && nvService.IsCableSideEffect("1038:2230");
            var nvSeen = new List<int?>();
            foreach (byte level in new byte[] { 0x61, 0x62, 0x63, 0x64 }) { NvLive(Nv(0xB7, level, 0x03)); nvSeen.Add(nvState.Devices[0].Reading.Percent); }
            int nvSettledLooks = 0;
            var nvTwice = new ChargeEventListener(_ => true, SteelSeriesProvider.Nova5Announcement);
            nvTwice.Changed += () => { if (DateTime.UtcNow - nvTwice.Announced!.Value.Power!.Value.SinceUtc >= AnnouncementOverlay.PowerSettle) Interlocked.Increment(ref nvSettledLooks); };
            nvTwice.Feed(Nv(0xB9, 0x02, 0x02));
            Thread.Sleep(300);
            nvTwice.Feed(Nv(0xB9, 0x02, 0x02));
            NvLive(Nv(0xB9, 0x02, 0x02));
            bool nvStillThere = nvState.Devices[0].IsConnected;
            Thread.Sleep(1700); // the listener's own one-shot has fired by now
            Check("\"off\" sent twice within a second is still looked at once it settled",
                SpinWait.SpinUntil(() => Volatile.Read(ref nvSettledLooks) == 1, 1000));
            int nvRaisedAfterOff = Volatile.Read(ref nvRaised);
            NvLive();
            bool nvGone = !nvState.Devices[0].IsConnected && nvState.PowerChanged.Contains("steelseries:2232");
            NvLive(Nv(0xB9, 0x03, 0x03), Nv(0xBB, 0x03, 0x03), Nv(0xB7, 0x61, 0x03));
            Check("the 2026-12-09 captures replayed through the service: charging, 97-100 %, off, on again at 97 %; nothing is sent to the headset",
                nvCharging && nvSeen.SequenceEqual(new int?[] { 97, 98, 99, 100 }) && nvStillThere && nvGone && nvRaisedAfterOff >= 7
                && nvState.Devices[0] is { IsConnected: true, IsLive: true, Reading: { Percent: 97, ConfirmedCharging: false } } && nvState.PowerChanged.Count == 1
                && nvState.Devices[0].Cache?.Percent == 97 && HidRequest.Sent == nvSent);
        }
        var trNow = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        var trProvider = new TimedFakeProvider();
        var trSettings = new Settings();
        using (var trService = new ReadingService(ProviderRegistry.ForTest(trProvider), new ReadingCache { Persist = false }, trSettings))
        {
            var trFive = TimeSpan.FromMinutes(5);
            trService.RememberForTest([rcCollection]);
            var trState = new RefreshResult { Devices = [TimedFakeProvider.Row(BatteryReading.Percentage(94))], WhenUtc = trNow.AddHours(-2) };
            trProvider.Next = BatteryReading.Percentage(91);
            var trFresh = trService.ReadKnown(trState, trFive, trNow);
            Check("timed reading: a value stuck at 94 % for two hours becomes 91 % without Refresh, with one question",
                trFresh is { Devices: [{ Reading.Percent: 91, Cache.Percent: 91 }] } && trFresh.WhenUtc == trNow && trProvider.Calls == 1);
            trProvider.Next = BatteryReading.NoData("asleep");
            var trAsked = new List<int>();
            bool trKept = true;
            for (int minute = 5; minute <= 60; minute += 5)
            {
                int trBefore = trProvider.Calls;
                trKept &= trService.ReadKnown(trFresh!, trFive, trNow.AddMinutes(minute)) is null;
                if (trProvider.Calls > trBefore) trAsked.Add(minute);
            }
            Check("timed reading: a sleeping device keeps its row and is asked less often, at most 15 minutes apart",
                trKept && trAsked.SequenceEqual([5, 15, 30, 45, 60]));
            trProvider.Next = BatteryReading.Percentage(90);
            bool trBack = trService.ReadKnown(trFresh!, trFive, trNow.AddMinutes(75)) is { Devices: [{ Reading.Percent: 90 }] }
                && trService.ReadKnown(trFresh!, trFive, trNow.AddMinutes(80)) is not null;
            int trCalls = trProvider.Calls;
            var trOff = new RefreshResult { Devices = [TimedFakeProvider.Row(BatteryReading.Disconnected("off"), connected: false)] };
            bool trSkipsOff = trService.ReadKnown(trOff, trFive, trNow.AddMinutes(85)) is null && trProvider.Calls == trCalls;
            trSettings.ListenOnly = true;
            Check("timed reading: normal pace returns with the first answer; a disconnected device and \"listen only\" get no question",
                trBack && trSkipsOff && trService.ReadKnown(trFresh!, trFive, trNow.AddMinutes(90)) is null && trProvider.Calls == trCalls);
        }

        // --- a mouse that slept through the question is asked again when the pointer moves (2026-12-22) ---
        var wkProvider = new TimedFakeProvider { Kind = DeviceKind.Mouse };
        var wkSettings = new Settings();
        using (var wkService = new ReadingService(ProviderRegistry.ForTest(wkProvider), new ReadingCache { Persist = false }, wkSettings))
        {
            var wkFive = TimeSpan.FromMinutes(5);
            RefreshResult Rows(BatteryReading reading, DeviceKind kind) => new() { WhenUtc = trNow, Devices = [TimedFakeProvider.Row(reading, kind: kind, cached: 55)] };
            var wkAwake = Rows(BatteryReading.Percentage(55), DeviceKind.Mouse);
            Check("wake: nobody waits while the mouse answered", !wkService.HasSilentMouse(wkAwake)
                && wkService.ReadKnown(wkAwake, wkFive, trNow, onlySilentMice: true) is null && wkProvider.Calls == 0);
            var wkAtStart = Rows(BatteryReading.NoData("asleep"), DeviceKind.Mouse);
            wkProvider.Next = BatteryReading.Percentage(54);
            Check("wake: a mouse asleep when Ohm started is read at the first movement, with one question",
                wkService.HasSilentMouse(wkAtStart) && !wkService.HasSilentMouse(Rows(BatteryReading.NoData("off"), DeviceKind.Headset))
                && wkService.ReadKnown(wkAtStart, wkFive, trNow, onlySilentMice: true) is { Devices: [{ Reading.Percent: 54 }] } wkRead
                && !wkService.HasSilentMouse(wkRead) && wkProvider.Calls == 1);
            wkProvider.Next = BatteryReading.NoData("asleep");
            wkService.ReadKnown(wkAwake, wkFive, trNow);
            bool wkWaits = wkService.HasSilentMouse(wkAwake);
            wkProvider.Next = BatteryReading.Percentage(53);
            Check("wake: after a silent timed reading the movement does not wait for the 15 minutes",
                wkWaits && wkService.ReadKnown(wkAwake, wkFive, trNow.AddSeconds(5), onlySilentMice: true) is { Devices: [{ Reading.Percent: 53 }] }
                && !wkService.HasSilentMouse(wkAwake) && wkProvider.Calls == 3);
            wkSettings.ListenOnly = true;
            Check("wake: listen only never asks", !wkService.HasSilentMouse(wkAtStart)
                && wkService.ReadKnown(wkAtStart, wkFive, trNow, onlySilentMice: true) is null && wkProvider.Calls == 3);
        }
        var wake = new WakeRead();
        Check("wake: a pointer that rests, or the first look, asks nothing",
            !wake.ShouldRead((1, 1), true, trNow) && !wake.ShouldRead((1, 1), true, trNow.AddSeconds(1)));
        Check("wake: movement during a game asks nothing and uses up no attempt",
            !wake.ShouldRead((2, 1), false, trNow.AddSeconds(2)) && wake.ShouldRead((3, 1), true, trNow.AddSeconds(3)));
        var wkAsked = new List<int>();
        for (int second = 4; second <= 3600; second++) if (wake.ShouldRead((second, 2), true, trNow.AddSeconds(second))) wkAsked.Add(second);
        Check("wake: another pointer moving for an hour causes few questions, ever further apart",
            wkAsked.SequenceEqual([33, 93, 213, 453, 933, 1833, 2733]));
        wake.Reset();
        Check("wake: after an answer the next silence starts over", !wake.ShouldRead((1, 1), true, trNow.AddSeconds(3601)) && wake.ShouldRead((2, 1), true, trNow.AddSeconds(3602)));
        var nvRepeat = new ChargeEventListener(_ => true, SteelSeriesProvider.Nova5Announcement);
        nvRepeat.Feed(cgUnplug);
        var nvFirstUnplug = nvRepeat.Latest!.Value.SinceUtc;
        Thread.Sleep(30);
        nvRepeat.Feed(cgUnplug);
        var nvReadBetween = BatteryReading.Percentage(80, observedUtc: nvFirstUnplug.AddMilliseconds(5), confirmedCharging: true);
        Check("an unplug is not lost when the previous announcement was also an unplug and a read in between said charging",
            ChargeOverlay.Apply(nvReadBetween, nvRepeat.Latest, DateTime.UtcNow) is { ConfirmedCharging: false });
        var nvBurst = new ChargeEventListener(_ => true, SteelSeriesProvider.Nova5Announcement);
        nvBurst.Feed(Nv(0xB9, 0x03, 0x03)); nvBurst.Feed(cgUnplug);
        Check("the charging state repeated right after switching on is not a cable event", nvBurst.LastHeardUtc is null && nvBurst.Latest is { Charging: false });
        Check("after fullscreen the strip waits for one fresh layout, never longer than 1.5 s, and never when it was not hidden by fullscreen",
            StripShowGate.MustWaitForLayout(1000, 900, 1100) && !StripShowGate.MustWaitForLayout(1000, 1050, 1100)
            && !StripShowGate.MustWaitForLayout(1000, 900, 2501) && StripShowGate.MustWaitForLayout(1000, 900, 2500)
            && !StripShowGate.MustWaitForLayout(0, 0, 5000));
        Check("a UI Automation scan survives the helper-process JSON round trip and failures are never valid layouts",
            tbScan is { IsValid: true, Anchor: 1700, Source: "tray window" } &&
            tbScan.Rectangles().SequenceEqual([weather, crowdedRight]) &&
            TaskbarScanResult.Parse(TaskbarScanResult.Failed("tray anchor not found").ToJson()) is { IsValid: false, Failure: "tray anchor not found" } &&
            TaskbarScanResult.Parse("") is null && TaskbarScanResult.Parse("not json") is null &&
            !TaskbarScanResult.Success(0, "x", [weather]).IsValid);
        var tbPol = new TaskbarRaisePolicy();
        bool tbTen = Enumerable.Range(0, 10).All(i => tbPol.TryRaise(i * 200L, false, out _));
        bool tbEleventh = !tbPol.TryRaise(2000, false, out bool tbCooldown) && tbCooldown;
        bool tbPaused = !tbPol.TryRaise(3000, false, out _) && !tbPol.TryRaise(5999, false, out _);
        Check("real contention (raises with no foreground event): 120 ms spacing, 4 s pause after ten in ten seconds, then resume",
            tbTen && tbEleventh && tbPaused && tbPol.TryRaise(6000, false, out _)
            && new Func<bool>(() => { var p = new TaskbarRaisePolicy(); return p.TryRaise(0, false, out _) && !p.TryRaise(100, false, out _) && p.TryRaise(120, false, out _); })()
            && TaskbarRaisePolicy.SettleOffsetsMs.Zip(TaskbarRaisePolicy.SettleOffsetsMs.Skip(1), (a, b) => a < b).All(ok => ok)
            && TaskbarRaisePolicy.SettleOffsetsMs[^1] <= 1000);
        var tbUser = new TaskbarRaisePolicy();
        Check("twenty quick panel open/close cycles (two event-driven raises each, 400 ms apart) are never blocked",
            Enumerable.Range(0, 20).All(i => tbUser.TryRaise(i * 400L, true, out _) && tbUser.TryRaise(i * 400L + 130, true, out _)));
        string[] mustBeTurkish = ["read 2 dk önce", "live · eşik: %20", "range", "Windows language", "New devices · 3", "Restart and update to 0.2.8", "level out of range (120)",
            "headset off or far from the receiver; turn it on and refresh", "Receiving data from 2 devices", "Device 2", "Xbox Controller"];
        Check("texts that used to stay in English are translated to Turkish", mustBeTurkish.All(text => Turkish.Of(text) != text)
            && Turkish.Of("read 2 dk önce") == "2 dk önce okundu" && Turkish.Of("read şimdi") == "şimdi okundu");
        var uiBefore = System.Globalization.CultureInfo.CurrentUICulture;
        string Auto(string culture) { System.Globalization.CultureInfo.CurrentUICulture = new(culture); return L.Resolve("auto"); }
        bool follows = Auto("tr-TR") == "tr" && Auto("en-US") == "en" && Auto("pt-BR") == "pt" && Auto("fr-FR") == "fr" && Auto("es-ES") == "es" && Auto("es-MX") == "es" && Auto("ru-RU") == "ru" && Auto("zh-TW") == "zh-TW"
            && Auto("de-DE") == "en" && L.Resolve("tr") == "tr" && new Settings().Language == "auto";
        System.Globalization.CultureInfo.CurrentUICulture = uiBefore;
        Check("a new installation follows the language of Windows, uses English when there is no translation, and a chosen language wins", follows);
        Check("screenshot tools are not fullscreen programs, games and browsers are not screenshot tools",
            CaptureTools.Contains("SnippingTool") && CaptureTools.Contains("sharex") && !CaptureTools.Contains("brave") && !CaptureTools.Contains(""));
        var tbTwice = new TaskbarRaisePolicy();
        Check("a click that raises the taskbar twice within milliseconds gets both raises, without the 120 ms spacing",
            tbTwice.TryRaise(1000, true, out _) && tbTwice.TryRaise(1003, true, out _) && !tbTwice.TryRaise(1010, false, out _));
        var tbMixed = new TaskbarRaisePolicy();
        Check("an unexplained-contention pause never blocks the raise for a real click",
            Enumerable.Range(0, 10).All(i => tbMixed.TryRaise(i * 200L, false, out _))
            && !tbMixed.TryRaise(2000, false, out bool tbMixedCooldown) && tbMixedCooldown
            && !tbMixed.TryRaise(2300, false, out _) && tbMixed.TryRaise(2300, true, out _));
        var tbFlood = new TaskbarRaisePolicy();
        Check("event-driven raises are still capped (60 in 10 s, then a 1 s pause, then resume)",
            Enumerable.Range(0, 60).All(i => tbFlood.TryRaise(i * 150L, true, out _))
            && !tbFlood.TryRaise(9000, true, out bool tbFloodCooldown) && tbFloodCooldown
            && !tbFlood.TryRaise(9500, true, out _) && tbFlood.TryRaise(10001, true, out _));
        // Explorer raising the taskbar every 10 ms for 16 s, as in the user's drag of 2026-12-26.
        var tbDrag = new TaskbarRaisePolicy();
        int tbDragRaises = Enumerable.Range(0, 1600).Count(i => tbDrag.IsDragging(i * 10L, true) && tbDrag.TryRaiseInDrag());
        Check("dragging a tray icon: after 3 raises the strip stays hidden instead of flickering, and the other counts stay untouched",
            tbDragRaises == 3 && Enumerable.Range(0, 10).All(i => tbDrag.TryRaise(20_000 + i * 200L, false, out _)));
        Check("the next drag or click starts counting afresh, a short slip of the button does not",
            tbDrag.IsDragging(20_000, true) && tbDrag.TryRaiseInDrag() && tbDrag.TryRaiseInDrag() && tbDrag.TryRaiseInDrag() && !tbDrag.TryRaiseInDrag()
            && tbDrag.IsDragging(20_200, true) && !tbDrag.TryRaiseInDrag());
        var tbDrop = new TaskbarRaisePolicy();
        Check("the drag rules end 0.3 s after the mouse button is let go",
            !tbDrop.IsDragging(1000, false) && tbDrop.IsDragging(1000, true) && tbDrop.IsDragging(1299, false) && !tbDrop.IsDragging(1300, false));
        Check("a raise belongs to an event only within 1.5 s of it, and never when there was no event",
            !TaskbarRaisePolicy.IsEventDriven(1000, 0) && TaskbarRaisePolicy.IsEventDriven(2000, 1000)
            && TaskbarRaisePolicy.IsEventDriven(2500, 1000) && !TaskbarRaisePolicy.IsEventDriven(2501, 1000));
        Check("memory probe reports working set, private bytes and managed heap separately",
            MemoryProbe.Describe() is { } tbMemory && tbMemory.StartsWith("Memory: workingSet=") && tbMemory.Contains(", private=")
            && tbMemory.Contains(", managedHeap=") && tbMemory.Contains("handles="));
        Check("taskbar log export keeps 'Taskbar ' and 'Memory:' lines and nothing else",
            Log.IsTaskbarLine("2026-11-30 13:49:55  Taskbar side none → Right: x") && Log.IsTaskbarLine("2026-11-30 13:49:55  Memory: workingSet=1 MB")
            && !Log.IsTaskbarLine("2026-11-30 13:49:55  Memory used") && !Log.IsTaskbarLine("2026-11-30 13:49:55  Battery: x") && !Log.IsTaskbarLine("short")
            && MemoryProbe.Describe("strip created; strip=on").Contains(", ctx=strip created; strip=on."));
        Check("missing taskbar setting is disabled across settings deserialization",
            !System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!.TaskbarIndicator.Enabled &&
            !System.Text.Json.JsonSerializer.Deserialize<Settings>("""{"taskbarIndicator":{}}""")!.TaskbarIndicator.Enabled);
        Check("taskbar geometry stays anchored at 100, 125 and 150 percent DPI",
            new[] { 1d, 1.25, 1.5 }.All(scale =>
                TaskbarPlacement.Measure(taskbar, 1700, [weather], (int)(160 * scale), (int)(18 * scale),
                    (int)Math.Ceiling(4 * scale)) is { Right: { } tbPosition } &&
                tbPosition.Right == 1700 - (int)Math.Ceiling(4 * scale)));
        Check("taskbar fullscreen hiding is on by default and the side preference and a saved choice round-trip",
            taskbarOptions.HideInFullscreen &&
            !Settings.ImportBackup(new Settings { TaskbarIndicator = new() { Enabled = true, HideInFullscreen = false } }.ExportBackup()).TaskbarIndicator.HideInFullscreen &&
            System.Text.Json.JsonSerializer.Deserialize<Settings>("""{"taskbarIndicator":{}}""")!.TaskbarIndicator.HideInFullscreen &&
            Settings.ImportBackup(new Settings { TaskbarIndicator = new() { Enabled = true, Placement = "left", HideInFullscreen = true } }.ExportBackup())
                .TaskbarIndicator is { Enabled: true, Placement: "left", HideInFullscreen: true });
        Check("the taskbar indicator requires opt-in even when legacy settings enabled the overlay",
            !taskbarOptions.Enabled &&
            !System.Text.Json.JsonSerializer.Deserialize<TaskbarIndicatorSettings>("""{"Enabled":true}""")!.Enabled &&
            !System.Text.Json.JsonSerializer.Deserialize<TaskbarIndicatorSettings>("""{"NotificationAreaEnabled":true}""")!.Enabled &&
            System.Text.Json.JsonSerializer.Deserialize<TaskbarIndicatorSettings>(
                System.Text.Json.JsonSerializer.Serialize(new TaskbarIndicatorSettings { Enabled = true }))!.Enabled);
        string migrationRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var previousProfile = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(migrationRoot, "Joule"));
            string migratedProfile = System.IO.Path.Combine(migrationRoot, "Ohm");
            System.IO.File.WriteAllText(System.IO.Path.Combine(previousProfile.FullName, "settings.json"),
                """{"language":"tr","taskbarIndicator":{"TaskbarStripEnabled":true,"IconSize":20}}""");
            AppPaths.CopyPreviousProfile(migrationRoot, migratedProfile);
            string migratedFile = System.IO.Path.Combine(migratedProfile, "settings.json");
            var migrated = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(migratedFile));
            Check("legacy migration retains appearance preferences without enabling the taskbar strip",
                migrated is { Language: "tr", TaskbarIndicator: { Enabled: false, IconSize: 20 } });
            const string explicitOptIn = """{"taskbarIndicator":{"TaskbarStripEnabled":true}}""";
            System.IO.File.WriteAllText(migratedFile, explicitOptIn);
            AppPaths.CopyPreviousProfile(migrationRoot, migratedProfile);
            Check("legacy migration never overrides a saved Ohm choice",
                System.IO.File.ReadAllText(migratedFile) == explicitOptIn);
        }
        finally { if (System.IO.Directory.Exists(migrationRoot)) System.IO.Directory.Delete(migrationRoot, recursive: true); }

        DeviceEntry BarDevice(string key, BatteryReading reading, bool connected = true) =>
            new() { Key = key, DisplayName = key, Kind = DeviceKind.Headset, Reading = reading, IsConnected = connected };
        var barDevices = new[]
        {
            BarDevice("low", BatteryReading.Percentage(10, observedUtc: readAt)),
            BarDevice("charging", BatteryReading.Percentage(65, observedUtc: readAt, confirmedCharging: true)),
            BarDevice("missing", BatteryReading.NoData()),
            BarDevice("inactive", BatteryReading.Percentage(55, observedUtc: readAt), connected: false),
            BarDevice("unsupported", BatteryReading.Unsupported),
        };
        var bar = TaskbarIndicator.Select(barDevices, taskbarOptions, 20, readAt);
        Check("taskbar renders low and charging with distinct kind numbers",
            bar is [{ Low: true, Number: 1 }, { Charging: true, Number: 2 }]);
        Check("taskbar retains connected devices when their known percentages age",
            TaskbarIndicator.Select(barDevices, taskbarOptions, 20, readAt.AddHours(1)) is
                [{ Key: "low", Percent: 10, Inactive: true }, { Key: "charging", Percent: 65, Inactive: true, Charging: false }]);
        var taskbarReadError = BarDevice("failed", BatteryReading.Error("receiver temporarily unavailable"));
        taskbarReadError.Cache = new CachedReading { Percent = 42, TimestampUtc = readAt.AddMinutes(-3) };
        Check("taskbar keeps a connected device's cached percentage after a provider error",
            TaskbarIndicator.Select([taskbarReadError], taskbarOptions, 20, readAt) is
                [{ Percent: 42, Inactive: true, Charging: false }]);
        taskbarOptions.ShowUnknown = true;
        taskbarOptions.ShowInactive = true;
        taskbarOptions.Order = ["missing", "inactive", "low"];
        taskbarOptions.MaximumDevices = 2;
        bar = TaskbarIndicator.Select(barDevices, taskbarOptions, 20, readAt);
        Check("taskbar ordering, limit, missing value and inactive state",
            bar is [{ Key: "missing", Percent: null }, { Key: "inactive", Inactive: true, Percent: 55 }]);
        taskbarOptions.PinnedOnly = true;
        taskbarOptions.Pinned.UnionWith(["LOW", "charging"]);
        taskbarOptions.Hidden.Add("charging");
        taskbarOptions.UseLowColor = false;
        bar = TaskbarIndicator.Select(barDevices, taskbarOptions, 20, readAt);
        Check("taskbar pin, visibility and threshold color preferences",
            bar is [{ Key: "low", Low: false, Number: 0 }]);
        var preferences = new Settings();
        preferences.DevicePreferences["charging"] = new DevicePreferences { Name = "Work mouse", Category = DeviceKind.Mouse, Pinned = true };
        preferences.DevicePreferences["low"] = new DevicePreferences { Hidden = true };
        var customRows = PanelView.MainRows(barDevices, 20, readAt, preferences);
        Check("device customization changes display without mutating provider entries",
            customRows is [{ Key: "charging", Name: "Work mouse", Kind: DeviceKind.Mouse }] &&
            barDevices[1].DisplayName == "charging" && barDevices[1].Kind == DeviceKind.Headset);
        var containerId = Guid.NewGuid();
        Check("HID grouping uses hardware container, never VID and PID alone",
            new HidCollection { Path = "a", ContainerId = containerId }.PhysicalKey ==
                new HidCollection { Path = "b", ContainerId = containerId }.PhysicalKey &&
            new HidCollection { Path = "a", Vid = 1, Pid = 2 }.PhysicalKey !=
                new HidCollection { Path = "b", Vid = 1, Pid = 2 }.PhysicalKey);
        DeviceEntry TrayDevice(BatteryReading reading, bool connected = true) =>
            new() { Key = "tray-test", DisplayName = "Tray test", Reading = reading, IsConnected = connected };
        DeviceEntry Level(int percent) => TrayDevice(BatteryReading.Percentage(percent, observedUtc: readAt));
        TrayBatteryState TrayState(params DeviceEntry[] devices) => TrayBatteryState.From(devices, readAt);
        Check("tray minimum controls the color",
            TrayState(Level(15), Level(80)).ColorRgb == 0xEF4444 &&
            TrayState(Level(35), Level(80)).ColorRgb == 0xEAB308 &&
            TrayState(Level(70), Level(90)).ColorRgb == 0x22C55E);
        Check("tray thresholds are inclusive at 20 and 50",
            new[] { 20, 21, 50, 51 }.Select(p => TrayState(Level(p)).ColorRgb)
                .SequenceEqual([0xEF4444, 0xEAB308, 0xEAB308, 0x22C55E]));
        var unknownTray = TrayDevice(BatteryReading.NoData());
        Check("tray preserves real zero and rejects invalid or missing readings",
            TrayState(Level(0), unknownTray).ColorRgb == 0xEF4444 &&
            TrayState(unknownTray, Level(-1), Level(101)).ColorRgb == 0xEEEEEE &&
            TrayState().ColorRgb == 0xEEEEEE);
        var chargingTrayReading = BatteryReading.Percentage(80, observedUtc: readAt,
            chargeText: L.T("carregando", "charging"));
        Check("tray charging has priority and stops when the last charger leaves",
            TrayState(Level(10), TrayDevice(chargingTrayReading)).Charging &&
            TrayState(Level(10), TrayDevice(chargingTrayReading, connected: false)) is { Charging: false, ColorRgb: 0xEF4444 });
        Check("without animation the tray still uses the lowest battery while another device charges",
            TrayState(Level(10), TrayDevice(chargingTrayReading)).StaticColor(20, 50) == 0xEF4444 &&
            new TrayBatteryState(null, true).StaticColor(20, 50) == 0x22C55E);
        Check("tray keeps the color of the lowest last-known percentage on connected devices",
            TrayState(Level(70), TrayDevice(BatteryReading.Percentage(10, observedUtc: readAt), connected: false),
                TrayDevice(BatteryReading.Percentage(35, observedUtc: readAt.AddMinutes(-17)))) is { Minimum: 35, ColorRgb: 0xEAB308 });
        var cachedTrayDevice = TrayDevice(BatteryReading.NoData());
        cachedTrayDevice.Cache = new CachedReading { Percent = 15, TimestampUtc = readAt.AddHours(-2), Charging = true };
        Check("tray uses a connected device's cached percentage without turning on charging animation",
            TrayState(Level(80), cachedTrayDevice) is { Minimum: 15, ColorRgb: 0xEF4444, Charging: false });
        Check("an old charging sample keeps its percentage but stops animating",
            TrayBatteryState.From([TrayDevice(chargingTrayReading)], readAt.AddHours(1)) is { Minimum: 80, Charging: false });
        Check("tray does not infer charging from cable, missing reports, or percent alone",
            TrayState(Level(35), TrayDevice(BatteryReading.Charging()),
                TrayDevice(BatteryReading.Percentage(40, observedUtc: readAt,
                    chargeText: L.T("carregando", "charging"), confirmedCharging: false)))
                is { Charging: false, ColorRgb: 0xEAB308 });
        var connectedLow = new DeviceEntry { Key = "battery:one", DisplayName = "Device", IsConnected = true, Reading = lowReading };
        Check("alerta: leitura sem carimbo conserva a hora original", lowReading.EffectiveObservedUtc == readAt);
        Check("alerta: leitura de ate cinco minutos vale",
            BatteryAlertPolicy.HasFreshReading(connectedLow, readAt.AddMinutes(5)));
        Check("alerta: leitura antiga nao volta depois de tela cheia",
            !BatteryAlertPolicy.HasFreshReading(connectedLow, readAt.AddMinutes(6)));
        var alerted = new HashSet<string> { connectedLow.Key, "battery:removed" };
        BatteryAlertPolicy.ForgetDisconnected(alerted, new RefreshResult { Devices = [], FatalError = "enumeration failed" });
        Check("alerta: erro de leitura nao finge desconexao", alerted.Count == 2);
        BatteryAlertPolicy.ForgetDisconnected(alerted, new RefreshResult { Devices = [connectedLow] });
        Check("alerta: desconexao libera novo aviso sem repetir o aparelho conectado", alerted.SetEquals([connectedLow.Key]));
        var previousRead = new RefreshResult { Devices = [connectedLow], WhenUtc = readAt };
        var failedRead = new RefreshResult { Devices = [], FatalError = "enumeration failed" };
        var kept = failedRead.KeepPreviousOnFailure(previousRead);
        Check("falha ao atualizar conserva os dispositivos e a hora anterior",
            kept.Devices.SequenceEqual([connectedLow]) && kept.WhenUtc == readAt && kept.FatalError == failedRead.FatalError);
        Check("primeira falha nao inventa dispositivos", ReferenceEquals(failedRead.KeepPreviousOnFailure(null), failedRead));
        Check("tela cheia: configuracoes antigas mantem avisos adiados",
            System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")?.DeferNotificationsInFullScreen == true);
        Check("tela cheia: desativar o adiamento e salvo",
            System.Text.Json.JsonSerializer.Deserialize<Settings>("""{"deferNotificationsInFullScreen":false}""")?.DeferNotificationsInFullScreen == false);
        var emptyRead = new RefreshResult { Devices = [] };
        Check("leitura bem sucedida sem aparelhos substitui a lista", ReferenceEquals(emptyRead.KeepPreviousOnFailure(previousRead), emptyRead));

        // --- DualShock 4: cabo 0x01 byte 30, Bluetooth 0x11 byte 32 (envios #142 e #143) ---
        var ds4Usb = Hex("01 7F 7C 7F 81 08 00 D4 00 00 EA C6 14 06 00 07 00 0A 00 16 00 23 21 FC 06 00 00 00 00 00 18 00 00 01 FA 81 32 17 00 80 00 00 00 00 80 00 00 00 80 00 00 00 00 80 00 00 00 80 00 00 00 00 80 00");
        Eq("dualshock4 cabo tem 64 bytes", 64, ds4Usb.Length);
        Eq("dualshock4 cabo 0x18 = 85% carregando", 85, DualShock4Provider.ParseStatus(ds4Usb)?.Percent);
        Check("dualshock4 cabo marca carregando", DualShock4Provider.ParseStatus(ds4Usb)?.State == DualSenseProvider.ChargeState.Charging);
        var ds4Bt = new byte[547];
        Hex("11 C0 00 7F 7C 7F 81 08 00 60 00 00 AF 54 12 EB FC CF 00 C1 03 BF 03 37 16 0C F1 00 00 00 00 00 08").CopyTo(ds4Bt, 0);
        Eq("dualshock4 bluetooth 0x08 = 100% (cheio para no nivel 8)", 100, DualShock4Provider.ParseStatus(ds4Bt)?.Percent);
        var ds4Full = (byte[])ds4Usb.Clone(); ds4Full[30] = 0x1A;
        Eq("dualshock4 cabo nivel 10 = 100%", 100, DualShock4Provider.ParseStatus(ds4Full)?.Percent);
        ds4Full[30] = 0x1B;
        Eq("dualshock4 cabo nivel 11 = 100% completa", 100, DualShock4Provider.ParseStatus(ds4Full)?.Percent);
        Null("dualshock4 relatorio basico do bluetooth rejeitado", DualShock4Provider.ParseStatus(WithId(new byte[547], 0x01))?.Percent);

        // --- XInput: WIRED tem de ser descartado (8BitDo reporta WIRED/FULL falso) ---
        var wired = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_WIRED, 3, 0x2DC8, 0x310A);
        Check("xinput WIRED nao vira leitura", wired.Status == ReadingStatus.NoData);
        Check("xinput WIRED sem percentual", wired.Percent is null && wired.Level is null);

        // Cabo provado pelo dongle ocioso (2DC8:301C presente): ai WIRED e' verdade.
        var wiredCable = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_WIRED, 3, 0x2DC8, 0x310A, idleDongle: true);
        Check("xinput 8BitDo WIRED + dongle ocioso = no cabo", wiredCable.Status == ReadingStatus.Charging);
        var wiredOther = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_WIRED, 3, 0x1234, 0x5678, idleDongle: true);
        Check("xinput WIRED de outro VID:PID segue descartado", wiredOther.Status == ReadingStatus.NoData);

        // Xbox no cabo: 045E:02FF, DISCONNECTED logo ao plugar e WIRED depois (medido 2026-10-11).
        var xboxPlug = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_DISCONNECTED, 0, 0x045E, 0x02FF);
        Check("xinput Xbox recem-plugado = no cabo", xboxPlug.Status == ReadingStatus.Charging && xboxPlug.Level is null);
        var xboxCable = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_WIRED, 3, 0x045E, 0x02FF);
        Check("xinput Xbox WIRED = no cabo", xboxCable.Status == ReadingStatus.Charging && xboxCable.Level is null);
        // Dongle generico se passa por Xbox 360 com fio: VID Microsoft nao basta.
        var fake360 = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_WIRED, 3, 0x045E, 0x028E);
        Check("xinput WIRED de 045E:028E segue descartado", fake360.Status == ReadingStatus.NoData);

        var alkalineFull = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_ALKALINE, 3, 0x045E, 0x0B12);
        Check("xinput alcalina FULL", alkalineFull.Status == ReadingStatus.Ok && alkalineFull.Level == "FULL");

        var nimhLow = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_NIMH, 1, 0x045E, 0x0B12);
        Check("xinput NiMH LOW", nimhLow.Status == ReadingStatus.Ok && nimhLow.Level == "LOW");

        var disconnected = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_DISCONNECTED, 0, 0, 0);
        Check("xinput DISCONNECTED sem valor", disconnected.Status == ReadingStatus.NoData && disconnected.Level is null);

        var unknown = XInputProvider.MapBattery(0xFF, 0, 0x2DC8, 0x310A);
        Check("xinput UNKNOWN sem valor", unknown.Status == ReadingStatus.NoData && unknown.Level is null);

        var badLevel = XInputProvider.MapBattery(XInputNative.BATTERY_TYPE_ALKALINE, 9, 0, 0);
        Check("xinput nivel invalido rejeitado", badLevel.Status == ReadingStatus.NoData);

        // --- Bluetooth generico: casar devnode filho com devnode raiz ---
        // O caso real do Moondrop: a bateria mora no filho do servico
        // Hands-Free AG, que se declara desconectado mesmo com o fone tocando;
        // quem sabe da conexao e' a raiz BTHENUM\DEV_<mac>. Sem casar os dois
        // o app diria "desconectado" para um aparelho ligado.
        var stampBt = new DateTime(2026, 9, 7, 16, 34, 43, DateTimeKind.Utc);
        var classico = BluetoothBatteryNodes.Merge(new[]
        {
            Bt("BTHENUM", "0A1B2C3D4E5F", "Moondrop Space Travel", null, null, connected: true, root: true),
            Bt("BTHENUM", "0A1B2C3D4E5F", "Moondrop Space Travel Hands-Free AG", 100, stampBt, connected: false, root: false),
        });
        Check("bt classico vira um dispositivo so", classico.Count == 1);
        Check("bt classico usa a conexao da raiz", classico[0].IsConnected);
        Eq("bt classico le a bateria do filho", 100, classico[0].Percent);
        Check("bt classico usa o nome da raiz", classico[0].Name == "Moondrop Space Travel");
        Check("bt classico guarda o carimbo do Windows", classico[0].UpdatedUtc == stampBt);

        var ble = BluetoothBatteryNodes.Merge(new[]
        {
            Bt("BTHLE", "a0b1c2d3e4f5", "8BitDo Ultimate 2C Wireless", 99, stampBt, connected: true, root: true),
        });
        Check("bt LE le do proprio devnode", ble.Count == 1 && ble[0].Percent == 99);
        Check("bt LE marca low energy", ble[0].IsLowEnergy);

        // Enderecos vem em caixas diferentes conforme o transporte.
        Check("endereco normalizado por caixa", BluetoothBatteryNodes.NormalizeAddress("0A1B2C3D4E5F") == "0a1b2c3d4e5f");
        Check("endereco sem separadores", BluetoothBatteryNodes.NormalizeAddress("0a:1b:2c:3d:4e:5f") == "0a1b2c3d4e5f");
        Check("nome sem sufixo de perfil", BluetoothBatteryNodes.CleanName("MCHOSE V9 PRO Hands-Free AG") == "MCHOSE V9 PRO");

        var doisValores = BluetoothBatteryNodes.Merge(new[]
        {
            Bt("BTHENUM", "aabbccddeeff", "Fone", 40, stampBt, connected: false, root: false),
            Bt("BTHENUM", "aabbccddeeff", "Fone", 55, stampBt.AddMinutes(5), connected: false, root: false),
        });
        Eq("bt fica com o carimbo mais novo", 55, doisValores[0].Percent);

        var withoutBattery = BluetoothBatteryNodes.Merge(new[]
        {
            Bt("BTHENUM", "aabbccddeeff", "Teclado", null, null, connected: true, root: true),
            Bt("BTHLE", "aabbccddeefa", "Disconnected", null, null, connected: false, root: true),
        });
        Check("connected Bluetooth device remains visible without battery data",
            withoutBattery.Count == 1 && withoutBattery[0].IsConnected && withoutBattery[0].Percent is null &&
            BluetoothPnpProvider.ToReading(withoutBattery[0]).Status == ReadingStatus.NoData);
        Check("a Bluetooth root can supply an address when the property is absent",
            BluetoothBatteryNodes.RootAddress(@"BTHENUM\Dev_AABBCCDDEEFF\9&12345") == "aabbccddeeff" &&
            BluetoothBatteryNodes.RootAddress(@"BTHENUM\Dev_AABBCCDDEEFF_extra\9&12345") is null);
        var bluetoothContainer = Guid.NewGuid();
        var bluetoothRows = new List<DeviceEntry>
        {
            new() { Key = "dualsense:demo", DisplayName = "Controller", HardwareId = "054C:0CE6",
                ContainerId = bluetoothContainer, IsConnected = true, Reading = BatteryReading.Percentage(70) },
            new() { Key = "bt:aabbccddeeff", DisplayName = "Controller", HardwareId = "AA:BB:CC:DD:EE:FF",
                ContainerId = bluetoothContainer, IsConnected = true, Reading = BluetoothPnpProvider.ToReading(withoutBattery[0]) },
            new() { Key = "bt:aabbccddeefa", DisplayName = "Controller", HardwareId = "AA:BB:CC:DD:EE:FA",
                ContainerId = Guid.NewGuid(), IsConnected = true, Reading = BluetoothPnpProvider.ToReading(withoutBattery[0]) },
        };
        ReadingService.RemoveBluetoothDuplicates(bluetoothRows);
        Check("Bluetooth placeholder deduplication uses Windows identity instead of the displayed name",
            bluetoothRows.Count == 2 && bluetoothRows.Any(d => d.Key == "bt:aabbccddeefa"));
        using (var bluetoothService = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache { Persist = false }, new Settings()))
        {
            Check("failed Bluetooth enumeration keeps its last successful inventory",
                bluetoothService.ReadBluetoothSnapshot(() => [bluetoothRows[1]]).Count == 1 &&
                bluetoothService.ReadBluetoothSnapshot(() => throw new InvalidOperationException("temporary scan problem")).Single() == bluetoothRows[1]);
            Check("a successful empty Bluetooth scan still removes disconnected devices",
                bluetoothService.ReadBluetoothSnapshot(() => []).Count == 0);
        }

        // O valor congela quando o aparelho desliga: a leitura tem de sair com
        // o carimbo do Windows, nunca com a hora do Refresh.
        var congelado = BluetoothPnpProvider.ToReading(new BluetoothBatteryDevice
        {
            Address = "a0b1c2d3e4f5", Name = "8BitDo", Percent = 99,
            UpdatedUtc = stampBt, IsConnected = false,
        });
        Check("bt desligado mantem o percentual", congelado.Percent == 99);
        Check("bt desligado usa o carimbo antigo", congelado.ObservedUtc == stampBt);
        Check("bt desligado se explica", congelado.Detail is { Length: > 0 });

        var vivo = BluetoothPnpProvider.ToReading(new BluetoothBatteryDevice
        {
            Address = "a0b1c2d3e4f5", Name = "8BitDo", Percent = 99,
            UpdatedUtc = stampBt, IsConnected = true,
        });
        Check("bt conectado nao inventa observacao", vivo.Detail is null && vivo.ObservedUtc == stampBt);
        Check("endereco formatado para diagnostico", BluetoothPnpProvider.FormatAddress("a0b1c2d3e4f5") == "A0:B1:C2:D3:E4:F5");

        // --- guarda das colecoes reservadas pelo Windows ---
        Check("mouse de sistema e' reservado", HidInventory.IsSystemReserved(0x0001, 0x0002));
        Check("teclado de sistema e' reservado", HidInventory.IsSystemReserved(0x0001, 0x0006));
        Check("colecao 0x000A liberada", !HidInventory.IsSystemReserved(0x000A, 0x0000));
        Check("colecao 0xFF00 liberada", !HidInventory.IsSystemReserved(0xFF00, 0x0002));
        Check("joystick nao e' reservado", !HidInventory.IsSystemReserved(0x0001, 0x0004));

        // --- registry: cada VID:PID vai para o provider certo ---
        var registry = ProviderRegistry.CreateDefault();
        Check("1D57:FA60 -> AttackShark", registry.Resolve(0x1D57, 0xFA60)?.Name == "AttackShark");
        Check("1D57:FA61 -> AttackShark", registry.Resolve(0x1D57, 0xFA61)?.Name == "AttackShark");
        Check("24AE:1871 -> Rapoo", registry.Resolve(0x24AE, 0x1871)?.Name == "Rapoo");
        Check("1532:057A -> BlackShark", registry.Resolve(0x1532, 0x057A)?.Name == "BlackShark");
        Check("054C:0CE6 -> DualSense", registry.Resolve(0x054C, 0x0CE6)?.Name == "DualSense");
        var edge = registry.Resolve(0x054C, 0x0DF2);
        Check("054C:0DF2 -> DualSense Edge", edge?.Name == "DualSense Edge");
        Check("DualSense Edge tem icone de controle", Known.Kind(0x054C, 0x0DF2) == DeviceKind.Gamepad);
        Check("DualSense Edge usa cache separado",
            edge?.LogicalKey(0x054C, 0x0DF2) == "dualsense:edge" &&
            registry.Resolve(0x054C, 0x0CE6)?.LogicalKey(0x054C, 0x0CE6) == "dualsense:ps5");
        Check("054C:05C4 -> DualShock 4", registry.Resolve(0x054C, 0x05C4)?.Name == "DualShock 4");
        Check("054C:09CC -> DualShock 4", registry.Resolve(0x054C, 0x09CC)?.Name == "DualShock 4");
        Check("desconhecido nao resolve", registry.Resolve(0x0951, 0x16B7) is null);
        Check("headset sem provider", registry.Resolve(0x291D, 0x385D) is null);

        // --- cache: leitura sem valor nao sobrescreve o ultimo valor bom ---
        var cache = new ReadingCache();
        var observed = DateTime.UtcNow.AddMinutes(-30);
        cache.Update("k", "Mouse", "1D57:FA60", BatteryReading.Percentage(60, observedUtc: observed));
        cache.Update("k", "Mouse", "1D57:FA60", BatteryReading.NoData("sem relatorio"));
        Check("NoData nao apaga o cache", cache.Get("k")?.Percent == 60);
        Check("cache guarda o instante do relatorio", cache.Get("k") is { } c && Math.Abs((c.TimestampUtc - observed).TotalSeconds) < 2);
        Check("idade do cache em minutos", ReadingCache.DescribeAge(TimeSpan.FromMinutes(30)) == "ha 30 min");
        Check("idade recente vira agora", ReadingCache.DescribeAge(TimeSpan.FromSeconds(3)) == "agora");

        // --- entrada da UI: valor do cache so aparece quando a leitura veio vazia ---
        var stale = new DeviceEntry
        {
            Key = "k",
            DisplayName = "Mouse",
            Reading = BatteryReading.NoData("mouse parado"),
            Cache = cache.Get("k"),
        };
        Check("NoData mostra valor do cache", stale.EffectivePercent == 60);

        var unsupported = new DeviceEntry
        {
            Key = "u",
            DisplayName = "Teclado",
            Reading = BatteryReading.Unsupported,
            Cache = cache.Get("k"),
        };
        Check("sem suporte nunca mostra valor", unsupported.EffectivePercent is null && unsupported.SortPercent is null);

        // --- lista principal do painel: plugado agora E com bateria ---
        // A regra existe para o painel mostrar so o que interessa; tudo que
        // falha aqui continua visivel, mas atras do link "mostrar outros".
        Check("entrada sem IsConnected fica fora por padrao", !stale.ShowsBattery);

        var live = new DeviceEntry
        {
            Key = "live", DisplayName = "Mouse", IsConnected = true,
            Reading = BatteryReading.Percentage(80),
        };
        Check("plugado com leitura entra na lista", live.ShowsBattery);

        var staleConnected = new DeviceEntry
        {
            Key = "k", DisplayName = "Mouse", IsConnected = true,
            Reading = BatteryReading.NoData("mouse parado"),
            Cache = cache.Get("k"),
        };
        Check("plugado com valor de cache entra na lista", staleConnected.ShowsBattery);

        var charging = new DeviceEntry
        {
            Key = "c", DisplayName = "Mouse", IsConnected = true,
            Reading = BatteryReading.Charging("no cabo"),
        };
        Check("carregando entra na lista", charging.ShowsBattery);

        var connectedNoValue = new DeviceEntry
        {
            Key = "n", DisplayName = "Mouse", IsConnected = true,
            Reading = BatteryReading.NoData("sem relatorio ainda"),
        };
        Check("plugado sem valor nenhum fica fora", !connectedNoValue.ShowsBattery);

        var ghost = new DeviceEntry
        {
            Key = "g", DisplayName = "Mouse sumido", IsConnected = false,
            Reading = BatteryReading.Disconnected("nao esta conectado agora"),
            Cache = cache.Get("k"),
        };
        Check("desconectado com cache fica fora", !ghost.ShowsBattery);
        Check("desconectado nao entra nem em outros", !ghost.ShowsAsOther);
        Check("desconectado mantem o valor no cache", ghost.EffectivePercent == 60);

        var unsupportedConnected = new DeviceEntry
        {
            Key = "u2", DisplayName = "Teclado", IsConnected = true,
            Reading = BatteryReading.Unsupported,
        };
        Check("sem suporte fica fora da lista principal", !unsupportedConnected.ShowsBattery);
        Check("sem suporte plugado aparece em outros", unsupportedConnected.ShowsAsOther);
        Check("plugado sem valor aparece em outros", connectedNoValue.ShowsAsOther);
        Check("plugado com valor nao repete em outros", !live.ShowsAsOther);

        // Motivo de "sem caminho" fala do transporte, nao do aparelho: os dois
        // resolvem-se por Bluetooth.
        Check("beco do 8BitDo cita o dongle", Known.DeadEndReason(0x2DC8, 0x310A)?.Contains("dongle") == true);
        Check("beco do 8BitDo cita o Bluetooth", Known.DeadEndReason(0x2DC8, 0x310A)?.Contains("Bluetooth") == true);
        Check("beco do V9 PRO cita o Bluetooth", Known.DeadEndReason(0x291D, 0x385D)?.Contains("Bluetooth") == true);
        Check("beco do teclado Dell registrado", Known.DeadEndReason(0x04CA, 0x00BD)?.Contains("comando") == true);

        // --- Tipo do aparelho (icone da linha) ---
        Check("bt classico de audio e' fone", Known.BluetoothKind(0x240404, "Moondrop Space Travel") == DeviceKind.Headset);
        Check("bt classico do DualSense e' controle", Known.BluetoothKind(0x2508, "DualSense Wireless Controller") == DeviceKind.Gamepad);
        Check("ble sem classe cai no nome", Known.BluetoothKind(null, "Rapoo BT Mouse") == DeviceKind.Mouse);
        Check("ble R1mouse1 e' mouse", Known.BluetoothKind(null, "R1mouse1") == DeviceKind.Mouse);
        Check("ble 8BitDo e' controle", Known.BluetoothKind(null, "8BitDo Ultimate 2C Wireless") == DeviceKind.Gamepad);
        Check("nome desconhecido e' generico", Known.BluetoothKind(null, "Desview") == DeviceKind.Generic);
        Check("Bluetooth: earbuds, speakers, phones, watches and pens have their own kind",
            Known.BluetoothKind(0x240404, "Galaxy Buds2 Pro") == DeviceKind.Earbuds && Known.BluetoothKind(null, "WF-1000XM5") == DeviceKind.Earbuds
            && Known.BluetoothKind(0x240418, "Ömer's AirPods Pro") == DeviceKind.Earbuds && Known.BluetoothKind(0x240418, "AirPods Max") == DeviceKind.Headset
            && Known.BluetoothKind(0x240404, "Tronsmart Speaker") == DeviceKind.Speaker && Known.BluetoothKind(0x240414, "JBL Flip 6") == DeviceKind.Speaker
            && Known.BluetoothKind(0x240428, "X") == DeviceKind.Speaker && Known.BluetoothKind(0x240410, "X") == DeviceKind.Microphone
            && Known.BluetoothKind(0x5A020C, "Pixel 9") == DeviceKind.Phone && Known.BluetoothKind(null, "Ömer's iPhone") == DeviceKind.Phone
            && Known.BluetoothKind(0x000704, "X") == DeviceKind.Watch && Known.BluetoothKind(null, "Galaxy Watch6 (AB12)") == DeviceKind.Watch
            && Known.BluetoothKind(0x00051C, "X") == DeviceKind.Pen && Known.BluetoothKind(null, "Surface Pen") == DeviceKind.Pen);
        Check("Bluetooth: a word inside another word does not decide the kind",
            Known.BluetoothKind(null, "Some Headphone") == DeviceKind.Headset && Known.BluetoothKind(null, "OpenRun") == DeviceKind.Generic
            && Known.BluetoothKind(0x240418, "WH-1000XM5") == DeviceKind.Headset);
        Check("every device kind has a Turkish name, and the stored numbers did not move",
            Enum.GetValues<DeviceKind>().All(kind => Turkish.Of(kind.ToString()) != kind.ToString())
            && (int)DeviceKind.Microphone == 5 && (int)DeviceKind.Earbuds == 6);
        Check("the accent color is kept when it is valid, replaced when it is not, and reset with its page",
            Settings.ImportBackup("{\"appearance\":\"solid\",\"AccentColor\":\"#4CC2FF\"}").AccentColor == "#4CC2FF"
            && Settings.ImportBackup("{\"appearance\":\"solid\",\"AccentColor\":\"windows\"}").AccentColor == "windows"
            && Settings.ImportBackup("{\"appearance\":\"solid\",\"AccentColor\":\"#12\"}").AccentColor == "default"
            && Settings.ImportBackup("{\"appearance\":\"solid\",\"AccentColor\":null}").AccentColor == "default"
            && Settings.ImportBackup("{\"appearance\":\"solid\"}").AccentColor == "default");
        var accentReset = new Settings { AccentColor = "#4CC2FF" };
        SettingsCategories.Reset(accentReset, "appearance");
        Check("resetting Appearance resets the accent color", accentReset.AccentColor == "default");
        Check("mouse com teclado de macro e' mouse", Known.KindFromUsages(new (ushort, ushort)[] { (0x01, 0x06), (0x01, 0x02) }) == DeviceKind.Mouse);
        Check("telefonia e' fone", Known.KindFromUsages(new (ushort, ushort)[] { (0x0C, 0x01), (0x0B, 0x01) }) == DeviceKind.Headset);

        // --- Linhas do painel (design v1) ---
        var now = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
        DeviceEntry Dev(string name, BatteryReading r, bool live = false, CachedReading? cache = null) =>
            new() { Key = name, DisplayName = name, Reading = r, IsConnected = true, IsLive = live, Cache = cache };

        var faixa = PanelView.Row(Dev("xbox", BatteryReading.Coarse("FULL")), 20, now);
        Check("faixa nao vira percentual", faixa.ValueKind == ValueKind.Band && faixa.BandCount == 3 && faixa.BandLabel == "Cheia");
        var baixo = PanelView.Row(Dev("shark", BatteryReading.Percentage(15), live: true), 20, now);
        Check("abaixo do limite e' alerta", baixo.IsLow && baixo.Note == "abaixo de 20%");
        var chargingHeadset = Dev("Nova 5", BatteryReading.Percentage(10, chargeText: "carregando"), live: true);
        var chargingRow = PanelView.Row(chargingHeadset, 20, now);
        Check("charging preserves low bar without warning", chargingRow.IsCharging && chargingRow.IsBelowThreshold &&
            !chargingRow.IsLow && chargingRow.Note is null && !BatteryAlertPolicy.CanWarnLow(chargingHeadset, now));
        Check("wired devices say they have no battery, a microphone is not a headset, and an unknown model is still \"not supported yet\"",
            Known.KindFromUsages(new (ushort, ushort)[] { (0x0C, 0x01), (0x0B, 0x01) }, "HyperX QuadCast 2") == DeviceKind.Microphone
            && Known.NoBatteryReason(0x03F0, 0x09AF, "HyperX QuadCast 2 Controller") is not null
            && Known.NoBatteryReason(0x1038, 0x1622, "SteelSeries Apex 3 TKL") is not null
            && Known.NoBatteryReason(0x2F4C, 0x1000, "X570-USBHID-LED") is not null
            && Known.NoBatteryReason(0x1038, 0x1234, "SteelSeries Something Wireless") is null
            && Turkish.Of("Plus 4 it found but can’t read yet. They’re under “Show others” at the bottom of the panel.").StartsWith("Pilini", StringComparison.Ordinal));
        Check("Apex 3 TKL composite HID is a keyboard",
            Known.KindFromUsages(new (ushort, ushort)[] { (1, 2), (1, 6) }, "SteelSeries Apex 3 TKL") == DeviceKind.Keyboard);
        Check("ao vivo nao mostra idade", baixo.Age is null && !baixo.IsStale);
        var missedLiveRead = PanelView.Row(Dev("Bluetooth headset", BatteryReading.Percentage(80,
            observedUtc: now.AddHours(-2), chargeText: "carregando"), live: true), 20, now);
        Check("a stopped live battery feed shows the old time and no charging animation",
            missedLiveRead is { IsStale: true, IsLive: false, IsCharging: false, Age: not null });
        Check("verde: 100% informando a carga", PanelView.Row(Dev("f", BatteryReading.Percentage(100, chargeText: "carregando")), 20, now).IsFull);
        Check("verde: 100% sem informar a carga nao", !PanelView.Row(Dev("g", BatteryReading.Percentage(100)), 20, now).IsFull && !PanelView.Row(Dev("h", BatteryReading.Percentage(99, chargeText: "carregando")), 20, now).IsFull);
        Check("abrir o painel le se passou de 1 h", PanelView.ReadOnOpen(now.AddMinutes(-61), now));
        Check("abrir o painel nao le antes de 1 h nem sem leitura", !PanelView.ReadOnOpen(now.AddMinutes(-59), now) && !PanelView.ReadOnOpen(null, now));
        Check("no limite exato nao e' alerta",!PanelView.Row(Dev("x", BatteryReading.Percentage(20)), 20, now).IsLow);
        var velho = PanelView.Row(Dev("rapoo", BatteryReading.Percentage(94, "software da Rapoo fechado", observedUtc: now.AddHours(-2))), 20, now);
        Check("sob demanda velho e' antigo", velho.IsStale && velho.Age == "há 2 h" && velho.Note == "software da Rapoo fechado");
        var recente = PanelView.Row(Dev("ds", BatteryReading.Percentage(100, observedUtc: now.AddMinutes(-3), chargeText: "carga completa")), 20, now);
        Check("sob demanda recente nao e' antigo", !recente.IsStale && recente.Age == "há 3 min" && recente.Note is null);
        Check("carga completa chega na linha", recente.ChargeText == "carga completa");
        var guardado = new CachedReading { Percent = 70, TimestampUtc = now.AddMinutes(-1) };
        var doCache = PanelView.Row(Dev("c", BatteryReading.NoData("mouse parado"), cache: guardado), 20, now);
        Check("valor do cache e' antigo mesmo recente", doCache.IsStale && doCache.Percent == 70);
        var today = PanelView.Row(Dev("d", BatteryReading.Percentage(60)), 20, now);
        Check("second line of a device says the one thing worth knowing",
            PanelView.Detail(today with { Remaining = "R" }, false) == "R"
            && PanelView.Detail(today with { Origin = "Bluetooth" }, false) == Known.OriginLabel("Bluetooth")
            && PanelView.Detail(today with { Remaining = "R" }, true) == L.T("lendo…", "reading…")
            && PanelView.Detail(chargingRow with { Remaining = null }, false) == L.T("carregando", "charging")
            && PanelView.Detail(velho, false).Contains(velho.Age!)
            && PanelView.Detail(velho with { Remaining = "R" }, false) == $"R · {velho.Age}"
            && PanelView.Detail(velho with { IsGone = true }, false).StartsWith(L.T("Desconectado", "Disconnected"), StringComparison.Ordinal)
            && PanelView.Detail(PanelView.Row(Dev("cable", BatteryReading.Charging()), 20, now), false) is { Length: > 5 } cableText && !cableText.EndsWith('.'));
        Check("cabo sem numero e' cabo", PanelView.Row(Dev("8bitdo", BatteryReading.Charging()), 20, now).ValueKind == ValueKind.Cable);

        var ordem = PanelView.MainRows(new[]
        {
            Dev("cabo", BatteryReading.Charging()),
            Dev("faixa", BatteryReading.Coarse("MEDIUM")),
            Dev("cem", BatteryReading.Percentage(100)),
            Dev("oitenta", BatteryReading.Percentage(80)),
        }, 20, now).Select(r => r.Key).ToArray();
        Check("ordem: percentual, faixa, cabo", ordem.SequenceEqual(new[] { "oitenta", "cem", "faixa", "cabo" }));

        Check("motivo sem provider e' frase", PanelView.Reason(Dev("hid", BatteryReading.Unsupported)) == "A leitura da bateria ainda não é compatível.");
        Check("motivo sem dado vira frase", PanelView.Reason(Dev("s", BatteryReading.NoData("mouse parado não transmite"))) == "Sem dado agora: mouse parado não transmite.");
        Check("idade abaixo de 45 s e' agora", PanelView.Age(TimeSpan.FromSeconds(30)) == "agora");

        // --- Logitech HID++ 2.0 ---
        var ask = LogitechProvider.BuildRequest(2, 0x00, 0, 0x10, 0x04);
        Check("logi pergunta curta", ask.SequenceEqual(B(0x10, 0x02, 0x00, 0x0D, 0x10, 0x04, 0x00)));
        Check("logi pergunta com funcao 1", LogitechProvider.BuildRequest(1, 0x08, 1)[3] == 0x1D);
        var ok = LogitechProvider.MatchReply(ask, B(0x11, 0x02, 0x00, 0x0D, 0x06, 0x00, 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        Check("logi resposta casa e traz dados", ok?.Data?[0] == 0x06);
        Check("logi erro 1.0 do receptor", LogitechProvider.MatchReply(ask, B(0x10, 0x02, 0x8F, 0x00, 0x0D, 0x09, 0x00))?.Error10 == 0x09);
        Check("logi erro 2.0 do aparelho", LogitechProvider.MatchReply(ask, B(0x11, 0x02, 0xFF, 0x00, 0x0D, 0x05, 0x00))?.Error20 == 0x05);
        Check("logi outro slot nao casa", LogitechProvider.MatchReply(ask, B(0x11, 0x03, 0x00, 0x0D, 0x06, 0x00, 0x03)) is null);
        Check("logi notificacao (swid 0) nao casa", LogitechProvider.MatchReply(ask, B(0x11, 0x02, 0x00, 0x00, 0x06, 0x00, 0x03)) is null);
        Eq("logi 1004 percentual", 64, LogitechProvider.ParseUnified(B(64, 0x04, 0x00, 0x00)).Percent);
        Check("logi 1004 carregando", LogitechProvider.ParseUnified(B(64, 0x04, 0x01, 0x00)).ChargeText == "carregando");
        Check("logi 1004 so faixa", LogitechProvider.ParseUnified(B(0, 0x02, 0x00, 0x00)).Level == "LOW");
        Check("logi 1004 sem nada", LogitechProvider.ParseUnified(B(0, 0, 0, 0)).Status == ReadingStatus.NoData);
        Eq("logi 1000 percentual", 50, LogitechProvider.ParseStatus(B(50, 30, 0x00)).Percent);
        Check("logi 1000 zero e' desconhecido", LogitechProvider.ParseStatus(B(0, 0, 0x00)).Status == ReadingStatus.NoData);
        Check("logi 1000 cheia", LogitechProvider.ParseStatus(B(100, 0, 0x03)).ChargeText == "carga completa");
        Eq("logi 1001 4.2 V = 100", 100, LogitechProvider.ParseVoltage(B(0x10, 0x68, 0x00)).Percent);
        Eq("logi 1001 3.8 V = 50", 50, LogitechProvider.ParseVoltage(B(0x0E, 0xD8, 0x00)).Percent);
        Eq("logi 1001 abaixo de 3.5 V = 0", 0, LogitechProvider.PercentFromMillivolts(3400));
        Check("logi 1001 carregando", LogitechProvider.ParseVoltage(B(0x0E, 0xD8, 0x80)).ChargeText == "carregando");
        Check("logi 1001 tensao absurda", LogitechProvider.ParseVoltage(B(0x00, 0x05, 0x00)).Status == ReadingStatus.NoData);
        Check("logi nome ganha a marca", LogitechProvider.CleanName("G305") == "Logitech G305");
        Check("logi nome nao repete a marca", LogitechProvider.CleanName("Logitech G502") == "Logitech G502");

        // --- Razer: relatorio de feature de 90 bytes ---
        var rz = RazerProvider.BuildRequest(0x1F, 0x80);
        Check("razer pergunta de bateria", rz.Length == 90 && rz[1] == 0x1F && rz[5] == 0x02 && rz[6] == 0x07 && rz[7] == 0x80);
        Check("razer crc = 02^07^80", rz[88] == (0x02 ^ 0x07 ^ 0x80));
        var rzOk = (byte[])rz.Clone(); rzOk[0] = 0x02; rzOk[9] = 0xFF; rzOk[88] = RazerProvider.Crc(rzOk);
        Check("razer resposta valida", RazerProvider.IsReplyTo(rzOk, 0x80));
        Eq("razer 255 = 100%", 100, RazerProvider.ParseLevel(rzOk));
        rzOk[9] = 128; rzOk[88] = RazerProvider.Crc(rzOk);
        Eq("razer 128 = 50%", 50, RazerProvider.ParseLevel(rzOk));
        var rzBad = (byte[])rzOk.Clone(); rzBad[10] ^= 1;
        Check("razer crc errado rejeitado", !RazerProvider.IsReplyTo(rzBad, 0x80));
        Check("razer resposta de outro comando", !RazerProvider.IsReplyTo(rzOk, 0x84));
        var rzBusy = (byte[])rz.Clone(); rzBusy[0] = 0x01;
        Null("razer ocupado nao vira valor", RazerProvider.ParseLevel(rzBusy));
        Check("razer nome sem o tipo de conexao", RazerProvider.StripLink("Razer Viper V2 Pro (Wireless)") == "Razer Viper V2 Pro");
        Check("razer nome do receptor", RazerProvider.StripLink("Razer Basilisk Ultimate Receiver") == "Razer Basilisk Ultimate");
        // --- SteelSeries: indices como os do hidapi (sem o byte do report id 0) ---
        Check("ss normaliza report id 0", SteelSeriesProvider.Normalize(B(0x00, 0xB0), B(0x00, 0xB0, 0x01, 0x40)).SequenceEqual(B(0xB0, 0x01, 0x40)));
        Check("ss mantem report id 06", SteelSeriesProvider.Normalize(B(0x06, 0x18), B(0x06, 0x18, 0x50)).Length == 3);
        Eq("ss arctis 7 percentual", 80, SteelSeriesProvider.Arctis7(B(0x06, 0x18, 80), 0x1260)?.Percent);
        Check("ss arctis 1 desligado", SteelSeriesProvider.Arctis1(B(0x06, 0x12, 0x01, 50), 0x12B3) is null);
        Eq("ss arctis 1 percentual", 50, SteelSeriesProvider.Arctis1(B(0x06, 0x12, 0x03, 50), 0x12B3)?.Percent);
        Eq("ss 7+ niveis 0..4", 75, SteelSeriesProvider.Arctis7Plus(B(0xB0, 0x03, 0x03, 0x00), 0x220E)?.Percent);
        Check("ss 7+ desligado", SteelSeriesProvider.Arctis7Plus(B(0xB0, 0x01, 0x03, 0x00), 0x220E) is null);
        Eq("ss nova 7 antigo em niveis", 50, SteelSeriesProvider.Nova7(B(0xB0, 0x00, 0x02, 0x03), 0x2202)?.Percent);
        Eq("ss nova 7 novo em percentual", 62, SteelSeriesProvider.Nova7(B(0xB0, 0x00, 62, 0x03), 0x22A1)?.Percent);
        Check("ss nova 7 carregando", SteelSeriesProvider.Nova7(B(0xB0, 0x00, 62, 0x01), 0x22A1)?.ChargeText == "carregando");
        Check("ss nova 7 desligado", SteelSeriesProvider.Nova7(B(0xB0, 0x00, 62, 0x00), 0x22A1) is null);
        Eq("ss nova 5 percentual", 44, SteelSeriesProvider.Nova5(B(0xB0, 0x03, 0x00, 44, 0x00), 0x2232)?.Percent);
        var nv5Spec = SteelSeriesProvider.SpecFor(0x2232)!;
        Check("ss nova 5: resposta de outra pergunta (SteelSeries GG) nao vira percentual; as outras linhas seguem aceitando",
            nv5Spec.IsReply(B(0x00, 0xB0, 0x03, 0x03, 0x61, 0x03)) && !nv5Spec.IsReply(B(0x00, 0x10, 0x30, 0x2E, 0x30, 0x31))
            && !nv5Spec.IsReply(B(0x00, 0xA0, 0x1E, 0x04, 0x00, 0x00)) && !nv5Spec.IsReply(B(0x00))
            && SteelSeriesProvider.SpecFor(0x2202)!.IsReply(B(0x00, 0x10, 0x30, 0x2E, 0x30)));
        Check("ss nova 5 100% no cabo = carga completa", SteelSeriesProvider.Nova5(B(0xB0, 0x03, 0x03, 100, 0x01), 0x2232) is { Percent: 100, ConfirmedCharging: false, ChargeText: not null });
        Check("ss nova 5 desligado", SteelSeriesProvider.Nova5(B(0xB0, 0x02, 0x00, 44, 0x00), 0x2232) is null);
        Eq("ss gamebuds o mais fraco", 40, SteelSeriesProvider.GameBuds(B(0xB0, 0, 0, 0x03, 0x03, 70, 40), 0x230A)?.Percent);
        Check("ss gamebuds no estojo", SteelSeriesProvider.GameBuds(B(0xB0, 0, 0, 0x02, 0x02, 70, 40), 0x230A) is null);
        var pro = new byte[16]; pro[0] = 0x06; pro[6] = 4; pro[15] = 0x08;
        Eq("ss nova pro 4 de 8", 50, SteelSeriesProvider.NovaPro(pro, 0x12E0)?.Percent);
        Eq("ss aerox nivel 15 = 70%", 70, SteelSeriesProvider.Aerox(B(0xD2, 15), 0x1838)?.Percent);
        Check("ss aerox carregando", SteelSeriesProvider.Aerox(B(0xD2, 0x80 | 15), 0x1838)?.ChargeText == "carregando");
        Eq("ss rival 3 percentual", 90, SteelSeriesProvider.Rival(B(90, 0, 1), 0x1830)?.Percent);
        Check("ss handles", new SteelSeriesProvider().Handles(0x1038, 0x12E0) && !new SteelSeriesProvider().Handles(0x1038, 0x0001));

        // --- HyperX ---
        Eq("hx cloud II nivel em [7]", 66, HyperXProvider.ParseCloudII(B(0x06, 0xFF, 0xBB, 0x02, 0, 0, 0, 66), B(0x06, 0xFF, 0xBB, 0x03, 0x00)).Percent);
        Check("hx cloud II carregando em [4]", HyperXProvider.ParseCloudII(B(0x06, 0xFF, 0xBB, 0x02, 0, 0, 0, 66), B(0x06, 0xFF, 0xBB, 0x03, 0x01)).ChargeText == "carregando");
        Check("hx kingston pede com BB e o comando", HyperXProvider.KingstonRequest(0x02)[14] == 0xBB && HyperXProvider.KingstonRequest(0x02)[15] == 0x02);
        Eq("hx alpha 2 percentual", 73, HyperXProvider.ParseAlpha2(B(0x51, 0x02, 73, 0x00)).Percent);
        Check("hx alpha 2 fora da faixa", HyperXProvider.ParseAlpha2(B(0x51, 0x02, 150, 0x00)).Status == ReadingStatus.NoData);
        Eq("hx flight 3800 mV = 55%", 55, HyperXProvider.ParseFlight(B(0x21, 0xFF, 0x05, 0x0E, 0xD8)).Percent);
        Check("hx flight acima de 4107 mV = no carregador", HyperXProvider.ParseFlight(B(0x21, 0xFF, 0x05, 0x10, 0x20)).Status == ReadingStatus.Charging);
        Eq("hx flight abaixo da curva = 0", 0, HyperXProvider.FlightPercent(3400));
        Eq("hx dart nivel em [4]", 57, HyperXProvider.ParseDart(B(0x51, 0, 0, 0x03, 57, 0x00)).Percent);
        Check("hx dart carregando", HyperXProvider.ParseDart(B(0x51, 0, 0, 0x03, 57, 0x01)).ChargeText == "carregando");
        Check("hx handles por vid e pid", new HyperXProvider().Handles(0x03F0, 0x0696) && !new HyperXProvider().Handles(0x0951, 0x0696) && !new HyperXProvider().Handles(0x0951, 0x16B7));

        // --- Corsair ---
        // Lista do Slipstream (sem report id): [5] = 1 aparelho, vid 1B1C, pid 7040 (Dark Core RGB Pro), tipo 1, id de 2 bytes.
        var lista = B(0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x1C, 0x1B, 0x00, 0x00, 0x80, 0x1B, 0x01, 0x02, 0x41, 0x42);
        var pares = CorsairProvider.ParsePairedList(lista);
        Check("corsair lista um aparelho no endpoint 09", pares.Count == 1 && pares[0].Pid == 7040 && pares[0].Endpoint == 0x09);
        var dois = B(0x00, 0x08, 0x00, 0x00, 0x00, 0x02, 0x1C, 0x1B, 0, 0, 0x80, 0x1B, 0x01, 0x00, 0x1C, 0x1B, 0, 0, 0xAB, 0x1B, 0x02, 0x00);
        var pares2 = CorsairProvider.ParsePairedList(dois);
        Check("corsair lista dois: endpoint 08 + tipo", pares2.Count == 2 && pares2[0].Endpoint == 0x09 && pares2[1].Endpoint == 0x0A && pares2[1].Pid == 7083);
        Eq("corsair bragi 845 = 84%", 84, CorsairProvider.ParseBragi(B(0x09, 0x02, 0x00, 0x4D, 0x03), 2, 3)?.Percent);
        Check("corsair bragi status ruim = sem aparelho", CorsairProvider.ParseBragi(B(0x09, 0x02, 0x05, 0x4D, 0x03), 2, 3) is null);
        Check("corsair bragi zero = sem aparelho", CorsairProvider.ParseBragi(B(0x09, 0x02, 0x00, 0x00, 0x00), 2, 3) is null);
        Eq("corsair v2 em [4..5]", 61, CorsairProvider.ParseV2(B(0x02, 0x09, 0x02, 0x00, 0x62, 0x02))?.Percent);
        Eq("corsair void nivel sem o bit do microfone", 55, CorsairProvider.ParseVoid(B(0x64, 0x00, 0x80 | 55, 0x00, 0x01))?.Percent);
        Check("corsair void carregando", CorsairProvider.ParseVoid(B(0x64, 0x00, 55, 0x00, 0x05))?.ChargeText == "carregando");
        Check("corsair void sem fone", CorsairProvider.ParseVoid(B(0x64, 0x00, 55, 0x00, 0x00)) is null);
        Check("corsair void valor fora da faixa vira sem dado, nao 100%", CorsairProvider.ParseVoid(B(0x64, 0x00, 0x7F, 0x00, 0x01)) is { Status: ReadingStatus.NoData, Percent: null });
        Check("corsair handles", new CorsairProvider().Handles(0x1B1C, 7132) && new CorsairProvider().Handles(0x1B1C, 0x0A64) && !new CorsairProvider().Handles(0x1B1C, 0x0001));

        // --- fones Logitech e Razer, teclados Razer ---
        var g633 = new (int, int)[] { (4100, 100), (3950, 80), (3850, 60), (3750, 40), (3650, 20), (3500, 10), (3300, 5), (3150, 0) };
        Eq("logi fone 3850 mV = 60%", 60, LogitechProvider.ParseHeadset(B(0x11, 0xFF, 0x08, 0x0A, 0x0F, 0x0A, 0x01), g633)?.Percent);
        Check("logi fone carregando", LogitechProvider.ParseHeadset(B(0x11, 0xFF, 0x08, 0x0A, 0x0F, 0x0A, 0x03), g633)?.ChargeText == "carregando");
        Check("logi fone desligado (FF)", LogitechProvider.ParseHeadset(B(0x11, 0xFF, 0xFF, 0x08, 0x0A, 0x09, 0x00), g633) is null);
        Eq("logi fone meio da reta", 70, LogitechProvider.Interpolate(3900, g633));
        Check("logi handles fone e receptor", new LogitechProvider().Handles(0x046D, 0x0A87) && new LogitechProvider().Handles(0x046D, 0xC52B));
        var nari = new byte[64]; nari[0] = 0xFF; nari[12] = 0x0E; nari[13] = 0xD8;
        Eq("razer nari 3800 mV", 50, RazerProvider.ParseNari(nari)?.Percent);
        nari[12] = 0; nari[13] = 0;
        Check("razer nari zerado = sem dado", RazerProvider.ParseNari(nari) is null);
        Check("razer handles teclado e nari", new RazerProvider().Handles(0x1532, 0x0290) && new RazerProvider().Handles(0x1532, 0x051C));

        Check("razer handles so 1532", new RazerProvider().Handles(0x1532, 0x00B7) && !new RazerProvider().Handles(0x046D, 0x00B7));

        // --- What each brand says about charging. "?" = it does not say, did not answer, or sent an unknown code. ---
        static string Power(BatteryReading? r) => r is null ? "none" : r.ConfirmedCharging ? "charging" : r.OnCable ? "full" : r.ChargingStateKnown ? "off" : "?";
        static string All(IEnumerable<BatteryReading?> readings) => string.Join(" ", readings.Select(Power));
        Check("logitech: 0 in use, 1 and 2 charging, 3 full, an error is not known",
            All(new byte[] { 0, 1, 2, 3, 4 }.Select(s => LogitechProvider.ParseUnified(B(64, 0x04, s, 0x00)))) == "off charging charging full ?"
            && All(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }.Select(s => LogitechProvider.ParseStatus(B(50, 30, s)))) == "off charging charging full charging ? ? ?"
            && All(new byte[] { 0x00, 0x80, 0x81, 0x82 }.Select(s => LogitechProvider.ParseVoltage(B(0x0E, 0xD8, s)))) == "off charging full ?"
            && All(new byte[] { 0x01, 0x03, 0x07, 0x0F }.Select(s => LogitechProvider.ParseHeadset(B(0x11, 0xFF, 0x08, 0x0A, 0x0F, 0x0A, s), g633))) == "off charging full ?");
        byte[] RazerCharge(byte value, byte status = 0x02) { var r = new byte[90]; r[0] = status; r[9] = value; return r; }
        Check("razer: the reply decides; no reply is not known; a mouse on AA batteries is never charging",
            All([RazerProvider.ToReading(0x00B7, 60, RazerCharge(1)), RazerProvider.ToReading(0x00B7, 60, RazerCharge(0)), RazerProvider.ToReading(0x00B7, 60, RazerCharge(1, 0x04)),
                RazerProvider.ToReading(0x00B7, 60, null), RazerProvider.ToReading(0x0083, 60, null), RazerProvider.ToReading(0x00D4, 60, null)]) == "charging off ? ? off ?");
        var hxLevel = B(0x06, 0xFF, 0xBB, 0x02, 0, 0, 0, 66);
        Check("hyperx: the reply decides; no reply is not known; the Flight gives a level only off the charger",
            All([HyperXProvider.ParseCloudII(hxLevel, B(0x06, 0xFF, 0xBB, 0x03, 0x01)), HyperXProvider.ParseCloudII(hxLevel, B(0x06, 0xFF, 0xBB, 0x03, 0x00)), HyperXProvider.ParseCloudII(hxLevel, null),
                HyperXProvider.ParseAlpha2(B(0x51, 0x02, 73, 0x01)), HyperXProvider.ParseAlpha2(B(0x51, 0x02, 73, 0x00)), HyperXProvider.ParseDart(B(0x51, 0, 0, 0x03, 57, 0x00)),
                HyperXProvider.ParseFlight(B(0x21, 0xFF, 0x05, 0x0E, 0xD8))]) == "charging off ? charging off off off");
        Check("corsair: Virtuoso 1 charging, 2 in use, the rest not known; Void 5 charging, 4 full at 100 %; the receivers do not say",
            CorsairProvider.VirtuosoCharging(B(0x01, 0x01, 0x02, 0x00, 0x01)) == true && CorsairProvider.VirtuosoCharging(B(0x01, 0x01, 0x02, 0x00, 0x02)) == false
            && CorsairProvider.VirtuosoCharging(B(0x01, 0x01, 0x02, 0x00, 0x03)) is null && CorsairProvider.VirtuosoCharging(B(0x01, 0x01, 0x02, 0x05, 0x01)) is null
            && CorsairProvider.VirtuosoCharging(null) is null
            && All([CorsairProvider.ParseVoid(B(0x64, 0, 55, 0, 0x01)), CorsairProvider.ParseVoid(B(0x64, 0, 55, 0, 0x02)), CorsairProvider.ParseVoid(B(0x64, 0, 55, 0, 0x05)),
                CorsairProvider.ParseVoid(B(0x64, 0, 100, 0, 0x04)), CorsairProvider.ParseVoid(B(0x64, 0, 60, 0, 0x04)),
                CorsairProvider.ParseBragi(B(0x09, 0x02, 0x00, 0x4D, 0x03), 2, 3), CorsairProvider.ParseV2(B(0x02, 0x09, 0x02, 0x00, 0x62, 0x02))]) == "off off charging full charging ? ?");
        byte[] Reply(int length, params (int At, byte Value)[] bytes) { var r = new byte[length]; foreach (var (at, value) in bytes) r[at] = value; return r; }
        Check("chinese brands: the charging byte is used where the reply has one",
            All(new byte[] { 0, 1 }.SelectMany(c => new[]
            {
                ChineseBrandsProvider.ParseAjazz(Reply(63, (0, 0x30), (7, 58), (8, c))), ChineseBrandsProvider.ParseKsnake(Reply(64, (8, 66), (9, c))),
                ChineseBrandsProvider.ParseLamzu(Reply(64, (0, 0xA1), (5, 0x83), (6, c), (7, 45))), ChineseBrandsProvider.ParseGwolvesXvi(Reply(64, (0, 0xA1), (2, 0x8F), (4, c), (5, 73))),
                ChineseBrandsProvider.ParseRealtek8k(Reply(63, (0, 0x06), (19, (byte)(55 | c << 7)))),
            })) == "off off off off off charging charging charging charging charging"
            && All([ChineseBrandsProvider.ParseRapoo(rp), ChineseBrandsProvider.ParseBytech(Reply(63, (3, 0x02), (5, 50)), wired: true), gh.Mouse]) == "? ? ?");
        Check("steelseries and aula: the Nova 5 tells full from use, the Arctis 7 does not say, the F75 gives a level only off the cable",
            All([Nova5Read(100, 0x01), Nova5Read(99, 0x01), Nova5Read(100, 0x03), SteelSeriesProvider.Arctis7(B(0x06, 0x18, 80), 0x1260), AulaF75Provider.Decode(aulaBattery)]) == "full charging off ? off"
            && Nova5Read(100, 0x03).SaysUnplugged && !BatteryReading.WithCharging(100, false).SaysUnplugged);

        // --- regra 4: porta unica de escrita (sem aparelho: caminho que nao existe) ---
        Check("porta: so o HidRequest.cs escreve no aparelho", WritersOutsideTheGate() is { Count: 0 });
        var vendor = new HidCollection { Path = @"\?\joule-selftest-nao-existe", UsagePage = 0xFF00, Usage = 0x01, InputLen = 20, OutputLen = 20 };
        string[] selfTestDevice = [HidRequest.ConsentKey(vendor)];
        var sysMouse = new HidCollection { Path = vendor.Path, UsagePage = 0x01, Usage = 0x02, InputLen = 20, OutputLen = 20 };
        var sysKeyboard = new HidCollection { Path = vendor.Path, UsagePage = 0x01, Usage = 0x06, InputLen = 20, OutputLen = 20 };
        var hello = new byte[] { 0x10, 0x01, 0x02 };
        var tiny = new HidCollection { Path = vendor.Path, UsagePage = 0xFF00, Usage = 0x01, InputLen = 20, OutputLen = 2, FeatureLen = 2 };
        using (var gate = new HidRequest())
        {
            HidRequest.NewReading(false, selfTestDevice);
            int sent = HidRequest.Sent;
            gate.Ask(sysMouse, hello, _ => true, TimeSpan.Zero);
            gate.Ask(sysKeyboard, hello, _ => true, TimeSpan.Zero);
            Check("porta: mouse e teclado de sistema recusados sem tentar escrever", HidRequest.Sent == sent && gate.Asks == 0);
            gate.Ask(tiny, hello, _ => true, TimeSpan.Zero);
            Check("porta: pergunta maior que o relatorio declarado recusada", HidRequest.Sent == sent && gate.Asks == 0);
            Check("porta: feature de tamanho errado recusada", HidRequest.Feature(tiny, hello, TimeSpan.Zero, _ => false) is null && HidRequest.Sent == sent);
            HidRequest.NewReading(false, selfTestDevice);
            for (int i = 0; i < HidRequest.MaxAsks + 12; i++) gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            Eq("porta: no maximo 48 perguntas por leitura", HidRequest.MaxAsks, HidRequest.Sent - sent);
            var feature = new HidCollection { Path = vendor.Path, UsagePage = 0xFF00, Usage = 0x01, FeatureLen = hello.Length };
            int atCap = HidRequest.Sent;
            HidRequest.Feature(feature, hello, TimeSpan.Zero, _ => false);
            using (var other = new HidRequest()) other.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            Check("porta: o teto soma outros aparelhos e a feature da Razer", HidRequest.Sent == atCap);
            HidRequest.NewReading(false, selfTestDevice);
            gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            Check("porta: a leitura seguinte volta a ter perguntas", HidRequest.Sent == atCap + 1);

            // --- camada de seguranca (2026-11-12): so escutar, licenca por marca, modelo bloqueado ---
            int s0 = HidRequest.Sent;
            HidRequest.NewReading(true, selfTestDevice);
            gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            HidRequest.Feature(feature, hello, TimeSpan.Zero, _ => false);
            Check("so escutar: nenhuma pergunta, nem por feature, mesmo com licenca", HidRequest.Sent == s0);

            // 2026-11-16 (PR #36): leitura ao vivo nunca pergunta, nem com licenca
            HidRequest.NewReading(false, selfTestDevice);
            HidRequest.Live = true;
            gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            HidRequest.Feature(feature, hello, TimeSpan.Zero, _ => false);
            HidRequest.Live = false;
            Check("ao vivo: nenhuma pergunta, nem por feature, mesmo com licenca", HidRequest.Sent == s0);
            gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            Check("ao vivo: a leitura sob demanda volta a perguntar", HidRequest.Sent == s0 + 1);
            s0 = HidRequest.Sent;

            var razer = new HidCollection { Path = vendor.Path, Vid = 0x1532, Pid = 0x00B7, UsagePage = 0xFF00, Usage = 0x01, InputLen = 20, OutputLen = 20, FeatureLen = 90, Product = "teste" };
            HidRequest.NewReading(false, selfTestDevice);
            gate.Ask(razer, hello, _ => true, TimeSpan.Zero);
            HidRequest.Feature(razer, new byte[90], TimeSpan.Zero, _ => false);
            Check("marca nao testada sem licenca: nada enviado", HidRequest.Sent == s0);
            HidRequest.NewReading(false, ["1532"]);
            gate.Ask(razer, hello, _ => true, TimeSpan.Zero);
            Check("legacy vendor approval cannot authorize an active HID query", HidRequest.Sent == s0);
            Check("marca nao testada sem licenca: entra na espera do aviso", HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(razer)));
            var rapooVt9 = new HidCollection { Path = vendor.Path, Vid = 0x24AE, Pid = 0x1205, UsagePage = 0xFF00, Usage = 0x01, FeatureLen = 8 };
            HidRequest.ReadFeature(rapooVt9, 0x2A);
            Check("leitura de feature tambem passa pela licenca", HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(rapooVt9)));

            HidRequest.NewReading(false, [HidRequest.ConsentKey(vendor), HidRequest.ConsentKey(razer)]);
            gate.Ask(razer, hello, _ => true, TimeSpan.Zero);
            Check("marca permitida: pergunta sai e sai da espera", HidRequest.Sent == s0 + 1 && !HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(razer)));
            var identicalRazer = new HidCollection { Path = "different-hid-interface", Vid = razer.Vid, Pid = razer.Pid,
                UsagePage = razer.UsagePage, Usage = razer.Usage, OutputLen = razer.OutputLen };
            gate.Ask(identicalRazer, hello, _ => true, TimeSpan.Zero);
            Check("approving one device does not authorize another unit of the same model",
                HidRequest.Sent == s0 + 1 && HidRequest.WaitingConsent.ContainsKey(HidRequest.ConsentKey(identicalRazer)));
            using (var consentService = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache { Persist = false }, new Settings()))
            {
                consentService.RememberForTest([razer, identicalRazer]);
                var row = new DeviceEntry { Key = "razer:test", DisplayName = "Razer", HardwareId = razer.HardwareId,
                    IsConnected = true, Reading = BatteryReading.NoData("test") };
                Check("a shared model row cannot display a potentially wrong approval button",
                    consentService.PendingHidConsent(row) is null);
                consentService.RememberForTest([identicalRazer]);
                Check("a unique HID device displays only its own pending approval",
                    consentService.PendingHidConsent(row) == HidRequest.ConsentKey(identicalRazer));
            }
            HidRequest.NewReading(false, ["lixo", HidRequest.ConsentKey(vendor)]);
            gate.Ask(vendor, hello, _ => true, TimeSpan.Zero);
            Check("licenca com valor estranho no settings.json e' ignorada, o resto vale", HidRequest.Sent == s0 + 2);

            HidRequest.Blocked.Add(razer.HardwareId);
            HidRequest.NewReading(false, [HidRequest.ConsentKey(vendor), HidRequest.ConsentKey(razer)]);
            gate.Ask(razer, hello, _ => true, TimeSpan.Zero);
            HidRequest.Blocked.Remove(razer.HardwareId);
            Check("modelo bloqueado: nada enviado, mesmo com licenca", HidRequest.Sent == s0 + 2);
            Check("a lista de bloqueios foi restaurada", HidRequest.Blocked.Count == 0);
            HidRequest.NewReading(false, selfTestDevice);
        }
        Check("so escutar desligado e nenhuma licenca no comeco", new Settings() is { ListenOnly: false, AskAllowedDevices.Count: 0 });
        var gearHub = new HidCollection { Path = "gearhub-test", Vid = 0x3151, Pid = 0x402D, UsagePage = 0xFFFF, Usage = 2, FeatureLen = 65 };
        var gearHubBattery = new byte[65];
        gearHubBattery[1] = 0xF7;
        Check("only the exact GearHub battery query can retry with write access",
            HidRequest.CanRetryFeatureWithWriteAccess(gearHub, gearHubBattery) &&
            !HidRequest.CanRetryFeatureWithWriteAccess(vendor, gearHubBattery));
        gearHubBattery[2] = 1;
        Check("the GearHub retry refuses modified request payloads", !HidRequest.CanRetryFeatureWithWriteAccess(gearHub, gearHubBattery));

        // Painel: quem espera licenca sai de "outros" e ganha o "Permitir" (2026-11-12).
        var semValor = new[]
        {
            new DeviceEntry { Key = "rz", DisplayName = "Razer", HardwareId = "1532:00B7", Reading = BatteryReading.NoData("sem resposta"), IsConnected = true },
            new DeviceEntry { Key = "kb", DisplayName = "Teclado", HardwareId = "0000:0001", Reading = BatteryReading.Unsupported, IsConnected = true },
        };
        string? Espera(DeviceEntry device) => device.HardwareId.StartsWith("1532") ? "1532" : null;
        var pedem = PanelView.NeedConsent(semValor, Espera);
        Check("painel: marca esperando licenca vira linha com Permitir", pedem.Count == 1 && pedem[0].ConsentKey == "1532");
        semValor[0].Cache = new CachedReading { Percent = 55, TimestampUtc = readAt.AddHours(-12) };
        Check("a cached percentage cannot hide permission for a failed live reading",
            semValor[0].ShowsBattery && PanelView.NeedConsent(semValor, Espera).Single().Key == "rz");
        semValor[0].Cache = null;
        HidRequest.NewReading(false, []);
        var vxeReceiver = new HidCollection { Path = "fake-vxe", Vid = 0x3554, Pid = 0xF58A, UsagePage = 0xFF02,
            Usage = 2, InputLen = 17, OutputLen = 17 };
        var novaReceiver = new HidCollection { Path = "fake-nova&mi_03", Vid = 0x1038, Pid = 0x2232, UsagePage = 0xFFC0,
            Usage = 1, InputLen = 64, OutputLen = 64 };
        int sentBeforePermission = HidRequest.Sent;
        var vxeDenied = new CompxProvider().Discover([vxeReceiver]).Single();
        var novaDenied = new SteelSeriesProvider().Discover([novaReceiver]).Single();
        using (var receiverService = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache { Persist = false }, new Settings()))
        {
            var extraCollection = new HidCollection { Path = "fake-vxe-extra", Vid = 0x3554, Pid = 0xF58A,
                UsagePage = 0xFF01, Usage = 1, InputLen = 17, OutputLen = 17 };
            var otherReceiver = new HidCollection { Path = "fake-vxe-other", Vid = 0x3554, Pid = 0xF58A,
                UsagePage = 0xFF02, Usage = 2, InputLen = 17, OutputLen = 17 };
            receiverService.RememberForTest([vxeReceiver, extraCollection]);
            vxeDenied.Cache = new CachedReading { Percent = 55, TimestampUtc = readAt.AddHours(-13) };
            var vxeConsent = PanelView.NeedConsent([vxeDenied], receiverService.PendingHidConsent).SingleOrDefault();
            Check("VXE non-battery HID collection does not hide permission or the cached percentage",
                vxeConsent?.ConsentKey == HidRequest.ConsentKey(vxeReceiver) && vxeConsent.LastKnown?.Contains("55") == true);
            receiverService.RememberForTest([vxeReceiver, otherReceiver]);
            Check("two independent preferred VXE battery channels remain ambiguous",
                receiverService.PendingHidConsent(vxeDenied) is null);
        }
        Check("VXE and Nova 5 report missing permission before opening their battery channels",
            HidRequest.Sent == sentBeforePermission && new[] { vxeDenied, novaDenied }.All(device =>
                device.Reading is { Status: ReadingStatus.NoData, Detail: not null } &&
                device.Reading.Detail == L.T("Precisa de permissão para ler a bateria", "Needs permission to read the battery")));
        Check("painel: e sai de outros, o resto fica", PanelView.Others(semValor, Espera) is { Count: 1 } o && o[0].Key == "kb" && PanelView.Others(semValor).Count == 2);

        // --- quem baixa o Joule (camada de seguranca, 2026-11-12) ---
        var netLines = NetworkCode();
        Report("sem internet: nenhum codigo de rede no app e no JouleScan fora do atualizador", netLines is { Count: 0 },
            netLines is null ? "codigo-fonte nao achado" : string.Join(" | ", netLines));
        // --- idioma (2026-11-12): portugues e ingles lado a lado em L.T ---
        var holes = TranslationMismatches();
        Report("idioma: cada texto em ingles leva os mesmos {valores} do portugues", holes is { Count: 0 },
            holes is null ? "codigo-fonte nao achado" : string.Join(" | ", holes));
        L.Set("en");
        bool english = PanelView.Age(TimeSpan.FromMinutes(5)) == "5 min ago" && PanelView.Age(TimeSpan.FromSeconds(1)) == "now";
        L.Set("pt");
        Check("idioma: modo ingles troca os textos e o portugues volta", english && PanelView.Age(TimeSpan.FromMinutes(5)) == "há 5 min");
        L.Set("fr");
        Check("idioma: frances traduz textos e intervalos", L.T("Configurações", "Settings") != "Settings" && PanelView.Age(TimeSpan.FromMinutes(5)) == "il y a 5 min");
        L.Set("ru");
        Check("idioma: russo traduz textos e intervalos", L.T("Configurações", "Settings") == "Настройки" && PanelView.Age(TimeSpan.FromMinutes(5)) == "5 мин назад");
        var russianNoData = new DeviceEntry { Key = "ru", DisplayName = "AJAZZ", Reading = BatteryReading.NoData(L.T("o receptor não respondeu", "the receiver didn’t answer")), IsConnected = true };
        Check("idioma: motivo sem dado inteiramente по-русски", PanelView.Reason(russianNoData) == "Сейчас нет данных: ресивер не ответил.");
        L.Set("es");
        string[] notSpanish = Turkish.Keys.Where(text => !Spanish.Has(text)).ToArray();
        Report("Spanish has every fixed text", notSpanish.Length == 0, string.Join(" | ", notSpanish));
        string[] withValues = ["Version 0.3.1", "Restart and update to 0.3.2", "Receiving data from 2 devices", "2 devices below 20%", "Welcome to Ohm", "+3 more",
            "Show others (2)", "Hide others (2)", "level out of range (120)", "Last reading at 12:30", "2 controllers; showing the first", "Low battery: 12%",
            "NIMH, XInput only gives 4 bands", "Plus 4 it found but can’t read yet. They’re under “Show others” at the bottom of the panel."];
        Report("Spanish texts with a value inside", withValues.All(text => Spanish.Of(text) != text)
            && PanelView.Age(TimeSpan.FromMinutes(5)) == "hace 5 min" && Spanish.Of("read hace 5 min") == "leído hace 5 min"
            && Spanish.Of("about 1 h left") == "queda aprox. 1 h" && Spanish.Of("about 15 h left") == "quedan aprox. 15 h"
            && Spanish.Of("full in about 40 min") == "completa en aprox. 40 min" && Spanish.Of("Headset below 20%") == "Headset por debajo del 20%",
            string.Join(" | ", withValues.Where(text => Spanish.Of(text) == text)));
        Check("every device kind has its own line in Spanish", Enum.GetValues<DeviceKind>().All(kind => Spanish.Has(kind.ToString())));
        // The other languages, measured the same way (0.3.1).
        string[] kinds = Enum.GetNames<DeviceKind>();
        string[] sourceValues = SourceTexts(withValues: true), sourceFixed = SourceTexts(withValues: false);
        foreach (var (language, code, has, of) in new (string, string, Func<string, bool>, Func<string, string>)[]
        {
            ("French", "fr", French.Has, French.Of),
            ("Russian", "ru", RussianTranslations.Has, RussianTranslations.Translate),
            ("Traditional Chinese", "zh-TW", TraditionalChinese.Has, TraditionalChinese.Of),
        })
        {
            string[] missing = Turkish.Keys.Concat(kinds).Concat(sourceFixed).Distinct(StringComparer.Ordinal).Where(text => !has(text)).ToArray();
            Report($"{language} has every fixed text", sourceFixed.Length > 150 && missing.Length == 0, string.Join(" | ", missing));
            // "Version" and "public" are French words too.
            string[] untranslated = withValues.Concat(sourceValues).Where(text => of(text) == text && !(code == "fr" && (text.StartsWith("Version ", StringComparison.Ordinal) || text.EndsWith(" · public", StringComparison.Ordinal)))).ToArray();
            Report($"{language} has a pattern for every text with a value inside", sourceValues.Length > 40 && untranslated.Length == 0, string.Join(" | ", untranslated));
        }
        Check("values stay in place in French, Russian and Traditional Chinese",
            French.Of("read il y a 5 min") == "lu il y a 5 min" && French.Of("about 15 h left") == "reste environ 15 h" && French.Of("Headset below 20%") == "Headset sous 20 %"
            && RussianTranslations.Translate("about 15 h left") == "осталось примерно 15 ч" && RussianTranslations.Translate("2 devices below 20%") == "Заряд ниже 20%, устройств: 2"
            && TraditionalChinese.Of("about 15 h left") == "約剩 15 小時" && TraditionalChinese.Of("full in about 40 min") == "約 40 分鐘後充滿");
        L.Set("ru");
        Check("Russian picks the word form that belongs to the number",
            new[] { 1, 2, 5, 11, 12, 21, 22, 111 }.Select(n => L.N(n, "", "", "low-battery warning", "low-battery warnings").Split(' ')[0])
                .SequenceEqual(["предупреждение", "предупреждения", "предупреждений", "предупреждений", "предупреждений", "предупреждение", "предупреждения", "предупреждений"]));
        L.Set("zh-TW");
        Check("a Chinese sentence gets one Chinese full stop", PanelView.Sentence("無資料。") == "無資料。" && PanelView.Sentence("無資料") == "無資料。");
        // Portuguese stands in the code itself. Where the code has English twice, the text needs a line in the Portuguese table.
        L.Set("pt");
        string[]? notPortuguese = TextsWithoutPortuguese();
        Report("Portuguese has every text that the code writes in English only", notPortuguese is { Length: 0 },
            notPortuguese is null ? "source code not found" : string.Join(" | ", notPortuguese));
        Check("Portuguese is used where the code writes the English text twice, and only there",
            L.T("Save", "Save") == "Salvar" && L.T("Mouse", "Mouse") == "Mouse" && L.T("Configurações", "Settings") == "Configurações"
            && kinds.All(Portuguese.Has));
        L.Set("tr");
        Check("idioma: turco traduz painel, idade e avisos", L.Code == "tr" &&
            L.T("Configurações", "Settings") == "Ayarlar" &&
            PanelView.Age(TimeSpan.FromMinutes(5)) == "5 dk önce" &&
            L.T("Fone abaixo de 20%", "Headset below 20%") == "Headset pili %20 altında");
        Check("copiar resumo usa os valores da lista e o idioma",
            PanelView.ClipboardSummary(PanelView.MainRows([connectedLow], 20, readAt)).Contains("Device · %10") &&
            PanelView.ClipboardSummary([]) == "Pil bilgisi olan cihaz yok");
        L.Set("en");
        Check("nome do fork sem alterar o URL de origem",
            L.T("Joule (padrão)", "Joule (default)") == "Ohm (default)" &&
            L.T("github.com/DillanCidral/Joule", "github.com/DillanCidral/Joule") == "github.com/DillanCidral/Joule");
        L.Set("pt");

        // --- tela depois de atualizar (2026-11-12) ---
        Check("apoio: nao abre na primeira instalacao", Changes.UpdatedFrom("", "0.2.0", onboardingDone: false) is null);
        Check("apoio: nao abre de novo na mesma versao", Changes.UpdatedFrom("0.2.0", "0.2.0", onboardingDone: true) is null);
        Check("apoio: abre vindo de versao sem a tela", Changes.UpdatedFrom("", "0.2.0", onboardingDone: true) == "");
        Check("apoio: abre a cada versao nova", Changes.UpdatedFrom("0.2.0", "0.2.1", onboardingDone: true) == "0.2.0");
        Check("novidades: so as mais novas que a versao de antes",
            Changes.Since("0.1.22").Count == Changes.All.Count(c => Version.Parse(c.Version) > new Version(0, 1, 22))
            && Changes.Since("99.0.0").Count == 0 && Changes.Since("").Count == Changes.All.Length);
        Check("novidades: toda novidade tem versao valida e as duas linguas",
            Changes.All.All(c => Version.TryParse(c.Version, out _) && c.TitleEn.Length > 0 && c.TextEn.Length > 0));
        Check("novidades: importante aparece por mais uma atualizacao, e so uma",
            Changes.All.Where(c => c.Important).All(c => Changes.Since(c.Version).Contains(c) && !Changes.Since(Version.Parse(c.Version) is var v ? new Version(v.Major, v.Minor, v.Build + 1).ToString() : "").Contains(c))
            && Changes.All.Where(c => !c.Important).All(c => !Changes.Since(c.Version).Contains(c)));
        Check("apoio: link so do Stripe (ou vazio, sem botao)",
            BatteryTray.Ui.AppInfo.SupportUrl.Length == 0 || BatteryTray.Ui.AppInfo.SupportUrl.StartsWith("https://buy.stripe.com/", StringComparison.Ordinal));

        // Item 4 (2026-11-12): o main so do repositorio oficial; o Teste so da pasta deste PC.
        Check("Ohm nao instala atualizacoes de outro produto",
            BatteryTray.Ui.AppInfo.UpdateFeed.Length == 0);
        Check("o repositorio de atualizacao so aceita github.com/dono/nome",
            BatteryTray.Ui.AppInfo.RepositoryOrEmpty("github.com/owner/Ohm") == "github.com/owner/Ohm"
            && new[] { null, "", "https://github.com/owner/Ohm", "github.com/owner", "github.com/o/n/extra", "evil.com/o/n", "github.com/o/n?x=1", "github.com//n" }
                .All(v => BatteryTray.Ui.AppInfo.RepositoryOrEmpty(v) == ""));
        Check("0.x also finds pre-releases, 1.0 and later only stable versions",
            BatteryTray.Ui.AppInfo.IsBetaVersion("0.3.0") && !BatteryTray.Ui.AppInfo.IsBetaVersion("1.0.0") && !BatteryTray.Ui.AppInfo.IsBetaVersion("10.0.1"));
        Check("portable guarda os dados em Data ao lado do exe, qualquer que seja o nome do arquivo",
            !BatteryTray.Ui.AppInfo.IsPortable
            && AppPaths.PortableDir(@"D:\Apps\Ohm-Portable\Ohm.exe") == @"D:\Apps\Ohm-Portable\Data"
            && AppPaths.PortableDir(@"D:\Apps\Outro-Nome.exe") == @"D:\Apps\Data"
            && BatteryTray.Ui.AppInfo.AutostartValueName == BatteryTray.Ui.AppInfo.Id);
        string writeRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ohm-write-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(writeRoot);
            string blocker = System.IO.Path.Combine(writeRoot, "file.txt");
            System.IO.File.WriteAllText(blocker, "x");
            Check("pasta gravavel nao tem problema; pasta impossivel de criar devolve o motivo",
                AppPaths.WriteProblem(System.IO.Path.Combine(writeRoot, "Data")) is null
                && System.IO.Directory.GetFiles(System.IO.Path.Combine(writeRoot, "Data")).Length == 0
                && AppPaths.WriteProblem(System.IO.Path.Combine(blocker, "Data")) is { Length: > 0 });
        }
        finally { try { System.IO.Directory.Delete(writeRoot, recursive: true); } catch { } }
        Check(@"atualizacao do Joule Teste so de pasta local releases\teste",
            BatteryTray.Ui.AppInfo.TestFeedOrEmpty(@"D:\repo\releases\teste") == @"D:\repo\releases\teste"
            && BatteryTray.Ui.AppInfo.TestFeedOrEmpty("https://github.com/DillanCidral/Joule") == ""
            && BatteryTray.Ui.AppInfo.TestFeedOrEmpty(@"\\servidor\releases\teste") == ""
            && BatteryTray.Ui.AppInfo.TestFeedOrEmpty(@"D:\repo\releases\main") == ""
            && BatteryTray.Ui.AppInfo.TestFeedOrEmpty(null) == "");
        var testeFeed = TestChannelFeed();
        Report("o Joule Teste tira a pasta so da compilacao, pelo filtro", testeFeed is not null && testeFeed.StartsWith("TestFeedOrEmpty(", StringComparison.Ordinal),
            testeFeed ?? "AppInfo.cs sem o bloco JOULE_TESTE");

        // --- regra 1: quem le e quando (ReadingTurns, a fila da bandeja) ---
        Check("conexao espera 1,5 s para assentar", ReadingTurns.Settle == TimeSpan.FromMilliseconds(1500));
        var turns = new ReadingTurns();
        Check("atualizar: primeira leitura completa sai", turns.TryStartFull());
        Check("atualizar: clique duplo nao abre segunda leitura", !turns.TryStartFull());
        Check("ao vivo nao corre durante a completa", !turns.TryStartLive());
        var t0 = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        turns.Note("mouse", arrived: true);
        var busy = turns.Take(t0);
        Check("conexao durante o atualizar espera", busy.Arrived.Count == 0 && busy.Retry == ReadingTurns.Settle);
        turns.EndFull();
        var first = turns.Take(t0);
        Check("conexao depois do atualizar le uma vez", first.Arrived.SequenceEqual(new[] { "mouse" }) && first.Retry is null);
        Check("leitura de conexao nao corre junto com a ao vivo", !turns.TryStartLive());
        Check("atualizar espera a leitura ao vivo que ja comecou", turns.IsLive && !turns.TryStartFull());
        turns.EndLive();
        Check("clique depois da leitura volta a valer", turns.TryStartFull()); turns.EndFull();
        turns.Note("fone", arrived: true);
        turns.Note("teclado", arrived: false);
        var soon = turns.Take(t0.AddSeconds(3));
        Check("segunda conexao em menos de 10 s espera o restante", soon.Arrived.Count == 0 && soon.Retry == TimeSpan.FromSeconds(7));
        Check("saida nao espera a fila de conexao", soon.Removed.SequenceEqual(new[] { "teclado" }));
        turns.EndLive();
        var later = turns.Take(t0.AddSeconds(10));
        Check("passados 10 s a segunda conexao le", later.Arrived.SequenceEqual(new[] { "fone" }));
        turns.EndLive();
        turns.Note("pendrive", arrived: true);
        turns.Note("pendrive", arrived: false);
        var blink = turns.Take(t0.AddMinutes(1));
        Check("entrou e saiu antes de assentar: nao le", blink.Arrived.Count == 0 && blink.Removed.SequenceEqual(new[] { "pendrive" }));
        turns.EndLive();
        Check("sem aviso nenhum nao ha o que fazer", turns.Take(t0.AddMinutes(2)) is { Arrived.Count: 0, Removed.Count: 0, Retry: null } && turns.TryStartLive());
        turns.EndLive();

        // --- regra 2: aparelho sumiu, parar de tocar nele ---
        var service = new ReadingService(ProviderRegistry.CreateDefault(), new ReadingCache(), new Settings());
        var shark = new HidCollection { Path = "shark", Vid = 0x1D57, Pid = 0xFA60, UsagePage = 0xFF00, Usage = 1, InputLen = 20 };
        var rapoo = new HidCollection { Path = "rapoo", Vid = 0x24AE, Pid = 0x1871, UsagePage = 0xFF00, Usage = 1, InputLen = 20 };
        var before = new RefreshResult
        {
            Devices = new[]
            {
                new DeviceEntry { Key = "hid:shark", DisplayName = "Mouse", HardwareId = "1D57:FA60", Reading = BatteryReading.Percentage(80), IsConnected = true },
                new DeviceEntry { Key = "hid:rapoo", DisplayName = "Outro", HardwareId = "24AE:1871", Reading = BatteryReading.Percentage(50), IsConnected = true },
            },
        };
        service.RememberForTest(new[] { shark, rapoo });
        Check("saiu algo desconhecido: lista nao muda", service.MarkRemoved(before, new[] { "pendrive" }) is null);
        int sentBefore = HidRequest.Sent;
        var after = service.MarkRemoved(before, new[] { "shark" });
        var gone = after?.Devices.FirstOrDefault(d => d.Key == "hid:shark");
        Check("aparelho que saiu vira desconectado", gone is { IsConnected: false } && gone.Reading.Status == ReadingStatus.Disconnected);
        Check("aparelho que saiu nao recebe pergunta", HidRequest.Sent == sentBefore);
        Check("o outro aparelho segue conectado", after?.Devices.First(d => d.Key == "hid:rapoo").IsConnected == true);

        Console.WriteLine();
        Console.WriteLine($"  {_passed} passou, {_failed} falhou");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Ida e volta no HKCU\...\Run. Mexe no registro de verdade, por isso fica
    /// atras de uma flag propria; restaura o estado anterior ao terminar.
    /// </summary>
    public static int RunAutostartRoundTrip()
    {
        Console.WriteLine("=== autostart (HKCU\\...\\Run) ===");
        bool before = Autostart.IsEnabled();
        Console.WriteLine($"  estado inicial: {(before ? "ligado" : "desligado")}");

        try
        {
            Check("liga sem erro", Autostart.Set(true));
            Check("aparece como ligado", Autostart.IsEnabled());
            Check("desliga sem erro", Autostart.Set(false));
            Check("aparece como desligado", !Autostart.IsEnabled());
        }
        finally
        {
            Autostart.Set(before);
            Console.WriteLine($"  estado restaurado: {(Autostart.IsEnabled() ? "ligado" : "desligado")}");
        }

        Console.WriteLine();
        Console.WriteLine($"  {_passed} passou, {_failed} falhou");
        return _failed == 0 ? 0 : 1;
    }

    private static BluetoothBatteryNodes.RawNode Bt(
        string enumerator, string address, string? name, int? percent,
        DateTime? updatedUtc, bool connected, bool root) =>
        new(enumerator, BluetoothBatteryNodes.NormalizeAddress(address), name, percent, updatedUtc, connected, root);

    private static byte[] B(params int[] bytes) => bytes.Select(b => (byte)b).ToArray();

    /// <summary>Bytes de uma amostra de captura, escritos como o relatorio mostra ("01 7F ...").</summary>
    private static byte[] Hex(string spaced) => Convert.FromHexString(spaced.Replace(" ", ""));

    /// <summary>Relatorio 0x01 do DualSense no cabo: 64 bytes, status no byte 53.</summary>
    private static byte[] Ds(byte status)
    {
        var r = new byte[64];
        r[0] = 0x01;
        r[53] = status;
        return r;
    }

    /// <summary>Relatorio curto do DualSense por Bluetooth: 78 bytes, quase todos zero.</summary>
    private static byte[] BluetoothReport()
    {
        var r = new byte[78];
        r[0] = 0x01;
        return r;
    }

    private static byte[] WithId(byte[] report, byte id)
    {
        var copy = (byte[])report.Clone();
        copy[0] = id;
        return copy;
    }

    private static void Eq(string name, int expected, int? actual) =>
        Report(name, actual == expected, $"esperado {expected}, veio {actual?.ToString() ?? "null"}");

    private static void Null(string name, int? actual) =>
        Report(name, actual is null, $"esperado null, veio {actual}");

    private static void Check(string name, bool condition) => Report(name, condition, "condicao falsa");

    /// <summary>
    /// Arquivos do repositorio, fora o HidRequest.cs, que chamam escrita no
    /// aparelho (a declaracao extern do HidNative nao conta). Null = codigo-fonte
    /// nao achado, e o teste falha: rodar da pasta do repositorio.
    /// </summary>
    private static List<string>? WritersOutsideTheGate()
    {
        var call = new System.Text.RegularExpressions.Regex(@"\b(WriteFile\w*|HidD_SetFeature|HidD_SetOutputReport)\s*\(");
        return SourceFiles("src", "tools")?
            .Where(f => Path.GetFileName(f) != "HidRequest.cs")
            .Where(f => File.ReadLines(f).Any(l => call.IsMatch(l) && !l.Contains("extern ")))
            .ToList();
    }

    /// <summary>
    /// Linhas do app e do JouleScan com codigo de internet (camada de seguranca,
    /// 2026-11-12). O atualizador e' a excecao: o Velopack faz a rede por dentro,
    /// e o nosso codigo so pode cria-lo com o AppInfo.UpdateFeed. Null = codigo-fonte nao achado.
    /// </summary>
    private static List<string>? NetworkCode()
    {
        var net = new System.Text.RegularExpressions.Regex(
            @"\b(HttpClient|HttpMessageHandler|WebClient|WebRequest|HttpWebRequest|WebSocket|ClientWebSocket|TcpClient|TcpListener|UdpClient|Socket|SmtpClient|Dns|NetworkStream)\b|\bSystem\.Net\b(?!\.NetworkInformation)");
        var updater = new System.Text.RegularExpressions.Regex(@"\bnew\s+(Velopack\.)?UpdateManager\s*\(");
        return SourceFiles("src")?
            .SelectMany(f => File.ReadLines(f).Select(l => (f, l: l.Trim())))
            .Where(x => !x.l.StartsWith("//") && !x.l.StartsWith("///"))
            .Where(x => net.IsMatch(x.l)
                        || (updater.IsMatch(x.l) && !AllowedUpdater.Any(x.l.Contains))
                        || (x.l.Contains("Velopack.Sources") && !x.l.Contains(AllowedUpdater[1])))
            .Select(x => $"{Path.GetFileName(x.f)}: {x.l}")
            .ToList();
    }

    /// <summary>As duas formas aceitas de criar o atualizador, sempre com o AppInfo.UpdateFeed (qualquer outra fonte do Velopack falha).</summary>
    private static readonly string[] AllowedUpdater =
    {
        "UpdateManager(AppInfo.UpdateFeed)",
        "UpdateManager(new Velopack.Sources.GithubSource(AppInfo.UpdateFeed, null, AppInfo.IsBeta))",
    };

    /// <summary>O UpdateFeed do Joule Teste como escrito no AppInfo.cs (o diag compila o canal main). Null = nao achado.</summary>
    private static string? TestChannelFeed()
    {
        var file = SourceFiles("src")?.FirstOrDefault(f => Path.GetFileName(f) == "AppInfo.cs");
        if (file is null) return null;
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file),
            @"#if JOULE_TESTE\s+public static readonly string UpdateFeed = ([^;]+);\s+#else");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    /// <summary>L.T cujo ingles nao leva os mesmos buracos {..} do portugues (um numero ou nome sumiria numa das linguas).</summary>
    private sealed class TimedFakeProvider : IStandaloneProvider
    {
        public string Name => "TimedFake";
        public int Calls;
        public BatteryReading Next = BatteryReading.NoData("x");
        public DeviceKind Kind;
        public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections) { Calls++; return [Row(Next, kind: Kind)]; }
        public static DeviceEntry Row(BatteryReading reading, bool connected = true, DeviceKind kind = default, int? cached = null) => new()
        {
            Key = "timed:1", DisplayName = "Timed", HardwareId = "1038:2232", ProviderName = "TimedFake", Reading = reading, IsConnected = connected, Kind = kind,
            Cache = cached is null ? null : new CachedReading { Percent = cached, TimestampUtc = DateTime.UtcNow.AddHours(-1) },
        };
    }

    private sealed class ChargeFakeSource : IReportSource
    {
        private readonly Action<byte[]> _onReport;
        public ChargeFakeSource(Action<byte[]> onReport) => _onReport = onReport;
        public bool DeviceLost { get; set; }
        public bool Disposed { get; private set; }
        public void Feed(byte[] report) => _onReport(report);
        public void Dispose() => Disposed = true;
    }

    private static List<string>? TranslationMismatches()
    {
        var pair = new System.Text.RegularExpressions.Regex(@"L\.T\((\$?)""((?:[^""\\]|\\.)*)"",\s*(\$?)""((?:[^""\\]|\\.)*)""\)");
        var hole = new System.Text.RegularExpressions.Regex(@"\{[^{}]*\}");
        string Holes(string s) => string.Join(",", hole.Matches(s).Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));
        return SourceFiles("src")?
            .SelectMany(f => pair.Matches(File.ReadAllText(f)).Select(m => (f, m)))
            .Where(x => x.m.Groups[1].Value != x.m.Groups[3].Value || Holes(x.m.Groups[2].Value) != Holes(x.m.Groups[4].Value)
                        || x.m.Groups[4].Value.Trim().Length == 0)
            .Select(x => $"{Path.GetFileName(x.f)}: {x.m.Groups[2].Value}")
            .ToList();
    }

    /// <summary>
    /// The English texts of L.T in the source, either the fixed ones or the ones with a {value}. A value becomes "7 h" where
    /// it is a time, the address of the project where it is that, and otherwise 7. Empty outside the repository.
    /// </summary>
    private static string[] SourceTexts(bool withValues)
    {
        string sign = withValues ? @"\$" : "";
        var pair = new System.Text.RegularExpressions.Regex($@"L\.T\(\s*{sign}""(?:[^""\\]|\\.)*"",\s*{sign}""((?:[^""\\]|\\.)*)""\s*\)");
        // ButtonFor gives its label to L.T for both languages.
        var label = new System.Text.RegularExpressions.Regex(@"\bButtonFor\(""([^""\\]+)""");
        return (SourceFiles("src") ?? new List<string>())
            .SelectMany(f => pair.Matches(File.ReadAllText(f)).Concat(withValues ? [] : label.Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value))
            .Select(text => (withValues ? System.Text.RegularExpressions.Regex.Replace(text, @"\{[^{}]*\}", hole => hole.Value switch
            {
                "{full}" or "{left}" => "7 h",
                "{AppInfo.Repository}" => "github.com/owner/project",
                _ => "7",
            }) : text).Replace("\\n", "\n").Replace("\\\"", "\""))
            .Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// The texts that Portuguese would show in English: the source gives no other Portuguese for them, in L.T, in XAML or on the
    /// "What changed" page, and <see cref="Portuguese"/> has no line. Null outside the repository.
    /// </summary>
    private static string[]? TextsWithoutPortuguese()
    {
        if (SourceFiles("src") is not { } files) return null;
        string source = string.Join("\n", files.Where(f => !f.EndsWith("Turkish.cs", StringComparison.Ordinal) && !f.EndsWith("Spanish.cs", StringComparison.Ordinal)
                && !f.EndsWith("French.cs", StringComparison.Ordinal) && !f.EndsWith("RussianTranslations.cs", StringComparison.Ordinal)
                && !f.EndsWith("TraditionalChinese.cs", StringComparison.Ordinal) && !f.EndsWith("Portuguese.cs", StringComparison.Ordinal)).Select(File.ReadAllText));
        string xaml = string.Join("\n", files.Select(f => Path.GetDirectoryName(f)!).Distinct().SelectMany(d => Directory.EnumerateFiles(d, "*.xaml")).Select(File.ReadAllText));
        const string text = @"""((?:[^""\\]|\\.)*)""";
        var pairs = System.Text.RegularExpressions.Regex.Matches(source, $@"L\.T\(\s*{text}\s*,\s*{text}\s*\)")
            .Concat(System.Text.RegularExpressions.Regex.Matches(xaml, @"ui:Tr\s+'((?:[^'\\]|\\.)*)'\s*,\s*'((?:[^'\\]|\\.)*)'"))
            .Select(m => (Pt: m.Groups[1].Value, En: m.Groups[2].Value)).ToList();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(source, $@"L\.N\([^,""]+,\s*{text}\s*,\s*{text}\s*,\s*{text}\s*,\s*{text}\s*\)"))
        {
            pairs.Add((m.Groups[1].Value, m.Groups[3].Value));
            pairs.Add((m.Groups[2].Value, m.Groups[4].Value));
        }
        pairs.AddRange(Changes.All.SelectMany(c => new[] { (c.TitlePt, c.TitleEn), (c.TextPt, c.TextEn) }));
        var written = pairs.Where(p => p.Pt != p.En).Select(p => p.En).ToHashSet(StringComparer.Ordinal);
        var twice = pairs.Where(p => p.Pt == p.En).Select(p => p.En).ToHashSet(StringComparer.Ordinal);
        return Turkish.Keys.Where(key => !Portuguese.Has(key)
            && (twice.Contains(key) || !written.Contains(key) && (source.Contains($"\"{key}\"", StringComparison.Ordinal) || xaml.Contains($"'{key}'", StringComparison.Ordinal))))
            .ToArray();
    }
    /// <summary>Os .cs do repositorio nas pastas dadas, sem bin/obj. Null = rodou fora do repositorio.</summary>
    private static List<string>? SourceFiles(params string[] dirs)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "BatteryTray"))) root = root.Parent;
        if (root is null) return null;
        return dirs
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root.FullName, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
    }

    private static void Report(string name, bool ok, string detail)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {name}"); }
        else { _failed++; Console.WriteLine($"  FALHA {name}: {detail}"); }
    }
}
