using System.Globalization;
using Xunit;
using SmartPrint.Core.Models;
using SmartPrint.Core.Resources;
using SmartPrint.Core.Services;

namespace SmartPrint.Tests;

public class LocalizationTests
{
    [Fact]
    public void DefaultLanguageIsEnglish()
    {
        var service = new LocalizationService();
        service.SetLanguage("en");

        Assert.Equal("Smart Print", Strings.AppTitle);
        Assert.Equal("Add Files", Strings.AddFiles);
    }

    [Fact]
    public void CanSwitchToFrench()
    {
        var service = new LocalizationService();
        service.SetLanguage("fr");

        // This might fail if resources are not correctly embedded or found
        // But let's try.
        Assert.Equal("Ajouter fichiers", Strings.AddFiles);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public void EveryLabelAndEnumValueIsTranslated(string language)
    {
        var resources = new System.Resources.ResourceManager("SmartPrint.Core.Resources.Strings", typeof(Strings).Assembly);
        // French must be complete on its own: no silent fallback to English.
        var culture = language == "en" ? CultureInfo.InvariantCulture : new CultureInfo(language);
        var set = resources.GetResourceSet(culture, true, tryParents: false)!;

        var labels = typeof(Strings).GetProperties().Select(p => p.Name);
        var enums = new[] { typeof(PrintJobStatus), typeof(PrintQuality), typeof(PrintOrientation), typeof(PrintDuplex), typeof(FileType) }
            .SelectMany(t => Enum.GetNames(t).Select(v => $"{t.Name}_{v}"));

        Assert.Empty(labels.Concat(enums).Where(key => string.IsNullOrEmpty(set.GetString(key))));
    }
}
