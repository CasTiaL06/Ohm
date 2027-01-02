using System.Windows;
using System.Windows.Controls;
using BatteryTray.Core;

namespace BatteryTray.Ui;

public partial class PanelWindow
{
    private FrameworkElement? _settingsPage;
    private double _settingsScrollerMaxHeight = double.PositiveInfinity;

    private T FindSettings<T>(string name) where T : class =>
        (T)_settingsPage!.FindName(name);

    private void EnsureSettingsPage()
    {
        if (_settingsPage is not null) return;
        _settingsPage = (FrameworkElement)((DataTemplate)FindResource("SettingsPageTemplate")).LoadContent();
        SettingsView.Children.Add(_settingsPage);
        SettingsScroller.MaxHeight = _settingsScrollerMaxHeight;
        HotkeyStatus.Text = _hotkeyStatusMessage ?? "";
        TaskbarOptionsButton.Click += (_, _) => OpenTaskbarOptions();
        DeviceOptionsButton.Click += (_, _) => OpenDeviceOptions();
        ClearHistoryButton.Click += async (_, _) => await ConfirmClearHistory();
        ExportHistoryButton.Click += async (_, _) =>
        {
            if (ExportHistory is { } history) await WithLocalDialog(async () => await SaveJson("Ohm-battery-history.json", history));
        };
        DiagnosticsButton.Click += async (_, _) => await WithLocalDialog(() =>
        {
            new DiagnosticsWindow(this, _last?.Devices ?? []).ShowDialog();
            return Task.CompletedTask;
        });
        ExportSettingsButton.Click += async (_, _) => await WithLocalDialog(() =>
            SaveJson("Ohm-settings.json", () => Task.FromResult(_settings.ExportBackup())));
        ImportSettingsButton.Click += async (_, _) => await WithLocalDialog(ImportSettings);
        ResetSettingsButton.Click += async (_, _) => await WithLocalDialog(() =>
        {
            ReplaceSettings(new Settings(), "Restore defaults and reopen Ohm?");
            return Task.CompletedTask;
        });
        BackButton.Click += (_, _) => SettingsBack();
        WireSettings();
        InitializeSettingsMenu(); // after WireSettings: the filter must save the final visibility of each row
    }

    private void ReleaseSettingsPage()
    {
        if (_settingsPage is null) return;
        _unfilteredSettings.Clear();
        SettingsView.Children.Clear();
        _settingsPage = null;
    }

    private System.Windows.Controls.Button BackButton => FindSettings<System.Windows.Controls.Button>(nameof(BackButton));
    private System.Windows.Controls.TextBlock AboutText => FindSettings<System.Windows.Controls.TextBlock>(nameof(AboutText));
    private System.Windows.Controls.TextBox SettingsSearch => FindSettings<System.Windows.Controls.TextBox>(nameof(SettingsSearch));
    private System.Windows.Controls.TextBlock SettingsSearchEmpty => FindSettings<System.Windows.Controls.TextBlock>(nameof(SettingsSearchEmpty));
    private TextBlock SettingsTitle => FindSettings<TextBlock>(nameof(SettingsTitle));
    private StackPanel SettingsSearchArea => FindSettings<StackPanel>(nameof(SettingsSearchArea));
    private Border SettingsMenu => FindSettings<Border>(nameof(SettingsMenu));
    private StackPanel EdgeDetails => FindSettings<StackPanel>(nameof(EdgeDetails));
    private Button ResetSettingsCategoryButton => FindSettings<Button>(nameof(ResetSettingsCategoryButton));
    private System.Windows.Controls.ScrollViewer SettingsScroller => FindSettings<System.Windows.Controls.ScrollViewer>(nameof(SettingsScroller));
    private System.Windows.Controls.Button TaskbarOptionsButton => FindSettings<System.Windows.Controls.Button>(nameof(TaskbarOptionsButton));
    private System.Windows.Controls.Primitives.ToggleButton TaskbarIndicatorSwitch =>
        FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(TaskbarIndicatorSwitch));
    private System.Windows.Controls.Button DeviceOptionsButton => FindSettings<System.Windows.Controls.Button>(nameof(DeviceOptionsButton));
    private System.Windows.Controls.Primitives.ToggleButton ChargingFirstSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(ChargingFirstSwitch));
    private TextBlock DisconnectedMinutesLabel => FindSettings<TextBlock>(nameof(DisconnectedMinutesLabel));
    private Slider DisconnectedMinutesSlider => FindSettings<Slider>(nameof(DisconnectedMinutesSlider));
    private System.Windows.Controls.Primitives.ToggleButton HistorySwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(HistorySwitch));
    private System.Windows.Controls.TextBlock HistoryRetentionLabel => FindSettings<System.Windows.Controls.TextBlock>(nameof(HistoryRetentionLabel));
    private System.Windows.Controls.Slider HistoryRetentionSlider => FindSettings<System.Windows.Controls.Slider>(nameof(HistoryRetentionSlider));
    private System.Windows.Controls.Button ClearHistoryButton => FindSettings<System.Windows.Controls.Button>(nameof(ClearHistoryButton));
    private System.Windows.Controls.Button ExportHistoryButton => FindSettings<System.Windows.Controls.Button>(nameof(ExportHistoryButton));
    private System.Windows.Controls.Button DiagnosticsButton => FindSettings<System.Windows.Controls.Button>(nameof(DiagnosticsButton));
    private System.Windows.Controls.Button ExportSettingsButton => FindSettings<System.Windows.Controls.Button>(nameof(ExportSettingsButton));
    private System.Windows.Controls.Button ImportSettingsButton => FindSettings<System.Windows.Controls.Button>(nameof(ImportSettingsButton));
    private System.Windows.Controls.Button ResetSettingsButton => FindSettings<System.Windows.Controls.Button>(nameof(ResetSettingsButton));
    private System.Windows.Controls.Primitives.ToggleButton AutoUpdatesSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(AutoUpdatesSwitch));
    private System.Windows.Controls.StackPanel DesktopWidgetDetails => FindSettings<System.Windows.Controls.StackPanel>(nameof(DesktopWidgetDetails));
    private System.Windows.Controls.Primitives.ToggleButton ChargeReminderSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(ChargeReminderSwitch));
    private StackPanel ChargeReminderDetails => FindSettings<StackPanel>(nameof(ChargeReminderDetails));
    private TextBlock ChargeReminderValue => FindSettings<TextBlock>(nameof(ChargeReminderValue));
    private Slider ChargeReminderSlider => FindSettings<Slider>(nameof(ChargeReminderSlider));
    private ComboBox AutoReadChoice => FindSettings<ComboBox>(nameof(AutoReadChoice));
    private System.Windows.Controls.ComboBox PollingModeChoice => FindSettings<System.Windows.Controls.ComboBox>(nameof(PollingModeChoice));
    private System.Windows.Controls.TextBlock PollingIntervalText => FindSettings<System.Windows.Controls.TextBlock>(nameof(PollingIntervalText));
    private System.Windows.Controls.Slider PollingIntervalSlider => FindSettings<System.Windows.Controls.Slider>(nameof(PollingIntervalSlider));
    private System.Windows.Controls.Primitives.ToggleButton TrayMonochromeSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(TrayMonochromeSwitch));
    private System.Windows.Controls.Primitives.ToggleButton TrayAnimateSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(TrayAnimateSwitch));
    private System.Windows.Controls.Primitives.ToggleButton TrayPercentageSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(TrayPercentageSwitch));
    private System.Windows.Controls.ComboBox TrayDeviceChoice => FindSettings<System.Windows.Controls.ComboBox>(nameof(TrayDeviceChoice));
    private System.Windows.Controls.TextBlock TrayLowLabel => FindSettings<System.Windows.Controls.TextBlock>(nameof(TrayLowLabel));
    private System.Windows.Controls.Slider TrayLowSlider => FindSettings<System.Windows.Controls.Slider>(nameof(TrayLowSlider));
    private System.Windows.Controls.TextBlock TrayMediumLabel => FindSettings<System.Windows.Controls.TextBlock>(nameof(TrayMediumLabel));
    private System.Windows.Controls.Slider TrayMediumSlider => FindSettings<System.Windows.Controls.Slider>(nameof(TrayMediumSlider));
    private System.Windows.Controls.TextBlock TrayDurationLabel => FindSettings<System.Windows.Controls.TextBlock>(nameof(TrayDurationLabel));
    private System.Windows.Controls.Slider TrayDurationSlider => FindSettings<System.Windows.Controls.Slider>(nameof(TrayDurationSlider));
    private System.Windows.Controls.Button ResetTrayButton => FindSettings<System.Windows.Controls.Button>(nameof(ResetTrayButton));
    private System.Windows.Controls.StackPanel NotificationDetails => FindSettings<System.Windows.Controls.StackPanel>(nameof(NotificationDetails));
    private System.Windows.Controls.RadioButton PlaceWidget => FindSettings<System.Windows.Controls.RadioButton>(nameof(PlaceWidget));
    private System.Windows.Controls.RadioButton PlaceWindows => FindSettings<System.Windows.Controls.RadioButton>(nameof(PlaceWindows));
    private System.Windows.Controls.RadioButton PlaceOff => FindSettings<System.Windows.Controls.RadioButton>(nameof(PlaceOff));
    private System.Windows.Controls.Primitives.ToggleButton SoundSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(SoundSwitch));
    private System.Windows.Controls.Primitives.ToggleButton FullScreenNoticesSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(FullScreenNoticesSwitch));
    private System.Windows.Controls.Primitives.ToggleButton AlertsSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(AlertsSwitch));
    private System.Windows.Controls.TextBlock ThresholdValue => FindSettings<System.Windows.Controls.TextBlock>(nameof(ThresholdValue));
    private System.Windows.Controls.Slider ThresholdSlider => FindSettings<System.Windows.Controls.Slider>(nameof(ThresholdSlider));
    private System.Windows.Controls.Primitives.ToggleButton AutostartSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(AutostartSwitch));
    private System.Windows.Controls.Primitives.ToggleButton SilentStartupSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(SilentStartupSwitch));
    private System.Windows.Controls.Primitives.ToggleButton OpenAtStartupSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(OpenAtStartupSwitch));
    private System.Windows.Controls.RadioButton LanguageAuto => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageAuto));
    private System.Windows.Controls.RadioButton LanguagePt => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguagePt));
    private System.Windows.Controls.RadioButton LanguageEn => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageEn));
    private System.Windows.Controls.RadioButton LanguageFr => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageFr));
    private System.Windows.Controls.RadioButton LanguageEs => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageEs));
    private System.Windows.Controls.RadioButton LanguageRu => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageRu));
    private System.Windows.Controls.RadioButton LanguageZhTw => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageZhTw));
    private System.Windows.Controls.RadioButton LanguageTr => FindSettings<System.Windows.Controls.RadioButton>(nameof(LanguageTr));
    private System.Windows.Controls.DockPanel LanguageRestart => FindSettings<System.Windows.Controls.DockPanel>(nameof(LanguageRestart));
    private System.Windows.Controls.Button RestartButton => FindSettings<System.Windows.Controls.Button>(nameof(RestartButton));
    private System.Windows.Controls.Primitives.ToggleButton GameModeSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(GameModeSwitch));
    private System.Windows.Controls.Primitives.ToggleButton GameAutoSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(GameAutoSwitch));
    private System.Windows.Controls.Primitives.ToggleButton GameCriticalSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(GameCriticalSwitch));
    private System.Windows.Controls.TextBox PanelHotkeyBox => FindSettings<System.Windows.Controls.TextBox>(nameof(PanelHotkeyBox));
    private System.Windows.Controls.TextBox RefreshHotkeyBox => FindSettings<System.Windows.Controls.TextBox>(nameof(RefreshHotkeyBox));
    private System.Windows.Controls.Button SaveHotkeysButton => FindSettings<System.Windows.Controls.Button>(nameof(SaveHotkeysButton));
    private System.Windows.Controls.TextBlock HotkeyStatus => FindSettings<System.Windows.Controls.TextBlock>(nameof(HotkeyStatus));
    private System.Windows.Controls.RadioButton AppearanceGlass => FindSettings<System.Windows.Controls.RadioButton>(nameof(AppearanceGlass));
    private System.Windows.Controls.RadioButton AppearanceSystem => FindSettings<System.Windows.Controls.RadioButton>(nameof(AppearanceSystem));
    private System.Windows.Controls.RadioButton AppearanceSolid => FindSettings<System.Windows.Controls.RadioButton>(nameof(AppearanceSolid));
    private System.Windows.Controls.StackPanel BlurBlock => FindSettings<System.Windows.Controls.StackPanel>(nameof(BlurBlock));
    private System.Windows.Controls.Primitives.ToggleButton BlurSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(BlurSwitch));
    private System.Windows.Controls.TextBlock BlurTitle => FindSettings<System.Windows.Controls.TextBlock>(nameof(BlurTitle));
    private System.Windows.Controls.TextBlock BlurCaption => FindSettings<System.Windows.Controls.TextBlock>(nameof(BlurCaption));
    private System.Windows.Controls.Button ColorsButton => FindSettings<System.Windows.Controls.Button>(nameof(ColorsButton));
    private System.Windows.Controls.StackPanel OpacityBlock => FindSettings<System.Windows.Controls.StackPanel>(nameof(OpacityBlock));
    private System.Windows.Controls.TextBlock OpacityValue => FindSettings<System.Windows.Controls.TextBlock>(nameof(OpacityValue));
    private System.Windows.Controls.Slider OpacitySlider => FindSettings<System.Windows.Controls.Slider>(nameof(OpacitySlider));
    private System.Windows.Controls.TextBlock AppearanceNote => FindSettings<System.Windows.Controls.TextBlock>(nameof(AppearanceNote));
    private System.Windows.Controls.RadioButton ColorSystem => FindSettings<System.Windows.Controls.RadioButton>(nameof(ColorSystem));
    private System.Windows.Controls.RadioButton ColorDark => FindSettings<System.Windows.Controls.RadioButton>(nameof(ColorDark));
    private System.Windows.Controls.RadioButton ColorLight => FindSettings<System.Windows.Controls.RadioButton>(nameof(ColorLight));
    private System.Windows.Controls.TextBlock AccentName => FindSettings<System.Windows.Controls.TextBlock>(nameof(AccentName));
    private System.Windows.Controls.StackPanel AccentPalette => FindSettings<System.Windows.Controls.StackPanel>(nameof(AccentPalette));
    private System.Windows.Controls.Primitives.ToggleButton AnimationsSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(AnimationsSwitch));
    private System.Windows.Controls.Primitives.ToggleButton CompactSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(CompactSwitch));
    private System.Windows.Controls.TextBlock PanelTextSizeLabel => FindSettings<System.Windows.Controls.TextBlock>(nameof(PanelTextSizeLabel));
    private System.Windows.Controls.Slider PanelTextSizeSlider => FindSettings<System.Windows.Controls.Slider>(nameof(PanelTextSizeSlider));
    private System.Windows.Controls.Primitives.ToggleButton WidgetSwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(WidgetSwitch));
    private System.Windows.Controls.RadioButton SideLeft => FindSettings<System.Windows.Controls.RadioButton>(nameof(SideLeft));
    private System.Windows.Controls.RadioButton SideRight => FindSettings<System.Windows.Controls.RadioButton>(nameof(SideRight));
    private System.Windows.Controls.RadioButton ShowAlways => FindSettings<System.Windows.Controls.RadioButton>(nameof(ShowAlways));
    private System.Windows.Controls.RadioButton ShowAutoHide => FindSettings<System.Windows.Controls.RadioButton>(nameof(ShowAutoHide));
    private System.Windows.Controls.StackPanel HandleColorBlock => FindSettings<System.Windows.Controls.StackPanel>(nameof(HandleColorBlock));
    private System.Windows.Controls.TextBlock HandleColorName => FindSettings<System.Windows.Controls.TextBlock>(nameof(HandleColorName));
    private System.Windows.Controls.RadioButton HandleOhm => FindSettings<System.Windows.Controls.RadioButton>(nameof(HandleOhm));
    private System.Windows.Controls.RadioButton HandleWindows => FindSettings<System.Windows.Controls.RadioButton>(nameof(HandleWindows));
    private System.Windows.Controls.RadioButton HandleWhite => FindSettings<System.Windows.Controls.RadioButton>(nameof(HandleWhite));
    private System.Windows.Controls.RadioButton HandleNeutral => FindSettings<System.Windows.Controls.RadioButton>(nameof(HandleNeutral));
    private System.Windows.Controls.RadioButton HandleCustom => FindSettings<System.Windows.Controls.RadioButton>(nameof(HandleCustom));
    private System.Windows.Controls.StackPanel HandlePalette => FindSettings<System.Windows.Controls.StackPanel>(nameof(HandlePalette));
    private System.Windows.Controls.Primitives.ToggleButton ListenOnlySwitch => FindSettings<System.Windows.Controls.Primitives.ToggleButton>(nameof(ListenOnlySwitch));
    private System.Windows.Controls.Button SendDeviceButton => FindSettings<System.Windows.Controls.Button>(nameof(SendDeviceButton));
    private System.Windows.Controls.Button DataFolderButton => FindSettings<System.Windows.Controls.Button>(nameof(DataFolderButton));
    private System.Windows.Controls.Button AboutButton => FindSettings<System.Windows.Controls.Button>(nameof(AboutButton));
}
