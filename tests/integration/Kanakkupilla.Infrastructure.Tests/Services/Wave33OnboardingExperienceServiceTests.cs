using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave33OnboardingExperienceServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public Wave33OnboardingExperienceServiceTests()
    {
        _tempRoot = Path.Combine(
            Path.GetTempPath(),
            "kanakkupilla-wave33-infra-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void Startup_gate_transitions_persistently_across_first_run_update_and_ready()
    {
        var stateDir = Path.Combine(_tempRoot, "profile-a");
        var v1 = new OnboardingExperienceService(stateDir, appVersion: "0.2.1");

        Assert.Equal(AppStartupRoute.FirstTimeOnboarding, v1.EvaluateStartupRoute(hasWhatsNewContent: true));
        Assert.False(v1.GetSnapshot().HasCompletedOnboarding);

        var completed = v1.CompleteOnboarding(new AppOnboardingCompletionRequest(
            AppBackupProvider.LocalOnly,
            CustomFolderPath: null,
            AppBackupCadence.Daily));

        Assert.True(completed.HasCompletedOnboarding);
        Assert.Equal("0.2.1", completed.LastSeenAppVersion);
        Assert.Equal(AppBackupProvider.LocalOnly, completed.BackupProvider);
        Assert.Equal(AppBackupCadence.Daily, completed.BackupCadence);
        Assert.Equal(AppStartupRoute.WorkspaceReady, v1.EvaluateStartupRoute(hasWhatsNewContent: true));

        // Same version on cold restart -> WorkspaceReady with zero onboarding flash
        var v1Restart = new OnboardingExperienceService(stateDir, appVersion: "0.2.1");
        Assert.Equal(AppStartupRoute.WorkspaceReady, v1Restart.EvaluateStartupRoute(hasWhatsNewContent: true));

        // Version bump -> WhatsNewUpdate once -> WorkspaceReady after dismissal
        var v2Upgrade = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");
        Assert.Equal(AppStartupRoute.WhatsNewUpdate, v2Upgrade.EvaluateStartupRoute(hasWhatsNewContent: true));

        var afterDismiss = v2Upgrade.MarkWhatsNewSeen();
        Assert.Equal("0.2.2", afterDismiss.LastSeenAppVersion);
        Assert.Equal(AppStartupRoute.WorkspaceReady, v2Upgrade.EvaluateStartupRoute(hasWhatsNewContent: true));

        var v2Restart = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");
        Assert.Equal(AppStartupRoute.WorkspaceReady, v2Restart.EvaluateStartupRoute(hasWhatsNewContent: true));
    }

    [Fact]
    public void Backup_destinations_include_all_five_free_options_plus_coming_soon_and_reject_innvt_one()
    {
        var stateDir = Path.Combine(_tempRoot, "profile-b");
        var customDir = Path.Combine(_tempRoot, "custom-drive");
        Directory.CreateDirectory(customDir);
        var service = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");

        var locations = service.DetectBackupLocations();
        Assert.Contains(locations, x => x.Provider == AppBackupProvider.LocalOnly && x.IsAvailableOnDevice);
        Assert.Contains(locations, x => x.Provider == AppBackupProvider.AppleICloudDrive);
        Assert.Contains(locations, x => x.Provider == AppBackupProvider.GoogleDrive);
        Assert.Contains(locations, x => x.Provider == AppBackupProvider.OneDrive);
        Assert.Contains(locations, x => x.Provider == AppBackupProvider.CustomFolder && x.IsAvailableOnDevice);

        var comingSoon = Assert.Single(locations, x => x.Provider == AppBackupProvider.InnvtOneFuture);
        Assert.True(comingSoon.IsComingSoon);
        Assert.False(comingSoon.IsAvailableOnDevice);

        Assert.Throws<ArgumentException>(() => service.CompleteOnboarding(new AppOnboardingCompletionRequest(
            AppBackupProvider.InnvtOneFuture, null, AppBackupCadence.Daily)));
        Assert.Throws<ArgumentException>(() => service.UpdateBackupPreference(
            AppBackupProvider.InnvtOneFuture, null, AppBackupCadence.Weekly));
        Assert.Throws<InvalidOperationException>(() => service.ResolveBackupDirectory(
            AppBackupProvider.InnvtOneFuture));

        var updated = service.UpdateBackupPreference(
            AppBackupProvider.CustomFolder,
            customDir,
            AppBackupCadence.Weekly);
        Assert.Equal(AppBackupProvider.CustomFolder, updated.BackupProvider);
        Assert.Equal(AppBackupCadence.Weekly, updated.BackupCadence);
        Assert.Equal(Path.Combine(Path.GetFullPath(customDir), "Kanakkupilla", "Backups"), updated.ResolvedBackupDirectory);

        var manifestPath = service.WriteEncryptedBackupSidecarManifest(
            customDir,
            AppBackupProvider.CustomFolder,
            AppBackupCadence.Weekly);
        Assert.NotNull(manifestPath);
        Assert.True(File.Exists(manifestPath));

        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath!));
        Assert.Equal("com.kanakkupilla.kanakkupilla", doc.RootElement.GetProperty("applicationId").GetString());
        Assert.Equal("0.2.2", doc.RootElement.GetProperty("appVersion").GetString());
        Assert.True(doc.RootElement.GetProperty("encryptedAtRest").GetBoolean());
    }

    [Fact]
    public void AddInfrastructure_roots_onboarding_state_directory_beside_database_path()
    {
        var dbDir = Path.Combine(_tempRoot, "vault");
        Directory.CreateDirectory(dbDir);
        var dbPath = Path.Combine(dbDir, "kanakkupilla.db");

        var services = new ServiceCollection();
        services.AddInfrastructure(dbPath);
        using var provider = services.BuildServiceProvider();

        var onboarding = provider.GetRequiredService<IOnboardingExperienceService>();
        Assert.Equal(Path.GetFullPath(dbDir), onboarding.StateDirectory);
    }

    [Fact]
    public void ResetForFreshStart_clears_completed_state_and_routes_cold_restart_to_first_time_onboarding()
    {
        var stateDir = Path.Combine(_tempRoot, "profile-reset");
        Directory.CreateDirectory(stateDir);
        var service = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");

        var completed = service.CompleteOnboarding(new AppOnboardingCompletionRequest(
            AppBackupProvider.LocalOnly,
            CustomFolderPath: null,
            AppBackupCadence.Daily));
        Assert.True(completed.HasCompletedOnboarding);
        Assert.Equal(AppStartupRoute.WorkspaceReady, service.EvaluateStartupRoute(hasWhatsNewContent: true));

        var reset = service.ResetForFreshStart();
        Assert.False(reset.HasCompletedOnboarding);
        Assert.Null(reset.LastSeenAppVersion);
        Assert.Equal(AppStartupRoute.FirstTimeOnboarding, service.EvaluateStartupRoute(hasWhatsNewContent: true));

        var coldRestart = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");
        Assert.False(coldRestart.GetSnapshot().HasCompletedOnboarding);
        Assert.Equal(AppStartupRoute.FirstTimeOnboarding, coldRestart.EvaluateStartupRoute(hasWhatsNewContent: true));
    }

    [Fact]
    public void Legacy_terms_version_prefix_forces_first_time_onboarding_across_restarts()
    {
        var stateDir = Path.Combine(_tempRoot, "profile-legacy-terms");
        Directory.CreateDirectory(stateDir);
        var service = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");

        var completedWithLegacyTerms = service.CompleteOnboarding(new AppOnboardingCompletionRequest(
            AppBackupProvider.LocalOnly,
            CustomFolderPath: null,
            AppBackupCadence.Weekly,
            AcceptedTermsVersion: "legacy-0.1.0"));
        Assert.Equal("legacy-0.1.0", completedWithLegacyTerms.AcceptedTermsVersion);

        var coldRestart = new OnboardingExperienceService(stateDir, appVersion: "0.2.2");
        Assert.Equal(AppStartupRoute.FirstTimeOnboarding, coldRestart.EvaluateStartupRoute(hasWhatsNewContent: false));
    }
}
