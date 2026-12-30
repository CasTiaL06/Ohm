using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BatteryTray.Ui;

/// <summary>
/// Duas familias de janela:
///  - Vidro tingido: transparencia por pixel (WPF AllowsTransparency), a
///    pelicula e os cantos desenhados pelo app. E' o que o TintedGlass do
///    Windhawk vira com "Efeitos de transparencia" desligado -- pelicula
///    preta sem blur -- e funciona com a opcao ligada ou nao. Medido aqui
///    (2026-10-11): com ela desligada, nem o Acrylic do DWM nem o accent
///    policy desfocam; os dois viram cor solida.
///  - Sistema / Solido: janela com moldura, Mica (ou nada) do DWM, que tambem
///    arredonda em 8 px e da a sombra do Windows.
///  - Vidro com desfoque (so com a transparencia ligada): continua por pixel,
///    com uma janela de fundo borrado por baixo (BlurUnderlay). O Acrylic do
///    DWM e o accent policy (2026-11-10) sairam no mesmo dia: o tom escuro fixo
///    do Acrylic somado a pelicula deixava o vidro preto, e a regiao do GDI
///    serrilhava os cantos do widget.
/// </summary>
internal static class Native
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWA_BORDER_COLOR = 34;

    private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_NONE = 1;
    private const int DWMSBT_MAINWINDOW = 2;      // Mica

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_SYSMENU = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    private const int WM_NCACTIVATE = 0x0086;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    /// <summary>Windows 11 rounded corners for a window that is not WPF; older versions ignore it.</summary>
    public static void RoundCorners(IntPtr hwnd)
    {
        int round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    /// <summary>
    /// Material da janela COM moldura (Sistema e Solido); o vidro tingido nao
    /// passa por aqui. Chame de novo quando o tema mudar.
    /// </summary>
    public static void ApplyBackdrop(Window window, Appearance appearance, bool dark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();

        int round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        int darkFlag = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkFlag, sizeof(int));

        // Sistema usa a borda do Windows; Solido, a do token.
        int border = unchecked((int)(appearance switch
        {
            Appearance.System => DWMWA_COLOR_DEFAULT,
            _ => dark ? 0x002E2E2Eu : 0x00E0E0E0u, // COLORREF 0x00BBGGRR (cinzas: igual nos dois sentidos)
        }));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

        int backdrop = appearance switch { Appearance.System => DWMSBT_MAINWINDOW, _ => DWMSBT_NONE };
        bool see = backdrop != DWMSBT_NONE;
        // O material aparece onde o WPF nao pinta: fundo transparente e a
        // moldura do DWM estendida pela janela inteira.
        var source = HwndSource.FromHwnd(hwnd);
        if (source?.CompositionTarget is not null)
            source.CompositionTarget.BackgroundColor = see ? Colors.Transparent : Colors.Black;

        var margins = see ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
    }

    /// <summary>
    /// O DWM so pinta Acrylic/Mica na janela que ele acha ativa; inativa, cai
    /// para a cor solida de reserva. O painel perde o foco ao abrir pela
    /// bandeja em alguns casos e o widget nunca tem foco -- os dois ficariam
    /// opacos. Responder WM_NCACTIVATE sempre como "ativa" mantem o vidro. Nao
    /// mexe no foco de verdade: o Deactivated do WPF vem de WM_ACTIVATE.
    /// </summary>
    public static void KeepBackdropActive(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg != WM_NCACTIVATE) return IntPtr.Zero;
            handled = true;
            return DefWindowProc(h, msg, new IntPtr(1), lParam);
        });
        SendMessage(hwnd, WM_NCACTIVATE, new IntPtr(1), IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id, Flags, CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    /// <summary>
    /// Notificacao do icone da bandeja SEM o som do Windows (NIIF_NOSOUND), para
    /// o Ohm tocar o dele. O NotifyIcon do WinForms nao expoe essa opcao: a
    /// janela e o id dele saem por reflexao. Falhou = false, e quem chama usa o
    /// ShowBalloonTip normal. O clique continua chegando ao BalloonTipClicked.
    /// </summary>
    public static bool ShowSilentBalloon(System.Windows.Forms.NotifyIcon icon, string title, string text, bool warning)
    {
        try
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var fields = typeof(System.Windows.Forms.NotifyIcon).GetFields(F);
            var window = fields.Select(f => f.GetValue(icon)).OfType<System.Windows.Forms.NativeWindow>().FirstOrDefault();
            var idField = fields.FirstOrDefault(f => f.FieldType == typeof(uint) && f.Name.Contains("id", StringComparison.OrdinalIgnoreCase));
            if (window is null || window.Handle == IntPtr.Zero || idField is null) return false;

            var data = new NotifyIconData
            {
                Size = Marshal.SizeOf<NotifyIconData>(),
                Window = window.Handle,
                Id = (uint)idField.GetValue(icon)!,
                Flags = 0x10, // NIF_INFO
                Tip = "",
                Info = text.Length > 255 ? text[..255] : text,
                InfoTitle = title.Length > 63 ? title[..63] : title,
                InfoFlags = (warning ? 2u : 1u) | 0x10u, // NIIF_WARNING/NIIF_INFO | NIIF_NOSOUND
                TimeoutOrVersion = 8000,
            };
            return Shell_NotifyIcon(1, ref data); // NIM_MODIFY
        }
        catch (Exception ex)
        {
            Core.Log.Error("BalaoSemSom", ex);
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public int Flags; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32 { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    /// <summary>Algum botao do mouse apertado agora, em qualquer janela.</summary>
    public static bool AnyMouseButtonDown() =>
        GetAsyncKeyState(0x01) < 0 || GetAsyncKeyState(0x02) < 0 || GetAsyncKeyState(0x04) < 0; // esquerdo, direito, meio
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point32 point, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    private const int MONITOR_DEFAULTTONEAREST = 2;

    // Tudo abaixo em pixels fisicos: o app e' PerMonitorV2, e os DIPs do WPF
    // mudam de tamanho ao cruzar monitores de escala diferente.

    public static (int X, int Y) CursorPos() => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    public static PixelRect WindowRect(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        return hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom) : default;
    }

    public static void MoveWindowTo(Window window, int x, int y)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero) SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Posicao e tamanho de uma vez, em pixels.</summary>
    public static void PlaceWindow(Window window, PixelRect r)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero) SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    internal static (bool Valid, bool Visible, int Cloak, bool BehindShell, int CloakResult) TaskbarWindowHealth(IntPtr hwnd, IntPtr shell)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return default;
        bool behind = false;
        IntPtr next = hwnd;
        for (int i = 0; shell != IntPtr.Zero && i < 256; i++)
        {
            next = GetWindow(next, 3); // GW_HWNDPREV
            if (next == IntPtr.Zero) break;
            if (next == shell) { behind = true; break; }
        }
        int result = DwmGetWindowAttribute(hwnd, 14, out int cloak, sizeof(int));
        return (true, IsWindowVisible(hwnd), cloak, behind, result);
    }

    internal static int ExcludeTaskbarWindowFromPeek(IntPtr hwnd)
    {
        int exclude = 1;
        return DwmSetWindowAttribute(hwnd, 12, ref exclude, sizeof(int)); // DWMWA_EXCLUDED_FROM_PEEK
    }

    internal static (IntPtr Handle, string Class) ForegroundIdentity()
    {
        IntPtr hwnd = GetForegroundWindow();
        return (hwnd, WindowClass(hwnd));
    }

    private static string WindowClass(IntPtr hwnd)
    {
        var name = new System.Text.StringBuilder(128);
        if (hwnd != IntPtr.Zero) GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    // ForegroundStaging: seen right before XamlExplorerHostIslandWindow (Task View) in a real Windows 11 log.
    internal static bool IsTaskbarShellTransition(string name) => name is "MultitaskingViewFrame" or "TaskSwitcherWnd" or
        "TaskListThumbnailWnd" or "XamlExplorerHostIslandWindow" or "ForegroundStaging";

    /// <summary>
    /// A mouse button is held while the taskbar, its hidden-icons menu or the window Explorer shows for a dragged icon is
    /// in front (class names from a real Windows 11 log). That is a tray icon being dragged, or a plain press on one.
    /// </summary>
    internal static bool TrayIconHeld() => AnyMouseButtonDown() && IsTrayDragSurface(ForegroundIdentity().Class);

    internal static bool IsTrayDragSurface(string name) =>
        name is "Shell_TrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "XamlWindow";

    /// <summary>True when <paramref name="candidate"/> is above <paramref name="hwnd"/> in the z-order (GW_HWNDPREV walk; bands included).</summary>
    internal static bool IsAbove(IntPtr candidate, IntPtr hwnd)
    {
        IntPtr next = hwnd;
        for (int i = 0; candidate != IntPtr.Zero && hwnd != IntPtr.Zero && i < 512; i++)
        {
            next = GetWindow(next, 3); // GW_HWNDPREV
            if (next == IntPtr.Zero) return false;
            if (next == candidate) return true;
        }
        return false;
    }

    internal static bool TaskbarPreviewOverlaps(IntPtr hwnd, PixelRect bounds)
    {
        IntPtr next = hwnd;
        for (int i = 0; i < 256; i++)
        {
            next = GetWindow(next, 3);
            if (next == IntPtr.Zero) break;
            if (!IsWindowVisible(next) || !GetWindowRect(next, out var rect) ||
                rect.Left >= bounds.Right || rect.Right <= bounds.Left || rect.Top >= bounds.Bottom || rect.Bottom <= bounds.Top)
                continue;
            if (IsTaskbarShellTransition(WindowClass(next))) return true;
        }
        return false;
    }

    internal static bool RecoverTaskbarDesktop(IntPtr hwnd, IntPtr shell)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == hwnd || foreground == shell ||
            DwmGetWindowAttribute(foreground, 14, out int foregroundCloak, sizeof(int)) != 0 || foregroundCloak != 0)
            return false;
        object? instance = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"));
            if (type is null || (instance = Activator.CreateInstance(type)) is not IVirtualDesktopManager manager) return false;
            if (manager.IsWindowOnCurrentVirtualDesktop(hwnd, out bool alreadyCurrent) != 0 || alreadyCurrent ||
                manager.IsWindowOnCurrentVirtualDesktop(foreground, out bool foregroundCurrent) != 0 || !foregroundCurrent ||
                manager.GetWindowDesktopId(foreground, out Guid desktop) != 0 || desktop == Guid.Empty) return false;
            return manager.MoveWindowToDesktop(hwnd, ref desktop) == 0;
        }
        catch (COMException) { return false; }
        finally { if (instance is not null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance); }
    }

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool current);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid desktop);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid desktop);
    }

    internal static int PlaceTaskbarWindow(IntPtr hwnd, PixelRect bounds, bool reveal, bool raise)
    {
        const uint showWindow = 0x0040;
        uint flags = SWP_NOACTIVATE | (raise ? 0 : SWP_NOZORDER) | (reveal ? showWindow : 0);
        return SetWindowPos(hwnd, raise ? new IntPtr(-1) : IntPtr.Zero, bounds.Left, bounds.Top,
            bounds.Width, bounds.Height, flags) ? 0 : Math.Max(1, Marshal.GetLastWin32Error());
    }

    /// <summary>
    /// The taskbar strip and the edge widget have no button to bring them back, so when another program or Windows
    /// minimizes them ("minimize all"), they were gone for minutes (seen 2026-12-30). Undone at once, without activation.
    /// </summary>
    internal static void KeepFromMinimizing(Window window, Action restored)
    {
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState != WindowState.Minimized) return;
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() =>
            {
                if (window.WindowState != WindowState.Minimized) return;
                if (!window.IsVisible) { window.WindowState = WindowState.Normal; return; }
                if (!RestoreIfMinimized(new WindowInteropHelper(window).Handle)) return;
                Core.Log.Write($"{window.GetType().Name} was minimized by another program; restored. Foreground class={ForegroundIdentity().Class}.");
                restored();
            }));
        };
    }

    /// <summary>True when the window was minimized. SetWindowPos alone moves only the small minimized box.</summary>
    internal static bool RestoreIfMinimized(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsIconic(hwnd)) return false;
        ShowWindow(hwnd, 4);   // SW_SHOWNOACTIVATE
        return true;
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);

    /// <summary>Z-order only: back to the top of the topmost band. No move, no resize, no activation.</summary>
    /// <param name="quiet">Do not ask the window first (SWP_NOSENDCHANGING): from another thread that question would wait for a busy UI thread.</param>
    internal static int RaiseTaskbarWindow(IntPtr hwnd, bool quiet = false)
    {
        const uint noMove = 0x0002, noSendChanging = 0x0400;
        return SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, noMove | SWP_NOSIZE | SWP_NOACTIVATE | (quiet ? noSendChanging : 0)) ? 0 : Math.Max(1, Marshal.GetLastWin32Error());
    }

    internal delegate void WinEventProc(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time);

    /// <summary>Documented out-of-context WinEvent hook for "foreground window changed" only (EVENT_SYSTEM_FOREGROUND). Not injected into any process.</summary>
    internal static IntPtr HookForegroundChanges(WinEventProc callback) =>
        SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, callback, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);

    /// <summary>
    /// WinEvent hooks limited to the taskbar's own process and thread: object shown/hidden and cloaked/uncloaked.
    /// A fullscreen app hides the taskbar; these events say so at once instead of waiting for the next look.
    /// Rare events (a few per fullscreen change), and the callback ignores anything not about the taskbar window.
    /// </summary>
    internal static IntPtr[] HookWindowVisibility(IntPtr window, WinEventProc callback)
    {
        int thread = GetWindowThreadProcessId(window, out int pid);
        if (thread == 0 || pid == 0) return [];
        var hooks = new List<IntPtr>();
        foreach (var (min, max) in new[] { (0x8002u, 0x8003u), (0x8017u, 0x8018u) })   // SHOW..HIDE, CLOAKED..UNCLOAKED
        {
            IntPtr hook = SetWinEventHook(min, max, IntPtr.Zero, callback, (uint)pid, (uint)thread, 0);
            if (hook != IntPtr.Zero) hooks.Add(hook);
        }
        return hooks.ToArray();
    }

    internal static int ProcessOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int pid);
        return pid;
    }

    /// <summary>One WinEvent, only from the process that owns <paramref name="window"/>. Out of context, nothing injected.</summary>
    internal static IntPtr HookProcessEvents(IntPtr window, uint eventId, WinEventProc callback)
    {
        GetWindowThreadProcessId(window, out int pid);
        return pid == 0 ? IntPtr.Zero : SetWinEventHook(eventId, eventId, IntPtr.Zero, callback, (uint)pid, 0, 0);
    }

    internal static PixelRect WindowRect(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom) : default;

    internal static void Unhook(IntPtr hook) { if (hook != IntPtr.Zero) UnhookWinEvent(hook); }

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);


    /// <summary>Monitor sob um ponto: nome do dispositivo e area de trabalho.</summary>
    public static (string Device, PixelRect Work) MonitorAt(int x, int y) =>
        Describe(MonitorFromPoint(new Point32 { X = x, Y = y }, MONITOR_DEFAULTTONEAREST));

    public static PixelRect PrimaryWorkArea()
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea;
        return area is { } r ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom) : WorkAreaOf(null);
    }

    /// <summary>Area de trabalho do monitor pelo nome; se ele sumiu (desplugado), o principal.</summary>
    public static PixelRect WorkAreaOf(string? device)
    {
        PixelRect? found = null;
        if (!string.IsNullOrEmpty(device))
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
            {
                var d = Describe(m);
                if (string.Equals(d.Device, device, StringComparison.OrdinalIgnoreCase)) { found = d.Work; return false; }
                return true;
            }, IntPtr.Zero);
        }
        return found ?? Describe(MonitorFromPoint(new Point32(), 1 /* PRIMARY */)).Work;
    }

    private static (string Device, PixelRect Work) Describe(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>(), Device = "" };
        if (!GetMonitorInfoEx(monitor, ref info)) return ("", default);
        return (info.Device ?? "", new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom));
    }

    /// <summary>
    /// A janela da frente cobre o monitor inteiro (jogo, video em tela cheia,
    /// apresentacao)? O widget se esconde para nao ficar por cima. Area de
    /// trabalho e barra de tarefas nao contam.
    /// </summary>
    /// <param name="onSameMonitorAs">So conta se for no monitor desta janela (jogo numa tela, widget na outra fica).</param>
    public static bool ForegroundIsFullscreen(Window? onSameMonitorAs = null) => ForegroundFullscreenState(onSameMonitorAs, false).Fullscreen;

    /// <summary>The same decision, with a short explanation (class name and rectangles only, never a title) when <paramref name="wantDetail"/>.</summary>
    public static (bool Fullscreen, string Detail) ForegroundFullscreenState(Window? onSameMonitorAs, bool wantDetail) =>
        ForegroundFullscreenState(onSameMonitorAs is null ? IntPtr.Zero : new WindowInteropHelper(onSameMonitorAs).Handle, wantDetail);

    /// <summary>For any thread: takes the window handle instead of the WPF window.</summary>
    /// <remarks>
    /// The window in front is not the whole answer: a small window clicked over a fullscreen video takes the foreground while
    /// the video still covers everything (seen 2026-12-24). With <paramref name="mine"/>, the last fullscreen window seen on
    /// that monitor keeps counting for as long as it still covers the monitor and is above the taskbar.
    /// </remarks>
    internal static (bool Fullscreen, string Detail) ForegroundFullscreenState(IntPtr mine, bool wantDetail)
    {
        var state = FrontWindowState(mine, wantDetail);
        if (state.Fullscreen || mine == IntPtr.Zero) return state;
        var last = (IntPtr)Volatile.Read(ref _lastFullscreen);
        if (last == IntPtr.Zero) return state;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        IntPtr monitor = MonitorFromWindow(mine, MONITOR_DEFAULTTONEAREST), taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST) != monitor || !GetMonitorInfo(monitor, ref info) ||
            !CoversTaskbar(last, taskbar, new PixelRect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom)))
            return state;
        return (true, wantDetail ? $"{state.Detail}; class={WindowClass(last)} behind it still covers the monitor and the taskbar" : "");
    }

    /// <summary>A visible window that takes clicks, covers <paramref name="area"/> and is above <paramref name="taskbar"/>. Leaving
    /// it with Alt+Tab, the taskbar or by minimising it ends at least one of these.</summary>
    internal static bool CoversTaskbar(IntPtr window, IntPtr taskbar, PixelRect area) =>
        IsWindow(window) && IsWindowVisible(window) && GetWindowRect(window, out var r)
        && Core.FullscreenRule.Covers(r.Left, r.Top, r.Right, r.Bottom, area.Left, area.Top, area.Right, area.Bottom)
        && DwmGetWindowAttribute(window, 14, out int cloak, sizeof(int)) == 0 && cloak == 0
        && (GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) == 0
        && IsAbove(window, taskbar);

    private static long _lastFullscreen;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] private static extern IntPtr FindWindow(string className, string? title);

    private static (bool Fullscreen, string Detail) FrontWindowState(IntPtr mine, bool wantDetail)
    {
        string Note(string text) => wantDetail ? text : "";
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return (false, Note("no foreground window"));
        // During a screenshot the answer is about the program that was in front before it: a video stays fullscreen, a
        // normal window stays normal.
        if (CoversItsMonitor(fg) && Core.CaptureTools.Contains(ProcessNameOf(fg)))
        {
            fg = (IntPtr)Volatile.Read(ref _frontBeforeCapture);
            if (fg == IntPtr.Zero || !IsWindow(fg)) return (false, Note("a screenshot is being taken"));
        }
        else Volatile.Write(ref _frontBeforeCapture, fg.ToInt64());

        GetWindowThreadProcessId(fg, out int pid);
        if (pid == Environment.ProcessId) return (false, Note("foreground is Ohm itself"));

        var cls = new System.Text.StringBuilder(64);
        GetClassName(fg, cls, cls.Capacity);
        string name = cls.ToString();
        if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return (false, Note($"foreground is the desktop or taskbar ({name})"));

        if (!GetWindowRect(fg, out var r)) return (false, Note("window rectangle unavailable"));
        IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (mine != IntPtr.Zero && MonitorFromWindow(mine, MONITOR_DEFAULTTONEAREST) != monitor) return (false, Note($"foreground class={name} is on another monitor"));

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return (false, Note("monitor information unavailable"));

        bool covers = Core.FullscreenRule.Covers(r.Left, r.Top, r.Right, r.Bottom,
            info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
        // Start, search and Task View cover the monitor too, but are never a video or game to stay hidden for afterwards.
        if (covers && mine != IntPtr.Zero && name != "Windows.UI.Core.CoreWindow" && !IsTaskbarShellTransition(name))
            Volatile.Write(ref _lastFullscreen, fg.ToInt64());
        return (covers, wantDetail
            ? $"foreground class={name} rect={r.Left},{r.Top},{r.Right},{r.Bottom} monitor={info.Monitor.Left},{info.Monitor.Top},{info.Monitor.Right},{info.Monitor.Bottom}"
            : "");
    }

    private static long _frontBeforeCapture;
    private static Tuple<int, string>? _processName;   // the last one asked about; the name is only needed for windows that cover a monitor

    private static string ProcessNameOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int pid);
        if (Volatile.Read(ref _processName) is { } known && known.Item1 == pid) return known.Item2;
        string name = "";
        try { using var process = System.Diagnostics.Process.GetProcessById(pid); name = process.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        Volatile.Write(ref _processName, Tuple.Create(pid, name));
        return name;
    }

    private static bool CoversItsMonitor(IntPtr window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetWindowRect(window, out var r) && GetMonitorInfo(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), ref info) &&
            Core.FullscreenRule.Covers(r.Left, r.Top, r.Right, r.Bottom, info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    public static bool NotificationsQuiet() =>
        SHQueryUserNotificationState(out int state) == 0 && state is 1 or 4 or 6;

    /// <summary>Fora da barra de tarefas e do Alt+Tab; opcionalmente sem roubar o foco e sem pegar clique.</summary>
    public static void MakeToolWindow(Window window, bool noActivate = false, bool clickThrough = false)
    {
        IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        if (clickThrough) ex |= WS_EX_TRANSPARENT;
        else ex &= ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

        // Sem menu de sistema o DWM nao desenha o "x" na moldura de vidro.
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & ~WS_SYSMENU;
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier { public int Size; public IntPtr Hwnd; public uint Id; public Guid Item; }

    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier id, out Rect rect);

    /// <summary>
    /// Onde o icone da bandeja esta na barra de tarefas, em pixels; nulo se o
    /// Windows nao disser ou se ele estiver escondido na setinha (o retangulo
    /// cai dentro da area de trabalho, onde a barra nao esta). O NotifyIcon do
    /// WinForms nao expoe janela e id: lidos por reflexao, com fallback nulo.
    /// </summary>
    public static PixelRect? TrayIconRect(System.Windows.Forms.NotifyIcon icon, bool includeOverflow = false)
    {
        try
        {
            var fields = typeof(System.Windows.Forms.NotifyIcon).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var window = fields.Select(f => f.GetValue(icon)).OfType<System.Windows.Forms.NativeWindow>().FirstOrDefault();
            var idField = fields.FirstOrDefault(f => f.Name.TrimStart('_').Equals("id", StringComparison.OrdinalIgnoreCase));
            if (window is null || window.Handle == IntPtr.Zero || idField is null) return null;

            var nid = new NotifyIconIdentifier
            {
                Size = Marshal.SizeOf<NotifyIconIdentifier>(),
                Hwnd = window.Handle,
                Id = Convert.ToUInt32(idField.GetValue(icon)),
            };
            if (Shell_NotifyIconGetRect(ref nid, out var r) != 0 || r.Right <= r.Left || r.Bottom <= r.Top) return null;
            if (includeOverflow) return new PixelRect(r.Left, r.Top, r.Right, r.Bottom);

            var work = MonitorAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2).Work;
            int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
            bool insideWork = cx > work.Left && cx < work.Right && cy > work.Top && cy < work.Bottom;
            return insideWork ? null : new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
        }
        catch (Exception ex) { Core.Log.Error("TrayIconRect", ex); return null; }
    }
}
