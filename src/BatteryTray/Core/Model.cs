using BatteryTray.Interop;

namespace BatteryTray.Core;

public enum ReadingStatus
{
    /// <summary>Valor lido agora, confiavel.</summary>
    Ok,
    /// <summary>Dispositivo no cabo / carregando: percentual nao se aplica.</summary>
    Charging,
    /// <summary>Nao veio nada nesta leitura; se houver cache, ele e' exibido com a idade.</summary>
    NoData,
    /// <summary>Existe provider, mas o dispositivo nao esta presente agora.</summary>
    Disconnected,
    /// <summary>Nenhum provider conhece este VID:PID.</summary>
    Unsupported,
    /// <summary>Falha ao tentar ler.</summary>
    Error,
}

/// <summary>What a device says about its power, when it tells all three apart.</summary>
internal enum PlugState
{
    Unplugged,
    Charging,
    /// <summary>Full and still on the cable.</summary>
    Full,
}

/// <summary>Resultado de uma tentativa de leitura. Imutavel.</summary>
public sealed class BatteryReading
{
    private readonly DateTime _createdUtc = DateTime.UtcNow;
    public ReadingStatus Status { get; init; }

    /// <summary>Percentual 0-100 quando o dispositivo entrega percentual.</summary>
    public int? Percent { get; init; }

    /// <summary>Faixa grosseira (XInput: EMPTY/LOW/MEDIUM/FULL) quando nao ha percentual.</summary>
    public string? Level { get; init; }

    /// <summary>Explicacao curta para a UI (motivo do NoData, tipo de bateria, etc).</summary>
    public string? Detail { get; init; }

    /// <summary>The device has no battery at all, so it is not one Ohm still has to learn.</summary>
    public bool NoBattery { get; init; }

    /// <summary>
    /// Quando o relatorio foi realmente capturado. Null usa a criacao da leitura. Um listener
    /// passivo pode ter visto o valor ha minutos: e' esse instante que vale,
    /// nao o da chamada do Refresh -- caso contrario a UI diria "lido agora"
    /// para um numero antigo.
    /// </summary>
    public DateTime? ObservedUtc { get; init; }

    public DateTime EffectiveObservedUtc => ObservedUtc ?? _createdUtc;

    /// <summary>"carregando" / "carga completa" quando o aparelho informa, junto do percentual.</summary>
    public string? ChargeText { get; init; }
    internal bool ConfirmedCharging { get; init; }
    internal bool ChargingStateKnown { get; init; }
    internal bool InvalidReportedPercent { get; init; }

    /// <summary>Charging, or full and still plugged in. Also false when the device does not say (<see cref="ChargingStateKnown"/>).</summary>
    internal bool OnCable => ConfirmedCharging || ChargingStateKnown && ChargeText is not null;

    /// <summary>
    /// "Not charging" from this device means that the cable is out. Most devices also say it when the battery is full and
    /// still plugged in.
    /// </summary>
    internal bool SaysUnplugged { get; init; }

    /// <summary>
    /// When the device itself announced the charging state (cable plugged/unplugged). The percentage keeps its own age in
    /// <see cref="ObservedUtc"/>; this one only says how long the charging state can be trusted.
    /// </summary>
    internal DateTime? ChargeAnnouncedUtc { get; init; }
    public bool IsCharging => Status == ReadingStatus.Charging ||
        (Status == ReadingStatus.Ok && !string.IsNullOrEmpty(ChargeText) && (Percent is < 100 || Percent is null && ConfirmedCharging));

    /// <summary>Transporte confirmado pelo relatorio, quando o mesmo VID:PID usa mais de um.</summary>
    public string? Origin { get; init; }

    public static BatteryReading Percentage(int percent, string? detail = null, DateTime? observedUtc = null,
        string? chargeText = null, string? origin = null, bool? confirmedCharging = null, bool? chargingStateKnown = null,
        DateTime? chargeAnnouncedUtc = null, bool saysUnplugged = false) =>
        new() { Status = ReadingStatus.Ok, Percent = Math.Clamp(percent, 0, 100), Detail = detail,
            ObservedUtc = observedUtc, ChargeText = chargeText, Origin = origin,
            InvalidReportedPercent = percent is < 0 or > 100, ChargeAnnouncedUtc = chargeAnnouncedUtc,
            ChargingStateKnown = chargingStateKnown ?? confirmedCharging.HasValue, SaysUnplugged = saysUnplugged,
            ConfirmedCharging = confirmedCharging ?? (chargeText is not null && chargeText == L.T("carregando", "charging")) };

    /// <summary>A percentage with a plain "charging: yes / no". Null: the device was not asked, did not answer or said something unknown.</summary>
    internal static BatteryReading WithCharging(int percent, bool? charging) =>
        Percentage(percent, chargeText: charging == true ? L.T("carregando", "charging") : null, confirmedCharging: charging);

    /// <summary>A percentage from a device that tells "full and still plugged in" apart from use. Null: an error or an unknown code.</summary>
    internal static BatteryReading WithPlugState(int percent, PlugState? state, string? detail = null, string? origin = null, DateTime? observedUtc = null) =>
        Percentage(percent, detail, observedUtc, origin: origin, saysUnplugged: true, chargeText: ChargeTextOf(state),
            confirmedCharging: state is null ? null : state == PlugState.Charging);

    private static string? ChargeTextOf(PlugState? state) => state switch
    {
        PlugState.Charging => L.T("carregando", "charging"),
        PlugState.Full => L.T("carga completa", "fully charged"),
        _ => null,
    };

    public static BatteryReading Coarse(string level, string? detail = null) =>
        new() { Status = ReadingStatus.Ok, Level = level, Detail = detail };

    /// <summary>A coarse level from a device that also tells whether it is charging.</summary>
    internal static BatteryReading CoarseWithPlugState(string level, PlugState state, string? detail = null, string? origin = null) =>
        new() { Status = ReadingStatus.Ok, Level = level, Detail = detail, Origin = origin, ChargeText = ChargeTextOf(state),
            ChargingStateKnown = true, ConfirmedCharging = state == PlugState.Charging };

    public static BatteryReading Charging(string? detail = null) =>
        new() { Status = ReadingStatus.Charging, Detail = detail };

    public static BatteryReading NoData(string? detail = null) =>
        new() { Status = ReadingStatus.NoData, Detail = detail };

    public static BatteryReading Disconnected(string? detail = null) =>
        new() { Status = ReadingStatus.Disconnected, Detail = detail };

    public static BatteryReading Error(string detail) =>
        new() { Status = ReadingStatus.Error, Detail = detail };

    public static readonly BatteryReading Unsupported =
        new() { Status = ReadingStatus.Unsupported, Detail = L.T("sem provider para este VID:PID", "no provider for this VID:PID") };
}

/// <summary>Contexto entregue ao provider no momento da leitura.</summary>
public sealed class ReadContext
{
    public required IReadOnlyList<HidCollection> AllCollections { get; init; }

    /// <summary>Colecoes cujo VID:PID o provider reivindicou.</summary>
    public required IReadOnlyList<HidCollection> Claimed { get; init; }

    /// <summary>Preferencias do usuario (ex.: manter listeners passivos abertos).</summary>
    public required Settings Settings { get; init; }

    public IEnumerable<HidCollection> Find(ushort vid, ushort pid) =>
        AllCollections.Where(c => c.Vid == vid && c.Pid == pid);

    public bool IsPresent(ushort vid, ushort pid) =>
        AllCollections.Any(c => c.Vid == vid && c.Pid == pid);
}

/// <summary>
/// Um provider de bateria para uma familia de hardware.
/// Regra absoluta: provider nao escreve no dispositivo por conta propria. A unica
/// escrita e a pergunta de bateria, pela porta unica Interop/HidRequest.cs.
/// </summary>
public interface IBatteryProvider
{
    /// <summary>Nome tecnico do provider (aparece no diagnostico).</summary>
    string Name { get; }

    /// <summary>VID:PIDs que este provider reivindica.</summary>
    IReadOnlyList<(ushort Vid, ushort Pid)> SupportedIds { get; }

    /// <summary>
    /// Chave logica estavel do dispositivo. Varios VID:PID podem colapsar na
    /// mesma chave (ex.: dongle vs. cabo do mesmo mouse).
    /// </summary>
    string LogicalKey(ushort vid, ushort pid);

    /// <summary>Nome amigavel para a UI.</summary>
    string DisplayName(ReadContext ctx);

    /// <summary>Le a bateria. Chamado apenas sob demanda, nunca em laco de fundo.</summary>
    BatteryReading Read(ReadContext ctx);
}

/// <summary>
/// Provider que nao e' descoberto pela enumeracao HID (ex.: XInput, que expoe
/// slots em vez de colecoes). Ele mesmo descobre e le seus dispositivos.
/// </summary>
public interface IStandaloneProvider
{
    string Name { get; }
    /// <param name="collections">Colecoes HID ja enumeradas neste Refresh, para cruzar presenca sem varrer de novo.</param>
    IEnumerable<DeviceEntry> Discover(IReadOnlyList<HidCollection> collections);

    /// <summary>Este provider ja lista este VID:PID: a varredura HID nao cria a linha "sem suporte".</summary>
    bool Handles(ushort vid, ushort pid) => false;
}

/// <summary>Tipo do aparelho, so para o icone da linha.</summary>
public enum DeviceKind
{
    Generic,
    Mouse,
    Keyboard,
    Headset,
    Gamepad,
    Microphone,
    // The numbers are stored in settings.json: add new kinds at the end.
    Earbuds,
    Speaker,
    Phone,
    Watch,
    Pen,
}

/// <summary>Um dispositivo mostrado na UI, com o resultado da ultima tentativa.</summary>
public sealed class DeviceEntry
{
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public string HardwareId { get; init; } = "";
    public string ProviderName { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public Guid? ContainerId { get; init; }
    public required BatteryReading Reading { get; set; }

    public DeviceKind Kind { get; init; }

    /// <summary>Por onde o valor chega: "Dongle", "Bluetooth", "Cabo", "Adaptador".</summary>
    public string Origin { get; init; } = "";

    /// <summary>
    /// O valor se atualiza sozinho, sem tocar no aparelho: escuta passiva
    /// aberta ou Bluetooth lido do que o Windows ja guardou. As outras linhas
    /// so mudam num Atualizar.
    /// </summary>
    public bool IsLive { get; init; }

    /// <summary>
    /// The level comes from Windows, not from the device: Windows keeps the last one until the device reports another,
    /// which can take hours while it is connected and in use.
    /// </summary>
    internal bool IsBluetooth => Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Read through its own USB cable, so it is plugged in, whatever it says about charging.</summary>
    internal bool OnUsbCable => Origin == "Cabo";

    /// <summary>Ultimo valor conhecido em disco, usado quando a leitura de agora nao trouxe nada.</summary>
    public CachedReading? Cache { get; set; }

    /// <summary>Ordem de exibicao: suportados primeiro.</summary>
    public bool IsSupported => Reading.Status != ReadingStatus.Unsupported;

    /// <summary>
    /// O dispositivo esta presente no barramento AGORA. Falso apenas para as
    /// linhas-fantasma (provider conhecido cujo hardware nao apareceu na
    /// enumeracao desta leitura).
    /// </summary>
    public bool IsConnected { get; init; }

    /// <summary>Tem algum valor de bateria para mostrar (lido agora ou do cache).</summary>
    public bool HasBatteryValue =>
        Reading.Status == ReadingStatus.Charging ||
        EffectivePercent.HasValue ||
        EffectiveLevel is { Length: > 0 };

    /// <summary>
    /// Criterio da lista principal do painel: plugado agora E com bateria para
    /// mostrar.
    /// </summary>
    public bool ShowsBattery => IsConnected && HasBatteryValue;

    /// <summary>
    /// Criterio da secao "outros": esta plugado agora, mas nao tem valor para
    /// mostrar (sem suporte, ou suportado e sem leitura ainda).
    ///
    /// Quem NAO esta plugado nao aparece no painel de jeito nenhum. O valor
    /// continua no cache e volta assim que o aparelho voltar; o que nao faz
    /// sentido e' encher a lista de aparelho que nao esta ali.
    /// </summary>
    public bool ShowsAsOther => IsConnected && !HasBatteryValue;

    /// <summary>Percentual a exibir agora: o lido, ou o do cache se a leitura veio vazia.</summary>
    public int? EffectivePercent =>
        Reading.Percent ?? (Reading.Status is ReadingStatus.NoData or ReadingStatus.Disconnected ? Cache?.Percent : null);

    internal DateTime? LastSuccessfulReadingUtc(DateTime? history = null)
    {
        DateTime? last = Reading.Status == ReadingStatus.Ok && !Reading.InvalidReportedPercent
            ? Reading.EffectiveObservedUtc : null;
        if (Cache is { HasValue: true } cache && (last is null || cache.TimestampUtc > last))
            last = cache.TimestampUtc;
        return history is { } recorded && (last is null || recorded > last) ? recorded : last;
    }

    /// <summary>A new entry with the same identity and a different reading. The old entry stays as it was, so "was it charging before?" comparisons keep working.</summary>
    internal DeviceEntry WithReading(BatteryReading reading, bool? connected = null, bool? live = null) => new()
    {
        Key = Key, DisplayName = DisplayName, HardwareId = HardwareId, ProviderName = ProviderName,
        Manufacturer = Manufacturer, ContainerId = ContainerId, Reading = reading, Kind = Kind,
        Origin = Origin, IsLive = live ?? IsLive, Cache = Cache, IsConnected = connected ?? IsConnected,
    };

    public string? EffectiveLevel =>
        Reading.Level ?? (Reading.Status is ReadingStatus.NoData or ReadingStatus.Disconnected ? Cache?.Level : null);

    /// <summary>Valor numerico so para ordenar e colorir o icone.</summary>
    public int? SortPercent =>
        EffectivePercent ?? (EffectiveLevel is { Length: > 0 } lvl ? Known.ApproxPercentForLevel(lvl) : null);
}
