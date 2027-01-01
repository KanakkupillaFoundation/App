using System.Reflection;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
#if INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Contracts.Onboarding;
#else
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Core.Onboarding;
#endif

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Persists Wave 33 onboarding completion, Terms acceptance, version-gated What's New state,
/// and encrypted backup destination preferences alongside the local database directory.
/// </summary>
public sealed class OnboardingExperienceService : IOnboardingExperienceService
{
    public const string DefaultTermsVersion = "2026-12-30";
    private const string DefaultFallbackAppVersion = "0.2.2";
    private const string ManifestFileName = "innvt-backup.manifest.v1.json";

    private readonly TimeProvider _timeProvider;
    private readonly string _localBackupFallbackRoot;

#if INNVT_FRAMEWORK_OPENSOURCE
    private readonly FileInnvtContractOnboardingStore _store;
    private readonly InnvtContractOnboardingGate _gate;
#else
    private readonly InnvtOnboardingStateStore _store;
    private readonly InnvtOnboardingGate _gate;
    private readonly InnvtBackupLocationResolver _resolver;
#endif

    public OnboardingExperienceService(
        string stateDirectory,
        string? appVersion = null,
        string? localBackupFallbackRoot = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        StateDirectory = Path.GetFullPath(stateDirectory);
        CurrentAppVersion = string.IsNullOrWhiteSpace(appVersion) ? ResolveAppVersion() : appVersion.Trim();
        CurrentTermsVersion = DefaultTermsVersion;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _localBackupFallbackRoot = string.IsNullOrWhiteSpace(localBackupFallbackRoot)
            ? Path.Combine(StateDirectory, "Backups")
            : Path.GetFullPath(localBackupFallbackRoot);

#if INNVT_FRAMEWORK_OPENSOURCE
        _store = new FileInnvtContractOnboardingStore(StateDirectory);
        _gate = new InnvtContractOnboardingGate(_store);
#else
        _store = new InnvtOnboardingStateStore(StateDirectory);
        _gate = new InnvtOnboardingGate(_store);
        _resolver = new InnvtBackupLocationResolver();
#endif
    }

    public string CurrentAppVersion { get; }
    public string CurrentTermsVersion { get; }
    public string StateDirectory { get; }

    public static string ResolveStateDirectoryFromDatabasePath(string? dbPath)
    {
        if (string.IsNullOrWhiteSpace(dbPath)
            || dbPath.Trim().Equals(":memory:", StringComparison.OrdinalIgnoreCase)
            || dbPath.Contains("mode=memory", StringComparison.OrdinalIgnoreCase)
            || dbPath.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(Path.GetTempPath(), "Kanakkupilla", "inmemory-state", Guid.NewGuid().ToString("N"));
        }

        return Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? Path.GetTempPath();
    }

    public AppStartupRoute EvaluateStartupRoute(bool hasWhatsNewContent)
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        var decision = _gate.EvaluateStartupRoute(CurrentAppVersion, hasWhatsNewContent);
        return decision switch
        {
            InnvtContractStartupRoute.FirstTimeOnboarding => AppStartupRoute.FirstTimeOnboarding,
            InnvtContractStartupRoute.WhatsNewUpdate => AppStartupRoute.WhatsNewUpdate,
            _ => AppStartupRoute.WorkspaceReady,
        };
#else
        var context = new InnvtOnboardingGateContext(
            CurrentAppVersion,
            CurrentTermsVersion,
            hasWhatsNewContent,
            requireTermsReacceptanceOnVersionChange: false);
        return _gate.EvaluateStartupRoute(context) switch
        {
            InnvtStartupRouteDecision.FirstTimeOnboarding => AppStartupRoute.FirstTimeOnboarding,
            InnvtStartupRouteDecision.WhatsNewUpdate => AppStartupRoute.WhatsNewUpdate,
            _ => AppStartupRoute.WorkspaceReady,
        };
#endif
    }

    public AppOnboardingSnapshot GetSnapshot()
    {
        var locations = DetectBackupLocations();
#if INNVT_FRAMEWORK_OPENSOURCE
        var state = _store.TryLoad();
        var provider = state is null ? AppBackupProvider.LocalOnly : FromContract(state.SelectedBackupProvider);
        var customPath = state?.CustomBackupDirectory;
        var cadence = state is null ? AppBackupCadence.Daily : FromContract(state.BackupCadence);
        return new AppOnboardingSnapshot(
            HasCompletedOnboarding: state?.HasCompletedOnboarding ?? false,
            LastSeenAppVersion: state?.LastSeenAppVersion,
            AcceptedTermsVersion: state?.AcceptedTermsVersion,
            TermsAcceptedUtc: state?.UpdatedAtUtc,
            BackupProvider: provider,
            BackupCustomPath: customPath,
            ResolvedBackupDirectory: TryResolveBackupDirectory(provider, customPath),
            BackupCadence: cadence,
            DetectedLocations: locations);
#else
        var state = _gate.CurrentState;
        var provider = FromFramework(state.BackupProvider);
        return new AppOnboardingSnapshot(
            HasCompletedOnboarding: state.OnboardingCompleted,
            LastSeenAppVersion: state.LastSeenAppVersion,
            AcceptedTermsVersion: state.TermsAcceptedVersion,
            TermsAcceptedUtc: state.TermsAcceptedUtc,
            BackupProvider: provider,
            BackupCustomPath: state.BackupCustomPath,
            ResolvedBackupDirectory: TryResolveBackupDirectory(provider, state.BackupCustomPath),
            BackupCadence: FromFramework(state.BackupCadence),
            DetectedLocations: locations);
#endif
    }

    public IReadOnlyList<AppBackupDestinationOption> DetectBackupLocations()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        var detected = InnvtContractBackupDetector.DetectAvailableLocations();
        var list = new List<AppBackupDestinationOption>(detected.Count + 1);
        foreach (var item in detected)
        {
            var mapped = FromContract(item.Provider);
            var resolved = mapped == AppBackupProvider.LocalOnly
                ? _localBackupFallbackRoot
                : item.ResolvedPath;
            list.Add(new AppBackupDestinationOption(
                mapped,
                item.DisplayName,
                BuildDestinationSubtitle(mapped, resolved, item.IsAvailable),
                resolved,
                item.IsAvailable,
                IsComingSoon: false));
        }
        list.Add(new AppBackupDestinationOption(
            AppBackupProvider.InnvtOneFuture,
            "Innvt One Cloud Sync",
            "Coming Soon — Paid Subscription",
            null,
            IsAvailableOnDevice: false,
            IsComingSoon: true));
        return list;
#else
        var detected = _resolver.DetectLocations("Kanakkupilla", _localBackupFallbackRoot);
        return detected.Select(item => new AppBackupDestinationOption(
            FromFramework(item.Provider),
            item.DisplayName,
            item.Subtitle,
            item.SuggestedDirectoryPath,
            item.IsDetected,
            item.IsComingSoon)).ToArray();
#endif
    }

    public string ResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath = null)
    {
        if (provider == AppBackupProvider.InnvtOneFuture)
            throw new InvalidOperationException("Innvt One Cloud Sync is not yet available; choose a free local or personal cloud folder destination.");

#if INNVT_FRAMEWORK_OPENSOURCE
        return provider switch
        {
            AppBackupProvider.LocalOnly => _localBackupFallbackRoot,
            AppBackupProvider.CustomFolder => !string.IsNullOrWhiteSpace(customFolderPath)
                ? Path.Combine(Path.GetFullPath(customFolderPath.Trim()), "Kanakkupilla", "Backups")
                : throw new ArgumentException("A folder path is required for Custom Folder backup.", nameof(customFolderPath)),
            _ => InnvtContractBackupDetector.DetectAvailableLocations()
                .FirstOrDefault(x => FromContract(x.Provider) == provider && x.IsAvailable && !string.IsNullOrWhiteSpace(x.ResolvedPath))
                is { ResolvedPath: { } dir }
                ? Path.Combine(dir, "Kanakkupilla", "Backups")
                : throw new InvalidOperationException($"Backup provider '{provider}' was not detected on this device."),
        };
#else
        return _resolver.ResolveBackupDirectory(
            ToFramework(provider),
            "Kanakkupilla",
            _localBackupFallbackRoot,
            customFolderPath);
#endif
    }

    public AppOnboardingSnapshot CompleteOnboarding(AppOnboardingCompletionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BackupProvider == AppBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is coming soon and cannot be selected.", nameof(request));

        var termsVersion = string.IsNullOrWhiteSpace(request.AcceptedTermsVersion)
            ? CurrentTermsVersion
            : request.AcceptedTermsVersion.Trim();

#if INNVT_FRAMEWORK_OPENSOURCE
        var customPath = request.BackupProvider == AppBackupProvider.CustomFolder
            ? request.CustomFolderPath?.Trim()
            : null;
        if (request.BackupProvider == AppBackupProvider.CustomFolder && string.IsNullOrWhiteSpace(customPath))
            throw new ArgumentException("Select a folder before choosing Custom Folder backups.", nameof(request));

        _store.Save(new InnvtContractOnboardingState(
            HasCompletedOnboarding: true,
            AcceptedTermsVersion: termsVersion,
            LastSeenAppVersion: CurrentAppVersion,
            SelectedBackupProvider: ToContract(request.BackupProvider),
            BackupCadence: ToContract(request.BackupCadence),
            CustomBackupDirectory: customPath,
            UpdatedAtUtc: _timeProvider.GetUtcNow()));
#else
        _gate.CompleteOnboarding(
            CurrentAppVersion,
            termsVersion,
            ToFramework(request.BackupProvider),
            request.CustomFolderPath,
            ToFramework(request.BackupCadence),
            _timeProvider.GetUtcNow());
#endif
        return GetSnapshot();
    }

    public AppOnboardingSnapshot MarkWhatsNewSeen()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        var existing = _store.TryLoad() ?? new InnvtContractOnboardingState(
            HasCompletedOnboarding: true,
            AcceptedTermsVersion: CurrentTermsVersion,
            LastSeenAppVersion: CurrentAppVersion,
            SelectedBackupProvider: InnvtContractBackupProvider.LocalOnly,
            BackupCadence: InnvtContractBackupCadence.Daily,
            CustomBackupDirectory: null,
            UpdatedAtUtc: _timeProvider.GetUtcNow());
        _store.Save(existing with
        {
            LastSeenAppVersion = CurrentAppVersion,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        });
#else
        _gate.MarkWhatsNewSeen(CurrentAppVersion);
#endif
        return GetSnapshot();
    }

    public AppOnboardingSnapshot ResetForFreshStart()
    {
        _gate.ResetForFreshStart();
        return GetSnapshot();
    }

    public AppOnboardingSnapshot UpdateBackupPreference(
        AppBackupProvider provider,
        string? customFolderPath,
        AppBackupCadence cadence)
    {
        if (provider == AppBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is coming soon and cannot be selected.", nameof(provider));

#if INNVT_FRAMEWORK_OPENSOURCE
        var customPath = provider == AppBackupProvider.CustomFolder ? customFolderPath?.Trim() : null;
        if (provider == AppBackupProvider.CustomFolder && string.IsNullOrWhiteSpace(customPath))
            throw new ArgumentException("Select a folder before choosing Custom Folder backups.", nameof(customFolderPath));

        var existing = _store.TryLoad() ?? new InnvtContractOnboardingState(
            HasCompletedOnboarding: false,
            AcceptedTermsVersion: CurrentTermsVersion,
            LastSeenAppVersion: null,
            SelectedBackupProvider: ToContract(provider),
            BackupCadence: ToContract(cadence),
            CustomBackupDirectory: customPath,
            UpdatedAtUtc: _timeProvider.GetUtcNow());
        _store.Save(existing with
        {
            SelectedBackupProvider: ToContract(provider),
            BackupCadence: ToContract(cadence),
            CustomBackupDirectory: customPath,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        });
#else
        _gate.UpdateBackupPreference(ToFramework(provider), customFolderPath, ToFramework(cadence));
#endif
        return GetSnapshot();
    }

    public string? WriteEncryptedBackupSidecarManifest(
        string directoryPath,
        AppBackupProvider provider,
        AppBackupCadence cadence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        if (provider == AppBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is coming soon and cannot write backup manifests.", nameof(provider));

        var targetDirectory = Path.GetFullPath(directoryPath);
        Directory.CreateDirectory(targetDirectory);
        var manifestPath = Path.Combine(targetDirectory, ManifestFileName);

#if INNVT_FRAMEWORK_OPENSOURCE
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            applicationId = "com.kanakkupilla.kanakkupilla",
            appVersion = CurrentAppVersion,
            provider = provider.ToString(),
            cadence = cadence.ToString(),
            targetRelativeSubfolder = Path.Combine("Innvt Backups", "Kanakkupilla"),
            createdUtc = _timeProvider.GetUtcNow(),
            encryptedAtRest = true,
            formatMagic = "KNKPBAK2",
        }, new JsonSerializerOptions { WriteIndented = true });
#else
        var identity = new InnvtAppIdentity(
            brandId: "kanakkupilla",
            displayName: "Kanakkupilla",
            applicationId: "com.kanakkupilla.kanakkupilla",
            keychainService: "com.kanakkupilla.desktop");
        var metadata = InnvtBackupLocationResolver.CreateEncryptedBackupManifest(
            identity,
            CurrentAppVersion,
            ToFramework(provider),
            ToFramework(cadence),
            _timeProvider.GetUtcNow());
        var json = InnvtBackupLocationResolver.SerializeManifestJson(metadata);
#endif

        var tmpPath = Path.Combine(targetDirectory, $".{ManifestFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tmpPath, json);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmpPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmpPath, manifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }

        return manifestPath;
    }

    private string? TryResolveBackupDirectory(AppBackupProvider provider, string? customFolderPath)
    {
        if (provider == AppBackupProvider.InnvtOneFuture)
            return null;

        try
        {
            return ResolveBackupDirectory(provider, customFolderPath);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return provider == AppBackupProvider.CustomFolder ? customFolderPath : _localBackupFallbackRoot;
        }
    }

    private static string ResolveAppVersion()
    {
        var entry = Assembly.GetEntryAssembly();
        if (entry is not null && entry.GetName().Name?.StartsWith("Kanakkupilla", StringComparison.OrdinalIgnoreCase) == true)
        {
            var entryVersion = AppVersionReader.Get();
            if (!string.IsNullOrWhiteSpace(entryVersion) && !string.Equals(entryVersion, "unknown", StringComparison.Ordinal))
                return entryVersion;
        }

        var infraInfo = typeof(OnboardingExperienceService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infraInfo))
            return infraInfo.Split('+', 2)[0];

        return DefaultFallbackAppVersion;
    }

#if INNVT_FRAMEWORK_OPENSOURCE
    private static string BuildDestinationSubtitle(AppBackupProvider provider, string? resolvedPath, bool available)
        => provider switch
        {
            AppBackupProvider.LocalOnly => "Encrypted KNKPBAK2 vault saved privately inside this device.",
            AppBackupProvider.CustomFolder => "Pick any USB drive, NAS share, or local folder on device.",
            AppBackupProvider.AppleICloudDrive => available && !string.IsNullOrWhiteSpace(resolvedPath)
                ? $"Detected iCloud Drive folder ({resolvedPath})."
                : "Sign in to iCloud Drive to mirror encrypted backups automatically.",
            AppBackupProvider.GoogleDrive => available && !string.IsNullOrWhiteSpace(resolvedPath)
                ? $"Detected Google Drive folder ({resolvedPath})."
                : "Install Google Drive desktop/files app or pick Custom Folder.",
            AppBackupProvider.OneDrive => available && !string.IsNullOrWhiteSpace(resolvedPath)
                ? $"Detected OneDrive folder ({resolvedPath})."
                : "Sign in to OneDrive or pick Custom Folder.",
            _ => "Encrypted local or user-cloud backup.",
        };

    private static AppBackupProvider FromContract(InnvtContractBackupProvider provider) => provider switch
    {
        InnvtContractBackupProvider.LocalOnly => AppBackupProvider.LocalOnly,
        InnvtContractBackupProvider.AppleICloudDrive => AppBackupProvider.AppleICloudDrive,
        InnvtContractBackupProvider.GoogleDrive => AppBackupProvider.GoogleDrive,
        InnvtContractBackupProvider.OneDrive => AppBackupProvider.OneDrive,
        InnvtContractBackupProvider.CustomFolder => AppBackupProvider.CustomFolder,
        InnvtContractBackupProvider.InnvtOneFuture => AppBackupProvider.InnvtOneFuture,
        _ => AppBackupProvider.LocalOnly,
    };

    private static InnvtContractBackupProvider ToContract(AppBackupProvider provider) => provider switch
    {
        AppBackupProvider.LocalOnly => InnvtContractBackupProvider.LocalOnly,
        AppBackupProvider.AppleICloudDrive => InnvtContractBackupProvider.AppleICloudDrive,
        AppBackupProvider.GoogleDrive => InnvtContractBackupProvider.GoogleDrive,
        AppBackupProvider.OneDrive => InnvtContractBackupProvider.OneDrive,
        AppBackupProvider.CustomFolder => InnvtContractBackupProvider.CustomFolder,
        AppBackupProvider.InnvtOneFuture => InnvtContractBackupProvider.InnvtOneFuture,
        _ => InnvtContractBackupProvider.LocalOnly,
    };

    private static AppBackupCadence FromContract(InnvtContractBackupCadence cadence) => cadence switch
    {
        InnvtContractBackupCadence.Manual => AppBackupCadence.Manual,
        InnvtContractBackupCadence.Daily => AppBackupCadence.Daily,
        InnvtContractBackupCadence.Weekly => AppBackupCadence.Weekly,
        _ => AppBackupCadence.Daily,
    };

    private static InnvtContractBackupCadence ToContract(AppBackupCadence cadence) => cadence switch
    {
        AppBackupCadence.Manual => InnvtContractBackupCadence.Manual,
        AppBackupCadence.Daily => InnvtContractBackupCadence.Daily,
        AppBackupCadence.Weekly => InnvtContractBackupCadence.Weekly,
        _ => InnvtContractBackupCadence.Daily,
    };
#else
    private static AppBackupProvider FromFramework(InnvtBackupProvider provider) => provider switch
    {
        InnvtBackupProvider.LocalOnly => AppBackupProvider.LocalOnly,
        InnvtBackupProvider.AppleICloudDrive => AppBackupProvider.AppleICloudDrive,
        InnvtBackupProvider.GoogleDrive => AppBackupProvider.GoogleDrive,
        InnvtBackupProvider.OneDrive => AppBackupProvider.OneDrive,
        InnvtBackupProvider.CustomFolder => AppBackupProvider.CustomFolder,
        InnvtBackupProvider.InnvtOneFuture => AppBackupProvider.InnvtOneFuture,
        _ => AppBackupProvider.LocalOnly,
    };

    private static InnvtBackupProvider ToFramework(AppBackupProvider provider) => provider switch
    {
        AppBackupProvider.LocalOnly => InnvtBackupProvider.LocalOnly,
        AppBackupProvider.AppleICloudDrive => InnvtBackupProvider.AppleICloudDrive,
        AppBackupProvider.GoogleDrive => InnvtBackupProvider.GoogleDrive,
        AppBackupProvider.OneDrive => InnvtBackupProvider.OneDrive,
        AppBackupProvider.CustomFolder => InnvtBackupProvider.CustomFolder,
        AppBackupProvider.InnvtOneFuture => InnvtBackupProvider.InnvtOneFuture,
        _ => InnvtBackupProvider.LocalOnly,
    };

    private static AppBackupCadence FromFramework(InnvtBackupCadence cadence) => cadence switch
    {
        InnvtBackupCadence.Manual => AppBackupCadence.Manual,
        InnvtBackupCadence.Daily => AppBackupCadence.Daily,
        InnvtBackupCadence.Weekly => AppBackupCadence.Weekly,
        _ => AppBackupCadence.Daily,
    };

    private static InnvtBackupCadence ToFramework(AppBackupCadence cadence) => cadence switch
    {
        AppBackupCadence.Manual => InnvtBackupCadence.Manual,
        AppBackupCadence.Daily => InnvtBackupCadence.Daily,
        AppBackupCadence.Weekly => InnvtBackupCadence.Weekly,
        _ => InnvtBackupCadence.Daily,
    };
#endif
}
