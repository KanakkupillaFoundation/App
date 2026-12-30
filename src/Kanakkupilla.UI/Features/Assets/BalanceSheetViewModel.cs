using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Assets, valuation history, liabilities, and canonical household net worth.</summary>
public partial class BalanceSheetViewModel : ViewModelBase
{
    private readonly IBalanceSheetService _balanceSheet;
    private readonly LiveExchangeRateVisitBinding _rateVisit;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private CancellationTokenSource? _loadCancellation;
    private long _loadRequest;
    private long _assetSelectionVersion;
    private long _liabilitySelectionVersion;
    private bool _applyingSnapshot;
    private bool _creatingAsset;
    private bool _creatingLiability;

    public override string Title => "Assets & Net Worth";

    public ObservableCollection<AssetRowViewModel> Assets { get; } = new();
    public ObservableCollection<LiabilityRowViewModel> Liabilities { get; } = new();
    public AssetEditorViewModel AssetEditor { get; }
    public LiabilityEditorViewModel LiabilityEditor { get; }
    public ExchangeRateEditorViewModel ExchangeRateEditor { get; }

    [ObservableProperty]
    private AssetRowViewModel? _selectedAsset;

    [ObservableProperty]
    private LiabilityRowViewModel? _selectedLiability;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _netWorthFormatted = "₹0";

    [ObservableProperty]
    private string _cashFormatted = "₹0";

    [ObservableProperty]
    private string _investmentsFormatted = "₹0";

    [ObservableProperty]
    private string _otherAssetsFormatted = "₹0";

    [ObservableProperty]
    private string _liabilitiesFormatted = "₹0";

    [ObservableProperty]
    private string _exchangeRateStatus = "All values reconciled locally.";

    [ObservableProperty]
    private bool _isExchangeRateWarningVisible;

    [ObservableProperty]
    private string _exchangeRateProvenanceText = string.Empty;

    public BalanceSheetViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBalanceSheetService balanceSheet,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IWorkbookSetupService workbookSetup,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOnePlanService planService,
        ILiveExchangeRateService? liveRates = null,
        ILiveExchangeRateSession? liveSession = null,
        ILocalDataOperationCoordinator? localData = null)
    {
        _balanceSheet = balanceSheet;
        _rateVisit = new LiveExchangeRateVisitBinding(liveSession, RefreshRateSummaryAsync);
        AssetEditor = new AssetEditorViewModel(balanceSheet, workbookSetup, RefreshAfterAssetChangeAsync);
        LiabilityEditor = new LiabilityEditorViewModel(balanceSheet, planService, RefreshAfterLiabilityChangeAsync);
        ExchangeRateEditor = new ExchangeRateEditorViewModel(workbookSetup, RefreshAfterExchangeRateChangeAsync,
            liveRates, liveSession, localData);
    }

    public override async Task OnNavigatedToAsync()
    {
        _visit.Enter();
        _rateVisit.Attach();
        var visit = _visit.Capture();
        await AssetEditor.OnNavigatedToAsync();
        await LiabilityEditor.OnNavigatedToAsync();
        await ExchangeRateEditor.OnNavigatedToAsync();
        await AssetEditor.LoadOwnerChoicesAsync();
        if (!_visit.IsCurrent(visit)) return;
        await LiabilityEditor.LoadLoanChoicesAsync();
        if (!_visit.IsCurrent(visit)) return;
        await ExchangeRateEditor.LoadAsync();
        if (!_visit.IsCurrent(visit)) return;
        await RefreshCoreAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _rateVisit.Dispose();
        _loadRequest++;
        _loadCancellation?.Cancel();
        _ = AssetEditor.OnNavigatedFromAsync();
        _ = LiabilityEditor.OnNavigatedFromAsync();
        _ = ExchangeRateEditor.OnNavigatedFromAsync();
        Assets.Clear();
        Liabilities.Clear();
        SelectedAsset = null;
        SelectedLiability = null;
        _creatingAsset = false;
        _creatingLiability = false;
        NetWorthFormatted = CashFormatted = InvestmentsFormatted = OtherAssetsFormatted = LiabilitiesFormatted = string.Empty;
        ExchangeRateStatus = string.Empty;
        ExchangeRateProvenanceText = string.Empty;
        IsExchangeRateWarningVisible = false;
        IsLoading = false;
        return Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync() => await RefreshCoreAsync();

    private async Task RefreshCoreAsync(Guid? preferredAssetId = null, Guid? preferredLiabilityId = null)
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        var request = ++_loadRequest;
        var assetSelection = _assetSelectionVersion;
        var liabilitySelection = _liabilitySelectionVersion;
        var rateSelection = ExchangeRateEditor.SelectionVersion;
        var assetId = preferredAssetId ?? SelectedAsset?.Id;
        var liabilityId = preferredLiabilityId ?? SelectedLiability?.Id;
        _loadCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(visit.Token);
        _loadCancellation = cancellation;
        var acquired = false;
        try
        {
            await _loadGate.WaitAsync(cancellation.Token);
            acquired = true;
            if (!IsCurrent(visit, request)) return;
            IsLoading = true;
            var snapshot = await _balanceSheet.GetSnapshotAsync(cancellation.Token);
            if (!IsCurrent(visit, request)) return;
            if (assetSelection != _assetSelectionVersion) assetId = SelectedAsset?.Id;
            if (liabilitySelection != _liabilitySelectionVersion) liabilityId = SelectedLiability?.Id;
            MapSummary(snapshot);
            if (rateSelection == ExchangeRateEditor.SelectionVersion)
                ExchangeRateEditor.SelectFirstMissing(snapshot.MissingExchangeRates);

            _applyingSnapshot = true;
            Assets.Clear();
            foreach (var asset in snapshot.Assets)
                Assets.Add(AssetRowViewModel.From(asset));

            Liabilities.Clear();
            foreach (var liability in snapshot.ExplicitLiabilities)
                Liabilities.Add(LiabilityRowViewModel.From(liability));

            LiabilityEditor.SetAssetChoices(snapshot.Assets.Where(asset => !asset.IsArchived));

            SelectedAsset = assetId.HasValue
                ? Assets.FirstOrDefault(asset => asset.Id == assetId.Value)
                : null;
            SelectedLiability = liabilityId.HasValue
                ? Liabilities.FirstOrDefault(liability => liability.Id == liabilityId.Value)
                : null;

            if (!_creatingAsset && SelectedAsset is null) SelectedAsset = Assets.FirstOrDefault();
            if (!_creatingLiability && SelectedLiability is null) SelectedLiability = Liabilities.FirstOrDefault();
            _applyingSnapshot = false;

            if (SelectedAsset is not null)
            {
                if (assetSelection == _assetSelectionVersion) _ = AssetEditor.LoadAsync(SelectedAsset.Id);
            }
            else if (!_creatingAsset) AssetEditor.BeginCreate();
            if (SelectedLiability is not null)
            {
                if (liabilitySelection == _liabilitySelectionVersion) LiabilityEditor.Load(SelectedLiability.Source);
            }
            else if (!_creatingLiability) LiabilityEditor.BeginCreate();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            if (IsCurrent(visit, request)) ExchangeRateStatus = ex.Message;
        }
        finally
        {
            _applyingSnapshot = false;
            if (IsCurrent(visit, request)) IsLoading = false;
            if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
            if (acquired) _loadGate.Release();
        }
    }

    private bool IsCurrent(PresentationVisitSnapshot visit, long request)
        => _visit.IsCurrent(visit) && request == _loadRequest;

    private async Task RefreshRateSummaryAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        await _loadGate.WaitAsync(visit.Token);
        try
        {
            if (!_visit.IsCurrent(visit)) return;
            var snapshot = await _balanceSheet.GetSnapshotAsync(visit.Token);
            if (_visit.IsCurrent(visit)) MapSummary(snapshot);
            // Asset, liability, decision worksheet, ownership, and manual-rate drafts stay intact.
        }
        finally { _loadGate.Release(); }
    }

    [RelayCommand]
    private void NewAsset()
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        _creatingAsset = true;
        _assetSelectionVersion++;
        SelectedAsset = null;
        AssetEditor.BeginCreate();
    }

    [RelayCommand]
    private void NewLiability()
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        _creatingLiability = true;
        _liabilitySelectionVersion++;
        SelectedLiability = null;
        LiabilityEditor.BeginCreate();
    }

    partial void OnSelectedAssetChanged(AssetRowViewModel? value)
    {
        if (_applyingSnapshot) return;
        _assetSelectionVersion++;
        if (!_visit.IsCurrent(_visit.Capture())) return;
        if (value is not null)
        {
            _creatingAsset = false;
            _ = AssetEditor.LoadAsync(value.Id);
        }
    }

    partial void OnSelectedLiabilityChanged(LiabilityRowViewModel? value)
    {
        if (_applyingSnapshot) return;
        _liabilitySelectionVersion++;
        if (!_visit.IsCurrent(_visit.Capture())) return;
        if (value is not null)
        {
            _creatingLiability = false;
            LiabilityEditor.Load(value.Source);
        }
    }

    private async Task RefreshAfterAssetChangeAsync(Guid? assetId)
    {
        _creatingAsset = false;
        await RefreshCoreAsync(assetId, SelectedLiability?.Id);
    }

    private async Task RefreshAfterLiabilityChangeAsync(Guid? liabilityId)
    {
        _creatingLiability = false;
        await RefreshCoreAsync(SelectedAsset?.Id, liabilityId);
    }

    private async Task RefreshAfterExchangeRateChangeAsync()
        => await RefreshCoreAsync(SelectedAsset?.Id, SelectedLiability?.Id);

    private void MapSummary(BalanceSheetSnapshotDto snapshot)
    {
        ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(snapshot.ExchangeRateProvenance);
        NetWorthFormatted = CurrencyFormatter.Format(snapshot.NetWorth, snapshot.BaseCurrency);
        CashFormatted = CurrencyFormatter.Format(snapshot.CashAndAccounts, snapshot.BaseCurrency);
        InvestmentsFormatted = CurrencyFormatter.Format(snapshot.Investments, snapshot.BaseCurrency);
        OtherAssetsFormatted = CurrencyFormatter.Format(snapshot.OtherAssets, snapshot.BaseCurrency);
        LiabilitiesFormatted = CurrencyFormatter.Format(snapshot.Liabilities, snapshot.BaseCurrency);
        IsExchangeRateWarningVisible = !snapshot.IsComplete;
        ExchangeRateStatus = snapshot.IsComplete
            ? $"Reconciled from {snapshot.Lines.Count} local balance-sheet line{Plural(snapshot.Lines.Count)}."
            : $"Add manual rates for {string.Join(", ", snapshot.MissingExchangeRates)} to complete net worth.";
    }

    private static string Plural(int count) => count == 1 ? string.Empty : "s";
}

public sealed record AssetRowViewModel(
    Guid Id,
    string Name,
    string Category,
    string Value,
    string ValuationDate,
    bool IsArchived)
{
    public override string ToString() => Name;

    public static AssetRowViewModel From(AssetSummaryDto asset)
        => new(
            asset.Id,
            asset.Name,
            FormatEnum(asset.Category.ToString()),
            asset.LatestValue.HasValue && asset.LatestCurrency.HasValue
                ? CurrencyFormatter.Format(asset.LatestValue.Value, asset.LatestCurrency.Value)
                : "Not valued",
            asset.ValuedAsOf?.ToString("dd MMM yyyy") ?? "Add a valuation",
            asset.IsArchived);

    private static string FormatEnum(string value)
        => string.Concat(value.Select((character, index) =>
            index > 0 && char.IsUpper(character) ? $" {character}" : character.ToString()));
}

public sealed record LiabilityRowViewModel(
    Guid Id,
    string Name,
    string Category,
    string Amount,
    bool IsArchived,
    LiabilitySummaryDto Source)
{
    public override string ToString() => Name;

    public static LiabilityRowViewModel From(LiabilitySummaryDto liability)
        => new(
            liability.Id,
            liability.Name,
            liability.Category.ToString(),
            CurrencyFormatter.Format(liability.OutstandingAmount, liability.Currency),
            liability.IsArchived,
            liability);
}
