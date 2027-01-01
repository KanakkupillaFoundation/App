using Avalonia.Automation;
using Avalonia.Controls;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Avalonia.Controls;

namespace Kanakkupilla.UI.Views;

public enum LocalStartupRefusalReason
{
    ProtectedProfile,
    DatabaseKeyUnavailable,
    DesktopConfiguration,
    MobileIdentity,
    ProfileAlreadyInUse,
    ProfileOwnershipUnverified,
    ProfileAccessUnavailable,
}

/// <summary>Safe startup refusal that does not require a composed application service graph.</summary>
public partial class LocalStartupRefusalView : UserControl
{
    private StartupDatabaseRecoveryHandlers? _recoveryHandlers;
    private bool _isActionRunning;
    private InnvtStartupRecoveryHost? _recoveryHost;

    internal Task? ActiveRecoveryTask { get; private set; }

    public LocalStartupRefusalView() : this(expectedRefusal: true) { }

    public LocalStartupRefusalView(
        bool expectedRefusal,
        LocalStartupRefusalReason reason = LocalStartupRefusalReason.ProtectedProfile,
        StartupDatabaseRecoveryHandlers? recoveryHandlers = null)
    {
        InitializeComponent();
        SetExpectedRefusal(expectedRefusal, reason, recoveryHandlers);
    }

    public void SetExpectedRefusal(
        bool expectedRefusal,
        LocalStartupRefusalReason reason = LocalStartupRefusalReason.ProtectedProfile,
        StartupDatabaseRecoveryHandlers? recoveryHandlers = null)
    {
        _recoveryHandlers = recoveryHandlers;
        var (accessibleName, heading, accessibleHeading, summary, nextStep, showRecoveryAdvice) =
            (expectedRefusal, reason) switch
            {
                (true, LocalStartupRefusalReason.DatabaseKeyUnavailable) => (
                    "Kanakkupilla startup recovery",
                    "Your local data couldn't be opened",
                    "Local data recovery or archive",
                    "Kanakkupilla found your saved local financial data on this device, but couldn't open it automatically.",
                    "Move your existing access once to keep everything you saved, or safely archive it to start fresh.",
                    false),
                (true, LocalStartupRefusalReason.ProtectedProfile) => (
                    "Kanakkupilla local startup recovery",
                    "Your local data couldn't be opened",
                    "Local data needs attention",
                    "Kanakkupilla couldn't safely start this local profile.",
                    "Close other copies of Kanakkupilla, then reopen this app.",
                    true),
                (true, LocalStartupRefusalReason.DesktopConfiguration) => (
                    "Kanakkupilla local startup recovery",
                    "The development profile isn't configured",
                    "Local data needs attention",
                    "Kanakkupilla needs an explicit, separate development profile before it can start.",
                    "Start Kanakkupilla using the configured development launcher.",
                    false),
                (true, LocalStartupRefusalReason.MobileIdentity) => (
                    "Kanakkupilla app identity mismatch",
                    "This build doesn't match the running app",
                    "App identity needs attention",
                    "This build's app identity does not match the running app.",
                    "Use the matching Kanakkupilla build and keep your existing local data.",
                    false),
                (true, LocalStartupRefusalReason.ProfileAlreadyInUse) => (
                    "Kanakkupilla profile already in use",
                    "This local profile is already open",
                    "Local profile already in use",
                    "Kanakkupilla can't open the same local profile in another copy.",
                    "Close other copies of Kanakkupilla, then reopen this app.",
                    false),
                (true, LocalStartupRefusalReason.ProfileOwnershipUnverified) => (
                    "Kanakkupilla safe profile access unavailable",
                    "Safe access couldn't be verified",
                    "Safe profile access needs attention",
                    "Kanakkupilla couldn't verify exclusive, safe access to this local profile.",
                    "Close this app and contact support before trying to open this profile again.",
                    false),
                (true, LocalStartupRefusalReason.ProfileAccessUnavailable) => (
                    "Kanakkupilla profile access unavailable",
                    "This local profile isn't accessible",
                    "Local profile access needs attention",
                    "Kanakkupilla couldn't access this local profile safely.",
                    "Close this app and ask for help checking device access permissions. Keep your existing local data.",
                    false),
                _ => (
                    "Kanakkupilla startup failure",
                    "Kanakkupilla couldn't start",
                    "Application startup failed",
                    "An application error prevented startup. Your local profile has not been admitted.",
                    "Close the app after its work has settled, then contact support if it still cannot start.",
                    false),
            };
        AutomationProperties.SetName(this, accessibleName);
        StartupRefusalHeading.Text = heading;
        AutomationProperties.SetName(StartupRefusalHeading, accessibleHeading);
        StartupFailureSummary.Text = summary;
        StartupFailureNextStep.Text = nextStep;
        StartupFailureRecoveryAdvice.IsVisible = showRecoveryAdvice;

        var showKeyRecovery = expectedRefusal
            && reason == LocalStartupRefusalReason.DatabaseKeyUnavailable
            && recoveryHandlers is not null;
        if (showKeyRecovery)
        {
            StartupRefusalHeroCard.IsVisible = false;
            BuildDatabaseKeyRecoveryControls(recoveryHandlers!);
            DatabaseKeyRecoveryActionsPanel.IsVisible = true;
        }
        else
        {
            ClearDatabaseKeyRecoveryControls();
            DatabaseKeyRecoveryActionsPanel.IsVisible = false;
            StartupRefusalHeroCard.IsVisible = true;
        }
        UpdateBusyState();
    }

    private void BuildDatabaseKeyRecoveryControls(StartupDatabaseRecoveryHandlers handlers)
    {
        ClearDatabaseKeyRecoveryControls();

        var summary = handlers.CanMigrateLegacyKeychain
            ? "Kanakkupilla found your saved financial data from an earlier installation on this device. Move your existing access once to keep everything you saved, or safely archive it to start fresh — nothing is deleted."
            : "Kanakkupilla found your saved financial data on this device, but couldn't unlock it automatically. You can archive the previous files safely to start fresh — nothing is deleted.";

        var detailDiagnostics = handlers.CanMigrateLegacyKeychain
            ? "Reason: DatabaseKeyUnavailable (LegacyMigrationAvailable)\n" +
              "Storage engine: Encrypted SQLCipher local database protected by an earlier macOS Keychain master key.\n" +
              "Recovery path: Migrate the legacy Keychain key once into local vault custody, or archive the existing SQLCipher files with a SHA-256 manifest to ArchivedProfiles and reset onboarding state."
            : "Reason: DatabaseKeyUnavailable (KeychainUnavailable)\n" +
              "Storage engine: Encrypted SQLCipher local database protected by local vault key custody.\n" +
              "Recovery path: Unlock or restore host key custody, or archive the existing SQLCipher files with a SHA-256 manifest to ArchivedProfiles and reset onboarding state.";

        _recoveryHost = new InnvtStartupRecoveryHost
        {
            Name = "StartupRecoveryHost",
            AppDisplayName = "Kanakkupilla",
            LogoContent = Kanakkupilla.UI.Features.Onboarding.OnboardingLogoHelper.CreateLogoBadge(36),
            Reason = handlers.CanMigrateLegacyKeychain
                ? InnvtStartupRecoveryReason.LegacyMigrationAvailable
                : InnvtStartupRecoveryReason.KeychainUnavailable,
            ErrorTitle = "Your local data couldn't be opened",
            ErrorSummary = summary,
            DetailDiagnostics = detailDiagnostics,
            ArchiveDestinationPreview =
                "Existing profile database files will be moved safely to ArchivedProfiles — nothing is deleted.",
            CanRetry = false,
            CanMigrateLegacyKey = handlers.CanMigrateLegacyKeychain,
            CanArchiveAndStartFresh = true,
        };
        _recoveryHost.MigrateLegacyRequested += OnMigrateVaultRequested;
        _recoveryHost.ArchiveAndStartFreshRequested += OnArchiveRequested;
        _recoveryHost.QuitRequested += OnQuitRequested;
        DatabaseKeyRecoveryActionsPanel.Children.Add(_recoveryHost);
    }

    private void ClearDatabaseKeyRecoveryControls()
    {
        if (_recoveryHost is not null)
        {
            _recoveryHost.MigrateLegacyRequested -= OnMigrateVaultRequested;
            _recoveryHost.ArchiveAndStartFreshRequested -= OnArchiveRequested;
            _recoveryHost.QuitRequested -= OnQuitRequested;
            _recoveryHost = null;
        }
        DatabaseKeyRecoveryActionsPanel.Children.Clear();
    }

    private void OnMigrateVaultRequested(object? sender, EventArgs e)
    {
        if (_isActionRunning || _recoveryHandlers is not { CanMigrateLegacyKeychain: true } handlers)
            return;

        ActiveRecoveryTask = RunRecoveryActionAsync(
            () => handlers.MigrateLegacyKeychainAsync(),
            handlers.RelaunchApplication,
            "Migrating existing vault key once...");
    }

    private void OnArchiveRequested(object? sender, EventArgs e)
    {
        if (_isActionRunning || _recoveryHandlers is not { } handlers)
            return;

        ActiveRecoveryTask = RunRecoveryActionAsync(
            () => handlers.ArchiveAndResetAsync(),
            handlers.RelaunchApplication,
            "Safely archiving existing profile files...");
    }

    private void OnQuitRequested(object? sender, EventArgs e)
    {
        if (_isActionRunning)
            return;

        _recoveryHandlers?.QuitApplication?.Invoke();
    }

    private async Task RunRecoveryActionAsync(
        Func<Task<StartupRecoveryOutcome>> action,
        Action? relaunch,
        string busyMessage)
    {
        _isActionRunning = true;
        UpdateBusyState(busyMessage);
        if (_recoveryHost is not null)
            _recoveryHost.StatusMessage = null;
        try
        {
            var outcome = await action();
            if (_recoveryHost is not null)
            {
                _recoveryHost.StatusMessage = string.IsNullOrWhiteSpace(outcome.Message)
                    ? null
                    : outcome.Message;
            }
            if (outcome.Succeeded)
                relaunch?.Invoke();
        }
        catch (Exception ex)
        {
            if (_recoveryHost is not null)
                _recoveryHost.StatusMessage = $"Recovery failed safely without altering your data: {ex.Message}";
        }
        finally
        {
            _isActionRunning = false;
            UpdateBusyState();
        }
    }

    private void UpdateBusyState(string? busyMessage = null)
    {
        if (_recoveryHost is null)
            return;

        _recoveryHost.IsBusy = _isActionRunning;
        _recoveryHost.BusyMessage = _isActionRunning ? busyMessage : null;
    }
}
