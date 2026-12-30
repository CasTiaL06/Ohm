using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatteryTray.Core;

namespace BatteryTray.Ui;

/// <summary>
/// Settings navigation: a short menu of topics, one page per topic, and a search across all of them.
/// Every section lives in one template (a tagged header followed by its controls); a page only shows its own sections.
/// </summary>
public partial class PanelWindow
{
    private sealed record SettingsGroup(string Key, string Label, string Caption, Geometry Icon, string[] Sections, bool CanReset = false);

    // "about" belongs to no page: the menu opens it directly, and its section only shows up in search results.
    private static SettingsGroup[] CreateSettingsGroups() =>
    [
        new("devices", L.T("Aparelhos", "Devices"), L.T("Nomes, ordem e histórico da bateria", "Names, order and battery history"),
            Icons.Headset, ["devices", "history"], CanReset: true),
        new("notifications", L.T("Avisos", "Notifications"), L.T("Bateria baixa, conexão, som e modo de jogo", "Low battery, connection, sound and game mode"),
            Icons.Bell, ["notifications", "game"], CanReset: true),
        new("appearance", L.T("Aparência", "Appearance"), L.T("Tema, vidro e tamanho do texto", "Theme, glass and text size"),
            Icons.Contrast, ["appearance"], CanReset: true),
        new("indicators", L.T("Indicadores de bateria", "Battery indicators"), L.T("Bandeja, borda da tela, barra de tarefas e área de trabalho", "Tray, screen edge, taskbar and desktop"),
            Icons.Battery, ["tray", "edge", "taskbar", "desktop"], CanReset: true),
        new("general", L.T("Geral", "General"), L.T("Início com o Windows, idioma, atalhos e atualizações", "Startup, language, shortcuts and updates"),
            Icons.Sliders, ["general", "language", "shortcuts", "updates"]),
        new("advanced", L.T("Avançado", "Advanced"), L.T("Leitura da bateria, diagnóstico e backup", "Battery reading, diagnostics and backup"),
            Icons.Terminal, ["reading", "performance", "diagnostics", "backup", "advanced"]),
    ];

    private readonly SettingsGroup[] _settingsGroups = CreateSettingsGroups();
    private readonly Dictionary<UIElement, Visibility> _unfilteredSettings = new();
    private bool _filteringSettings, _filterSettingsAgain;

    /// <summary>The open settings page; empty on the menu. Kept when a theme change recreates the panel.</summary>
    internal string SettingsGroupKey { get; private set; } = "";

    internal void OpenSettings(string group)
    {
        OpenSettings();
        if (group.Length > 0) GoToSettingsGroup(group);
    }

    private void InitializeSettingsMenu()
    {
        var rows = new StackPanel();
        foreach (var group in _settingsGroups)
        {
            rows.Children.Add(MenuRow(group.Key, group.Label, group.Caption, group.Icon, () => GoToSettingsGroup(group.Key)));
            rows.Children.Add(new Border { Style = (Style)FindResource("Rule") });
        }
        rows.Children.Add(MenuRow("about", L.T("Sobre", "About"), L.T("Atualizações, versão e licenças", "Updates, version and licenses"), Icons.Info, () => ShowAbout(true)));
        SettingsMenu.Child = rows;

        SettingsSearch.TextChanged += (_, _) => FilterSettings();
        ResetSettingsCategoryButton.Click += async (_, _) => await WithLocalDialog(ResetSettingsGroup);
        FilterSettings();
    }

    private Button MenuRow(string key, string label, string caption, Geometry icon, Action open)
    {
        FrameworkElement Glyph(Geometry data, double size, string stroke, Dock dock, Thickness margin)
        {
            var path = new System.Windows.Shapes.Path { Style = (Style)FindResource("Glyph"), Data = data };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, stroke);
            var box = new Viewbox { Width = size, Height = size, Margin = margin, Child = path };
            DockPanel.SetDock(box, dock);
            return box;
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = caption, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap });

        var layout = new DockPanel();
        layout.Children.Add(Glyph(icon, 20, "Text.Secondary", Dock.Left, new Thickness(0, 0, 14, 0)));
        layout.Children.Add(Glyph(Icons.ChevronRight, 14, "Text.Tertiary", Dock.Right, new Thickness(10, 0, 0, 0)));
        layout.Children.Add(text);

        var row = new Button { Tag = key, Style = (Style)FindResource("FlatRow"), Focusable = true, Padding = new Thickness(14, 11, 14, 11), Content = layout };
        System.Windows.Automation.AutomationProperties.SetName(row, label);
        System.Windows.Automation.AutomationProperties.SetHelpText(row, caption);
        row.Click += (_, _) => open();
        return row;
    }

    private void GoToSettingsGroup(string key)
    {
        bool forward = key.Length > 0;
        SettingsGroupKey = _settingsGroups.Any(g => g.Key == key) ? key : "";
        if (SettingsSearch.Text.Length > 0) SettingsSearch.Clear(); // filters by itself
        else FilterSettings();
        SettingsScroller.ScrollToTop();
        if (IsVisible) Motion.EnterView(SettingsView, forward ? 1 : -1);
    }

    /// <summary>One step back: search results or a page return to the menu, the menu returns to the devices.</summary>
    private void SettingsBack()
    {
        if (SettingsGroupKey.Length > 0 || SettingsSearch.Text.Length > 0) GoToSettingsGroup("");
        else ShowSettings(false);
    }

    private Task ResetSettingsGroup()
    {
        if (_settingsGroups.FirstOrDefault(g => g.Key == SettingsGroupKey) is not { CanReset: true } group) return Task.CompletedTask;
        string question = L.T("Voltar ao padrão as configurações desta página?", "Restore the defaults on this page?");
        if (group.Key == "devices")
            question += "\n\n" + L.T("Os nomes e as escolhas de cada aparelho também voltam ao padrão.", "Names and choices made for each device are reset too.");
        if (MessageBox.Show(this, question, group.Label, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return Task.CompletedTask;
        foreach (string section in group.Sections) SettingsCategories.Reset(_settings, section);
        _settings.Save();
        ReleaseSettingsPage();
        EnsureSettingsPage();
        LoadSettings();
        if (group.Key == "appearance")
        {
            ApplyPanelDensity();
            Theme.Apply(_settings);
        }
        SettingsChanged?.Invoke();
        Render();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Setting a Visibility can run handlers that ask for another filtering while this one is still enumerating (which threw
    /// and left the page half hidden): a nested request is queued and run after this one, the saved list is enumerated from a
    /// copy, and any exception restores the whole page instead of leaving it filtered.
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
        if (SettingsScroller.Content is not Panel body) return;
        RestoreUnfilteredSettings();

        string query = SettingsSearch.Text.Trim();
        bool searching = query.Length > 0;
        var group = searching ? null : _settingsGroups.FirstOrDefault(g => g.Key == SettingsGroupKey);

        SettingsTitle.Text = group?.Label ?? L.T("Configurações", "Settings");
        SettingsSearchArea.Visibility = group is null ? Visibility.Visible : Visibility.Collapsed;
        SettingsMenu.Visibility = group is null && !searching ? Visibility.Visible : Visibility.Collapsed;
        ResetSettingsCategoryButton.Visibility = group is { CanReset: true } ? Visibility.Visible : Visibility.Collapsed;
        SettingsSearchEmpty.Visibility = Visibility.Collapsed;

        var compare = System.Globalization.CultureInfo.GetCultureInfo(L.Code).CompareInfo;
        bool Matches(string text) => compare.IndexOf(text, query,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
        bool ContainsText(object? node) => node switch
        {
            null => false,
            string text => Matches(text),
            TextBlock text => Matches(text.Text),
            DependencyObject element => LogicalTreeHelper.GetChildren(element).Cast<object>().Any(ContainsText),
            _ => false,
        };
        // A match inside a closed "more options" would look like a wrong result: open it.
        void OpenMatches(object node)
        {
            if (node is not DependencyObject element) return;
            if (element is Expander { Content: { } content } expander && ContainsText(content)) expander.IsExpanded = true;
            foreach (object child in LogicalTreeHelper.GetChildren(element)) OpenMatches(child);
        }

        var sections = new List<List<UIElement>>();
        foreach (UIElement item in body.Children)
        {
            if (ReferenceEquals(item, SettingsMenu) || ReferenceEquals(item, ResetSettingsCategoryButton)) continue;
            if (sections.Count == 0 || item is TextBlock { Tag: string }) sections.Add([]);
            sections[^1].Add(item);
        }

        bool found = false;
        foreach (var section in sections)
        {
            string key = (section[0] as FrameworkElement)?.Tag as string ?? "";
            bool show = searching
                ? section.Any(ContainsText) || _settingsGroups.Any(g => g.Sections.Contains(key) && Matches(g.Label))
                : group?.Sections.Contains(key) == true;
            found |= show;
            if (show)
            {
                if (query.Length >= 3) section.ForEach(OpenMatches);
                // The page title already says it.
                if (section[0] is TextBlock header && header.Text == group?.Label) Hide(header);
                continue;
            }
            section.ForEach(Hide);
        }
        if (searching && !found) SettingsSearchEmpty.Visibility = Visibility.Visible;

        void Hide(UIElement element)
        {
            _unfilteredSettings[element] = element.Visibility;
            element.Visibility = Visibility.Collapsed;
        }
    }
}
