using BatteryTray.Core;
using BatteryTray.Ui;

namespace BatteryTray;

internal static class Program
{
    private const string MutexName = @"Local\" + AppInfo.Id + ".SingleInstance";
    private const string ShowEventName = @"Local\" + AppInfo.Id + ".ShowPanel";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--taskbar-layout-scan", ..])
        {
            var worker = new Thread(() =>
            {
                try { TaskbarIndicatorWindow.RunLayoutScan(args); }
                catch { Environment.ExitCode = 1; }
            });
            worker.Start();
            worker.Join();
            return;
        }

        // Velopack primeiro: o instalador e o desinstalador chamam o exe com
        // argumentos proprios, e este Run trata e sai antes de abrir qualquer coisa.
        // A instalacao NAO liga o autostart: so o usuario liga, nas configuracoes.
        Velopack.VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>
            {
                Autostart.Set(false);
                CloseOtherInstances(); // o desinstalador nao fecha o app aberto: o exe em uso ficava para tras
                // The data folder stays. Without this, the next installation would take that forced close for a crash and open in recovery mode.
                try { File.Delete(Path.Combine(AppPaths.DataDir, "running")); } catch { }
            })
            .Run();

        bool startedByWindows = args.Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirstInstance);
        // "Reabrir agora" (troca de idioma): a instancia velha ainda esta saindo; espera ela soltar.
        if (!isFirstInstance && args.Contains("--restart"))
        {
            try { isFirstInstance = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { isFirstInstance = true; }
        }
        if (!isFirstInstance)
        {
            // Ja existe uma instancia: pede para ela abrir o painel e sai.
            // Aberta pelo Windows (autostart duplicado), so sai: no login nada abre.
            if (startedByWindows) return;
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowEventName, out var existing))
                {
                    using (existing) existing.Set();
                }
            }
            catch { }
            return;
        }

        AppPaths.EnsureDir();
        if (AppInfo.IsPortable && AppPaths.WriteProblem(AppPaths.DataDir) is { } writeProblem)
        {
            L.Set(null);
            string message = L.Code == "tr"
                ? $"Ohm Portable şu klasöre yazamıyor:\n{AppPaths.DataDir}\n\nNeden: {writeProblem}\n\nKlasörü yazılabilir bir konuma (örneğin Masaüstü) taşıyıp yeniden açın."
                : L.T($"O Ohm Portable não consegue gravar em:\n{AppPaths.DataDir}\n\nMotivo: {writeProblem}\n\nMova a pasta para um local gravável (por exemplo, a Área de Trabalho) e abra de novo.", $"Ohm Portable cannot write to:\n{AppPaths.DataDir}\n\nReason: {writeProblem}\n\nMove the folder to a writable location (for example the Desktop) and open it again.");
            System.Windows.MessageBox.Show(message, AppInfo.Name, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        // Draw without the graphics card. Every time the displays change, WPF connects to the card again, and the AMD
        // driver kept about 130 KB of its own settings each time (measured 2026-12-26 in a program without Ohm): 100 MB in
        // a night with a flickering monitor. For windows this small it also saves about 80 MB from the start.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("DispatcherUnhandledException", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Log.Error("UnhandledException", ex);
        };

        var settings = Settings.Load();
        var strip = settings.TaskbarIndicator;
        Log.Write($"Taskbar startup: enabled={strip.Enabled}, placement={strip.Placement}, diagnostics={strip.PlacementDiagnostics}, " +
            $"settingsFile={(File.Exists(AppPaths.SettingsFile) ? "present" : "missing")}, version={typeof(Program).Assembly.GetName().Version}, " +
            $"os={Environment.OSVersion.Version}, channel={AppInfo.Name}, portable={AppInfo.IsPortable}, data={AppPaths.DataDir}.");
        L.Set(settings.Language); // antes de qualquer texto da interface
        var cache = ReadingCache.Load();
        var registry = ProviderRegistry.CreateDefault();
        var service = new ReadingService(registry, cache, settings);

        // --demo [variante]: painel com os dados do design, sem ler hardware.
        int demoAt = Array.FindIndex(args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        string? demo = demoAt < 0 ? null : demoAt + 1 < args.Length ? args[demoAt + 1].ToLowerInvariant() : "";
        string? runMarker = demo is null ? Path.Combine(AppPaths.DataDir, "running") : null;
        bool safeStartup = args.Contains("--safe-start", StringComparer.OrdinalIgnoreCase);
        if (runMarker is not null)
        {
            try
            {
                safeStartup |= File.Exists(runMarker);
                File.WriteAllText(runMarker, Environment.ProcessId.ToString());
            }
            catch (Exception ex) { Log.Error("RunMarker.Start", ex); }

            // Ends that skip the code after app.Run() are still clean ends: an update restarts through
            // Environment.Exit, and Windows may stop the process right after the session-end message.
            // A crash or a kill reaches neither, so the next start still opens in recovery mode.
            AppDomain.CurrentDomain.ProcessExit += (_, _) => { ClearRunMarker(runMarker); cache.SaveIfChanged(); };
            app.SessionEnding += (_, _) => { ClearRunMarker(runMarker); cache.SaveIfChanged(); };
        }

        using var controller = new TrayController(settings, service, startedByWindows, demo, safeStartup);

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var registration = new WaitHandleRegistration(showEvent, controller);

        app.Run();
        if (runMarker is not null) ClearRunMarker(runMarker);

        GC.KeepAlive(mutex);
    }

    private static void ClearRunMarker(string path)
    {
        // Only our own: after "reopen now" the next instance may already have written its marker.
        try { if (File.Exists(path) && File.ReadAllText(path) == Environment.ProcessId.ToString()) File.Delete(path); }
        catch (Exception ex) { Log.Error("RunMarker.Stop", ex); }
    }

    private static void CloseOtherInstances()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(self.ProcessName))
        {
            using (p)
            {
                if (p.Id == self.Id) continue;
                try { p.Kill(); p.WaitForExit(5000); } catch (Exception ex) { Log.Error("Desinstalar", ex); }
            }
        }
    }

    /// <summary>
    /// Escuta o pedido "abrir painel" vindo de uma segunda instancia. Isto nao
    /// e' polling de dispositivo: e' so um evento do Windows entre processos.
    /// </summary>
    private sealed class WaitHandleRegistration : IDisposable
    {
        private readonly RegisteredWaitHandle _handle;

        public WaitHandleRegistration(WaitHandle waitHandle, TrayController context)
        {
            _handle = ThreadPool.RegisterWaitForSingleObject(
                waitHandle,
                (_, _) =>
                {
                    try { context.ShowPanelFromAnyThread(); }
                    catch (Exception ex) { Log.Error("ShowPanelRequest", ex); }
                },
                state: null,
                millisecondsTimeOutInterval: -1,
                executeOnlyOnce: false);
        }

        public void Dispose() => _handle.Unregister(null);
    }
}
