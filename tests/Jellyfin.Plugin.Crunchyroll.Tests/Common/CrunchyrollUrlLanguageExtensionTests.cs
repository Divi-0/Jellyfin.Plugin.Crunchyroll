using System.Globalization;
using FluentAssertions;
using Jellyfin.Plugin.Crunchyroll.Common;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Common;

public class CrunchyrollUrlLanguageExtensionTests
{
    [Theory]
    [InlineData("en-US", "")]
    [InlineData("en-GB", "")]
    [InlineData("de-DE", "de")]
    [InlineData("fr-FR", "fr")]
    [InlineData("es-ES", "es-es")]
    [InlineData("es-419", "es")]
    [InlineData("es-MX", "es")]
    [InlineData("pt-BR", "pt-br")]
    [InlineData("pt-PT", "pt-pt")]
    [InlineData("pt-US", "pt-br")]
    public void ReturnsUrlLanguage_WhenCalled_GivenCulture(string cultureName, string expected)
    {
        new CultureInfo(cultureName).GetCrunchyrollUrlLanguage().Should().Be(expected);
    }
}
