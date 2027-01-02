using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Innvt.Framework.Core.Lifetime;
using PresentationVisit = Kanakkupilla.UI.Services.PresentationVisit;
using PresentationVisitSnapshot = Kanakkupilla.UI.Services.PresentationVisitSnapshot;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly IAppWorkLifetime? _work;
    private readonly IThemeService _themeService;
    private readonly IPhaseOneSetupService _setupService;
    private readonly IBackupService _backupService;
    private readonly IPersonalDataExportService _personalDataExportService;
    private readonly IUserFileService _userFileService;
    private readonly IBiometricUnlockService _biometricUnlockService;
    private readonly ILocalizationService _localizationService;
    private readonly IFontScalePreferenceService _fontScalePreferences;
    private readonly IFontScaleService _fontScaleService;
    private readonly IUserPreferenceResetService _preferenceResetService;
    private readonly IStatementImportPreviewLifetime? _previewLifetime;
    private readonly ILocalDataOperationCoordinator? _localDataOperations;
    private readonly INavigationService _navigationService;
    private readonly TimeProvider _timeProvider;
    private readonly IAppLockState _lockState;
    private readonly ILocalNotificationCoordinator? _localNotificationCoordinator;
    private readonly IPrivacyPresentationPreferenceService? _privacyPresentationPreferences;
    private readonly IPrivacyPresentationState? _privacyPresentationState;
    private readonly INativeAccessRationaleState? _nativeAccessRationale;
    private readonly ILiveExchangeRateSession? _liveExchangeRateSession;
    private readonly IOnboardingExperienceService? _onboardingExperience;
    private readonly IAppOverlayCoordinator? _overlayCoordinator;
    private readonly IBackupDestinationMigrationService? _backupMigrationService;
    private LocalNotificationAuthorizationStatus _notificationAuthorizationStatus =
        LocalNotificationAuthorizationStatus.Unsupported;
    private IUserFile? _selectedBackupFile;
    private IUserFile? _enteredRestoreFile;
    private long _navigationVersion;
    private long _restoreRequestVersion;
    private bool _isActive = true;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _securityGate = new(1, 1);
    private long _securityRequestVersion;
    private long _preferenceRequestVersion;
    private long _notificationRequestVersion;
    private long _exportRequestVersion;
    private long _databaseSizeRequestVersion;
    private readonly SemaphoreSlim _preferenceGate = new(1, 1);
    private readonly SemaphoreSlim _exportGate = new(1, 1);
    private readonly SemaphoreSlim _dataActionGate = new(1, 1);

    // One product backing root; shared Core owns notification/commit reentrancy.
    private readonly ObservablePublication<SettingsAppearancePresentation> _appearance;
    private Exception? _appearanceFailure;

    private sealed record SettingsAppearancePresentation(
        string ThemeText, LanguageChoice? SelectedLanguage, double FontScale,
        bool AreAmountsHidden, string PrivacyPresentationStatus, string SettingsStatus,
        bool IsResetPreferencesPending);

    private sealed class AppearanceOrigin
    {
        public PresentationVisitSnapshot Owner;
        public long Navigation;
        public long Request;
        public long Generation;
        public long? DataAction;
        public object? Stamp;
        public object? Identity;
    }

    private sealed class PreferenceOperation
    {
        public Task? OperationTask;
        public bool OperationReturned;
        public Task? SetterTask;
        public bool SetterReturned;
        public Task? ReadbackTask;
        public bool ReadbackReturned;
    }

    private object BeginAppearanceCohort()
    {
        _appearanceFailure = null;
        return _appearance.Begin(this);
    }

    private AppearanceOrigin CaptureAppearance(object? stamp = null)
        => new()
        {
            Owner = _visit.Capture(),
            Navigation = _navigationVersion,
            Request = _preferenceRequestVersion,
            Generation = CurrentGeneration,
            Stamp = stamp ?? _appearance.Capture(this),
            Identity = _appearance.ValueIdentity,
        };

    private bool IsOriginalAppearanceContext(AppearanceOrigin original)
        => IsCurrentPreference(original.Owner, original.Request, original.Generation)
            && original.Navigation == _navigationVersion
            && (!original.DataAction.HasValue || original.DataAction == _restoreRequestVersion)
            && _appearance.IsCurrent(this, original.Stamp);

    private bool IsOriginalAppearance(AppearanceOrigin original)
        => IsOriginalAppearanceContext(original)
            && ReferenceEquals(_appearance.ValueIdentity, original.Identity);

    private bool PublishAppearance(AppearanceOrigin original,
        Func<SettingsAppearancePresentation, SettingsAppearancePresentation> prepare,
        params string[] properties)
    {
        if (!IsOriginalAppearance(original)) return false;
        try
        {
            var result = _appearance.TryPublish(this, original.Stamp, prepare, properties,
                () => IsOriginalAppearanceContext(original), static (left, right) => left == right,
                name =>
                {
                    // Toolkit dependent properties raise Changed only, not Changing.
                    if (name is not (nameof(FontScaleText) or nameof(ResetPreferencesLabel)))
                        OnPropertyChanging(new System.ComponentModel.PropertyChangingEventArgs(name));
                },
                name => OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(name)));
            if (result is not (ObservablePublicationResult.Committed or ObservablePublicationResult.Unchanged))
                return false;
            // Only this returned commit may advance this invocation's expected identity.
            original.Identity = _appearance.ValueIdentity;
            return IsOriginalAppearance(original);
        }
        catch (Exception failure)
        {
            _appearanceFailure = failure;
            throw;
        }
    }

    private void SetAppearanceInput(
        Func<SettingsAppearancePresentation, SettingsAppearancePresentation> prepare,
        bool explicitInput, params string[] properties)
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        // A new explicit two-way input may recover a closed previous publication.
        // Routine writes in an open cohort do not Begin and cannot hide a nested commit.
        if (!_appearance.IsOpen && explicitInput) BeginAppearanceCohort();
        PublishAppearance(CaptureAppearance(), prepare, properties);
    }

    private bool ApplyAppearance(AppearanceOrigin original, Action apply)
    {
        if (!IsOriginalAppearance(original)) return false;
        try { apply(); }
        catch (Exception failure) { _appearanceFailure = failure; throw; }
        return IsOriginalAppearance(original);
    }

    private void PublishPreferenceFailure(AppearanceOrigin original, string text, bool privacy = false)
    {
        if (!IsOriginalAppearance(original)) return;
        if (privacy)
            PublishAppearance(original, entry => entry with { PrivacyPresentationStatus = text }, nameof(PrivacyPresentationStatus));
        else
            PublishAppearance(original, entry => entry with { SettingsStatus = text }, nameof(SettingsStatus));
    }

    private static void RethrowPreferenceFailures(Exception? first, List<Exception> later)
    {
        if (first is null && later.Count == 0) return;
        Exception result = first is null
            ? later.Count == 1 ? later[0] : new AggregateException(later)
            : later.Count == 0 ? first : new AggregateException(new[] { first }.Concat(later));
        ExceptionDispatchInfo.Capture(result).Throw();
    }

    public override string Title => "Settings";
    public LiveExchangeRateSettingsViewModel? LiveExchangeRates { get; }
    public GatewayConnectionSettingsViewModel? GatewayConnection { get; }
    public SovereignBaselineViewModel? SovereignBaseline { get; }
    public bool HasSovereignBaseline => SovereignBaseline is not null;

    public string ThemeText
    {
        get => _appearance.Value.ThemeText;
        set => SetAppearanceInput(entry => entry with { ThemeText = value }, false, nameof(ThemeText));
    }

    [ObservableProperty]
    private string _setupStatusText = "Checking setup...";

    public string SettingsStatus
    {
        get => _appearance.Value.SettingsStatus;
        set => SetAppearanceInput(entry => entry with { SettingsStatus = value }, false, nameof(SettingsStatus));
    }

    public LanguageChoice? SelectedLanguage
    {
        get => _appearance.Value.SelectedLanguage;
        set => SetAppearanceInput(entry => entry with { SelectedLanguage = value }, true, nameof(SelectedLanguage));
    }

    public double FontScale
    {
        get => _appearance.Value.FontScale;
        set => SetAppearanceInput(entry => entry with { FontScale = value }, true, nameof(FontScale), nameof(FontScaleText));
    }

    public string FontScaleText => $"{FontScale:0.0}x";

    [ObservableProperty]
    private string _databaseSizeText = "Checking local data size...";

    [ObservableProperty]
    private string _backupStatus = "Encrypted backups are saved to a location you choose. Recovery passwords cannot be recovered.";

    [ObservableProperty]
    private string _backupRecoveryPassword = string.Empty;

    [ObservableProperty]
    private string _backupRecoveryPasswordConfirmation = string.Empty;

    [ObservableProperty]
    private string _restoreRecoveryPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreLatestBackupLabel))]
    private bool _isRestorePending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelRestoreCommand))]
    private bool _isRestoreInProgress;

    public string RestoreLatestBackupLabel => IsRestorePending ? "Confirm restore" : "Choose backup to restore";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteLocalDataLabel))]
    private bool _isDeleteLocalDataPending;

    public string DeleteLocalDataLabel => IsDeleteLocalDataPending ? "Confirm delete local data" : "Delete local data";

    public bool IsResetPreferencesPending
    {
        get => _appearance.Value.IsResetPreferencesPending;
        set => SetAppearanceInput(entry => entry with { IsResetPreferencesPending = value }, false, nameof(IsResetPreferencesPending), nameof(ResetPreferencesLabel));
    }

    public string ResetPreferencesLabel => IsResetPreferencesPending
        ? "Confirm reset preferences"
        : "Reset app preferences";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportPersonalDataLabel))]
    private bool _isExportPersonalDataPending;

    public string ExportPersonalDataLabel => IsExportPersonalDataPending
        ? "Confirm plaintext JSON export"
        : "Export all data as JSON";

    [ObservableProperty]
    private bool _isPinEnabled;

    [ObservableProperty]
    private bool _isBiometricEnabled;

    [ObservableProperty]
    private bool _isBiometricAvailable;

    [ObservableProperty]
    private string _biometricAvailabilityText = "Checking biometric availability...";

    [ObservableProperty]
    private string _pinText = string.Empty;

    [ObservableProperty]
    private string _securityStatus = "PIN lock is optional for Phase 1 local data.";

    [ObservableProperty]
    private bool _isNotificationsSupported;

    [ObservableProperty]
    private bool _isNotificationsEnabled;

    [ObservableProperty]
    private bool _isNotificationRetryVisible;

    [ObservableProperty]
    private string _notificationStatus = "Checking local reminder availability...";

    public bool AreAmountsHidden
    {
        get => _appearance.Value.AreAmountsHidden;
        set => SetAppearanceInput(entry => entry with { AreAmountsHidden = value }, false, nameof(AreAmountsHidden));
    }

    public string PrivacyPresentationStatus
    {
        get => _appearance.Value.PrivacyPresentationStatus;
        set => SetAppearanceInput(entry => entry with { PrivacyPresentationStatus = value }, false, nameof(PrivacyPresentationStatus));
    }

    [ObservableProperty]
    private AppBackupProvider _preferredBackupProvider = AppBackupProvider.LocalOnly;

    [ObservableProperty]
    private AppBackupCadence _preferredBackupCadence = AppBackupCadence.Daily;

    [ObservableProperty]
    private string _preferredBackupCustomPath = string.Empty;

    [ObservableProperty]
    private string _backupDestinationSummary = "This Device Only · Daily cadence · KNKPBAK2 encrypted.";

    [ObservableProperty]
    private IReadOnlyList<AppBackupDestinationOption> _detectedBackupLocations = [];

    [ObservableProperty]
    private string _preferredBackupResolvedDirectory = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _lastBackupUtc;

    [ObservableProperty]
    private long? _lastBackupSizeBytes;

    public string CurrentVersionLabel =>
        $"Version {_onboardingExperience?.CurrentAppVersion ?? "0.2.2"} · Terms {_onboardingExperience?.CurrentTermsVersion ?? OnboardingExperienceServiceDefaultTermsVersion}";

    private const string OnboardingExperienceServiceDefaultTermsVersion = "2026-12-30";

    public ObservableCollection<string> SettingsItems { get; } = new()
    {
        "Language and accessibility",
        "PIN and biometric lock",
        "Privacy, legal, and about",
    };

    public IReadOnlyList<LanguageChoice> LanguageChoices { get; } =
    [
        new("en", "English", AppLanguage.English),
        new("ml", "Malayalam", AppLanguage.Malayalam),
        new("ta", "Tamil", AppLanguage.Tamil),
        new("hi", "Hindi", AppLanguage.Hindi),
        new("bn", "Bengali", AppLanguage.Bengali),
        new("te", "Telugu", AppLanguage.Telugu),
        new("mr", "Marathi", AppLanguage.Marathi),
        new("kn", "Kannada", AppLanguage.Kannada),
        new("gu", "Gujarati", AppLanguage.Gujarati),
        new("or", "Odia", AppLanguage.Odia),
        new("pa", "Punjabi", AppLanguage.Punjabi),
        new("as", "Assamese", AppLanguage.Assamese),
    ];

    public SettingsViewModel(
        IThemeService themeService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneSetupService setupService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBackupService backupService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPersonalDataExportService personalDataExportService,
        IUserFileService userFileService,
        IBiometricUnlockService biometricUnlockService,
        ILocalizationService localizationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IFontScalePreferenceService fontScalePreferences,
        IFontScaleService fontScaleService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IUserPreferenceResetService preferenceResetService,
        INavigationService navigationService,
        TimeProvider timeProvider,
        IAppLockState lockState,
        ILocalNotificationCoordinator? localNotificationCoordinator = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPrivacyPresentationPreferenceService? privacyPresentationPreferences = null,
        IPrivacyPresentationState? privacyPresentationState = null,
        INativeAccessRationaleState? nativeAccessRationale = null,
        IStatementImportPreviewLifetime? previewLifetime = null,
        ILocalDataOperationCoordinator? localDataOperations = null,
        ILiveExchangeRateService? liveExchangeRates = null,
        ILiveExchangeRateSession? liveExchangeRateSession = null,
        IOptionalGatewayConnectionService? gatewayConnection = null,
        IGatewayConnectionLifetime? gatewayLifetime = null,
        IAppWorkLifetime? work = null,
        IFormRecoveryStoreFactory? formRecoveryStores = null,
        ISovereignBaselineService? sovereignBaseline = null,
        IHostTopLevelAccessor? hostTopLevels = null,
        IOnboardingExperienceService? onboardingExperience = null,
        IAppOverlayCoordinator? overlayCoordinator = null,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBackupDestinationMigrationService? backupMigrationService = null)
    {
        _onboardingExperience = onboardingExperience;
        _overlayCoordinator = overlayCoordinator;
        _backupMigrationService = backupMigrationService;
        _appearance = new(this, new SettingsAppearancePresentation("Light", null,
            IFontScalePreferenceService.DefaultScale, false,
            "Financial amounts are visible in the app.", string.Empty, false));
        _appearance.Begin(this);
        _work = work;
        _themeService = themeService;
        _setupService = setupService;
        _backupService = backupService;
        _personalDataExportService = personalDataExportService;
        _userFileService = userFileService;
        _biometricUnlockService = biometricUnlockService;
        _localizationService = localizationService;
        _fontScalePreferences = fontScalePreferences;
        _fontScaleService = fontScaleService;
        _preferenceResetService = preferenceResetService;
        _navigationService = navigationService;
        _timeProvider = timeProvider;
        _lockState = lockState;
        _localNotificationCoordinator = localNotificationCoordinator;
        _privacyPresentationPreferences = privacyPresentationPreferences;
        _privacyPresentationState = privacyPresentationState;
        _nativeAccessRationale = nativeAccessRationale;
        _previewLifetime = previewLifetime;
        _localDataOperations = localDataOperations;
        _liveExchangeRateSession = liveExchangeRateSession;
        if (liveExchangeRates is not null && liveExchangeRateSession is not null)
            LiveExchangeRates = new LiveExchangeRateSettingsViewModel(
                liveExchangeRates, liveExchangeRateSession, localDataOperations, localizationService, lockState, work, timeProvider, formRecoveryStores);
        if (gatewayConnection is not null && gatewayLifetime is not null)
            GatewayConnection = new GatewayConnectionSettingsViewModel(
                gatewayConnection, gatewayLifetime, lockState, localDataOperations, localizationService, work: work, timeProvider: timeProvider, formRecoveryStores: formRecoveryStores);
        if (sovereignBaseline is not null)
            SovereignBaseline = new SovereignBaselineViewModel(sovereignBaseline, hostTopLevels);
        RefreshBackupDestinationState();
    }

    public override async Task OnNavigatedToAsync()
    {
        var stamp = BeginAppearanceCohort();
        var securityRequest = ++_securityRequestVersion;
        var preferenceRequest = ++_preferenceRequestVersion;
        var notificationRequest = ++_notificationRequestVersion;
        var generation = CurrentGeneration;
        _isActive = true;
        var navigationVersion = ++_navigationVersion;
        _visit.Enter();
        if (!_appearance.IsCurrent(this, stamp) || navigationVersion != _navigationVersion
            || preferenceRequest != _preferenceRequestVersion || generation != CurrentGeneration) return;
        var original = CaptureAppearance(stamp);
        try
        {
            if (GatewayConnection is not null) await GatewayConnection.OnNavigatedToAsync();
            if (!IsOriginalAppearance(original)) return;
            if (LiveExchangeRates is not null) await LiveExchangeRates.OnNavigatedToAsync();
            if (!IsOriginalAppearance(original)) return;
            await LoadAppearancePreferencesAsync(navigationVersion, preferenceRequest, generation, original: original);
            if (!IsOriginalAppearance(original)) return;
            await LoadSetupAndSecurityAsync(navigationVersion, securityRequest, generation);
            if (!IsOriginalAppearance(original)) return;
            await LoadNotificationSettingsAsync(navigationVersion, notificationRequest, generation);
            if (!IsOriginalAppearance(original)) return;
            await ReadDatabaseSizeAsync(navigationVersion);
            if (!IsOriginalAppearance(original)) return;
            RefreshBackupDestinationState();
            await RefreshBackupMetadataAsync(navigationVersion);
        }
        catch (Exception first)
        {
            if (ReferenceEquals(first, _appearanceFailure)) throw;
            if (!IsOriginalAppearance(original)) return;
            try { PublishPreferenceFailure(original, $"Unable to read local settings: {first.Message}"); }
            catch (Exception presentation) { throw new AggregateException(first, presentation); }
        }
    }

    private bool IsCurrentVisit(long navigationVersion)
        => _work?.IsClosing != true && _isActive && navigationVersion == _navigationVersion;

    private bool IsCurrentVisit(PresentationVisitSnapshot owner)
        => _work?.IsClosing != true && _visit.IsCurrent(owner);

    private bool IsCurrentRestore(long navigationVersion, long requestVersion)
        => IsCurrentVisit(navigationVersion) && requestVersion == _restoreRequestVersion;

    private long CurrentGeneration => _localDataOperations?.Generation ?? 0;

    private bool IsCurrentPreference(long navigationVersion, long request, long generation)
        => IsCurrentVisit(navigationVersion) && request == _preferenceRequestVersion && generation == CurrentGeneration;

    private bool IsCurrentPreference(PresentationVisitSnapshot owner, long request, long generation)
        => IsCurrentVisit(owner) && request == _preferenceRequestVersion && generation == CurrentGeneration;

    private bool IsCurrentNotification(PresentationVisitSnapshot owner, long request, long generation)
        => IsCurrentVisit(owner) && request == _notificationRequestVersion && generation == CurrentGeneration;

    private async Task LoadAppearancePreferencesAsync(long? visit = null, long? request = null,
        long? epoch = null, long? dataAction = null, AppearanceOrigin? original = null)
    {
        var navigationVersion = visit ?? _navigationVersion;
        var requestVersion = request ?? _preferenceRequestVersion;
        var generation = epoch ?? CurrentGeneration;
        original ??= CaptureAppearance();
        original.DataAction = dataAction;
        var ct = original.Owner.Token;
        bool IsCurrent() => IsOriginalAppearance(original)
            && navigationVersion == original.Navigation && requestVersion == original.Request
            && generation == original.Generation;
        if (!IsCurrent()) return;
        var savedTheme = await _setupService.GetThemePreferenceAsync(ct);
        if (!IsCurrent()) return;
        if (!ApplyAppearance(original, () => _themeService.SetTheme(ToAppTheme(savedTheme)))) return;
        var themeText = _themeService.CurrentTheme.ToString();
        if (!IsCurrent() || !PublishAppearance(original,
            entry => entry with { ThemeText = themeText }, nameof(ThemeText))) return;

        var savedLanguage = await _setupService.GetPreferredLanguageAsync(ct);
        if (!IsCurrent()) return;
        var selectedLanguage = LanguageChoices.FirstOrDefault(choice => choice.Code == NormalizeLanguageCode(savedLanguage))
            ?? LanguageChoices[0];
        if (!PublishAppearance(original, entry => entry with { SelectedLanguage = selectedLanguage }, nameof(SelectedLanguage))) return;
        if (!ApplyAppearance(original, () => _localizationService.SetLanguage(selectedLanguage.Language))) return;

        var scale = await _fontScalePreferences.GetScaleAsync(ct);
        if (!IsCurrent() || !PublishAppearance(original,
            entry => entry with { FontScale = scale }, nameof(FontScale), nameof(FontScaleText))) return;
        if (!ApplyAppearance(original, () => _fontScaleService.SetUserScale(scale))) return;

        if (_privacyPresentationPreferences is not null)
        {
            var amountsHidden = await _privacyPresentationPreferences.GetAmountsHiddenAsync(ct);
            if (!IsCurrent() || !PublishAppearance(original,
                entry => entry with { AreAmountsHidden = amountsHidden }, nameof(AreAmountsHidden))) return;
            if (!ApplyAppearance(original, () => _privacyPresentationState?.SetAmountsHidden(amountsHidden))) return;
        }
        PublishAppearance(original, entry => entry with
        {
            PrivacyPresentationStatus = entry.AreAmountsHidden
                ? "Financial amounts are hidden on screen. Stored data and exports are unchanged."
                : "Financial amounts are visible in the app.",
        }, nameof(PrivacyPresentationStatus));
    }

    public override Task OnNavigatedFromAsync()
    {
        var failures = new List<Exception>();
        var children = new List<Task>();
        var resetWasPending = false;
        // Close backing authority BEFORE even the child departure/cancellation callbacks.
        try
        {
            var entry = _appearance.Value;
            resetWasPending = entry.IsResetPreferencesPending;
            var safe = entry with { IsResetPreferencesPending = false };
            _appearance.Retire(this, safe);
        }
        catch (Exception first)
        {
            failures.Add(first);
            try { _appearance.Retire(this); }
            catch (Exception failure) { if (!ReferenceEquals(first, failure)) failures.Add(failure); }
        }
        _securityRequestVersion++;
        _preferenceRequestVersion++;
        _notificationRequestVersion++;
        _exportRequestVersion++;
        _databaseSizeRequestVersion++;
        _isActive = false;
        var closedNavigation = ++_navigationVersion;
        _restoreRequestVersion++;
        Attempt(_visit.Leave);
        TakeChild(() => GatewayConnection?.OnNavigatedFromAsync());
        TakeChild(() => LiveExchangeRates?.OnNavigatedFromAsync());
        Attempt(() => IsRestorePending = false);
        Attempt(() => IsDeleteLocalDataPending = false);
        if (resetWasPending)
        {
            Attempt(() => OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(IsResetPreferencesPending))));
            Attempt(() => OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ResetPreferencesLabel))));
        }
        Attempt(() => IsExportPersonalDataPending = false);
        Attempt(() => RestoreRecoveryPassword = string.Empty);
        Attempt(() => BackupRecoveryPassword = string.Empty);
        Attempt(() => BackupRecoveryPasswordConfirmation = string.Empty);
        Attempt(() => PinText = string.Empty);
        Attempt(() => SecurityStatus = string.Empty);
        Attempt(DisposeSelectedBackup);
        Attempt(() => _nativeAccessRationale?.TryCancel());
        Attempt(() =>
        {
            if (SovereignBaseline is { IsModeDialogOpen: true })
                SovereignBaseline.CancelModeDialogCommand.Execute(null);
        });
        return JoinDepartureAsync(children, failures);

        void Attempt(Action action)
        {
            if (_isActive || _navigationVersion != closedNavigation) return;
            try { action(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        void TakeChild(Func<Task?> depart)
        {
            if (_isActive || _navigationVersion != closedNavigation) return;
            try { if (depart() is { } actual) children.Add(actual); }
            catch (Exception failure) { failures.Add(failure); }
        }
    }

    private static async Task JoinDepartureAsync(List<Task> children, List<Exception> failures)
    {
        foreach (var actual in children)
        {
            try { await actual; }
            catch (Exception failure)
            {
                if (actual.Exception is { } aggregate) failures.AddRange(aggregate.InnerExceptions);
                else failures.Add(failure);
            }
        }
        RethrowPreferenceFailures(null, failures);
    }

    private async Task LoadSetupAndSecurityAsync(long? visit = null, long? request = null, long? epoch = null)
    {
        var navigationVersion = visit ?? _navigationVersion;
        var requestVersion = request ?? _securityRequestVersion;
        var generation = epoch ?? CurrentGeneration;
        bool IsCurrent() => IsCurrentVisit(navigationVersion) && requestVersion == _securityRequestVersion && generation == CurrentGeneration;
        if (!IsCurrent()) return;
        var status = await _setupService.GetStatusAsync(_visit.Token);
        if (!IsCurrent()) return;
        SetupStatusText = status.HasCompletedSetup ? "Local setup complete" : "Local setup incomplete";
        var security = await _setupService.GetSecuritySettingsAsync(_visit.Token);
        if (!IsCurrent()) return;
        IsPinEnabled = security.IsPinEnabled;
        IsBiometricAvailable = _biometricUnlockService.IsAvailable;
        IsBiometricEnabled = security.IsBiometricEnabled && IsBiometricAvailable;
        BiometricAvailabilityText = IsBiometricAvailable
            ? "Biometric unlock is available on this device."
            : "Biometric unlock is not available here; PIN lock remains supported.";
        SecurityStatus = security.IsPinEnabled
            ? "PIN lock is enabled for this local profile."
            : "PIN lock is optional for Phase 1 local data.";
    }

    private async Task LoadNotificationSettingsAsync(long? visit = null, long? request = null, long? epoch = null, long? dataAction = null)
    {
        var navigationVersion = visit ?? _navigationVersion;
        var requestVersion = request ?? _notificationRequestVersion;
        var generation = epoch ?? CurrentGeneration;
        bool IsCurrent() => IsCurrentVisit(navigationVersion) && requestVersion == _notificationRequestVersion && generation == CurrentGeneration &&
            (!dataAction.HasValue || dataAction == _restoreRequestVersion);
        if (!IsCurrent()) return;
        if (_localNotificationCoordinator is null)
        {
            IsNotificationsSupported = false;
            IsNotificationsEnabled = false;
            IsNotificationRetryVisible = false;
            NotificationStatus = "Local reminders are unavailable on this platform build.";
            return;
        }

        try
        {
            var result = await _localNotificationCoordinator.RefreshAsync(_visit.Token);
            if (IsCurrent())
                ApplyNotificationResult(result);
        }
        catch (Exception ex)
        {
            if (!IsCurrent()) return;
            IsNotificationsEnabled = false;
            IsNotificationRetryVisible = true;
            NotificationStatus = $"Unable to read reminder settings: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenSetup()
    {
        if (!CancelPendingDataAction()) return;
        _navigationService.NavigateTo<SetupWizardViewModel>();
    }

    [RelayCommand]
    private void OpenAlerts()
    {
        if (!CancelPendingDataAction()) return;
        _navigationService.NavigateTo<AlertsCenterViewModel>();
    }

    [RelayCommand]
    private async Task ToggleNotificationsAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || _localNotificationCoordinator is null || !IsNotificationsSupported)
            return;
        var request = ++_notificationRequestVersion;
        var generation = CurrentGeneration;

        if (!IsNotificationsEnabled)
        {
            if (_notificationAuthorizationStatus == LocalNotificationAuthorizationStatus.SettingsRequired)
            {
                IsNotificationRetryVisible = true;
                NotificationStatus = $"Notifications are blocked in {GetPlatformSettingsName()}. "
                    + "Change the app notification setting, then choose Check permission again.";
                ResetNotificationToggle();
                return;
            }

            var needsSystemRequest = _notificationAuthorizationStatus is
                LocalNotificationAuthorizationStatus.NotDetermined or
                LocalNotificationAuthorizationStatus.Denied;
            var rationaleFrequency = _notificationAuthorizationStatus ==
                LocalNotificationAuthorizationStatus.Denied
                ? NativeAccessRationaleFrequency.EveryRequest
                : NativeAccessRationaleFrequency.OncePerSession;
            var approved = !needsSystemRequest || await RequestNativeAccessAsync(
                NativeAccessPurpose.LocalNotifications, rationaleFrequency, owner.Token);
            if (!IsCurrentNotification(owner, request, generation)) return;
            if (!approved)
            {
                NotificationStatus = "Local reminders remain off. No system permission was requested.";
                ResetNotificationToggle();
                return;
            }

            NotificationStatus = needsSystemRequest
                ? "Waiting for the system notification choice..."
                : "Enabling private local reminders...";
            try
            {
                var result = await _localNotificationCoordinator.EnableAsync(owner.Token);
                if (IsCurrentNotification(owner, request, generation)) ApplyNotificationResult(result);
            }
            catch (Exception ex)
            {
                if (!IsCurrentNotification(owner, request, generation)) return;
                ResetNotificationToggle();
                NotificationStatus = $"Unable to enable local reminders: {ex.Message}";
            }
            return;
        }

        try
        {
            await _localNotificationCoordinator.DisableAsync(owner.Token);
            if (!IsCurrentNotification(owner, request, generation)) return;
            IsNotificationsEnabled = false;
            NotificationStatus = "Local reminders are off. Existing pending reminders were canceled.";
        }
        catch (Exception ex)
        {
            if (IsCurrentNotification(owner, request, generation))
                NotificationStatus = $"Unable to turn off local reminders: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RetryNotificationAuthorizationAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || _localNotificationCoordinator is null)
            return;
        var request = ++_notificationRequestVersion;
        var generation = CurrentGeneration;

        NotificationStatus = $"Checking {GetPlatformSettingsName()}...";
        try
        {
            var result = await _localNotificationCoordinator.RefreshAsync(owner.Token);
            if (IsCurrentNotification(owner, request, generation)) ApplyNotificationResult(result);
        }
        catch (Exception ex)
        {
            if (!IsCurrentNotification(owner, request, generation)) return;
            IsNotificationsEnabled = false;
            IsNotificationRetryVisible = true;
            NotificationStatus = $"Unable to check notification access: {ex.Message}";
        }
    }

    [RelayCommand]
    private Task ToggleThemeAsync()
    {
        var owner = _visit.Capture();
        var request = _preferenceRequestVersion;
        var generation = CurrentGeneration;
        var identity = _appearance.ValueIdentity;
        if (!IsCurrentPreference(owner, request, generation)) return Task.CompletedTask;
        var next = _themeService.CurrentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        if (!IsCurrentPreference(owner, request, generation)
            || !ReferenceEquals(identity, _appearance.ValueIdentity)) return Task.CompletedTask;
        return UpdatePreferenceAsync((_, _) => _setupService.SetThemePreferenceAsync(ToThemePreference(next)),
            original =>
            {
                if (!ApplyAppearance(original, () => _themeService.SetTheme(next))) return false;
                return PublishAppearance(original,
                    entry => entry with { ThemeText = next.ToString() }, nameof(ThemeText));
            }, () => $"Theme saved as {next}.");
    }

    [RelayCommand]
    private Task ApplyLanguageAsync()
    {
        var language = SelectedLanguage;
        if (language is null)
        {
            if (!IsCurrentVisit(_visit.Capture())) return Task.CompletedTask;
            if (!_appearance.IsOpen) BeginAppearanceCohort();
            SettingsStatus = "Choose a language first.";
            return Task.CompletedTask;
        }
        return UpdatePreferenceAsync((_, _) => _setupService.SetPreferredLanguageAsync(language.Code),
            original =>
            {
                return ApplyAppearance(original, () => _localizationService.SetLanguage(language.Language));
            }, () => $"Language saved as {language.Label}.");
    }

    [RelayCommand]
    private Task ApplyFontScaleAsync()
    {
        var requestedScale = FontScale;
        var storedScale = requestedScale;
        var operation = new PreferenceOperation();
        return UpdatePreferenceAsync(async (original, ct) =>
            {
                var setter = _fontScalePreferences.SetScaleAsync(requestedScale);
                operation.SetterTask = setter;
                await setter;
                operation.SetterReturned = true;
                if (!IsOriginalAppearance(original)) return;
                var readback = _fontScalePreferences.GetScaleAsync(ct);
                operation.ReadbackTask = readback;
                storedScale = await readback;
                operation.ReadbackReturned = true;
            }, original =>
            {
                if (!PublishAppearance(original, entry => entry with { FontScale = storedScale },
                    nameof(FontScale), nameof(FontScaleText))) return false;
                return ApplyAppearance(original, () => _fontScaleService.SetUserScale(storedScale));
            }, () => $"Text size saved as {storedScale:0.0}x.", operation: operation);
    }

    [RelayCommand]
    private Task ToggleAmountVisibilityAsync()
    {
        if (_privacyPresentationPreferences is null) return Task.CompletedTask;
        var hidden = !AreAmountsHidden;
        return UpdatePreferenceAsync((_, _) => _privacyPresentationPreferences.SetAmountsHiddenAsync(hidden),
            original =>
            {
                if (!PublishAppearance(original, entry => entry with { AreAmountsHidden = hidden }, nameof(AreAmountsHidden)))
                    return false;
                return ApplyAppearance(original, () => _privacyPresentationState?.SetAmountsHidden(hidden));
            }, () => hidden
                ? "Financial amounts are hidden on screen. Stored data and exports are unchanged."
                : "Financial amounts are visible in the app.", privacyStatus: true);
    }

    private async Task UpdatePreferenceAsync(Func<AppearanceOrigin, CancellationToken, Task> persist,
        Func<AppearanceOrigin, bool> apply, Func<string> success, bool privacyStatus = false,
        PreferenceOperation? operation = null)
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        var stamp = BeginAppearanceCohort();
        ++_preferenceRequestVersion;
        var original = CaptureAppearance(stamp);
        operation ??= new PreferenceOperation();
        var entered = false;
        Exception? first = null;
        Exception? handled = null;
        var later = new List<Exception>();
        try
        {
            if (!CancelPendingDataAction(original)) return;
            await _preferenceGate.WaitAsync(owner.Token);
            entered = true;
            if (!IsOriginalAppearance(original)) return;
            var actual = persist(original, owner.Token);
            operation.OperationTask = actual;
            await actual;
            operation.OperationReturned = true; // Declared Task outcome; no write/durability receipt.
            if (!IsOriginalAppearance(original) || !apply(original) || !IsOriginalAppearance(original)) return;
            var text = success();
            if (!IsOriginalAppearance(original)) return;
            if (privacyStatus)
                PublishAppearance(original, entry => entry with { PrivacyPresentationStatus = text }, nameof(PrivacyPresentationStatus));
            else
                PublishAppearance(original, entry => entry with { SettingsStatus = text }, nameof(SettingsStatus));
        }
        catch (Exception error)
        {
            handled = error;
            if (operation.OperationReturned || ReferenceEquals(error, _appearanceFailure)) first = error;
            if (IsOriginalAppearance(original))
            {
                try
                {
                    var text = operation.OperationReturned
                        ? $"Preference operation returned, but its presentation did not complete: {error.Message}"
                        : operation.SetterReturned
                            ? $"Text-size setter returned, but readback or presentation did not complete: {error.Message}"
                            : $"Preference update failed: {error.Message}";
                    PublishPreferenceFailure(original, text, privacyStatus);
                }
                catch (Exception failure) { first ??= error; if (!ReferenceEquals(failure, error)) later.Add(failure); }
            }
        }
        finally
        {
            try { if (entered) _preferenceGate.Release(); }
            catch (Exception failure) { later.Add(failure); }
            if (later.Count != 0) first ??= handled;
            RethrowPreferenceFailures(first, later);
        }
    }

    [RelayCommand]
    private async Task ResetPreferencesAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        var stamp = BeginAppearanceCohort();
        ++_preferenceRequestVersion;
        var original = CaptureAppearance(stamp);
        var entered = false;
        var dataActionEntered = false;
        var resetReturned = false;
        Task? actualReset = null;
        Exception? first = null;
        Exception? handled = null;
        var later = new List<Exception>();
        try
        {
            if (!IsResetPreferencesPending)
            {
                if (!CancelPendingDataAction(original) || !PublishAppearance(original,
                    entry => entry with { IsResetPreferencesPending = true },
                    nameof(IsResetPreferencesPending), nameof(ResetPreferencesLabel))) return;
                PublishAppearance(original, entry => entry with
                {
                    SettingsStatus = "Tap Confirm reset preferences to restore language, theme, text size, navigation, and reminders, and disable live exchange-rate updates and optional services. Device-owned connection credentials and the rate cache are retained. Your PIN and financial data will not change.",
                }, nameof(SettingsStatus));
                return;
            }

            await _preferenceGate.WaitAsync(owner.Token);
            entered = true;
            if (!IsOriginalAppearance(original)) return;
            original.DataAction = ++_restoreRequestVersion;
            await _dataActionGate.WaitAsync(owner.Token);
            dataActionEntered = true;
            if (!IsOriginalAppearance(original)) return;
            _notificationRequestVersion++;
            if (_localNotificationCoordinator is not null)
                await _localNotificationCoordinator.DisableAsync(owner.Token);
            if (!IsOriginalAppearance(original)) return;
            actualReset = _preferenceResetService.ResetAsync();
            await actualReset;
            resetReturned = true; // May be a declared null-user no-op, not a write receipt.
            if (!IsOriginalAppearance(original) || !PublishAppearance(original,
                entry => entry with { IsResetPreferencesPending = false },
                nameof(IsResetPreferencesPending), nameof(ResetPreferencesLabel))) return;
            await LoadAppearancePreferencesAsync(original.Navigation, original.Request, original.Generation,
                original.DataAction, original);
            if (!IsOriginalAppearance(original)) return;
            await LoadNotificationSettingsAsync(original.Navigation, _notificationRequestVersion,
                original.Generation, original.DataAction);
            if (!IsOriginalAppearance(original)) return;
            PublishAppearance(original, entry => entry with
            {
                SettingsStatus = "App preferences reset; live exchange-rate updates and optional services disabled. Device-owned connection credentials and the rate cache were retained. Your PIN and financial data were not changed.",
            }, nameof(SettingsStatus));
        }
        catch (Exception error)
        {
            handled = error;
            if (resetReturned || ReferenceEquals(error, _appearanceFailure)) first = error;
            if (IsOriginalAppearance(original))
            {
                try
                {
                    if (PublishAppearance(original, entry => entry with { IsResetPreferencesPending = false },
                        nameof(IsResetPreferencesPending), nameof(ResetPreferencesLabel)))
                    {
                        var text = resetReturned
                            ? $"Preference reset operation returned, but reloading or presentation did not complete: {error.Message}"
                            : $"Preference reset could not be completed: {error.Message} Live exchange-rate updates or optional services may already have been disabled; check their settings.";
                        PublishPreferenceFailure(original, text);
                    }
                }
                catch (Exception failure) { first ??= error; if (!ReferenceEquals(failure, error)) later.Add(failure); }
            }
        }
        finally
        {
            try { if (dataActionEntered) _dataActionGate.Release(); }
            catch (Exception failure) { later.Add(failure); }
            try { if (entered) _preferenceGate.Release(); }
            catch (Exception failure) { later.Add(failure); }
            try
            {
                if (dataActionEntered)
                    await ReconcileProviderAfterLocalDataActionAsync(owner, original.Navigation);
            }
            catch (Exception failure) { later.Add(failure); }
            if (later.Count != 0) first ??= handled;
            RethrowPreferenceFailures(first, later);
        }
    }

    [RelayCommand]
    private Task CreateBackupAsync()
        => _work is null ? CreateBackupCoreAsync() : _work.RunAsync(_ => CreateBackupCoreAsync());

    private async Task CreateBackupCoreAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || !_exportGate.Wait(0)) return;
        var cancellationReturned = false;
        long request = 0;
        long generation = 0;
        var password = string.Empty;
        var confirmation = string.Empty;
        IUserFile? destination = null;
        var outputStarted = false;
        var outputCompleted = false;
        try
        {
            if (!CancelPendingDataAction()) return;
            cancellationReturned = true;
            request = ++_exportRequestVersion;
            generation = CurrentGeneration;
            password = BackupRecoveryPassword;
            confirmation = BackupRecoveryPasswordConfirmation;
            if (!string.Equals(
                password,
                confirmation,
                StringComparison.Ordinal))
            {
                BackupStatus = "The backup recovery passwords do not match.";
                return;
            }

            if (password.Length < 12)
            {
                BackupStatus = "The backup recovery password must contain at least 12 characters.";
                return;
            }

            var timestamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss");
            var fileName = $"Kanakkupilla-Backup-{timestamp}.kpbackup";
            destination = await _userFileService.SaveFileAsync(CreateBackupPickerRequest(
                fileName,
                UserFilePurpose.BackupSave), owner.Token);
            if (!IsCurrentExport(owner, request, generation)) return;
            if (destination is null)
            {
                BackupStatus = "Backup canceled. No file was created.";
                return;
            }

            outputStarted = true;
            await using var stream = await destination.OpenWriteAsync(owner.Token);
            if (!IsCurrentExport(owner, request, generation)) return;
            if (stream.CanSeek)
                stream.SetLength(0);
            var metadata = await _backupService.ExportAsync(stream, password, owner.Token);
            outputCompleted = true;
            if (!IsCurrentExport(owner, request, generation)) return;

            IsRestorePending = false;
            IsDeleteLocalDataPending = false;
            if (BackupRecoveryPassword == password) BackupRecoveryPassword = string.Empty;
            if (BackupRecoveryPasswordConfirmation == confirmation) BackupRecoveryPasswordConfirmation = string.Empty;
            TryWriteConfiguredBackupManifest();
            BackupStatus = $"Encrypted backup saved as {destination.Name}. {FormatBackupMetadata(metadata)}";
            await ReadDatabaseSizeAsync(_navigationVersion);
        }
        catch (Exception ex)
        {
            if (!cancellationReturned || ReferenceEquals(ex, _appearanceFailure)) throw;
            if (IsCurrentExport(owner, request, generation)) BackupStatus = $"Backup failed: {ex.Message}";
        }
        finally
        {
            try
            {
                if (outputStarted && !outputCompleted && destination is not null)
                    await DeleteIncompleteExportAsync(destination);
                destination?.Dispose();
            }
            finally { _exportGate.Release(); }
        }
    }

    [RelayCommand]
    private Task ExportPersonalDataAsync()
        => _work is null ? ExportPersonalDataCoreAsync() : _work.RunAsync(_ => ExportPersonalDataCoreAsync());

    private async Task ExportPersonalDataCoreAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        if (!IsExportPersonalDataPending)
        {
            if (!CancelPendingDataAction()) return;
            IsExportPersonalDataPending = true;
            BackupStatus = "The JSON export is readable and not encrypted. Tap Confirm plaintext JSON export only when the selected storage location is trusted.";
            return;
        }
        if (!_exportGate.Wait(0)) return;
        var request = ++_exportRequestVersion;
        var generation = CurrentGeneration;
        IUserFile? destination = null;
        var outputStarted = false;
        var outputCompleted = false;
        try
        {
            IsExportPersonalDataPending = false;
            var timestamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss");
            var fileName = $"Kanakkupilla-Personal-Data-{timestamp}.json";
            destination = await _userFileService.SaveFileAsync(CreatePersonalDataPickerRequest(fileName), owner.Token);
            if (!IsCurrentExport(owner, request, generation)) return;
            if (destination is null)
            {
                BackupStatus = "Personal-data export canceled. No file was created.";
                return;
            }

            outputStarted = true;
            await using var stream = await destination.OpenWriteAsync(owner.Token);
            if (!IsCurrentExport(owner, request, generation)) return;
            if (stream.CanSeek)
                stream.SetLength(0);
            var metadata = await _personalDataExportService.ExportJsonAsync(stream, owner.Token);
            outputCompleted = true;
            if (!IsCurrentExport(owner, request, generation)) return;
            BackupStatus = $"Personal data exported as {destination.Name}. "
                + $"Plaintext JSON format {metadata.FormatVersion}; {metadata.RecordCount} record(s).";
        }
        catch (Exception ex)
        {
            if (IsCurrentExport(owner, request, generation)) BackupStatus = $"Personal-data export failed: {ex.Message}";
        }
        finally
        {
            try
            {
                if (outputStarted && !outputCompleted && destination is not null)
                    await DeleteIncompleteExportAsync(destination);
                destination?.Dispose();
            }
            finally { _exportGate.Release(); }
        }
    }

    private bool IsCurrentExport(PresentationVisitSnapshot owner, long request, long generation)
        => IsCurrentVisit(owner) && request == _exportRequestVersion && generation == CurrentGeneration;

    private static async Task DeleteIncompleteExportAsync(IUserFile destination)
    {
        try { await destination.DeleteAsync(); }
        catch { /* Native providers may not permit deletion of a partial document. */ }
    }

    [RelayCommand]
    private Task RestoreLatestBackupAsync()
        => _work is null ? RestoreLatestBackupCoreAsync() : _work.RunAsync(_ => RestoreLatestBackupCoreAsync());

    private async Task RestoreLatestBackupCoreAsync()
    {
        if (_enteredRestoreFile is not null || IsRestoreInProgress) return;
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        var navigationVersion = _navigationVersion;
        var requestVersion = ++_restoreRequestVersion;
        var generation = CurrentGeneration;
        var hasRestored = false;
        var entered = false;
        IUserFile? enteredFile = null;
        Stream? enteredStream = null;
        Exception? bodyFailure = null;
        try
        {
            try
            {
                if (!IsRestorePending)
                {
                    DisposeSelectedBackup();
                    var selectedFile = await _userFileService.OpenFileAsync(
                        CreateBackupPickerRequest(
                            "Kanakkupilla-Backup.kpbackup",
                            UserFilePurpose.BackupRestore), owner.Token);
                    if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration)
                    {
                        selectedFile?.Dispose();
                        return;
                    }
                    _selectedBackupFile = selectedFile;
                    if (selectedFile is null)
                    {
                        BackupStatus = "Restore canceled. Current local data was not changed.";
                        return;
                    }

                    enteredFile = _enteredRestoreFile = selectedFile;
                    var selectedFileName = selectedFile.Name;
                    enteredStream = await selectedFile.OpenReadAsync(owner.Token);
                    if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration) return;
                    var selectedMetadata = await _backupService.ReadMetadataAsync(enteredStream, owner.Token);
                    if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration) return;
                    IsRestorePending = true;
                    IsDeleteLocalDataPending = false;
                    IsResetPreferencesPending = false;
                    IsExportPersonalDataPending = false;
                    BackupStatus = $"Selected {selectedFileName}. {FormatBackupMetadata(selectedMetadata)} "
                        + "These details are authenticated when you enter the recovery password. "
                        + "Confirm restore to replace all current local data. "
                        + "An encrypted safety backup is created automatically before replacing local data. "
                        + "Live exchange-rate updates and optional services are disabled before backup validation and may remain disabled if validation fails; device-owned connection credentials are retained. "
                        + "If PIN lock was enabled in the backup, its saved PIN and security settings will be restored. The recovery password authenticates the backup, not that PIN.";
                    return;
                }

                var backupFile = _selectedBackupFile;
                if (backupFile is null)
                {
                    IsRestorePending = false;
                    BackupStatus = "Select a backup file again.";
                    return;
                }

                enteredFile = _enteredRestoreFile = backupFile;
                IsRestoreInProgress = true;
                var restoredFileName = backupFile.Name;
                var recoveryPassword = RestoreRecoveryPassword;
                enteredStream = await backupFile.OpenReadAsync(owner.Token);
                await _dataActionGate.WaitAsync(owner.Token);
                entered = true;
                if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration) return;
                _previewLifetime?.Invalidate();
                var restoredMetadata = await _backupService.ImportAsync(enteredStream, recoveryPassword);
                hasRestored = true;

                // Only a new, lifecycle-qualified startup read can apply the replaced policy.
                _lockState.Configure(true);
                _lockState.Lock();

                if (IsCurrentRestore(navigationVersion, requestVersion))
                {
                    IsRestorePending = false;
                    RestoreRecoveryPassword = string.Empty;
                    BackupStatus = $"Restored {restoredFileName}. {FormatBackupMetadata(restoredMetadata)}";
                }
                if (ReferenceEquals(_selectedBackupFile, backupFile))
                    DisposeSelectedBackup();

                _navigationService.NavigateAndClear<OnboardingViewModel>();
            }
            catch (Exception ex)
            {
                bodyFailure = ex;
            }
            finally
            {
                var failures = new List<Exception>();
                if (bodyFailure is not null) failures.Add(bodyFailure);
                if (enteredStream is not null)
                {
                    try { await enteredStream.DisposeAsync(); }
                    catch (Exception ex) { failures.Add(ex); }
                }

                // A current failed import may retry the same selection, but an invalidated or
                // committed operation retires its original file only after its stream settles.
                if (enteredFile is not null)
                {
                    var keepSelection = !hasRestored && failures.Count == (bodyFailure is null ? 0 : 1)
                        && IsRestorePending && ReferenceEquals(_selectedBackupFile, enteredFile)
                        && IsCurrentRestore(navigationVersion, requestVersion);
                    if (!keepSelection)
                    {
                        if (ReferenceEquals(_selectedBackupFile, enteredFile))
                        {
                            _selectedBackupFile = null;
                            if (!hasRestored && IsCurrentRestore(navigationVersion, requestVersion))
                            {
                                try { IsRestorePending = false; }
                                catch (Exception ex) { failures.Add(ex); }
                                try { RestoreRecoveryPassword = string.Empty; }
                                catch (Exception ex) { failures.Add(ex); }
                            }
                        }
                        try { enteredFile.Dispose(); }
                        catch (Exception ex) { failures.Add(ex); }
                    }
                    _enteredRestoreFile = null;
                }
                if (entered)
                {
                    try { _dataActionGate.Release(); }
                    catch (Exception ex) { failures.Add(ex); }
                    try { await ReconcileProviderAfterLocalDataActionAsync(owner, navigationVersion); }
                    catch (Exception ex) { failures.Add(ex); }
                }
                try { IsRestoreInProgress = false; }
                catch (Exception ex) { failures.Add(ex); }
                if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
                if (failures.Count > 1) throw new AggregateException(failures);
            }
        }
        catch (Exception ex)
        {
            if (hasRestored)
            {
                // Never expose restored data when its security policy could not be read.
                _lockState.Configure(true);
                _lockState.Lock();
                if (IsCurrentRestore(navigationVersion, requestVersion))
                {
                    IsRestorePending = false;
                    RestoreRecoveryPassword = string.Empty;
                    BackupStatus = "Backup restored. Local settings could not be prepared; startup will retry safely.";
                }
                DisposeSelectedBackup();
                _navigationService.NavigateAndClear<OnboardingViewModel>();
                return;
            }
            if (IsCurrentRestore(navigationVersion, requestVersion))
                BackupStatus = $"Restore failed: {ex.Message} Live exchange-rate updates or optional services may already have been disabled; check their settings.";
        }
    }

    private bool CanCancelRestore() => !IsRestoreInProgress;

    [RelayCommand(CanExecute = nameof(CanCancelRestore))]
    private void CancelRestore()
    {
        if (IsRestoreInProgress) return;
        _restoreRequestVersion++;
        DisposeSelectedBackup();
        IsRestorePending = false;
        RestoreRecoveryPassword = string.Empty;
        BackupStatus = "Restore canceled. Current local data was not changed.";
    }

    [RelayCommand]
    private async Task DeleteLocalDataAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner)) return;
        var navigationVersion = _navigationVersion;
        var generation = CurrentGeneration;
        var requestVersion = ++_restoreRequestVersion;
        var entered = false;
        try
        {
            if (!IsDeleteLocalDataPending)
            {
                IsDeleteLocalDataPending = true;
                IsResetPreferencesPending = false;
                IsExportPersonalDataPending = false;
                IsRestorePending = false;
                RestoreRecoveryPassword = string.Empty;
                DisposeSelectedBackup();
                BackupStatus = "Tap Confirm delete local data to erase this local profile, financial data, app-managed recovery copies and protected optional-service connection settings. External backup and export files are preserved.";
                return;
            }

            await _dataActionGate.WaitAsync(owner.Token);
            entered = true;
            if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration) return;
            if (_localNotificationCoordinator is not null)
                await _localNotificationCoordinator.DisableAsync(owner.Token);
            if (!IsCurrentRestore(navigationVersion, requestVersion) || generation != CurrentGeneration || !IsDeleteLocalDataPending) return;
            _previewLifetime?.Invalidate();
            await _backupService.DeleteLocalDataAsync();
            _lockState.Configure(true);
            _lockState.Lock();
            if (IsCurrentRestore(navigationVersion, requestVersion))
            {
                ApplyErasedSettingsState(cleanupNeedsRetry: false);
                BackupStatus = "Local profile, financial data, and app-managed recovery copies deleted. External backup and export files were preserved.";
            }
            _navigationService.NavigateAndClear<OnboardingViewModel>();
        }
        catch (BackupException ex) when (ex.Reason == BackupFailureReason.LocalCleanupFailed)
        {
            // The active database was already erased. Retain an explicit cleanup retry, not a rollback claim.
            _lockState.Configure(true);
            _lockState.Lock();
            if (!IsCurrentRestore(navigationVersion, requestVersion))
            {
                _navigationService.NavigateAndClear<OnboardingViewModel>();
                return;
            }
            ApplyErasedSettingsState(cleanupNeedsRetry: true);
            BackupStatus = "Active local profile and financial data were erased. Some app-managed recovery copies remain; choose Confirm delete local data to retry cleanup. External backup and export files are preserved.";
        }
        catch (Exception ex)
        {
            if (!IsCurrentRestore(navigationVersion, requestVersion)) return;
            IsDeleteLocalDataPending = false;
            BackupStatus = $"Delete local data failed: {ex.Message} Protected optional-service settings, the rate key or cache may already have been removed; check their settings.";
        }
        finally
        {
            if (entered) _dataActionGate.Release();
            if (entered) await ReconcileProviderAfterLocalDataActionAsync(owner, navigationVersion);
        }
    }

    private async Task ReconcileProviderAfterLocalDataActionAsync(PresentationVisitSnapshot owner, long navigationVersion)
    {
        if (!IsCurrentVisit(owner) || !IsCurrentVisit(navigationVersion)) return;
        try
        {
            GatewayConnection?.ReconcileAfterLocalDataAction();
            _liveExchangeRateSession?.ConfigurationChanged();
            if (LiveExchangeRates is not null) await LiveExchangeRates.RefreshAfterLocalDataActionAsync();
        }
        catch (Exception)
        {
            // Cross-store cleanup may already have committed. The child reports protected-store errors safely.
        }
    }

    private void ApplyErasedSettingsState(bool cleanupNeedsRetry)
    {
        _restoreRequestVersion++;
        IsDeleteLocalDataPending = cleanupNeedsRetry;
        IsRestorePending = false;
        IsResetPreferencesPending = false;
        IsExportPersonalDataPending = false;
        PinText = string.Empty;
        BackupRecoveryPassword = string.Empty;
        BackupRecoveryPasswordConfirmation = string.Empty;
        RestoreRecoveryPassword = string.Empty;
        DisposeSelectedBackup();
        SetupStatusText = "Local setup incomplete";
        IsPinEnabled = false;
        IsBiometricEnabled = false;
        SecurityStatus = "PIN lock is optional for Phase 1 local data.";
        IsNotificationsEnabled = false;
        SettingsStatus = string.Empty;
    }

    [RelayCommand]
    private Task RefreshDatabaseSizeAsync()
    {
        if (!CancelPendingDataAction()) return Task.CompletedTask;
        return ReadDatabaseSizeAsync(_navigationVersion);
    }

    private async Task ReadDatabaseSizeAsync(long navigationVersion)
    {
        var owner = _visit.Capture();
        var request = ++_databaseSizeRequestVersion;
        var generation = CurrentGeneration;
        bool IsCurrent() => IsCurrentVisit(owner) && IsCurrentVisit(navigationVersion) &&
            request == _databaseSizeRequestVersion && generation == CurrentGeneration;
        if (!IsCurrent()) return;
        try
        {
            var size = await _backupService.GetDatabaseSizeAsync(owner.Token);
            if (IsCurrent())
                DatabaseSizeText = $"Local database size: {FormatBytes(size)}";
        }
        catch (Exception ex)
        {
            if (IsCurrent())
                DatabaseSizeText = $"Unable to read database size: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SavePinLockAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || !_securityGate.Wait(0)) return;
        var request = ++_securityRequestVersion;
        var generation = _localDataOperations?.Generation ?? 0;
        var wasUnlocked = _lockState.IsUnlocked;
        var pin = PinText;
        var biometric = IsBiometricEnabled && IsBiometricAvailable;
        try
        {
            if (!CancelPendingDataAction()) return;
            await _setupService.SetPinLockAsync(true, pin, biometric);
            if (!SynchronizeCommittedSecurity(true, owner, request, generation, wasUnlocked)) return;
            IsPinEnabled = true;
            IsBiometricEnabled = biometric;
            if (PinText == pin) PinText = string.Empty;
            SecurityStatus = "PIN lock saved. Use Lock now to test unlock.";
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(ex, _appearanceFailure)) throw;
            if (IsCurrentSecurity(owner, request, generation))
                SecurityStatus = $"PIN lock failed: {ex.Message}";
        }
        finally { _securityGate.Release(); }
    }

    [RelayCommand]
    private async Task ToggleBiometricAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || !IsBiometricAvailable || _securityGate.CurrentCount == 0)
            return;
        var request = ++_securityRequestVersion;
        var generation = _localDataOperations?.Generation ?? 0;

        if (IsBiometricEnabled)
        {
            ResetBiometricToggle();
            BiometricAvailabilityText = "Biometric unlock will be disabled when you save the PIN lock.";
            return;
        }

        var approved = await RequestNativeAccessAsync(NativeAccessPurpose.BiometricUnlock, ct: owner.Token);
        if (!IsCurrentSecurity(owner, request, generation)) return;
        if (!approved)
        {
            ResetBiometricToggle();
            BiometricAvailabilityText = "Biometric unlock remains off. Your local PIN is unchanged.";
            return;
        }

        IsBiometricEnabled = true;
        BiometricAvailabilityText = "Biometric unlock will use the system prompt when you choose it on the lock screen.";
    }

    [RelayCommand]
    private async Task DisablePinLockAsync()
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || !_securityGate.Wait(0)) return;
        var request = ++_securityRequestVersion;
        var generation = _localDataOperations?.Generation ?? 0;
        var wasUnlocked = _lockState.IsUnlocked;
        try
        {
            if (!CancelPendingDataAction()) return;
            await _setupService.SetPinLockAsync(false, null, false);
            if (!SynchronizeCommittedSecurity(false, owner, request, generation, wasUnlocked)) return;
            IsPinEnabled = false;
            IsBiometricEnabled = false;
            PinText = string.Empty;
            SecurityStatus = "PIN lock disabled.";
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(ex, _appearanceFailure)) throw;
            if (IsCurrentSecurity(owner, request, generation))
                SecurityStatus = $"Disable failed: {ex.Message}";
        }
        finally { _securityGate.Release(); }
    }

    private bool IsCurrentSecurity(PresentationVisitSnapshot owner, long request, long generation)
        => IsCurrentVisit(owner) && request == _securityRequestVersion &&
           generation == (_localDataOperations?.Generation ?? 0);

    private bool SynchronizeCommittedSecurity(bool enabled, PresentationVisitSnapshot owner,
        long request, long generation, bool wasUnlocked)
    {
        if (IsCurrentSecurity(owner, request, generation) && wasUnlocked && _lockState.IsUnlocked)
        {
            _lockState.Configure(enabled);
            if (enabled) _lockState.Unlock();
            return true;
        }
        // Durable policy may have changed while this visit lost access. A new
        // startup read owns the policy and authentication decision.
        _lockState.Configure(true);
        _lockState.Lock();
        _navigationService.NavigateAndClear<OnboardingViewModel>();
        return false;
    }

    [RelayCommand]
    private void LockNow()
    {
        if (!CancelPendingDataAction()) return;
        if (!_lockState.IsLockRequired)
        {
            SecurityStatus = "Enable PIN lock before locking the app.";
            return;
        }

        _localDataOperations?.InvalidateLifecycle();
        _previewLifetime?.Invalidate();
        _lockState.Lock();
        _navigationService.NavigateTo<LockViewModel>();
    }

    private bool CancelPendingDataAction(AppearanceOrigin? original = null)
    {
        if (original is null)
        {
            var owner = _visit.Capture();
            if (!IsCurrentVisit(owner)) return false;
            // This is a genuine command boundary, never a routine field write.
            if (!_appearance.IsOpen) BeginAppearanceCohort();
            original = CaptureAppearance();
        }
        if (!IsOriginalAppearance(original)) return false;
        _exportRequestVersion++;
        original.DataAction = ++_restoreRequestVersion;
        if (!IsRestorePending && !IsDeleteLocalDataPending
            && !IsResetPreferencesPending && !IsExportPersonalDataPending)
            return IsOriginalAppearance(original);

        var hadBackupAction = IsRestorePending || IsDeleteLocalDataPending;
        var hadPreferenceReset = IsResetPreferencesPending;
        var hadPersonalDataExport = IsExportPersonalDataPending;
        IsRestorePending = false;
        if (!IsOriginalAppearance(original)) return false;
        IsDeleteLocalDataPending = false;
        if (!IsOriginalAppearance(original) || !PublishAppearance(original,
            entry => entry with { IsResetPreferencesPending = false },
            nameof(IsResetPreferencesPending), nameof(ResetPreferencesLabel))) return false;
        IsExportPersonalDataPending = false;
        if (!IsOriginalAppearance(original)) return false;
        RestoreRecoveryPassword = string.Empty;
        if (!IsOriginalAppearance(original)) return false;
        DisposeSelectedBackup();
        if (!IsOriginalAppearance(original)) return false;
        if (hadBackupAction) BackupStatus = "Backup and restore actions are ready.";
        if (!IsOriginalAppearance(original)) return false;
        if (hadPreferenceReset && !PublishAppearance(original,
            entry => entry with { SettingsStatus = "Preference reset canceled." }, nameof(SettingsStatus))) return false;
        if (!IsOriginalAppearance(original)) return false;
        if (hadPersonalDataExport) BackupStatus = "Personal-data export canceled. No file was created.";
        return IsOriginalAppearance(original);
    }

    private static AppTheme ToAppTheme(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => AppTheme.Dark,
        ThemePreference.System => AppTheme.System,
        _ => AppTheme.Light,
    };

    private void ApplyNotificationResult(LocalNotificationRefreshResult result)
    {
        _notificationAuthorizationStatus = result.AuthorizationStatus;
        IsNotificationsSupported = result.AuthorizationStatus != LocalNotificationAuthorizationStatus.Unsupported;
        var isEnabled = result.IsEnabled && result.AuthorizationStatus is
            LocalNotificationAuthorizationStatus.Authorized or
            LocalNotificationAuthorizationStatus.Provisional;
        if (isEnabled)
            IsNotificationsEnabled = true;
        else
            ResetNotificationToggle();
        IsNotificationRetryVisible = result.AuthorizationStatus ==
            LocalNotificationAuthorizationStatus.SettingsRequired;
        NotificationStatus = result.AuthorizationStatus switch
        {
            LocalNotificationAuthorizationStatus.Unsupported =>
                "Local reminders are unavailable on this platform build.",
            LocalNotificationAuthorizationStatus.NotDetermined =>
                "Local reminders are off. Kanakkupilla will ask only after you choose to enable them.",
            LocalNotificationAuthorizationStatus.Denied =>
                "Notification permission was not allowed. Choose Local reminders again to review and retry.",
            LocalNotificationAuthorizationStatus.SettingsRequired =>
                $"Notifications are blocked in {GetPlatformSettingsName()}. "
                    + "Change the app notification setting, then choose Check permission again.",
            _ when IsNotificationsEnabled =>
                $"Local reminders are on. {result.ScheduledCount} pending reminder(s) are scheduled.",
            _ => "System notification access is available; local reminders are off.",
        };
    }

    private Task<bool> RequestNativeAccessAsync(
        NativeAccessPurpose purpose,
        NativeAccessRationaleFrequency frequency = NativeAccessRationaleFrequency.OncePerSession,
        CancellationToken ct = default)
        => _nativeAccessRationale?.RequestAsync(purpose, frequency, ct) ?? Task.FromResult(true);

    private static string GetPlatformSettingsName()
    {
        if (OperatingSystem.IsAndroid()) return "Android Settings";
        if (OperatingSystem.IsIOS()) return "iOS or iPadOS Settings";
        if (OperatingSystem.IsMacOS()) return "macOS System Settings";
        if (OperatingSystem.IsWindows()) return "Windows Settings";
        return "system settings";
    }

    private void ResetNotificationToggle()
    {
        if (IsNotificationsEnabled)
            IsNotificationsEnabled = false;
        else
            OnPropertyChanged(nameof(IsNotificationsEnabled));
    }

    private void ResetBiometricToggle()
    {
        if (IsBiometricEnabled)
            IsBiometricEnabled = false;
        else
            OnPropertyChanged(nameof(IsBiometricEnabled));
    }

    private static ThemePreference ToThemePreference(AppTheme theme) => theme switch
    {
        AppTheme.Dark => ThemePreference.Dark,
        AppTheme.System => ThemePreference.System,
        _ => ThemePreference.Light,
    };

    private static string NormalizeLanguageCode(string? languageCode)
        => languageCode?.Trim().ToLowerInvariant() switch
        {
            "malayalam" => "ml",
            "tamil" => "ta",
            "hindi" => "hi",
            "bengali" => "bn",
            "telugu" => "te",
            "marathi" => "mr",
            "kannada" => "kn",
            "gujarati" => "gu",
            "odia" or "oriya" => "or",
            "punjabi" => "pa",
            "assamese" => "as",
            "en-in" or "english" or null => "en",
            var code => code,
        };

    private static UserFilePickerRequest CreateBackupPickerRequest(
        string suggestedFileName,
        UserFilePurpose purpose) => new(
        "Kanakkupilla encrypted backup",
        suggestedFileName,
        "Kanakkupilla backup",
        "kpbackup",
        "application/vnd.kanakkupilla.backup",
        "public.data",
        purpose);

    private static UserFilePickerRequest CreatePersonalDataPickerRequest(string suggestedFileName) => new(
        "Kanakkupilla personal-data export",
        suggestedFileName,
        "JSON document",
        "json",
        "application/json",
        "public.json",
        UserFilePurpose.PersonalDataExport);

    private static string FormatBackupMetadata(BackupMetadata metadata)
    {
        var localDate = metadata.CreatedAtUtc.ToLocalTime()
            .ToString("g", CultureInfo.CurrentCulture);
        return $"Created {localDate}; app {metadata.AppVersion}; "
            + $"schema {metadata.DatabaseSchemaVersion}; data {FormatBytes(metadata.DatabaseSize)}.";
    }

    private void DisposeSelectedBackup()
    {
        var selectedFile = _selectedBackupFile;
        _selectedBackupFile = null;
        if (!ReferenceEquals(selectedFile, _enteredRestoreFile)) selectedFile?.Dispose();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var size = (double)Math.Max(0, bytes);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.##} {units[unit]}";
    }

    [RelayCommand]
    private void OpenWhatsNew()
        => _overlayCoordinator?.ShowWhatsNew();

    [RelayCommand]
    private void OpenTermsAgreement()
        => _overlayCoordinator?.ShowTerms();

    [RelayCommand]
    private async Task BrowseBackupDestinationFolderAsync()
    {
        var picked = await _userFileService.PickFolderAsync(
            "Select Encrypted Backup Folder",
            UserFilePurpose.BackupSave);
        if (string.IsNullOrWhiteSpace(picked))
            return;

        SaveBackupDestinationSelection(AppBackupProvider.CustomFolder, picked, PreferredBackupCadence);
    }

    public async Task<string?> PickBackupFolderAsync(CancellationToken ct = default)
        => await _userFileService.PickFolderAsync(
            "Select Encrypted Backup Folder",
            UserFilePurpose.BackupSave,
            ct);

    public void SaveBackupDestinationSelection(
        AppBackupProvider provider,
        string? customFolderPath,
        AppBackupCadence cadence)
    {
        if (provider == AppBackupProvider.InnvtOneFuture)
        {
            BackupStatus = "Innvt One Cloud Sync is coming soon as an optional paid subscription. Select a free device or drive folder.";
            return;
        }

        if (_onboardingExperience is null)
        {
            PreferredBackupProvider = provider;
            PreferredBackupCustomPath = provider == AppBackupProvider.CustomFolder ? (customFolderPath?.Trim() ?? string.Empty) : string.Empty;
            PreferredBackupCadence = cadence;
            BackupDestinationSummary = FormatBackupDestinationSummary(provider, PreferredBackupCustomPath, cadence, null);
            BackupStatus = $"Backup preference updated: {BackupDestinationSummary}";
            return;
        }

        try
        {
            var snapshot = _onboardingExperience.UpdateBackupPreference(provider, customFolderPath, cadence);
            ApplyBackupSnapshot(snapshot);
            BackupStatus = $"Backup preference saved: {BackupDestinationSummary}";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            BackupStatus = ex.Message;
        }
    }

    public void ResetBackupDestinationToLocal()
        => SaveBackupDestinationSelection(AppBackupProvider.LocalOnly, null, AppBackupCadence.Daily);

    public async Task<AppBackupSwitchOutcome> SwitchBackupDestinationAsync(
        AppBackupSwitchRequest request,
        IProgress<AppBackupMigrationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TargetProvider == AppBackupProvider.InnvtOneFuture)
        {
            var current = _onboardingExperience?.GetSnapshot();
            var unavailableMsg = "Innvt One Cloud Sync is coming soon as an optional paid subscription. Select a free device or drive folder.";
            BackupStatus = unavailableMsg;
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                unavailableMsg,
                current?.BackupProvider ?? PreferredBackupProvider,
                current?.ResolvedBackupDirectory ?? PreferredBackupResolvedDirectory,
                current?.BackupCadence ?? PreferredBackupCadence);
        }

        if (_backupMigrationService is null)
        {
            if (request.ConflictResolution == AppBackupTargetConflictResolution.Cancel)
            {
                var cancelOutcome = new AppBackupSwitchOutcome(
                    AppBackupMigrationStatus.Cancelled,
                    "Backup destination switch cancelled. Your existing backup remains unchanged.",
                    PreferredBackupProvider,
                    PreferredBackupResolvedDirectory,
                    PreferredBackupCadence,
                    RolledBackCleanly: true);
                BackupStatus = cancelOutcome.Message;
                return cancelOutcome;
            }

            SaveBackupDestinationSelection(request.TargetProvider, request.CustomFolderPath, request.Cadence);
            var resolvedDir = string.IsNullOrWhiteSpace(PreferredBackupResolvedDirectory)
                ? PreferredBackupCustomPath
                : PreferredBackupResolvedDirectory;
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.Succeeded,
                BackupStatus,
                PreferredBackupProvider,
                resolvedDir,
                PreferredBackupCadence,
                LastBackupUtc: LastBackupUtc,
                LastBackupSizeBytes: LastBackupSizeBytes);
        }

        var outcome = await _backupMigrationService.SwitchBackupDestinationAsync(request, progress, ct);
        RefreshBackupDestinationState();
        if (outcome.LastBackupUtc is not null)
            LastBackupUtc = outcome.LastBackupUtc;
        if (outcome.LastBackupSizeBytes is not null)
            LastBackupSizeBytes = outcome.LastBackupSizeBytes;
        BackupStatus = string.IsNullOrWhiteSpace(outcome.AsyncCloudSyncNote)
            ? outcome.Message
            : $"{outcome.Message} {outcome.AsyncCloudSyncNote}";
        if (outcome.IsSuccess)
            await ReadDatabaseSizeAsync(_navigationVersion);
        return outcome;
    }

    public async Task<AppBackupSwitchOutcome> RunBackupNowAsync(CancellationToken ct = default)
    {
        if (_backupMigrationService is null)
        {
            TryWriteConfiguredBackupManifest();
            return new AppBackupSwitchOutcome(
                AppBackupMigrationStatus.DestinationUnavailable,
                "Live snapshot backup service is not active in this session.",
                PreferredBackupProvider,
                PreferredBackupResolvedDirectory,
                PreferredBackupCadence);
        }

        var outcome = await _backupMigrationService.RunBackupNowAsync(ct);
        RefreshBackupDestinationState();
        if (outcome.LastBackupUtc is not null)
            LastBackupUtc = outcome.LastBackupUtc;
        if (outcome.LastBackupSizeBytes is not null)
            LastBackupSizeBytes = outcome.LastBackupSizeBytes;
        BackupStatus = string.IsNullOrWhiteSpace(outcome.AsyncCloudSyncNote)
            ? outcome.Message
            : $"{outcome.Message} {outcome.AsyncCloudSyncNote}";
        if (outcome.IsSuccess)
            await ReadDatabaseSizeAsync(_navigationVersion);
        return outcome;
    }

    private async Task RefreshBackupMetadataAsync(long navigationVersion)
    {
        if (_backupMigrationService is null)
            return;

        try
        {
            var meta = await _backupMigrationService.ReadCurrentBackupMetadataAsync();
            if (!IsCurrentVisit(navigationVersion))
                return;
            LastBackupUtc = meta.LastBackupUtc;
            LastBackupSizeBytes = meta.LastBackupSizeBytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
    }

    private void RefreshBackupDestinationState()
    {
        if (_onboardingExperience is null)
            return;

        ApplyBackupSnapshot(_onboardingExperience.GetSnapshot());
    }

    private void ApplyBackupSnapshot(AppOnboardingSnapshot snapshot)
    {
        DetectedBackupLocations = snapshot.DetectedLocations;
        PreferredBackupProvider = snapshot.BackupProvider;
        PreferredBackupCustomPath = snapshot.BackupCustomPath ?? string.Empty;
        PreferredBackupResolvedDirectory = snapshot.ResolvedBackupDirectory ?? string.Empty;
        PreferredBackupCadence = snapshot.BackupCadence;
        BackupDestinationSummary = FormatBackupDestinationSummary(
            snapshot.BackupProvider,
            snapshot.BackupCustomPath,
            snapshot.BackupCadence,
            snapshot.ResolvedBackupDirectory);
    }

    private void TryWriteConfiguredBackupManifest()
    {
        if (_onboardingExperience is null)
            return;

        if (PreferredBackupProvider is not (AppBackupProvider.LocalOnly or AppBackupProvider.CustomFolder))
            return;

        try
        {
            var targetDir = _onboardingExperience.ResolveBackupDirectory(
                PreferredBackupProvider,
                PreferredBackupCustomPath);
            _onboardingExperience.WriteEncryptedBackupSidecarManifest(
                targetDir,
                PreferredBackupProvider,
                PreferredBackupCadence);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // Cloud sync / ungranted folders must never fail an already written encrypted backup file.
        }
    }

    private static string FormatBackupDestinationSummary(
        AppBackupProvider provider,
        string? customPath,
        AppBackupCadence cadence,
        string? resolvedDir)
    {
        var label = provider switch
        {
            AppBackupProvider.LocalOnly => "This Device Only",
            AppBackupProvider.AppleICloudDrive => "Apple iCloud Drive",
            AppBackupProvider.GoogleDrive => "Google Drive",
            AppBackupProvider.OneDrive => "Microsoft OneDrive",
            AppBackupProvider.CustomFolder => string.IsNullOrWhiteSpace(customPath) ? "Custom Folder" : $"Custom Folder ({customPath})",
            AppBackupProvider.InnvtOneFuture => "Innvt One Cloud Sync (Coming Soon)",
            _ => "This Device Only",
        };
        var cadenceText = provider == AppBackupProvider.LocalOnly ? "On-demand local vault" : $"{cadence} schedule";
        return string.IsNullOrWhiteSpace(resolvedDir)
            ? $"{label} · {cadenceText}"
            : $"{label} · {cadenceText} · {resolvedDir}";
    }
}

public sealed record LanguageChoice(string Code, string Label, AppLanguage Language) : LabeledChoice(Label);
