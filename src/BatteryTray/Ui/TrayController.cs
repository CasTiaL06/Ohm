using System.Windows.Threading;
using BatteryTray.Core;
using Forms = System.Windows.Forms;

namespace BatteryTray.Ui;

/// <summary>
/// Dono do icone da bandeja e do ciclo de vida do app.
///
/// A leitura completa roda na abertura, sob demanda e apos o Windows acordar.
/// As leituras ao vivo e a chegada de aparelhos tem gatilhos proprios.
///
/// O icone continua sendo o NotifyIcon do WinForms: o WPF nao tem um, e este
/// roda bem no laco de mensagens do WPF.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly Settings _settings;
    private readonly ReadingService _service;
    private readonly Forms.NotifyIcon _tray;
    private readonly DispatcherTimer _trayHoverTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
    private TrayHoverCard? _trayHoverCard;
    private Native.PixelRect? _trayHoverRect;
    private (int X, int Y) _trayHoverPoint;
    private long _trayHoverStarted;
    private IReadOnlyList<DeviceRowView> _trayHoverRows = [];
    private PanelWindow? _panel;
    private readonly RecentDisconnects _recentDisconnects = new();
    private bool _othersExpanded;
    private readonly DispatcherTimer _panelIdle = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(90) };
    private TaskbarIndicatorWindow? _indicator;
    private DesktopBatteryWindow? _desktopWidget;
    private PanelWindow Panel => _panel ??= CreatePanel();
    private bool _panelBusy;
    private WidgetWindow? _widget;
    private WidgetWindow Widget => _widget ??= CreateWidget();
    private readonly HashSet<string> _alerted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Limit, int Announced)> _alertedThresholds = new(StringComparer.OrdinalIgnoreCase);
    private int _notificationThreshold;
    private bool _seededBatteryAlerts;
    private readonly Dispatcher _ui;
    private readonly GlobalHotkeys _hotkeys;
    private readonly bool _safeStartup;
    private string? _hotkeyStatus;
    private readonly DispatcherTimer _gameTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };

    private readonly Dictionary<(int Size, int Rgb, int? Percent, int? Level), System.Drawing.Icon> _trayIcons = new();
    private int? _displayedTrayPercent;
    private int _displayedTraySize;
    private readonly DispatcherTimer _chargeTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private long _chargingStarted;
    private TrayBatteryState _trayBattery;

    /// <summary>
    /// Releitura do Bluetooth. Nao e' polling de dispositivo: le o percentual
    /// que a pilha do Windows ja guardou no devnode (SetupAPI), nada vai pelo
    /// radio. Aprovado pelo dono em 2026-10-11; o HID segue sob demanda.
    /// </summary>
    private readonly DispatcherTimer _bluetoothTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    /// <summary>Timed battery reading of the devices that must be asked. See <see cref="ReadingService.ReadKnown"/>.</summary>
    private readonly DispatcherTimer _timedRead = new(DispatcherPriority.Background);
    /// <summary>Runs only while a mouse did not answer: looks at the pointer, never at the device. See <see cref="WakeRead"/>.</summary>
    private readonly DispatcherTimer _wakeLook = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly WakeRead _wake = new();
    private readonly DispatcherTimer _resumeSettle = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _deferredAlerts = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _disposed;
    private bool _fullRefreshPending;
    private bool _openAfterPendingRefresh;
    private RefreshResult? _last;
    private BatteryHistory? _history;
    private Task _historyWork = Task.CompletedTask;
    private bool _historyRecording;

    /// <summary>Nao nulo em --demo: os dados do design no lugar da leitura de verdade.</summary>
    private readonly string? _demo;
    private string? _supportAfterReading;

    /// <summary>
    /// Atualizador (Velopack). So existe instalado pelo Setup.exe; rodando do
    /// bin ou do dist fica nulo. Procura ao abrir e a cada hora -- e' ler uma
    /// pasta (ou, no lancamento, um arquivo no GitHub), nenhum aparelho.
    /// </summary>
    private readonly Velopack.UpdateManager? _updates;
    // Teste a cada 5 min: a versao nova entra pouco depois de publicada, sem clique.
    private readonly DispatcherTimer _updateTimer = new() { Interval = AppInfo.IsTest ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(1) };
    private Velopack.UpdateInfo? _pendingUpdate;
    private readonly TrayMenu _menu = new();
    private bool _checkingUpdate;
    private bool _balloonIsUpdate;

    /// <summary>
    /// Aviso de conexao (decidido em 2026-11-10): o Windows avisa que um HID
    /// entrou/saiu ou que a arvore de aparelhos mudou. Nada aqui e' periodico:
    /// cada aviso (re)arma uma espera de uma vez so; vencida, UMA leitura do
    /// que entrou (ReadArrived) ou a marcacao do que saiu (MarkRemoved), e no
    /// maximo uma leitura de conexao a cada <see cref="ReadingTurns.Gap"/>.
    /// Quem le e quando mora em <see cref="ReadingTurns"/> (testado no --selftest).
    /// </summary>
    private DeviceWatch? _watch;
    private readonly ReadingTurns _turns = new();
    private readonly DispatcherTimer _arrivalSettle = new() { Interval = ReadingTurns.Settle };
    private readonly DispatcherTimer _devicesSettle = new() { Interval = TimeSpan.FromMilliseconds(2000) };

    private OnboardingWindow? _onboarding;
    private SendDeviceWindow? _sendDevice;
    private TrayRingWindow? _trayRing;

    public TrayController(Settings settings, ReadingService service, bool startedByWindows, string? demo = null, bool safeStartup = false)
    {
        _settings = settings;
        _historyRecording = settings.HistoryEnabled;
        _demo = demo;
        _safeStartup = safeStartup;
        _service = service;
        _ui = Dispatcher.CurrentDispatcher;
        _panelIdle.Tick += (_, _) => ReleaseHiddenPanel();
        _hotkeys = new GlobalHotkeys(() => Panel.ShowNearTray(), () => BeginRefresh());
        _gameTimer.Tick += (_, _) => UpdateGameMode();
        Motion.AppEnabled = settings.AnimationsEnabled;
        Motion.GameMode = settings.GameMode;

        Theme.Apply(settings);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        Theme.Changed += OnThemeChanged;

        _tray = new Forms.NotifyIcon
        {
            Icon = TrayIcon(TrayColor()),
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Panel.Toggle();
        };
        _tray.MouseMove += (_, _) => BeginTrayHover();
        FillMenu();
        _tray.MouseDown += (_, e) =>
        {
            EndTrayHover();
            if (e.Button == Forms.MouseButtons.Right) FillMenu(); // before the release that opens it
        };
        _trayHoverTimer.Tick += (_, _) => TrackTrayHover();
        _chargeTimer.Tick += (_, _) => UpdateTrayVisual();
        ApplyGameAndHotkeys();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_balloonIsUpdate && _pendingUpdate is not null) ApplyUpdate();
            else Panel.ShowNearTray();
        };

        if (_demo is null)
        {
            _deferredAlerts.Tick += (_, _) =>
            {
                if (DeferNotifications()) return;
                _deferredAlerts.Stop();
                if (_settings.AlertsEnabled && _last is { } result) EvaluateLowBattery(result);
            };
            _resumeSettle.Tick += (_, _) =>
            {
                if (BeginRefresh()) _resumeSettle.Stop();
            };
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _service.LiveValueChanged += OnLiveValueChanged;
            _bluetoothTimer.Tick += (_, _) => RefreshLive(passive: false, bluetooth: true, notify: true);
            _bluetoothTimer.Interval = TimeSpan.FromSeconds(_settings.BluetoothPollingSeconds);
            _bluetoothTimer.Start();
            _timedRead.Tick += (_, _) => ReadOnTimer();
            _wakeLook.Tick += (_, _) => ReadOnMovement();
            SyncTimedRead();

            try
            {
                _watch = new DeviceWatch();
                _watch.HidChanged += OnHidChanged;
                _watch.DevicesChanged += () => { _devicesSettle.Stop(); _devicesSettle.Start(); };
            }
            catch (Exception ex) { Log.Error("DeviceWatch", ex); }
            _arrivalSettle.Tick += (_, _) => { _arrivalSettle.Stop(); OnArrivalSettled(); };
            _devicesSettle.Tick += (_, _) => { _devicesSettle.Stop(); RefreshLive(passive: false, bluetooth: true, notify: true); };
        }

        if (_demo is null && !_safeStartup && !AppInfo.IsPortable && !string.IsNullOrWhiteSpace(AppInfo.UpdateFeed))
        {
            try
            {
                // GitHub: so versoes publicadas, as pre-releases tambem enquanto o Ohm e' 0.x (AppInfo.IsBeta), sem token (60 consultas/hora por IP, docs do GithubSource).
                var updates = AppInfo.UpdateFeed.StartsWith("https://", StringComparison.Ordinal)
                    ? new Velopack.UpdateManager(new Velopack.Sources.GithubSource(AppInfo.UpdateFeed, null, AppInfo.IsBeta))
                    : new Velopack.UpdateManager(AppInfo.UpdateFeed);
                if (updates.IsInstalled)
                {
                    _updates = updates;
                    _updateTimer.Tick += (_, _) => CheckForUpdates(quiet: true);
                    if (_settings.AutoUpdateChecks)
                    {
                        _updateTimer.Start();
                        _ui.BeginInvoke(() => { if (_settings.AutoUpdateChecks) CheckForUpdates(quiet: true); });
                    }
                }
            }
            catch (Exception ex) { Log.Error("Atualizador", ex); }
            if (_updates is not null) _panel?.SetUpdateStatus(L.T("Procurar atualização", "Check for updates"), true); // o painel nasce antes do atualizador
        }

        Log.Write($"App iniciado (startup={startedByWindows}, exe={Autostart.ExecutablePath}, dados={AppPaths.DataDir}).");
        // O --demo roda de qualquer pasta (bin\Debug): nao pode apontar o autostart para si.
        if (_demo is null) Autostart.RefreshPathIfEnabled();

        // Leitura inicial: abertura do app / login do Windows. Na primeira vez
        // abrem as boas-vindas, e o painel so aparece quando elas fecham.
        if (_safeStartup) Log.Write("Ohm started in recovery mode.");
        bool silentStartup = _safeStartup || startedByWindows && _settings.SilentWindowsStartup;
        bool welcome = _demo is null ? !_settings.OnboardingDone && !silentStartup : _demo.Contains("boas-vindas");
        // Depois de uma atualizacao (que reabre com --startup), a tela de apoio, uma vez por versao.
        string? updatedFrom = _demo is null ? Changes.UpdatedFrom(_settings.LastVersion, AppInfo.Version, _settings.OnboardingDone)
            : _demo.Contains("apoio") ? "" : null;
        if (_demo is null && _settings.LastVersion != AppInfo.Version) { _settings.LastVersion = AppInfo.Version; _settings.Save(); }
        if (silentStartup) updatedFrom = null;
        BeginRefresh(openPanelWhenDone: !_safeStartup && (!startedByWindows || _settings.OpenPanelOnWindowsStartup) && !welcome && updatedFrom is null);
        if (welcome) _ui.BeginInvoke(ShowOnboarding);
        else _supportAfterReading = updatedFrom; // depois da leitura: o contador ja inclui o que esta no painel
    }

    /// <summary>Tela de apoio e "O que mudou", depois de uma atualizacao.</summary>
    private void ShowSupport(string updatedFrom)
    {
        var w = new SupportWindow(_demo is null ? _settings.DevicesSeen.Count : 4, _demo is null ? _settings.LowAlerts : 12, Changes.Since(updatedFrom));
        w.ShowOnPrimary();
    }

    /// <summary>Boas-vindas da beta: na primeira abertura e por "Rever a apresentacao".</summary>
    public void ShowOnboarding()
    {
        if (_onboarding is not null) { _onboarding.Activate(); return; }
        _panel?.Hide();
        _onboarding = new OnboardingWindow();
        _onboarding.StepChanged += OnOnboardingStep;
        _onboarding.SendDeviceRequested += ShowSendDevice;
        _onboarding.SearchAgainRequested += () => BeginRefresh();
        if (_last is not null) ShowFoundInOnboarding(_last);
        _onboarding.Closed += (_, _) =>
        {
            _onboarding = null;
            EndShowcase();
            if (_demo is null && !_settings.OnboardingDone)
            {
                _settings.OnboardingDone = true;
                _settings.Save();
            }
            Panel.ShowNearTray();
        };
        _onboarding.ShowOnPrimary();
    }

    /// <summary>
    /// Tela 2: painel e widget abertos e pulsando, anel no icone. Tela 3:
    /// destaque no Atualizar. Tela 4: no reloginho e em "Mostrar outros".
    /// Sem aparelho com bateria na ultima leitura, painel e widget mostram
    /// exemplos (decidido em 2026-11-05). Nada aqui le aparelho.
    /// </summary>
    private void OnOnboardingStep(int step)
    {
        // Telas 1 e 2 (boas-vindas, "Achei estes aparelhos") nao destacam nada.
        if (step <= OnboardingWindow.FoundPage) { EndShowcase(); return; }
        step -= OnboardingWindow.FoundPage;

        var devices = _last?.Devices ?? Array.Empty<DeviceEntry>();
        var examples = PanelView.MainRows(devices, _settings.LowBatteryThreshold, DateTime.UtcNow).Count == 0 ? Demo.Examples() : null;
        var pulse = Theme.Pulse();
        var spot = step switch { 1 => PanelWindow.Spot.Panel, 2 => PanelWindow.Spot.Refresh, _ => PanelWindow.Spot.Others };

        Panel.SetShowcase(true, examples, spot, pulse);
        if (!Panel.IsVisible) Panel.ShowNearTray();
        if (step == 1) Widget.SetShowcase(true, examples, pulse);
        else _widget?.SetShowcase(false);

        _trayRing?.Close();
        _trayRing = null;
        if (step == 1 && Native.TrayIconRect(_tray) is { } icon)
        {
            _trayRing = new TrayRingWindow(icon, pulse);
            _trayRing.Show();
        }
        else if (step == 1) Log.Write("Boas-vindas: icone da bandeja nao encontrado (escondido na setinha?); sem anel.");

        _onboarding?.Activate(); // o painel abrindo toma o foco; as setas e o Enter continuam na apresentacao
    }

    private void ShowFoundInOnboarding(RefreshResult result) =>
        _onboarding?.ShowFound(PanelView.MainRows(result.Devices, _settings.LowBatteryThreshold, DateTime.UtcNow), PanelView.Others(result.Devices.Where(d => !d.Reading.NoBattery)).Count);

    /// <summary>"Mandar meu aparelho": Configuracoes e a apresentacao.</summary>
    public void ShowSendDevice()
    {
        if (!AppInfo.HasRepository) return;
        if (_sendDevice is not null) { _sendDevice.Activate(); return; }
        _sendDevice = new SendDeviceWindow(_last?.Devices ?? Array.Empty<DeviceEntry>());
        _sendDevice.Closed += (_, _) => _sendDevice = null;
        _sendDevice.Show();
    }

    private void EndShowcase()
    {
        _panel?.SetShowcase(false);
        _widget?.SetShowcase(false);
        _trayRing?.Close();
        _trayRing = null;
    }

    private PanelWindow CreatePanel()
    {
        var panel = new PanelWindow(_settings)
        {
            OthersExpanded = _othersExpanded, RecentDisconnects = _recentDisconnects, PendingHidConsent = _service.PendingHidConsent,
        };
        panel.SetHotkeyStatus(_hotkeyStatus);
        panel.SetRates(_rates);
        panel.ReadHistory = ReadHistory;
        panel.ClearHistory = ClearHistory;
        panel.ExportHistory = ExportHistory;
        panel.RefreshRequested += () => BeginRefresh();
        panel.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                EndTrayHover();
                _panelIdle.Stop();
                if (PanelView.ReadOnOpen(_last?.WhenUtc, DateTime.UtcNow)) BeginRefresh();
            }
            else if (!_disposed && ReferenceEquals(_panel, panel))
            {
                _othersExpanded = panel.OthersExpanded;
                _panelIdle.Start();
            }
        };
        panel.OnboardingRequested += ShowOnboarding;
        panel.SendDeviceRequested += ShowSendDevice;
        panel.NotifySampleRequested += ShowNotifySample;
        panel.AllowRequested += Allow;
        panel.UpdateRequested += () => { if (_pendingUpdate is not null) ApplyUpdate(); else CheckForUpdates(quiet: true, fromPanel: true); };
        if (_pendingUpdate is not null) panel.SetUpdateStatus(L.T($"Reiniciar e atualizar para {_pendingUpdate.TargetFullRelease.Version}", $"Restart and update to {_pendingUpdate.TargetFullRelease.Version}"), true);
        else if (_updates is not null) panel.SetUpdateStatus(L.T("Procurar atualização", "Check for updates"), true);
        else panel.SetUpdateStatus(L.T("Update source not configured", "Update source not configured"), false);
        panel.RestartRequested += Restart;
        panel.SettingsChanged += () =>
        {
            if (_last is not null) UpdateTrayIcon(_last);
            else UpdateTrayVisual();
            UpdateEdgeWidget(settingsChanged: true);
            UpdateTaskbarIndicator();
            UpdateDesktopWidget(optionsChanged: true);
            ApplyGameAndHotkeys();
            if (_updates is not null && _settings.AutoUpdateChecks) _updateTimer.Start();
            else _updateTimer.Stop();
            _bluetoothTimer.Interval = TimeSpan.FromSeconds(_settings.BluetoothPollingSeconds);
            SyncTimedRead();
            if (_historyRecording && !_settings.HistoryEnabled && _history is { } history)
                _historyWork = _historyWork.ContinueWith(_ => history.ReleaseCache(), TaskScheduler.Default);
            if (_historyRecording != _settings.HistoryEnabled)
            {
                if (!_settings.HistoryEnabled) PublishRates(new());
                else if (_last is { } current) RecordHistory(null, current);
            }
            _historyRecording = _settings.HistoryEnabled;
        };
        if (_last is not null) panel.ShowResult(_last);
        panel.SetBusy(_panelBusy);
        panel.IsVisibleChanged += (_, _) => _indicator?.ProbeZOrder();
        LogMemory("panel created");
        return panel;
    }

    private void ReleaseHiddenPanel()
    {
        _panelIdle.Stop();
        if (_disposed || _onboarding is not null || _panel is not { IsVisible: false } panel) return;
        _othersExpanded = panel.OthersExpanded;
        _panel = null;
        panel.Close();
        LogMemory("panel released");
    }

    /// <summary>Vidro e' janela por pixel; Sistema/Solido, janela com moldura: trocar recria.</summary>
    private void OnThemeChanged() => _ui.BeginInvoke(() =>
    {
        bool wantLayered = Theme.Layered;
        if (_disposed || _panel is not { } old || old.IsLayered == wantLayered) return;

        bool wasVisible = old.IsVisible;
        bool inSettings = old.IsShowingSettings;
        string settingsGroup = old.SettingsGroupKey;
        _othersExpanded = old.OthersExpanded;
        _panel = null;
        old.Close();
        if (wasVisible)
        {
            Panel.ShowNearTray();
            if (inSettings) Panel.OpenSettings(settingsGroup);
        }
    });

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        // Tema claro/escuro, transparencia e cor de destaque chegam como General/Color.
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
            _ui.BeginInvoke(() =>
            {
                Theme.Apply(_settings);
                if (_last is not null) UpdateTrayIcon(_last);
                else UpdateTrayVisual();
            });
    }

    private void ApplyGameAndHotkeys()
    {
        if (_demo is null && !_safeStartup)
        {
            try { _hotkeyStatus = _hotkeys.Apply(_settings.PanelHotkey, _settings.RefreshHotkey); }
            catch (Exception ex)
            {
                Log.Error("GlobalHotkeys", ex);
                _hotkeyStatus = L.T("Shortcut unavailable or already in use", "Shortcut unavailable or already in use");
            }
            _panel?.SetHotkeyStatus(_hotkeyStatus);
        }
        if (_settings.AutoGameMode && !_settings.GameMode && _demo is null && !_safeStartup) _gameTimer.Start();
        else _gameTimer.Stop();
        bool motionChanged = Motion.AppEnabled != _settings.AnimationsEnabled;
        Motion.AppEnabled = _settings.AnimationsEnabled;
        UpdateGameMode(motionChanged);
    }

    private void UpdateGameMode(bool motionChanged = false)
    {
        bool active = _settings.GameMode || (_settings.AutoGameMode && _demo is null && !_safeStartup && Native.ForegroundIsFullscreen());
        if (!motionChanged && Motion.GameMode == active) return;
        bool exited = Motion.GameMode && !active;
        Motion.GameMode = active;
        UpdateTrayVisual();
        UpdateTaskbarIndicator();
        _panel?.RefreshMotion();
        _widget?.RefreshMotion();
        if (exited && _settings.AlertsEnabled && _last is { } result) EvaluateLowBattery(result);
    }

    private void FillMenu()
    {
        var rows = PanelView.MainRows(_last?.Devices ?? [], _settings.LowBatteryThreshold, DateTime.UtcNow, _settings);
        rows = rows.Select(row => row with { Remaining = _rates.TryGetValue(row.Key, out var rate) ? PanelView.Remaining(row, rate) : null }).ToList();
        void OpenPanel() => Panel.ShowNearTray();
        var exit = new List<TrayMenu.Command>();
        if (_pendingUpdate is { } update)
            exit.Add(new(L.T($"Reiniciar e atualizar para {update.TargetFullRelease.Version}", $"Restart and update to {update.TargetFullRelease.Version}"), Icons.Refresh, ApplyUpdate, Highlight: true));
        else if (_updates is not null)
            exit.Add(new(L.T("Procurar atualização", "Check for updates"), Icons.Info, () => CheckForUpdates(quiet: false)));
        exit.Add(new(L.T("Sair", "Exit"), Icons.Close, Exit));

        _menu.Fill(rows, OpenPanel,
        [
            new(L.T("Abrir painel", "Open panel"), Icons.Battery, OpenPanel),
            new(L.T("Atualizar agora", "Refresh now"), Icons.Refresh, () => BeginRefresh()),
            new(L.T("Copiar resumo da bateria", "Copy battery summary"), Icons.Copy, CopyBatterySummary),
            new(L.T("Configurações", "Settings"), Icons.Sliders, () => { OpenPanel(); Panel.OpenSettings(); }),
        ], exit);
    }

    private void CopyBatterySummary()
    {
        var rows = PanelView.MainRows(_last?.Devices ?? Array.Empty<DeviceEntry>(),
            _settings.LowBatteryThreshold, DateTime.UtcNow);
        try { System.Windows.Clipboard.SetText(PanelView.ClipboardSummary(rows)); }
        catch (System.Runtime.InteropServices.ExternalException error)
        {
            Log.Error("Clipboard", error);
            ShowBalloon(AppInfo.Name, L.T("Nao foi possivel copiar o resumo.", "Couldn’t copy the battery summary."),
                Forms.ToolTipIcon.Warning, silent: true);
        }
    }

    /// <summary>Abre um site ou arquivo no programa padrao do Windows.</summary>
    public static void OpenExternal(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Abrir", ex); }
    }

    public static void OpenDataFolder()
    {
        try
        {
            AppPaths.EnsureDir();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppPaths.DataDir,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) { Log.Error("AbrirPasta", ex); }
    }

    /// <summary>Chamado de outra thread (segunda instancia do exe pedindo o painel).</summary>
    public void ShowPanelFromAnyThread() => _ui.BeginInvoke(() => { if (!_disposed) Panel.ShowNearTray(); });

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs args)
    {
        if (args.Mode is not (Microsoft.Win32.PowerModes.Resume or Microsoft.Win32.PowerModes.Suspend))
            return;

        _ui.BeginInvoke(() =>
        {
            if (_disposed) return;
            _resumeSettle.Stop();
            if (args.Mode == Microsoft.Win32.PowerModes.Resume) _resumeSettle.Start();
            else
            {
                _trayBattery = _trayBattery with { Charging = false };
                UpdateTrayVisual();
                _trayHoverRows = [];
                EndTrayHover();
            }
        });
    }

    private bool BeginRefresh(bool openPanelWhenDone = false)
    {
        if (_disposed) return false;
        if (_turns.IsLive)
        {
            _fullRefreshPending = true;
            _openAfterPendingRefresh |= openPanelWhenDone;
            return true;
        }
        if (!_turns.TryStartFull()) return false;

        _panelBusy = true;
        _panel?.SetBusy(true);

        Task.Run(async () =>
        {
            if (_demo is not null)
            {
                await Task.Delay(1500); // da tempo de ver o "lendo..."
                return Demo.Result(_demo);
            }
            return _service.Refresh();
        }).ContinueWith(task =>
        {
            var result = task.IsFaulted
                ? new RefreshResult { Devices = Array.Empty<DeviceEntry>(), FatalError = task.Exception?.GetBaseException().Message }
                : task.Result;

            _ui.BeginInvoke(() =>
            {
                try
                {
                    if (_disposed) return;
                    ApplyResult(result.KeepPreviousOnFailure(_last), completesRefresh: true);
                    if (openPanelWhenDone) Panel.ShowNearTray();
                }
                catch (Exception ex) { Log.Error("BeginRefresh.Continue", ex); }
                finally
                {
                    _turns.EndFull();
                    SyncWakeLook();
                    if (!StartPendingRefresh()) ResumeDeferredLive();
                }
            });
        }, TaskScheduler.Default);
        return true;
    }

    /// <summary>So as linhas ao vivo (escuta passiva e Bluetooth), sobre a ultima leitura.</summary>
    private void RefreshLive(bool passive, bool bluetooth, bool notify = false)
    {
        if (_disposed) return;
        var previous = _last;
        if (previous is null || !_turns.TryStartLive())
        {
            _turns.DeferLive((passive ? LiveRead.Passive : LiveRead.None) |
                (bluetooth ? LiveRead.Bluetooth : LiveRead.None) | (notify ? LiveRead.Notify : LiveRead.None));
            return;
        }

        RunLive(previous, () => _service.RefreshLive(previous, passive, bluetooth), notify, repaint: bluetooth);
    }

    private void SyncTimedRead()
    {
        if (_demo is not null || _safeStartup || _settings.AutoReadMinutes <= 0 || _settings.ListenOnly) { _timedRead.Stop(); SyncWakeLook(); return; }
        var interval = TimeSpan.FromMinutes(_settings.AutoReadMinutes);
        if (_timedRead.IsEnabled && _timedRead.Interval == interval) return;
        _timedRead.Stop();
        _timedRead.Interval = interval;
        _timedRead.Start();
        SyncWakeLook();
    }

    /// <summary>Follows the automatic refresh: off with it, and running only while a mouse is silent.</summary>
    private void SyncWakeLook()
    {
        bool waiting = !_disposed && _timedRead.IsEnabled && _last is { } result && _service.HasSilentMouse(result);
        if (waiting == _wakeLook.IsEnabled) return;
        if (waiting) { _wakeLook.Start(); return; }
        _wakeLook.Stop();
        _wake.Reset();
    }

    private void ReadOnMovement()
    {
        if (_disposed || _last is not { } previous) return;
        bool allowed = !Motion.GameMode && !_turns.IsLive && !Native.ForegroundIsFullscreen();
        if (!_wake.ShouldRead(Native.CursorPos(), allowed, DateTime.UtcNow) || !_turns.TryStartLive()) return;
        var interval = _timedRead.Interval;
        RunLive(previous, () => _service.ReadKnown(previous, interval, DateTime.UtcNow, onlySilentMice: true), notify: false, repaint: false);
    }

    /// <summary>Never during a game or a full-screen app; the next turn comes by itself.</summary>
    private void ReadOnTimer()
    {
        if (_disposed || _last is not { } previous || Motion.GameMode || Native.ForegroundIsFullscreen() || !_turns.TryStartLive()) return;
        var interval = _timedRead.Interval;
        RunLive(previous, () => _service.ReadKnown(previous, interval, DateTime.UtcNow), notify: false, repaint: false);
    }

    /// <summary>Runs a reading over the last result off the UI thread. The live turn is already taken.</summary>
    private void RunLive(RefreshResult previous, Func<RefreshResult?> read, bool notify, bool repaint)
    {
        Task.Run(read).ContinueWith(task =>
        {
            var result = task.IsFaulted ? null : task.Result;
            _ui.BeginInvoke(() =>
            {
                try
                {
                    // Uma leitura completa que terminou no meio tem precedencia.
                    if (result is not null && ReferenceEquals(_last, previous)) ApplyResult(result, notify);
                    else if (repaint && ReferenceEquals(_last, previous))
                        UpdateTrayIcon(previous); // An unchanged reading can still become stale.
                }
                catch (Exception ex) { Log.Error("RefreshLive.Continue", ex); }
                finally { EndLive(); }
            });
        }, TaskScheduler.Default);
    }

    private int _passiveCallbackQueued;

    private void OnLiveValueChanged()
    {
        if (Interlocked.Exchange(ref _passiveCallbackQueued, 1) != 0) return;
        _ui.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            Interlocked.Exchange(ref _passiveCallbackQueued, 0);
            RefreshLive(passive: true, bluetooth: false);
        }));
    }

    /// <summary>Fim de uma leitura ao vivo ou de conexao; repinta o valor da escuta que chegou no meio dela.</summary>
    private void EndLive()
    {
        _turns.EndLive();
        SyncWakeLook();
        if (!StartPendingRefresh()) ResumeDeferredLive();
    }

    /// <summary>The full reading that was asked for while another reading was running, if any.</summary>
    private bool StartPendingRefresh()
    {
        if (!_fullRefreshPending) return false;
        bool open = _openAfterPendingRefresh;
        _fullRefreshPending = _openAfterPendingRefresh = false;
        return BeginRefresh(open);
    }

    private void ResumeDeferredLive()
    {
        if (_disposed || _last is null) return;
        var pending = _turns.TakeDeferredLive();
        if (pending == LiveRead.None) return;
        RefreshLive(passive: (pending & LiveRead.Passive) != 0, bluetooth: (pending & LiveRead.Bluetooth) != 0,
            notify: (pending & LiveRead.Notify) != 0);
    }

    private void ApplyResult(RefreshResult result, bool notify = false, bool completesRefresh = false)
    {
        if (_disposed) return;
        var before = _last;
        _recentDisconnects.Update(before, result, DateTime.UtcNow, _settings.DisconnectedVisibleMinutes);
        _last = result;
        BatteryAlertPolicy.ForgetDisconnected(_alerted, result);
        if (result.FatalError is null && _alertedThresholds.Count > 0)
        {
            var connected = result.Devices.Where(d => d.IsConnected).Select(d => d.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in _alertedThresholds.Keys.Where(key => !connected.Contains(key)).ToArray())
                _alertedThresholds.Remove(key);
        }
        if (completesRefresh) _panelBusy = false;
        _panel?.ShowResult(result, completesRefresh);
        UpdateEdgeWidget();
        UpdateDesktopWidget();
        UpdateTaskbarIndicator();
        UpdateTrayIcon(result);
        ShowFoundInOnboarding(result);
        if (_demo is null && result.FatalError is null)
        {
            RecordHistory(before, result);
            if ((notify || result.PowerChanged.Count > 0) && before is not null) AnnounceChanges(before, result);
            RemindToUnplug(result, before is null ? [] : AnnounceCharging(before, result));
            if (_settings.AlertsEnabled) EvaluateLowBattery(result);
            NoteDevicesSeen(result);
        }
        if (_supportAfterReading is { } from) { _supportAfterReading = null; ShowSupport(from); }
    }

    private void UpdateDesktopWidget(bool optionsChanged = false)
    {
        var rows = _safeStartup || !_settings.DesktopWidgetEnabled
            ? Array.Empty<TaskbarDevice>()
            : DesktopBatteryWindow.SelectRows(_last?.Devices ?? [], _settings);
        if (rows.Count == 0)
        {
            _desktopWidget?.Close();
            _desktopWidget = null;
            return;
        }
        optionsChanged |= _desktopWidget is null;
        _desktopWidget ??= new DesktopBatteryWindow(_settings);
        _desktopWidget.Update(rows, optionsChanged);
    }

    private WidgetWindow CreateWidget()
    {
        var widget = new WidgetWindow(_settings);
        widget.OpenPanelRequested += () => Panel.ShowNearTray();
        widget.RefreshRequested += () => BeginRefresh();
        widget.PositionChanged += () => _settings.Save();
        widget.AllowRequested += Allow;
        widget.SetRates(_rates);
        if (_demo?.Contains("widget") == true) widget.PinExpanded();
        return widget;
    }

    private void UpdateEdgeWidget(bool settingsChanged = false)
    {
        if (_safeStartup || !_settings.WidgetEnabled)
        {
            if (_onboarding is null && _widget is { } old)
            {
                _widget = null;
                old.Close();
            }
            return;
        }

        if (_last is not { } result) return;
        if (_widget is null && !result.Devices.Any(d => d.ShowsBattery && _settings.PreferencesFor(d.Key)?.Hidden != true))
            return;
        if (settingsChanged) Widget.ApplySettings();
        Widget.ShowResult(result);
    }

    private BatteryHistory History => _history ??= new BatteryHistory(Path.Combine(AppPaths.DataDir, "battery-history.json"));

    private void RecordHistory(RefreshResult? before, RefreshResult result)
    {
        if (!_settings.HistoryEnabled) return;
        var previous = before?.Devices.Where(d => d.IsConnected).Select(d => d.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var observations = new List<HistoryObservation>();
        foreach (var device in result.Devices)
        {
            if (!device.IsSupported || !device.IsConnected || _settings.PreferencesFor(device.Key)?.ExcludeFromHistory == true) continue;
            bool justConnected = previous is not null && !previous.Contains(device.Key);
            if (BatteryHistory.Observe(device, justConnected, now) is { } observation) observations.Add(observation);
        }
        var history = History;
        var cutoff = now.AddDays(-_settings.HistoryRetentionDays);
        var keys = result.Devices.Where(d => d.IsConnected && _settings.PreferencesFor(d.Key)?.ExcludeFromHistory != true).Select(d => d.Key).ToList();
        _historyWork = _historyWork.ContinueWith(_ =>
        {
            try
            {
                history.Record(observations, cutoff);
                PublishRates(history.Rates(keys, now));
            }
            catch (Exception ex) { Log.Error("RecordHistory", ex); }
        }, TaskScheduler.Default);
    }

    private Dictionary<string, BatteryRates> _rates = new();

    /// <summary>From the history thread to the panel. An answer that arrives after recording was turned off is dropped.</summary>
    private void PublishRates(Dictionary<string, BatteryRates> rates) => _ui.BeginInvoke(() =>
    {
        if (_disposed) return;
        _rates = _settings.HistoryEnabled ? rates : new();
        _panel?.SetRates(_rates);
        _widget?.SetRates(_rates);
    });

    private Task<DeviceHistory> ReadHistory(string key)
    {
        var history = History;
        var cutoff = DateTime.UtcNow.AddDays(-_settings.HistoryRetentionDays);
        bool keepCache = _settings.HistoryEnabled;
        return _historyWork.ContinueWith(_ =>
        {
            try { return history.Read(key, cutoff); }
            finally { if (!keepCache) history.ReleaseCache(); }
        }, TaskScheduler.Default);
    }

    private Task ClearHistory()
    {
        var history = History;
        return _historyWork = _historyWork.ContinueWith(_ => { history.Clear(); PublishRates(new()); }, TaskScheduler.Default);
    }

    private Task<string> ExportHistory()
    {
        var history = History;
        var cutoff = DateTime.UtcNow.AddDays(-_settings.HistoryRetentionDays);
        bool keepCache = _settings.HistoryEnabled;
        return _historyWork.ContinueWith(_ =>
        {
            try { return history.Export(cutoff); }
            finally { if (!keepCache) history.ReleaseCache(); }
        }, TaskScheduler.Default);
    }

    /// <summary>Contador da tela de apoio: so o aviso que de fato aparece.</summary>
    private void CountLowAlert(NoticeKind what)
    {
        if (_demo is not null || EffectivePlace(what) == "off") return;
        _settings.LowAlerts++;
        _settings.Save();
    }

    /// <summary>Contador da tela de apoio: aparelho que apareceu com bateria pela primeira vez.</summary>
    private void NoteDevicesSeen(RefreshResult result)
    {
        var fresh = result.Devices.Where(d => d.ShowsBattery && !_settings.DevicesSeen.Contains(d.Key)).Select(d => d.Key).ToList();
        if (fresh.Count == 0) return;
        _settings.DevicesSeen.AddRange(fresh);
        _settings.Save();
    }

    private void UpdateTrayIcon(RefreshResult result)
    {
        var rows = PanelView.MainRows(result.Devices, _settings.LowBatteryThreshold, DateTime.UtcNow, _settings);

        var trayDevices = string.IsNullOrEmpty(_settings.TrayDeviceKey) ? result.Devices
            : result.Devices.Where(d => string.Equals(d.Key, _settings.TrayDeviceKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ReadingService.ModelKey(d.Key), _settings.TrayDeviceKey, StringComparison.OrdinalIgnoreCase));
        _trayBattery = TrayBatteryState.From(trayDevices.Where(d => _settings.PreferencesFor(d.Key)?.ExcludeFromTray != true), DateTime.UtcNow);
        UpdateTrayVisual();
        _trayHoverRows = rows;
        if (_trayHoverCard?.IsVisible == true) _trayHoverCard.ShowAt(HoverAnchor(), rows);
    }

    private void BeginTrayHover()
    {
        if (_panel?.IsVisible == true || _menu.Visible) return;
        var (x, y) = Native.CursorPos();
        _trayHoverPoint = (x, y);
        if (_trayHoverTimer.IsEnabled)
        {
            if (_trayHoverRect is { } previous && !IsOver(previous, x, y)) _trayHoverRect = null;
            return;
        }
        _trayHoverRect = Native.TrayIconRect(_tray, includeOverflow: true) is { } rect && IsOver(rect, x, y) ? rect : null;
        _trayHoverStarted = Environment.TickCount64;
        _trayHoverTimer.Start();
    }

    private void TrackTrayHover()
    {
        var (x, y) = Native.CursorPos();
        if (!StillHovering(_trayHoverRect, _trayHoverPoint, (x, y)) || !_tray.Visible || _menu.Visible)
        {
            EndTrayHover();
            return;
        }
        long now = Environment.TickCount64;
        if (now - _trayHoverStarted < 450) return;
        var currentRect = Native.TrayIconRect(_tray, includeOverflow: true);
        if (_trayHoverRect is { } known && currentRect is { } moved && moved != known && !IsOver(moved, x, y))
        {
            EndTrayHover();
            return;
        }
        _trayHoverRect = currentRect is { } current && IsOver(current, x, y) ? current : null;
        _trayHoverStarted = now;
        if (_trayHoverCard?.IsVisible == true) return;
        _trayHoverCard ??= new TrayHoverCard();
        _trayHoverCard.ShowAt(HoverAnchor(), _trayHoverRows);
    }

    private Native.PixelRect HoverAnchor() =>
        _trayHoverRect ?? new Native.PixelRect(_trayHoverPoint.X, _trayHoverPoint.Y, _trayHoverPoint.X + 1, _trayHoverPoint.Y + 1);

    private static bool IsOver(Native.PixelRect rect, int x, int y) =>
        x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    internal static bool StillHovering(Native.PixelRect? icon, (int X, int Y) lastIconEvent, (int X, int Y) cursor) =>
        icon is { } rect ? IsOver(rect, cursor.X, cursor.Y) : cursor == lastIconEvent;

    private void EndTrayHover()
    {
        _trayHoverTimer.Stop();
        _trayHoverRect = null;
        _trayHoverCard?.Hide();
    }

    private DispatcherTimer? _memoryTimer;

    /// <summary>One read-only memory line with what is alive right now, so strip on/off and panel alive/released can be compared. Diagnostics only.</summary>
    private void LogMemory(string why)
    {
        if (!_settings.TaskbarIndicator.PlacementDiagnostics) return;
        Log.Write(MemoryProbe.Describe($"{why}; strip={(_indicator is null ? "off" : "on")}, panel={(_panel is null ? "released" : "alive")}, edgeWidget={(_widget is null ? "no" : "yes")}"));
    }

    /// <summary>Memory numbers in the log every 5 minutes, only while placement diagnostics is on. Read-only.</summary>
    private void SyncMemoryProbe(bool on)
    {
        if (!on)
        {
            _memoryTimer?.Stop();
            _memoryTimer = null;
            return;
        }
        if (_memoryTimer is not null) return;
        _memoryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
        _memoryTimer.Tick += (_, _) => { if (!_disposed) LogMemory("periodic"); };
        _memoryTimer.Start();
        LogMemory("diagnostics on");
    }

    private void UpdateTaskbarIndicator()
    {
        var options = _settings.TaskbarIndicator;
        SyncMemoryProbe(options.PlacementDiagnostics);
        if (!options.Enabled)
        {
            CloseTaskbarIndicator();
            return;
        }

        var rows = TaskbarIndicator.Select(_last?.Devices ?? [], options, _settings.LowBatteryThreshold, DateTime.UtcNow, _settings);
        bool created = _indicator is null;
        if (created)
        {
            var indicator = new TaskbarIndicatorWindow(() => Panel.ShowNearTray());
            _indicator = indicator;
            indicator.Closed += (_, _) =>
            {
                if (!ReferenceEquals(_indicator, indicator)) return;
                _indicator = null;
                if (!_disposed) _ui.BeginInvoke(new Action(UpdateTaskbarIndicator));
            };
        }
        _indicator?.Update(rows, options);
        if (created) LogMemory("strip created");
    }

    private void CloseTaskbarIndicator()
    {
        var indicator = _indicator;
        _indicator = null;
        indicator?.Close();
        if (indicator is not null) LogMemory("strip closed");
    }

    private void UpdateTrayVisual()
    {
        bool animate = _trayBattery.Charging && !_settings.TrayMonochrome && _settings.TrayAnimateCharging && Motion.Enabled;
        double cycle = _settings.TrayAnimationSeconds * 1000;
        if (animate)
        {
            // Long cycles hold each color for more than the default 100 ms.
            var interval = TimeSpan.FromMilliseconds(Math.Max(100, cycle / TrayIconFactory.ChargingFrames));
            if (_chargeTimer.Interval != interval) _chargeTimer.Interval = interval;
        }
        if (animate && !_chargeTimer.IsEnabled)
        {
            _chargingStarted = Environment.TickCount64;
            _chargeTimer.Start();
        }
        else if (!animate && _chargeTimer.IsEnabled) _chargeTimer.Stop();

        int rgb = animate ? TrayIconFactory.ChargingColor((int)(((Environment.TickCount64 - _chargingStarted) % cycle) * TrayIconFactory.ChargingFrames / cycle))
            : TrayColor();
        int? percent = _settings.TrayShowPercentage ? _trayBattery.Minimum : null;
        var icon = TrayIcon(rgb, percent);
        if (!ReferenceEquals(_tray.Icon, icon)) _tray.Icon = icon;
        int size = icon.Width;
        if (percent != _displayedTrayPercent || size != _displayedTraySize)
        {
            _displayedTrayPercent = percent;
            _displayedTraySize = size;
            foreach (var key in _trayIcons.Keys.Where(key => key.Size != size || (key.Percent.HasValue && key.Percent != percent)).ToArray())
            {
                _trayIcons[key].Dispose();
                _trayIcons.Remove(key);
            }
        }
    }

    private int TrayColor() => _settings.TrayMonochrome ? (Theme.IsDark ? 0xEEEEEE : 0x353535)
        : _trayBattery.StaticColor(_settings.TrayLowLimit, _settings.TrayMediumLimit);

    private System.Drawing.Icon TrayIcon(int rgb, int? percent = null)
    {
        int? level = percent is null ? TrayIconFactory.Level(_trayBattery.Minimum, _trayBattery.Charging) : null;
        var key = (TrayIconFactory.SmallIconSize, rgb, percent, level);
        if (!_trayIcons.TryGetValue(key, out var icon))
            _trayIcons[key] = icon = TrayIconFactory.Create(rgb, key.Item1, percent, level);
        return icon;
    }

    /// <summary>
    /// Avaliado SOMENTE aqui, no fim de uma leitura. Nao ha watchdog de fundo.
    /// So dispara para valores lidos agora -- nunca para valor de cache.
    /// </summary>
    private void EvaluateLowBattery(RefreshResult result)
    {
        if (result.FatalError is not null) return;
        bool seed = !_seededBatteryAlerts || _notificationThreshold != _settings.LowBatteryThreshold;
        if (seed)
        {
            _seededBatteryAlerts = true;
            _notificationThreshold = _settings.LowBatteryThreshold;
            _alerted.Clear();
            _alertedThresholds.Clear();
        }
        var now = DateTime.UtcNow;
        foreach (var device in result.Devices)
        {
            // Aparelho que nao esta conectado nao gera alerta. Importa por
            // causa do Bluetooth: o Windows guarda o ultimo percentual do
            // aparelho desligado, e sem esta guarda um fone na gaveta com 15%
            // avisaria "bateria baixa" a cada leitura.
            if (!BatteryAlertPolicy.CanWarnLow(device, now)) continue;
            var preference = _settings.PreferencesFor(device.Key);
            if (preference?.MuteNotifications == true) continue;

            if (device.Reading.Percent is int p)
            {
                int limit = Math.Clamp(preference?.AlertThreshold ?? _settings.LowBatteryThreshold, 1, 99);
                var previous = _alertedThresholds.GetValueOrDefault(device.Key);
                int announced = previous.Limit == limit ? previous.Announced : 0;
                int? crossed = BatteryAlertPolicy.CrossedThreshold(p, limit, ref announced);
                if (crossed is not null && !seed && DeferNotifications(crossed <= 5))
                {
                    if (!Motion.GameMode) _deferredAlerts.Start();
                    continue;
                }
                _alertedThresholds[device.Key] = (limit, announced);
                if (crossed is not null && !seed) SendLow(device, $"{p}%", crossed <= 5);
            }
            else if (device.Reading.Level is "LOW" or "EMPTY")
            {
                if (_alerted.Contains(device.Key)) continue;
                if (!seed && DeferNotifications(device.Reading.Level == "EMPTY"))
                {
                    if (!Motion.GameMode) _deferredAlerts.Start();
                    continue;
                }
                _alerted.Add(device.Key);
                if (!seed) SendLow(device, Known.LevelLabelPtBr(device.Reading.Level), device.Reading.Level == "EMPTY");
            }
            else _alerted.Remove(device.Key);
        }
    }

    private void SendLow(DeviceEntry device, string value, bool critical)
    {
        Announce(new Notice(device.Key, device.DisplayName, device.Kind, NoticeKind.Low, value, Low: true, Critical: critical));
    }

    // ---------------- aviso de conexao ----------------

    private readonly HashSet<string> _pendingReading = new(StringComparer.OrdinalIgnoreCase);

    private void OnHidChanged(string path, bool arrived)
    {
        _turns.Note(path, arrived);
        // Um aparelho chega em varias colecoes seguidas: espera assentar e trata tudo junto.
        _arrivalSettle.Stop();
        _arrivalSettle.Interval = ReadingTurns.Settle;
        _arrivalSettle.Start();
    }

    private void OnArrivalSettled()
    {
        var previous = _last;
        if (previous is null) { _turns.Forget(); return; } // a primeira leitura completa ja vai ver tudo

        var (removed, arrived, retry) = _turns.Take(DateTime.UtcNow);
        if (retry is { } later) { _arrivalSettle.Interval = later; _arrivalSettle.Start(); }
        if (removed.Count == 0 && arrived.Count == 0) return;

        Task.Run(() =>
        {
            var r = previous;
            if (removed.Count > 0) r = _service.MarkRemoved(r, removed) ?? r;
            if (arrived.Count > 0) r = _service.ReadArrived(r, arrived, plan => _ui.BeginInvoke(() => BeginNotices(plan))) ?? r;
            return r;
        }).ContinueWith(task =>
        {
            var result = task.IsFaulted ? null : task.Result;
            _ui.BeginInvoke(() =>
            {
                try
                {
                    if (result is not null && !ReferenceEquals(result, previous) && ReferenceEquals(_last, previous)) ApplyResult(result, notify: true);
                    FinishPendingNotices();
                }
                catch (Exception ex) { Log.Error("Conexao.Continue", ex); }
                finally { EndLive(); }
            });
        }, TaskScheduler.Default);
    }

    /// <summary>A leitura de conexao comecou: no widget, o anel ja aparece com "Lendo...".</summary>
    private void BeginNotices(IReadOnlyList<Arriving> plan)
    {
        if (EffectivePlace(NoticeKind.Reading) != "widget" || DeferNotifications() || NotificationsMuted()) return;
        foreach (var a in plan)
        {
            if (_service.IsCableSideEffect(a.HardwareId)) continue;
            if (_settings.PreferencesFor(a.Key)?.MuteNotifications == true) continue;
            _pendingReading.Add(a.Key);
            Widget.Notify(new Notice(a.Key, a.Name, a.Kind, NoticeKind.Reading));
        }
    }

    /// <summary>Quem comecou "Lendo..." e nao voltou como conectado termina em "sem dado".</summary>
    private void FinishPendingNotices()
    {
        foreach (var key in _pendingReading.ToList())
        {
            if (DeferNotifications()) break;
            var d = _last?.Devices.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            Announce(new Notice(key, d?.DisplayName ?? "Aparelho", d?.Kind ?? DeviceKind.Generic,
                d is { IsConnected: false } ? NoticeKind.Disconnected : NoticeKind.Connected)); // receiver plugged in, headset off
        }
        _pendingReading.Clear();
    }

    /// <summary>Compara a leitura de antes com a de agora: quem entrou e quem saiu.</summary>
    private void AnnounceChanges(RefreshResult before, RefreshResult after)
    {
        if (DeferNotifications()) return;
        var old = before.Devices.GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var now = after.Devices.GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var arrived = new HashSet<string>(after.Arrived, StringComparer.OrdinalIgnoreCase);
        // Todo aparelho que conectou, ate sem suporte: sem aviso parecia que o app nao viu.
        foreach (var d in now.Values.Where(d => d.IsConnected))
        {
            if (!after.PowerChanged.Contains(d.Key) && _service.IsCableSideEffect(d.HardwareId))
            {
                // The charging cable makes Windows add/remove HID interfaces; that is not a connection.
                _pendingReading.Remove(d.Key);
                Log.Write($"Aviso de conexao ignorado (efeito do cabo de carga): {d.Key}.");
                continue;
            }
            bool wasOn = old.TryGetValue(d.Key, out var o) && o.IsConnected;
            if (wasOn && !_pendingReading.Contains(d.Key) && !arrived.Contains(d.Key)) continue;
            _pendingReading.Remove(d.Key);
            if ((!d.ShowsBattery || d.Reading.Status is ReadingStatus.NoData or ReadingStatus.Error) &&
                _service.PendingHidConsent(d) is { } consentKey)
            {
                Announce(new Notice(d.Key, d.DisplayName, d.Kind, NoticeKind.Consent, ConsentKey: consentKey));
                continue;
            }
            var (value, percent, _) = Fresh(d);
            if (d.Reading.IsCharging && (d.Reading.Status == ReadingStatus.Charging || BatteryAlertPolicy.HasFreshReading(d, DateTime.UtcNow)))
            {
                if (!wasOn) AnnounceCharge(d);
            }
            else
            {
                Announce(new Notice(d.Key, d.DisplayName, d.Kind, NoticeKind.Connected, value, Percent: percent));
            }
        }
        foreach (var o in old.Values.Where(o => o.IsConnected))
        {
            if ((now.TryGetValue(o.Key, out var n) && n.IsConnected) || arrived.Contains(o.Key)) continue;
            if (!after.PowerChanged.Contains(o.Key) && _service.IsCableSideEffect(o.HardwareId))
            {
                Log.Write($"Aviso de desconexao ignorado (efeito do cabo de carga): {o.Key}.");
                continue;
            }
            Announce(new Notice(o.Key, o.DisplayName, o.Kind, NoticeKind.Disconnected));
        }
    }

    /// <summary>
    /// So o que foi lido agora: cache nao vira numero de aviso (regra 6). O
    /// Bluetooth guarda o ultimo valor congelado ate o aparelho mandar outro:
    /// valor com carimbo de mais de 5 minutos, na hora de conectar, e' "sem dado".
    /// </summary>
    /// <returns>The devices whose "fully charged" notice was shown now.</returns>
    private HashSet<string> AnnounceCharging(RefreshResult before, RefreshResult after)
    {
        var saidFull = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var previous = before.Devices.Where(d => d.IsConnected).DistinctBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        foreach (var device in after.Devices)
        {
            if (!previous.TryGetValue(device.Key, out var old) || !BatteryAlertPolicy.HasFreshReading(device, now)) continue;
            if (device.Reading.ConfirmedCharging && !old.Reading.ConfirmedCharging)
                AnnounceCharge(device);
            else if (old.Reading.ConfirmedCharging && device.Reading.ChargingStateKnown && !device.Reading.ConfirmedCharging)
            {
                // Most devices only say "not charging" when they are full: at 100 % after a charge that is what it means.
                bool full = device.Reading.Percent == 100 || device.Reading.ChargeText == L.T("carga completa", "fully charged");
                bool shown = Announce(new Notice(device.Key, device.DisplayName, device.Kind,
                    full ? NoticeKind.ChargeComplete : NoticeKind.ChargeStopped, Percent: device.Reading.Percent));
                if (full && shown) saidFull.Add(device.Key);
            }
        }
        return saidFull;
    }

    private readonly ChargeReminder _chargeReminder = new();

    private void RemindToUnplug(RefreshResult result, HashSet<string> saidFull)
    {
        if (!_settings.ChargeReminderEnabled) { _chargeReminder.Clear(); return; }
        _chargeReminder.KeepOnly(result.Devices.Where(d => d.IsConnected).Select(d => d.Key));
        var now = DateTime.UtcNow;
        bool canShow = !DeferNotifications() && !NotificationsMuted();
        foreach (var device in result.Devices)
        {
            if (_chargeReminder.Due(device, now, _settings.ChargeReminderLevel, canShow, saidFull.Contains(device.Key)) &&
                device.Reading.Percent is int percent)
                Announce(new Notice(device.Key, device.DisplayName, device.Kind, NoticeKind.Unplug, $"{percent}%", Percent: percent));
        }
    }

    private void AnnounceCharge(DeviceEntry device)
    {
        int? percent = device.Reading.Percent;
        Announce(new Notice(device.Key, device.DisplayName, device.Kind, NoticeKind.Charging,
            percent is int p ? $"{p}%" : null, Percent: percent));
    }

    private (string? Value, int? Percent, bool Low) Fresh(DeviceEntry d) =>
        d.Reading.Status == ReadingStatus.Ok && !BatteryAlertPolicy.HasFreshReading(d, DateTime.UtcNow) ? (null, null, false) :
        d.Reading switch
    {
        { Status: ReadingStatus.Charging } => (L.T("no cabo", "wired"), null, false),
        { Status: ReadingStatus.Ok, Percent: int p } => ($"{p}%", p, p < _settings.LowBatteryThreshold),
        { Status: ReadingStatus.Ok, Level: { Length: > 0 } l } => (Known.LevelLabelPtBr(l), null, l is "LOW" or "EMPTY"),
        _ => (null, null, false),
    };

    private void Allow(string consentKey)
    {
        if (!Interop.HidRequest.WaitingConsent.ContainsKey(consentKey)) return;
        if (!_settings.AskAllowedDevices.Contains(consentKey, StringComparer.OrdinalIgnoreCase))
            _settings.AskAllowedDevices = [.. _settings.AskAllowedDevices, consentKey];
        _settings.Save();
        if (!BeginRefresh()) _fullRefreshPending = true; // the reading that is running started without this permission
    }

    /// <summary>Onde o aviso aparece: "widget", "windows" ou "off". Bateria baixa tem a chave propria.</summary>
    private string EffectivePlace(NoticeKind what)
    {
        bool enabled = what switch
        {
            NoticeKind.Connected or NoticeKind.Reading => _settings.NotifyConnected,
            NoticeKind.Disconnected => _settings.NotifyDisconnected,
            NoticeKind.Charging => _settings.NotifyCharging,
            NoticeKind.ChargeStopped => _settings.NotifyChargeStopped,
            NoticeKind.ChargeComplete => _settings.NotifyChargeComplete,
            _ => true,
        };
        if (!enabled) return "off";
        string place = _settings.NotifyPlace;
        if (what == NoticeKind.Low) { if (!_settings.AlertsEnabled) return "off"; if (place == "off") place = "windows"; }
        if (what == NoticeKind.Unplug) { if (!_settings.ChargeReminderEnabled) return "off"; if (place == "off") place = "windows"; } // has its own switch, like low battery
        if (place == "widget" && (_safeStartup || !_settings.WidgetEnabled || _widget?.CanNotify == false ||
            Native.ForegroundIsFullscreen(_widget))) place = "windows";
        return place;
    }

    /// <returns>False when nothing was shown: switched off, muted, or a game or full screen is in front.</returns>
    private bool Announce(Notice n)
    {
        var preference = _settings.PreferencesFor(n.Key);
        if (preference?.MuteNotifications == true && n.What != NoticeKind.Consent) return false;
        if (preference is not null) n = n with { Name = preference.Name ?? n.Name, Kind = preference.Category ?? n.Kind };
        string place = EffectivePlace(n.What);
        if (place == "off" || DeferNotifications(n.Critical) || NotificationsMuted() || (n.Critical && !_settings.NotifyCritical)) return false;
        if (n.What == NoticeKind.Low) CountLowAlert(n.What);
        Log.Write($"Aviso ({place}): {n.Name} {n.What} {n.Value ?? "sem dado"}.");
        if (place == "widget") { Widget.Notify(n); return true; }
        var (title, text) = n.Balloon;
        ShowBalloon(title, text, n.Low ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info, silent: true);
        if (_settings.NotifySound && n.Sound is { } c) Sounds.Play(c);
        return true;
    }

    private bool DeferNotifications(bool critical = false) => Motion.GameMode
        ? !critical || !_settings.GameCriticalAlerts
        : _settings.DeferNotificationsInFullScreen && Native.ForegroundIsFullscreen();

    private bool NotificationsMuted()
    {
        var now = DateTime.Now;
        return _settings.NotificationsMuted || BatteryAlertPolicy.InQuietHours(_settings.QuietStartMinute,
            _settings.QuietEndMinute, now.Hour * 60 + now.Minute) || Native.NotificationsQuiet();
    }

    /// <summary>
    /// Escolheu "No widget" ou "Do Windows" nas Configuracoes: um aviso de
    /// exemplo na hora, com o som. Usa o ultimo valor de um aparelho de
    /// verdade (ou o exemplo das boas-vindas); nao le nada.
    /// </summary>
    public void ShowNotifySample()
    {
        var rows = PanelView.MainRows(_last?.Devices ?? Array.Empty<DeviceEntry>(), _settings.LowBatteryThreshold, DateTime.UtcNow);
        if (rows.Count == 0) rows = PanelView.MainRows(Demo.Examples().Devices, _settings.LowBatteryThreshold, DateTime.UtcNow);
        var r = rows.FirstOrDefault(x => x.ValueKind == ValueKind.Percent) ?? rows.FirstOrDefault();
        if (r is null) return;
        string? value = r.ValueKind switch { ValueKind.Percent => $"{r.Percent}%", ValueKind.Band => r.BandLabel, _ => L.T("no cabo", "wired") };
        var done = new Notice(r.Key, r.Name, r.Kind, NoticeKind.Connected, value, r.IsLow, r.ValueKind == ValueKind.Percent ? r.Percent : null);

        string place = EffectivePlace(NoticeKind.Connected);
        if (place == "widget")
        {
            Widget.Notify(done with { What = NoticeKind.Reading });
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            later.Tick += (_, _) => { later.Stop(); _widget?.Notify(done); };
            later.Start();
        }
        else if (place == "windows")
        {
            var (title, text) = done.Balloon;
            ShowBalloon("Exemplo: " + title, text, Forms.ToolTipIcon.Info, silent: true);
            if (_settings.NotifySound && done.Sound is { } c) Sounds.Play(c);
        }
    }

    /// <summary>Procura e ja baixa; aplicar so com o clique (reinicia o app).</summary>
    private async void CheckForUpdates(bool quiet, bool fromPanel = false)
    {
        if (_updates is null || _checkingUpdate || _pendingUpdate is not null) return;
        _checkingUpdate = true;
        _panel?.SetUpdateStatus(L.T("Procurando…", "Checking…"), false);
        try
        {
            var info = await _updates.CheckForUpdatesAsync();
            if (info is null)
            {
                _panel?.SetUpdateStatus(fromPanel ? L.T("Você já tem a mais nova", "You have the latest") : L.T("Procurar atualização", "Check for updates"), !fromPanel);
                if (!quiet) ShowBalloon(AppInfo.Name, L.T($"Você já está na versão mais nova ({AppInfo.Version}).", $"You’re on the latest version ({AppInfo.Version})."), Forms.ToolTipIcon.Info);
                return;
            }
            await _updates.DownloadUpdatesAsync(info, progress => _ui.BeginInvoke(() =>
            {
                if (!_disposed && _checkingUpdate && _pendingUpdate is null)
                    _panel?.SetUpdateStatus($"{L.T("Downloading update", "Downloading update")} · {progress}%", false);
            }));
            if (_disposed) return;
            _pendingUpdate = info;
            string version = info.TargetFullRelease.Version.ToString();
            Log.Write($"Atualização {version} baixada.");

            // Canal de teste: troca sozinho, sem esperar o clique (pedido do dono
            // em 2026-11-03). Volta quieto pelo --startup, como no login.
            _panel?.SetUpdateStatus(L.T($"Reiniciar e atualizar para {version}", $"Restart and update to {version}"), true);
            ShowBalloon(L.T("Atualização pronta", "Update ready"), L.T($"{AppInfo.Name} {version}: clique aqui para reiniciar e atualizar.", $"{AppInfo.Name} {version}: click here to restart and update."), Forms.ToolTipIcon.Info);
            _balloonIsUpdate = true;
        }
        catch (Exception ex)
        {
            Log.Error("Atualizador", ex);
            _panel?.SetUpdateStatus(fromPanel ? L.T("Não deu; tentar de novo", "Didn’t work; try again") : L.T("Procurar atualização", "Check for updates"), true);
            if (!quiet) ShowBalloon(AppInfo.Name, L.T("Não deu para procurar atualização. Detalhes no log.", "Couldn’t check for updates. Details in the log."), Forms.ToolTipIcon.Warning);
        }
        finally { _checkingUpdate = false; }
    }

    private void ApplyUpdate()
    {
        if (_updates is null || _pendingUpdate is null) return;
        Log.Write($"Aplicando atualização {_pendingUpdate.TargetFullRelease.Version}.");
        try { _tray.Visible = false; } catch { }
        // --startup: volta quieto, sem abrir o painel, como no login.
        try { _updates.ApplyUpdatesAndRestart(_pendingUpdate, new[] { "--startup" }); }
        catch (Exception ex)
        {
            Log.Error("Atualizador.Aplicar", ex);
            _tray.Visible = true;
        }
    }

    /// <param name="silent">Sem o som do Windows: o Ohm toca o dele (cai para o normal se nao der).</param>
    private void ShowBalloon(string title, string text, Forms.ToolTipIcon icon, bool silent = false)
    {
        _balloonIsUpdate = false;
        try
        {
            if (silent && Native.ShowSilentBalloon(_tray, title, text, icon == Forms.ToolTipIcon.Warning)) return;
            _tray.ShowBalloonTip(8000, title, text, icon);
        }
        catch (Exception ex) { Log.Error("Balloon", ex); }
    }

    /// <summary>Abre outra instancia com --restart (ela espera esta soltar o mutex) e sai.</summary>
    private void Restart()
    {
        Log.Write("Reabrindo (idioma).");
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, _demo is null ? "--restart" : $"--restart --demo {_demo}") { UseShellExecute = false }); }
        catch (Exception ex) { Log.Error("Restart", ex); return; }
        Exit();
    }

    private void Exit()
    {
        Log.Write("Saindo.");
        try { _tray.Visible = false; } catch { }
        System.Windows.Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _disposed = true;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        if (_demo is null) Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        Theme.Changed -= OnThemeChanged;
        _service.LiveValueChanged -= OnLiveValueChanged;
        _bluetoothTimer.Stop();
        _timedRead.Stop();
        _wakeLook.Stop();
        _chargeTimer.Stop();
        _gameTimer.Stop();
        _panelIdle.Stop();
        _hotkeys.Dispose();
        EndTrayHover();
        _trayHoverCard?.Close();
        _resumeSettle.Stop();
        _deferredAlerts.Stop();
        _updateTimer.Stop();
        _arrivalSettle.Stop();
        _devicesSettle.Stop();
        _watch?.Dispose();
        try { _service.Dispose(); } catch { }
        if (_history is { } history)
        {
            try
            {
                var flush = _historyWork.ContinueWith(_ => history.Flush(), TaskScheduler.Default);
                if (!flush.Wait(TimeSpan.FromSeconds(2))) Log.Write("Timed out saving battery history on exit.");
            }
            catch (Exception ex) { Log.Error("FlushHistory", ex); }
        }
        try { _tray.Dispose(); } catch { }
        try { _menu.Dispose(); } catch { }
        try { _panel?.Close(); } catch { }
        try { _indicator?.Close(); } catch { }
        try { _desktopWidget?.Close(); } catch { }
        try { _widget?.Close(); } catch { }
        foreach (var icon in _trayIcons.Values) icon.Dispose();
        _trayIcons.Clear();
    }
}
