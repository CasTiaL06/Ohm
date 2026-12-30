namespace BatteryTray.Core;

public static class AppPaths
{
    public const string TestDirKey = "Ohm.TestDataDir";
    public static string DataDir { get; } = ResolveDataDir();

    /// <summary>
    /// Resolve a pasta de dados garantindo um caminho ABSOLUTO.
    ///
    /// GetFolderPath(LocalApplicationData) pode devolver string vazia em alguns
    /// contextos de lancamento; nesse caso Path.Combine devolveria "Joule",
    /// relativo, e o app gravaria log e cache dentro do diretorio de trabalho de
    /// quem o abriu -- funcionando, mas em silencio, num lugar inesperado.
    /// Nunca foi observado nesta maquina; e' blindagem, e o caminho resolvido
    /// vai para o log na linha "App iniciado" para nunca ficar ambiguo.
    /// </summary>
    private static string ResolveDataDir()
    {
        // Set only from inside the process, by the UI smoke test, before anything reads this property.
        if (AppContext.GetData(TestDirKey) is string testDir) return Path.GetFullPath(testDir);
        if (Ui.AppInfo.IsPortable) return PortableDir(Environment.ProcessPath);
        string? local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(local))
            local = Environment.GetEnvironmentVariable("LOCALAPPDATA");

        if (string.IsNullOrWhiteSpace(local))
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
                local = Path.Combine(profile, "AppData", "Local");
        }

        if (string.IsNullOrWhiteSpace(local))
            local = Path.GetTempPath();

        string dir = Path.GetFullPath(Path.Combine(local, Ui.AppInfo.DataFolderName));
        if (!Ui.AppInfo.IsTest && !Directory.Exists(dir))
            CopyPreviousProfile(local, dir);
        return dir;
    }

    /// <summary>Portable data: a "Data" folder next to the exe. Never touches the installed profile.</summary>
    internal static string PortableDir(string? processPath)
    {
        string? exeDir = string.IsNullOrWhiteSpace(processPath) ? null : Path.GetDirectoryName(processPath);
        return Path.GetFullPath(Path.Combine(string.IsNullOrWhiteSpace(exeDir) ? AppContext.BaseDirectory : exeDir, "Data"));
    }

    /// <summary>Null when the folder can be created and written; otherwise the reason.</summary>
    internal static string? WriteProblem(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return ex.Message;
        }
    }

    internal static void CopyPreviousProfile(string local, string destination)
    {
        foreach (string name in new[] { "settings.json", "state.json" })
        {
            string target = Path.Combine(destination, name);
            if (File.Exists(target)) continue;
            foreach (var oldProfile in new[] { "VoltHalo Desktop", "Joule" })
            {
                string source = Path.Combine(local, oldProfile, name);
                if (!File.Exists(source)) continue;
                try
                {
                    Directory.CreateDirectory(destination);
                    if (name == "settings.json")
                    {
                        // An older profile can supply preferences, but only an
                        // opt-in saved in the current profile enables the strip.
                        var profile = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(source));
                        if (profile is not System.Text.Json.Nodes.JsonObject settings) continue;
                        if (settings["taskbarIndicator"] is System.Text.Json.Nodes.JsonObject strip)
                            strip.Remove("TaskbarStripEnabled");
                        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
                        System.Text.Json.JsonSerializer.Serialize(output, settings);
                    }
                    else File.Copy(source, target, overwrite: false);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    System.Diagnostics.Debug.WriteLine(error);
                }
                break;
            }
        }
    }

    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LogFile => Path.Combine(DataDir, "ohm.log");

    /// <summary>Where a file that cannot be read is kept: settings.json becomes settings.unreadable-20261224-160300.json.</summary>
    internal static string Aside(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");

    public static void EnsureDir()
    {
        try { Directory.CreateDirectory(DataDir); } catch { }
    }

    /// <summary>
    /// Grava num .tmp e troca de uma vez: queda de energia no meio deixa o
    /// arquivo velho inteiro, nunca um JSON pela metade (que o Load trocaria
    /// pelo padrao, perdendo a configuracao em silencio).
    /// </summary>
    public static void WriteAtomic(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
