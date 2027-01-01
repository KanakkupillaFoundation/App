namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Deterministic 3-state startup route evaluated before mounting onboarding or workspace UI.
/// </summary>
public enum AppStartupRoute
{
    WorkspaceReady = 0,
    FirstTimeOnboarding = 1,
    WhatsNewUpdate = 2,
}

/// <summary>
/// Encrypted local and user-cloud backup destinations matching the shared Wave 33 backup contract.
/// </summary>
public enum AppBackupProvider
{
    LocalOnly = 0,
    AppleICloudDrive = 1,
    GoogleDrive = 2,
    OneDrive = 3,
    CustomFolder = 4,
    InnvtOneFuture = 5,
}

/// <summary>
/// Backup frequency preference stored alongside the user's selected encrypted backup destination.
/// </summary>
public enum AppBackupCadence
{
    Manual = 0,
    Daily = 1,
    Weekly = 2,
}

/// <summary>
/// Platform-neutral backup destination option returned to onboarding and settings screens.
/// </summary>
public sealed record AppBackupDestinationOption(
    AppBackupProvider Provider,
    string DisplayName,
    string Subtitle,
    string? ResolvedDirectoryPath,
    bool IsAvailableOnDevice,
    bool IsComingSoon = false);

/// <summary>
/// Snapshot of persisted Wave 33 onboarding, agreement, and backup destination preferences.
/// </summary>
public sealed record AppOnboardingSnapshot(
    bool HasCompletedOnboarding,
    string? LastSeenAppVersion,
    string? AcceptedTermsVersion,
    DateTimeOffset? TermsAcceptedUtc,
    AppBackupProvider BackupProvider,
    string? BackupCustomPath,
    string? ResolvedBackupDirectory,
    AppBackupCadence BackupCadence,
    IReadOnlyList<AppBackupDestinationOption> DetectedLocations);

/// <summary>
/// Completion payload captured when the user explicitly finishes first-run onboarding.
/// </summary>
public sealed record AppOnboardingCompletionRequest(
    AppBackupProvider BackupProvider,
    string? CustomFolderPath,
    AppBackupCadence BackupCadence,
    string? AcceptedTermsVersion = null);

/// <summary>
/// Owns persistent first-run onboarding state, version-gated "What's New" checks,
/// WhatsApp-style backup destination resolution, and portable encrypted manifest writing.
/// </summary>
public interface IOnboardingExperienceService
{
    string CurrentAppVersion { get; }
    string CurrentTermsVersion { get; }
    string StateDirectory { get; }

    AppStartupRoute EvaluateStartupRoute(bool hasWhatsNewContent);

    AppOnboardingSnapshot GetSnapshot();

    IReadOnlyList<AppBackupDestinationOption> DetectBackupLocations();

    string ResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath = null);

    AppOnboardingSnapshot CompleteOnboarding(AppOnboardingCompletionRequest request);

    AppOnboardingSnapshot MarkWhatsNewSeen();

    AppOnboardingSnapshot ResetForFreshStart();

    AppOnboardingSnapshot UpdateBackupPreference(
        AppBackupProvider provider,
        string? customFolderPath,
        AppBackupCadence cadence);

    string? WriteEncryptedBackupSidecarManifest(
        string directoryPath,
        AppBackupProvider provider,
        AppBackupCadence cadence);
}
