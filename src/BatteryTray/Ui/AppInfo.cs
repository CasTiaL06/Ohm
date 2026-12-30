namespace BatteryTray.Ui;

/// <summary>
/// Nome que aparece para o usuario ("Ohm", identidade de 26/10/2026):
/// trocar aqui troca em todo lugar visivel. Exe, pasta de dados, autostart e
/// mutex tambem viraram "Ohm" (AppPaths e Autostart migram o "BatteryTray"
/// antigo); so os namespaces do codigo continuam BatteryTray.
///
/// Canal de teste (`-p:JouleChannel=teste`, ver tools/release.ps1): outro
/// app de verdade -- Id, pasta, mutex e autostart proprios, entao roda ao lado
/// do main -- e diferente a olho: nome "Ohm Teste", violeta no lugar do
/// amarelo e um ponto violeta no icone da bandeja.
/// </summary>
public static class AppInfo
{
#if JOULE_TESTE
    public static readonly bool IsTest = true;
    public const string Name = "Ohm Test";
    /// <summary>Pasta de dados, mutex, evento e valor do autostart.</summary>
    public const string Id = "OhmTest";
    public const string DataFolderName = "Ohm Desktop Test";
    private const string Channel = "teste";
#else
    public static readonly bool IsTest = false;
    public const string Name = "Ohm";
    public const string Id = "Ohm";
    public const string DataFolderName = "Ohm";
    private const string Channel = "main";
#endif

#if OHM_PORTABLE
    /// <summary>Portable build: Data folder next to the exe, no updater, own autostart entry. Set at build time, not by file name.</summary>
    public static readonly bool IsPortable = true;
    public const string AutostartValueName = Id + "Portable";
#else
    public static readonly bool IsPortable = false;
    public const string AutostartValueName = Id;
#endif

    /// <summary>
    /// De onde o atualizador baixa (Velopack). O main, do GitHub Releases do
    /// repositorio oficial (item 4, 2026-11-12); o Teste continua so neste PC, na
    /// pasta escrita pelo tools/release.ps1, que passa o caminho na compilacao
    /// (JouleTestFeed). O --selftest do diag confere os dois.
    /// </summary>
#if JOULE_TESTE
    public static readonly string UpdateFeed = TestFeedOrEmpty(typeof(AppInfo).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "JouleTestFeed")?.Value);
#else
    public static readonly string UpdateFeed = Repository.Length > 0 ? "https://" + Repository : "";
#endif

    /// <summary>O Teste so aceita uma pasta local terminada em releases\teste: nada de internet nem de rede. Vazio = sem atualizador.</summary>
    public static string TestFeedOrEmpty(string? feed) =>
        feed is { Length: > 2 } && feed[1] == ':' && Path.IsPathRooted(feed) && !feed.Contains("://")
        && feed.TrimEnd('\\').EndsWith(@"\releases\teste", StringComparison.OrdinalIgnoreCase) ? feed : "";

    /// <summary>
    /// Onde o "Mandar meu aparelho" abre o relato.
    /// shortcut: aponta para o repositorio privado de hoje (so o dono abre); troca para o publico no item 3 da fila.
    /// </summary>
    public static string Repository => RepositoryOrEmpty(typeof(AppInfo).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "OhmRepository")?.Value);

    /// <summary>Only "github.com/owner/name" is accepted: no scheme, no extra path, no other host. Anything else = no repository.</summary>
    public static string RepositoryOrEmpty(string? value) =>
        value is not null && System.Text.RegularExpressions.Regex.IsMatch(value, @"^github\.com/[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9._-]+$") ? value : "";
    public static bool HasRepository => Repository.Length > 0;
    public static string NewIssueUrl => HasRepository ? "https://" + Repository + "/issues/new" : "";
    public static string IssuesUrl => HasRepository ? "https://" + Repository + "/issues" : "";

    /// <summary>Versao do Fonts/Geist-SemiBold.ttf (tabela name); trocar junto com o arquivo.</summary>
    public const string GeistVersion = "1.900";

    /// <summary>
    /// Link de apoio (Stripe) da tela depois de atualizar. Vazio esconde o botao e a frase do cafe.
    /// So aceita https://buy.stripe.com/ (--selftest do diag).
    /// </summary>
    public const string SupportUrl = "";

    /// <summary>E-mail de contato do projeto, público. Vazio esconde o caminho por e-mail.</summary>
    public const string ContactEmail = "";

    /// <summary>release.yml marks every 0.x version as a pre-release, so a 0.x Ohm has to look at those too. From 1.0 on: stable ones only.</summary>
    public static bool IsBeta => IsBetaVersion(Version);
    public static bool IsBetaVersion(string version) => version.StartsWith("0.", StringComparison.Ordinal);

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
}
