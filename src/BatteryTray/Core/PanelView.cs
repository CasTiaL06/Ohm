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
    /// <summary>"about 14 h left" or "full in about 40 min"; null when it is not known.</summary>
    public string? Remaining { get; init; }
    /// <summary>Old, but still the latest there is: a connected Bluetooth device only sends a new level when it changes, and Windows keeps the last one.</summary>
    public bool IsHeld { get; init; }
    /// <summary>When the shown value was read.</summary>
    public DateTime? ObservedUtc { get; init; }
    /// <summary>Disconnected a short while ago and still shown with its last level.</summary>
    public bool IsGone { get; init; }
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

    /// <summary>Time left from the measured rate. Nothing for an old value, a level without percentage or too little history.</summary>
    public static string? Remaining(DeviceRowView row, BatteryRates rates)
    {
        if (row.ValueKind != ValueKind.Percent || row.IsStale && !row.IsHeld) return null;
        if (row.IsCharging || rates.Climbing)
            return row.Percent < 100 && HoursLeft(row.Percent, rates, charging: true, row.IsHeld) is { } toFull && Duration(toFull) is { } full
                ? L.T($"cheia em cerca de {full}", $"full in about {full}") : null;
        if (row.ChargeText is not null || row.Origin == "Cabo") return null; // still on the cable: full, or it does not say
        return HoursLeft(row.Percent, rates, charging: false, row.IsHeld) is { } toEmpty && Duration(toEmpty) is { } left
            ? L.T($"cerca de {left} restantes", $"about {left} left") : null;
    }

    /// <summary>
    /// After this much use (percent) without a new level, nothing is said about the time left any more. Many devices count
    /// in tens, and some use is slower than the average, so silence up to here is normal.
    /// </summary>
    private const double LongestSilentUse = 20;

    /// <summary>Hours until the battery is empty, or full while charging. Null when it is not known.</summary>
    /// <param name="held">The level is an old one that still stands: what was used since then is taken off.</param>
    internal static double? HoursLeft(int percent, BatteryRates rates, bool charging, bool held)
    {
        if ((charging ? rates.Charging : rates.Usage) is not { } rate || rate <= 0) return null;
        double silent = held ? rates.AtLevel : 0;
        double hours = (charging ? 100 - percent : percent) / rate - silent;
        return hours >= 0 && silent * rate <= LongestSilentUse ? hours : null;
    }

    /// <summary>From 10 hours on in steps of 5: whole percents do not measure a single hour that far ahead.</summary>
    internal static double RoundHours(double hours) => hours >= 10 ? Math.Round(hours / 5) * 5 : hours;

    private static string? Duration(double hours) => hours switch
    {
        > 24 * 60 => null, // two months from a few percent is not a measurement
        >= 47.5 => $"{Math.Round(hours / 24)} d",
        >= 10 => $"{RoundHours(hours)} h",
        >= 1.5 => $"{Math.Round(hours)} h",
        _ => $"{Math.Max(10, (int)Math.Round(hours * 6) * 10)} min",
    };

    /// <summary>The second line of a device: the one thing worth knowing now. The tooltip has the rest.</summary>
    /// <param name="reading">The device is being asked right now.</param>
    public static string Detail(DeviceRowView row, bool reading)
    {
        if (reading) return L.T("lendo…", "reading…");
        if (row.IsGone) return $"{L.T("Desconectado", "Disconnected")} · {row.Age}";
        if (row.ValueKind == ValueKind.Cable) return L.T("Sem dado de bateria.", "No battery data.").TrimEnd('.', '。');
        if (row.IsStale)
            return row.Remaining is { } held ? $"{held} · {row.Age}" : L.T($"lido {row.Age}", $"read {row.Age}");
        return row.Remaining ?? row.ChargeText ?? (row.IsLow ? row.Note : null) ?? Known.OriginLabel(row.Origin) ?? "";
    }

    /// <summary>The battery value as short text: percentage, band or "wired".</summary>
    public static string ValueText(DeviceRowView row) => row.ValueKind switch
    {
        ValueKind.Percent => L.Code == "tr" ? $"%{row.Percent}" : $"{row.Percent}%",
        ValueKind.Band => row.BandLabel,
        _ => L.T("no cabo", "wired"),
    };

    internal static string ClipboardSummary(IReadOnlyList<DeviceRowView> rows)
    {
        if (rows.Count == 0)
            return L.T("Nenhum aparelho com bateria", "No device with battery");

        var lines = new List<string>(rows.Count);
        foreach (var row in rows)
        {
            string value = ValueText(row);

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
            Tooltip: string.IsNullOrWhiteSpace(r.Detail) ? "" : Sentence(r.Detail))
        {
            ObservedUtc = new DateTime(observed.Ticks - observed.Ticks % TimeSpan.TicksPerMinute, observed.Kind),   // whole minutes: rows are drawn again when they differ
            IsCharging = charging,
            IsBelowThreshold = low,
            IsHeld = stale && !fromCache && d.IsConnected && d.IsBluetooth,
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

    /// <summary>What the row itself does not say: connection, when it was read, details. The name only when the row may cut it off.</summary>
    internal static string TooltipText(DeviceRowView row, DateTime nowUtc)
    {
        string? read = null;
        if (row.ObservedUtc is { Year: > 2000 } at)
        {
            var local = at.ToLocalTime();
            string when = local.Date == nowUtc.ToLocalTime().Date ? $"{local:t}" : $"{local:g}";
            read = L.T($"Última leitura às {when}", $"Last reading at {when}");
        }
        var lines = new[] { row.Name.Length > 26 ? row.Name : null, Known.OriginLabel(row.Origin), read,
            row.IsLive ? L.T("atualiza sozinho", "updates by itself") : null, row.IsLow ? row.Note : null, row.Tooltip };
        return string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrEmpty(line)).Distinct());
    }

    /// <summary>Primeira letra maiuscula e ponto final, sem duplicar o ponto.</summary>
    internal static string Sentence(string text)
    {
        string s = text.Trim();
        if (s.Length == 0) return s;
        s = char.ToUpper(s[0]) + s[1..];
        return s.EndsWith('.') || s.EndsWith('。') ? s : s + (L.Code == "zh-TW" ? "。" : ".");
    }
}
