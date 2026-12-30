using System.Xml.Linq;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class LiteracyLocalizationTests
{
    [Theory]
    [InlineData("emi", "Literacy.Emi")]
    [InlineData("subscriptions", "Literacy.Subscriptions")]
    [InlineData("projection", "Literacy.Projection")]
    [InlineData("setup", "Literacy.Setup")]
    public void KnownGuidance_UsesLocalizedResource(string contentKey, string resourceKey)
    {
        var localization = new RecordingLocalizationService();
        var service = new LocalizedLiteracyContentService(localization);

        var result = service.GetInlineGuidance(contentKey);

        Assert.Equal($"localized:{resourceKey}", result);
        Assert.Equal(resourceKey, localization.LastResourceKey);
    }

    [Fact]
    public void UnknownGuidance_UsesGeneralEducationBoundary()
    {
        var localization = new RecordingLocalizationService();
        var service = new LocalizedLiteracyContentService(localization);

        var result = service.GetInlineGuidance("unknown");

        Assert.Equal("localized:Literacy.Generic", result);
        Assert.Equal("Literacy.Generic", localization.LastResourceKey);
        Assert.Contains("not a recommendation", localization.LastEnglishFallback);
    }

    [Fact]
    public void EverySupportedLanguage_DefinesTheReviewedGuidanceKeys()
    {
        var stringsDirectory = Path.Combine(
            FindRepositoryRoot().FullName,
            "src",
            "Kanakkupilla.UI",
            "Localization");
        var expectedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "Literacy.Emi",
            "Literacy.Subscriptions",
            "Literacy.Projection",
            "Literacy.Setup",
            "Literacy.Generic"
        };
        // Primary language files use Strings.<language>.axaml; modules add another segment.
        var dictionaries = Directory.GetFiles(stringsDirectory, "Strings.*.axaml")
            .Where(path => Path.GetFileName(path).Split('.').Length == 3)
            .ToArray();

        Assert.Equal(12, dictionaries.Length);
        foreach (var path in dictionaries)
        {
            var keys = XDocument.Load(path)
                .Root!
                .Elements()
                .Select(element => element.Attribute(
                    XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);

            Assert.True(
                expectedKeys.IsSubsetOf(keys),
                $"{Path.GetFileName(path)} is missing reviewed literacy strings.");
        }
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "Kanakkupilla.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("Repository root was not found.");
    }

    private sealed class RecordingLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public string LastResourceKey { get; private set; } = string.Empty;
        public string LastEnglishFallback { get; private set; } = string.Empty;

        public string GetString(string key, string englishFallback)
        {
            LastResourceKey = key;
            LastEnglishFallback = englishFallback;
            return $"localized:{key}";
        }

        public void SetLanguage(AppLanguage language)
        {
        }

        public event Action<AppLanguage>? LanguageChanged
        {
            add { }
            remove { }
        }
    }
}
