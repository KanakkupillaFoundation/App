using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class LiabilityEditorViewModel : ViewModelBase
{
    private readonly IBalanceSheetService _balanceSheet;
    private readonly IPhaseOnePlanService _planService;
    private readonly Func<Guid?, Task> _onChanged;
    private Guid? _liabilityId;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loanGate = new(1, 1);
    private long _loanRequest;
    private long _draftVersion;
    private long _writeVersion;

    public override string Title => IsNew ? "Add liability" : "Liability details";
    public bool IsNew => !_liabilityId.HasValue;
    public bool CanArchive => _liabilityId.HasValue && !IsArchived;
    public string SaveLabel => IsNew ? "Add liability" : "Save liability";

    public IReadOnlyList<SelectionChoice<LiabilityCategory>> CategoryChoices { get; } =
        Enum.GetValues<LiabilityCategory>().Select(value => new SelectionChoice<LiabilityCategory>(value, FormatEnum(value.ToString()))).ToList();
    public IReadOnlyList<SelectionChoice<Currency>> CurrencyChoices { get; } =
        Enum.GetValues<Currency>().Select(value => new SelectionChoice<Currency>(value, value.ToString())).ToList();
    public ObservableCollection<AssetLinkChoice> AssetChoices { get; } = new();
    public ObservableCollection<LoanLinkChoice> LoanChoices { get; } = new();

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private SelectionChoice<LiabilityCategory>? _selectedCategory;
    [ObservableProperty] private string _outstandingAmountText = string.Empty;
    [ObservableProperty] private SelectionChoice<Currency>? _selectedCurrency;
    [ObservableProperty] private string _annualInterestRateText = "0";
    [ObservableProperty] private AssetLinkChoice? _selectedAsset;
    [ObservableProperty] private LoanLinkChoice? _selectedLoan;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private bool _isArchived;
    [ObservableProperty] private string _statusText = string.Empty;

    partial void OnIsArchivedChanged(bool value)
        => OnPropertyChanged(nameof(CanArchive));

    public LiabilityEditorViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBalanceSheetService balanceSheet,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOnePlanService planService,
        Func<Guid?, Task> onChanged)
    {
        _balanceSheet = balanceSheet;
        _planService = planService;
        _onChanged = onChanged;
        AssetChoices.Add(new AssetLinkChoice(null, "Unsecured"));
        LoanChoices.Add(new LoanLinkChoice(null, "Not linked to an EMI"));
        ApplyDefaults();
    }

    public async Task LoadLoanChoicesAsync()
    {
        var visit = _visit.Capture();
        var request = ++_loanRequest;
        var acquired = false;
        try
        {
            await _loanGate.WaitAsync(visit.Token);
            acquired = true;
            if (!_visit.IsCurrent(visit) || request != _loanRequest) return;
            var loans = await _planService.GetLoanEmisAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loanRequest) return;
            var selectedId = SelectedLoan?.Id;
            LoanChoices.Clear();
            LoanChoices.Add(new LoanLinkChoice(null, "Not linked to an EMI"));
            foreach (var loan in loans.Where(loan => loan.IsActive))
                LoanChoices.Add(new LoanLinkChoice(loan.Id, loan.Name));
            SelectedLoan = LoanChoices.FirstOrDefault(choice => choice.Id == selectedId) ?? LoanChoices.First();
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loanRequest) StatusText = ex.Message;
        }
        finally { if (acquired) _loanGate.Release(); }
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _loanRequest++;
        ClearDraft();
        AssetChoices.Clear();
        LoanChoices.Clear();
        return Task.CompletedTask;
    }

    public void SetAssetChoices(IEnumerable<AssetSummaryDto> assets)
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        var selectedId = SelectedAsset?.Id;
        AssetChoices.Clear();
        AssetChoices.Add(new AssetLinkChoice(null, "Unsecured"));
        foreach (var asset in assets)
            AssetChoices.Add(new AssetLinkChoice(asset.Id, asset.Name));
        SelectedAsset = AssetChoices.FirstOrDefault(choice => choice.Id == selectedId) ?? AssetChoices.First();
    }

    public void BeginCreate()
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        ClearDraft();
        ApplyDefaults();
        StatusText = string.Empty;
        NotifyModeChanged();
    }

    public void Load(LiabilitySummaryDto liability)
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        ClearDraft();
        _liabilityId = liability.Id;
        Name = liability.Name;
        SelectedCategory = CategoryChoices.First(choice => choice.Value == liability.Category);
        OutstandingAmountText = liability.OutstandingAmount.ToString(CultureInfo.CurrentCulture);
        SelectedCurrency = CurrencyChoices.First(choice => choice.Value == liability.Currency);
        AnnualInterestRateText = liability.AnnualInterestRate.ToString(CultureInfo.CurrentCulture);
        SelectedAsset = AssetChoices.FirstOrDefault(choice => choice.Id == liability.SecuredAssetId) ?? AssetChoices.FirstOrDefault();
        SelectedLoan = LoanChoices.FirstOrDefault(choice => choice.Id == liability.LoanEmiId) ?? LoanChoices.FirstOrDefault();
        Notes = liability.Notes ?? string.Empty;
        IsArchived = liability.IsArchived;
        StatusText = liability.IsArchived ? "This liability is archived and read-only." : string.Empty;
        NotifyModeChanged();
    }

    private void ClearDraft()
    {
        _draftVersion++;
        _liabilityId = null;
        Name = OutstandingAmountText = Notes = StatusText = string.Empty;
        AnnualInterestRateText = "0";
        SelectedCategory = null;
        SelectedCurrency = null;
        SelectedAsset = null;
        SelectedLoan = null;
        IsArchived = false;
        IsSaving = false;
        NotifyModeChanged();
    }

    private bool IsCurrentWrite(PresentationVisitSnapshot visit, long draft, long write)
        => _visit.IsCurrent(visit) && draft == _draftVersion && write == _writeVersion;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || IsSaving || IsArchived || !TryBuildInput(out var input)) return;
        var liabilityId = _liabilityId;
        var draft = _draftVersion;
        var write = ++_writeVersion;
        try
        {
            IsSaving = true;
            if (!liabilityId.HasValue)
            {
                if (!IsCurrentWrite(visit, draft, write)) return;
                var id = await _balanceSheet.CreateLiabilityAsync(input);
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _onChanged(id);
            }
            else
            {
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _balanceSheet.UpdateLiabilityAsync(liabilityId.Value, input);
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _onChanged(liabilityId);
            }
            if (IsCurrentWrite(visit, draft, write)) StatusText = "Saved locally.";
        }
        catch (Exception ex)
        {
            if (IsCurrentWrite(visit, draft, write)) StatusText = ex.Message;
        }
        finally
        {
            if (IsCurrentWrite(visit, draft, write)) IsSaving = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ArchiveAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || _liabilityId is null || IsArchived || IsSaving) return;
        var liabilityId = _liabilityId.Value;
        var draft = _draftVersion;
        var write = ++_writeVersion;
        try
        {
            IsSaving = true;
            if (!IsCurrentWrite(visit, draft, write)) return;
            await _balanceSheet.ArchiveLiabilityAsync(liabilityId);
            if (IsCurrentWrite(visit, draft, write)) await _onChanged(null);
        }
        catch (Exception ex)
        {
            if (IsCurrentWrite(visit, draft, write)) StatusText = ex.Message;
        }
        finally { if (IsCurrentWrite(visit, draft, write)) IsSaving = false; }
    }

    private bool TryBuildInput(out SaveLiabilityDto input)
    {
        if (!TryParseDecimal(OutstandingAmountText, out var amount) || amount < 0m)
        {
            StatusText = "Enter a valid non-negative outstanding amount.";
            input = null!;
            return false;
        }
        if (!TryParseDecimal(AnnualInterestRateText, out var rate) || rate < 0m || rate > 100m)
        {
            StatusText = "Enter an annual interest rate from 0 to 100.";
            input = null!;
            return false;
        }
        if (SelectedCategory is null || SelectedCurrency is null)
        {
            StatusText = "Choose a liability category and currency.";
            input = null!;
            return false;
        }

        input = new SaveLiabilityDto(
            Name,
            SelectedCategory.Value,
            amount,
            SelectedCurrency.Value,
            rate,
            SelectedAsset?.Id,
            SelectedLoan?.Id,
            Notes);
        return true;
    }

    private void ApplyDefaults()
    {
        SelectedCategory ??= CategoryChoices.First();
        SelectedCurrency = CurrencyChoices.First(choice => choice.Value == Currency.INR);
        SelectedAsset = AssetChoices.FirstOrDefault();
        SelectedLoan = LoanChoices.FirstOrDefault();
    }

    private void NotifyModeChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(CanArchive));
        OnPropertyChanged(nameof(SaveLabel));
    }

    private static string FormatEnum(string value)
        => string.Concat(value.Select((character, index) =>
            index > 0 && char.IsUpper(character) ? $" {character}" : character.ToString()));

    private static bool TryParseDecimal(string text, out decimal value)
        => decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
            decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

public sealed record AssetLinkChoice(Guid? Id, string Label) : LabeledChoice(Label);
public sealed record LoanLinkChoice(Guid? Id, string Label) : LabeledChoice(Label);
