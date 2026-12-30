using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class ProjectReferenceRulesTests
{
    [Fact]
    public void Domain_has_no_project_references()
    {
        var refs = ProjectReferences("src/Kanakkupilla.Domain/Kanakkupilla.Domain.csproj");

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "Innvt.Framework.Calendar.Core",
        };
        Assert.All(refs, reference => Assert.Contains(reference, allowed));
    }

    [Fact]
    public void Application_depends_only_on_domain_and_portable_framework_contracts()
    {
        var refs = ProjectReferences("src/Kanakkupilla.Application/Kanakkupilla.Application.csproj");

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "Kanakkupilla.Domain",
            "Innvt.Framework.Abstractions",
            "Innvt.Framework.Calendar.Core",
            "Innvt.Framework.AI.Abstractions",
            "Innvt.Framework.Contracts",
            "Innvt.Framework.Contracts.Crypto",
        };
        Assert.All(refs, reference => Assert.Contains(reference, allowed));
    }

    [Fact]
    public void Infrastructure_does_not_reference_ui_or_platform_hosts()
    {
        var refs = ProjectReferences("src/Kanakkupilla.Infrastructure/Kanakkupilla.Infrastructure.csproj");

        Assert.DoesNotContain("Kanakkupilla.UI", refs);
        Assert.DoesNotContain(refs, reference => reference.StartsWith("Kanakkupilla.Platform.", StringComparison.Ordinal));
    }

    [Fact]
    public void Ui_does_not_reference_infrastructure_or_platform_hosts()
    {
        var refs = ProjectReferences("src/Kanakkupilla.UI/Kanakkupilla.UI.csproj");

        Assert.DoesNotContain("Kanakkupilla.Infrastructure", refs);
        Assert.DoesNotContain(refs, reference => reference.StartsWith("Kanakkupilla.Platform.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj", "Innvt.Framework.Platform.Android")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj", "Innvt.Framework.Platform.iOS")]
    [InlineData("src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj", "Innvt.Framework.Platform.Desktop")]
    public void Platform_hosts_reference_shared_app_layers_and_matching_framework_adapter_only(
        string projectPath, string expectedAdapter)
    {
        var refs = ProjectReferences(projectPath);

        Assert.Contains(expectedAdapter, refs);
        Assert.True(PlatformHostReferencesAreAllowed(projectPath, refs));
    }

    [Theory]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj", "Innvt.Framework.Platform.iOS")]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj", "Innvt.Framework.Platform.Desktop")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj", "Innvt.Framework.Platform.Android")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj", "Innvt.Framework.Platform.Desktop")]
    [InlineData("src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj", "Innvt.Framework.Platform.Android")]
    [InlineData("src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj", "Innvt.Framework.Platform.iOS")]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj", "Innvt.Framework.Core")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj", "Innvt.Framework.Abstractions")]
    [InlineData("src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj", "Innvt.Framework.UI.Chat")]
    public void Platform_policy_rejects_foreign_framework_reference_added_to_actual_project(
        string projectPath, string forbiddenReference)
    {
        var actual = ProjectReferences(projectPath);

        Assert.True(PlatformHostReferencesAreAllowed(projectPath, actual));
        Assert.False(PlatformHostReferencesAreAllowed(
            projectPath, actual.Append(forbiddenReference).ToArray()));
    }

    [Theory]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj", "Innvt.Framework.Platform.Android")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj", "Innvt.Framework.Platform.iOS")]
    [InlineData("src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj", "Innvt.Framework.Platform.Desktop")]
    public void Platform_policy_requires_matching_adapter_in_actual_project(
        string projectPath, string requiredAdapter)
    {
        var actual = ProjectReferences(projectPath);

        Assert.True(PlatformHostReferencesAreAllowed(projectPath, actual));
        Assert.False(PlatformHostReferencesAreAllowed(
            projectPath, actual.Where(reference => reference != requiredAdapter).ToArray()));
    }

    [Fact]
    public void Apple_native_adapter_depends_only_on_application_contracts()
    {
        var refs = ProjectReferences(
            "src/Kanakkupilla.Platform.Apple/Kanakkupilla.Platform.Apple.csproj");

        Assert.Equal(["Kanakkupilla.Application"], refs);
    }

    private static bool PlatformHostReferencesAreAllowed(
        string projectPath, IReadOnlyCollection<string> references)
    {
        var matchingAdapter = ProjectNameFromReference(projectPath) switch
        {
            "Kanakkupilla.Platform.Android" => "Innvt.Framework.Platform.Android",
            "Kanakkupilla.Platform.iOS" => "Innvt.Framework.Platform.iOS",
            "Kanakkupilla.Platform.Desktop" => "Innvt.Framework.Platform.Desktop",
            _ => throw new InvalidOperationException("Unexpected platform host"),
        };
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "Kanakkupilla.UI",
            "Kanakkupilla.Application",
            "Kanakkupilla.Infrastructure",
            "Kanakkupilla.Domain",
            "Kanakkupilla.Platform.Apple",
            matchingAdapter,
        };
        if (matchingAdapter == "Innvt.Framework.Platform.Desktop")
        {
            allowed.Add("Innvt.Framework.Avalonia.Desktop");
            allowed.Add("Innvt.Framework.Profile.Desktop");
        }

        return references.Contains(matchingAdapter, StringComparer.Ordinal)
            && references.All(allowed.Contains);
    }

    private static IReadOnlyCollection<string> ProjectReferences(string relativeProjectPath)
    {
        var fullPath = RepositoryFiles.FullPath(relativeProjectPath);
        var document = XDocument.Load(fullPath);

        return document
            .Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => ProjectNameFromReference(value!))
            .ToArray();
    }

    private static string ProjectNameFromReference(string reference)
    {
        var normalized = reference.Replace('\\', '/');
        return Path.GetFileNameWithoutExtension(normalized);
    }

}
