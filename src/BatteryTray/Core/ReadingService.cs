using BatteryTray.Interop;

namespace BatteryTray.Core;

/// <summary>Aparelho que acabou de entrar, antes da leitura: o aviso mostra o nome com "Lendo...".</summary>
public sealed record Arriving(string Key, string Name, DeviceKind Kind, string HardwareId = "");

public sealed class RefreshResult
{
    public required IReadOnlyList<DeviceEntry> Devices { get; init; }
    public DateTime WhenUtc { get; init; } = DateTime.UtcNow;
    public string? FatalError { get; init; }

    /// <summary>Chaves que uma leitura de conexao acabou de ler: o aviso diz "conectou" mesmo se a linha ja existia (controle que foi para o cabo).</summary>
    public IReadOnlyCollection<string> Arrived { get; init; } = Array.Empty<string>();

    /// <summary>Rows whose device said by itself that it was switched on or off. Not a USB change, so the cable rule does not apply to them.</summary>
    internal IReadOnlyCollection<string> PowerChanged { get; init; } = Array.Empty<string>();

    internal RefreshResult KeepPreviousOnFailure(RefreshResult? previous)
    {
        if (FatalError is null || previous is null)
            return this;

        return new RefreshResult
        {
            Devices = previous.Devices,
            WhenUtc = previous.WhenUtc,
            FatalError = FatalError,
        };
    }
}

/// <summary>
/// Orquestra uma leitura. SOB DEMANDA apenas: chamado na abertura do app, no
/// login do Windows, no botao Atualizar e (desde 2026-11-10) quando o Windows
/// avisa que um aparelho conectou -- ai so o que entrou, uma vez (ReadArrived).
/// A varredura completa nunca roda em timer. A unica leitura por tempo e' a
/// ReadKnown (2026-12-22), que so pergunta a bateria de quem ja respondeu.
/// </summary>
public sealed class ReadingService : IDisposable
{
    private readonly ProviderRegistry _registry;
    private readonly ReadingCache _cache;
    private readonly Settings _settings;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private volatile bool _disposed;
    private bool _listenersStopped;

    /// <summary>Colecoes e reivindicacoes da ultima leitura completa, reusadas pela leitura ao vivo.</summary>
    private List<HidCollection> _lastCollections = new();
    private List<DeviceEntry> _lastBluetoothEntries = new();
    private Dictionary<IBatteryProvider, List<HidCollection>> _lastClaims = new();

    /// <summary>
    /// Uma escuta passiva viu um percentual novo (thread do leitor). Quem
    /// assina chama <see cref="RefreshLive"/>; nada aqui muda de ritmo.
    /// </summary>
    public event Action? LiveValueChanged;

    public ReadingService(ProviderRegistry registry, ReadingCache cache, Settings settings)
    {
        _registry = registry;
        _cache = cache;
        _settings = settings;

        foreach (var p in registry.HidProviders.OfType<IPassiveListenerProvider>())
            p.ValueChanged += () => LiveValueChanged?.Invoke();
        foreach (var source in registry.StandaloneProviders.OfType<IChargeEventSource>())
            source.ChargeChanged += () => LiveValueChanged?.Invoke();
    }

    /// <summary>
    /// Atualiza SO as linhas ao vivo sobre o resultado anterior: escutas
    /// passivas (o valor ja chegou no handle aberto) e Bluetooth (metadado do
    /// Windows). Nao varre o HID de novo -- a varredura pede strings ao
    /// dispositivo -- e nao toca em nenhum provider sob demanda. Devolve null
    /// se uma leitura completa estiver em curso.
    /// </summary>
    /// <param name="passive">Reler as escutas passivas (alguma viu valor novo).</param>
    /// <param name="bluetooth">Reler o Bluetooth (timer de 60 s).</param>
    public RefreshResult? RefreshLive(RefreshResult previous, bool passive, bool bluetooth)
    {
        if (_disposed || !_oneAtATime.Wait(0)) return null;
        HidRequest.Live = true;
        try
        {
            var replaced = new Dictionary<string, DeviceEntry>(StringComparer.OrdinalIgnoreCase);

            if (passive)
            {
                foreach (var (provider, claimed) in _lastClaims)
                {
                    if (provider is not IPassiveListenerProvider { IsListening: true }) continue;
                    var entry = ReadHid(provider, claimed, _lastCollections);
                    if (entry is not null) replaced[entry.Key] = entry;
                }
            }

            var btEntries = new List<DeviceEntry>();
            foreach (var standalone in bluetooth ? _registry.StandaloneProviders.OfType<Providers.BluetoothPnpProvider>() : Enumerable.Empty<Providers.BluetoothPnpProvider>())
            {
                btEntries.AddRange(ReadBluetoothSnapshot(() => standalone.Discover(_lastCollections)));
            }
            foreach (var e in btEntries)
            {
                _cache.Update(e.Key, e.DisplayName, e.HardwareId, e.Reading);
                e.Cache = _cache.Get(e.Key);
            }

            var devices = previous.Devices
                .Where(d => !bluetooth || !d.Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase))
                .Select(d => replaced.TryGetValue(d.Key, out var fresh) ? fresh : d)
                .Concat(btEntries)
                .ToList();
            if (bluetooth) RemoveBluetoothDuplicates(devices);
            var powerChanged = ApplyAnnouncements(devices);
            devices.Sort(CompareForDisplay);

            return new RefreshResult { Devices = devices, WhenUtc = previous.WhenUtc, FatalError = previous.FatalError, PowerChanged = powerChanged };
        }
        catch (Exception ex)
        {
            Log.Error("RefreshLive", ex);
            return null;
        }
        finally
        {
            HidRequest.Live = false;
            FinishReading();
        }
    }

    /// <summary>
    /// O Windows avisou que colecoes HID entraram (aviso de conexao, decidido
    /// em 2026-11-10). Descreve SO as colecoes novas (acesso 0, como a
    /// varredura) e le UMA vez so o provider delas, sobre o resultado
    /// anterior: nada de varredura completa, nenhum outro aparelho tocado.
    /// <paramref name="planned"/> recebe os aparelhos antes da leitura, para o
    /// aviso mostrar "Lendo...". Null = nada novo, ou outra leitura em curso.
    /// </summary>
    public RefreshResult? ReadArrived(RefreshResult previous, IReadOnlyCollection<string> paths, Action<IReadOnlyList<Arriving>> planned)
    {
        if (_disposed || !_oneAtATime.Wait(0)) return null;
        try
        {
            var known = new HashSet<string>(_lastCollections.Select(c => c.Path), StringComparer.OrdinalIgnoreCase);
            var fresh = paths.Where(p => !known.Contains(p)).Select(HidInventory.Describe).OfType<HidCollection>().ToList();
            if (fresh.Count == 0) return null;
            HidRequest.NewReading(_settings.ListenOnly, _settings.AskAllowedDevices);
            _timedMisses.Clear();
            _silent = new(StringComparer.OrdinalIgnoreCase);
            Log.Write($"Conexao: {fresh.Count} colecoes novas ({string.Join(", ", fresh.Select(c => c.HardwareId).Distinct())}).");

            var all = _lastCollections.Concat(fresh).ToList();
            // A device that came back (USB receiver replugged) lost its passive handle; the full refresh is not what runs here.
            EnsureChargeListeners(all);
            var ids = fresh.Select(c => (c.Vid, c.Pid)).ToHashSet();
            var providers = fresh.Select(c => _registry.Resolve(c.Vid, c.Pid)).OfType<IBatteryProvider>().Distinct().ToList();
            // XInput sempre: o controle ligado pelo dongle ou no cabo entra como HID novo, e o XInput so pergunta a API do Windows.
            var standalone = _registry.StandaloneProviders
                .Where(s => s is Providers.XInputProvider || (s is not Providers.BluetoothPnpProvider && ids.Any(i => s.Handles(i.Vid, i.Pid)))).ToList();

            var plan = new List<Arriving>();
            var freshPaths = fresh.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var arrivals = new List<(IBatteryProvider Provider, List<HidCollection> Group, Guid? Container)>();
            var activeModelRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in providers)
            {
                var claimed = all.Where(c => _registry.Resolve(c.Vid, c.Pid) == provider).ToList();
                _lastClaims[provider] = claimed;
                foreach (var (group, container) in ReadGroups(provider, claimed))
                {
                    if (provider is Providers.DualSenseProvider && container is null)
                        activeModelRows.Add(DeviceKey(provider, group[0], null));
                    if (!ReadOnArrival(provider, group, freshPaths)) continue;
                    arrivals.Add((provider, group, container));
                    var first = group.FirstOrDefault(c => freshPaths.Contains(c.Path));
                    if (first is null) continue;
                    try
                    {
                        string key = DeviceKey(provider, first, container);
                        string name = _cache.Get(key)?.DisplayName is { Length: > 0 } dn ? dn
                            : Known.Name(first.Vid, first.Pid) ?? Pick(group.Select(c => c.Product)) ?? "Aparelho";
                        plan.Add(new Arriving(key, name, Known.Kind(first.Vid, first.Pid), first.HardwareId));
                    }
                    catch (Exception ex) { Log.Error($"{provider.Name}.Describe", ex); }
                }
            }
            planned(plan);

            var replaced = new Dictionary<string, DeviceEntry>(StringComparer.OrdinalIgnoreCase);
            var obsoleteModelRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (provider, group, container) in arrivals)
            {
                var entry = ReadHid(provider, group, all, container);
                if (entry is null) continue;
                replaced[entry.Key] = entry;
                if (container.HasValue && !activeModelRows.Contains(ModelKey(entry.Key)))
                    obsoleteModelRows.Add(ModelKey(entry.Key));
                Log.Write($"  {entry.DisplayName}: {Describe(entry.Reading)}");
            }
            // So os VID:PID que entraram: os aparelhos da mesma marca que ja estavam ligados nao sao perguntados de novo.
            // O XInput ve tudo (a regra do 8BitDo no cabo olha o dongle ocioso) e so pergunta a API do Windows.
            // shortcut: Razer com cabo E dongle do mesmo modelo le pelo que entrou (o cabo perde a preferencia ate o proximo Atualizar); raro, so mexer se um testador reclamar.
            var arrivedOnly = all.Where(c => ids.Contains((c.Vid, c.Pid))).ToList();
            foreach (var s in standalone)
            {
                try
                {
                    foreach (var entry in s.Discover(s is Providers.XInputProvider ? all : arrivedOnly).ToList())
                    {
                        _cache.Update(entry.Key, entry.DisplayName, entry.HardwareId, entry.Reading);
                        entry.Cache = _cache.Get(entry.Key);
                        replaced[entry.Key] = entry;
                    }
                }
                catch (Exception ex) { Log.Error($"{s.Name}.Discover", ex); }
            }
            // Sem provider (teclado, fone sem protocolo): entra como "sem suporte", para o aviso dizer que conectou.
            foreach (var group in fresh.Where(c => _registry.Resolve(c.Vid, c.Pid) is null).GroupBy(c => c.PhysicalKey, StringComparer.OrdinalIgnoreCase))
            {
                if (Unsupported(group.Key, all.Where(c => string.Equals(c.PhysicalKey, group.Key, StringComparison.OrdinalIgnoreCase)).ToList(), SupportedProductKeys(all, previous.Devices.Concat(replaced.Values).Select(d => d.DisplayName))) is not { } entry) continue;
                if (!replaced.ContainsKey(entry.Key)) replaced[entry.Key] = entry;
            }
            _lastCollections = all;
            _cache.Save();

            var devices = previous.Devices.Where(d => !replaced.ContainsKey(d.Key) &&
                !obsoleteModelRows.Contains(d.Key)).Concat(replaced.Values).ToList();
            RemoveBluetoothDuplicates(devices);
            devices.Sort(CompareForDisplay);
            // Conectou de verdade: linha nova, que estava desligada ou que mudou de estado (o controle foi para o cabo).
            // O XInput relido sem mudanca nao conta, senao plugar um mouse anunciaria o controle de novo.
            var before = previous.Devices.GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var arrivedKeys = replaced.Values.Where(e => e.IsConnected && (!before.TryGetValue(e.Key, out var o) || !o.IsConnected
                || o.Reading.Status != e.Reading.Status || o.Origin != e.Origin)).Select(e => e.Key).ToList();
            return new RefreshResult { Devices = devices, WhenUtc = DateTime.UtcNow, FatalError = previous.FatalError, Arrived = arrivedKeys };
        }
        catch (Exception ex)
        {
            Log.Error("ReadArrived", ex);
            return null;
        }
        finally { FinishReading(); }
    }

    /// <summary>
    /// Colecoes HID sairam: o aparelho que ficou sem nenhuma colecao vira
    /// "desconectado". Nao toca em nada (regra 2: aparelho sumiu, parar de
    /// tocar nele). Null = nada conhecido saiu, ou outra leitura em curso.
    /// </summary>
    public RefreshResult? MarkRemoved(RefreshResult previous, IReadOnlyCollection<string> paths)
    {
        if (_disposed || !_oneAtATime.Wait(0)) return null;
        try
        {
            var gone = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            var removed = _lastCollections.Where(c => gone.Contains(c.Path)).ToList();
            if (removed.Count == 0) return null;

            _lastCollections = _lastCollections.Where(c => !gone.Contains(c.Path)).ToList();
            foreach (var (provider, claimed) in _lastClaims.ToList())
            {
                var left = claimed.Where(c => !gone.Contains(c.Path)).ToList();
                if (left.Count == 0)
                {
                    _lastClaims.Remove(provider);
                    if (provider is IPassiveListenerProvider passive) passive.StopListening();
                }
                else if (left.Count != claimed.Count) _lastClaims[provider] = left;
            }

            var present = _lastCollections.Select(c => c.HardwareId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lost = removed.Select(c => c.HardwareId).Where(id => !present.Contains(id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var presentPhysical = _lastCollections.Select(c => $"hid:{c.PhysicalKey}").ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lostPhysical = removed.Select(c => $"hid:{c.PhysicalKey}").Where(id => !presentPhysical.Contains(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var remainingContainers = _lastCollections.Where(c => c.ContainerId.HasValue && IsDualSensePad(c))
                .Select(c => (c.ContainerId!.Value, c.HardwareId)).ToHashSet();
            if (lost.Count == 0 && lostPhysical.Count == 0 && !removed.Any(IsDualSensePad))
                return null;

            var devices = previous.Devices.Select(d =>
            {
                if (!d.IsConnected || d.Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase)) return d;
                var mine = d.HardwareId.Split(", ", StringSplitOptions.RemoveEmptyEntries);
                bool physicalKey = d.Key.StartsWith("hid:container:", StringComparison.OrdinalIgnoreCase) ||
                    d.Key.StartsWith("hid:interface:", StringComparison.OrdinalIgnoreCase);
                if (d.ContainerId is Guid container)
                {
                    if (!removed.Any(c => c.ContainerId == container && IsDualSensePad(c) && mine.Contains(c.HardwareId)) ||
                        mine.Any(id => remainingContainers.Contains((container, id)))) return d;
                }
                else if (d.Key.StartsWith("dualsense:", StringComparison.OrdinalIgnoreCase))
                {
                    bool MatchesUnknownPad(HidCollection c) =>
                        c.ContainerId is null && IsDualSensePad(c) && mine.Contains(c.HardwareId);
                    if (!removed.Any(MatchesUnknownPad) || _lastCollections.Any(MatchesUnknownPad)) return d;
                }
                else if (physicalKey ? !lostPhysical.Contains(d.Key) : !mine.Any(lost.Contains) || mine.Any(present.Contains)) return d;
                Log.Write($"Desconectou: {d.DisplayName}.");
                return new DeviceEntry
                {
                    Key = d.Key, DisplayName = d.DisplayName, HardwareId = d.HardwareId, ProviderName = d.ProviderName, Manufacturer = d.Manufacturer,
                    Reading = BatteryReading.Disconnected(L.T("desconectou agora", "just disconnected")), Kind = d.Kind, Origin = d.Origin,
                    Cache = d.Cache, IsConnected = false,
                    ContainerId = d.ContainerId,
                };
            }).ToList();
            return new RefreshResult { Devices = devices, WhenUtc = previous.WhenUtc, FatalError = previous.FatalError };
        }
        catch (Exception ex)
        {
            Log.Error("MarkRemoved", ex);
            return null;
        }
        finally { FinishReading(); }
    }

    /// <summary>A device that did not answer is asked ever more rarely, up to this.</summary>
    internal static readonly TimeSpan LongestTimedWait = TimeSpan.FromMinutes(15);

    private readonly Dictionary<string, (int Misses, DateTime NextUtc)> _timedMisses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The timed reading (Settings.AutoReadMinutes; asked for by the owner on 2026-12-22, before that only a person
    /// or Windows started a reading). It is deliberately much less than <see cref="Refresh"/>: no HID scan (the scan
    /// asks every device for strings), only devices whose value is already on the list, one normal battery question
    /// through <see cref="HidRequest"/>. A device that does not answer keeps its last value, which ages on screen as
    /// always, and is asked half as often each time. Passive listeners and Bluetooth are live without this.
    /// Null = nothing new, "listen only" is on, or another reading is running.
    /// </summary>
    /// <param name="onlySilentMice">The pointer just moved (<see cref="WakeRead"/>): ask only the mice that did not answer, without waiting for their turn.</param>
    public RefreshResult? ReadKnown(RefreshResult previous, TimeSpan interval, DateTime nowUtc, bool onlySilentMice = false)
    {
        if (_disposed || _settings.ListenOnly || !_oneAtATime.Wait(0)) return null;
        try
        {
            foreach (var gone in _timedMisses.Keys.Where(k => !previous.Devices.Any(d => d.ShowsBattery && string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase))).ToList())
                _timedMisses.Remove(gone);
            var due = onlySilentMice ? previous.Devices.Where(IsSilentMouse).ToList() : previous.Devices.Where(d => d.ShowsBattery &&
                (!_timedMisses.TryGetValue(d.Key, out var miss) || nowUtc >= miss.NextUtc)).ToList();
            var replaced = new Dictionary<string, DeviceEntry>(StringComparer.OrdinalIgnoreCase);
            bool started = false;
            void Start()
            {
                if (!started) HidRequest.NewReading(_settings.ListenOnly, _settings.AskAllowedDevices);
                started = true;
            }
            void Settle(DeviceEntry target, DeviceEntry? entry)
            {
                if (entry?.Reading.Status is ReadingStatus.Ok or ReadingStatus.Charging)
                {
                    _timedMisses.Remove(target.Key);
                    replaced[target.Key] = entry!;
                    if (Describe(entry!.Reading) != Describe(target.Reading)) Log.Write($"Leitura automatica: {entry.DisplayName}: {Describe(entry.Reading)}");
                    return;
                }
                int misses = _timedMisses.TryGetValue(target.Key, out var old) ? old.Misses + 1 : 1;
                double wait = Math.Min(interval.TotalMinutes * Math.Pow(2, Math.Min(misses, 10)), Math.Max(LongestTimedWait.TotalMinutes, interval.TotalMinutes));
                // Half an interval early, so timer jitter does not skip one more turn.
                _timedMisses[target.Key] = (misses, nowUtc + TimeSpan.FromMinutes(wait - interval.TotalMinutes / 2));
                if (misses == 1) Log.Write($"Leitura automatica: {target.DisplayName} sem resposta; pergunta com menos frequencia.");
            }

            foreach (var provider in _registry.StandaloneProviders.Where(s => s is not Providers.BluetoothPnpProvider))
            {
                var targets = due.Where(d => d.ProviderName == provider.Name).ToList();
                if (targets.Count == 0) continue;
                Start();
                var ids = targets.SelectMany(d => d.HardwareId.Split(", ", StringSplitOptions.RemoveEmptyEntries)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var collections = provider is Providers.XInputProvider ? _lastCollections : _lastCollections.Where(c => ids.Contains(c.HardwareId)).ToList();
                var found = new List<DeviceEntry>();
                try { found = provider.Discover(collections).ToList(); }
                catch (Exception ex) { Log.Error($"{provider.Name}.Discover (timed)", ex); }
                foreach (var target in targets)
                {
                    var entry = found.FirstOrDefault(e => string.Equals(e.Key, target.Key, StringComparison.OrdinalIgnoreCase));
                    if (entry?.Reading.Status is ReadingStatus.Ok or ReadingStatus.Charging)
                    {
                        _cache.Update(entry!.Key, entry.DisplayName, entry.HardwareId, entry.Reading);
                        entry.Cache = _cache.Get(entry.Key);
                    }
                    Settle(target, entry);
                }
            }
            // The other HID providers have a permanent listener; only these wait for a reading.
            foreach (var (provider, claimed) in _lastClaims)
            {
                if (provider is IPassiveListenerProvider and not Providers.BlackSharkProvider) continue;
                foreach (var (group, container) in ReadGroups(provider, claimed))
                {
                    string key = DeviceKey(provider, group[0], container);
                    if (due.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase)) is not { } target) continue;
                    Start();
                    Settle(target, ReadHid(provider, group, _lastCollections, container));
                }
            }
            if (replaced.Count == 0) return null;
            _cache.SaveIfChanged();
            var devices = previous.Devices.Select(d => replaced.TryGetValue(d.Key, out var fresh) ? fresh : d).ToList();
            devices.Sort(CompareForDisplay);
            // "Updated now" only when every device answered.
            return new RefreshResult { Devices = devices, WhenUtc = _timedMisses.Count == 0 ? nowUtc : previous.WhenUtc, FatalError = previous.FatalError };
        }
        catch (Exception ex)
        {
            Log.Error("ReadKnown", ex);
            return null;
        }
        finally
        {
            _silent = _timedMisses.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            FinishReading();
        }
    }

    /// <summary>Copy of the keys in <see cref="_timedMisses"/>, for the UI thread.</summary>
    private volatile HashSet<string> _silent = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True while a mouse on the list did not answer its last question, so a movement of the pointer is worth waiting for.</summary>
    public bool HasSilentMouse(RefreshResult result) => !_settings.ListenOnly && result.Devices.Any(IsSilentMouse);

    private bool IsSilentMouse(DeviceEntry d) => d.Kind == DeviceKind.Mouse && d.ShowsBattery &&
        (_silent.Contains(d.Key) || d.Reading.Status == ReadingStatus.NoData && PendingHidConsent(d) is null);

    /// <summary>So o --selftest: faz de conta que a ultima varredura viu estas colecoes, sem varrer.</summary>
    internal void RememberForTest(IEnumerable<HidCollection> collections) => _lastCollections = collections.ToList();

    /// <summary>Executa uma leitura completa. Pode bloquear alguns segundos: chame fora da UI thread.</summary>
    public RefreshResult Refresh()
    {
        if (_disposed || !_oneAtATime.Wait(TimeSpan.FromSeconds(15)))
            return new RefreshResult { Devices = Array.Empty<DeviceEntry>(), FatalError = L.T("leitura anterior ainda em curso", "previous reading still running") };

        try
        {
            return _disposed ? new RefreshResult { Devices = Array.Empty<DeviceEntry>() } : RefreshCore();
        }
        catch (Exception ex)
        {
            Log.Error("Refresh", ex);
            return new RefreshResult { Devices = Array.Empty<DeviceEntry>(), FatalError = ex.Message };
        }
        finally
        {
            FinishReading();
        }
    }

    private RefreshResult RefreshCore()
    {
        HidRequest.NewReading(_settings.ListenOnly, _settings.AskAllowedDevices);
        _timedMisses.Clear(); // a person asked: the timed reading starts over too
        _silent = new(StringComparer.OrdinalIgnoreCase);
        List<HidCollection> collections = HidInventory.Scan();
        EnsurePassiveListeners(collections);
        Log.Write($"Refresh: {collections.Count} colecoes HID presentes.");

        var entries = new List<DeviceEntry>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) Agrupa por VID:PID e resolve providers.
        var claimedByProvider = new Dictionary<IBatteryProvider, List<HidCollection>>();
        var unsupportedGroups = new Dictionary<string, List<HidCollection>>(StringComparer.OrdinalIgnoreCase);
        var claimedContainers = new HashSet<Guid>();

        foreach (var col in collections)
        {
            var provider = _registry.Resolve(col.Vid, col.Pid);
            if (provider is not null)
            {
                if (col.ContainerId is Guid container) claimedContainers.Add(container);
                if (!claimedByProvider.TryGetValue(provider, out var list))
                    claimedByProvider[provider] = list = new List<HidCollection>();
                list.Add(col);
            }
            else
            {
                string id = col.PhysicalKey;
                if (!unsupportedGroups.TryGetValue(id, out var list))
                    unsupportedGroups[id] = list = new List<HidCollection>();
                list.Add(col);
            }
        }

        // 2) Providers HID: uma leitura por dispositivo logico.
        foreach (var (provider, claimed) in claimedByProvider)
        {
            foreach (var (group, container) in ReadGroups(provider, claimed))
            {
                var entry = ReadHid(provider, group, collections, container);
                if (entry is null) continue;
                seenKeys.Add(entry.Key);
                if (container.HasValue) seenKeys.Add(ModelKey(entry.Key));
                entries.Add(entry);
                Log.Write($"  {entry.DisplayName}: {Describe(entry.Reading)}");
            }
        }
        _lastCollections = collections;
        _lastClaims = claimedByProvider;

        // 3) Providers autonomos (XInput e afins).
        foreach (var standalone in _registry.StandaloneProviders)
        {
            List<DeviceEntry> discovered;
            try
            {
                // ToList aqui dentro: Discover com yield so roda ao enumerar, e o erro tem de cair neste catch.
                discovered = standalone is Providers.BluetoothPnpProvider
                    ? ReadBluetoothSnapshot(() => standalone.Discover(collections))
                    : standalone.Discover(collections).ToList();
            }
            catch (Exception ex)
            {
                Log.Error($"{standalone.Name}.Discover", ex);
                continue;
            }

            foreach (var entry in discovered)
            {
                _cache.Update(entry.Key, entry.DisplayName, entry.HardwareId, entry.Reading);
                entry.Cache = _cache.Get(entry.Key);
                seenKeys.Add(entry.Key);
                entries.Add(entry);
                Log.Write($"  {entry.DisplayName}: {Describe(entry.Reading)}");
            }
        }

        // 4) Desconhecidos: listados como "sem suporte", nunca somem, nunca
        //    mostram valor.
        var supportedProducts = SupportedProductKeys(collections, entries.Select(e => e.DisplayName));
        foreach (var (id, group) in unsupportedGroups)
        {
            if (group[0].ContainerId is Guid container && claimedContainers.Contains(container)) continue;
            if (Unsupported(id, group, supportedProducts) is not { } entry || !seenKeys.Add(entry.Key)) continue;
            entries.Add(entry);
        }

        // 5) Dispositivos conhecidos que sumiram: continuam listados com o
        //    ultimo valor conhecido e a idade dele.
        foreach (var provider in _registry.HidProviders)
        {
            foreach (var (vid, pid) in provider.SupportedIds)
            {
                string key;
                try { key = provider.LogicalKey(vid, pid); } catch { continue; }
                if (!seenKeys.Add(key)) continue;

                var cached = _cache.Get(key);
                entries.Add(new DeviceEntry
                {
                    Key = key,
                    DisplayName = cached?.DisplayName is { Length: > 0 } dn ? dn : Known.Name(vid, pid) ?? key,
                    HardwareId = cached?.HardwareId ?? Known.Id(vid, pid),
                    ProviderName = provider.Name,
                    Reading = BatteryReading.Disconnected(L.T("nao esta conectado agora", "not connected right now")),
                    Cache = cached,
                });
            }
        }

        _cache.Save();
        RemoveBluetoothDuplicates(entries);
        entries.Sort(CompareForDisplay);
        return new RefreshResult { Devices = entries };
    }

    /// <summary>Linha "sem suporte" de um VID:PID sem provider; null se um provider autonomo ja o lista (Logitech, Razer).</summary>
    /// <summary>Keys of the collections of devices with a provider whose product string is the supported row's own model name (see CompanionRule).</summary>
    private HashSet<string> SupportedProductKeys(IEnumerable<HidCollection> collections, IEnumerable<string> supportedNames) =>
        CompanionRule.SupportedKeys(collections.Select(c => (c.Vid, c.Pid, (string?)c.Product)),
            (vid, pid) => _registry.Resolve(vid, pid) is not null || _registry.StandaloneProviders.Any(p => p.Handles(vid, pid)), supportedNames);

    private DeviceEntry? Unsupported(string id, List<HidCollection> group, ISet<string>? supportedProducts = null)
    {
        if (supportedProducts is not null && CompanionRule.IsCompanion(group.Select(c => (c.Vid, (string?)c.Product)), supportedProducts)) return null;
        var first = group[0];
        if (group.Any(c => _registry.Resolve(c.Vid, c.Pid) is not null ||
            _registry.StandaloneProviders.Any(p => p.Handles(c.Vid, c.Pid)))) return null;
        string name = Known.Name(first.Vid, first.Pid)
                      ?? Pick(group.Select(c => c.Product))
                      ?? Pick(group.Select(c => c.Manufacturer))
                      ?? L.T("Dispositivo HID", "HID device");
        string? noBattery = Known.NoBatteryReason(first.Vid, first.Pid, name);
        string? reason = noBattery ?? Known.DeadEndReason(first.Vid, first.Pid);
        return new DeviceEntry
        {
            Key = $"hid:{id}",
            DisplayName = name,
            HardwareId = first.HardwareId,
            Manufacturer = first.Manufacturer,
            ProviderName = "",
            Reading = reason is null
                ? BatteryReading.Unsupported
                : new BatteryReading { Status = ReadingStatus.Unsupported, Detail = reason, NoBattery = noBattery is not null },
            IsConnected = true,
            Kind = Known.Kind(first.Vid, first.Pid) is var k and not DeviceKind.Generic
                ? k
                : Known.KindFromUsages(group.Select(c => (c.UsagePage, c.Usage)), name),
        };
    }

    internal static IEnumerable<(List<HidCollection> Group, Guid? Container)> ReadGroups(IBatteryProvider provider, List<HidCollection> claimed)
    {
        if (provider is not Providers.DualSenseProvider)
        {
            yield return (claimed, null);
            yield break;
        }
        foreach (var group in claimed.Where(IsDualSensePad).GroupBy(c => c.ContainerId))
            yield return (group.ToList(), group.Key);
    }

    internal static bool ReadOnArrival(IBatteryProvider provider, List<HidCollection> group, IReadOnlySet<string> freshPaths) =>
        provider is not Providers.DualSenseProvider || group.Any(c => freshPaths.Contains(c.Path));

    internal List<DeviceEntry> ReadBluetoothSnapshot(Func<IEnumerable<DeviceEntry>> discover)
    {
        try { _lastBluetoothEntries = discover().ToList(); }
        catch (Exception ex) { Log.Error("Bluetooth.Collect", ex); }
        return _lastBluetoothEntries;
    }

    internal static void RemoveBluetoothDuplicates(List<DeviceEntry> devices)
    {
        var native = devices.Where(d => !d.Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase) &&
            d.ContainerId.HasValue && d.ShowsBattery).Select(d => d.ContainerId!.Value).ToHashSet();
        if (native.Count > 0)
            devices.RemoveAll(d => d.Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase) &&
                d.Reading.Status == ReadingStatus.NoData && d.ContainerId is Guid id && native.Contains(id));
    }

    private static bool IsDualSensePad(HidCollection c) =>
        c.UsagePage == Providers.DualSenseProvider.GamepadUsagePage && c.Usage == Providers.DualSenseProvider.GamepadUsage;

    internal string? PendingHidConsent(DeviceEntry device)
    {
        if (_settings.ListenOnly || !device.IsConnected || device.Key.StartsWith("bt:", StringComparison.OrdinalIgnoreCase))
            return null;

        var hardwareIds = device.HardwareId.Split(", ", StringSplitOptions.RemoveEmptyEntries);
        var waiting = HidRequest.WaitingConsent;
        if (waiting.Count == 0) return null;

        var groups = _lastCollections
            .Where(c => hardwareIds.Contains(c.HardwareId, StringComparer.OrdinalIgnoreCase) &&
                (device.ContainerId is not Guid container || c.ContainerId == container))
            .GroupBy(c => c.HardwareId, StringComparer.OrdinalIgnoreCase);
        string? pending = null;
        foreach (var group in groups)
        {
            var candidates = device.ProviderName == "Compx" ? Providers.CompxProvider.BatteryChannels(group) : group;
            var keys = candidates.Select(HidRequest.ConsentKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var waitingKeys = keys.Where(waiting.ContainsKey).ToArray();
            if (waitingKeys.Length == 0) continue;
            // A model-level row cannot tell the user which of several identical devices it would authorize.
            if (keys.Length != 1 || pending is not null) return null;
            pending = waitingKeys[0];
        }
        return pending;
    }

    private const string ContainerSuffix = "@container:";
    private static string DeviceKey(IBatteryProvider provider, HidCollection first, Guid? container) =>
        provider.LogicalKey(first.Vid, first.Pid) + (container is Guid id ? $"{ContainerSuffix}{id:N}" : "");

    internal static string ModelKey(string key)
    {
        int split = key.IndexOf(ContainerSuffix, StringComparison.Ordinal);
        return split < 0 ? key : key[..split];
    }

    private DeviceEntry? ReadHid(IBatteryProvider provider, List<HidCollection> claimed, List<HidCollection> collections, Guid? container = null)
    {
        var ctx = new ReadContext { AllCollections = provider is Providers.DualSenseProvider ? claimed : collections, Claimed = claimed, Settings = _settings };

        string key;
        string hardwareId = string.Join(", ", claimed.Select(c => c.HardwareId).Distinct());
        try
        {
            key = DeviceKey(provider, claimed[0], container);
        }
        catch (Exception ex)
        {
            Log.Error($"{provider.Name}.Describe", ex);
            return null;
        }

        BatteryReading reading;
        try
        {
            reading = provider.Read(ctx);
        }
        catch (Exception ex)
        {
            Log.Error($"{provider.Name}.Read", ex);
            reading = BatteryReading.Error(ex.Message);
        }

        // O nome depois da leitura: o Attack Shark so sabe o modelo quando o relatorio chega.
        string name;
        try { name = provider.DisplayName(ctx); }
        catch (Exception ex)
        {
            Log.Error($"{provider.Name}.Describe", ex);
            return null;
        }

        _cache.Update(key, name, hardwareId, reading);
        var first = claimed[0];
        return new DeviceEntry
        {
            Key = key,
            DisplayName = name,
            HardwareId = hardwareId,
            Manufacturer = first.Manufacturer,
            ContainerId = container,
            ProviderName = provider.Name,
            Reading = reading,
            Cache = _cache.Get(key),
            IsConnected = true,
            Kind = Known.Kind(first.Vid, first.Pid),
            Origin = reading.Origin ?? (reading.Status == ReadingStatus.Charging ? "Cabo" : Known.Origin(first.Vid, first.Pid)),
            // Escuta aberta e relatorio recente: o valor chega sozinho. Um
            // mouse que dorme ha horas deixa de ser "ao vivo" e mostra a idade.
            IsLive = provider is IPassiveListenerProvider { IsListening: true }
                     && reading.Status == ReadingStatus.Ok
                     && DateTime.UtcNow - reading.EffectiveObservedUtc < PanelView.StaleAfter,
        };
    }

    private static string? Pick(IEnumerable<string> candidates) =>
        candidates.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));

    private static string Describe(BatteryReading r) => r.Status switch
    {
        ReadingStatus.Ok when r.Percent.HasValue => $"{r.Percent}%",
        ReadingStatus.Ok => r.Level ?? "ok",
        ReadingStatus.Charging => L.T("no cabo", "wired"),
        _ => $"{r.Status} ({r.Detail})",
    };

    private static int CompareForDisplay(DeviceEntry a, DeviceEntry b)
    {
        // Suportados primeiro; entre eles, o mais fraco no topo.
        int rank = Rank(a).CompareTo(Rank(b));
        if (rank != 0) return rank;

        int pa = a.SortPercent ?? 1000;
        int pb = b.SortPercent ?? 1000;
        if (pa != pb) return pa.CompareTo(pb);

        return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
    }

    private static int Rank(DeviceEntry e) => e.Reading.Status switch
    {
        ReadingStatus.Ok => 0,
        ReadingStatus.Charging => 1,
        ReadingStatus.NoData => 2,
        ReadingStatus.Error => 3,
        ReadingStatus.Disconnected => 4,
        ReadingStatus.Unsupported => 5,
        _ => 6,
    };

    /// <summary>
    /// Abre os listeners passivos (ex.: Rapoo). Chamado na inicializacao e em
    /// cada Atualizar; nunca em timer.
    /// </summary>
    public void EnsurePassiveListeners()
    {
        if (!_settings.PassiveListenersEnabled) return;
        try
        {
            EnsurePassiveListeners(HidInventory.Scan());
        }
        catch (Exception ex) { Log.Error("EnsurePassiveListeners", ex); }
    }

    /// <summary>True when these hardware ids belong to the vendor of a device that announced a cable event a moment ago: the HID change is the cable, not a connection.</summary>
    public bool IsCableSideEffect(string? hardwareIds) =>
        CableWindow.IsSideEffect(_registry.StandaloneProviders.OfType<IChargeEventSource>().Select(s => (s.VendorId, s.LastAnnouncementUtc)), hardwareIds, DateTime.UtcNow);

    /// <summary>
    /// Between full reads, applies what a device announced on its own (cable, percentage, on/off) to its row. A new
    /// entry is built, so the change detection that compares old and new still sees the change. Returns the rows
    /// switched on or off.
    /// </summary>
    private List<string> ApplyAnnouncements(List<DeviceEntry> devices)
    {
        var powerChanged = new List<string>();
        var sources = _registry.StandaloneProviders.OfType<IChargeEventSource>().Where(s => s.IsListening).ToList();
        if (sources.Count == 0) return powerChanged;
        var now = DateTime.UtcNow;
        for (int i = 0; i < devices.Count; i++)
        {
            foreach (var source in sources)
            {
                if (source.Latest(devices[i].Key) is not { } heard ||
                    AnnouncementOverlay.Apply(devices[i], heard, now, out bool switched) is not { } copy) continue;
                _cache.Update(copy.Key, copy.DisplayName, copy.HardwareId, copy.Reading);
                copy.Cache = _cache.Get(copy.Key);
                if (switched) powerChanged.Add(copy.Key);
                Log.Write($"Avisado pelo aparelho: {copy.Key} ligado={copy.IsConnected}, {Describe(copy.Reading)}, carregando={copy.Reading.ConfirmedCharging}.");
                devices[i] = copy;
                break;
            }
        }
        return powerChanged;
    }

    private void EnsureChargeListeners(IReadOnlyList<HidCollection> collections)
    {
        foreach (var source in _registry.StandaloneProviders.OfType<IChargeEventSource>())
        {
            try
            {
                // Same user switch as the other passive listeners ("listening" setting).
                if (_settings.PassiveListenersEnabled) source.EnsureListening(collections);
                else source.StopListening();
            }
            catch (Exception ex) { Log.Error("EnsureListening(charge)", ex); }
        }
    }

    private void EnsurePassiveListeners(List<HidCollection> collections)
    {
        EnsureChargeListeners(collections);
        foreach (var provider in _registry.HidProviders.OfType<IPassiveListenerProvider>())
        {
            try { provider.EnsureListening(collections); }
            catch (Exception ex) { Log.Error("EnsureListening", ex); }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        StopListenersWhenIdle();
    }

    private void FinishReading()
    {
        _oneAtATime.Release();
        if (_disposed) StopListenersWhenIdle();
    }

    private void StopListenersWhenIdle()
    {
        if (!_oneAtATime.Wait(0)) return;
        try
        {
            if (_listenersStopped) return;
            _listenersStopped = true;
            _cache.SaveIfChanged(); // live values only reach the disk here; writing on each one would be needless
            foreach (var source in _registry.StandaloneProviders.OfType<IChargeEventSource>())
            {
                try { source.StopListening(); } catch (Exception ex) { Log.Error("StopListening(charge)", ex); }
            }
            foreach (var provider in _registry.HidProviders.OfType<IPassiveListenerProvider>())
            {
                try { provider.StopListening(); } catch (Exception ex) { Log.Error("StopListening", ex); }
            }
        }
        finally { _oneAtATime.Release(); }
    }
}
