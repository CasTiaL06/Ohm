using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Providers;

/// <summary>
/// Fones Arctis e mouses sem fio da SteelSeries (VID 1038). Uma pergunta por
/// aparelho e por leitura, pela porta do <see cref="HidRequest"/>: escreve o
/// pedido na colecao vendor da interface certa e pega o primeiro relatorio
/// que voltar nela.
///
/// Formatos (so o formato; nada de codigo copiado):
///   fones  -> HeadsetControl (GPL-3.0), lib/devices/steelseries_*.hpp
///   mouses -> rivalcfg (WTFPL), rivalcfg/devices/*.py
/// Os indices abaixo sao os desses projetos, que usam hidapi: com report id 0
/// o hidapi tira o byte do id da resposta, entao aqui ele tambem sai antes de
/// ler (ver <see cref="Normalize"/>).
///
/// Fora por ora: Arctis 9 e Arctis Pro Wireless (colecao sem usage vendor
/// conhecida e, no Pro, duas perguntas por leitura). Sem SteelSeries nesta
/// casa: quem confirma sao os testadores.
///
/// Avisos do proprio fone (so Arctis Nova 5, dongle 1038:2232), na colecao FF00/01, sem ninguem perguntar:
///   BB 01 / BB 03  cabo plugado / desplugado   (4 de 4 ensaios, OhmHidWatch 2026-12-03)
///   B7 pp          percentual pp                (97..100 durante a carga, um a cada ~135 s, 2026-12-09)
///   B9 03 / B9 02  fone ligado / desligado      (2 de 2 ciclos, 2026-12-09)
/// O terceiro byte foi sempre 02 ou 03. Os mesmos numeros aparecem na resposta "B0" lida logo depois de ligar
/// (B0 03 03 61 03 = ligado, 97%, sem carga). NAO consta de documentacao do fabricante: so os valores vistos valem,
/// qualquer outro e' ignorado. Escuta passiva, nada e' enviado ao fone.
/// </summary>
public sealed class SteelSeriesProvider : IStandaloneProvider, IChargeEventSource
{
    private const ushort Vid = 0x1038;
    private const ushort Nova5Dongle = 0x2232;
    private readonly ChargeEventListener _chargeEvents;

    public SteelSeriesProvider() : this(null, null) { }

    /// <summary>With a fake report source: --selftest replays captures through the whole path.</summary>
    internal SteelSeriesProvider(Func<HidCollection, Action<byte[]>, IReportSource?>? open, Func<string, bool>? isOpen) =>
        _chargeEvents = new ChargeEventListener(IsNova5ChargeChannel, Nova5Announcement, open, isOpen);

    private static bool IsNova5ChargeChannel(HidCollection c) =>
        c.Vid == Vid && c.Pid == Nova5Dongle && c.UsagePage == 0xFF00 && c.Usage == 0x01;

    /// <summary>O que o relatorio avisa, ou null = nao entendido. Aceita com ou sem o byte de report id 0.</summary>
    internal static Announcement? Nova5Announcement(byte[] report)
    {
        byte[] d = report.Length > 0 && report[0] == 0x00 ? report[1..] : report;
        if (d.Length < 3 || d[2] is not (0x02 or 0x03)) return null;
        return (d[0], d[1]) switch
        {
            (0xBB, 0x01) => new Announcement(Charging: true),
            (0xBB, 0x03) => new Announcement(Charging: false),
            (0xB7, >= 1 and <= 100) => new Announcement(Percent: d[1]),
            (0xB9, 0x03) => new Announcement(On: true),
            (0xB9, 0x02) => new Announcement(On: false),
            _ => null,
        };
    }

    public event Action? ChargeChanged
    {
        add => _chargeEvents.Changed += value;
        remove => _chargeEvents.Changed -= value;
    }

    public void EnsureListening(IReadOnlyList<HidCollection> collections) => _chargeEvents.Ensure(collections);
    public void StopListening() => _chargeEvents.Stop();
    public bool IsListening => _chargeEvents.IsListening;
    public ushort VendorId => Vid;
    public DateTime? LastAnnouncementUtc => _chargeEvents.LastHeardUtc;
    public DeviceAnnouncements? Latest(string deviceKey) =>
        string.Equals(deviceKey, $"steelseries:{Nova5Dongle:X4}", StringComparison.OrdinalIgnoreCase) ? _chargeEvents.Announced : null;

    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Null = o aparelho esta desligado ou fora do alcance da base.</summary>
    internal delegate BatteryReading? Parser(byte[] d, ushort pid);

    internal sealed record Spec(string Name, ushort[] Pids, int Interface, ushort UsagePage, byte[] Request, Parser Parse, DeviceKind Kind, bool Wired = false,
        byte[]? Echo = null)
    {
        /// <summary>
        /// E' a resposta da nossa pergunta? O SteelSeries GG conversa no mesmo canal (respostas 10, 20, 22, 36, A0, A6
        /// capturadas em 2026-12-09) e o texto da versao "10 30 2E 30" passava por 48%. Echo = comeco da
        /// resposta, so onde uma captura confirmou.
        /// </summary>
        internal bool IsReply(byte[] raw)
        {
            var d = Normalize(Request, raw);
            return raw.Length >= 2 && (Echo is null || d.AsSpan().StartsWith(Echo));
        }
    }

    private static readonly byte[] NovaStatus = { 0x00, 0xB0 };
    private static readonly byte[] OmniStatus = { 0x01, 0xB0 };

    private static readonly Spec[] Specs =
    {
        // --- fones (HeadsetControl) ---
        new("SteelSeries Arctis 1/7X/7P", new ushort[] { 0x12B3, 0x12B6, 0x12D7, 0x12D5 }, 3, 0xFF43, new byte[] { 0x06, 0x12 }, Arctis1, DeviceKind.Headset),
        new("SteelSeries Arctis 7/Pro", new ushort[] { 0x1260, 0x12AD, 0x1252, 0x1280 }, 5, 0xFF43, new byte[] { 0x06, 0x18 }, Arctis7, DeviceKind.Headset),
        new("SteelSeries Arctis 7+", new ushort[] { 0x220E, 0x2212, 0x2216, 0x2236 }, 3, 0xFFC0, NovaStatus, Arctis7Plus, DeviceKind.Headset),
        new("SteelSeries Arctis Nova 7", new ushort[] { 0x2202, 0x22A1, 0x227E, 0x2206, 0x2258, 0x229E, 0x22AD, 0x223A, 0x22A9, 0x227A, 0x22A4, 0x22A5, 0x220A, 0x22A7, 0x2298 }, 3, 0xFFC0, NovaStatus, Nova7, DeviceKind.Headset),
        new("SteelSeries Arctis Nova 5", new ushort[] { 0x2232, 0x2253 }, 3, 0xFFC0, NovaStatus, Nova5, DeviceKind.Headset, Echo: new byte[] { 0xB0 }),
        new("SteelSeries Arctis Nova 3P/3X Wireless", new ushort[] { 0x2269, 0x226D }, 3, 0xFFC0, NovaStatus, Nova5, DeviceKind.Headset),
        new("SteelSeries Arctis GameBuds", new ushort[] { 0x230A }, 3, 0xFFC0, NovaStatus, GameBuds, DeviceKind.Earbuds),
        new("SteelSeries Arctis Nova Pro Wireless", new ushort[] { 0x12E0, 0x12E5 }, 4, 0, new byte[] { 0x06, 0xB0 }, NovaPro, DeviceKind.Headset),
        // Joule 0.2.6 (#332, #74): the format is in HeadsetControl and in one capture. SteelSeries GG uses the same channel, so the reply must repeat 01 B0.
        new("SteelSeries Arctis Nova Pro Omni", new ushort[] { 0x2290 }, 3, 0xFFC0, OmniStatus, NovaProOmni, DeviceKind.Headset, Echo: OmniStatus),

        // --- mouses (rivalcfg) ---
        new("SteelSeries Aerox 3 Wireless", new ushort[] { 0x1838, 0x1878 }, 3, 0, new byte[] { 0x00, 0xD2 }, Aerox, DeviceKind.Mouse),
        new("SteelSeries Aerox 3 Wireless", new ushort[] { 0x183A, 0x187A }, 3, 0, new byte[] { 0x00, 0x92 }, Aerox, DeviceKind.Mouse, Wired: true),
        new("SteelSeries Aerox 5 Wireless", new ushort[] { 0x1852, 0x185C, 0x1860 }, 3, 0, new byte[] { 0x00, 0xD2 }, Aerox, DeviceKind.Mouse),
        new("SteelSeries Aerox 5 Wireless", new ushort[] { 0x1854, 0x185E, 0x1862 }, 3, 0, new byte[] { 0x00, 0x92 }, Aerox, DeviceKind.Mouse, Wired: true),
        new("SteelSeries Aerox 9 Wireless", new ushort[] { 0x1858, 0x1874 }, 3, 0, new byte[] { 0x00, 0xD2 }, Aerox, DeviceKind.Mouse),
        new("SteelSeries Aerox 9 Wireless", new ushort[] { 0x185A, 0x1876 }, 3, 0, new byte[] { 0x00, 0x92 }, Aerox, DeviceKind.Mouse, Wired: true),
        new("SteelSeries Prime Wireless", new ushort[] { 0x1840, 0x1848 }, 3, 0, new byte[] { 0x00, 0xD2 }, Aerox, DeviceKind.Mouse),
        new("SteelSeries Prime Wireless", new ushort[] { 0x1842, 0x184A }, 3, 0, new byte[] { 0x00, 0x92 }, Aerox, DeviceKind.Mouse, Wired: true),
        new("SteelSeries Rival 3 Wireless", new ushort[] { 0x1830, 0x1872 }, 3, 0, new byte[] { 0x00, 0xAA, 0x01 }, Rival, DeviceKind.Mouse),
        new("SteelSeries Rival 650 Wireless", new ushort[] { 0x1726 }, 0, 0, new byte[] { 0x00, 0xAA, 0x01 }, Rival, DeviceKind.Mouse),
        new("SteelSeries Rival 650 Wireless", new ushort[] { 0x172B }, 0, 0, new byte[] { 0x00, 0xAA, 0x01 }, Rival, DeviceKind.Mouse, Wired: true),
    };

    private static readonly Dictionary<ushort, Spec> ByPid = Specs.SelectMany(s => s.Pids.Select(p => (p, s))).ToDictionary(x => x.p, x => x.s);

    internal static Spec? SpecFor(ushort pid) => ByPid.GetValueOrDefault(pid);

    public string Name => "SteelSeries";

    public bool Handles(ushort vid, ushort pid) => vid == Vid && ByPid.ContainsKey(pid);

    public IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections)
    {
        var found = new List<DeviceEntry>();
        var byPid = collections.Where(c => Handles(c.Vid, c.Pid)).GroupBy(c => c.Pid);
        // O mesmo mouse no cabo e no dongle vira uma linha so: le o cabo, e o dongle so se o cabo nao responder.
        foreach (var byModel in byPid.GroupBy(g => ByPid[g.Key].Name))
        {
            DeviceEntry? entry = null;
            foreach (var group in byModel.OrderByDescending(g => ByPid[g.Key].Wired))
            {
                var spec = ByPid[group.Key];
                var reading = Read(spec, group.Key, group.ToList(), out bool off);
                // Only a device that will announce its return may leave the list while its receiver stays plugged in.
                bool gone = off && group.Key == Nova5Dongle && IsListening;
                entry = Entry(spec, group.Key, gone ? BatteryReading.Disconnected(reading.Detail) : reading, connected: !gone);
                if (entry.Reading.Status == ReadingStatus.Ok) break;
            }
            found.Add(entry!);
        }
        return found;
    }

    private static BatteryReading Read(Spec spec, ushort pid, List<HidCollection> cols, out bool off)
    {
        off = false;
        string mi = $"&mi_{spec.Interface:D2}";
        var target = cols.FirstOrDefault(c => HidRequest.IsVendor(c)
                                              && c.OutputLen >= spec.Request.Length && c.InputLen > 0
                                              && (spec.UsagePage == 0 || c.UsagePage == spec.UsagePage)
                                              && c.Path.Contains(mi, StringComparison.OrdinalIgnoreCase));
        if (target is null) return BatteryReading.NoData(L.T("não achei o canal de bateria deste aparelho", "couldn’t find this device’s battery channel"));
        if (HidRequest.BatteryQueryRestriction(target) is { } restriction) return BatteryReading.NoData(restriction);

        using var session = HidRequest.Open(new[] { target });
        if (session is null) return BatteryReading.NoData(L.T("o canal de bateria não abriu", "the battery channel didn’t open"));

        var reply = session.Ask(target, spec.Request, spec.IsReply, AskTimeout);
        if (reply is null) return BatteryReading.NoData(L.T("não respondeu; ligue o aparelho e atualize", "didn’t answer; turn the device on and refresh"));

        BatteryReading? reading;
        try { reading = spec.Parse(Normalize(spec.Request, reply), pid); }
        catch (IndexOutOfRangeException) { reading = BatteryReading.NoData(L.T("resposta curta demais", "reply too short")); }
        off = reading is null;
        return reading ?? BatteryReading.NoData(L.T("desligado ou longe da base; ligue e atualize", "off or far from the base; turn it on and refresh"));
    }

    /// <summary>Pedido com report id 0: tira o byte do id da resposta, como o hidapi faz.</summary>
    internal static byte[] Normalize(byte[] request, byte[] reply) =>
        request[0] == 0x00 && reply.Length > 0 && reply[0] == 0x00 ? reply[1..] : reply;

    private DeviceEntry Entry(Spec spec, ushort pid, BatteryReading reading, bool connected) => new()
    {
        Key = $"steelseries:{pid:X4}",
        DisplayName = spec.Name,
        HardwareId = BatteryTray.Core.Known.Id(Vid, pid),
        ProviderName = Name,
        Reading = reading,
        IsConnected = connected,
        IsLive = pid == Nova5Dongle && IsListening && _chargeEvents.Announced?.Level is not null,
        Kind = spec.Kind,
        Origin = spec.Wired ? "Cabo" : "Dongle",
    };

    /// <summary>A value outside 0 to 100 is not a level: no data, never 0 % or 100 %.</summary>
    private static BatteryReading Pct(int pct, bool? charging) => pct is < 0 or > 100
        ? BatteryReading.NoData(L.T($"nível fora da faixa ({pct})", $"level out of range ({pct})"))
        : BatteryReading.WithCharging(pct, charging);

    /// <summary>Niveis 0..4 viram 0/25/50/75/100. Above the maximum it passes 100, which <see cref="Pct"/> turns down.</summary>
    private static int Steps(int level, int max) => level * 100 / max;

    internal static BatteryReading? Arctis1(byte[] d, ushort _) => d[2] == 0x01 ? null : Pct(d[3], null);

    /// <summary>With the headset off the receiver answers 0 (Joule 0.2.5, #326). So 0 is "off", never 0 %.</summary>
    internal static BatteryReading? Arctis7(byte[] d, ushort _) => d[2] == 0x00 ? null : Pct(d[2], null);

    internal static BatteryReading? Arctis7Plus(byte[] d, ushort _) => d[1] == 0x01 ? null : Pct(Steps(d[2], 4), d[3] == 0x01);

    private static readonly HashSet<ushort> Nova7Steps = new() { 0x2202, 0x2206, 0x220A, 0x223A, 0x227A, 0x22A4 };

    internal static BatteryReading? Nova7(byte[] d, ushort pid) =>
        d[3] == 0x00 ? null : Pct(Nova7Steps.Contains(pid) ? Steps(d[2], 4) : d[2], d[3] is 0x01 or 0x02);

    internal static BatteryReading? Nova5(byte[] d, ushort _) => d[1] == 0x02 ? null
        : BatteryReading.WithPlugState(d[3], d[4] != 0x01 ? PlugState.Unplugged : d[3] == 100 ? PlugState.Full : PlugState.Charging);

    /// <summary>Fone ativo (fora do estojo) = 3; mostra o mais fraco dos dois.</summary>
    internal static BatteryReading? GameBuds(byte[] d, ushort _)
    {
        var active = new List<int>();
        if (d[3] == 0x03) active.Add(d[5]);
        if (d[4] == 0x03) active.Add(d[6]);
        return active.Count == 0 ? null : Pct(active.Min(), null);
    }

    internal static BatteryReading? NovaPro(byte[] d, ushort _) => d[15] == 0x01 ? null : Pct(Steps(d[6], 8), d[15] == 0x02);

    /// <summary>[6] is already a percentage; [15]: 1 off, 2 on the cable, 8 in use. Any other state: charging is not known.</summary>
    internal static BatteryReading? NovaProOmni(byte[] d, ushort _) => d[15] == 0x01 ? null : Pct(d[6], d[15] switch { 0x02 => true, 0x08 => false, _ => null });

    /// <summary>Aerox/Prime: [1] bit 7 = carregando, resto = nivel em passos de 5% a partir de 1. 0 = the receiver has no level (Joule 0.2.5, #106).</summary>
    internal static BatteryReading? Aerox(byte[] d, ushort _) => (d[1] & 0x7F) == 0
        ? BatteryReading.NoData(L.T("o mouse não informou o nível", "the mouse didn’t report its level"))
        : Pct(((d[1] & 0x7F) - 1) * 5, (d[1] & 0x80) != 0);

    internal static BatteryReading? Rival(byte[] d, ushort _) => Pct(d[0], d[2] != 0);
}
