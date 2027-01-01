// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Text.Json;

namespace Kanakkupilla.Architecture.Tests;

public sealed class Wave32SovereignAndMultiAbiPolicyTests
{
    [Fact]
    public void OpenCore_self_hosting_bundle_and_plans_exist_without_private_server_dependencies()
    {
        string[] bundleFiles =
        [
            "packaging/self-host/README.md",
            "packaging/self-host/capabilities.sample.json",
            "packaging/self-host/Caddyfile.example",
            "packaging/self-host/nginx.conf.example",
            "packaging/self-host/docker-compose.selfhost.yml",
        ];

        foreach (var relativePath in bundleFiles)
        {
            Assert.True(File.Exists(RepositoryFiles.FullPath(relativePath)), $"Missing self-host bundle file: {relativePath}");
            var text = RepositoryFiles.Read(relativePath);
            Assert.DoesNotContain("Kanakkupilla.Server", text, StringComparison.Ordinal);
            Assert.DoesNotContain("BEGIN PRIVATE KEY", text, StringComparison.Ordinal);
            Assert.DoesNotContain("/Users/", text, StringComparison.Ordinal);
        }

        using var capabilities = JsonDocument.Parse(RepositoryFiles.Read("packaging/self-host/capabilities.sample.json"));
        Assert.Equal(1, capabilities.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.Equal("ready", capabilities.RootElement.GetProperty("gatewayStatus").GetString());
        Assert.Equal(0, capabilities.RootElement.GetProperty("capabilities").GetArrayLength());

        var planDoc = RepositoryFiles.Read("docs/architecture/self-hosting-and-open-core-plan-v1.md");
        var contractDoc = RepositoryFiles.Read("docs/contracts/gateway-capabilities-v1.md");
        Assert.Contains("packaging/self-host/README.md", planDoc, StringComparison.Ordinal);
        Assert.Contains("api/v1/capabilities", contractDoc, StringComparison.Ordinal);
    }

    [Fact]
    public void Wave21_parity_controls_and_sovereign_baseline_are_integrated_across_views()
    {
        var sovereignView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Sovereign/SovereignBaselineView.axaml");
        var settingsView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Settings/SettingsView.axaml");
        var reportsView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Reports/ReportsView.axaml");
        var gatewayView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Gateway/GatewayConnectionSettingsView.axaml");
        var importView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Statements/StatementImportView.axaml");
        var assistantView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/LocalAssistant/LocalAssistantView.axaml");

        Assert.Contains("<views:SovereignBaselineView", settingsView, StringComparison.Ordinal);
        Assert.Contains("<shared:DialogSurface", sovereignView, StringComparison.Ordinal);
        Assert.Contains("<shared:ResponsiveTable", sovereignView, StringComparison.Ordinal);
        Assert.Contains("<shared:CopyActionButton", sovereignView, StringComparison.Ordinal);
        Assert.Contains("<shared:StatusTag", sovereignView, StringComparison.Ordinal);
        Assert.Contains("Classes=\"code\"", sovereignView, StringComparison.Ordinal);

        Assert.Contains("<shared:ResponsiveTable", reportsView, StringComparison.Ordinal);
        Assert.Contains("<shared:MenuContentSurface", reportsView, StringComparison.Ordinal);
        Assert.Contains("<shared:CopyActionButton", reportsView, StringComparison.Ordinal);

        Assert.Contains("Classes=\"code\"", gatewayView, StringComparison.Ordinal);
        Assert.Contains("Classes=\"code\"", importView, StringComparison.Ordinal);
        Assert.Contains("<shared:CopyActionButton", assistantView, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_multi_abi_packaging_targets_both_arm64_and_x64()
    {
        var sdkPhase = RepositoryFiles.Read("scripts/build/framework-sdk-phase.py");
        Assert.Contains("[\"android-arm64\", \"android-x64\"]", sdkPhase, StringComparison.Ordinal);

        var targets = RepositoryFiles.Read("eng/Kanakkupilla.SdkBuildArtifacts.targets");
        Assert.Contains("android-development", targets, StringComparison.Ordinal);
        Assert.Contains("android-ci", targets, StringComparison.Ordinal);
        Assert.Contains("android-signed-aab", targets, StringComparison.Ordinal);

        var frameworkRoot = TryResolveFrameworkRoot();
        if (frameworkRoot is null)
            return;

        var sdkArtifacts = File.ReadAllText(Path.Combine(frameworkRoot, "eng/SdkBuildArtifacts.targets"));
        Assert.Contains("android-arm64;android-x64", sdkArtifacts, StringComparison.Ordinal);

        var sqlCipher = File.ReadAllText(Path.Combine(frameworkRoot, "eng/SqlCipher.Native.targets"));
        Assert.Contains("arm64-v8a", sqlCipher, StringComparison.Ordinal);
        Assert.Contains("x86_64", sqlCipher, StringComparison.Ordinal);

        var avaMobile = File.ReadAllText(Path.Combine(frameworkRoot, "eng/Ava.Native.Mobile.targets"));
        Assert.Contains("android-arm64", avaMobile, StringComparison.Ordinal);
        Assert.Contains("android-x64", avaMobile, StringComparison.Ordinal);

        var profile = File.ReadAllText(Path.Combine(frameworkRoot, "eng/Profile.Native.targets"));
        Assert.Contains("android-arm64", profile, StringComparison.Ordinal);
        Assert.Contains("android-x64", profile, StringComparison.Ordinal);
    }

    [Fact]
    public void Wave24_lockstep_and_host_adoptions_match_canonical_public_source()
    {
        using var publicSourcePolicy = JsonDocument.Parse(RepositoryFiles.Read("scripts/public-source.json"));
        var frameworkControlSha = publicSourcePolicy.RootElement.GetProperty("frameworkControlSha256").GetString();
        Assert.Equal("d7d7c075873939f8dcb6bb31c3f641dc49f3ac8b0cf9da6373ea6e75def3812c", frameworkControlSha);

        var agendaView = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Agenda/UnifiedAgendaView.axaml");
        Assert.Contains("CalendarHostConfiguration.Default", agendaView, StringComparison.Ordinal);

        var androidNotifications = RepositoryFiles.Read("src/Kanakkupilla.Platform.Android/Services/AndroidLocalNotificationService.cs");
        Assert.Contains("DefaultAndroidNotificationColdAdmissionSupplier", androidNotifications, StringComparison.Ordinal);

        var frameworkRoot = TryResolveFrameworkRoot();
        if (frameworkRoot is null)
            return;

        var frameworkPublicSourceBytes = File.ReadAllBytes(Path.Combine(frameworkRoot, "eng/PublicSource.json"));
        var actualFrameworkSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(frameworkPublicSourceBytes));
        Assert.Equal(frameworkControlSha, actualFrameworkSha);
    }

    private static string? TryResolveFrameworkRoot()
    {
        var configured = Environment.GetEnvironmentVariable("InnvtFrameworkRoot");
        var sibling = Path.GetFullPath(Path.Combine(RepositoryFiles.Root, "../../../Framework"));

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var resolved = Path.GetFullPath(configured, RepositoryFiles.Root);
            if (Directory.Exists(resolved))
                return resolved;
        }

        return File.Exists(Path.Combine(sibling, "eng/Innvt.ConsumerMode.props")) ? sibling : null;
    }
}
