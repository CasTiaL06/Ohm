namespace BatteryTray.Core;

public enum ValueKind
{
    /// <summary>Numero + barra continua.</summary>
    Percent,
    /// <summary>Palavra num chip + 3 blocos (XInput). Nunca vira percentual.</summary>
    Band,
    /// <summary>"no cabo", sem numero.</summary>
    Cable,
}

/// <summary>Uma linha da lista principal, ja decidida. Sem WPF: testada no diag.</summary>
public sealed record DeviceRowView(
    string Key,
    string Name,
    DeviceKind Kind,
    string Origin,
    ValueKind ValueKind,
    int Percent,
    int BandCount,
    string BandLabel,
    bool IsLive,
    bool IsStale,
    bool IsLow,
    string? Age,
    string? ChargeText,
    string? Note,
    string Tooltip)
{
    public bool IsCharging { get; init; }
    public DeviceKind? CustomIcon { get; init; }
    public string? CustomAccent { get; init; }
    public bool IsBelowThreshold { get; init; }
    /// <summary>100% num aparelho que informa a carga: verde da identidade (lima), ideia do Daniel Palma (2026-11-16). Cabo sem percentual nao entra.</summary>
    public bool IsFull => ValueKind == ValueKind.Percent && Percent == 100 && ChargeText is not null;
}

/// <summary>Uma linha de "outros": plugado, sem valor, com o motivo.</summary>
public sealed record OtherRowView(string Key, string Name, DeviceKind Kind, string Reason);

/// <summary>Plugado, sem valor, de marca esperando licenca: fica a vista com "Permitir" (2026-11-12).</summary>
public sealed record ConsentRowView(string Key, string Name, DeviceKind Kind, string ConsentKey, string? LastKnown);

/// <summary>
/// Regras de exibicao do design v1, num lugar so:
/// faixa nao e' percentual, valor antigo parece antigo, sem dado vai para
/// "outros" com o motivo, desconectado nao aparece.
/// </summary>
public static class PanelView
{
    /// <summary>Acima disto uma leitura sob demanda vira "valor antigo".</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(15);

    /// <summary>Abrir o painel le de novo, uma vez, se a ultima leitura completa passou disto (2026-11-16, regra 1: gatilho da pessoa, nunca relogio).</summary>
    public static readonly TimeSpan ReadOnOpenAfter = TimeSpan.FromHours(1);

    public static bool ReadOnOpen(DateTime? lastReadingUtc, DateTime nowUtc) =>
        lastReadingUtc is { } last && nowUtc - last > ReadOnOpenAfter;

    public static List<DeviceRowView> MainRows(IEnumerable<DeviceEntry> devices, int threshold, DateTime nowUtc, Settings? settings = null)
    {
        var rows = devices.Where(d => d.ShowsBattery && settings?.PreferencesFor(d.Key)?.Hidden != true)
            .Select(d =>
            {
                var preference = settings?.PreferencesFor(d.Key);
                var row = Row(d, preference?.AlertThreshold ?? threshold, nowUtc);
                return row with { Name = preference?.Name ?? row.Name, Kind = preference?.Category ?? row.Kind,
                    CustomIcon = preference?.Icon, CustomAccent = preference?.Accent };
            }).ToList();
        rows.Sort((a, b) =>
        {
            bool pinA = settings?.PreferencesFor(a.Key)?.Pinned == true;
            bool pinB = settings?.PreferencesFor(b.Key)?.Pinned == true;
            if (pinA != pinB) return pinA ? -1 : 1;
            if (settings?.ChargingDevicesFirst == true && a.IsCharging != b.IsCharging)
                return a.IsCharging ? -1 : 1;
            int order = (settings?.PreferencesFor(a.Key)?.Order ?? int.MaxValue)
                .CompareTo(settings?.PreferencesFor(b.Key)?.Order ?? int.MaxValue);
            return order != 0 ? order : Compare(a, b);
        });
        return rows;
    }

    internal static string ClipboardSummary(IReadOnlyList<DeviceRowView> rows)
    {
        if (rows.Count == 0)
            return L.T("Nenhum aparelho com bateria", "No device with battery");

        var lines = new List<string>(rows.Count);
        foreach (var row in rows)
        {
            string value = row.ValueKind switch
            {
                ValueKind.Percent => L.Code == "tr" ? $"%{row.Percent}" : $"{row.Percent}%",
                ValueKind.Band => row.BandLabel,
                _ => L.T("no cabo", "wired"),
            };
            var fields = new[] { row.Name, value, Known.OriginLabel(row.Origin), row.IsStale ? row.Age : null };
            lines.Add(string.Join(" · ", fields.Where(field => !string.IsNullOrEmpty(field))));
        }
        return string.Join(Environment.NewLine, lines);
    }

    public static List<ConsentRowView> NeedConsent(IEnumerable<DeviceEntry> devices, Func<DeviceEntry, string?> pendingConsent, Settings? settings = null) =>
        devices.Where(d => d.IsConnected && settings?.PreferencesFor(d.Key)?.Hidden != true &&
            (d.ShowsAsOther || d.Reading.Status is ReadingStatus.NoData or ReadingStatus.Error))
            .Select(d => (Device: d, ConsentKey: pendingConsent(d)))
            .Where(row => row.ConsentKey is not null)
            .Select(row => new ConsentRowView(row.Device.Key,
                settings?.PreferencesFor(row.Device.Key)?.Name ?? row.Device.DisplayName, row.Device.Kind, row.ConsentKey!,
                row.Device.Cache is { Percent: int percent } cached
                    ? $"{L.T("Última leitura", "Last known reading")} · {(L.Code == "tr" ? $"%{percent}" : $"{percent}%")} · {ReadingCache.DescribeAge(cached.Age)}"
                    : null))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Sem valor e com o motivo; quem espera licenca vai para <see cref="NeedConsent"/>, nao para ca.</summary>
    public static List<OtherRowView> Others(IEnumerable<DeviceEntry> devices, Func<DeviceEntry, string?>? pendingConsent = null, Settings? settings = null) =>
        devices.Where(d => d.ShowsAsOther && pendingConsent?.Invoke(d) is null && settings?.PreferencesFor(d.Key)?.Hidden != true)
            .Select(d => new OtherRowView(d.Key, settings?.PreferencesFor(d.Key)?.Name ?? d.DisplayName,
                settings?.PreferencesFor(d.Key)?.Icon ?? settings?.PreferencesFor(d.Key)?.Category ?? d.Kind, Reason(d)))
            .OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    internal static DeviceRowView Row(DeviceEntry d, int threshold, DateTime nowUtc)
    {
        var r = d.Reading;
        bool fromCache = r.Status is ReadingStatus.NoData or ReadingStatus.Disconnected && d.Cache?.HasValue == true;
        DateTime observed = fromCache ? d.Cache!.TimestampUtc : r.EffectiveObservedUtc;
        TimeSpan age = nowUtc - observed;

        ValueKind kind;
        int percent = 0, bands = 0;
        string bandLabel = "";
        bool low = false;

        if (d.EffectivePercent is int p)
        {
            kind = ValueKind.Percent;
            percent = p;
            low = p < threshold;
        }
        else if (d.EffectiveLevel is { Length: > 0 } level)
        {
            kind = ValueKind.Band;
            bands = level switch { "FULL" => 3, "MEDIUM" => 2, "LOW" => 1, _ => 0 };
            bandLabel = Known.LevelLabelPtBr(level);
            low = bands <= 1;
        }
        else
        {
            kind = ValueKind.Cable;
        }

        bool stale = fromCache || age > StaleAfter;
        bool live = d.IsLive && !stale;

        bool charging = !fromCache && (!stale || ChargeFreshness.Announced(r, nowUtc)) && r.IsCharging;
        string? note = low && !charging
            ? (kind == ValueKind.Percent ? L.T($"abaixo de {threshold}%", $"below {threshold}%") : L.T("bateria baixa", "low battery"))
            : stale ? r.Detail : null;

        return new DeviceRowView(
            Key: d.Key,
            Name: d.DisplayName,
            Kind: d.Kind,
            Origin: d.Origin,
            ValueKind: kind,
            Percent: percent,
            BandCount: bands,
            BandLabel: bandLabel,
            IsLive: live,
            IsStale: stale,
            IsLow: low && !charging,
            Age: live ? null : Age(age),
            ChargeText: charging ? L.T("carregando", "charging") : fromCache || r.IsCharging ? null : r.ChargeText,
            Note: note,
            Tooltip: Tooltip(d))
        {
            IsCharging = charging,
            IsBelowThreshold = low,
        };
    }

    /// <summary>Percentuais do mais fraco ao mais forte, depois faixas, depois cabo.</summary>
    private static int Compare(DeviceRowView a, DeviceRowView b)
    {
        int c = Rank(a).CompareTo(Rank(b));
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
    }

    private static int Rank(DeviceRowView r) => r.ValueKind switch
    {
        ValueKind.Percent => r.Percent,
        ValueKind.Band => 1000 + r.BandCount,
        _ => 2000,
    };

    public static string Age(TimeSpan age)
    {
        if (age.TotalSeconds < 45) return L.T("agora", "now");
        if (age.TotalMinutes < 60) return L.T($"há {Math.Max(1, (int)age.TotalMinutes)} min", $"{Math.Max(1, (int)age.TotalMinutes)} min ago");
        if (age.TotalHours < 24) return L.T($"há {(int)age.TotalHours} h", $"{(int)age.TotalHours} h ago");
        return L.T($"há {(int)age.TotalDays} d", $"{(int)age.TotalDays} d ago");
    }

    internal static string Reason(DeviceEntry d)
    {
        var r = d.Reading;
        if (!d.IsConnected)
            return L.T("O aparelho não está conectado.", "The device is disconnected.");
        return r.Status switch
        {
            ReadingStatus.Unsupported when ReferenceEquals(r, BatteryReading.Unsupported) || string.IsNullOrWhiteSpace(r.Detail)
                => L.T("A leitura da bateria ainda não é compatível.", "Battery reporting is not yet supported."),
            ReadingStatus.Unsupported => Sentence(r.Detail!),
            ReadingStatus.Error when string.IsNullOrWhiteSpace(r.Detail)
                => L.T("A bateria não pôde ser lida temporariamente.", "The battery reading is temporarily unavailable."),
            ReadingStatus.Error => Sentence(L.T($"erro ao ler: {r.Detail}", $"error reading: {r.Detail}")),
            _ => string.IsNullOrWhiteSpace(r.Detail) ? L.T("Sem dado agora.", "No data right now.") : Sentence(L.T($"sem dado agora: {r.Detail}", $"no data right now: {r.Detail}")),
        };
    }

    private static string Tooltip(DeviceEntry d)
    {
        var lines = new List<string> { d.DisplayName };
        if (!string.IsNullOrWhiteSpace(d.Reading.Detail)) lines.Add(Sentence(d.Reading.Detail));
        if (!string.IsNullOrWhiteSpace(d.HardwareId)) lines.Add(d.HardwareId);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Primeira letra maiuscula e ponto final, sem duplicar o ponto.</summary>
    internal static string Sentence(string text)
    {
        string s = text.Trim();
        if (s.Length == 0) return s;
        s = char.ToUpper(s[0]) + s[1..];
        return s.EndsWith('.') ? s : s + ".";
    }
}
