using System.Globalization;

namespace Jellyfin.Plugin.Crunchyroll.Common;

public static class CrunchyrollUrlLanguageExtension
{
    /// <summary>
    /// Gets the language segment of crunchyroll page urls, e.g. "de" for crunchyroll.com/de/series/...
    /// </summary>
    /// <returns>the language segment; empty for english, because english urls have no language segment</returns>
    public static string GetCrunchyrollUrlLanguage(this CultureInfo language)
    {
        return language.TwoLetterISOLanguageName switch
        {
            "en" => string.Empty,
            //crunchyroll has no "/pt/", only "/pt-br/" and "/pt-pt/"
            "pt" => language.Name == "pt-PT" ? "pt-pt" : "pt-br",
            //"/es/" is latin american spanish
            "es" => language.Name == "es-ES" ? "es-es" : "es",
            _ => language.TwoLetterISOLanguageName
        };
    }
}
