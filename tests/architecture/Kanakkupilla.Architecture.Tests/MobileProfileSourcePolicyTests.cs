using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class MobileProfileSourcePolicyTests
{
    private const string InstalledIdentifier = "com.kanakkupilla.kanakkupilla";
    private const string DevelopmentIdentifier = "com.kanakkupilla.kanakkupilla.development";
    private const string DebugCondition = "'$(Configuration)' == 'Debug'";
    private const string ReleaseCondition = "'$(Configuration)' == 'Release'";

    [Theory]
    [InlineData("Android")]
    [InlineData("iOS")]
    public void MobileBuildDeclarationsPreserveInstalledIdentityAndDeclareDevelopment(string platform)
    {
        var project = XDocument.Load(RepositoryFiles.FullPath(
            $"src/Kanakkupilla.Platform.{platform}/Kanakkupilla.Platform.{platform}.csproj"));
        var groups = project.Root!.Elements("PropertyGroup").ToArray();
        var defaultIdentity = Assert.Single(groups.Where(group => group.Attribute("Condition") is null)
            .Elements("ApplicationId"));
        Assert.Equal(InstalledIdentifier, defaultIdentity.Value);

        var debug = Assert.Single(groups, group => group.Attribute("Condition")?.Value == DebugCondition);
        var release = Assert.Single(groups, group => group.Attribute("Condition")?.Value == ReleaseCondition);
        Assert.Equal(DevelopmentIdentifier, Assert.Single(debug.Elements("ApplicationId")).Value);
        Assert.Contains("KANAKKUPILLA_MOBILE_DEVELOPMENT", Assert.Single(debug.Elements("DefineConstants")).Value);
        Assert.Contains("KANAKKUPILLA_MOBILE_INSTALLED", Assert.Single(release.Elements("DefineConstants")).Value);
        Assert.Empty(release.Elements("ApplicationId"));
        Assert.Single(project.Descendants("Compile"), item =>
            item.Attribute("Include")?.Value == "../Mobile/CompiledMobileStorageIdentity.cs");
    }

    [Fact]
    public void IosDevelopmentOverridesOnlyBundleIdentifierAndReleasePlistStaysInstalled()
    {
        var project = XDocument.Load(RepositoryFiles.FullPath(
            "src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj"));
        var partial = Assert.Single(project.Descendants("PartialAppManifest"));
        Assert.Equal("Info.Development.plist", partial.Attribute("Include")?.Value);
        Assert.Equal("true", partial.Attribute("Overwrite")?.Value);
        Assert.Equal(DebugCondition, partial.Parent!.Attribute("Condition")?.Value);

        var development = XDocument.Load(RepositoryFiles.FullPath(
            "src/Kanakkupilla.Platform.iOS/Info.Development.plist")).Root!.Element("dict")!;
        Assert.Equal("CFBundleIdentifier", Assert.Single(development.Elements("key")).Value);
        Assert.Equal(DevelopmentIdentifier, Assert.Single(development.Elements("string")).Value);
        Assert.Equal(2, development.Elements().Count());

        var installed = XDocument.Load(RepositoryFiles.FullPath(
            "src/Kanakkupilla.Platform.iOS/Info.plist")).Root!.Element("dict")!;
        var key = Assert.Single(installed.Elements("key"), item => item.Value == "CFBundleIdentifier");
        Assert.Equal(InstalledIdentifier, Assert.IsType<XElement>(key.NextNode).Value);
    }
}
