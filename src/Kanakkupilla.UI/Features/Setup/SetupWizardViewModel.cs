using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class SetupWizardViewModel : ViewModelBase, IBackNavigationHandler
{
    private static readonly string[] StepTitles =
    [
        "Base currency",
        "How do you want to begin?",
        "Protect this app",
        "Ready for Home",
    ];

    private static readonly string[] StepDescriptions =
    [
        "Choose the currency used for household totals. You can still record accounts and transactions in other supported currencies.",
        "Start with a blank local ledger, import a statement, or restore an encrypted Kanakkupilla backup.",
        "App lock is optional. When enabled, your PIN is protected locally and biometrics can unlock it on supported devices.",
        "Your local workspace is ready. Add only the records that are useful to you, when you need them.",
    ];

    private readonly IPhaseOneSetupService _setupService;
    private readonly IBiometricUnlockService _biometricUnlockService;
    private readonly INavigationService _navigationService;
    private readonly IAppLockState _lockState;
    private readonly INativeAccessRationaleState? _nativeAccessRationale;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly PresentationVisit _visit = new();
    private readonly ILocalDataOperationCoordinator? _dataOperations;
    private long _securityRequestVersion;

    public override string Title => "Quick start";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressValue))]
    private int _currentStepIndex;

    [ObservableProperty]
    private string _currentStepTitle = StepTitles[0];

    [ObservableProperty]
    private string _currentStepDescription = StepDescriptions[0];

    [ObservableProperty]
    private string _progressText = "1 of 4";

    [ObservableProperty]
    private bool _canGoBack;

    [ObservableProperty]
    private bool _isLastStep;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBackWhenIdle))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasPartialProgress;

    [ObservableProperty]
    private bool _isAbandonConfirmationVisible;

    [ObservableProperty]
    private string _statusText = "No account or internet connection is required.";

    [ObservableProperty]
    private string _errorText = string.Empty;

    [ObservableProperty]
    private string _nextButtonText = "Continue";

    [ObservableProperty]
    private bool _isCurrencyStep = true;

    [ObservableProperty]
    private bool _isStartMethodStep;

    [ObservableProperty]
    private bool _isAppLockStep;

    [ObservableProperty]
    private bool _isReadyStep;

    [ObservableProperty]
    private Currency _selectedCurrency = Currency.INR;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartEmpty))]
    [NotifyPropertyChangedFor(nameof(IsStartImport))]
    [NotifyPropertyChangedFor(nameof(IsStartRestore))]
    [NotifyPropertyChangedFor(nameof(StartMethodSummary))]
    private QuickStartMethod _selectedStartMethod = QuickStartMethod.NotSelected;

    [ObservableProperty]
    private bool _enablePin;

    [ObservableProperty]
    private string _pin = string.Empty;

    [ObservableProperty]
    private bool _enableBiometric;

    [ObservableProperty]
    private bool _isBiometricAvailable;

    [ObservableProperty]
    private string _biometricAvailabilityText = "Biometric unlock depends on this device.";

    public IReadOnlyList<SelectionChoice<Currency>> CurrencyChoices { get; } =
    [
        new(Currency.INR, "INR - Indian rupee"),
        new(Currency.USD, "USD - US dollar"),
        new(Currency.EUR, "EUR - Euro"),
        new(Currency.GBP, "GBP - British pound"),
        new(Currency.AED, "AED - UAE dirham"),
        new(Currency.SGD, "SGD - Singapore dollar"),
    ];

    public bool IsStartEmpty => SelectedStartMethod == QuickStartMethod.Empty;
    public bool IsStartImport => SelectedStartMethod == QuickStartMethod.Import;
    public bool IsStartRestore => SelectedStartMethod == QuickStartMethod.Restore;
    public int ProgressValue => CurrentStepIndex + 1;

    public string StartMethodSummary => SelectedStartMethod switch
    {
        QuickStartMethod.Import => "Home will be empty until you choose a statement to preview and confirm.",
        QuickStartMethod.Restore => "Home will be empty until you select and authenticate an encrypted backup.",
        QuickStartMethod.ExistingLocalData => "Your existing local records are unchanged.",
        _ => "Home starts empty. No sample balances or transactions will be created.",
    };

    public bool CanHandleBackRequest =>
        IsBusy || CurrentStepIndex > 0 || HasPartialProgress || IsAbandonConfirmationVisible;

    public bool CanGoBackWhenIdle => CanGoBack && !IsBusy;

    public event Action? BackNavigationStateChanged;

    public SetupWizardViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneSetupService setupService,
        IBiometricUnlockService biometricUnlockService,
        INavigationService navigationService,
        IAppLockState lockState,
        INativeAccessRationaleState? nativeAccessRationale = null,
        ILocalDataOperationCoordinator? dataOperations = null)
    {
        _setupService = setupService;
        _biometricUnlockService = biometricUnlockService;
        _navigationService = navigationService;
        _lockState = lockState;
        _nativeAccessRationale = nativeAccessRationale;
        _dataOperations = dataOperations;
        IsBiometricAvailable = _biometricUnlockService.IsAvailable;
        BiometricAvailabilityText = IsBiometricAvailable
            ? "Biometric unlock can be enabled after you set a PIN."
            : "Biometric unlock is unavailable here. PIN lock remains available.";
        UpdateStep();
    }

    public override async Task OnNavigatedToAsync()
    {
        _visit.Enter();
        var owner = _visit.Capture();
        _securityRequestVersion++;
        var generation = _dataOperations?.Generation ?? 0;
        var entered = false;
        IsBusy = true;
        ErrorText = string.Empty;
        try
        {
            await _operationGate.WaitAsync(owner.Token);
            entered = true;
            if (!_visit.IsCurrent(owner)) return;
            var progress = await _setupService.GetQuickStartProgressAsync(owner.Token);
            if (_visit.IsCurrent(owner) && generation == (_dataOperations?.Generation ?? 0))
                ApplyProgress(progress);
        }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(owner) && generation == (_dataOperations?.Generation ?? 0))
                ErrorText = ex.Message;
        }
        finally
        {
            if (entered) _operationGate.Release();
            if (_visit.IsCurrent(owner)) IsBusy = false;
        }
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _securityRequestVersion++;
        _nativeAccessRationale?.TryCancel();
        Pin = string.Empty;
        ErrorText = string.Empty;
        StatusText = string.Empty;
        IsAbandonConfirmationVisible = false;
        IsBusy = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void SelectStartEmpty() => SelectedStartMethod = QuickStartMethod.Empty;

    [RelayCommand]
    private void SelectStartImport() => SelectedStartMethod = QuickStartMethod.Import;

    [RelayCommand]
    private void SelectStartRestore() => SelectedStartMethod = QuickStartMethod.Restore;

    [RelayCommand]
    private async Task ToggleBiometricAsync()
    {
        var owner = _visit.Capture();
        var generation = _dataOperations?.Generation ?? 0;
        if (!_visit.IsCurrent(owner) || IsBusy || !IsBiometricAvailable)
            return;
        var request = ++_securityRequestVersion;

        if (EnableBiometric)
        {
            ResetBiometricToggle();
            BiometricAvailabilityText = "Biometric unlock is off. Your optional local PIN is unchanged.";
            return;
        }

        var approved = _nativeAccessRationale is null
            || await _nativeAccessRationale.RequestAsync(NativeAccessPurpose.BiometricUnlock);
        if (!IsCurrentSecurity(owner, request, generation)) return;
        if (!approved)
        {
            ResetBiometricToggle();
            BiometricAvailabilityText = "Biometric unlock remains off. You can continue with a PIN only.";
            return;
        }

        EnableBiometric = true;
        BiometricAvailabilityText = "The system biometric prompt appears only when you choose biometric unlock.";
    }

    private void ResetBiometricToggle()
    {
        if (EnableBiometric)
            EnableBiometric = false;
        else
            OnPropertyChanged(nameof(EnableBiometric));
    }

    [RelayCommand]
    private void Back()
    {
        if (!_visit.IsCurrent(_visit.Capture()) || IsBusy)
            return;
        if (IsAbandonConfirmationVisible)
        {
            IsAbandonConfirmationVisible = false;
            return;
        }

        if (CurrentStepIndex > 0)
        {
            CurrentStepIndex--;
            UpdateStep();
            return;
        }

        if (HasPartialProgress)
            IsAbandonConfirmationVisible = true;
    }

    public bool HandleBackRequested()
    {
        if (!CanHandleBackRequest)
            return false;

        Back();
        return true;
    }

    partial void OnCurrentStepIndexChanged(int value)
    {
        BackNavigationStateChanged?.Invoke();
    }

    partial void OnHasPartialProgressChanged(bool value) => BackNavigationStateChanged?.Invoke();

    partial void OnIsAbandonConfirmationVisibleChanged(bool value) => BackNavigationStateChanged?.Invoke();

    partial void OnIsBusyChanged(bool value) => BackNavigationStateChanged?.Invoke();

    partial void OnCanGoBackChanged(bool value) => OnPropertyChanged(nameof(CanGoBackWhenIdle));

    [RelayCommand]
    private async Task NextAsync()
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner) || IsBusy || !_operationGate.Wait(0))
            return;

        long request = 0;
        long generation = 0;
        try
        {
            request = ++_securityRequestVersion;
            generation = _dataOperations?.Generation ?? 0;
            var step = (QuickStartStep)CurrentStepIndex;
            var currency = SelectedCurrency;
            var method = SelectedStartMethod;
            var enablePin = EnablePin;
            var pin = Pin.Trim();
            var enableBiometric = enablePin && EnableBiometric && IsBiometricAvailable;
            var wasUnlocked = _lockState.IsUnlocked;
            IsBusy = true;
            if (!IsCurrentSecurity(owner, request, generation)) return;
            ErrorText = string.Empty;
            switch (step)
            {
                case QuickStartStep.BaseCurrency:
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    await _setupService.SaveQuickStartCurrencyAsync(currency);
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    StatusText = $"{currency} saved as the base currency.";
                    break;

                case QuickStartStep.StartMethod:
                    if (method == QuickStartMethod.NotSelected)
                        throw new InvalidOperationException("Choose how you want to begin.");
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    await _setupService.SaveQuickStartMethodAsync(method);
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    StatusText = "Start method saved locally.";
                    break;

                case QuickStartStep.AppLock:
                    if (enablePin && pin.Length < 4)
                        throw new InvalidOperationException("PIN must be at least 4 digits.");
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    await _setupService.SaveQuickStartLockAsync(
                        enablePin,
                        string.IsNullOrWhiteSpace(pin) ? null : pin,
                        enableBiometric);
                    if (!SynchronizeCommittedSecurity(enablePin, owner, request, generation, wasUnlocked)) return;
                    Pin = string.Empty;
                    StatusText = enablePin ? "Local app lock enabled." : "App lock skipped. You can enable it in Settings.";
                    break;

                case QuickStartStep.Home:
                    if (!IsCurrentSecurity(owner, request, generation)) return;
                    await _setupService.CompleteQuickStartAsync();
                    if (!IsCurrentSecurity(owner, request, generation) || !_lockState.IsUnlocked) return;
                    _navigationService.NavigateAndClear<DashboardViewModel>();
                    return;
            }

            if (!IsCurrentSecurity(owner, request, generation)) return;
            HasPartialProgress = true;
            CurrentStepIndex = (int)step + 1;
            UpdateStep();
        }
        catch (Exception ex)
        {
            if (IsCurrentSecurity(owner, request, generation)) ErrorText = ex.Message;
        }
        finally
        {
            _operationGate.Release();
            if (_visit.IsCurrent(owner)) IsBusy = false;
        }
    }

    private bool IsCurrentSecurity(PresentationVisitSnapshot owner, long request, long generation)
        => _visit.IsCurrent(owner) && request == _securityRequestVersion &&
           generation == (_dataOperations?.Generation ?? 0);

    private bool SynchronizeCommittedSecurity(bool enabled, PresentationVisitSnapshot owner,
        long request, long generation, bool wasUnlocked)
    {
        if (IsCurrentSecurity(owner, request, generation) && wasUnlocked && _lockState.IsUnlocked)
        {
            _lockState.Configure(enabled);
            if (enabled) _lockState.Unlock();
            return true;
        }
        // A completed write owns durable policy, but an old visit cannot grant access.
        // A new startup visit must read and authenticate the current policy.
        _lockState.Configure(true);
        _lockState.Lock();
        _navigationService.NavigateAndClear<OnboardingViewModel>();
        return false;
    }

    [RelayCommand]
    private void KeepSettingUp() => IsAbandonConfirmationVisible = false;

    [RelayCommand]
    private void ConfirmLeaveSetup()
    {
        if (!_visit.IsCurrent(_visit.Capture()) || IsBusy)
            return;
        IsAbandonConfirmationVisible = false;
        if (!_navigationService.TryGoBack())
            _navigationService.NavigateAndClear<DashboardViewModel>();
    }

    private void ApplyProgress(QuickStartProgressDto progress)
    {
        IsAbandonConfirmationVisible = false;
        HasPartialProgress = progress.HasPartialProgress;
        SelectedCurrency = progress.BaseCurrency;
        SelectedStartMethod = progress.StartMethod;
        EnablePin = progress.SecuritySettings.IsPinEnabled;
        EnableBiometric = progress.SecuritySettings.IsBiometricEnabled && IsBiometricAvailable;
        Pin = string.Empty;
        CurrentStepIndex = Math.Clamp(progress.ResumeStepIndex, 0, StepTitles.Length - 1);
        StatusText = progress.State switch
        {
            SetupState.Completed => "Quick start is complete. Your local data and choices are unchanged.",
            SetupState.InProgress => "Your saved quick-start progress was restored from this device.",
            _ => "No account or internet connection is required.",
        };
        UpdateStep();
    }

    private void UpdateStep()
    {
        CurrentStepTitle = StepTitles[CurrentStepIndex];
        CurrentStepDescription = StepDescriptions[CurrentStepIndex];
        ProgressText = $"{CurrentStepIndex + 1} of {StepTitles.Length}";
        CanGoBack = CurrentStepIndex > 0;
        IsLastStep = CurrentStepIndex == StepTitles.Length - 1;
        NextButtonText = IsLastStep ? "Go to Home" : "Continue";
        ErrorText = string.Empty;

        IsCurrencyStep = CurrentStepIndex == (int)QuickStartStep.BaseCurrency;
        IsStartMethodStep = CurrentStepIndex == (int)QuickStartStep.StartMethod;
        IsAppLockStep = CurrentStepIndex == (int)QuickStartStep.AppLock;
        IsReadyStep = CurrentStepIndex == (int)QuickStartStep.Home;
    }
}
