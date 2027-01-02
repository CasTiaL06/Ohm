using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BatteryTray.Core;

namespace BatteryTray.Ui;

/// <summary>
/// Widget de borda (design v1, secao 03). Janela propria, grudada na borda,
/// que nunca rouba o foco. Recolhido: um anel por aparelho. Mouse em cima:
/// expande -- e SO expande; passar o mouse nao dispara leitura (hover
/// repetido viraria leitura em loop). Reler os aparelhos sob demanda e' o
/// botao de atualizar do expandido, ou abrir o painel.
/// </summary>
public partial class WidgetWindow : Window
{
    private readonly Settings _settings;
    private RefreshResult? _last;
    private List<RingItem> _items = new();

    private bool _expanded;
    private System.Windows.Controls.ItemsControl? _expandedRows;
    private System.Windows.Controls.TextBlock? _expandedReadAge;
    private bool _revealed;      // esconder sozinho: alca virou widget enquanto o mouse esta perto
    private bool _fullscreen;    // um app em tela cheia esta na frente
    private bool _showcase;      // boas-vindas: aberto, fixo e com destaque, mesmo desligado
    private RefreshResult? _examples;

    /// <summary>Passar o mouse mostra os aneis com o valor; so parar em cima expande (passar rapido abria tudo).</summary>
    private readonly DispatcherTimer _expandDelay = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer _collapseDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>Nao le dispositivo nenhum: so pergunta ao Windows qual janela esta na frente.</summary>
    private readonly DispatcherTimer _fullscreenCheck = new() { Interval = TimeSpan.FromSeconds(2) };

    // Aviso de conexao (pagina aprovada em 2026-11-10): um por vez, na fila.
    private Notice? _notice;
    private readonly Queue<Notice> _queue = new();
    private bool _noticeOnly; // widget estava escondido: sai da borda so o anel deste aparelho
    private readonly DispatcherTimer _noticeHold = new();
    private readonly DispatcherTimer _nextNotice = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string? _chargeKey, _pulseKey;
    /// <summary>Ultimo arco mostrado por aparelho: o valor novo corre a partir dele.</summary>
    private readonly Dictionary<string, double> _fractions = new(StringComparer.OrdinalIgnoreCase);

    private readonly ScaleTransform _cardScale = new(1, 1);
    private readonly TranslateTransform _cardMove = new();
    private int _gen; // cada transicao nova invalida o "terminou" das anteriores
    private bool _collapsing;
    private IReadOnlyList<DeviceRowView> _renderedRows = Array.Empty<DeviceRowView>();
    private Size _collapsedSize;

    /// <summary>Pode mostrar aviso: ligado e nenhum app em tela cheia na frente.</summary>
    public bool CanNotify => _settings.WidgetEnabled && !_fullscreen;

    private (int X, int Y)? _press;
    private Native.PixelRect _pressRect;
    private bool _dragging;

    public event Action? OpenPanelRequested;
    public event Action? RefreshRequested;

    /// <summary>Monitor, lado e altura novos escolhidos arrastando; quem assina salva.</summary>
    public event Action? PositionChanged;

    /// <summary>"Permitir" no aviso de licenca: o VID em hex.</summary>
    public event Action<string>? AllowRequested;

    private void CloseNotice()
    {
        _noticeHold.Stop();
        EndNotice();
    }

    /// <summary>So o aviso de licenca tem botoes e texto em varias linhas.</summary>
    private void ShowActions(Notice n)
    {
        bool consent = n.What == NoticeKind.Consent;
        NoticeActions.Visibility = consent ? Visibility.Visible : Visibility.Collapsed;
        NoticeState.TextWrapping = consent ? TextWrapping.Wrap : TextWrapping.NoWrap;
    }

    public WidgetWindow(Settings settings)
    {
        _settings = settings;
        InitializeComponent();
        Card.RenderTransform = new TransformGroup { Children = { _cardScale, _cardMove } };
        _noticeHold.Tick += (_, _) =>
        {
            if (IsMouseOver) { _noticeHold.Interval = TimeSpan.FromSeconds(1); return; } // mouse em cima segura o aviso
            _noticeHold.Stop();
            EndNotice();
        };
        _nextNotice.Tick += (_, _) =>
        {
            _nextNotice.Stop();
            if (_notice is null && _queue.Count > 0) StartNotice(_queue.Dequeue());
        };
        UpdateView(); // lado, cantos e alca valem desde o primeiro quadro
        NoticeAllow.Click += (_, _) => { if (_notice?.ConsentKey is { } key) AllowRequested?.Invoke(key); CloseNotice(); };
        NoticeLater.Click += (_, _) => CloseNotice(); // sem memoria: o aviso volta na proxima conexao (corte do ponytail, 2026-11-12)

        SourceInitialized += (_, _) =>
        {
            Native.MakeToolWindow(this, noActivate: true);
            Native.KeepFromMinimizing(this, Place);
            Place();
        };
        SizeChanged += (_, _) => Place();
        // Escala diferente muda o tamanho em pixels sem mudar o em DIPs: o
        // SizeChanged nao dispara. Monitor plugado/desplugado/rearranjado idem.
        DpiChanged += (_, _) => Place();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            Theme.Changed -= OnThemeChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _fullscreenCheck.Stop();
            _expandDelay.Stop();
            _collapseDelay.Stop();
            _noticeHold.Stop();
            _nextNotice.Stop();
            _queue.Clear();
            _gen++;
        };

        MouseEnter += (_, _) =>
        {
            _collapseDelay.Stop();
            if (_collapsing)
            {
                _gen++;
                _collapsing = false;
                Card.Clip = null;
            }
            if (_settings.WidgetAutoHide && !_revealed) { _revealed = true; UpdateView(); SlideCardIn(); }
            else if (_cardMove.X != 0) SlideCardIn();
            if (_notice is null) _expandDelay.Start();
        };
        MouseLeave += (_, _) =>
        {
            _expandDelay.Stop();
            if (!_dragging) _collapseDelay.Start();
        };
        _expandDelay.Tick += (_, _) =>
        {
            _expandDelay.Stop();
            if (_dragging || _notice is not null || _expanded) return;
            _collapsedSize = new Size(Card.ActualWidth, Card.ActualHeight);
            _expanded = true;
            UpdateView();
            AnimateExpand();
        };
        _collapseDelay.Tick += (_, _) =>
        {
            _collapseDelay.Stop();
            if (_dragging || _showcase || _notice is not null) return;
            void Hide()
            {
                if (_settings.WidgetAutoHide && _revealed) SlideCardOut(() => { _revealed = false; UpdateView(); });
            }
            if (_expanded) AnimateCollapse(() => { _expanded = false; UpdateView(); Hide(); });
            else Hide();
        };

        // Arrastar o widget inteiro, para qualquer tela. Botoes tratam o
        // proprio clique e nao chegam aqui; clique sem arrasto abre o painel.
        MouseLeftButtonDown += (_, _) =>
        {
            _press = Native.CursorPos();
            _pressRect = Native.WindowRect(this);
            _expandDelay.Stop();
            CaptureMouse();
            Squeeze(0.96, 90);
        };
        MouseMove += (_, e) =>
        {
            if (_press is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var (x, y) = Native.CursorPos();
            int dx = x - start.X, dy = y - start.Y;
            if (!_dragging && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            _dragging = true;
            Native.MoveWindowTo(this, _pressRect.Left + dx, _pressRect.Top + dy);
        };
        MouseLeftButtonUp += (_, _) =>
        {
            bool dragged = _dragging; // before the release: LostMouseCapture ends the drag at once, and it then looked like a click
            ReleaseMouseCapture();
            Squeeze(1, 220);
            _press = null;
            if (_dragging) { _dragging = false; Snap(); }
            if (!dragged) OpenPanelRequested?.Invoke();
            if (!IsMouseOver) _collapseDelay.Start();
        };
        LostMouseCapture += (_, _) =>
        {
            if (!_dragging) return;
            _press = null;
            _dragging = false;
            Snap();
        };

        _fullscreenCheck.Tick += (_, _) =>
        {
            bool fs = Native.ForegroundIsFullscreen(this);
            if (fs == _fullscreen) return;
            _fullscreen = fs;
            ShowIfAllowed();
        };
    }

    private void OnThemeChanged() => Dispatcher.BeginInvoke(() => Render());
    internal void RefreshMotion() => Render();
    private void OnDisplaySettingsChanged(object? s, EventArgs e) => Dispatcher.BeginInvoke(Place);

    public void ShowResult(RefreshResult result)
    {
        _last = result;
        Render(onlyIfChanged: true);
    }

    private IReadOnlyDictionary<string, BatteryRates> _rates = new Dictionary<string, BatteryRates>();

    /// <summary>Measured rates from the battery history, for the time left on the open card.</summary>
    public void SetRates(IReadOnlyDictionary<string, BatteryRates> rates)
    {
        _rates = rates;
        Render(onlyIfChanged: true);
    }

    /// <summary>
    /// Boas-vindas: expandido e fixo, com os exemplos (se houver) e contorno
    /// pulsando; aparece mesmo com o widget desligado. Desligar volta ao normal.
    /// </summary>
    public void SetShowcase(bool on, RefreshResult? examples = null, Brush? pulse = null)
    {
        _showcase = on;
        _examples = on ? examples : null;
        _expanded = on;
        _revealed = false;
        Card.BorderBrush = on ? pulse : null;
        Card.BorderThickness = new Thickness(on && pulse is not null ? 2 : 0);
        UpdateView();
        Render();
        if (on)
            Card.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
    }

    /// <summary>So para o --demo: abre expandido e fica, para conferir o layout sem mouse.</summary>
    public void PinExpanded()
    {
        _expanded = true;
        _collapseDelay.Interval = TimeSpan.FromDays(1);
        UpdateView();
    }

    /// <summary>Liga/desliga, lado, esconder sozinho: reaplica tudo.</summary>
    public void ApplySettings()
    {
        _revealed = false;
        UpdateView();
        Render();
    }

    private void Render(bool onlyIfChanged = false)
    {
        if (!_settings.WidgetEnabled && !_showcase && _notice is null)
        {
            if (_items.Count > 0)
            {
                Rings.ItemsSource = null;
                if (_expandedRows is not null) _expandedRows.ItemsSource = null;
                _items.Clear();
                _renderedRows = Array.Empty<DeviceRowView>();
                _fractions.Clear();
            }
            ShowIfAllowed();
            return;
        }
        var devices = (_examples ?? _last)?.Devices ?? Array.Empty<DeviceEntry>();
        var rows = PanelView.MainRows(devices, _settings.LowBatteryThreshold, DateTime.UtcNow, _settings);
        for (int i = 0; i < rows.Count && _examples is null; i++)
            if (_rates.TryGetValue(rows[i].Key, out var rates)) rows[i] = rows[i] with { Remaining = PanelView.Remaining(rows[i], rates) };
        UpdateExpandedAge();
        if (onlyIfChanged && _notice is null && _renderedRows.SequenceEqual(rows)) return;
        _renderedRows = rows;
        foreach (var key in _fractions.Keys.Where(key => !rows.Any(row => Same(row.Key, key)) && !Same(_notice?.Key, key)).ToArray())
            _fractions.Remove(key);
        _items = rows.Select(r => new RingItem(r)).ToList();

        // Aviso: o anel do aparelho entra na coluna (provisorio enquanto le ou
        // depois que saiu); com o widget escondido, sai da borda so ele.
        RingItem? mine = null;
        if (_notice is { } n)
        {
            mine = _items.FirstOrDefault(i => Same(i.Key, n.Key));
            if (mine is null && n.What != NoticeKind.Low)
            {
                mine = new RingItem(n, _fractions.GetValueOrDefault(n.Key));
                _items.Add(mine);
            }
            if (mine is not null)
            {
                if (n.What == NoticeKind.Reading) mine.IsReading = true;
                mine.Pulse = Motion.Enabled && Same(_pulseKey, n.Key);
                if (_noticeOnly) _items = new List<RingItem> { mine };
            }
            _pulseKey = null; // pulsa uma vez so
        }
        foreach (var item in _items)
        {
            if (item.From is null && item.IsPercent)
                item.From = _fractions.TryGetValue(item.Key, out double f) ? f : Same(item.Key, _chargeKey) ? 0 : null;
            if (item.IsPercent && !item.IsReading) _fractions[item.Key] = item.Fraction;
        }
        Rings.ItemsSource = _items;
        if (_expandedRows is not null) _expandedRows.ItemsSource = Batteries(animate: true);

        var tint = ((SolidColorBrush)FindResource("Window.Tint")).Color;
        var color = Color.FromRgb(tint.R, tint.G, tint.B);
        if (Card.Background is not SolidColorBrush brush || brush.Color != color)
        {
            brush = new SolidColorBrush(color);
            brush.Freeze();
            Card.Background = NoticeTab.Background = brush;
        }
        if (_notice is not null) Dispatcher.BeginInvoke(AlignTab, DispatcherPriority.Loaded);

        HandleAlert.Visibility = rows.Any(r => r.IsLow) ? Visibility.Visible : Visibility.Collapsed;

        ShowIfAllowed();
        Place();
    }

    private void ShowIfAllowed()
    {
        bool hasContent = (_settings.WidgetEnabled || _showcase) && _items.Count > 0;
        if (_settings.WidgetEnabled && hasContent)
        {
            if (!_fullscreenCheck.IsEnabled)
            {
                _fullscreen = Native.ForegroundIsFullscreen(this);
                _fullscreenCheck.Start();
            }
        }
        else
        {
            _fullscreenCheck.Stop();
            _fullscreen = false;
        }
        bool show = hasContent && !_fullscreen;

        if (show && !IsVisible) Show();
        else if (!show && IsVisible) Hide();
    }

    private void UpdateView()
    {
        bool right = _settings.WidgetSide != "left";
        bool handle = _settings.WidgetAutoHide && !_revealed && !_expanded;

        HandleView.Visibility = handle ? Visibility.Visible : Visibility.Collapsed;
        Strip.Visibility = handle ? Visibility.Collapsed : Visibility.Visible;
        Rings.Visibility = _expanded ? Visibility.Collapsed : Visibility.Visible;
        if (_expanded) EnsureExpandedPage();
        Expanded.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        if (!_expanded && _expandedRows is not null)
        {
            Expanded.Content = null;
            _expandedRows = null;
            _expandedReadAge = null;
        }

        // O Windows impoe largura minima de janela (~136 px) maior que o widget
        // recolhido (48): o conteudo encosta no lado da borda, o resto da
        // janela e' transparente e deixa o clique passar.
        RootGrid.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;

        // Cantos de 8 px so do lado de dentro; o lado da borda fica reto.
        Card.CornerRadius = right ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0);
        Card.RenderTransformOrigin = new Point(right ? 1 : 0, 0.5);
        // A lingueta fica do lado de dentro do widget e sai de tras dele.
        System.Windows.Controls.Grid.SetColumn(NoticeClip, right ? 0 : 1);
        System.Windows.Controls.Grid.SetColumn(Card, right ? 1 : 0);
        NoticeTab.CornerRadius = right ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0);
        NoticeClip.Padding = right ? new Thickness(10, 8, 0, 8) : new Thickness(0, 8, 10, 8);
        HandleBar.CornerRadius = right ? new CornerRadius(3, 0, 0, 3) : new CornerRadius(0, 3, 3, 0);
        HandleBar.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        HandleAlert.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        HandleAlert.Margin = right ? new Thickness(0, 0, 7, 0) : new Thickness(7, 0, 0, 0);

        string color = _settings.WidgetHandleColor;
        HandleBar.BorderThickness = new Thickness(color == "white" ? 1 : 0); // branco some em fundo claro sem contorno
        if (color is "joule" or "windows")
            HandleBar.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, color == "joule" ? "Accent" : "Accent.Windows");
        else
            HandleBar.Background = (Brush)new BrushConverter().ConvertFromString(color switch { "white" => "#FFFFFF", "neutral" => "#8A8A8A", _ => color })!;

        Place();
    }

    private void EnsureExpandedPage()
    {
        if (_expandedRows is not null) return;
        var page = (FrameworkElement)((DataTemplate)FindResource("ExpandedWidgetTemplate")).LoadContent();
        _expandedRows = (System.Windows.Controls.ItemsControl)page.FindName("Rows");
        _expandedReadAge = (System.Windows.Controls.TextBlock)page.FindName("ReadAge");
        ((System.Windows.Controls.TextBlock)page.FindName("TitleText")).Text = AppInfo.Name;
        ((System.Windows.Controls.Button)page.FindName("OpenPanelButton")).Click += (_, _) => OpenPanelRequested?.Invoke();
        ((System.Windows.Controls.Button)page.FindName("RefreshButton")).Click += (_, _) => RefreshRequested?.Invoke();
        _expandedRows.ItemsSource = Batteries(animate: false);
        UpdateExpandedAge();
        Expanded.Content = page;
    }

    /// <param name="animate">The card is open already: the fill runs from the level shown before.</param>
    private List<RowItem> Batteries(bool animate) => _items.Where(i => i.Row is not null)
        .Select(i => new RowItem(i.Row!, busy: false, previousPercent: animate && i.From is { } from ? (int)Math.Round(from * 100) : null)).ToList();

    private void UpdateExpandedAge()
    {
        if (_expandedReadAge is null) return;
        _expandedReadAge.Text = _last is null ? "" :
            L.T($"lido {PanelView.Age(DateTime.UtcNow - _last.WhenUtc)}", $"read {PanelView.Age(DateTime.UtcNow - _last.WhenUtc)}");
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private double Edge => _settings.WidgetSide != "left" ? 1 : -1; // para onde fica a borda

    // ---------------- aviso ----------------

    /// <summary>Aviso de conectar/desconectar/bateria baixa. O mesmo aparelho atualiza o aviso aberto; outro entra na fila.</summary>
    public void Notify(Notice n)
    {
        if (_notice is { } cur && Same(cur.Key, n.Key)) { UpdateNotice(n); return; }
        if (_notice is not null)
        {
            // Na fila, o resultado substitui o "lendo" do mesmo aparelho.
            var waiting = _queue.ToList();
            _queue.Clear();
            foreach (var q in waiting.Where(q => !Same(q.Key, n.Key))) _queue.Enqueue(q);
            _queue.Enqueue(n);
            return;
        }
        StartNotice(n);
    }

    private void StartNotice(Notice n)
    {
        _gen++;
        _collapsing = false;
        _notice = n;
        _expandDelay.Stop();
        _collapseDelay.Stop();
        if (_expanded) { _expanded = false; Card.Clip = null; }
        bool fromHandle = _settings.WidgetAutoHide && !_revealed;
        _noticeOnly = fromHandle;
        if (fromHandle) _revealed = true;
        if (n.What is NoticeKind.Reading or NoticeKind.Connected) { _chargeKey = n.Key; _fractions.Remove(n.Key); } // conectou: o anel enche do zero
        if (n.Low && n.What != NoticeKind.Reading) _pulseKey = n.Key;
        UpdateView();
        if (fromHandle) SlideCardIn();
        Render();

        NoticeName.Text = n.Name;
        NoticeState.Text = n.State;
        NoticeStateOld.Text = "";
        ShowActions(n);
        NoticeClip.Visibility = Visibility.Visible;
        NoticeMove.X = 400 * Edge; // fora do recorte ate medir
        Dispatcher.BeginInvoke(() =>
        {
            AlignTab();
            double from = (NoticeTab.ActualWidth + 12) * Edge;
            Motion.Run(NoticeMove, TranslateTransform.XProperty, from, 0, 460, Motion.Out, delayMs: fromHandle ? 160 : 60);
        }, DispatcherPriority.Loaded);
        Chime(n);
        ArmHold(n);
    }

    private void UpdateNotice(Notice n)
    {
        _notice = n;
        if (n.Low && n.What != NoticeKind.Reading) _pulseKey = n.Key;
        Render();
        // A linha de baixo troca subindo: a velha sai, a nova entra por baixo.
        NoticeStateOld.Text = NoticeState.Text;
        NoticeState.Text = n.State;
        ShowActions(n);
        Motion.Run(NoticeStateOld, OpacityProperty, 1, 0, 180, Motion.In);
        Motion.Run(NoticeState, OpacityProperty, 0, 1, 260, Motion.Out, delayMs: 60);
        Motion.Run(NoticeStateMove, TranslateTransform.YProperty, 6, 0, 320, Motion.Out, delayMs: 60);
        Chime(n);
        ArmHold(n);
    }

    private void Chime(Notice n)
    {
        if (_settings.NotifySound && n.Sound is { } c) Sounds.Play(c);
    }

    private void ArmHold(Notice n)
    {
        _noticeHold.Stop();
        _noticeHold.Interval = n.What switch
        {
            NoticeKind.Reading => TimeSpan.FromSeconds(15), // espera o resultado; quem chama manda o fim
            NoticeKind.Disconnected => TimeSpan.FromMilliseconds(2600),
            NoticeKind.Consent => TimeSpan.FromSeconds(20), // tempo de ler e decidir; sumir sem resposta nao e' recusa
            _ => TimeSpan.FromSeconds(4),
        };
        _noticeHold.Start();
    }

    private void EndNotice()
    {
        int gen = ++_gen;
        double away = (NoticeTab.ActualWidth + 12) * Edge;
        Motion.Run(NoticeMove, TranslateTransform.XProperty, null, away, 200, Motion.In, () =>
        {
            if (gen != _gen) return;
            NoticeClip.Visibility = Visibility.Collapsed;
            _notice = null;
            _chargeKey = null;
            _noticeOnly = false;
            if (_settings.WidgetAutoHide && _revealed && !IsMouseOver)
                SlideCardOut(() => { _revealed = false; UpdateView(); Render(); });
            else { UpdateView(); Render(); }
            if (_queue.Count > 0) _nextNotice.Start();
        });
    }

    /// <summary>A lingueta na altura do anel do aparelho, sem passar do fim do cartao.</summary>
    private void AlignTab()
    {
        if (_notice is null || NoticeClip.Visibility != Visibility.Visible) return;
        var item = _items.FirstOrDefault(i => Same(i.Key, _notice.Key));
        if (item is null || Rings.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement box) return;
        double ringMid = box.TranslatePoint(new Point(0, 16), Strip).Y;
        double h = NoticeClip.ActualHeight;
        double top = Math.Clamp(ringMid - h / 2, 0, Math.Max(0, Card.ActualHeight - h));
        NoticeClip.Margin = new Thickness(0, top, 0, 0);
    }

    // ---------------- transicoes ----------------

    private void Squeeze(double to, double ms)
    {
        Motion.Run(_cardScale, ScaleTransform.ScaleXProperty, null, to, ms, Motion.Out);
        Motion.Run(_cardScale, ScaleTransform.ScaleYProperty, null, to, ms, Motion.Out);
    }

    /// <summary>Alca vira widget: o cartao sai da borda.</summary>
    private void SlideCardIn()
    {
        _gen++;
        double w = Card.ActualWidth > 0 ? Card.ActualWidth : 56;
        Motion.Run(_cardMove, TranslateTransform.XProperty, _cardMove.X != 0 ? null : w * Edge, 0, 190, Motion.Out);
    }

    /// <summary>Widget volta a ser alca: entra na borda, mais rapido do que saiu.</summary>
    private void SlideCardOut(Action done)
    {
        int gen = ++_gen;
        double w = Card.ActualWidth > 0 ? Card.ActualWidth : 56;
        Motion.Run(_cardMove, TranslateTransform.XProperty, null, w * Edge, 200, Motion.In, () =>
        {
            if (gen != _gen) return;
            _cardMove.BeginAnimation(TranslateTransform.XProperty, null);
            _cardMove.X = 0;
            done();
        });
    }

    /// <summary>Aneis viram lista: o cartao abre a partir da borda e as linhas entram em sequencia.</summary>
    private void AnimateExpand()
    {
        if (!Motion.Enabled) return;
        _gen++;
        const double W = 268;
        double w0 = Math.Max(1, _collapsedSize.Width), h0 = Math.Max(1, _collapsedSize.Height);
        var clip = new RectangleGeometry(new Rect(Edge > 0 ? W - w0 : 0, 0, w0, h0), 8, 8);
        Card.Clip = clip;
        Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(Card.Clip, clip)) return;
            var full = new Rect(0, 0, Card.ActualWidth, Card.ActualHeight);
            var a = new RectAnimation(full, Motion.Ms(230)) { EasingFunction = Motion.Out };
            a.Completed += (_, _) => { if (ReferenceEquals(Card.Clip, clip)) Card.Clip = null; };
            clip.BeginAnimation(RectangleGeometry.RectProperty, a);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Lista volta a aneis: fecha para a borda (220 ms) e so entao troca.</summary>
    private void AnimateCollapse(Action done)
    {
        if (!Motion.Enabled || Card.ActualWidth <= 0) { done(); return; }
        _collapsing = true;
        int gen = ++_gen;
        double w0 = Math.Max(1, _collapsedSize.Width), h0 = Math.Max(1, _collapsedSize.Height);
        var clip = new RectangleGeometry(new Rect(0, 0, Card.ActualWidth, Card.ActualHeight), 8, 8);
        Card.Clip = clip;
        var a = new RectAnimation(new Rect(Edge > 0 ? Card.ActualWidth - w0 : 0, 0, w0, h0), Motion.Ms(220)) { EasingFunction = Motion.In };
        a.Completed += (_, _) =>
        {
            if (ReferenceEquals(Card.Clip, clip)) Card.Clip = null;
            if (gen != _gen) return;
            _collapsing = false;
            done();
        };
        clip.BeginAnimation(RectangleGeometry.RectProperty, a);
    }

    /// <summary>Gruda na borda guardada (monitor, lado, altura), em pixels.</summary>
    private void Place()
    {
        if (_dragging) return;
        if (Native.WindowRect(this).Width == 0) return; // sem handle ainda; SourceInitialized chama de novo

        // Tamanho pelo que o WPF ja decidiu, nao pelo GetWindowRect: no
        // SizeChanged a janela ainda tem o tamanho velho, e do lado direito o
        // widget expandia para fora da tela (x calculado com a largura antiga).
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Round(ActualHeight * dpi.DpiScaleY);

        var work = Native.WorkAreaOf(_settings.WidgetMonitor);
        int center = work.Top + (int)Math.Round(_settings.WidgetOffset * work.Height);
        int y = Math.Clamp(center - h / 2, work.Top, Math.Max(work.Top, work.Bottom - h));
        int x = _settings.WidgetSide == "left" ? work.Left : work.Right - w;
        Native.MoveWindowTo(this, x, y);
    }

    /// <summary>
    /// Soltou: o widget vai para a borda esquerda ou direita mais perto, no
    /// monitor onde caiu, na altura onde caiu -- o mesmo comportamento do dock
    /// do Token Monitor. Fica sempre numa borda porque o desenho (cantos so do
    /// lado de dentro) e' de widget de borda.
    /// </summary>
    private void Snap()
    {
        var rect = Native.WindowRect(this);
        int cx = rect.Left + rect.Width / 2, cy = rect.Top + rect.Height / 2;
        var (device, work) = Native.MonitorAt(cx, cy);
        if (work.Height <= 0) { Place(); return; }

        _settings.WidgetMonitor = device;
        _settings.WidgetSide = cx < work.Left + work.Width / 2 ? "left" : "right";
        _settings.WidgetOffset = Math.Clamp((double)(cy - work.Top) / work.Height, 0, 1);
        PositionChanged?.Invoke();
        UpdateView();
    }
}

/// <summary>Um aparelho no widget: o anel do recolhido. The open card draws the same row as a battery (RowItem).</summary>
public sealed class RingItem
{
    /// <summary>Circunferencia do anel: raio 13 (Ellipse 29 com traco 3).</summary>
    private const double C = 2 * Math.PI * 13;
    private const double T = 3; // StrokeDashArray do WPF conta em multiplos da espessura

    public RingItem(DeviceRowView v)
    {
        Row = v;
        Key = v.Key;
        Icon = Icons.For(v.CustomIcon ?? v.Kind);
        IsLive = v.IsLive;
        RingOpacity = v.IsStale ? 0.55 : 1;
        DotRing = new SolidColorBrush(Theme.IsDark ? Color.FromRgb(0x17, 0x18, 0x1B) : Color.FromRgb(0xF3, 0xF3, 0xF3));

        ArcBrush = v.IsLow ? RowItem.R("Level.Alert") : v.IsStale ? RowItem.R("Level.Stale") :
            v.IsFull ? RowItem.R("Level.Full") : RowItem.DeviceAccent(v.CustomAccent) ?? RowItem.R("Accent.Text");
        ArcCap = PenLineCap.Flat;

        switch (v.ValueKind)
        {
            case ValueKind.Percent:
                IsPercent = true;
                Fraction = v.Percent / 100.0;
                HasArc = v.Percent > 0;
                ArcDash = new DoubleCollection { C * v.Percent / 100 / T, C / T };
                if (v.Percent < 100) ArcCap = PenLineCap.Round;
                ValueText = $"{v.Percent}%";
                break;

            case ValueKind.Band:
                double seg = C / 3;
                TrackDash = new DoubleCollection { (seg - 3) / T, 3 / T };
                HasArc = v.BandCount > 0;
                ArcDash = new DoubleCollection();
                for (int i = 0; i < v.BandCount; i++)
                {
                    ArcDash.Add((seg - 3) / T);
                    ArcDash.Add(i < v.BandCount - 1 ? 3 / T : (C - (v.BandCount * seg) + 3) / T);
                }
                ValueText = v.BandLabel;
                break;

            default:
                TrackDash = new DoubleCollection { 2 / T, 3.1 / T };
                ValueText = L.T("no cabo", "wired");
                break;
        }

        ValueBrush = RowItem.R(v.IsLow ? "Level.Alert" : "Text.Primary");
        Tooltip = $"{v.Name}: {ValueText}";
    }

    /// <summary>Anel provisorio do aviso: aparelho lendo (ainda sem linha) ou que acabou de sair (o arco esvazia).</summary>
    public RingItem(Notice n, double lastFraction)
    {
        Key = n.Key;
        Icon = Icons.For(n.Kind);
        RingOpacity = 1;
        DotRing = Brushes.Transparent;
        ArcBrush = RowItem.R("Accent.Text");
        ArcCap = PenLineCap.Round;
        IsPercent = true;
        Fraction = 0;
        From = n.What == NoticeKind.Disconnected ? lastFraction : null;
        IsReading = n.What == NoticeKind.Reading;
        ValueBrush = RowItem.R("Text.Primary");
        Tooltip = n.Name;
    }

    /// <summary>What the open card draws as a battery; null for the temporary ring of a notice.</summary>
    public DeviceRowView? Row { get; }
    public string Key { get; } = "";
    public bool IsPercent { get; }
    /// <summary>No percentual o trilho e' do RingArc, que o apaga antes do fim.</summary>
    public bool ShowTrackEllipse => !IsPercent;
    public double Fraction { get; }
    /// <summary>De onde o arco parte (o valor mostrado antes); null = sem animar.</summary>
    public double? From { get; set; }
    public bool IsReading { get; set; }
    public bool AnimateReading => IsReading && Motion.Enabled;
    public bool Pulse { get; set; }
    public bool HasDashArc => HasArc && !IsPercent;
    public bool RoundCap => ArcCap == PenLineCap.Round;
    public Geometry Icon { get; }
    public bool IsLive { get; }
    public double RingOpacity { get; }
    public Brush DotRing { get; }
    public bool HasArc { get; }
    public DoubleCollection? ArcDash { get; }
    public DoubleCollection? TrackDash { get; }
    public PenLineCap ArcCap { get; }
    public Brush ArcBrush { get; }
    public string ValueText { get; } = "";
    public Brush ValueBrush { get; }
    public string Tooltip { get; }
}
