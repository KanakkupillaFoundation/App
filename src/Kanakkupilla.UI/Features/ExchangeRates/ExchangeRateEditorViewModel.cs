using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class ExchangeRateEditorViewModel : ViewModelBase
{
    private readonly IWorkbookSetupService _workbookSetup;
    private readonly Func<Task> _onChanged;
    private readonly ILiveExchangeRateService? _liveRates;
    private readonly ILiveExchangeRateSession? _liveSession;
    private readonly ILocalDataOperationCoordinator? _localData;
    private LiveExchangeRateStatusDto? _cachedStatus;
    private LiveExchangeRateQuoteDto? _cachedQuote;
    private long _previewRequest;
    private bool _subscribed;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private CancellationTokenSource? _loadCancellation;
    private long _loadRequest;
    private long _draftVersion;
    private long _writeVersion;
    private bool _applyingRate;

    public override string Title => "Manual exchange rates";
    public long SelectionVersion => _draftVersion;

    public IReadOnlyList<SelectionChoice<Currency>> CurrencyChoices { get; } =
        Enum.GetValues<Currency>()
            .Where(currency => currency != Currency.INR)
            .Select(currency => new SelectionChoice<Currency>(currency, currency.ToString()))
            .ToList();

    public ObservableCollection<ExchangeRateRowViewModel> Rates { get; } = new();

    [ObservableProperty]
    private SelectionChoice<Currency>? _selectedCurrency;

    [ObservableProperty]
    private string _rateToInrText = string.Empty;

    [ObservableProperty]
    private string _provenanceNotes = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private bool _hasCachedQuote;

    [ObservableProperty]
    private string _cachedPreviewText = string.Empty;

    public ExchangeRateEditorViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IWorkbookSetupService workbookSetup,
        Func<Task> onChanged,
        ILiveExchangeRateService? liveRates = null,
        ILiveExchangeRateSession? liveSession = null,
        ILocalDataOperationCoordinator? localData = null)
    {
        _workbookSetup = workbookSetup;
        _onChanged = onChanged;
        _liveRates = liveRates;
        _liveSession = liveSession;
        _localData = localData;
        SelectedCurrency = CurrencyChoices.FirstOrDefault();
    }

    public async Task LoadAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        var request = ++_loadRequest;
        var draft = _draftVersion;
        _loadCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(visit.Token);
        _loadCancellation = cancellation;
        var acquired = false;
        try
        {
            await _loadGate.WaitAsync(cancellation.Token);
            acquired = true;
            if (!IsCurrentLoad(visit, request)) return;
            var rates = await _workbookSetup.GetExchangeRatesAsync(cancellation.Token);
            if (!IsCurrentLoad(visit, request)) return;
            Rates.Clear();
            foreach (var rate in rates.Where(rate => rate.Currency != Currency.INR))
                Rates.Add(ExchangeRateRowViewModel.From(rate));
            if (draft == _draftVersion)
            {
                SelectedCurrency ??= CurrencyChoices.FirstOrDefault();
                ApplySelectedRate();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsCurrentLoad(visit, request)) StatusText = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation)) _loadCancellation = null;
            if (acquired) _loadGate.Release();
        }
    }

    public override async Task OnNavigatedToAsync()
    {
        _visit.Enter();
        if (_liveSession is not null && !_subscribed)
        {
            _liveSession.RatesChanged += OnRatesChanged;
            _subscribed = true;
        }
        await LoadCachedPreviewAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _previewRequest++;
        if (_liveSession is not null && _subscribed)
            _liveSession.RatesChanged -= OnRatesChanged;
        _subscribed = false;
        _cachedStatus = null;
        _cachedQuote = null;
        HasCachedQuote = false;
        CachedPreviewText = string.Empty;
        _loadRequest++;
        _loadCancellation?.Cancel();
        _draftVersion++;
        Rates.Clear();
        SelectedCurrency = null;
        RateToInrText = ProvenanceNotes = StatusText = string.Empty;
        IsSaving = false;
        return Task.CompletedTask;
    }

    private bool IsCurrentLoad(PresentationVisitSnapshot visit, long request)
        => _visit.IsCurrent(visit) && request == _loadRequest;

    private bool IsCurrentWrite(PresentationVisitSnapshot visit, long draft, long write)
        => _visit.IsCurrent(visit) && draft == _draftVersion && write == _writeVersion;

    public void SelectFirstMissing(IReadOnlyList<Currency> missingCurrencies)
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        var choice = CurrencyChoices.FirstOrDefault(item => missingCurrencies.Contains(item.Value));
        if (choice is not null)
            SelectedCurrency = choice;
    }

    partial void OnSelectedCurrencyChanged(SelectionChoice<Currency>? value)
    {
        _draftVersion++;
        IsSaving = false;
        ApplySelectedRate();
        _ = LoadCachedPreviewAsync();
    }

    private void OnRatesChanged() => _ = LoadCachedPreviewAsync();

    private async Task LoadCachedPreviewAsync()
    {
        if (_liveRates is null) return;
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        var request = ++_previewRequest;
        var generation = _localData?.Generation ?? 0;
        var currency = SelectedCurrency?.Value;
        try
        {
            var status = await _liveRates.GetStatusAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _previewRequest
                || generation != (_localData?.Generation ?? 0) || currency != SelectedCurrency?.Value) return;
            _cachedStatus = status;
            _cachedQuote = status.Quotes.FirstOrDefault(quote => quote.Currency == currency);
            HasCachedQuote = _cachedQuote is not null && status.AsOfUtc.HasValue;
            CachedPreviewText = HasCachedQuote
                ? $"ExchangeRate-API cached {(status.IsStale ? "stale " : string.Empty)}estimate: 1 {currency} = INR {_cachedQuote!.RateToInr:0.######}. As of {status.AsOfUtc!.Value.UtcDateTime:dd MMM yyyy, HH:mm} UTC."
                : "No provider quote is cached for this currency. You can enter a manual rate independently.";
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (_visit.IsCurrent(visit) && request == _previewRequest)
                CachedPreviewText = "The provider cache could not be read. Manual rates remain available.";
        }
    }

    [RelayCommand]
    private void UseCachedQuote()
    {
        var quote = _cachedQuote;
        var status = _cachedStatus;
        if (!_visit.IsCurrent(_visit.Capture()) || !HasCachedQuote
            || quote is null || status is null || status.AsOfUtc is not { } asOf
            || quote.Currency != SelectedCurrency?.Value) return;
        _applyingRate = true;
        try
        {
            RateToInrText = quote.RateToInr.ToString(CultureInfo.CurrentCulture);
            ProvenanceNotes = $"ExchangeRate-API cached {(status.IsStale ? "stale " : string.Empty)}indicative rate; as of {asOf.UtcDateTime:yyyy-MM-dd HH:mm} UTC";
            StatusText = "Cached quote copied into the form. Review it and select Save rate to change your manual rate.";
            _draftVersion++;
            IsSaving = false;
        }
        finally { _applyingRate = false; }
    }

    partial void OnRateToInrTextChanged(string value) => InvalidateEditedDraft();
    partial void OnProvenanceNotesChanged(string value) => InvalidateEditedDraft();

    private void InvalidateEditedDraft()
    {
        if (_applyingRate) return;
        _draftVersion++;
        IsSaving = false;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || IsSaving) return;
        if (SelectedCurrency is null)
        {
            StatusText = "Choose a currency.";
            return;
        }

        if (!TryParseDecimal(RateToInrText, out var rate) || rate <= 0m)
        {
            StatusText = "Enter a positive INR value for one unit of the selected currency.";
            return;
        }

        var notes = ProvenanceNotes.Trim();
        if (string.IsNullOrWhiteSpace(notes))
        {
            StatusText = "Enter the rate source or provenance.";
            return;
        }
        if (notes.Length > 200)
        {
            StatusText = "Rate source or provenance must be 200 characters or fewer.";
            return;
        }

        var input = new ExchangeRateSetupDto(SelectedCurrency.Value, rate, notes);
        var draft = _draftVersion;
        var write = ++_writeVersion;
        try
        {
            IsSaving = true;
            if (!IsCurrentWrite(visit, draft, write)) return;
            await _workbookSetup.UpsertExchangeRateAsync(input);
            if (!IsCurrentWrite(visit, draft, write)) return;
            await LoadAsync();
            if (!IsCurrentWrite(visit, draft, write)) return;
            await _onChanged();
            if (IsCurrentWrite(visit, draft, write)) StatusText = "Rate saved locally.";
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

    private void ApplySelectedRate()
    {
        var existing = Rates.FirstOrDefault(rate => rate.Currency == SelectedCurrency?.Value);
        _applyingRate = true;
        try
        {
            RateToInrText = existing?.RateToInr.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
            ProvenanceNotes = existing?.ProvenanceNotes ?? string.Empty;
            StatusText = string.Empty;
        }
        finally { _applyingRate = false; }
    }

    private static bool TryParseDecimal(string text, out decimal value)
        => decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
            decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
}

public sealed record ExchangeRateRowViewModel(
    Currency Currency,
    decimal RateToInr,
    string RateDisplay,
    string ProvenanceNotes,
    string RecordedAtDisplay)
{
    public static ExchangeRateRowViewModel From(ExchangeRateDto rate)
        => new(
            rate.Currency,
            rate.RateToInr,
            $"1 {rate.Currency} = {CurrencyFormatter.Format(rate.RateToInr, Currency.INR)}",
            rate.Notes,
            $"Recorded {rate.UpdatedAtUtc.ToLocalTime():dd MMM yyyy, HH:mm}");
}
