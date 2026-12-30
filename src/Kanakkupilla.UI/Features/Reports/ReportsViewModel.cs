using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
using PresentationVisit = Kanakkupilla.UI.Services.PresentationVisit;
using PresentationVisitSnapshot = Kanakkupilla.UI.Services.PresentationVisitSnapshot;

namespace Kanakkupilla.UI.ViewModels;

public partial class ReportsViewModel : ViewModelBase
{
    private readonly IAppWorkLifetime? _work;
    private readonly IReportService _reportService;
    private readonly IPhaseOneDashboardService _dashboardService;
    private readonly IPhaseOneReportExportService _reportExportService;
    private readonly IUserFileService _userFileService;
    private readonly TimeProvider _timeProvider;
    private readonly ILiveExchangeRateSession? _liveRates;
    private readonly IFinanceAiIntelligenceService? _financeAi;
    private readonly IPrivacyPresentationState? _privacyPresentation;
    private readonly ReportData _empty = new(Financial.Empty(), string.Empty);
    private readonly ObservablePublication<ReportData> _publication;
    private readonly List<ReportVisit> _visits = [];
    private ReportVisit? _currentVisit;
    private Task? _lastDeparture;

    // These are raw in-memory receipts, never user copy or logging payloads. Error/unknown
    // visits remain rooted even when AccountVisitWork releases its successful Main records.
    internal IReadOnlyList<ReportOperationReceipt> OriginalReportOperations
        => _visits.SelectMany(visit => visit.Operations).ToArray();
    internal IReadOnlyList<Task> OriginalReportDepartures
        => _visits.Where(visit => visit.Departure is not null).Select(visit => visit.Departure!).ToArray();
    private long _loadVersion;

    private ReportData Data => _publication.Value;
    public override string Title => "Reports";
    public string IncomeText => Data.Financial.IncomeText;
    public string ExpenseText => Data.Financial.ExpenseText;
    public string NetText => Data.Financial.NetText;
    public string PlannedIncomeText => Data.Financial.PlannedIncomeText;
    public string CommittedExpenseText => Data.Financial.CommittedExpenseText;
    public string PeriodText => Data.Financial.PeriodText;
    public string ReportCompletenessStatus => Data.Financial.ReportCompletenessStatus;
    public bool IsReportWarningVisible => Data.Financial.IsReportWarningVisible;
    public string ExchangeRateProvenanceText => Data.Financial.ExchangeRateProvenanceText;
    public string ExportStatus => Data.ExportStatus;
    public ReadOnlyObservableCollection<string> CategoryBreakdown => Data.Financial.Categories.View;
    public bool CanRequestAiInsight => _financeAi is not null;
    public ReportsParityViewModel Parity { get; }

    [ObservableProperty]
    private string _aiInsightText = string.Empty;

    public ReportsViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IReportService reportService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneDashboardService dashboardService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneReportExportService reportExportService,
        IUserFileService userFileService,
        TimeProvider timeProvider,
        ILiveExchangeRateSession? liveRates = null,
        IAppWorkLifetime? work = null,
        IFinanceAiIntelligenceService? financeAi = null,
        IPrivacyPresentationState? privacyPresentation = null,
        IHostTopLevelAccessor? hostTopLevels = null)
    {
        _work = work;
        _reportService = reportService;
        _dashboardService = dashboardService;
        _reportExportService = reportExportService;
        _userFileService = userFileService;
        _timeProvider = timeProvider;
        _liveRates = liveRates;
        _financeAi = financeAi;
        _privacyPresentation = privacyPresentation;
        Parity = new ReportsParityViewModel(
            RefreshAsync,
            ExportPdfAsync,
            ExportExcelAsync,
            ExportCsvAsync,
            hostTopLevels);
        _publication = new(this, new(new(),
            "PDF, Excel workbook, and CSV separate recorded actuals from planned recurring amounts."));
        _currentVisit = CreateVisit();
        _publication.Begin(this); // Preserve the original initially active visit, including picker-only callers.
    }

    private void OnPrivacyPresentationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(IPrivacyPresentationState.AreAmountsHidden))
        {
            Parity.SetAmountsHidden(_privacyPresentation?.AreAmountsHidden == true);
        }
    }

    private void SyncParitySnapshot()
    {
        var financial = Data.Financial;
        var hasError = !string.IsNullOrWhiteSpace(financial.ReportCompletenessStatus)
            && financial.ReportCompletenessStatus.Contains("could not be loaded", StringComparison.OrdinalIgnoreCase);
        Parity.UpdateSnapshot(
            financial.PeriodText,
            financial.IncomeText,
            financial.ExpenseText,
            financial.NetText,
            financial.PlannedIncomeText,
            financial.CommittedExpenseText,
            Data.ExportStatus,
            hasError,
            _privacyPresentation?.AreAmountsHidden == true);
    }

    public override Task OnNavigatedToAsync()
    {
        var next = CreateVisit();
        ReplaceVisit(next);
        if (_privacyPresentation is not null)
        {
            _privacyPresentation.PropertyChanged -= OnPrivacyPresentationChanged;
            _privacyPresentation.PropertyChanged += OnPrivacyPresentationChanged;
        }
        if (IsCurrent(next))
        {
            try { next.Rates.Attach(); }
            catch (Exception failure) { next.Retirement.Retain(ReportFailurePhase.Attach, failure); throw; }
        }
        return LoadAsync(next); // The same original load method refuses a reentrantly replaced visit.
    }

    public override Task OnNavigatedFromAsync()
    {
        if (_privacyPresentation is not null)
            _privacyPresentation.PropertyChanged -= OnPrivacyPresentationChanged;
        AiInsightText = string.Empty;
        Parity.Reset();
        return ReplaceVisit(null);
    }

    private ReportVisit CreateVisit()
    {
        var context = new ReportVisit(_liveRates, LoadAsync);
        _visits.Add(context); // Strong owner before any admission, attach or borrowed callback.
        return context;
    }

    private Task ReplaceVisit(ReportVisit? next, Exception? first = null, ReportData? extraRoot = null)
    {
        var oldVisit = _currentVisit;
        var oldRoot = Data;
        _currentVisit = next;
        ++_loadVersion; // Own invalidation precedes every borrowed cancellation/removal/notification.
        if (oldVisit is null)
        {
            if (next is not null && _lastDeparture is not null) next.Work.RetainRetirement(_lastDeparture);
            if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
            return _lastDeparture ?? Task.CompletedTask;
        }
        var receipt = oldVisit.Retirement;
        var ownedDeparture = oldVisit.Work.PrepareDeparture();
        receipt.OwnedDepartureTask = ownedDeparture;
        var departure = JoinOriginalDepartureAsync(oldVisit, ownedDeparture);
        oldVisit.Departure = departure;
        receipt.Main = departure;
        _lastDeparture = departure;
        next?.Work.RetainRetirement(departure); // Actual retired chain is consumed by the successor's departure.
        Exception? cleanupFailure = null;
        oldVisit.Work.CompleteDeparture(() =>
        {
            object? retiredIdentity = null;
            var cleanup = new PresentationCleanup();
            void Attempt(ReportFailurePhase phase, Action action)
                => cleanup.Attempt(() =>
                {
                    try { action(); }
                    catch (Exception failure) { receipt.Retain(phase, failure); throw; }
                });
            Attempt(ReportFailurePhase.RetirePublication, () => retiredIdentity = _publication.Retire(this, _empty));
            // Exact old receivers; newer visits have different Work/Visit/RateBinding owners.
            Attempt(ReportFailurePhase.RetireCancel, oldVisit.Visit.Leave);
            Attempt(ReportFailurePhase.RetireRates, oldVisit.Rates.Dispose);
            Attempt(ReportFailurePhase.RetireCategories, () => ClearReplacedCategories(oldRoot));
            if (extraRoot is not null && !ReferenceEquals(extraRoot, oldRoot))
                Attempt(ReportFailurePhase.RetireExtraCategories, () => ClearReplacedCategories(extraRoot));
            for (var i = 0; i < Names.Length; i++)
            {
                if (!ReferenceEquals(_currentVisit, next) || _publication.IsOpen ||
                    !_publication.IsCurrentValue(this, retiredIdentity)) break;
                var name = Names[i];
                Attempt((ReportFailurePhase)((int)ReportFailurePhase.RetireNotice0 + i), () => OnPropertyChanged(name));
            }
            try { cleanup.ThrowIfFailed(); }
            catch (Exception failure) { cleanupFailure = failure; throw; }
            finally { receipt.BodyReturned = true; }
        });
        // The cached departure joins outside its own admitted member. It is never awaited
        // here: a notifier can retire this context while that original Main is still running.
        if (first is not null)
        {
            if (cleanupFailure is not null) throw new AggregateException(first, cleanupFailure);
            ExceptionDispatchInfo.Capture(first).Throw();
        }
        if (cleanupFailure is not null) ExceptionDispatchInfo.Capture(cleanupFailure).Throw();
        return departure;
    }

    private async Task JoinOriginalDepartureAsync(ReportVisit context, Task ownedDeparture)
    {
        var receipt = context.Retirement;
        try
        {
            // This postlude is not an admitted member. The same existing Work departure
            // actually joins Main and earlier retirement frames before this await returns.
            await ownedDeparture;
            receipt.DepartureAwaitReturned = true;
            if (context.Operations.All(item => item.BodyReturned && item.Keeper.FirstFailure is null
                && item.UnhandledOutcome is null && item.KnownResourceReturns))
            {
                receipt.ReleaseEntered = true;
                receipt.ReleaseReturned = _visits.Remove(context);
            }
        }
        catch (Exception failure)
        {
            receipt.UnhandledOutcome = failure;
            receipt.Retain(ReportFailurePhase.DepartureJoin, failure);
            throw;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_currentVisit is { } visit) await LoadAsync(visit);
    }

    [RelayCommand]
    private async Task ExportPdfAsync()
        => await ExportAsync("pdf", (stream, ct) => _reportExportService.ExportSummaryPdfAsync(stream, ct));

    [RelayCommand]
    private async Task ExportExcelAsync()
        => await ExportAsync("xlsx", (stream, ct) => _reportExportService.ExportSummaryXlsxAsync(stream, ct));

    [RelayCommand]
    private async Task ExportCsvAsync()
        => await ExportAsync("csv", (stream, ct) => _reportExportService.ExportSummaryCsvAsync(stream, ct));

    [RelayCommand]
    private async Task RequestLocalAiInsightAsync()
    {
        var context = _currentVisit;
        if (context is null || !IsCurrent(context))
            return;

        if (_financeAi is null)
        {
            AiInsightText = "Local Ava intelligence is unavailable in this session.";
            return;
        }

        var visit = context.Visit.Capture();
        var periodLabel = string.IsNullOrWhiteSpace(PeriodText) ? "Current month" : PeriodText;
        var summaryText = $"Period: {periodLabel}; Recorded Income: {IncomeText}; Recorded Expense: {ExpenseText}; Net: {NetText}; Planned Income: {PlannedIncomeText}; Committed Expense: {CommittedExpenseText}.";
        var request = new CashflowInsightRequestDto(
            periodLabel,
            summaryText,
            new FinanceAiExecutionOptions(
                PrivacyMode: FinanceAiPrivacyMode.OfflineOnly,
                ExplicitCloudOptIn: false,
                AutoDetectIndicLanguageTrack: true));

        CashflowInsightResultDto result;
        try
        {
            result = await _financeAi.AnalyzeCashflowAnomaliesAsync(request, visit.Token);
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (IsCurrent(context, visit))
                AiInsightText = $"Local Ava insight unavailable: {ex.Message}";
            return;
        }

        if (!IsCurrent(context, visit))
            return;

        AiInsightText = result.Succeeded && !string.IsNullOrWhiteSpace(result.InsightText)
            ? $"Local Ava insight ({result.ExecutedBackend}, advisory only): {result.InsightText}"
            : $"Local Ava insight unavailable ({result.ExecutedBackend}): {result.ErrorMessage ?? result.ErrorCode ?? "offline runtime unavailable"}";
    }

    private Task LoadAsync(ReportVisit context)
    {
        if (!IsCurrent(context)) return Task.CompletedTask;
        var receipt = context.Prefund("load");
        return RunOriginal(context, receipt, () =>
        {
            var original = LoadCoreAsync(context, receipt);
            receipt.BodyTask = original;
            return original;
        });
    }

    private static Task RunOriginal(ReportVisit context, ReportOperationReceipt receipt, Func<Task> producer)
    {
        try
        {
            var main = context.Work.Run(producer);
            receipt.Main = main; // Same encompassing original Task, not a receipt observer.
            return main;
        }
        catch (Exception failure) { receipt.Retain(ReportFailurePhase.Invocation, failure); throw; }
    }

    private async Task LoadCoreAsync(ReportVisit context, ReportOperationReceipt receipt)
    {
        try
        {
            var visit = context.Visit.Capture();
            if (!IsCurrent(context, visit)) return;
            var stamp = _publication.Begin(this);
            var request = ++_loadVersion;
            var today = _timeProvider.GetLocalNow().DateTime;
            Financial financial;
            try
            {
                receipt.ActivePhase = ReportFailurePhase.Report;
                receipt.ReportTask = _reportService.GetMonthlyReportAsync(today.Year, today.Month, visit.Token);
                var report = await receipt.ReportTask;
                if (!IsCurrent(context, visit) || request != _loadVersion) return;
                receipt.ActivePhase = ReportFailurePhase.Dashboard;
                receipt.DashboardTask = _dashboardService.GetSummaryAsync(visit.Token);
                var dashboard = await receipt.DashboardTask;
                if (!IsCurrent(context, visit) || request != _loadVersion) return;
                receipt.ActivePhase = ReportFailurePhase.PrepareFinancial;
                var categories = report.SpendingByCategory.Take(6)
                    .Select(category => $"{category.CategoryDisplayName}: {CurrencyFormatter.Format(category.TotalAmount, report.Currency)}")
                    .ToArray();
                financial = new()
                {
                    PeriodText = $"{today:MMMM yyyy}",
                    ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(report.ExchangeRateProvenance),
                    IncomeText = CurrencyFormatter.Format(report.TotalIncome, report.Currency),
                    ExpenseText = CurrencyFormatter.Format(report.TotalExpense, report.Currency),
                    NetText = CurrencyFormatter.Format(report.NetAmount, report.Currency),
                    PlannedIncomeText = CurrencyFormatter.Format(dashboard.MonthlyIncome, dashboard.Currency),
                    CommittedExpenseText = CurrencyFormatter.Format(dashboard.MonthlyCommittedExpense, dashboard.Currency),
                    IsReportWarningVisible = !report.IsComplete,
                    ReportCompletenessStatus = report.IsComplete
                        ? $"{report.TransactionCount} recorded transaction{(report.TransactionCount == 1 ? string.Empty : "s")}."
                        : $"Incomplete: {report.ExcludedTransactionCount} transaction{(report.ExcludedTransactionCount == 1 ? string.Empty : "s")} excluded because rates are missing for {string.Join(", ", report.MissingExchangeRates ?? [])}.",
                    Categories = new(categories.Length == 0 ? ["No recorded expense categories for this month."] : categories),
                };
            }
            catch (OperationCanceledException canceled) when (visit.Token.IsCancellationRequested)
            { receipt.Retain(receipt.ActivePhase, canceled); receipt.ExpectedCancellation = true; return; }
            catch (Exception ex)
            {
                receipt.Retain(receipt.ActivePhase, ex); // Before copy, publication or other borrowed work.
                if (IsCurrent(context, visit) && request == _loadVersion)
                    Publish(context, visit, stamp, request, receipt,
                        entry => entry with { Financial = entry.Financial with { ReportCompletenessStatus = "Reports could not be loaded. Try Refresh." } });
                return;
            }
            // Observer errors are publication failures, not handled report-service errors.
            Publish(context, visit, stamp, request, receipt, entry => entry with { Financial = financial });
        }
        catch (Exception failure)
        {
            receipt.UnhandledOutcome = failure;
            if (receipt.Keeper.FirstFailure is null) receipt.Retain(ReportFailurePhase.LoadSetup, failure);
            throw;
        }
        finally { receipt.BodyReturned = true; }
    }

    private void Publish(ReportVisit context, PresentationVisitSnapshot visit, object? stamp,
        long? request, ReportOperationReceipt receipt, Func<ReportData, ReportData> prepare)
    {
        var oldRoot = Data;
        object? entryIdentity = null;
        string[] notices = [];
        bool Current() => IsCurrent(context, visit) && (!request.HasValue || request.Value == _loadVersion);
        void Notify(bool changing, object? identity)
        {
            foreach (var name in notices)
            {
                if (!_publication.IsCurrent(this, stamp) || !_publication.IsCurrentValue(this, identity) || !Current()) break;
                if (changing) OnPropertyChanging(name); else OnPropertyChanged(name);
                if (!_publication.IsCurrent(this, stamp) || !_publication.IsCurrentValue(this, identity) || !Current()) break;
            }
        }
        try
        {
            var result = _publication.TryPublish(this, stamp, entry =>
            {
                entryIdentity = _publication.ValueIdentity;
                var candidate = prepare(entry); // Carries the actual current entry's export status.
                notices = ChangedNames(entry, candidate).ToArray();
                return candidate;
            }, [nameof(IncomeText)], Current, (a, b) => a == b,
                _ => Notify(true, entryIdentity),
                _ => Notify(false, _publication.ValueIdentity));
            if (result is ObservablePublicationResult.Committed or ObservablePublicationResult.CommittedThenInvalidated)
            {
                ClearReplacedCategories(oldRoot);
                if (IsCurrent(context, visit))
                    SyncParitySnapshot();
            }
        }
        catch (Exception first)
        {
            receipt.Retain(ReportFailurePhase.Presentation, first);
            // Core retains borrowed notifier FIRST. Safe backing precedes finite old receiver cleanup.
            ReplaceVisit(null, first, oldRoot);
            throw;
        }
    }

    private void ClearReplacedCategories(ReportData old)
    {
        var backing = old.Financial.Categories.Backing;
        if (!ReferenceEquals(backing, Data.Financial.Categories.Backing) && backing.Count != 0)
            backing.Clear(); // Only a retained old alias can emit this Reset.
    }

    private static IEnumerable<string> ChangedNames(ReportData old, ReportData next)
    {
        if (old.Financial.PeriodText != next.Financial.PeriodText) yield return nameof(PeriodText);
        if (old.Financial.ExchangeRateProvenanceText != next.Financial.ExchangeRateProvenanceText) yield return nameof(ExchangeRateProvenanceText);
        if (old.Financial.IncomeText != next.Financial.IncomeText) yield return nameof(IncomeText);
        if (old.Financial.ExpenseText != next.Financial.ExpenseText) yield return nameof(ExpenseText);
        if (old.Financial.NetText != next.Financial.NetText) yield return nameof(NetText);
        if (old.Financial.PlannedIncomeText != next.Financial.PlannedIncomeText) yield return nameof(PlannedIncomeText);
        if (old.Financial.CommittedExpenseText != next.Financial.CommittedExpenseText) yield return nameof(CommittedExpenseText);
        if (old.Financial.IsReportWarningVisible != next.Financial.IsReportWarningVisible) yield return nameof(IsReportWarningVisible);
        if (old.Financial.ReportCompletenessStatus != next.Financial.ReportCompletenessStatus) yield return nameof(ReportCompletenessStatus);
        if (!ReferenceEquals(old.Financial.Categories, next.Financial.Categories)) yield return nameof(CategoryBreakdown);
        if (old.ExportStatus != next.ExportStatus) yield return nameof(ExportStatus);
    }

    private static readonly string[] Names = [nameof(PeriodText), nameof(ExchangeRateProvenanceText),
        nameof(IncomeText), nameof(ExpenseText), nameof(NetText), nameof(PlannedIncomeText),
        nameof(CommittedExpenseText), nameof(IsReportWarningVisible), nameof(ReportCompletenessStatus),
        nameof(CategoryBreakdown), nameof(ExportStatus)];

    private Task ExportAsync(string extension, Func<Stream, CancellationToken, Task> export)
    {
        var context = _currentVisit;
        if (context is null) return Task.CompletedTask;
        if (_work?.IsClosing == true && ReferenceEquals(_currentVisit, context) && !context.Work.IsClosing
            && context.Visit.IsCurrent(context.Visit.Capture()))
            return _work.RunAsync(_ => Task.CompletedTask);
        if (!IsCurrent(context)) return Task.CompletedTask;
        var receipt = context.Prefund("export");
        Task Body(CancellationToken stopping)
        {
            var original = ExportCoreAsync(context, receipt, extension, export, stopping);
            receipt.BodyTask = original;
            return original;
        }
        return RunOriginal(context, receipt, () => _work is null ? Body(default) : _work.RunAsync(Body));
    }

    private async Task ExportCoreAsync(ReportVisit context, ReportOperationReceipt receipt,
        string extension, Func<Stream, CancellationToken, Task> export, CancellationToken stopping = default)
    {
        var visit = context.Visit.Capture();
        Exception? unhandled = null;
        void Status(string text)
        {
            if (IsCurrent(context, visit))
                Publish(context, visit, _publication.Capture(this), null, receipt,
                    entry => entry with { ExportStatus = text });
        }
        try
        {
            if (!IsCurrent(context, visit)) return;
            Exception? bodyFailure = null;
            var canceled = false;
            try
            {
                receipt.ActivePhase = ReportFailurePhase.LinkedToken;
                receipt.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(visit.Token, stopping);
                var ct = receipt.Cancellation.Token;
                var timestamp = _timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss");
                var fileName = $"Kanakkupilla-Phase1-Report-{timestamp}.{extension}";
                receipt.ActivePhase = ReportFailurePhase.Picker;
                receipt.PickerTask = _userFileService.SaveFileAsync(CreateExportPickerRequest(fileName, extension), ct);
                receipt.Destination = await receipt.PickerTask;
                if (IsCurrent(context, visit) && receipt.Destination is not null)
                {
                    receipt.ActivePhase = ReportFailurePhase.OpenWrite;
                    receipt.OpenTask = receipt.Destination.OpenWriteAsync(ct);
                    receipt.Stream = await receipt.OpenTask;
                    ct.ThrowIfCancellationRequested();
                    if (IsCurrent(context, visit))
                    {
                        receipt.StartedWriting = true;
                        receipt.ActivePhase = ReportFailurePhase.Export;
                        if (receipt.Stream.CanSeek) receipt.Stream.SetLength(0);
                        receipt.ExportTask = export(receipt.Stream, ct);
                        await receipt.ExportTask;
                    }
                }
            }
            catch (OperationCanceledException failure) when (visit.Token.IsCancellationRequested || stopping.IsCancellationRequested)
            {
                receipt.Retain(receipt.ActivePhase, failure);
                receipt.ExpectedCancellation = canceled = true;
                bodyFailure = failure;
            }
            catch (Exception failure)
            {
                receipt.Retain(receipt.ActivePhase, failure);
                bodyFailure = failure;
            }
            finally
            {
                if (receipt.Stream is not null)
                {
                    receipt.StreamDisposeEntered = true;
                    try
                    {
                        receipt.StreamDisposeReturn = receipt.Stream.DisposeAsync();
                        receipt.StreamDisposeReturned = true;
                        await receipt.StreamDisposeReturn.Value; // This actual ValueTask is consumed once.
                        receipt.StreamDisposeAwaitReturned = true;
                    }
                    catch (Exception failure)
                    {
                        receipt.Retain(ReportFailurePhase.StreamDispose, failure);
                        bodyFailure ??= failure;
                        canceled = false; // A cleanup failure is not a token-only cancellation.
                    }
                }
            }
            if (bodyFailure is not null)
            {
                if (receipt.Destination is not null && receipt.StartedWriting)
                {
                    receipt.DeleteEntered = true;
                    try
                    {
                        receipt.DeleteTask = receipt.Destination.DeleteAsync(CancellationToken.None);
                        await receipt.DeleteTask;
                        receipt.DeleteAwaitReturned = true;
                    }
                    catch (Exception failure) { receipt.Retain(ReportFailurePhase.Delete, failure); }
                }
                if (!canceled) Status("The export could not be completed. Check the selected destination before trying again.");
                // Handled body errors remain raw receipts with a successful Main. Do not send
                // private body diagnostics through AppWorkLifetime's fault-logging path.
                return;
            }
            if (!IsCurrent(context, visit)) return;
            if (receipt.Destination is null) Status("Export canceled. No file was created.");
            else
            {
                string text;
                try { text = $"Export saved as {receipt.Destination.Name}."; }
                catch (Exception failure)
                {
                    receipt.Retain(ReportFailurePhase.PrepareExportStatus, failure);
                    Status("The export could not be completed. Check the selected destination before trying again.");
                    return;
                }
                Status(text);
            }
        }
        catch (Exception failure) { receipt.UnhandledOutcome = unhandled = failure; throw; }
        finally
        {
            var cleanup = new PresentationCleanup(unhandled);
            if (receipt.Destination is not null)
            {
                receipt.FileDisposeEntered = true;
                cleanup.Attempt(() =>
                {
                    try { receipt.Destination.Dispose(); receipt.FileDisposeReturned = true; }
                    catch (Exception failure) { receipt.Retain(ReportFailurePhase.FileDispose, failure); throw; }
                });
            }
            if (receipt.Cancellation is not null)
            {
                receipt.TokenDisposeEntered = true;
                cleanup.Attempt(() =>
                {
                    try { receipt.Cancellation.Dispose(); receipt.TokenDisposeReturned = true; }
                    catch (Exception failure) { receipt.Retain(ReportFailurePhase.TokenDispose, failure); throw; }
                });
            }
            receipt.BodyReturned = true;
            try { cleanup.ThrowIfFailed(); } // Only existing unhandled presentation/final-cleanup failures fault Main.
            catch (Exception failure) { receipt.UnhandledOutcome = failure; throw; }
        }
    }

    private bool IsCurrent(ReportVisit context)
        => IsCurrent(context, context.Visit.Capture());

    private bool IsCurrent(ReportVisit context, PresentationVisitSnapshot visit)
        => ReferenceEquals(_currentVisit, context) && !context.Work.IsClosing
            && _work?.IsClosing != true && context.Visit.IsCurrent(visit);

    private sealed class ReportVisit
    {
        internal AccountVisitWork Work { get; } = new();
        internal PresentationVisit Visit => Work.Visit;
        internal LiveExchangeRateVisitBinding Rates { get; }
        internal List<ReportOperationReceipt> Operations { get; } = [];
        internal ReportOperationReceipt Retirement { get; }
        internal Task? Departure;
        internal ReportVisit(ILiveExchangeRateSession? rates, Func<ReportVisit, Task> refresh)
        {
            Retirement = Prefund("departure");
            Rates = new(rates, () => refresh(this));
            Work.RateBinding = Rates;
        }
        internal ReportOperationReceipt Prefund(string kind)
        {
            var receipt = new ReportOperationReceipt(kind, Work);
            Operations.Add(receipt);
            return receipt;
        }
    }

    internal enum ReportFailurePhase
    {
        Invocation, Attach, LoadSetup, Report, Dashboard, PrepareFinancial, LinkedToken, Picker, OpenWrite,
        Export, StreamDispose, Delete, FileDispose, TokenDispose, PrepareExportStatus, Presentation,
        RetirePublication, RetireCancel, RetireRates, RetireCategories, RetireExtraCategories,
        RetireNotice0, RetireNotice1, RetireNotice2, RetireNotice3, RetireNotice4, RetireNotice5,
        RetireNotice6, RetireNotice7, RetireNotice8, RetireNotice9, RetireNotice10, DepartureJoin, Count
    }

    // One prefunded packet per original operation (and per departure). Each finite phase
    // has at most one borrowed invocation. Re-observing that phase does not manufacture
    // another invocation; the SAME exception received in distinct phases remains distinct.
    // No exception text, sink or Task wrapper lives here.
    internal sealed class ReportOperationReceipt(string kind, AccountVisitWork owner)
    {
        internal string Kind { get; } = kind;
        internal AccountVisitWork Owner { get; } = owner;
        internal OperationLocalExceptionKeeper Keeper { get; } = new();
        private readonly Exception?[] _phaseFailures = new Exception?[(int)ReportFailurePhase.Count];
        private readonly ReportFailurePhase[] _failureOrder = new ReportFailurePhase[(int)ReportFailurePhase.Count];
        private int _failureCount;
        internal IReadOnlyList<Exception> OrderedFailures => _failureOrder.Take(_failureCount)
            .Select(phase => _phaseFailures[(int)phase]!).ToArray();
        internal Exception? FailureAt(ReportFailurePhase phase) => _phaseFailures[(int)phase];
        internal void Retain(ReportFailurePhase phase, Exception actual)
        {
            if (_phaseFailures[(int)phase] is not null) return;
            _phaseFailures[(int)phase] = actual; // Direct raw custody before keeper/order bookkeeping.
            Keeper.RetainFirst(actual);
            _failureOrder[_failureCount++] = phase;
        }
        internal Exception? UnhandledOutcome; // Distinct from a handled raw body's keeper FIRST.
        internal ReportFailurePhase ActivePhase;
        internal Task? Main;
        internal Task? BodyTask;
        internal Task? OwnedDepartureTask;
        internal bool DepartureAwaitReturned, ReleaseEntered, ReleaseReturned;
        internal Task<MonthlyReportDto>? ReportTask;
        internal Task<DashboardSummaryDto>? DashboardTask;
        internal Task<IUserFile?>? PickerTask;
        internal Task<Stream>? OpenTask;
        internal Task? ExportTask;
        internal Task? DeleteTask;
        internal IUserFile? Destination;
        internal Stream? Stream;
        internal CancellationTokenSource? Cancellation;
        internal ValueTask? StreamDisposeReturn;
        internal bool BodyReturned, ExpectedCancellation, StartedWriting;
        internal bool StreamDisposeEntered, StreamDisposeReturned, StreamDisposeAwaitReturned;
        internal bool DeleteEntered, DeleteAwaitReturned, FileDisposeEntered, FileDisposeReturned;
        internal bool TokenDisposeEntered, TokenDisposeReturned;
        internal bool KnownResourceReturns
            => (Stream is null || StreamDisposeReturned && StreamDisposeAwaitReturned)
                && (Destination is null || FileDisposeReturned)
                && (Cancellation is null || TokenDisposeReturned)
                && (!DeleteEntered || DeleteAwaitReturned);
    }

    private sealed record ReportData(Financial Financial, string ExportStatus);

    private sealed class Categories
    {
        internal ObservableCollection<string> Backing { get; }
        internal ReadOnlyObservableCollection<string> View { get; }
        internal Categories(IEnumerable<string> values)
        {
            Backing = new(values);
            View = new(Backing);
        }
    }

    private sealed record Financial
    {
        internal string IncomeText { get; init; } = "₹0";
        internal string ExpenseText { get; init; } = "₹0";
        internal string NetText { get; init; } = "₹0";
        internal string PlannedIncomeText { get; init; } = "₹0";
        internal string CommittedExpenseText { get; init; } = "₹0";
        internal string PeriodText { get; init; } = string.Empty;
        internal string ReportCompletenessStatus { get; init; } = string.Empty;
        internal bool IsReportWarningVisible { get; init; }
        internal string ExchangeRateProvenanceText { get; init; } = string.Empty;
        internal Categories Categories { get; init; } = new([]);
        internal static Financial Empty() => new()
        {
            IncomeText = string.Empty,
            ExpenseText = string.Empty,
            NetText = string.Empty,
            PlannedIncomeText = string.Empty,
            CommittedExpenseText = string.Empty,
        };
    }

    private static UserFilePickerRequest CreateExportPickerRequest(
        string fileName,
        string extension) => extension switch
        {
            "pdf" => new(
                "Save Kanakkupilla PDF report",
                fileName,
                "PDF document",
                extension,
                "application/pdf",
                "com.adobe.pdf",
                UserFilePurpose.ReportExport),
            "xlsx" => new(
                "Save Kanakkupilla Excel report",
                fileName,
                "Excel workbook",
                extension,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "org.openxmlformats.spreadsheetml.sheet",
                UserFilePurpose.ReportExport),
            _ => new(
                "Save Kanakkupilla CSV report",
                fileName,
                "CSV document",
                extension,
                "text/csv",
                "public.comma-separated-values-text",
                UserFilePurpose.ReportExport),
        };
}
