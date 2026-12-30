using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class PlatformVersionMetadataTests
{
    [Fact]
    public void Shared_version_values_are_valid_for_android_and_apple()
    {
        var sharedProperties = LoadXml("Directory.Build.props");
        var displayVersion = PropertyValue(sharedProperties, "AppDisplayVersion");
        var versionCode = PropertyValue(sharedProperties, "AppVersionCode");

        Assert.Matches(@"^[0-9]+\.[0-9]+\.[0-9]+$", displayVersion);
        Assert.True(long.TryParse(versionCode, out var parsedVersionCode));
        Assert.InRange(parsedVersionCode, 1, 2_100_000_000);
    }

    [Theory]
    [InlineData("src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj")]
    [InlineData("src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj")]
    public void Mobile_hosts_derive_versions_from_shared_properties(string projectPath)
    {
        var project = LoadXml(projectPath);

        Assert.Equal("$(AppDisplayVersion)", PropertyValue(project, "ApplicationDisplayVersion"));
        Assert.Equal("$(AppVersionCode)", PropertyValue(project, "ApplicationVersion"));
    }

    [Fact]
    public void Apple_manifest_does_not_override_shared_versions()
    {
        var manifest = LoadXml("src/Kanakkupilla.Platform.iOS/Info.plist");
        var keys = manifest.Descendants("key").Select(key => key.Value).ToHashSet();

        Assert.DoesNotContain("CFBundleShortVersionString", keys);
        Assert.DoesNotContain("CFBundleVersion", keys);
    }

    private static XDocument LoadXml(string relativePath)
        => RepositoryFiles.LoadXml(relativePath);

    private static string PropertyValue(XDocument document, string propertyName)
    {
        var value = document.Descendants(propertyName).SingleOrDefault()?.Value;
        return Assert.IsType<string>(value);
    }

}
