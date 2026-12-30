using System.Xml.Linq;

namespace Kanakkupilla.Infrastructure.Tests.UI;

public sealed class LocalizationResourceTests
{
    [Fact]
    public void EnglishDictionary_ContainsPhaseOneShellKeys()
    {
        var stringsFolder = FindStringsFolder();
        var englishKeys = ReadEnglishResourceKeys(stringsFolder);

        string[] requiredKeys =
        [
            "Nav.Dashboard",
            "Nav.Plan",
            "Nav.Reports",
            "Nav.Settings",
            "Phase1.Dashboard.Title",
            "Phase1.Plan.Title",
            "Phase1.Reports.Title",
            "Phase1.Settings.Title",
            "Phase1.Setup.Title",
            "Phase1.Alerts.Title",
            "Phase1.AccountDetail.Title",
            "Phase1.Lock.Title",
        ];

        Assert.Empty(requiredKeys.Except(englishKeys).Order());
    }

    [Fact]
    public void NonEnglishDictionaries_OnlyOverrideKnownEnglishResourceKeys()
    {
        var stringsFolder = FindStringsFolder();
        var englishKeys = ReadEnglishResourceKeys(stringsFolder);

        foreach (var file in Directory.EnumerateFiles(stringsFolder, "Strings.*.axaml").Order())
        {
            if (file.EndsWith(".en.axaml", StringComparison.Ordinal))
                continue;

            var keys = ReadResourceKeys(file);
            Assert.Empty(keys.Except(englishKeys).Order());
        }
    }

    [Fact]
    public void StringDictionaries_DoNotContainDuplicateOrBlankEntries()
    {
        var stringsFolder = FindStringsFolder();

        foreach (var file in Directory.EnumerateFiles(stringsFolder, "Strings.*.axaml").Order())
        {
            var entries = ReadResourceEntries(file);
            var duplicateKeys = entries
                .GroupBy(entry => entry.Key)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();
            var blankKeys = entries
                .Where(entry => string.IsNullOrWhiteSpace(entry.Value))
                .Select(entry => entry.Key)
                .ToArray();

            Assert.Empty(duplicateKeys);
            Assert.Empty(blankKeys);
        }
    }

    private static string FindStringsFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Kanakkupilla.UI", "Localization");
            if (Directory.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate src/Kanakkupilla.UI/Localization.");
    }

    private static HashSet<string> ReadEnglishResourceKeys(string stringsFolder)
    {
        var keys = Directory.EnumerateFiles(stringsFolder, "*.en.axaml")
            .Order()
            .SelectMany(ReadResourceEntries)
            .Select(entry => entry.Key)
            .ToArray();

        Assert.NotEmpty(keys);
        Assert.Empty(keys.GroupBy(key => key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .Order());
        return keys.ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> ReadResourceKeys(string path)
        => ReadResourceEntries(path).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyList<(string Key, string Value)> ReadResourceEntries(string path)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var document = XDocument.Load(path);
        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "String")
            .Select(element => (
                Key: element.Attribute(x + "Key")?.Value ?? string.Empty,
                Value: element.Value))
            .ToArray();
    }
}
