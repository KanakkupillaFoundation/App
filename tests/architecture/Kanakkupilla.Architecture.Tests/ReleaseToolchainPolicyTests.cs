using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class ReleaseToolchainPolicyTests
{
    [Fact]
    public void Dotnet_sdk_and_workload_set_are_exactly_pinned()
    {
        using var global = ReadJson("global.json");
        var sdk = global.RootElement.GetProperty("sdk");

        var expectedSdkVersion = TryFrameworkVersion("InnvtDotNetSdkVersion") ?? "10.0.401";
        var expectedWorkloadVersion = TryFrameworkVersion("InnvtWorkloadSetVersion") ?? "10.0.405.1";
        Assert.Equal(expectedSdkVersion, sdk.GetProperty("version").GetString());
        Assert.Equal("disable", sdk.GetProperty("rollForward").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());
        Assert.Equal(expectedWorkloadVersion, sdk.GetProperty("workloadVersion").GetString());
        Assert.Equal("$host$", Assert.Single(sdk.GetProperty("paths").EnumerateArray()).GetString());

        var provisioner = RepositoryFiles.Read("scripts/dev/bootstrap-dotnet.sh");
        Assert.Contains(
            "if [[ $# -ne 2 || ${1:-} != --install-dir || ${2:-} != /* ]]; then",
            provisioner,
            StringComparison.Ordinal);
        Assert.Contains(
            "install_directory=\"$2\"",
            provisioner,
            StringComparison.Ordinal);
        Assert.Contains(
            "dotnet=\"$install_directory/dotnet\"",
            provisioner,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$repository_root/.dotnet",
            provisioner,
            StringComparison.Ordinal);

        var coreGate = RepositoryFiles.Read("scripts/quality/check-core.sh");
        Assert.Contains(
            "export DOTNET_EXE=\"${DOTNET_EXE:-$(command -v dotnet)}\"",
            coreGate,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$repository_root/.dotnet",
            coreGate,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Apple_ci_uses_the_machine_readable_release_tuple()
    {
        using var toolchain = ReadJson("eng/apple-toolchain.json");
        var root = toolchain.RootElement;
        var xcode = root.GetProperty("xcode");
        var workflow = RepositoryFiles.Read(".github/workflows/apple-ci.yml");

        Assert.Equal("xcode-27", root.GetProperty("runner").GetString());
        Assert.Equal("27.2", xcode.GetProperty("version").GetString());
        Assert.Equal("27B52", xcode.GetProperty("build").GetString());
        Assert.Equal("24B8118", root.GetProperty("iosSimulatorSdkBuild").GetString());
        Assert.Equal("27.2", root.GetProperty("iosSimulatorRuntimeVersion").GetString());
        Assert.Equal("24B8117", root.GetProperty("iosSimulatorRuntimeBuild").GetString());
        Assert.Equal(
            "com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro",
            root.GetProperty("iosSmokeDeviceType").GetString());
        Assert.Equal("27.2.10029", root.GetProperty("dotnetIosManifest").GetString());
        Assert.Equal("27.2.10029", root.GetProperty("dotnetMacosManifest").GetString());
        Assert.Contains("runs-on: xcode-27", workflow, StringComparison.Ordinal);
        Assert.Contains(
            $"DEVELOPER_DIR: {xcode.GetProperty("developerDirectory").GetString()}",
            workflow,
            StringComparison.Ordinal);
        Assert.Contains("global-json-file: global.json", workflow, StringComparison.Ordinal);
        Assert.Contains("validate-toolchain.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("validate-simulator-app.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("smoke-simulator-app.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("iphone-launch.png", workflow, StringComparison.Ordinal);
        Assert.Contains("build-macos-app.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("validate-macos-app.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("Kanakkupilla.Platform.Apple.csproj", workflow, StringComparison.Ordinal);
        Assert.Contains("--property AotCompileMaxDegreeOfParallelism=1", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("macos-latest", workflow, StringComparison.Ordinal);

        var validator = RepositoryFiles.Read("scripts/release/apple/validate-toolchain.sh");
        Assert.Contains(
            "dotnet=\"${DOTNET:-${DOTNET_EXE:-$(command -v dotnet)}}\"",
            validator,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$repository_root/.dotnet/dotnet",
            validator,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Apple_release_keeps_trim_analysis_enabled_with_method_scoped_runtime_suppressions()
    {
        var project = RepositoryFiles.Read(
            "src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj");
        var suppressions = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.iOS/Trimming/RuntimeWarningSuppressions.xml");
        var runtimeRoots = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.iOS/Trimming/RuntimeRoots.xml");
        var suppressedMethods = suppressions
            .Descendants("method")
            .Select(method => new
            {
                Type = method.Parent?.Attribute("fullname")?.Value,
                Method = method.Attribute("name")?.Value,
                Warning = method.Descendants("argument").Skip(1).FirstOrDefault()?.Value,
            })
            .ToArray();

        Assert.Contains(
            "<SuppressTrimAnalysisWarnings>false</SuppressTrimAnalysisWarnings>",
            project,
            StringComparison.Ordinal);
        Assert.Contains(
            "<AotCompileMaxDegreeOfParallelism>1</AotCompileMaxDegreeOfParallelism>",
            project,
            StringComparison.Ordinal);
        Assert.DoesNotContain("<SuppressTrimAnalysisWarnings>true", project, StringComparison.Ordinal);
        Assert.DoesNotContain("<NoWarn>", project, StringComparison.Ordinal);
        Assert.Contains(
            "<LinkDescription Include=\"Trimming/RuntimeRoots.xml\" />",
            project,
            StringComparison.Ordinal);
        Assert.Collection(
            suppressedMethods,
            suppression =>
            {
                Assert.Equal("Internal.Runtime.InteropServices.ComponentActivator", suppression.Type);
                Assert.Equal("GetFunctionPointer", suppression.Method);
                Assert.Equal("IL2026", suppression.Warning);
            },
            suppression =>
            {
                Assert.Equal("System.Resources.ManifestBasedResourceGroveler", suppression.Type);
                Assert.Equal("CreateResourceSet", suppression.Method);
                Assert.Equal("IL2026", suppression.Warning);
            });

        Assert.Equal(
        [
            "System.Diagnostics.Tracing.EventAttribute",
            "System.Diagnostics.Tracing.EventDataAttribute",
            "System.Diagnostics.Tracing.EventFieldAttribute",
            "System.Diagnostics.Tracing.EventIgnoreAttribute",
            "System.Diagnostics.Tracing.EventSourceAttribute",
            "System.Diagnostics.Tracing.NonEventAttribute",
        ],
            runtimeRoots
                .Descendants("type")
                .Select(type => type.Attribute("fullname")?.Value)
                .OfType<string>()
                .ToArray());
        Assert.All(
            runtimeRoots.Descendants("type"),
            type => Assert.Equal("all", type.Attribute("preserve")?.Value));
    }

    [Fact]
    public void Workflow_actions_are_pinned_to_immutable_commits()
    {
        var workflows = Directory.GetFiles(
            RepositoryFiles.FullPath(".github/workflows"),
            "*.yml",
            SearchOption.TopDirectoryOnly);
        var actionReference = new Regex(
            @"^\s*uses:\s+[^\s@]+@(?<revision>[^\s#]+)",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        Assert.NotEmpty(workflows);
        foreach (var workflow in workflows)
        {
            var source = File.ReadAllText(workflow);
            var matches = actionReference.Matches(source);

            Assert.NotEmpty(matches);
            Assert.DoesNotMatch(@"(?m)^\s*runs-on:\s+\S+-latest\s*$", source);
            Assert.All(
                matches,
                match => Assert.Matches("^[0-9a-f]{40}$", match.Groups["revision"].Value));
        }
    }

    [Fact]
    public void Dependency_update_policy_covers_actions_and_nuget()
    {
        var policy = RepositoryFiles.Read(".github/dependabot.yml");
        var securityPolicy = RepositoryFiles.Read("SECURITY.md");
        var contributing = RepositoryFiles.Read("CONTRIBUTING.md");

        Assert.Contains("package-ecosystem: github-actions", policy, StringComparison.Ordinal);
        Assert.Contains("package-ecosystem: nuget", policy, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(policy, @"^\s+interval:\s+weekly\s*$", RegexOptions.Multiline));
        Assert.Contains("## Response Targets", securityPolicy, StringComparison.Ordinal);
        Assert.Contains("within three business days", securityPolicy, StringComparison.Ordinal);
        Assert.Contains("within 14 days", securityPolicy, StringComparison.Ordinal);
        Assert.Contains("## Dependency Updates", securityPolicy, StringComparison.Ordinal);
        Assert.Contains("scripts/dev/bootstrap-dotnet.sh", contributing, StringComparison.Ordinal);
        Assert.Contains("scripts/quality/check.sh", contributing, StringComparison.Ordinal);
    }

    [Fact]
    public void Security_workflow_covers_history_dependencies_licenses_sbom_and_attestations()
    {
        var workflow = RepositoryFiles.Read(".github/workflows/security.yml");
        var dependencyPolicy = RepositoryFiles.Read(".github/dependency-review-config.yml");
        var releaseProcess = RepositoryFiles.Read("docs/releases/release-process.md");

        Assert.Contains("fetch-depth: 0", workflow, StringComparison.Ordinal);
        Assert.Contains("trufflesecurity/trufflehog@", workflow, StringComparison.Ordinal);
        Assert.Contains("version: 3.95.9", workflow, StringComparison.Ordinal);
        Assert.Contains("--no-verification --results=unknown", workflow, StringComparison.Ordinal);
        Assert.Contains("actions/dependency-review-action@", workflow, StringComparison.Ordinal);
        Assert.Contains("scripts/quality/audit-nuget.py", workflow, StringComparison.Ordinal);
        Assert.Contains("anchore/sbom-action@", workflow, StringComparison.Ordinal);
        Assert.Contains("config: ./.syft.yaml", workflow, StringComparison.Ordinal);
        Assert.Contains("scripts/release/validate-spdx.py", workflow, StringComparison.Ordinal);
        Assert.Contains("scripts/release/generate-checksums.py", workflow, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(workflow, @"uses: actions/attest@"));
        Assert.Contains("github.event.repository.visibility == 'public'", workflow, StringComparison.Ordinal);

        Assert.Contains("fail-on-severity: high", dependencyPolicy, StringComparison.Ordinal);
        Assert.Contains("AGPL-3.0-only", dependencyPolicy, StringComparison.Ordinal);
        Assert.Contains("GPL-3.0-only", dependencyPolicy, StringComparison.Ordinal);
        Assert.Contains("SSPL-1.0", dependencyPolicy, StringComparison.Ordinal);
        Assert.Contains("source-archive evidence does not substitute", releaseProcess, StringComparison.OrdinalIgnoreCase);

        var syft = RepositoryFiles.Read(".syft.yaml");
        Assert.Contains("check-for-app-update: false", syft, StringComparison.Ordinal);
        Assert.Contains("./.git/**", syft, StringComparison.Ordinal);
        Assert.Contains("./.dotnet/**", syft, StringComparison.Ordinal);
    }

    [Fact]
    public void Native_ci_audits_mobile_dependency_graphs()
    {
        var android = RepositoryFiles.Read(".github/workflows/android-ci.yml");
        var apple = RepositoryFiles.Read(".github/workflows/apple-ci.yml");

        Assert.Contains("scripts/quality/audit-nuget.py", android, StringComparison.Ordinal);
        Assert.Contains("Kanakkupilla.Platform.Android.csproj", android, StringComparison.Ordinal);
        Assert.Contains("scripts/quality/audit-nuget.py", apple, StringComparison.Ordinal);
        Assert.Contains("Kanakkupilla.Platform.iOS.csproj", apple, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_metadata_and_android_publication_use_the_committed_shared_version()
    {
        var coreGate = RepositoryFiles.Read("scripts/quality/check-core.sh");
        var publisher = RepositoryFiles.Read(".github/workflows/android-publish.yml");
        var changelog = RepositoryFiles.Read("CHANGELOG.md");

        Assert.Contains("scripts/release/validate-release-metadata.py", coreGate, StringComparison.Ordinal);
        Assert.Contains("validate-release-metadata.py --release", publisher, StringComparison.Ordinal);
        Assert.DoesNotContain("version_name:", publisher, StringComparison.Ordinal);
        Assert.DoesNotContain("VERSION_NAME_INPUT", publisher, StringComparison.Ordinal);
        Assert.Contains(
            "version_code=\"${{ steps.props.outputs.app_version_code }}\"",
            publisher,
            StringComparison.Ordinal);
        Assert.Contains("version_code <= play_highest", publisher, StringComparison.Ordinal);
        Assert.DoesNotContain("play_highest + 1", publisher, StringComparison.Ordinal);
        Assert.Contains(
            "Current development version: `0.2.2` (build `100202000`).",
            changelog,
            StringComparison.Ordinal);
    }

    private static JsonDocument ReadJson(string relativePath)
        => JsonDocument.Parse(RepositoryFiles.Read(relativePath));

    private static string? TryFrameworkVersion(string propertyName)
    {
        var configured = Environment.GetEnvironmentVariable("InnvtFrameworkRoot");
        var root = !string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(configured, RepositoryFiles.Root)
            : Path.GetFullPath(Path.Combine(RepositoryFiles.Root, "../../../Framework"));
        var path = Path.Combine(root, "eng/Versions.props");
        if (!File.Exists(path))
            return null;

        var versions = XDocument.Load(path);
        var property = Assert.Single(versions.Descendants(), value => value.Name.LocalName == propertyName);
        var version = property.Value.Trim();
        Assert.NotEmpty(version);
        return version;
    }
}
