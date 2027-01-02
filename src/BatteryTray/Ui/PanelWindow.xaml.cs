using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BatteryTray.Core;

namespace BatteryTray.Ui;

/// <summary>
/// Flyout da bandeja (design v1, secoes 01, 02 e 04). Nao tem timer: so
/// redesenha quando recebe um resultado, muda de "lendo" ou o tema muda.
/// </summary>
public partial class PanelWindow : Window
{
    internal Func<string, Task<DeviceHistory>>? ReadHistory { get; set; }
    internal Func<Task>? ClearHistory { get; set; }
    internal Func<Task<string>>? ExportHistory { get; set; }
    internal RecentDisconnects? RecentDisconnects { get; init; }
    private sealed record TrayChoice(string Key, string Name);
    private readonly Settings _settings;
    private RefreshResult? _last;
    private bool _busy;
    private bool _othersOpen;
    private Dictionary<string, int> _displayedPercents = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _hiddenByDeactivateAt = DateTime.MinValue;

    private static readonly TimeSpan AutoCloseAfter = TimeSpan.FromSeconds(15);
    private readonly System.Windows.Threading.DispatcherTimer _outsideCheck = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTime _lastInsideAt;
    private bool _wasDown;

    private bool _loadingSettings;
    private bool _taskbarOptionsOpen;
    private bool _closing;

    // Boas-vindas: painel fixo na tela, exemplos no lugar de uma lista vazia, destaque pulsando.
    private bool _showcase;
    private RefreshResult? _examples;
    private Spot _spot;
    private Brush? _pulse;

    public event Action? RefreshRequested;

    /// <summary>Alguma configuracao mudou e ja foi salva.</summary>
    public event Action? SettingsChanged;

    /// <summary>"Rever a apresentacao" na tela Sobre.</summary>
    public event Action? OnboardingRequested;

    /// <summary>"Mandar meu aparelho" nas Configuracoes.</summary>
    public event Action? SendDeviceRequested;

    /// <summary>"Procurar atualizacao" (ou "Reiniciar e atualizar") na tela Sobre.</summary>
    public event Action? UpdateRequested;

    /// <summary>Escolheu "No widget" ou "Do Windows": mostrar um aviso de exemplo.</summary>
    public event Action? NotifySampleRequested;

    public event Action<string>? AllowRequested;
    internal Func<DeviceEntry, string?>? PendingHidConsent { get; init; }

    /// <summary>"Reabrir agora", depois de trocar o idioma.</summary>
    public event Action? RestartRequested;

    private void OnAllowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string key) AllowRequested?.Invoke(key);
    }

    /// <summary>O que as boas-vindas destacam no painel.</summary>
    public enum Spot { None, Panel, Refresh, Others }

    /// <summary>
    /// Janela com transparencia por pixel (vidro tingido). Decidido na criacao:
    /// o WPF nao deixa trocar depois de aberta, entao mudar entre vidro e
    /// Sistema/Solido recria o painel (TrayController).
    /// </summary>
    public bool IsLayered { get; }

    public PanelWindow(Settings settings)
    {
        _settings = settings;
        IsLayered = Theme.Layered;
        InitializeComponent();
        ApplyPanelDensity();

        if (IsLayered)
        {
            AllowsTransparency = true;
            Root.CornerRadius = new CornerRadius(8);
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            // Moldura de verdade (o DWM so pinta Mica em janela com moldura), escondida.
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness = new Thickness(-1),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
        }

        TitleText.Text = AppInfo.Name;
        RefreshButton.Click += (_, _) => RefreshRequested?.Invoke();
        EmptyRefresh.Click += (_, _) => RefreshRequested?.Invoke();
        SettingsButton.Click += (_, _) => ShowSettings(true);
        OthersToggle.Click += (_, _) => { _othersOpen = !_othersOpen; Render(); };

        // Fechar (recriacao ao trocar de aparencia) tambem desativa: esconder
        // uma janela que esta fechando lanca InvalidOperationException.
        Closing += (_, _) => _closing = true;
        Deactivated += (_, _) =>
        {
            if (_closing || !IsVisible || _showcase || _taskbarOptionsOpen) return;
            _hiddenByDeactivateAt = DateTime.UtcNow;
            Dismiss("lost activation");
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _dismissing = false;
                _outsideCheck.Stop();
                ShowSettings(false);
                ReleaseSettingsPage();
                return;
            }
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
            _outsideCheck.Start();
        };
        _outsideCheck.Tick += (_, _) => CheckOutside();
        ReadingPill.IsVisibleChanged += (_, _) => UpdateRefreshAnimation();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss("escape key"); };
        SizeChanged += (_, _) => { if (IsVisible) AnchorToPrimary(); };
        DpiChanged += (_, _) => { if (IsVisible) Dispatcher.BeginInvoke(() => AnchorToPrimary()); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        SourceInitialized += (_, _) =>
        {
            Native.MakeToolWindow(this);
            if (!IsLayered) Native.KeepBackdropActive(this);
            ApplyTheme();
        };
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            Theme.Changed -= OnThemeChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        };
    }

    private void OnThemeChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_closing) return;
        ApplyTheme();
        _rowsNeedTheme = true;
        if (IsVisible) Render();
    });

    /// <summary>
    /// O Deactivated so fecha o painel se ele chegou a ter o foco, e o Windows
    /// nao da o foco a um app em segundo plano: aberto no inicio, depois de uma
    /// leitura ou pelo widget, o painel ficava na tela para sempre. Enquanto
    /// visivel, olha o mouse: clique que comeca fora fecha; mouse longe por
    /// AutoCloseAfter fecha. So le cursor e botoes, nenhum aparelho.
    /// </summary>
    private void CheckOutside()
    {
        if (RecentDisconnects?.Cull(DateTime.UtcNow, _settings.DisconnectedVisibleMinutes) == true) Render();
        if (_taskbarOptionsOpen) return;
        var (x, y) = Native.CursorPos();
        var r = Native.WindowRect(this);
        bool inside = x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
        bool down = Native.AnyMouseButtonDown();
        bool pressedNow = down && !_wasDown; // arrastar um slider para fora nao conta
        _wasDown = down;

        if (inside || _showcase) { _lastInsideAt = DateTime.UtcNow; return; }
        if (pressedNow || DateTime.UtcNow - _lastInsideAt > AutoCloseAfter)
        {
            _hiddenByDeactivateAt = DateTime.UtcNow; // o mesmo clique no icone nao reabre
            Dismiss(pressedNow ? "click outside" : "auto-close, mouse away");
        }
    }

    public bool IsShowingSettings => SettingsView.Visibility == Visibility.Visible;
    internal bool OthersExpanded { get => _othersOpen; set => _othersOpen = value; }

    public void OpenSettings() => ShowSettings(true);

    private string? _hotkeyStatusMessage;

    internal void SetHotkeyStatus(string? message)
    {
        _hotkeyStatusMessage = message;
        if (_settingsPage is not null) HotkeyStatus.Text = message ?? "";
    }

    internal void RefreshMotion()
    {
        if (!IsVisible) return;
        if (!Motion.Enabled)
        {
            if (_dismissing) { Hide(); return; }
            Slide.BeginAnimation(TranslateTransform.YProperty, null);
            Body.BeginAnimation(OpacityProperty, null);
        }
        _rowsNeedTheme = true;
        Render();
    }

    private void ApplyPanelDensity()
    {
        FontSize = _settings.PanelFontSize;
        Resources["Panel.CardGap"] = new Thickness(0, 0, 0, _settings.CompactPanel ? 8 : 12);
        Resources["Panel.BatteryHeight"] = _settings.CompactPanel ? 56d : 70d;
    }

    private System.Windows.Controls.Border? _scrim;

    /// <summary>Dims the panel behind a modal dialog. The dialog is shown with ShowDialog, so the panel is already disabled; the scrim only makes that visible.</summary>
    internal void DimBehindDialog(bool on)
    {
        if (on)
        {
            if (_scrim is null)
            {
                _scrim = new System.Windows.Controls.Border { Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), Opacity = 0, CornerRadius = Root.CornerRadius };
                System.Windows.Controls.Panel.SetZIndex(_scrim, 1000);
                Body.Children.Add(_scrim);
            }
            Motion.Run(_scrim, OpacityProperty, null, 1, 90, Motion.Out);
            return;
        }
        var scrim = _scrim;
        if (scrim is null) return;
        _scrim = null;
        Motion.Run(scrim, OpacityProperty, null, 0, 130, Motion.Out, () => Body.Children.Remove(scrim));
    }

    private void OpenTaskbarOptions()
    {
        _taskbarOptionsOpen = true;
        try
        {
            var dialog = new TaskbarOptionsWindow(this, _settings.TaskbarIndicator, _last?.Devices ?? []);
            if (dialog.ShowDialog() != true || dialog.Result is null) return;
            _settings.TaskbarIndicator = dialog.Result;
            _settings.Save();
            SettingsChanged?.Invoke();
            LoadSettings();
        }
        finally
        {
            _taskbarOptionsOpen = false;
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
        }
    }

    private void OpenDeviceOptions(string? deviceKey = null)
    {
        _taskbarOptionsOpen = true;
        try
        {
            var dialog = new DeviceOptionsWindow(this, _settings, _last?.Devices ?? [], deviceKey);
            if (dialog.ShowDialog() != true) return;
            _settings.Save();
            SettingsChanged?.Invoke();
            Render();
        }
        finally
        {
            _taskbarOptionsOpen = false;
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
        }
    }

    private void DeviceRowSettingsClick(object sender, MouseButtonEventArgs e)
    {
        if (_showcase || _taskbarOptionsOpen || sender is not FrameworkElement { DataContext: RowItem row }) return;
        e.Handled = true;
        OpenDeviceOptions(row.Key);
    }

    private async void DeviceRowClick(object sender, MouseButtonEventArgs e)
    {
        if (_showcase || _taskbarOptionsOpen || sender is not FrameworkElement element) return;
        string? key = element.DataContext switch { RowItem row => row.Key, OtherItem other => other.Key, _ => null };
        if (key is null || _last?.Devices.FirstOrDefault(d => d.Key == key) is not { } device || ReadHistory is not { } read) return;
        string name = _settings.PreferencesFor(key)?.Name ?? device.DisplayName;
        _taskbarOptionsOpen = true;
        try
        {
            // Usually ready within a few ms: waiting for it lets the window open at its final size, without a "loading" flash.
            var history = read(device.Key);
            await Task.WhenAny(history, Task.Delay(250));
            if (!IsVisible || _dismissing || _closing) return;
            new DeviceHistoryWindow(this, name, device, _settings, () => history,
                _rates.TryGetValue(device.Key, out var rates) ? rates : null).ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Error("OpenDeviceHistory", ex);
        }
        finally
        {
            _taskbarOptionsOpen = false;
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
        }
    }

    private async Task ConfirmClearHistory()
    {
        if (ClearHistory is not { } clear) return;
        _taskbarOptionsOpen = true;
        try
        {
            if (MessageBox.Show(this, L.T("Delete all recorded battery data?", "Delete all recorded battery data?"),
                L.T("Clear battery history", "Clear battery history"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await clear();
        }
        catch (Exception ex)
        {
            Log.Error("ClearHistory", ex);
            MessageBox.Show(this, L.T("Could not delete battery history.", "Could not delete battery history."));
        }
        finally
        {
            _taskbarOptionsOpen = false;
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
        }
    }

    private async Task WithLocalDialog(Func<Task> action)
    {
        _taskbarOptionsOpen = true;
        try { await action(); }
        catch (Exception ex)
        {
            Log.Error("BackupOrDiagnostics", ex);
            MessageBox.Show(this, L.T("The file could not be read or saved.", "The file could not be read or saved."));
        }
        finally
        {
            _taskbarOptionsOpen = false;
            _lastInsideAt = DateTime.UtcNow;
            _wasDown = Native.AnyMouseButtonDown();
        }
    }

    private async Task SaveJson(string fileName, Func<Task<string>> data)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = fileName, Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var target = Path.GetFullPath(dialog.FileName);
        if (string.Equals(target, AppPaths.SettingsFile, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(target, Path.Combine(AppPaths.DataDir, "battery-history.json"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The export cannot overwrite Ohm's internal data file.");
        await File.WriteAllTextAsync(target, await data());
    }

    private async Task ImportSettings()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        if (new FileInfo(dialog.FileName).Length > 2 * 1024 * 1024) throw new InvalidDataException("Settings file exceeds 2 MiB.");
        var imported = Settings.ImportBackup(await File.ReadAllTextAsync(dialog.FileName));
        ReplaceSettings(imported, "Replace settings with this backup and reopen Ohm?");
    }

    private void ReplaceSettings(Settings replacement, string prompt)
    {
        if (MessageBox.Show(this, L.T(prompt, prompt), AppInfo.Name, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        replacement.ReplaceStoredPreferences(_settings);
        RestartRequested?.Invoke();
    }

    /// <summary>
    /// Modo das boas-vindas: o painel nao se esconde ao perder o foco, mostra
    /// os exemplos (se houver) no lugar da leitura e pulsa o que a tela explica.
    /// Desligar volta tudo ao normal. Nao le aparelho nenhum.
    /// </summary>
    public void SetShowcase(bool on, RefreshResult? examples = null, Spot spot = Spot.None, Brush? pulse = null)
    {
        _showcase = on;
        _examples = on ? examples : null;
        _spot = on ? spot : Spot.None;
        _pulse = on ? pulse : null;
        Root.BorderBrush = _spot == Spot.Panel ? _pulse : null;
        Root.BorderThickness = new Thickness(_spot == Spot.Panel ? 2 : 0);
        RefreshRing.BorderBrush = _pulse;
        RefreshRing.Visibility = _spot == Spot.Refresh ? Visibility.Visible : Visibility.Collapsed;
        OthersRing.BorderBrush = _pulse;
        OthersRing.Visibility = _spot == Spot.Others ? Visibility.Visible : Visibility.Collapsed;
        // O destaque que chega aparece devagar, em vez de surgir de uma vez.
        if (Motion.Enabled && _spot == Spot.Refresh)
            Motion.Run(RefreshRing, OpacityProperty, 0, 1, 450, Motion.Out);
        if (Motion.Enabled && _spot == Spot.Others)
            Motion.Run(OthersRing, OpacityProperty, 0, 1, 450, Motion.Out);
        Render();
    }

    public void ShowResult(RefreshResult result, bool completesRefresh = false)
    {
        if (completesRefresh) _busy = false;
        _last = result;
        if (IsVisible) Render();
    }

    private IReadOnlyDictionary<string, BatteryRates> _rates = new Dictionary<string, BatteryRates>();

    /// <summary>Measured rates from the battery history, for the time left on each row.</summary>
    public void SetRates(IReadOnlyDictionary<string, BatteryRates> rates)
    {
        _rates = rates;
        if (IsVisible) Render();
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        if (IsVisible) Render();
    }

    public void Toggle()
    {
        if (IsVisible && !_dismissing) { Dismiss("tray icon toggle"); return; }
        // O clique no icone tira o foco do painel antes de chegar aqui: sem
        // esta janela, o painel fecharia e reabriria no mesmo clique.
        if (DateTime.UtcNow - _hiddenByDeactivateAt < TimeSpan.FromMilliseconds(300)) return;
        ShowNearTray();
    }

    public void ShowNearTray()
    {
        if (IsVisible && !_dismissing) { Activate(); return; }
        _dismissing = false;
        Render();
        Motion.Run(Slide, TranslateTransform.YProperty, 16, 0, 420, Motion.Out);
        Motion.Run(Body, OpacityProperty, 0, 1, 260, Motion.Out);
        if (!IsVisible)
        {
            new WindowInteropHelper(this).EnsureHandle();
            ApplyTheme(prepareBlur: true);
            AnchorToPrimary(beforeShow: true);
            Show();
            AnchorToPrimary();
        }
        Activate();
    }

    private bool _dismissing;

    /// <summary>Fecha descendo e esmaecendo (150 ms, mais rapido do que abre) e so entao esconde.</summary>
    public void Dismiss(string reason = "unspecified")
    {
        if (!IsVisible || _dismissing) return;
        _dismissReason = reason;
        if (!Motion.Enabled || _closing) { LogHide(); Hide(); return; }
        _dismissing = true;
        Motion.Run(Slide, TranslateTransform.YProperty, null, 10, 150, Motion.In);
        Motion.Run(Body, OpacityProperty, null, 0, 150, Motion.In, () =>
        {
            if (!_dismissing) return; // reabriu no meio
            _dismissing = false;
            LogHide();
            Hide();
        });
    }

    private string _dismissReason = "unspecified";

    /// <summary>Diagnostics only: hiding the panel while it is still the active window makes Windows pick another window to activate.</summary>
    private void LogHide()
    {
        if (_settings.TaskbarIndicator.PlacementDiagnostics)
            Log.Write($"Taskbar panel hiding: reason={_dismissReason}, panelIsActive={IsActive}.");
    }

    private void AnchorToPrimary(bool beforeShow = false)
    {
        var work = Native.PrimaryWorkArea();
        if (_closing || work.Width <= 0 || work.Height <= 0) return;

        // Move the hidden HWND first so layout uses the target monitor's DPI.
        if (beforeShow) Native.MoveWindowTo(this, work.Left, work.Top);
        var dpi = VisualTreeHelper.GetDpi(this);
        double workHeight = work.Height / dpi.DpiScaleY;
        const int gapDip = 8;
        int gapX = (int)Math.Round(gapDip * dpi.DpiScaleX);
        int gapY = (int)Math.Round(gapDip * dpi.DpiScaleY);
        MaxWidth = Math.Max(1, (work.Width - gapX) / dpi.DpiScaleX);
        MaxHeight = Math.Max(1, (work.Height - gapY) / dpi.DpiScaleY);
        Scroller.MaxHeight = Math.Max(60, workHeight - 160);
        _settingsScrollerMaxHeight = Math.Max(60, workHeight - 140);
        if (_settingsPage is not null) SettingsScroller.MaxHeight = _settingsScrollerMaxHeight;
        AboutScroller.MaxHeight = _settingsScrollerMaxHeight;

        double width = Math.Min(Width, MaxWidth);
        if (beforeShow) Root.Measure(new Size(width, MaxHeight));
        int w = (int)Math.Round((beforeShow ? width : ActualWidth) * dpi.DpiScaleX);
        int h = (int)Math.Round((beforeShow ? Root.DesiredSize.Height : ActualHeight) * dpi.DpiScaleY);
        Native.MoveWindowTo(this, Math.Max(work.Left, work.Right - w - gapX), Math.Max(work.Top, work.Bottom - h - gapY));
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (!IsVisible || _closing) return;
        AnchorToPrimary();
    });

    private void ApplyTheme(bool prepareBlur = false)
    {
        // Vidro: a pelicula e' o fundo, por cima do que estiver atras.
        // Sistema: o Mica aparece sozinho. Solido: a tinta opaca e' o fundo.
        Root.Background = Theme.Current == Appearance.System
            ? Brushes.Transparent
            : (Brush)FindResource("Window.Tint");
        if (!IsLayered) Native.ApplyBackdrop(this, Theme.Current, Theme.IsDark);
        else if (!Theme.Blur)
        {
            _blur?.Dispose();
            _blur = null;
        }
        else if ((prepareBlur || IsVisible) && _blur is null && !_blurUnavailable)
        {
            _blur = BlurUnderlay.Attach(this);
            _blurUnavailable = _blur is null;
        }
        _blur?.Update(null, 8 * VisualTreeHelper.GetDpi(this).DpiScaleX, Theme.BlurOpacity);
    }

    private BlurUnderlay? _blur;
    private bool _blurUnavailable;

    private void ShowSettings(bool on)
    {
        if (on)
        {
            SettingsGroupKey = "";
            EnsureSettingsPage();
            LoadSettings();
            SettingsSearch.Clear();
            FilterSettings();
        }
        else SettingsGroupKey = "";
        bool wasAbout = AboutView.Visibility == Visibility.Visible;
        bool changed = (SettingsView.Visibility == Visibility.Visible) != on || wasAbout;
        MainView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SettingsView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AboutView.Visibility = Visibility.Collapsed;
        // A tela nova entra do lado da seta: para frente da direita, voltando da esquerda.
        if (changed && IsVisible) Motion.EnterView(on ? SettingsView : MainView, on ? 1 : -1);
    }

    private void ShowAbout(bool on)
    {
        if (on) EnsureAboutPage();
        SettingsView.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        AboutView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (IsVisible) Motion.EnterView(on ? AboutView : SettingsView, on ? 1 : -1);
    }

    /// <summary>O texto e o estado do botao de atualizacao, ditos pelo atualizador.</summary>
    public void SetUpdateStatus(string text, bool enabled)
    {
        UpdateText.Text = text;
        UpdateButton.IsEnabled = enabled;
    }

    private void OnCreditClick(object sender, RoutedEventArgs e) => TrayController.OpenExternal((string)((FrameworkElement)sender).Tag);

    private void LoadSettings()
    {
        _loadingSettings = true;
        try
        {
            TaskbarIndicatorSwitch.IsChecked = _settings.TaskbarIndicator.Enabled;
            AlertsSwitch.IsChecked = _settings.AlertsEnabled;
            PlaceWidget.IsChecked = _settings.NotifyPlace == "widget";
            PlaceWindows.IsChecked = _settings.NotifyPlace == "windows";
            PlaceOff.IsChecked = _settings.NotifyPlace == "off";
            SoundSwitch.IsChecked = _settings.NotifySound;
            FullScreenNoticesSwitch.IsChecked = _settings.DeferNotificationsInFullScreen;
            SilentStartupSwitch.IsChecked = _settings.SilentWindowsStartup;
            OpenAtStartupSwitch.IsChecked = _settings.OpenPanelOnWindowsStartup;
            GameModeSwitch.IsChecked = _settings.GameMode;
            GameAutoSwitch.IsChecked = _settings.AutoGameMode;
            GameCriticalSwitch.IsChecked = _settings.GameCriticalAlerts;
            PanelHotkeyBox.Text = _settings.PanelHotkey ?? "";
            RefreshHotkeyBox.Text = _settings.RefreshHotkey ?? "";
            ColorSystem.IsChecked = _settings.ColorMode == "system";
            ColorDark.IsChecked = _settings.ColorMode == "dark";
            ColorLight.IsChecked = _settings.ColorMode == "light";
            AccentName.Text = L.T("Cor própria", "Custom color"); // a color typed into settings.json has no swatch
            foreach (System.Windows.Controls.RadioButton b in AccentPalette.Children)
            {
                b.IsChecked = string.Equals((string)b.Tag, _settings.AccentColor, StringComparison.OrdinalIgnoreCase);
                if (b.IsChecked == true) AccentName.Text = System.Windows.Automation.AutomationProperties.GetName(b);
            }
            AnimationsSwitch.IsChecked = _settings.AnimationsEnabled;
            CompactSwitch.IsChecked = _settings.CompactPanel;
            PanelTextSizeSlider.Value = _settings.PanelFontSize;
            PanelTextSizeLabel.Text = $"{L.T("Panel text size", "Panel text size")} · {_settings.PanelFontSize}";
            ListenOnlySwitch.IsChecked = _settings.ListenOnly;
            ChargeReminderSwitch.IsChecked = _settings.ChargeReminderEnabled;
            ChargeReminderDetails.Visibility = _settings.ChargeReminderEnabled ? Visibility.Visible : Visibility.Collapsed;
            ChargeReminderSlider.Value = _settings.ChargeReminderLevel;
            ChargeReminderValue.Text = $"{_settings.ChargeReminderLevel}%";
            ThresholdSlider.Value = _settings.LowBatteryThreshold;
            ThresholdValue.Text = $"{_settings.LowBatteryThreshold}%";
            AutostartSwitch.IsChecked = Autostart.IsEnabled();
            LanguageAuto.IsChecked = _settings.Language is not ("pt" or "en" or "fr" or "es" or "ru" or "tr" or "zh-TW");
            LanguagePt.IsChecked = _settings.Language == "pt";
            LanguageEn.IsChecked = _settings.Language == "en";
            LanguageFr.IsChecked = _settings.Language == "fr";
            LanguageEs.IsChecked = _settings.Language == "es";
            LanguageRu.IsChecked = _settings.Language == "ru";
            LanguageZhTw.IsChecked = _settings.Language == "zh-TW";
            LanguageTr.IsChecked = _settings.Language == "tr";
            LanguageRestart.Visibility = L.Resolve(_settings.Language) != L.Code ? Visibility.Visible : Visibility.Collapsed;

            var requested = Theme.Parse(_settings.Appearance);
            AppearanceGlass.IsChecked = requested == Appearance.Glass;
            AppearanceSystem.IsChecked = requested == Appearance.System;
            AppearanceSolid.IsChecked = requested == Appearance.Solid;
            OpacityBlock.Visibility = requested == Appearance.Glass ? Visibility.Visible : Visibility.Collapsed;
            BlurBlock.Visibility = OpacityBlock.Visibility;
            AppearanceSystem.IsEnabled = Theme.TransparencyEffects || requested == Appearance.System;
            BlurSwitch.IsChecked = _settings.GlassBlur && Theme.TransparencyEffects;
            BlurSwitch.IsEnabled = Theme.TransparencyEffects;
            BlurTitle.Opacity = Theme.TransparencyEffects ? 1 : 0.5;
            BlurCaption.Text = Theme.TransparencyEffects
                ? L.T("O que fica atrás do painel aparece borrado", "What’s behind the panel shows blurred")
                : L.T("Precisa de “Efeitos de transparência” ligado no Windows", "Needs “Transparency effects” turned on in Windows");
            ColorsButton.Visibility = Theme.TransparencyEffects ? Visibility.Collapsed : Visibility.Visible;
            OpacitySlider.Value = _settings.GlassOpacity;
            OpacityValue.Text = $"{_settings.GlassOpacity}%";

            AppearanceNote.Text = requested != Theme.Current
                ? L.T("“Efeitos de transparência” estão desligados no Windows, e o Sistema depende deles: usando Sólido.", "“Transparency effects” are off in Windows, and System depends on them: using Solid.")
                : requested != Appearance.Glass
                    ? L.T("O vidro tingido funciona mesmo com “Efeitos de transparência” desligados; o Sistema precisa deles.", "Tinted glass works even with “Transparency effects” off; System needs them.")
                    : Theme.Blur
                        ? L.T("Com desfoque dá para baixar bem a película sem o texto de trás atrapalhar.", "With blur you can lower the tint a lot without the text behind getting in the way.")
                        : L.T("Sem desfoque o vidro só escurece o fundo. Se atrapalhar a leitura, suba a película.", "Without blur the glass only darkens the background. If it gets hard to read, raise the tint.");

            WidgetSwitch.IsChecked = _settings.WidgetEnabled;
            EdgeDetails.Visibility = _settings.WidgetEnabled ? Visibility.Visible : Visibility.Collapsed;
            ChargingFirstSwitch.IsChecked = _settings.ChargingDevicesFirst;
            DisconnectedMinutesSlider.Value = _settings.DisconnectedVisibleMinutes;
            DisconnectedMinutesLabel.Text = $"{L.T("Manter na lista ao desconectar", "Keep in the list after disconnecting")} · {(_settings.DisconnectedVisibleMinutes == 0 ? L.T("Desligado", "Off") : $"{_settings.DisconnectedVisibleMinutes} {L.T("min", "min")}")}";
            HistorySwitch.IsChecked = _settings.HistoryEnabled;
            HistoryRetentionLabel.Visibility = HistoryRetentionSlider.Visibility = _settings.HistoryEnabled ? Visibility.Visible : Visibility.Collapsed;
            AutoUpdatesSwitch.IsChecked = _settings.AutoUpdateChecks;
            PollingModeChoice.SelectedValue = _settings.PollingMode;
            // A hand-edited value that is not on the list shows as the closest choice below it.
            AutoReadChoice.SelectedValue = (_settings.AutoReadMinutes switch { <= 0 => 0, < 5 => 1, < 15 => 5, < 30 => 15, _ => 30 }).ToString();
            AutoReadChoice.IsEnabled = !_settings.ListenOnly;
            PollingIntervalSlider.Value = _settings.CustomPollingSeconds;
            PollingIntervalSlider.Visibility = PollingIntervalText.Visibility = _settings.PollingMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
            PollingIntervalText.Text = $"{L.T("Custom interval", "Custom interval")} · {_settings.CustomPollingSeconds} s";
            HistoryRetentionSlider.Value = _settings.HistoryRetentionDays;
            HistoryRetentionLabel.Text = $"{L.T("Retention (days)", "Retention (days)")} · {_settings.HistoryRetentionDays}";
            TrayMonochromeSwitch.IsChecked = _settings.TrayMonochrome;
            TrayAnimateSwitch.IsChecked = _settings.TrayAnimateCharging;
            TrayAnimateSwitch.IsEnabled = !_settings.TrayMonochrome;
            TrayPercentageSwitch.IsChecked = _settings.TrayShowPercentage;
            var choices = new List<TrayChoice> { new("", L.T("Lowest valid battery", "Lowest valid battery")) };
            choices.AddRange((_last?.Devices ?? []).Where(d => d.IsSupported).DistinctBy(d => d.Key)
                .Select(d => new TrayChoice(d.Key, _settings.PreferencesFor(d.Key)?.Name ?? d.DisplayName)));
            if (_settings.TrayDeviceKey is { Length: > 0 } fixedKey && !choices.Any(c => c.Key == fixedKey))
            {
                var model = (_last?.Devices ?? []).FirstOrDefault(d => string.Equals(ReadingService.ModelKey(d.Key), fixedKey, StringComparison.OrdinalIgnoreCase));
                choices.Add(new TrayChoice(fixedKey, model?.DisplayName is { } name ? $"{name} · {L.T("Model selection", "Model selection")}"
                    : L.T("Selected device is unavailable", "Selected device is unavailable")));
            }
            TrayDeviceChoice.ItemsSource = choices;
            TrayDeviceChoice.SelectedValue = _settings.TrayDeviceKey ?? "";
            TrayLowSlider.Value = _settings.TrayLowLimit;
            TrayMediumSlider.Value = _settings.TrayMediumLimit;
            TrayDurationSlider.Value = _settings.TrayAnimationSeconds;
            TrayLowLabel.Text = $"{L.T("Low battery limit", "Low battery limit")} · {_settings.TrayLowLimit}%";
            TrayMediumLabel.Text = $"{L.T("Medium battery limit", "Medium battery limit")} · {_settings.TrayMediumLimit}%";
            TrayDurationLabel.Text = $"{L.T("Charging cycle duration", "Charging cycle duration")} · {_settings.TrayAnimationSeconds:0.0} s";
            SideLeft.IsChecked = _settings.WidgetSide == "left";
            SideRight.IsChecked = _settings.WidgetSide != "left";
            ShowAlways.IsChecked = !_settings.WidgetAutoHide;
            ShowAutoHide.IsChecked = _settings.WidgetAutoHide;

            // A alca so existe no "Esconder sozinho".
            string handle = _settings.WidgetHandleColor;
            bool custom = handle.StartsWith('#');
            HandleColorBlock.IsEnabled = _settings.WidgetAutoHide;
            HandleColorBlock.Opacity = _settings.WidgetAutoHide ? 1 : 0.4;
            HandleOhm.IsChecked = handle == "joule";
            HandleWindows.IsChecked = handle == "windows";
            HandleWhite.IsChecked = handle == "white";
            HandleNeutral.IsChecked = handle == "neutral";
            HandleCustom.IsChecked = custom;
            HandlePalette.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            foreach (System.Windows.Controls.RadioButton b in HandlePalette.Children)
                b.IsChecked = Hex(b).Equals(handle, StringComparison.OrdinalIgnoreCase);
            HandleColorName.Text = handle switch
            {
                "windows" => L.T("Tema do Windows", "Windows theme"),
                "white" => L.T("Branco", "White"),
                "neutral" => L.T("Neutro", "Neutral"),
                _ when custom => L.T("Cor própria", "Custom color"),
                _ => L.T("Ohm (padrão)", "Ohm (default)"),
            };

            AboutText.Text = $"{AppInfo.Name} {AppInfo.Version}";
        }
        finally { _loadingSettings = false; }
    }

    private void WireSettings()
    {
        void Changed(Action apply)
        {
            if (_loadingSettings) return;
            apply();
            _settings.Save();
            SettingsChanged?.Invoke();
            LoadSettings();
        }

        TaskbarIndicatorSwitch.Click += (_, _) =>
            Changed(() => _settings.TaskbarIndicator.Enabled = TaskbarIndicatorSwitch.IsChecked == true);
        NoticeSwitch("Mute all notifications", _settings.NotificationsMuted, value => _settings.NotificationsMuted = value);
        NoticeSwitch("Device connected notifications", _settings.NotifyConnected, value => _settings.NotifyConnected = value);
        NoticeSwitch("Device disconnected notifications", _settings.NotifyDisconnected, value => _settings.NotifyDisconnected = value);
        NoticeSwitch("Charging started notifications", _settings.NotifyCharging, value => _settings.NotifyCharging = value);
        NoticeSwitch("Charging stopped notifications", _settings.NotifyChargeStopped, value => _settings.NotifyChargeStopped = value);
        NoticeSwitch("Charging completed notifications", _settings.NotifyChargeComplete, value => _settings.NotifyChargeComplete = value);
        NoticeSwitch("Critical battery notifications", _settings.NotifyCritical, value => _settings.NotifyCritical = value);
        QuietTime("Quiet hours start (HH:mm)", () => _settings.QuietStartMinute, value => _settings.QuietStartMinute = value);
        QuietTime("Quiet hours end (HH:mm)", () => _settings.QuietEndMinute, value => _settings.QuietEndMinute = value);
        NoticeSwitch("Show desktop widget", _settings.DesktopWidgetEnabled, value => _settings.DesktopWidgetEnabled = value, DesktopWidgetDetails);
        NoticeSwitch("Vertical layout", _settings.DesktopWidgetVertical, value => _settings.DesktopWidgetVertical = value, DesktopWidgetDetails);
        NoticeSwitch("Lock widget position", _settings.DesktopWidgetLocked, value => _settings.DesktopWidgetLocked = value, DesktopWidgetDetails);
        NoticeSwitch("Keep widget on top", _settings.DesktopWidgetTopmost, value => _settings.DesktopWidgetTopmost = value, DesktopWidgetDetails);
        NoticeSwitch("Click through widget", _settings.DesktopWidgetClickThrough, value => _settings.DesktopWidgetClickThrough = value, DesktopWidgetDetails);
        NoticeSwitch("Hide in fullscreen", _settings.DesktopWidgetHideFullscreen, value => _settings.DesktopWidgetHideFullscreen = value, DesktopWidgetDetails);
        DesktopSlider("Widget opacity", _settings.DesktopWidgetOpacity, 25, 100, value => _settings.DesktopWidgetOpacity = value);
        DesktopSlider("Widget scale", _settings.DesktopWidgetScale, 75, 150, value => _settings.DesktopWidgetScale = value);

        void NoticeSwitch(string label, bool initial, Action<bool> apply, System.Windows.Controls.Panel? host = null)
        {
            string caption = L.T(label, label);
            var toggle = new System.Windows.Controls.Primitives.ToggleButton
            {
                IsChecked = initial, Style = (Style)FindResource("Switch"), Focusable = true, Margin = new Thickness(10, 0, 0, 0),
            };
            System.Windows.Automation.AutomationProperties.SetName(toggle, caption);
            toggle.Click += (_, _) => Changed(() => apply(toggle.IsChecked == true));
            (host ?? NotificationDetails).Children.Add(DetailRow(caption, toggle));
        }

        static System.Windows.Controls.Border DetailRow(string caption, FrameworkElement control)
        {
            var layout = new System.Windows.Controls.DockPanel();
            System.Windows.Controls.DockPanel.SetDock(control, System.Windows.Controls.Dock.Right);
            layout.Children.Add(control);
            layout.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = caption, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            });
            var row = new System.Windows.Controls.Border
            {
                Child = layout, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 0, 6),
            };
            row.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Divider");
            return row;
        }

        void DesktopSlider(string label, int initial, int min, int max, Action<int> apply)
        {
            var text = new System.Windows.Controls.TextBlock { Text = $"{L.T(label, label)} · {initial}%" };
            var slider = new System.Windows.Controls.Slider { Minimum = min, Maximum = max, Value = initial, TickFrequency = 1, LargeChange = 5,
                IsSnapToTickEnabled = true, Style = (Style)FindResource("AccentSlider") };
            slider.ValueChanged += (_, e) =>
            {
                text.Text = $"{L.T(label, label)} · {(int)e.NewValue}%";
                Changed(() => apply((int)e.NewValue));
            };
            DesktopWidgetDetails.Children.Add(text);
            DesktopWidgetDetails.Children.Add(slider);
        }

        void QuietTime(string label, Func<int?> current, Action<int?> apply)
        {
            string caption = L.T(label, label);
            var box = new System.Windows.Controls.TextBox { Width = 76, MaxLength = 5, TextAlignment = TextAlignment.Center,
                Style = (Style)FindResource("SettingsField"), Margin = new Thickness(8, 0, 0, 0),
                Text = FormatTime(current()) };
            System.Windows.Automation.AutomationProperties.SetName(box, caption);
            NotificationDetails.Children.Add(DetailRow(caption, box));
            box.LostKeyboardFocus += (_, _) => SaveTime();
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                SaveTime();
                e.Handled = true;
            };

            void SaveTime()
            {
                int? value = null;
                if (!string.IsNullOrWhiteSpace(box.Text))
                {
                    if (!TimeOnly.TryParseExact(box.Text.Trim(), "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var time))
                    {
                        box.ToolTip = L.T("Enter time as HH:mm", "Enter time as HH:mm");
                        return;
                    }
                    value = time.Hour * 60 + time.Minute;
                }
                box.Text = FormatTime(value);
                box.ClearValue(ToolTipProperty);
                if (value != current()) Changed(() => apply(value));
            }
        }

        static string FormatTime(int? value) => value is int minute ? $"{minute / 60:00}:{minute % 60:00}" : "";

        AlertsSwitch.Click += (_, _) => Changed(() => _settings.AlertsEnabled = AlertsSwitch.IsChecked == true);
        void SetPlace(string place)
        {
            if (_loadingSettings) return;
            Changed(() => _settings.NotifyPlace = place);
            if (place != "off") NotifySampleRequested?.Invoke();
        }
        PlaceWidget.Checked += (_, _) => SetPlace("widget");
        PlaceWindows.Checked += (_, _) => SetPlace("windows");
        PlaceOff.Checked += (_, _) => SetPlace("off");
        SoundSwitch.Click += (_, _) => Changed(() => _settings.NotifySound = SoundSwitch.IsChecked == true);
        FullScreenNoticesSwitch.Click += (_, _) =>
            Changed(() => _settings.DeferNotificationsInFullScreen = FullScreenNoticesSwitch.IsChecked == true);
        ListenOnlySwitch.Click += (_, _) => Changed(() => AutoReadChoice.IsEnabled = !(_settings.ListenOnly = ListenOnlySwitch.IsChecked == true)); // vale na proxima leitura
        BlurSwitch.Click += (_, _) => Changed(() =>
        {
            _settings.GlassBlur = BlurSwitch.IsChecked == true;
            if (_settings.GlassBlur) _settings.GlassOpacity = Math.Min(_settings.GlassOpacity, 30); // pelicula alta esconde o borrado
            Theme.Apply(_settings);
        });
        ColorsButton.Click += (_, _) => TrayController.OpenExternal("ms-settings:colors");
        ChargeReminderSwitch.Click += (_, _) => Changed(() => _settings.ChargeReminderEnabled = ChargeReminderSwitch.IsChecked == true);
        ChargeReminderSlider.ValueChanged += (_, e) => Changed(() => _settings.ChargeReminderLevel = (int)Math.Round(e.NewValue));
        ThresholdSlider.ValueChanged += (_, e) => Changed(() => _settings.LowBatteryThreshold = (int)Math.Round(e.NewValue));
        AutostartSwitch.Click += (_, _) => Changed(() => Autostart.Set(AutostartSwitch.IsChecked == true));
        SilentStartupSwitch.Click += (_, _) => Changed(() => _settings.SilentWindowsStartup = SilentStartupSwitch.IsChecked == true);
        OpenAtStartupSwitch.Click += (_, _) => Changed(() => _settings.OpenPanelOnWindowsStartup = OpenAtStartupSwitch.IsChecked == true);
        GameModeSwitch.Click += (_, _) => Changed(() => _settings.GameMode = GameModeSwitch.IsChecked == true);
        GameAutoSwitch.Click += (_, _) => Changed(() => _settings.AutoGameMode = GameAutoSwitch.IsChecked == true);
        GameCriticalSwitch.Click += (_, _) => Changed(() => _settings.GameCriticalAlerts = GameCriticalSwitch.IsChecked == true);
        SaveHotkeysButton.Click += (_, _) =>
        {
            string panel = PanelHotkeyBox.Text.Trim(), refresh = RefreshHotkeyBox.Text.Trim();
            if ((panel.Length > 0 && !Hotkey.TryParse(panel, out _)) || (refresh.Length > 0 && !Hotkey.TryParse(refresh, out _)))
            {
                SetHotkeyStatus(L.T("Enter a shortcut like Ctrl+Alt+B.", "Enter a shortcut like Ctrl+Alt+B."));
                return;
            }
            Changed(() => { _settings.PanelHotkey = panel; _settings.RefreshHotkey = refresh; });
        };
        ColorSystem.Checked += (_, _) => SetColorMode("system");
        ColorDark.Checked += (_, _) => SetColorMode("dark");
        ColorLight.Checked += (_, _) => SetColorMode("light");
        foreach (System.Windows.Controls.RadioButton b in AccentPalette.Children)
            b.Checked += (_, _) => Changed(() =>
            {
                _settings.AccentColor = (string)b.Tag;
                Theme.Apply(_settings);
            });
        AnimationsSwitch.Click += (_, _) => Changed(() => _settings.AnimationsEnabled = AnimationsSwitch.IsChecked == true);
        CompactSwitch.Click += (_, _) => Changed(() => { _settings.CompactPanel = CompactSwitch.IsChecked == true; ApplyPanelDensity(); });
        PanelTextSizeSlider.ValueChanged += (_, e) => Changed(() => { _settings.PanelFontSize = (int)e.NewValue; ApplyPanelDensity(); });

        void SetColorMode(string mode) => Changed(() =>
        {
            _settings.ColorMode = mode;
            Theme.Apply(_settings);
        });
        LanguageAuto.Checked += (_, _) => Changed(() => _settings.Language = "auto");
        LanguagePt.Checked += (_, _) => Changed(() => _settings.Language = "pt");
        LanguageEn.Checked += (_, _) => Changed(() => _settings.Language = "en");
        LanguageFr.Checked += (_, _) => Changed(() => _settings.Language = "fr");
        LanguageEs.Checked += (_, _) => Changed(() => _settings.Language = "es");
        LanguageRu.Checked += (_, _) => Changed(() => _settings.Language = "ru");
        LanguageZhTw.Checked += (_, _) => Changed(() => _settings.Language = "zh-TW");
        LanguageTr.Checked += (_, _) => Changed(() => _settings.Language = "tr");
        RestartButton.Click += (_, _) => RestartRequested?.Invoke();

        void SetAppearance(Appearance a) => Changed(() =>
        {
            _settings.Appearance = Theme.ToSetting(a);
            Theme.Apply(_settings);
        });
        // ponytail: salva a cada passo do arrasto; settings.json e' pequeno.
        OpacitySlider.ValueChanged += (_, e) => Changed(() =>
        {
            _settings.GlassOpacity = (int)Math.Round(e.NewValue);
            Theme.Apply(_settings);
        });
        AppearanceGlass.Checked += (_, _) => SetAppearance(Appearance.Glass);
        AppearanceSystem.Checked += (_, _) => SetAppearance(Appearance.System);
        AppearanceSolid.Checked += (_, _) => SetAppearance(Appearance.Solid);

        WidgetSwitch.Click += (_, _) => Changed(() => _settings.WidgetEnabled = WidgetSwitch.IsChecked == true);
        HistorySwitch.Click += (_, _) => Changed(() => _settings.HistoryEnabled = HistorySwitch.IsChecked == true);
        AutoUpdatesSwitch.Click += (_, _) => Changed(() => _settings.AutoUpdateChecks = AutoUpdatesSwitch.IsChecked == true);
        ChargingFirstSwitch.Click += (_, _) => Changed(() => _settings.ChargingDevicesFirst = ChargingFirstSwitch.IsChecked == true);
        DisconnectedMinutesSlider.ValueChanged += (_, e) => Changed(() =>
        {
            _settings.DisconnectedVisibleMinutes = (int)e.NewValue;
            Render();
        });
        AutoReadChoice.SelectionChanged += (_, _) =>
        {
            if (AutoReadChoice.SelectedValue is string minutes) Changed(() => _settings.AutoReadMinutes = int.Parse(minutes));
        };
        PollingModeChoice.SelectionChanged += (_, _) =>
        {
            if (PollingModeChoice.SelectedValue is string mode) Changed(() => _settings.PollingMode = mode);
        };
        PollingIntervalSlider.ValueChanged += (_, e) => Changed(() => _settings.CustomPollingSeconds = (int)e.NewValue);
        HistoryRetentionSlider.ValueChanged += (_, e) => Changed(() => _settings.HistoryRetentionDays = (int)e.NewValue);
        TrayMonochromeSwitch.Click += (_, _) => Changed(() => _settings.TrayMonochrome = TrayMonochromeSwitch.IsChecked == true);
        TrayAnimateSwitch.Click += (_, _) => Changed(() => _settings.TrayAnimateCharging = TrayAnimateSwitch.IsChecked == true);
        TrayPercentageSwitch.Click += (_, _) => Changed(() => _settings.TrayShowPercentage = TrayPercentageSwitch.IsChecked == true);
        TrayDeviceChoice.SelectionChanged += (_, _) => Changed(() => _settings.TrayDeviceKey = TrayDeviceChoice.SelectedValue as string);
        TrayLowSlider.ValueChanged += (_, e) => Changed(() => _settings.TrayLowLimit = Math.Min((int)e.NewValue, _settings.TrayMediumLimit - 1));
        TrayMediumSlider.ValueChanged += (_, e) => Changed(() => _settings.TrayMediumLimit = Math.Max((int)e.NewValue, _settings.TrayLowLimit + 1));
        TrayDurationSlider.ValueChanged += (_, e) => Changed(() => _settings.TrayAnimationSeconds = e.NewValue);
        ResetTrayButton.Click += (_, _) => Changed(() =>
        {
            _settings.TrayMonochrome = _settings.TrayShowPercentage = false;
            _settings.TrayAnimateCharging = true;
            _settings.TrayDeviceKey = null;
            _settings.TrayLowLimit = 20;
            _settings.TrayMediumLimit = 50;
            _settings.TrayAnimationSeconds = 3.6;
        });
        SideLeft.Checked += (_, _) => Changed(() => _settings.WidgetSide = "left");
        SideRight.Checked += (_, _) => Changed(() => _settings.WidgetSide = "right");
        ShowAlways.Checked += (_, _) => Changed(() => _settings.WidgetAutoHide = false);
        ShowAutoHide.Checked += (_, _) => Changed(() => _settings.WidgetAutoHide = true);
        HandleOhm.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = "joule");
        HandleWindows.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = "windows");
        HandleWhite.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = "white");
        HandleNeutral.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = "neutral");
        HandleCustom.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = "#2DD4BF");
        foreach (System.Windows.Controls.RadioButton b in HandlePalette.Children)
            b.Checked += (_, _) => Changed(() => _settings.WidgetHandleColor = Hex(b));

        DataFolderButton.Click += (_, _) => TrayController.OpenDataFolder();
        SendDeviceButton.Click += (_, _) => SendDeviceRequested?.Invoke();
        SendDeviceButton.Visibility = AppInfo.HasRepository ? Visibility.Visible : Visibility.Collapsed;

        AboutButton.Click += (_, _) => ShowAbout(true);
    }

    private bool _aboutWired;

    private void EnsureAboutPage()
    {
        if (_aboutWired) return;
        _aboutWired = true;
        OnboardingButton.Click += (_, _) => OnboardingRequested?.Invoke();
        AboutBackButton.Click += (_, _) => ShowAbout(false);
        AboutVersion.Text = $"{AppInfo.Name} {AppInfo.Version}";
        SourceRow.Content = new Credit(L.T("Ver o código no GitHub", "View the code on GitHub"), "", "", "https://" + AppInfo.Repository);
        SourceRow.Visibility = AppInfo.HasRepository ? Visibility.Visible : Visibility.Collapsed;
        ComponentsList.ItemsSource = Credit.Components;
        TablesList.ItemsSource = Credit.Tables;
        ProtocolsList.ItemsSource = Credit.Protocols;
        UpdateButton.Click += (_, _) => UpdateRequested?.Invoke();
        LicensesButton.Click += (_, _) => TrayController.OpenExternal(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"));
    }

    private static string Hex(System.Windows.Controls.RadioButton b) => "#" + ((SolidColorBrush)b.Background).Color.ToString()[3..]; // #AARRGGBB -> #RRGGBB

    private void UpdateRefreshAnimation()
    {
        bool animate = ReadingPill.IsVisible && Motion.Enabled;
        if (animate == Spin.HasAnimatedProperties) return;

        Spin.BeginAnimation(RotateTransform.AngleProperty, animate
            ? new DoubleAnimation(130, 490, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    private IReadOnlyList<DeviceRowView> _renderedRows = Array.Empty<DeviceRowView>();
    private IReadOnlyList<ConsentRowView> _renderedConsent = Array.Empty<ConsentRowView>();
    private IReadOnlyList<OtherRowView> _renderedOthers = Array.Empty<OtherRowView>();
    private (bool Busy, Spot Spot, Brush? Pulse) _rowMode;
    private bool _rowsNeedTheme;

    private void Render()
    {
        bool forceRows = _rowsNeedTheme;
        _rowsNeedTheme = false;
        var shown = _examples ?? _last;
        var devices = shown?.Devices ?? Array.Empty<DeviceEntry>();
        int threshold = _settings.LowBatteryThreshold;
        var main = PanelView.MainRows(devices, threshold, DateTime.UtcNow, _settings);
        for (int i = 0; i < main.Count && _examples is null; i++)
            if (_rates.TryGetValue(main[i].Key, out var rates)) main[i] = main[i] with { Remaining = PanelView.Remaining(main[i], rates) };
        if (_examples is null && RecentDisconnects is { } disconnected) main.AddRange(disconnected.Rows(_settings, DateTime.UtcNow));
        var consent = PanelView.NeedConsent(devices, d => PendingHidConsent?.Invoke(d), _settings);
        if (consent.Count != 0)
        {
            var waitingKeys = consent.Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            main.RemoveAll(row => waitingKeys.Contains(row.Key));
        }
        var others = PanelView.Others(devices, PendingHidConsent, _settings);

        var rowMode = (_busy && _examples is null, _spot, _pulse);
        if (forceRows || _rowMode != rowMode || !_renderedRows.SequenceEqual(main))
        {
            Rows.ItemsSource = main.Select(row => new RowItem(row, rowMode.Item1,
                _spot == Spot.Others && row.IsStale ? _pulse : null,
                IsVisible && Motion.Enabled && !_busy && _displayedPercents.TryGetValue(row.Key, out var previous) ? previous : null)).ToList();
            _renderedRows = main;
            _rowMode = rowMode;
            _displayedPercents.Clear();
            foreach (var row in main)
                if (row.ValueKind == ValueKind.Percent) _displayedPercents[row.Key] = row.Percent;
        }
        if (forceRows || !_renderedConsent.SequenceEqual(consent))
        {
            ConsentRows.ItemsSource = consent.Select(c => new ConsentItem(c)).ToList();
            _renderedConsent = consent;
        }
        if (forceRows || !_renderedOthers.SequenceEqual(others))
        {
            OtherRows.ItemsSource = others.Select(o => new OtherItem(o)).ToList();
            _renderedOthers = others;
        }

        // Header. Low and charging devices show it on their own battery, so only a failure is said here.
        bool failed = !_busy && _last?.FatalError is not null;
        string? subtitle = failed && devices.Count > 0 ? L.T("Falha ao atualizar; mostrando a ultima leitura", "Refresh failed; showing the last reading") : null;
        SubtitleText.Text = subtitle ?? "";
        SubtitleText.Visibility = subtitle is null ? Visibility.Collapsed : Visibility.Visible;
        SubtitleText.Foreground = (Brush)FindResource("Level.Alert");

        ReadingPill.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.Visibility = _busy ? Visibility.Collapsed : Visibility.Visible;
        UpdateRefreshAnimation();

        // Vazio: com "outros", e' "nenhum com bateria" e a lista ja abre.
        bool empty = main.Count == 0 && consent.Count == 0 && shown is not null;
        EmptyView.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
        {
            bool hasOthers = others.Count > 0;
            EmptyIcon.Data = hasOthers ? Icons.Generic : Icons.Plug;
            EmptyTitle.Text = failed ? L.T("Falha ao atualizar", "Refresh failed")
                : hasOthers ? L.T("Nenhum aparelho com bateria", "No device with battery") : L.T("Nenhum aparelho conectado", "No device connected");
            EmptyBody.Text = failed ? L.T("Clique em Atualizar para tentar de novo.", "Click Refresh to try again.")
                : hasOthers
                ? L.T("Há aparelhos plugados, mas nenhum informou bateria. Veja o motivo de cada um abaixo.", "Devices are plugged in, but none reported a battery. See each one’s reason below.")
                : L.T("Ligue o dongle ou conecte por Bluetooth. Valores guardados voltam quando o aparelho reconectar.", "Plug in the dongle or connect over Bluetooth. Saved values come back when the device reconnects.");
            EmptyRefresh.Visibility = hasOthers ? Visibility.Collapsed : Visibility.Visible;
        }

        bool othersOpen = _othersOpen || (empty && others.Count > 0);
        OthersBlock.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OthersLabel.Text = $"{(othersOpen ? L.T("Ocultar outros", "Hide others") : L.T("Mostrar outros", "Show others"))} ({others.Count})";
        ChevronTurn.Angle = othersOpen ? 180 : 0;
        OtherRows.Visibility = othersOpen ? Visibility.Visible : Visibility.Collapsed;

        // Rodape
        FooterText.Text = _busy ? L.T("Lendo… leva até 3 s", "Reading… takes up to 3 s")
            : _last?.FatalError is { Length: > 0 } err ? L.T($"Erro na leitura: {err}", $"Reading error: {err}")
            : _last is null ? L.T("Ainda sem leitura", "No reading yet")
            : L.T($"Última leitura às {_last.WhenUtc.ToLocalTime():t}", $"Last reading at {_last.WhenUtc.ToLocalTime():t}"); // :t = hora curta do Windows (12 h ou 24 h)
    }
}

/// <summary>One battery of the main list, with the colors already resolved for the current theme.</summary>
public sealed class RowItem
{
    /// <summary>One of the three segments of an Xbox level.</summary>
    public sealed record Segment(Brush Brush, double Opacity);

    public string Key { get; }
    /// <param name="highlight">Pulsing outline of the welcome tour; null = the theme's own.</param>
    public RowItem(DeviceRowView v, bool busy, Brush? highlight = null, int? previousPercent = null)
    {
        bool reading = busy && !v.IsLive; // only the devices that have to be asked
        bool stale = v.IsStale && !reading;

        Key = v.Key;
        Name = v.Name;
        Icon = Icons.For(v.CustomIcon ?? v.Kind);
        Detail = PanelView.Detail(v, reading);
        Tooltip = PanelView.TooltipText(v, DateTime.UtcNow);
        Spoken = $"{v.Name}, {PanelView.ValueText(v)}, {Detail}";

        IsPercent = v.ValueKind == ValueKind.Percent;
        IsBand = v.ValueKind == ValueKind.Band;
        IsCable = v.ValueKind == ValueKind.Cable;
        Percent = v.Percent;
        BandLabel = v.BandLabel;
        ShowBolt = v.ChargeText is not null && !IsCable && !v.IsStale && !reading;

        if (IsPercent && previousPercent is int previous && previous != v.Percent && v.Percent > 0)
            FillMotion = new Motion.BatteryFillTransition((double)previous / v.Percent, 1);
        FillWidth = new GridLength(v.Percent, GridUnitType.Star);
        RestWidth = new GridLength(Math.Max(0, 100 - v.Percent), GridUnitType.Star);
        FillMinWidth = v.Percent > 0 ? 12 : 0; // below this the round corners no longer fit

        // Orange = low and green = charging, whatever the accent color is. A low value stays orange when it is old.
        double strength = Theme.IsDark ? 0.36 : 0.28;
        (FillBrush, FillOpacity) = ShowBolt ? (R("Battery.Charge"), strength)
            : v.IsLow ? (R("Battery.Low"), strength)
            : stale ? (R("Battery.Stale"), Theme.IsDark ? 0.24 : 0.14)
            : (DeviceAccent(v.CustomAccent) ?? R("Battery.Fill"), strength);
        if (reading) FillOpacity *= 0.6;
        Outline = highlight ?? R("Battery.Outline");
        ValueOpacity = stale || reading ? 0.6 : 1;
        TextOpacity = stale ? 0.75 : 1;

        var filled = new Segment(FillBrush, FillOpacity);
        var empty = new Segment(R("Tile.Fill"), 0.6);
        Seg0 = v.BandCount > 0 ? filled : empty;
        Seg1 = v.BandCount > 1 ? filled : empty;
        Seg2 = v.BandCount > 2 ? filled : empty;
    }

    internal static Brush? DeviceAccent(string? accent)
    {
        if (accent is not { Length: 7 } || accent[0] != '#' || !accent[1..].All(Uri.IsHexDigit)) return null;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent));
        brush.Freeze();
        return brush;
    }

    public string Name { get; }
    public string Detail { get; }
    public string Spoken { get; }
    public Geometry Icon { get; }
    public string Tooltip { get; }
    public bool IsPercent { get; }
    public bool IsBand { get; }
    public bool IsCable { get; }
    public bool HasLevel => !IsCable;
    public bool ShowBolt { get; }
    public int Percent { get; }
    public string BandLabel { get; }
    public GridLength FillWidth { get; }
    public GridLength RestWidth { get; }
    public double FillMinWidth { get; }
    public Motion.BatteryFillTransition? FillMotion { get; }
    public Brush FillBrush { get; }
    public double FillOpacity { get; }
    public Brush Outline { get; }
    public double ValueOpacity { get; }
    public double TextOpacity { get; }
    public Segment Seg0 { get; }
    public Segment Seg1 { get; }
    public Segment Seg2 { get; }

    internal static Brush R(string key) => (Brush)System.Windows.Application.Current.Resources[key];
}

public sealed class ConsentItem(ConsentRowView v)
{
    public string Name { get; } = v.Name;
    public string ConsentKey { get; } = v.ConsentKey;
    public string? LastKnown { get; } = v.LastKnown;
    public bool HasLastKnown => LastKnown is not null;
    public Geometry Icon { get; } = Icons.For(v.Kind);
}

public sealed class OtherItem
{
    public OtherItem(OtherRowView v)
    {
        Key = v.Key;
        Name = v.Name;
        Reason = v.Reason;
        Icon = Icons.For(v.Kind);
    }

    public string Name { get; }
    public string Reason { get; }
    public string Key { get; }
    public Geometry Icon { get; }
}

/// <summary>Um projeto de terceiros citado na tela Sobre (o texto legal fica em THIRD-PARTY-NOTICES).</summary>
public sealed record Credit(string Name, string Use, string License, string Url)
{
    private static string Ver(Type t) =>
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(t.Assembly)?.InformationalVersion ?? "").Split('+')[0];

    public static readonly Credit[] Components =
    {
        new($".NET {Environment.Version}", L.T("Base do app, vai instalada junto", "The app’s foundation, installed with it"), "MIT", "https://github.com/dotnet/runtime"),
        new($"Velopack {Ver(typeof(Velopack.UpdateManager))}", L.T("Instalador e atualizações", "Installer and updates"), "MIT", "https://github.com/velopack/velopack"),
        new($"Geist {AppInfo.GeistVersion}", L.T("Fonte do nome Ohm", "Font for the Ohm name"), "SIL OFL 1.1", "https://github.com/vercel/geist-font"),
    };

    public static readonly Credit[] Tables =
    {
        new("razer-battery-report", L.T("Mouses Razer", "Razer mice"), "MIT", "https://github.com/xzeldon/razer-battery-report"),
        new("OpenRazer", L.T("Teclados Razer", "Razer keyboards"), "GPL-2.0+", "https://github.com/openrazer/openrazer"),
        new("OpenMouse", L.T("Attack Shark, ATK, Keychron e outras marcas", "Attack Shark, ATK, Keychron and other brands"), "AGPL-3.0", "https://github.com/OpenMouse-Project/mouse-protocol"),
    };

    public static readonly Credit[] Protocols =
    {
        new("Solaar", L.T("Receptores Logitech", "Logitech receivers"), "", "https://github.com/pwr-Solaar/Solaar"),
        new("HeadsetControl", L.T("Fones Logitech, SteelSeries, HyperX e Corsair", "Logitech, SteelSeries, HyperX and Corsair headsets"), "", "https://github.com/Sapd/HeadsetControl"),
        new("OpenLinkHub", L.T("Receptor Corsair Slipstream", "Corsair Slipstream receiver"), "", "https://github.com/jurkovic-nikola/OpenLinkHub"),
        new("rivalcfg", L.T("Mouses SteelSeries", "SteelSeries mice"), "", "https://github.com/flozz/rivalcfg"),
        new("Pulsefire Dart RE", "HyperX Pulsefire Dart", "", "https://github.com/santeri3700/hyperx_pulsefire_dart_reverse_engineering"),
        new("RazerNariBatteryLevel", L.T("Fone Razer Nari", "Razer Nari headset"), "", "https://github.com/Modzeleczek/RazerNariBatteryLevel"),
        new("sanshoku", L.T("Teclado AULA F75", "AULA F75 keyboard"), "", "https://github.com/ushineko/sanshoku"),
        new("G-Helper", L.T("Fone e mouses ASUS ROG", "ASUS ROG headset and mice"), "", "https://github.com/seerge/g-helper"),
        new("Linux hid-nintendo", "Switch Pro Controller", "", "https://github.com/torvalds/linux/blob/master/drivers/hid/hid-nintendo.c"),
        new("SDL", "Switch Pro Controller", "", "https://github.com/libsdl-org/SDL"),
        new("Wireless-Device-Battery-Monitor", L.T("Teclados no 8K Wireless Receiver", "Keyboards on the 8K Wireless Receiver"), "", "https://github.com/oissevalt/Wireless-Device-Battery-Monitor"),
    };
}
