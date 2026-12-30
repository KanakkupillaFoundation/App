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

public partial class AssetEditorViewModel : ViewModelBase
{
    private readonly IBalanceSheetService _balanceSheet;
    private readonly IWorkbookSetupService _workbookSetup;
    private readonly Func<Guid?, Task> _onChanged;
    private Guid? _assetId;
    private Guid? _correctionId;
    private int _loadVersion;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _ownerGate = new(1, 1);
    private CancellationTokenSource? _loadCancellation;
    private long _ownerRequest;
    private long _draftVersion;
    private long _writeVersion;

    public override string Title => IsNew ? "Add asset" : "Asset details";
    public bool IsNew => !_assetId.HasValue;
    public bool IsExisting => _assetId.HasValue;
    public bool CanArchive => IsExisting && !IsArchived;
    public bool IsCorrecting => _correctionId.HasValue;
    public bool CanCorrectSelected => SelectedValuation is { IsSuperseded: false } && !IsArchived;
    public string SaveLabel => IsNew ? "Add asset" : "Save details";
    public string ValuationActionLabel => IsCorrecting ? "Save correction" : "Record valuation";

    public IReadOnlyList<SelectionChoice<AssetCategory>> CategoryChoices { get; } =
        Enum.GetValues<AssetCategory>().Select(value => new SelectionChoice<AssetCategory>(value, FormatEnum(value.ToString()))).ToList();
    public IReadOnlyList<SelectionChoice<Currency>> CurrencyChoices { get; } =
        Enum.GetValues<Currency>().Select(value => new SelectionChoice<Currency>(value, value.ToString())).ToList();
    public IReadOnlyList<SelectionChoice<AssetValuationMethod>> MethodChoices { get; } =
        Enum.GetValues<AssetValuationMethod>().Select(value => new SelectionChoice<AssetValuationMethod>(value, FormatEnum(value.ToString()))).ToList();
    public IReadOnlyList<SelectionChoice<ValuationConfidence>> ConfidenceChoices { get; } =
        Enum.GetValues<ValuationConfidence>().Select(value => new SelectionChoice<ValuationConfidence>(value, value.ToString())).ToList();
    public ObservableCollection<OwnerChoice> OwnerChoices { get; } = new();
    public ObservableCollection<OwnershipEditorRow> Ownerships { get; } = new();
    public ObservableCollection<ValuationRowViewModel> Valuations { get; } = new();
    public AssetDecisionViewModel DecisionWorksheet { get; } = new();

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private SelectionChoice<AssetCategory>? _selectedCategory;
    [ObservableProperty] private string _valuationAmountText = string.Empty;
    [ObservableProperty] private SelectionChoice<Currency>? _selectedCurrency;
    [ObservableProperty] private DateTimeOffset _valuationDate = DateTimeOffset.Now;
    [ObservableProperty] private SelectionChoice<AssetValuationMethod>? _selectedMethod;
    [ObservableProperty] private string _valuationSource = "Manual estimate";
    [ObservableProperty] private SelectionChoice<ValuationConfidence>? _selectedConfidence;
    [ObservableProperty] private string _valuationNotes = string.Empty;
    [ObservableProperty] private ValuationRowViewModel? _selectedValuation;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isArchived;
    [ObservableProperty] private string _statusText = string.Empty;

    partial void OnSelectedValuationChanged(ValuationRowViewModel? value)
        => OnPropertyChanged(nameof(CanCorrectSelected));

    partial void OnNameChanged(string value) => DecisionWorksheet.SetAssetName(value);

    partial void OnSelectedCategoryChanged(SelectionChoice<AssetCategory>? value)
    {
        if (value is not null && IsExisting)
            DecisionWorksheet.SetCategory(value.Value);
    }

    partial void OnIsArchivedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanArchive));
        OnPropertyChanged(nameof(CanCorrectSelected));
    }

    public AssetEditorViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBalanceSheetService balanceSheet,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IWorkbookSetupService workbookSetup,
        Func<Guid?, Task> onChanged)
    {
        _balanceSheet = balanceSheet;
        _workbookSetup = workbookSetup;
        _onChanged = onChanged;
        ApplyDefaults();
    }

    public async Task LoadOwnerChoicesAsync()
    {
        var visit = _visit.Capture();
        var request = ++_ownerRequest;
        var acquired = false;
        try
        {
            await _ownerGate.WaitAsync(visit.Token);
            acquired = true;
            if (!_visit.IsCurrent(visit) || request != _ownerRequest) return;
            var members = await _workbookSetup.GetMembersAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _ownerRequest) return;
            OwnerChoices.Clear();
            OwnerChoices.Add(new OwnerChoice(null, "Primary profile"));
            foreach (var member in members)
                OwnerChoices.Add(new OwnerChoice(member.Id, member.Name));
            foreach (var row in Ownerships)
                row.SetChoices(OwnerChoices, row.SelectedOwner?.MemberId);
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _ownerRequest) StatusText = ex.Message;
        }
        finally { if (acquired) _ownerGate.Release(); }
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _ownerRequest++;
        ClearDraft();
        OwnerChoices.Clear();
        return Task.CompletedTask;
    }

    public void BeginCreate()
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        ClearDraft();
        Ownerships.Add(new OwnershipEditorRow(OwnerChoices, null, "100", RemoveOwnerRow));
        ApplyDefaults();
        DecisionWorksheet.Reset();
        StatusText = string.Empty;
        NotifyModeChanged();
    }

    public async Task LoadAsync(Guid assetId)
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        ClearDraft();
        var loadVersion = _loadVersion;
        _assetId = assetId;
        IsLoading = true;
        NotifyModeChanged();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(visit.Token);
        _loadCancellation = cancellation;
        var acquired = false;
        try
        {
            await _loadGate.WaitAsync(cancellation.Token);
            acquired = true;
            if (!IsCurrentLoad(visit, loadVersion)) return;
            var detail = await _balanceSheet.GetAssetAsync(assetId, cancellation.Token);
            if (detail is null || !IsCurrentLoad(visit, loadVersion)) return;

            _assetId = detail.Id;
            _correctionId = null;
            Name = detail.Name;
            Notes = detail.Notes ?? string.Empty;
            IsArchived = detail.IsArchived;
            SelectedCategory = CategoryChoices.First(choice => choice.Value == detail.Category);

            Ownerships.Clear();
            foreach (var ownership in detail.Ownerships)
                Ownerships.Add(new OwnershipEditorRow(
                    OwnerChoices,
                    ownership.HouseholdMemberId,
                    ownership.SharePercentage.ToString(CultureInfo.CurrentCulture),
                    RemoveOwnerRow));

            Valuations.Clear();
            foreach (var valuation in detail.Valuations)
                Valuations.Add(ValuationRowViewModel.From(valuation));

            var latestValuation = detail.Valuations
                .Where(valuation => !valuation.IsSuperseded)
                .OrderByDescending(valuation => valuation.AsOfDate)
                .ThenByDescending(valuation => valuation.CreatedAtUtc)
                .FirstOrDefault();
            DecisionWorksheet.Load(
                detail.Name,
                detail.Category,
                latestValuation?.Amount,
                latestValuation?.Currency);

            ClearValuationEntry();
            StatusText = detail.IsArchived ? "This asset is archived and read-only." : string.Empty;
            NotifyModeChanged();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsCurrentLoad(visit, loadVersion)) StatusText = ex.Message;
        }
        finally
        {
            if (IsCurrentLoad(visit, loadVersion)) IsLoading = false;
            if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
            if (acquired) _loadGate.Release();
        }
    }

    private bool IsCurrentLoad(PresentationVisitSnapshot visit, int request)
        => _visit.IsCurrent(visit) && request == _loadVersion;

    private bool IsCurrentWrite(PresentationVisitSnapshot visit, long draft, long write)
        => _visit.IsCurrent(visit) && draft == _draftVersion && write == _writeVersion;

    private void ClearDraft()
    {
        _loadVersion++;
        _draftVersion++;
        _loadCancellation?.Cancel();
        _assetId = null;
        _correctionId = null;
        Name = Notes = ValuationAmountText = ValuationSource = ValuationNotes = StatusText = string.Empty;
        SelectedCategory = null;
        SelectedCurrency = null;
        SelectedMethod = null;
        SelectedConfidence = null;
        ValuationDate = DateTimeOffset.Now;
        Valuations.Clear();
        SelectedValuation = null;
        Ownerships.Clear();
        DecisionWorksheet.Reset();
        IsArchived = false;
        IsLoading = false;
        IsSaving = false;
        NotifyModeChanged();
    }

    [RelayCommand]
    private void AddOwner()
    {
        if (_visit.IsCurrent(_visit.Capture()) && !IsSaving && !IsLoading)
            Ownerships.Add(new OwnershipEditorRow(OwnerChoices, null, "0", RemoveOwnerRow));
    }

    private void RemoveOwnerRow(OwnershipEditorRow row)
    {
        if (_visit.IsCurrent(_visit.Capture()) && !IsSaving && !IsLoading && Ownerships.Count > 1)
            Ownerships.Remove(row);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || IsArchived || IsLoading || IsSaving) return;
        if (!TryBuildOwnerships(out var ownerships)) return;
        if (SelectedCategory is null)
        {
            StatusText = "Choose an asset category.";
            return;
        }

        var assetId = _assetId;
        var draft = _draftVersion;
        var write = ++_writeVersion;
        AssetValuationInputDto? initialValuation = null;
        if (!assetId.HasValue && !TryBuildValuation(out initialValuation)) return;
        var name = Name;
        var category = SelectedCategory.Value;
        var notes = Notes;
        try
        {
            IsSaving = true;
            if (!assetId.HasValue)
            {
                if (!IsCurrentWrite(visit, draft, write)) return;
                var id = await _balanceSheet.CreateAssetAsync(new CreateAssetDto(
                    name,
                    category,
                    notes,
                    ownerships,
                    initialValuation!));
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _onChanged(id);
            }
            else
            {
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _balanceSheet.UpdateAssetAsync(assetId.Value, new UpdateAssetDto(
                    name,
                    category,
                    notes,
                    ownerships));
                if (!IsCurrentWrite(visit, draft, write)) return;
                await _onChanged(assetId);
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
    private async Task RecordValuationAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || _assetId is null || IsArchived || IsLoading || IsSaving) return;
        if (!TryBuildValuation(out var valuation)) return;
        var assetId = _assetId.Value;
        var correctionId = _correctionId;
        var draft = _draftVersion;
        var write = ++_writeVersion;
        try
        {
            IsSaving = true;
            if (!IsCurrentWrite(visit, draft, write)) return;
            await _balanceSheet.RecordValuationAsync(assetId, valuation, correctionId);
            if (!IsCurrentWrite(visit, draft, write)) return;
            _correctionId = null;
            await _onChanged(assetId);
            if (IsCurrentWrite(visit, draft, write)) StatusText = "Valuation appended to local history.";
        }
        catch (Exception ex)
        {
            if (IsCurrentWrite(visit, draft, write)) StatusText = ex.Message;
        }
        finally
        {
            if (IsCurrentWrite(visit, draft, write))
            {
                IsSaving = false;
                NotifyModeChanged();
            }
        }
    }

    [RelayCommand]
    private void BeginCorrection()
    {
        if (!_visit.IsCurrent(_visit.Capture()) || IsSaving || SelectedValuation is null || SelectedValuation.IsSuperseded || IsArchived) return;

        _correctionId = SelectedValuation.Id;
        ValuationAmountText = SelectedValuation.Amount.ToString(CultureInfo.CurrentCulture);
        SelectedCurrency = CurrencyChoices.First(choice => choice.Value == SelectedValuation.Currency);
        ValuationDate = new DateTimeOffset(SelectedValuation.AsOfDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        SelectedMethod = MethodChoices.First(choice => choice.Value == SelectedValuation.Method);
        ValuationSource = SelectedValuation.Source;
        SelectedConfidence = ConfidenceChoices.First(choice => choice.Value == SelectedValuation.Confidence);
        ValuationNotes = SelectedValuation.Notes ?? string.Empty;
        NotifyModeChanged();
    }

    [RelayCommand]
    private void CancelCorrection()
    {
        if (!_visit.IsCurrent(_visit.Capture()) || IsSaving) return;
        _correctionId = null;
        ClearValuationEntry();
        NotifyModeChanged();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ArchiveAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || _assetId is null || IsArchived || IsLoading || IsSaving) return;
        var assetId = _assetId.Value;
        var draft = _draftVersion;
        var write = ++_writeVersion;
        try
        {
            IsSaving = true;
            if (!IsCurrentWrite(visit, draft, write)) return;
            await _balanceSheet.ArchiveAssetAsync(assetId);
            if (IsCurrentWrite(visit, draft, write)) await _onChanged(null);
        }
        catch (Exception ex)
        {
            if (IsCurrentWrite(visit, draft, write)) StatusText = ex.Message;
        }
        finally { if (IsCurrentWrite(visit, draft, write)) IsSaving = false; }
    }

    private bool TryBuildOwnerships(out IReadOnlyList<AssetOwnershipInputDto> ownerships)
    {
        var result = new List<AssetOwnershipInputDto>();
        foreach (var row in Ownerships)
        {
            if (row.SelectedOwner is null || !TryParseDecimal(row.ShareText, out var share))
            {
                StatusText = "Enter a valid share for every owner.";
                ownerships = [];
                return false;
            }
            result.Add(new AssetOwnershipInputDto(row.SelectedOwner.MemberId, share));
        }

        ownerships = result;
        return true;
    }

    private bool TryBuildValuation(out AssetValuationInputDto valuation)
    {
        if (!TryParseDecimal(ValuationAmountText, out var amount) || amount < 0m)
        {
            StatusText = "Enter a valid non-negative valuation amount.";
            valuation = null!;
            return false;
        }
        if (SelectedCurrency is null || SelectedMethod is null || SelectedConfidence is null)
        {
            StatusText = "Choose valuation currency, method, and confidence.";
            valuation = null!;
            return false;
        }

        valuation = new AssetValuationInputDto(
            amount,
            SelectedCurrency.Value,
            DateOnly.FromDateTime(ValuationDate.DateTime),
            SelectedMethod.Value,
            ValuationSource,
            SelectedConfidence.Value,
            ValuationNotes);
        return true;
    }

    private void ApplyDefaults()
    {
        SelectedCategory ??= CategoryChoices.First();
        SelectedCurrency = CurrencyChoices.First(choice => choice.Value == Currency.INR);
        SelectedMethod = MethodChoices.First(choice => choice.Value == AssetValuationMethod.ManualEstimate);
        SelectedConfidence = ConfidenceChoices.First(choice => choice.Value == ValuationConfidence.Medium);
        ValuationDate = DateTimeOffset.Now;
        ValuationAmountText = string.Empty;
        ValuationSource = "Manual estimate";
        ValuationNotes = string.Empty;
    }

    private void ClearValuationEntry()
    {
        ApplyDefaults();
        SelectedValuation = null;
    }

    private void NotifyModeChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(IsExisting));
        OnPropertyChanged(nameof(CanArchive));
        OnPropertyChanged(nameof(IsCorrecting));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(ValuationActionLabel));
        OnPropertyChanged(nameof(CanCorrectSelected));
    }

    private static string FormatEnum(string value)
        => string.Concat(value.Select((character, index) =>
            index > 0 && char.IsUpper(character) ? $" {character}" : character.ToString()));

    private static bool TryParseDecimal(string text, out decimal value)
        => decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
            decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

public sealed record OwnerChoice(Guid? MemberId, string Label) : LabeledChoice(Label);

public partial class OwnershipEditorRow : ObservableObject
{
    private readonly Action<OwnershipEditorRow> _remove;
    public ObservableCollection<OwnerChoice> OwnerChoices { get; } = new();
    [ObservableProperty] private OwnerChoice? _selectedOwner;
    [ObservableProperty] private string _shareText;

    public OwnershipEditorRow(
        IEnumerable<OwnerChoice> choices,
        Guid? memberId,
        string shareText,
        Action<OwnershipEditorRow> remove)
    {
        _remove = remove;
        _shareText = shareText;
        SetChoices(choices, memberId);
    }

    [RelayCommand]
    private void Remove() => _remove(this);

    public void SetChoices(IEnumerable<OwnerChoice> choices, Guid? memberId)
    {
        OwnerChoices.Clear();
        foreach (var choice in choices) OwnerChoices.Add(choice);
        SelectedOwner = OwnerChoices.FirstOrDefault(choice => choice.MemberId == memberId)
            ?? OwnerChoices.FirstOrDefault();
    }
}

public sealed record ValuationRowViewModel(
    Guid Id,
    string DisplayValue,
    string Detail,
    decimal Amount,
    Currency Currency,
    DateOnly AsOfDate,
    AssetValuationMethod Method,
    string Source,
    ValuationConfidence Confidence,
    string? Notes,
    bool IsSuperseded)
{
    public static ValuationRowViewModel From(AssetValuationDto value)
        => new(
            value.Id,
            Kanakkupilla.Application.Services.CurrencyFormatter.Format(value.Amount, value.Currency),
            $"{value.AsOfDate:dd MMM yyyy} · {value.Method} · {value.Confidence}{(value.IsSuperseded ? " · Superseded" : string.Empty)}",
            value.Amount,
            value.Currency,
            value.AsOfDate,
            value.Method,
            value.Source,
            value.Confidence,
            value.Notes,
            value.IsSuperseded);
}
