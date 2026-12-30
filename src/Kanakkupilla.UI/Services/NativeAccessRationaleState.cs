using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kanakkupilla.UI.Services;

public enum NativeAccessPurpose
{
    LocalNotifications = 0,
    BiometricUnlock = 1,
    BackupSave = 2,
    BackupRestore = 3,
    PersonalDataExport = 4,
    StatementImport = 5,
    ReportExport = 6,
    GenericFileOpen = 7,
    GenericFileSave = 8,
}

public enum NativeAccessRationaleFrequency
{
    OncePerSession = 0,
    EveryRequest = 1,
}

public interface INativeAccessRationaleState
{
    bool IsVisible { get; }
    NativeAccessPurpose? CurrentPurpose { get; }
    string Title { get; }
    string Body { get; }
    string PrivacyNote { get; }
    string ContinueLabel { get; }
    string CancelLabel { get; }
    ICommand ContinueCommand { get; }
    ICommand CancelCommand { get; }

    Task<bool> RequestAsync(
        NativeAccessPurpose purpose,
        NativeAccessRationaleFrequency frequency = NativeAccessRationaleFrequency.OncePerSession,
        CancellationToken ct = default);

    bool TryCancel();
}

/// <summary>
/// Owns the one-at-a-time educational step shown immediately before a native permission prompt
/// or system document picker. Accepted purposes are remembered only for the current app process.
/// </summary>
public sealed class NativeAccessRationaleState : ObservableObject, INativeAccessRationaleState
{
    private readonly object _gate = new();
    private readonly ILocalizationService _localization;
    private readonly HashSet<NativeAccessPurpose> _acknowledged = [];
    private TaskCompletionSource<bool>? _pendingCompletion;
    private bool _isVisible;
    private NativeAccessPurpose? _currentPurpose;
    private string _title = string.Empty;
    private string _body = string.Empty;
    private string _privacyNote = string.Empty;
    private string _continueLabel = string.Empty;
    private string _cancelLabel = string.Empty;

    public NativeAccessRationaleState(ILocalizationService localization)
    {
        _localization = localization;
        ContinueCommand = new RelayCommand(Continue);
        CancelCommand = new RelayCommand(() => TryCancel());
    }

    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public NativeAccessPurpose? CurrentPurpose
    {
        get => _currentPurpose;
        private set => SetProperty(ref _currentPurpose, value);
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Body
    {
        get => _body;
        private set => SetProperty(ref _body, value);
    }

    public string PrivacyNote
    {
        get => _privacyNote;
        private set => SetProperty(ref _privacyNote, value);
    }

    public string ContinueLabel
    {
        get => _continueLabel;
        private set => SetProperty(ref _continueLabel, value);
    }

    public string CancelLabel
    {
        get => _cancelLabel;
        private set => SetProperty(ref _cancelLabel, value);
    }

    public ICommand ContinueCommand { get; }
    public ICommand CancelCommand { get; }

    public async Task<bool> RequestAsync(
        NativeAccessPurpose purpose,
        NativeAccessRationaleFrequency frequency = NativeAccessRationaleFrequency.OncePerSession,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        TaskCompletionSource<bool> completion;
        lock (_gate)
        {
            if (frequency == NativeAccessRationaleFrequency.OncePerSession
                && _acknowledged.Contains(purpose))
                return true;

            if (_pendingCompletion is not null)
                throw new InvalidOperationException("Another native-access explanation is already active.");

            completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingCompletion = completion;
        }

        var content = CreateContent(purpose);
        CurrentPurpose = purpose;
        Title = content.Title;
        Body = content.Body;
        PrivacyNote = content.PrivacyNote;
        ContinueLabel = content.ContinueLabel;
        CancelLabel = Localize("Action.NotNow", "Not now");
        IsVisible = true;

        using var registration = ct.Register(() => Complete(false, acknowledge: false));
        return await completion.Task.ConfigureAwait(false);
    }

    public bool TryCancel() => Complete(false, acknowledge: false);

    private void Continue() => Complete(true, acknowledge: true);

    private bool Complete(bool result, bool acknowledge)
    {
        if (Avalonia.Application.Current is not null && !Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Complete(result, acknowledge));
            return true;
        }

        TaskCompletionSource<bool>? completion;
        NativeAccessPurpose? purpose;
        lock (_gate)
        {
            completion = _pendingCompletion;
            if (completion is null)
                return false;

            _pendingCompletion = null;
            purpose = CurrentPurpose;
            if (acknowledge && purpose is not null)
                _acknowledged.Add(purpose.Value);
        }

        IsVisible = false;
        CurrentPurpose = null;
        completion.TrySetResult(result);
        return true;
    }

    private NativeAccessRationaleContent CreateContent(NativeAccessPurpose purpose)
    {
        var platform = GetPlatformName();
        return purpose switch
        {
            NativeAccessPurpose.LocalNotifications => new(
                Localize("Permission.Notifications.Title", "Allow private local reminders?"),
                string.Format(
                    Localize(
                        "Permission.Notifications.Body",
                        "Kanakkupilla will next ask {0} to allow reminders created from financial dates stored on this device."),
                    platform),
                Localize(
                    "Permission.Notifications.Privacy",
                    "No data is sent online. Notification previews exclude names, balances, amounts, and due details."),
                Localize("Action.EnableReminders", "Continue to system permission")),
            NativeAccessPurpose.BiometricUnlock => new(
                Localize("Permission.Biometric.Title", "Use device biometrics for unlock?"),
                string.Format(
                    Localize(
                        "Permission.Biometric.Body",
                        "When you choose biometric unlock, {0} verifies your fingerprint or face. Kanakkupilla receives only success or cancellation."),
                    platform),
                Localize(
                    "Permission.Biometric.Privacy",
                    "Your biometric data stays with the operating system, and your local PIN remains available."),
                Localize("Permission.Biometric.Continue", "Allow biometric unlock")),
            NativeAccessPurpose.BackupSave => FileContent(purpose,
                "Save an encrypted backup?",
                "The system picker lets you choose one destination for the encrypted .kpbackup file.",
                "Kanakkupilla cannot browse other files. Deleting app data does not delete a backup saved outside the app.",
                "Choose backup location"),
            NativeAccessPurpose.BackupRestore => FileContent(purpose,
                "Choose an encrypted backup?",
                "The system picker grants Kanakkupilla access only to the .kpbackup file you select.",
                "The file is authenticated before restore, and current data is unchanged until you explicitly confirm replacement.",
                "Choose backup file"),
            NativeAccessPurpose.PersonalDataExport => FileContent(purpose,
                "Choose where to save personal data?",
                "The system picker lets you choose one destination for the JSON export.",
                "This export is readable and not encrypted. Continue only when the destination is trusted.",
                "Choose trusted location"),
            NativeAccessPurpose.StatementImport => FileContent(purpose,
                "Choose a statement file?",
                "The system picker grants Kanakkupilla access only to the statement file you select.",
                "The first step creates a local preview only. No ledger data changes until you review and confirm reconciliation.",
                "Choose statement file"),
            NativeAccessPurpose.ReportExport => FileContent(purpose,
                "Choose where to save this report?",
                "The system picker lets you choose one destination for the report.",
                "The exported file contains the financial values shown in the report and is not an encrypted backup.",
                "Choose report location"),
            NativeAccessPurpose.GenericFileOpen => FileContent(purpose,
                "Choose a file?",
                "The system picker grants Kanakkupilla access only to the file you select.",
                "Canceling the picker makes no change to local data.",
                "Choose file"),
            _ => FileContent(purpose,
                "Choose where to save the file?",
                "The system picker lets you choose one destination.",
                "Kanakkupilla cannot browse other files. Canceling creates nothing.",
                "Choose location"),
        };
    }

    private NativeAccessRationaleContent FileContent(
        NativeAccessPurpose purpose,
        string title,
        string body,
        string privacyNote,
        string continueLabel) => new(
            Localize($"Permission.{purpose}.Title", title),
            Localize($"Permission.{purpose}.Body", body),
            Localize($"Permission.{purpose}.Privacy", privacyNote),
            Localize($"Permission.{purpose}.Continue", continueLabel));

    private string Localize(string key, string fallback)
        => _localization.GetString(key, fallback);

    private static string GetPlatformName()
    {
        if (OperatingSystem.IsAndroid()) return "Android";
        if (OperatingSystem.IsIOS()) return "iOS or iPadOS";
        if (OperatingSystem.IsMacOS()) return "macOS";
        if (OperatingSystem.IsWindows()) return "Windows";
        return "the operating system";
    }

    private sealed record NativeAccessRationaleContent(
        string Title,
        string Body,
        string PrivacyNote,
        string ContinueLabel);
}
