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

    private readonly Dictionary<UIElement, Visibility> _unfilteredSettings = new();
    private sealed record SettingsCategoryChoice(string Key, string Label);

    private void InitializeSettingsCategories()
    {
        var categories = new List<SettingsCategoryChoice> { new("", L.T("All settings", "All settings")) };
        if (SettingsScroller.Content is System.Windows.Controls.Panel body)
            categories.AddRange(body.Children.OfType<System.Windows.Controls.TextBlock>()
                .Where(header => header.Tag is string).Select(header => new SettingsCategoryChoice((string)header.Tag, header.Text)));
        SettingsCategoryPicker.ItemsSource = categories;
        SettingsCategoryPicker.SelectedIndex = 0;
        SettingsCategoryPicker.SelectionChanged += (_, _) => FilterSettings();
        ResetSettingsCategoryButton.Click += async (_, _) => await WithLocalDialog(() =>
        {
            if (SettingsCategoryPicker.SelectedItem is not SettingsCategoryChoice selected || !SettingsCategories.CanReset(selected.Key))
                return Task.CompletedTask;
            if (MessageBox.Show(this, L.T("Restore defaults for the selected category?", "Restore defaults for the selected category?"),
                selected.Label, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return Task.CompletedTask;
            SettingsCategories.Reset(_settings, selected.Key);
            _settings.Save();
            ReleaseSettingsPage();
            EnsureSettingsPage();
            LoadSettings();
            SettingsCategoryPicker.SelectedValue = selected.Key;
            if (selected.Key == "appearance")
            {
                ApplyPanelDensity();
                Theme.Apply(Theme.Parse(_settings.Appearance), _settings.GlassOpacity, _settings.GlassBlur, _settings.ColorMode);
            }
            SettingsChanged?.Invoke();
            Render();
            return Task.CompletedTask;
        });
    }

    private bool _filteringSettings, _filterSettingsAgain;

    /// <summary>
    /// Category/search filtering. Setting a Visibility can run handlers that ask for another filtering while this one is
    /// still enumerating (which threw and left the page half hidden): a nested request is queued and run after this one,
    /// the saved list is enumerated from a copy, and any exception restores the whole page instead of leaving it filtered.
    /// </summary>
    private void FilterSettings()
    {
        if (_filteringSettings)
        {
            _filterSettingsAgain = true;
            return;
        }
        _filteringSettings = true;
        try
        {
            for (int pass = 0; pass < 3; pass++)
            {
                _filterSettingsAgain = false;
                FilterSettingsOnce();
                if (!_filterSettingsAgain) break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("FilterSettings", ex);
            RestoreUnfilteredSettings();
        }
        finally { _filteringSettings = false; }
    }

    /// <summary>Gives back what the filter collapsed. An element someone else made visible meanwhile is left as it is.</summary>
    private void RestoreUnfilteredSettings()
    {
        var saved = _unfilteredSettings.ToArray();
        _unfilteredSettings.Clear();
        foreach (var (element, visibility) in saved)
            if (element.Visibility == Visibility.Collapsed) element.Visibility = visibility;
    }

    private void FilterSettingsOnce()
    {
        if (SettingsScroller.Content is not System.Windows.Controls.Panel body) return;
        RestoreUnfilteredSettings();
        string query = SettingsSearch.Text.Trim();
        string category = SettingsCategoryPicker.SelectedValue as string ?? "";
        SettingsSearchEmpty.Visibility = Visibility.Collapsed;
        ResetSettingsCategoryButton.Visibility = SettingsCategories.CanReset(category) ? Visibility.Visible : Visibility.Collapsed;
        if (query.Length == 0 && category.Length == 0) return;
        var compare = System.Globalization.CultureInfo.GetCultureInfo(L.Code).CompareInfo;
        bool Matches(string text) => compare.IndexOf(text, query,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        bool ContainsText(object? node) => node switch
        {
            null => false,
            string text => Matches(text),
            System.Windows.Controls.TextBlock text => Matches(text.Text),
            DependencyObject element => System.Windows.LogicalTreeHelper.GetChildren(element).Cast<object>().Any(ContainsText),
            _ => false,
        };
        var sections = new List<List<UIElement>>();
        foreach (UIElement item in body.Children)
        {
            if (sections.Count == 0 || item is System.Windows.Controls.TextBlock { Tag: string })
                sections.Add([]);
            sections[^1].Add(item);
        }
        bool found = false;
        foreach (var section in sections)
        {
            bool matches = (category.Length == 0 || section[0] is FrameworkElement header && Equals(header.Tag, category)) &&
                (query.Length == 0 || section.Any(ContainsText));
            found |= matches;
            if (matches) continue;
            foreach (var element in section)
            {
                _unfilteredSettings[element] = element.Visibility;
                element.Visibility = Visibility.Collapsed;
            }
        }
        if (!found) SettingsSearchEmpty.Visibility = Visibility.Visible;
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
        Resources["Panel.CardGap"] = new Thickness(0, 0, 0, _settings.CompactPanel ? 4 : 6);
        Resources["Panel.CardPadding"] = new Thickness(12, _settings.CompactPanel ? 7 : 12, 12, _settings.CompactPanel ? 7 : 12);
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
            Motion.Run(_scrim, OpacityProperty, null, 1, 150, Motion.Out);
            return;
        }
        var scrim = _scrim;
        if (scrim is null) return;
        _scrim = null;
        Motion.Run(scrim, OpacityProperty, null, 0, 130, Motion.In, () => Body.Children.Remove(scrim));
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

    private void DeviceRowClick(object sender, MouseButtonEventArgs e)
    {
        if (_showcase || _taskbarOptionsOpen || sender is not FrameworkElement element) return;
        string? key = element.DataContext switch { RowItem row => row.Key, OtherItem other => other.Key, _ => null };
        if (key is null || _last?.Devices.FirstOrDefault(d => d.Key == key) is not { } device || ReadHistory is not { } read) return;
        string name = _settings.PreferencesFor(key)?.Name ?? device.DisplayName;
        _taskbarOptionsOpen = true;
        try
        {
            new DeviceHistoryWindow(this, name, device, _settings, () => read(device.Key)).ShowDialog();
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
            EnsureSettingsPage();
            LoadSettings();
        }
        else if (_settingsPage is not null) SettingsSearch.Clear();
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
            AnimationsSwitch.IsChecked = _settings.AnimationsEnabled;
            CompactSwitch.IsChecked = _settings.CompactPanel;
            PanelTextSizeSlider.Value = _settings.PanelFontSize;
            PanelTextSizeLabel.Text = $"{L.T("Panel text size", "Panel text size")} · {_settings.PanelFontSize}";
            ListenOnlySwitch.IsChecked = _settings.ListenOnly;
            ThresholdSlider.Value = _settings.LowBatteryThreshold;
            ThresholdValue.Text = $"{_settings.LowBatteryThreshold}%";
            AutostartSwitch.IsChecked = Autostart.IsEnabled();
            LanguageAuto.IsChecked = _settings.Language is not ("pt" or "en" or "fr" or "ru" or "tr" or "zh-TW");
            LanguagePt.IsChecked = _settings.Language == "pt";
            LanguageEn.IsChecked = _settings.Language == "en";
            LanguageFr.IsChecked = _settings.Language == "fr";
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
            ChargingFirstSwitch.IsChecked = _settings.ChargingDevicesFirst;
            DisconnectedMinutesSlider.Value = _settings.DisconnectedVisibleMinutes;
            DisconnectedMinutesLabel.Text = $"{L.T("Keep disconnected devices (minutes, 0 off)", "Keep disconnected devices (minutes, 0 off)")} · {_settings.DisconnectedVisibleMinutes}";
            HistorySwitch.IsChecked = _settings.HistoryEnabled;
            AutoUpdatesSwitch.IsChecked = _settings.AutoUpdateChecks;
            PollingModeChoice.SelectedValue = _settings.PollingMode;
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
        ListenOnlySwitch.Click += (_, _) => Changed(() => _settings.ListenOnly = ListenOnlySwitch.IsChecked == true); // vale na proxima leitura
        BlurSwitch.Click += (_, _) => Changed(() =>
        {
            _settings.GlassBlur = BlurSwitch.IsChecked == true;
            if (_settings.GlassBlur) _settings.GlassOpacity = Math.Min(_settings.GlassOpacity, 30); // pelicula alta esconde o borrado
            Theme.Apply(Theme.Parse(_settings.Appearance), _settings.GlassOpacity, _settings.GlassBlur, _settings.ColorMode);
        });
        ColorsButton.Click += (_, _) => TrayController.OpenExternal("ms-settings:colors");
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
        AnimationsSwitch.Click += (_, _) => Changed(() => _settings.AnimationsEnabled = AnimationsSwitch.IsChecked == true);
        CompactSwitch.Click += (_, _) => Changed(() => { _settings.CompactPanel = CompactSwitch.IsChecked == true; ApplyPanelDensity(); });
        PanelTextSizeSlider.ValueChanged += (_, e) => Changed(() => { _settings.PanelFontSize = (int)e.NewValue; ApplyPanelDensity(); });

        void SetColorMode(string mode) => Changed(() =>
        {
            _settings.ColorMode = mode;
            Theme.Apply(Theme.Parse(_settings.Appearance), _settings.GlassOpacity, _settings.GlassBlur, mode);
        });
        LanguageAuto.Checked += (_, _) => Changed(() => _settings.Language = "auto");
        LanguagePt.Checked += (_, _) => Changed(() => _settings.Language = "pt");
        LanguageEn.Checked += (_, _) => Changed(() => _settings.Language = "en");
        LanguageFr.Checked += (_, _) => Changed(() => _settings.Language = "fr");
        LanguageRu.Checked += (_, _) => Changed(() => _settings.Language = "ru");
        LanguageZhTw.Checked += (_, _) => Changed(() => _settings.Language = "zh-TW");
        LanguageTr.Checked += (_, _) => Changed(() => _settings.Language = "tr");
        RestartButton.Click += (_, _) => RestartRequested?.Invoke();

        void SetAppearance(Appearance a) => Changed(() =>
        {
            _settings.Appearance = Theme.ToSetting(a);
            Theme.Apply(a, _settings.GlassOpacity, _settings.GlassBlur, _settings.ColorMode);
        });
        // ponytail: salva a cada passo do arrasto; settings.json e' pequeno.
        OpacitySlider.ValueChanged += (_, e) => Changed(() =>
        {
            _settings.GlassOpacity = (int)Math.Round(e.NewValue);
            Theme.Apply(Theme.Parse(_settings.Appearance), _settings.GlassOpacity, _settings.GlassBlur, _settings.ColorMode);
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

    private void OnChargeShimmerLoaded(object sender, RoutedEventArgs e) => UpdateChargeShimmer(sender);

    private void OnChargeShimmerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateChargeShimmer(sender);

    private static void UpdateChargeShimmer(object sender)
    {
        if (sender is not System.Windows.Shapes.Rectangle { Fill: LinearGradientBrush fill } rectangle) return;

        if (!rectangle.IsVisible || !Motion.Enabled)
        {
            if (fill.RelativeTransform is TranslateTransform { IsFrozen: false } oldOffset)
                oldOffset.BeginAnimation(TranslateTransform.XProperty, null);
            return;
        }

        if (fill.RelativeTransform is TranslateTransform { HasAnimatedProperties: true }) return;
        var brush = fill.Clone();
        var offset = new TranslateTransform(-0.8, 0);
        brush.RelativeTransform = offset;
        rectangle.Fill = brush;
        offset.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-0.8, 0.8, TimeSpan.FromSeconds(1.8))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            });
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

        // Cabecalho
        var low = main.Where(r => r.IsLow).ToList();
        int firstLowThreshold = low.Count == 1 ? _settings.PreferencesFor(low[0].Key)?.AlertThreshold ?? threshold : threshold;
        var charging = main.FirstOrDefault(r => r.IsCharging);
        bool failed = !_busy && _last?.FatalError is not null;
        string? subtitle = _busy ? L.T("Atualizando os aparelhos sob demanda", "Refreshing devices on demand")
            : failed && devices.Count > 0 ? L.T("Falha ao atualizar; mostrando a ultima leitura", "Refresh failed; showing the last reading")
            : low.Count == 1 ? L.T($"{low[0].Name} abaixo de {firstLowThreshold}%", $"{low[0].Name} below {firstLowThreshold}%")
            : low.Count > 1 ? $"{low.Count} · {L.T("Bateria baixa", "Low battery")}"
            : charging is not null ? $"{charging.Name} · {charging.ChargeText}"
            : null;
        SubtitleText.Text = subtitle ?? "";
        SubtitleText.Visibility = subtitle is null ? Visibility.Collapsed : Visibility.Visible;
        SubtitleText.Foreground = (Brush)FindResource(!_busy && (failed || low.Count > 0) ? "Level.Alert" : "Text.Tertiary");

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
        LiveLegend.Visibility = main.Any(r => r.IsLive) ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>Linha da lista principal com as cores ja resolvidas para o tema atual.</summary>
public sealed class RowItem
{
    public string Key { get; }
    /// <param name="highlight">Contorno pulsando das boas-vindas; nulo = o normal do tema.</param>
    public RowItem(DeviceRowView v, bool busy, Brush? highlight = null, int? previousPercent = null)
    {
        CardStroke = highlight ?? R("Card.Stroke");
        bool reading = busy && !v.IsLive; // "lendo" so nas linhas sob demanda
        bool stale = v.IsStale && !reading;

        Key = v.Key;
        Name = v.Name;
        Origin = Known.OriginLabel(v.Origin);
        Icon = Icons.For(v.CustomIcon ?? v.Kind);
        Tooltip = v.Tooltip;

        ShowLive = v.IsLive;
        IsReading = reading;
        IsStale = stale;
        ChargeText = v.ChargeText;
        ShowCharge = v.ChargeText is not null && !reading;
        Age = v.Age;
        ShowAge = v.Age is not null && !reading;
        AgeBrush = R(stale ? "Text.Secondary" : "Text.Tertiary");
        Note = v.Note;
        ShowNote = v.Note is not null && !reading;
        NoteBrush = R(v.IsLow ? "Level.Alert" : "Text.Tertiary");

        IsPercent = v.ValueKind == ValueKind.Percent;
        IsBand = v.ValueKind == ValueKind.Band;
        IsCable = v.ValueKind == ValueKind.Cable;
        Percent = v.Percent;
        BandLabel = v.BandLabel;
        var fillPercent = v.Percent;
        if (IsPercent && previousPercent is int previous && previous != v.Percent)
        {
            fillPercent = Math.Max(previous, v.Percent);
            FillMotion = new Motion.BatteryFillTransition((double)previous / fillPercent, (double)v.Percent / fillPercent);
        }
        FillWidth = new GridLength(fillPercent, GridUnitType.Star);
        RestWidth = new GridLength(100 - fillPercent, GridUnitType.Star);

        BarBrush = v.IsBelowThreshold ? R("Ember.Alert") : stale ? R("Level.Stale") : DeviceAccent(v.CustomAccent) ?? R("Ember");
        BarOpacity = reading ? 0.45 : 1;
        bool lit = !v.IsLow && !stale && !reading;
        GlowOpacity = lit ? (ShowCharge ? 0.8 : 0.5) : 0;
        ShowShimmer = v.IsCharging && ShowCharge;
        ValueBrush = R(v.IsLow ? "Level.Alert" : "Text.Primary");
        ValueOpacity = stale || reading ? 0.5 : 1;

        Brush filled = R(reading ? "Level.Stale" : v.IsLow ? "Level.Alert" : "Accent.Text");
        Brush track = R("Level.Track");
        Seg0 = v.BandCount > 0 ? filled : track;
        Seg1 = v.BandCount > 1 ? filled : track;
        Seg2 = v.BandCount > 2 ? filled : track;
    }

    internal static Brush? DeviceAccent(string? accent)
    {
        if (accent is not { Length: 7 } || accent[0] != '#' || !accent[1..].All(Uri.IsHexDigit)) return null;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent));
        brush.Freeze();
        return brush;
    }

    public string Name { get; }
    public string Origin { get; }
    public Geometry Icon { get; }
    public string Tooltip { get; }
    public bool ShowLive { get; }
    public bool IsReading { get; }
    public bool IsStale { get; }
    public string? ChargeText { get; }
    public bool ShowCharge { get; }
    public string? Age { get; }
    public bool ShowAge { get; }
    public Brush AgeBrush { get; }
    public Brush CardStroke { get; }
    public string? Note { get; }
    public bool ShowNote { get; }
    public Brush NoteBrush { get; }
    public bool IsPercent { get; }
    public bool IsBand { get; }
    public bool IsCable { get; }
    public int Percent { get; }
    public string BandLabel { get; }
    public GridLength FillWidth { get; }
    public GridLength RestWidth { get; }
    public Motion.BatteryFillTransition? FillMotion { get; }
    public Brush BarBrush { get; }
    public double GlowOpacity { get; }
    public bool ShowShimmer { get; }
    public double BarOpacity { get; }
    public Brush ValueBrush { get; }
    public double ValueOpacity { get; }
    public Brush Seg0 { get; }
    public Brush Seg1 { get; }
    public Brush Seg2 { get; }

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
    };
}
