using System.Globalization;
using System.Text.RegularExpressions;

namespace BatteryTray.Core;

/// <summary>
/// Idioma da interface: portugues, ingles, frances, espanhol, russo, turco ou chines tradicional.
/// Decidido ao abrir o app; trocar nas Configuracoes vale ao reabrir.
/// O log continua em portugues (e' para quem mantem o projeto, nao para quem usa).
/// </summary>
public static class L
{
    public static string Code { get; private set; } = "pt";
    public static bool En => Code == "en";
    public static bool Ru => Code == "ru";

    /// <summary>"auto" segue o idioma do Windows; os demais usam ingles.</summary>
    public static string Resolve(string? choice) =>
        choice switch
        {
            "pt" or "en" or "fr" or "es" or "ru" or "tr" or "zh-TW" => choice,
            _ => CultureInfo.CurrentUICulture.Name.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)
                 || CultureInfo.CurrentUICulture.Name.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)
                 || CultureInfo.CurrentUICulture.Name.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)
                 || CultureInfo.CurrentUICulture.Name.Equals("zh-MO", StringComparison.OrdinalIgnoreCase)
                ? "zh-TW"
                : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
                {
                    "pt" => "pt",
                    "fr" => "fr",
                    "es" => "es",
                    "ru" => "ru",
                    "tr" => "tr",
                    _ => "en",
                },
        };

    public static void Set(string? choice) => Code = Resolve(choice);

    private static readonly Regex DisplayName = new(@"(?<![/\w])(?:Joule|VoltHalo)(?![/\w])", RegexOptions.CultureInvariant);

    public static string T(string pt, string en)
    {
        var translated = Code switch
        {
            // The same text twice means that the code has it in English only.
            "pt" => pt == en ? Portuguese.Of(en) : pt,
            "fr" => French.Of(en),
            "es" => Spanish.Of(en),
            "ru" => RussianTranslations.Translate(en),
            "tr" => Turkish.Of(en),
            "zh-TW" => TraditionalChinese.Of(en),
            _ => en,
        };
        return translated.Contains("Joule", StringComparison.Ordinal) || translated.Contains("VoltHalo", StringComparison.Ordinal)
            ? DisplayName.Replace(translated, Ui.AppInfo.Name) : translated;
    }

    /// <summary>Plural simples: um / varios.</summary>
    public static string N(int n, string ptOne, string ptMany, string enOne, string enMany) =>
        Ru ? RussianTranslations.Count(n, enOne, enMany) : n == 1 ? T(ptOne, enOne) : T(ptMany, enMany);
}
