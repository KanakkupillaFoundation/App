using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class DesktopReleasePolicyTests
{
    [Fact]
    public void Desktop_host_is_a_gui_app_with_all_supported_runtime_identifiers()
    {
        var project = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj");

        Assert.Contains("WinExe", PropertyValues(project, "OutputType"));
        Assert.Contains("Exe", PropertyValues(project, "OutputType"));
        Assert.Equal("Kanakkupilla", PropertyValue(project, "AssemblyName"));
        Assert.Equal("AppLocal", PropertyValue(project, "AppHostDotNetSearch"));
        Assert.Contains(
            "osx-arm64;osx-x64",
            PropertyValues(project, "RuntimeIdentifiers"));
        Assert.Contains(
            "win-arm64;win-x64",
            PropertyValues(project, "RuntimeIdentifiers"));
        Assert.Contains("net10.0-macos", PropertyValues(project, "TargetFramework"));
        Assert.Contains(
            "net10.0-windows10.0.19041.0",
            PropertyValues(project, "TargetFramework"));
        Assert.Equal(
            @"..\..\packaging\windows\Kanakkupilla.ico",
            PropertyValue(project, "ApplicationIcon"));
        Assert.Contains(
            @"..\..\packaging\windows\app.manifest",
            PropertyValues(project, "ApplicationManifest"));
    }

    [Fact]
    public void Macos_bundle_policy_requires_versioned_signed_native_layout()
    {
        var info = RepositoryFiles.LoadXml("packaging/macos/Info.plist");
        var entitlements = RepositoryFiles.Read("packaging/macos/Kanakkupilla.entitlements");
        var build = RepositoryFiles.Read("scripts/release/desktop/build-macos-app.sh");
        var validate = RepositoryFiles.Read("scripts/release/desktop/validate-macos-app.sh");

        Assert.Equal(
            "com.kanakkupilla.kanakkupilla",
            PlistValue(info, "CFBundleIdentifier"));
        Assert.Equal("APPL", PlistValue(info, "CFBundlePackageType"));
        Assert.Equal("14.0", PlistValue(info, "LSMinimumSystemVersion"));
        Assert.Contains("com.apple.security.cs.allow-jit", entitlements, StringComparison.Ordinal);
        Assert.DoesNotContain("com.apple.security.app-sandbox", entitlements, StringComparison.Ordinal);

        Assert.Contains("macos_directory=\"$contents_directory/MacOS\"", build, StringComparison.Ordinal);
        Assert.Contains("resources_directory=\"$contents_directory/Resources\"", build, StringComparison.Ordinal);
        Assert.Contains("scripts/build/framework-sdk-phase.py\" build", build, StringComparison.Ordinal);
        Assert.Contains("--property DesktopPlatform=macos", build, StringComparison.Ordinal);
        Assert.Contains("--property \"DesktopRuntimeIdentifier=$runtime_identifier\"", build, StringComparison.Ordinal);
        Assert.Contains("scripts/sdk-build-output.py", build, StringComparison.Ordinal);
        Assert.Contains("--require-property DesktopPlatform=macos", build, StringComparison.Ordinal);
        Assert.Contains("--require-property \"DesktopRuntimeIdentifier=$runtime_identifier\"", build, StringComparison.Ordinal);
        Assert.Contains("Contents/MonoBundle", validate, StringComparison.Ordinal);
        Assert.Contains("--options runtime --timestamp", build, StringComparison.Ordinal);
        Assert.Contains("libinnvt_profile_darwin.dylib", build, StringComparison.Ordinal);
        Assert.Contains("codesign --verify --strict", build, StringComparison.Ordinal);
        Assert.Contains("codesign --verify --deep --strict", validate, StringComparison.Ordinal);
        Assert.Contains("profile-native-manifest.json", validate, StringComparison.Ordinal);
        Assert.Contains("libinnvt_profile_darwin.dylib", validate, StringComparison.Ordinal);
        Assert.Contains("Developer ID executable is missing hardened runtime", validate, StringComparison.Ordinal);
    }

    [Fact]
    public void Macos_bundle_stages_and_preserves_verified_darwin_profile_native_supplier()
    {
        var desktopProject = RepositoryFiles.Read(
            "src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj");
        var stagePosition = desktopProject.IndexOf("<InnvtStageProfileDarwinNative", StringComparison.Ordinal);
        var importPosition = desktopProject.IndexOf("Profile.Native.targets", StringComparison.Ordinal);

        Assert.True(stagePosition >= 0, "Desktop host must opt in to InnvtStageProfileDarwinNative for macOS.");
        Assert.True(importPosition > stagePosition, "InnvtStageProfileDarwinNative must be configured before importing Profile.Native.targets.");
        Assert.Contains("<PublishFolderType>PluginLibrary</PublishFolderType>", desktopProject, StringComparison.Ordinal);
        Assert.Contains("<PublishFolderType>Assembly</PublishFolderType>", desktopProject, StringComparison.Ordinal);
        Assert.Contains("<NoSymbolStrip>true</NoSymbolStrip>", desktopProject, StringComparison.Ordinal);
        Assert.Contains("<_NativeStripItems Remove=\"@(_NativeStripItems)\"", desktopProject, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_manifests_require_standard_user_dpi_aware_desktop_execution()
    {
        var executableManifest = RepositoryFiles.LoadXml("packaging/windows/app.manifest");
        var packageManifest = RepositoryFiles.LoadXml("packaging/windows/Package.appxmanifest");

        Assert.Equal(
            "asInvoker",
            executableManifest.Descendants()
                .Single(element => element.Name.LocalName == "requestedExecutionLevel")
                .Attribute("level")?.Value);
        Assert.Equal(
            "false",
            executableManifest.Descendants()
                .Single(element => element.Name.LocalName == "requestedExecutionLevel")
                .Attribute("uiAccess")?.Value);
        Assert.Contains(
            "PerMonitorV2",
            executableManifest.Descendants()
                .Single(element => element.Name.LocalName == "dpiAwareness")
                .Value,
            StringComparison.Ordinal);
        Assert.Equal(
            "true",
            executableManifest.Descendants()
                .Single(element => element.Name.LocalName == "longPathAware")
                .Value);

        var application = packageManifest.Descendants()
            .Single(element => element.Name.LocalName == "Application");
        Assert.Equal("packagedClassicApp", AttributeValue(application, "RuntimeBehavior"));
        Assert.Equal("mediumIL", AttributeValue(application, "TrustLevel"));
        Assert.Contains(
            packageManifest.Descendants(),
            element => element.Name.LocalName == "ToastNotificationActivation");
        Assert.Contains(
            packageManifest.Descendants(),
            element => element.Name.LocalName == "ComServer");
        Assert.Equal(
            ["runFullTrust"],
            packageManifest.Descendants()
                .Where(element => element.Name.LocalName == "Capability")
                .Select(element => element.Attribute("Name")?.Value)
                .OfType<string>()
                .ToArray());
    }

    [Fact]
    public void Desktop_release_scripts_build_self_contained_validated_artifacts()
    {
        var macBuild = RepositoryFiles.Read("scripts/release/desktop/build-macos-app.sh");
        var windowsBuild = RepositoryFiles.Read("scripts/release/desktop/build-windows-payload.sh");
        var windowsBuildPowerShell = RepositoryFiles.Read(
            "scripts/release/desktop/build-windows-payload.ps1");
        var windowsValidate = RepositoryFiles.Read("scripts/release/desktop/validate-windows-payload.sh");
        var msix = RepositoryFiles.Read("scripts/release/desktop/build-msix.ps1");
        var workflow = RepositoryFiles.Read(".github/workflows/windows-desktop-ci.yml");

        Assert.Contains("net10.0-macos", macBuild, StringComparison.Ordinal);
        Assert.Contains("Windows App SDK native build tools", windowsBuild, StringComparison.Ordinal);
        Assert.Contains("--self-contained true", windowsBuildPowerShell, StringComparison.Ordinal);
        Assert.Contains("-p:DesktopPlatform=windows", windowsBuildPowerShell, StringComparison.Ordinal);
        Assert.Contains("-p:WindowsAppSDKSelfContained=true", windowsBuildPowerShell, StringComparison.Ordinal);
        Assert.Contains("-p:DebugSymbols=false", windowsBuildPowerShell, StringComparison.Ordinal);
        Assert.Contains("-p:DebugType=None", windowsBuildPowerShell, StringComparison.Ordinal);
        Assert.Contains("SelectSingleNode('/Project/PropertyGroup/AppDisplayVersion')", windowsBuildPowerShell, StringComparison.Ordinal);

        Assert.Contains("expected_architecture='Aarch64'", windowsValidate, StringComparison.Ordinal);
        Assert.Contains("expected_architecture='x86-64'", windowsValidate, StringComparison.Ordinal);
        Assert.Contains("expected a %s GUI executable", windowsValidate, StringComparison.Ordinal);
        Assert.Contains("Windows SDK tool was not found", msix, StringComparison.Ordinal);
        Assert.Contains("makeappx.exe", msix, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("signtool.exe", msix, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MSIX validation unpack failed", msix, StringComparison.Ordinal);
        Assert.Contains("SelectSingleNode('/Project/PropertyGroup/AppDisplayVersion')", msix, StringComparison.Ordinal);
        Assert.Contains("runs-on: windows-2025", workflow, StringComparison.Ordinal);
        Assert.Contains("win-arm64", workflow, StringComparison.Ordinal);
        Assert.Contains("win-x64", workflow, StringComparison.Ordinal);
        Assert.Contains("build-windows-payload.ps1", workflow, StringComparison.Ordinal);
        Assert.Contains("build-msix.ps1", workflow, StringComparison.Ordinal);
    }

    private static string PropertyValue(XDocument document, string propertyName)
    {
        var value = document.Descendants(propertyName).FirstOrDefault()?.Value;
        return Assert.IsType<string>(value);
    }

    private static IReadOnlyCollection<string> PropertyValues(
        XDocument document,
        string propertyName)
        => document.Descendants(propertyName).Select(element => element.Value).ToArray();

    private static string PlistValue(XDocument document, string key)
    {
        var keyElement = document.Descendants("key").Single(element => element.Value == key);
        return keyElement.ElementsAfterSelf().First().Value;
    }

    private static string? AttributeValue(XElement element, string localName)
        => element.Attributes().Single(attribute => attribute.Name.LocalName == localName).Value;
}
