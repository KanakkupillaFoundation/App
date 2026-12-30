using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class StatementImportViewModel : ViewModelBase
{
    private readonly IAppWorkLifetime? _work;
    private readonly INavigationService _navigationService;
    private readonly IStatementImportService _statementImportService;
    private readonly IAccountService _accountService;
    private readonly IUserFileService _userFileService;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly IStatementImportPreviewLifetime? _previewLifetime;

    public override string Title => "Import Statement";

    [ObservableProperty]
    private AccountChoice? _selectedAccount;

    [ObservableProperty]
    private StatementImportFormatChoice _selectedFormat;

    [ObservableProperty]
    private bool _isCsvFormat;

    [ObservableProperty]
    private string _periodStartText = string.Empty;

    [ObservableProperty]
    private string _periodEndText = string.Empty;

    [ObservableProperty]
    private string _openingBalanceText = "0.00";

    [ObservableProperty]
    private string _closingBalanceText = "0.00";

    [ObservableProperty]
    private string _selectedFileName = "No file selected";

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _statementMovementText = string.Empty;

    [ObservableProperty]
    private string _ledgerOpeningText = string.Empty;

    [ObservableProperty]
    private string _projectedClosingText = string.Empty;

    [ObservableProperty]
    private string _resolutionSummary = string.Empty;

    [ObservableProperty]
    private string _sourceDetailText = string.Empty;

    [ObservableProperty]
    private string _categoryDisclosureText = string.Empty;

    [ObservableProperty]
    private bool _hasFallbackCategories;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasPreview;

    [ObservableProperty]
    private bool _canConfirm;

    private StatementImportPreviewDto? _preview;
    private bool _isApplyingPreview;
    private int _requestVersion;
    private readonly PresentationVisit _visit = new();
    private long _operationVersion;

    public ObservableCollection<AccountChoice> AccountChoices { get; } = new();
    public IReadOnlyList<StatementImportFormatChoice> FormatChoices { get; } =
    [
        new("OFX / QFX", StatementImportFileFormat.Ofx),
        new("Kanakkupilla CSV", StatementImportFileFormat.KanakkupillaCsv),
    ];
    public ObservableCollection<StatementImportRowItemViewModel> PreviewRows { get; } = new();

    public StatementImportViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IStatementImportService statementImportService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService accountService,
        IUserFileService userFileService,
        TimeProvider timeProvider,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        IStatementImportPreviewLifetime? previewLifetime = null,
        IAppWorkLifetime? work = null)
    {
        _work = work;
        _navigationService = navigationService;
        _statementImportService = statementImportService;
        _accountService = accountService;
        _userFileService = userFileService;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
        _previewLifetime = previewLifetime;
        _selectedFormat = FormatChoices[0];
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        _periodStartText = new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
        _periodEndText = today.ToString("yyyy-MM-dd");
    }

    public override async Task OnNavigatedToAsync()
    {
        _visit.Enter();
        var owner = _visit.Capture();
        var version = ++_requestVersion;
        IReadOnlyList<AccountSummaryDto> accounts;
        try { accounts = await _accountService.GetAllAsync(owner.Token); }
        catch (OperationCanceledException) when (owner.Token.IsCancellationRequested) { return; }
        if (!IsCurrentVisit(owner) || version != _requestVersion)
            return;
        AccountChoices.Clear();
        foreach (var account in accounts.Where(account => !account.IsArchived))
        {
            AccountChoices.Add(new AccountChoice(
                account.Id,
                $"{account.Name} · {account.Currency}",
                account.CurrentBalance,
                account.Currency));
        }

        SelectedAccount ??= AccountChoices.FirstOrDefault();
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        PeriodStartText = new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
        PeriodEndText = today.ToString("yyyy-MM-dd");
        OpeningBalanceText = "0.00";
        ClosingBalanceText = "0.00";
        StatusText = AccountChoices.Count == 0
            ? "Create an active account before importing a statement."
            : string.Empty;
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _operationVersion++;
        ResetPreview();
        PreviewFileCommand.Cancel();
        AccountChoices.Clear();
        SelectedAccount = null;
        SelectedFileName = "No file selected";
        PeriodStartText = string.Empty;
        PeriodEndText = string.Empty;
        OpeningBalanceText = string.Empty;
        ClosingBalanceText = string.Empty;
        StatusText = string.Empty;
        IsBusy = false;
        return Task.CompletedTask;
    }

    private bool IsCurrentVisit(PresentationVisitSnapshot owner)
        => _work?.IsClosing != true && _visit.IsCurrent(owner);

    [RelayCommand]
    private Task PreviewFileAsync(CancellationToken ct)
        => _work is null ? PreviewFileCoreAsync(ct) : _work.RunAsync(PreviewFileCoreAsync, ct);

    private async Task PreviewFileCoreAsync(CancellationToken ct)
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || IsBusy)
            return;

        var account = SelectedAccount;
        if (account is null)
        {
            StatusText = "Choose an active account.";
            return;
        }

        StatementImportRequest? request = null;
        var isCsvFormat = IsCsvFormat;
        if (isCsvFormat)
        {
            var validation = TryCreateRequest(out request);
            if (validation is not null)
            {
                StatusText = validation;
                return;
            }
        }

        IsBusy = true;
        ResetPreview();
        var version = _requestVersion;
        var operation = ++_operationVersion;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, owner.Token);
        ct = cancellation.Token;
        IUserFile? source = null;
        try
        {
            source = await _userFileService.OpenFileAsync(
                CreatePickerRequest(isCsvFormat),
                ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentVisit(owner) || version != _requestVersion)
                return;
            if (source is null)
            {
                StatusText = "Statement selection canceled. Nothing was imported.";
                return;
            }

            SelectedFileName = source.Name;
            await using var stream = await source.OpenReadAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentVisit(owner) || version != _requestVersion)
                return;
            var preview = isCsvFormat
                ? await _statementImportService.PreviewAsync(stream, source.Name, request!, ct)
                : await _statementImportService.PreviewOfxAsync(
                    stream,
                    source.Name,
                    account.Id,
                    ct);
            await ApplyPreviewAsync(preview, version, ct, owner);
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentVisit(owner) && version == _requestVersion)
                StatusText = "Statement preview canceled. Nothing was imported.";
        }
        catch (Exception exception)
        {
            if (IsCurrentVisit(owner) && version == _requestVersion)
                StatusText = $"Preview failed: {exception.Message}";
        }
        finally
        {
            source?.Dispose();
            if (IsCurrentVisit(owner) && operation == _operationVersion) IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ConfirmImportAsync(CancellationToken ct)
    {
        var owner = _visit.Capture();
        if (!IsCurrentVisit(owner) || IsBusy || _preview?.CanCommit != true)
            return;

        var version = _requestVersion;
        var operation = ++_operationVersion;
        var previewId = _preview.PreviewId;
        try
        {
            IsBusy = true;
            if (!IsCurrentVisit(owner) || version != _requestVersion || operation != _operationVersion) return;
            CanConfirm = false;
            if (!IsCurrentVisit(owner) || version != _requestVersion || operation != _operationVersion) return;
            var result = await _statementImportService.CommitAsync(previewId, ct);
            if (!IsCurrentVisit(owner) || version != _requestVersion)
                return;
            StatusText = $"Statement reconciled: {result.ImportedCount} imported, " +
                         $"{result.MatchedCount} matched, {result.DuplicateCount} duplicates skipped.";
            _preview = null;
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentVisit(owner) && version == _requestVersion)
            {
                ResetPreview();
                StatusText = "Statement import canceled. Review a fresh preview before confirming again.";
            }
        }
        catch (Exception exception)
        {
            if (!IsCurrentVisit(owner) || version != _requestVersion)
                return;
            ResetPreview();
            StatusText = $"Import could not be confirmed: {exception.Message} Preview the file again before another confirmation.";
        }
        finally
        {
            if (IsCurrentVisit(owner) && operation == _operationVersion) IsBusy = false;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (_visit.IsCurrent(_visit.Capture()))
            _navigationService.GoBackOrNavigateAndClear<TransactionListViewModel>();
    }

    partial void OnSelectedAccountChanged(AccountChoice? value)
    {
        ResetPreview();
        StatusText = string.Empty;
    }
    partial void OnSelectedFormatChanged(StatementImportFormatChoice value)
    {
        IsCsvFormat = value.Format == StatementImportFileFormat.KanakkupillaCsv;
        ResetPreview();
    }

    partial void OnPeriodStartTextChanged(string value)
    {
        if (!_isApplyingPreview)
            ResetPreview();
    }

    partial void OnPeriodEndTextChanged(string value)
    {
        if (!_isApplyingPreview)
            ResetPreview();
    }

    partial void OnOpeningBalanceTextChanged(string value)
    {
        if (!_isApplyingPreview)
            ResetPreview();
    }

    partial void OnClosingBalanceTextChanged(string value)
    {
        if (!_isApplyingPreview)
            ResetPreview();
    }

    private string? TryCreateRequest(out StatementImportRequest? request)
    {
        request = null;
        if (SelectedAccount is null)
            return "Choose an active account.";
        if (!TryParseDate(PeriodStartText, out var periodStart) ||
            !TryParseDate(PeriodEndText, out var periodEnd))
        {
            return "Enter statement dates as YYYY-MM-DD.";
        }
        if (periodStart > periodEnd)
            return "The statement start date cannot be after its end date.";
        if (!TryParseMoney(OpeningBalanceText, out var opening) ||
            !TryParseMoney(ClosingBalanceText, out var closing))
        {
            return "Enter opening and closing balances with no more than two decimal places.";
        }

        request = new StatementImportRequest(
            SelectedAccount.Id,
            periodStart,
            periodEnd,
            opening,
            closing);
        return null;
    }

    private async Task ApplyPreviewAsync(
        StatementImportPreviewDto preview,
        int version,
        CancellationToken ct,
        PresentationVisitSnapshot owner)
    {
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            preview.Rows.Select(row => row.TransactionType),
            ct);
        ct.ThrowIfCancellationRequested();
        if (!IsCurrentVisit(owner) || version != _requestVersion)
            return;
        _isApplyingPreview = true;
        try
        {
            PeriodStartText = preview.PeriodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            PeriodEndText = preview.PeriodEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            OpeningBalanceText = preview.StatementOpeningBalance.ToString("F2", CultureInfo.InvariantCulture);
            ClosingBalanceText = preview.StatementClosingBalance.ToString("F2", CultureInfo.InvariantCulture);
        }
        finally
        {
            _isApplyingPreview = false;
        }

        _preview = preview;
        PreviewRows.Clear();
        foreach (var row in preview.Rows)
        {
            PreviewRows.Add(new StatementImportRowItemViewModel(
                row,
                categories.Resolve(row.TransactionType, row.Category).DisplayName));
        }

        HasPreview = true;
        CanConfirm = preview.CanCommit;
        StatementMovementText =
            $"Credits {CurrencyFormatter.Format(preview.StatementCredits, preview.Currency)} · " +
            $"Debits {CurrencyFormatter.Format(preview.StatementDebits, preview.Currency)}";
        LedgerOpeningText =
            $"Ledger opening {CurrencyFormatter.Format(preview.LedgerOpeningBalance, preview.Currency)} · " +
            $"Difference {CurrencyFormatter.Format(preview.OpeningDifference, preview.Currency)}";
        ProjectedClosingText =
            $"Projected closing {CurrencyFormatter.Format(preview.ProjectedLedgerClosingBalance, preview.Currency)} · " +
            $"Difference {CurrencyFormatter.Format(preview.ClosingDifference, preview.Currency)}";
        ResolutionSummary =
            $"{preview.ImportCount} new · {preview.MatchCount} matched · " +
            $"{preview.DuplicateCount} duplicates · {preview.ConflictCount} conflicts";
        var formatLabel = preview.SourceFormat switch
        {
            StatementImportSourceFormat.OfxSgml => "OFX 1.x SGML",
            StatementImportSourceFormat.OfxXml => "OFX 2.x XML",
            _ => "Kanakkupilla CSV v1",
        };
        SourceDetailText = string.IsNullOrWhiteSpace(preview.SourceAccountDisplay)
            ? formatLabel
            : $"{formatLabel} · {preview.SourceAccountDisplay}";
        CategoryDisclosureText = preview.UsesFallbackCategories
            ? "OFX does not contain Kanakkupilla categories. Income uses Other Income and expenses use Other; every fallback is visible below before confirmation."
            : string.Empty;
        HasFallbackCategories = preview.UsesFallbackCategories;
        StatusText = preview.CanCommit
            ? "Preview reconciles exactly. Confirm to write the batch atomically."
            : string.Join(" ", preview.Errors);
    }

    private void ResetPreview()
    {
        _previewLifetime?.Invalidate(_preview?.PreviewId);
        _requestVersion++;
        _preview = null;
        PreviewRows.Clear();
        HasPreview = false;
        CanConfirm = false;
        StatementMovementText = string.Empty;
        LedgerOpeningText = string.Empty;
        ProjectedClosingText = string.Empty;
        ResolutionSummary = string.Empty;
        SourceDetailText = string.Empty;
        CategoryDisclosureText = string.Empty;
        HasFallbackCategories = false;
    }

    private static UserFilePickerRequest CreatePickerRequest(bool isCsvFormat)
        => isCsvFormat
            ? new UserFilePickerRequest(
                "Choose a Kanakkupilla statement CSV",
                "statement.csv",
                "Kanakkupilla statement",
                "csv",
                "text/csv",
                "public.comma-separated-values-text",
                UserFilePurpose.StatementImport)
            : new UserFilePickerRequest(
                "Choose an OFX or QFX statement",
                "statement.ofx",
                "OFX statement",
                "ofx",
                "application/x-ofx",
                "public.data",
                UserFilePurpose.StatementImport,
                AdditionalExtensions: ["qfx"],
                AdditionalMimeTypes: ["application/vnd.intu.qfx"],
                AdditionalAppleUniformTypeIdentifiers: ["public.xml"]);

    private static bool TryParseDate(string value, out DateOnly date)
        => DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);

    private static bool TryParseMoney(string value, out decimal amount)
    {
        var normalized = value.Trim().Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(
                   normalized,
                   NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture,
                   out amount) &&
               decimal.Round(amount, 2) == amount;
    }
}

public enum StatementImportFileFormat
{
    Ofx,
    KanakkupillaCsv,
}

public sealed record StatementImportFormatChoice(string Label, StatementImportFileFormat Format) : LabeledChoice(Label);

public sealed class StatementImportRowItemViewModel
{
    public int RowNumber { get; }
    public string DateText { get; }
    public string Reference { get; }
    public string Category { get; }
    public string Note { get; }
    public string AmountText { get; }
    public string Resolution { get; }
    public string ResolutionMessage { get; }
    public bool IsConflict { get; }

    public StatementImportRowItemViewModel(
        StatementImportRowPreviewDto row,
        string? categoryDisplayName = null)
    {
        RowNumber = row.RowNumber;
        DateText = row.TransactionDate.ToString("dd MMM yyyy", CultureInfo.CurrentCulture);
        Reference = row.SourceReference;
        Category = categoryDisplayName ?? CategoryThemeConfig.GetTheme(row.Category).DisplayName;
        Note = row.Note ?? string.Empty;
        var signedAmount = row.TransactionType == TransactionType.Income
            ? row.Amount
            : -row.Amount;
        AmountText = CurrencyFormatter.Format(signedAmount, row.Currency);
        Resolution = row.Resolution switch
        {
            StatementImportPreviewResolution.ImportNew => "Import new",
            StatementImportPreviewResolution.MatchExisting => "Match existing",
            StatementImportPreviewResolution.SkipDuplicate => "Skip duplicate",
            _ => "Conflict",
        };
        ResolutionMessage = row.ResolutionMessage;
        IsConflict = row.Resolution == StatementImportPreviewResolution.Conflict;
    }
}
