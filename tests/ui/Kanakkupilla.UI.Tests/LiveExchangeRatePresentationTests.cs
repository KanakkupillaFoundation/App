using System.Globalization;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LiveExchangeRatePresentationTests : IAsyncLifetime
{
    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }

    [Theory]
    [InlineData("en-US", "0.000001")]
    [InlineData("en-US", "0.1234567890123456789012345678")]
    [InlineData("en-US", "1000000")]
    [InlineData("de-DE", "0.000001")]
    [InlineData("de-DE", "0.1234567890123456789012345678")]
    [InlineData("de-DE", "1000000")]
    [InlineData("hi-IN", "0.000001")]
    [InlineData("hi-IN", "0.1234567890123456789012345678")]
    [InlineData("hi-IN", "1000000")]
    public async Task CachedQuote_RoundTripsThroughExplicitManualSaveAcrossRatesAndCultures(
        string cultureName, string quoteText)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var expectedRate = decimal.Parse(quoteText, CultureInfo.InvariantCulture);
            var writes = new List<ExchangeRateSetupDto>();
            var workbook = RecordingServiceProxy.Create<IWorkbookSetupService>((method, args) => method.Name switch
            {
                nameof(IWorkbookSetupService.GetExchangeRatesAsync) => Task.FromResult<IReadOnlyList<ExchangeRateDto>>([]),
                nameof(IWorkbookSetupService.UpsertExchangeRateAsync) => RecordWrite(writes, (ExchangeRateSetupDto)args![0]!),
                _ => throw new InvalidOperationException("Unexpected workbook mutation."),
            });
            var rates = new RecordingLiveRateService();
            rates.Status = rates.Status with
            {
                Quotes = [.. rates.Status.Quotes.Select(quote => quote with { RateToInr = expectedRate })],
            };
            var session = new RecordingLiveRateSession();
            var editor = new ExchangeRateEditorViewModel(workbook, () => Task.CompletedTask, rates, session);
            await editor.OnNavigatedToAsync();

            editor.UseCachedQuoteCommand.Execute(null);

            Assert.Empty(writes);
            Assert.Contains("ExchangeRate-API", editor.ProvenanceNotes);
            Assert.Contains("UTC", editor.ProvenanceNotes);
            Assert.Equal(0, rates.RefreshCalls);

            await editor.SaveCommand.ExecuteAsync(null);

            var saved = Assert.Single(writes);
            Assert.Equal(Currency.USD, saved.Currency);
            Assert.Equal(expectedRate, saved.RateToInr);
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    [Theory]
    [InlineData("de-DE", "1.23")]
    [InlineData("de-DE", "0.1234567890123456789012345678")]
    [InlineData("en-US", "0.1234567890123456789012345678")]
    [InlineData("hi-IN", "0.1234567890123456789012345678")]
    public async Task ExistingManualRate_RoundTripsUnchangedThroughLoadAndExplicitSave(
        string cultureName, string recordedRateText)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var recorded = new ExchangeRateDto(Guid.NewGuid(), Currency.USD,
                decimal.Parse(recordedRateText, CultureInfo.InvariantCulture), "Owner bank quote",
                LiveRateTestData.Now.UtcDateTime);
            var writes = new List<ExchangeRateSetupDto>();
            var workbook = RecordingServiceProxy.Create<IWorkbookSetupService>((method, args) => method.Name switch
            {
                nameof(IWorkbookSetupService.GetExchangeRatesAsync) => Task.FromResult<IReadOnlyList<ExchangeRateDto>>([recorded]),
                nameof(IWorkbookSetupService.UpsertExchangeRateAsync) => RecordWrite(writes, (ExchangeRateSetupDto)args![0]!),
                _ => throw new InvalidOperationException("Unexpected workbook mutation."),
            });
            var editor = new ExchangeRateEditorViewModel(workbook, () => Task.CompletedTask);
            await editor.OnNavigatedToAsync();

            await editor.LoadAsync();

            Assert.Empty(writes);

            await editor.SaveCommand.ExecuteAsync(null);

            var saved = Assert.Single(writes);
            Assert.Equal(recorded.Currency, saved.Currency);
            Assert.Equal(recorded.RateToInr, saved.RateToInr);
            Assert.Equal(recorded.Notes, saved.Notes);
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }

    [Fact]
    public async Task NewProviderCache_PreservesManualRateDraftAndCurrencySelection()
    {
        var workbook = RecordingServiceProxy.Create<IWorkbookSetupService>((_, _) =>
            throw new InvalidOperationException("A cache notification must never mutate the workbook."));
        var rates = new RecordingLiveRateService();
        var session = new RecordingLiveRateSession();
        var editor = new ExchangeRateEditorViewModel(workbook, () => Task.CompletedTask, rates, session);
        await editor.OnNavigatedToAsync();
        editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.EUR);
        editor.RateToInrText = "91.987654321";
        editor.ProvenanceNotes = "Owner bank quote";
        rates.Status = rates.Status with { IsStale = true };

        session.PublishRatesChanged();

        Assert.Equal(Currency.EUR, editor.SelectedCurrency!.Value);
        Assert.Equal("91.987654321", editor.RateToInrText);
        Assert.Equal("Owner bank quote", editor.ProvenanceNotes);
        Assert.Contains("stale", editor.CachedPreviewText);
        Assert.Equal(0, rates.RefreshCalls);
    }

    [Fact]
    public async Task AccountRateNotification_UpdatesEstimateWithoutChangingNativeEvidenceOrThresholdDraft()
    {
        var workspace = new RecordingValuationWorkspace();
        var session = new RecordingLiveRateSession();
        var detail = new AccountWorkspaceDetailViewModel(workspace, new LiveRateNavigation(), session);
        await detail.ConfigureAndLoadAsync(workspace.AccountId);
        detail.MinimumThresholdEnabled = true;
        detail.MinimumThresholdText = "12.50";
        detail.MaximumThresholdEnabled = true;
        detail.MaximumThresholdText = "150.75";
        var originalRange = detail.SelectedRangeChoice;
        var nativeBalance = detail.CurrentBalanceText;
        var nativeTrend = detail.TrendBalances.ToArray();
        workspace.PreferredValue = 999m;
        workspace.Provenance = new(ValuationExchangeRateSourceKind.ExchangeRateApiCache,
            LiveRateTestData.Now.AddHours(-2), IsStale: true);

        session.PublishRatesChanged();

        Assert.Contains("999", detail.PreferredBalanceText);
        Assert.Contains("stale", detail.ExchangeRateProvenanceText);
        Assert.Equal("12.50", detail.MinimumThresholdText);
        Assert.Equal("150.75", detail.MaximumThresholdText);
        Assert.Same(originalRange, detail.SelectedRangeChoice);
        Assert.Equal(nativeBalance, detail.CurrentBalanceText);
        Assert.Equal(nativeTrend, detail.TrendBalances.ToArray());
        Assert.Equal(0, workspace.ThresholdWrites);
        await detail.ClearForDepartureAsync();
        var readsAfterDeparture = workspace.Reads;
        session.PublishRatesChanged();
        Assert.Equal(readsAfterDeparture, workspace.Reads);
    }

    [Fact]
    public async Task FinanceRateNotification_RetainsInlineLoanActionsAndTopFormDrafts()
    {
        var loan = new LoanEmiDto(Guid.NewGuid(), "Foreign loan", 1000m, 10m, 12, 1,
            Currency.USD, true, NextDueDate: new(2026, 10, 1), MonthlyAmountInInr: 750m);
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => Task.FromResult(new PlanSummaryDto(750m, 0m, 0m, 1, 0, 0, [])),
            nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult<IReadOnlyList<LoanEmiDto>>([loan]),
            _ => throw new InvalidOperationException("A rate update must not post a loan action."),
        });
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((_, _) => throw new InvalidOperationException());
        var workbook = RecordingServiceProxy.Create<IWorkbookSetupService>((_, _) => throw new InvalidOperationException());
        var servicing = RecordingServiceProxy.Create<ILoanEmiServicingService>((_, _) =>
            throw new InvalidOperationException("An indicative rate update must never record a lender action."));
        var session = new RecordingLiveRateSession();
        var feature = new FinanceFeatureViewModel(FeatureIds.Emis, setup, plan, workbook, _work,
            loanEmiServicingService: servicing, liveRates: session);
        await feature.OnNavigatedToAsync();
        feature.NameText = "Unsaved loan title";
        feature.AmountText = "42.75";
        var row = Assert.Single(feature.Rows);
        row.LoanPrepaymentAmountText = "20.42";
        row.LoanPrepaymentNoteText = "Unsaved prepayment note";
        row.SelectedLoanPrepaymentStrategy = row.LoanPrepaymentStrategies[1];
        row.LoanNewAnnualRateText = "11.75";
        row.LoanRateReasonText = "Unsaved rate reason";
        row.SelectedLoanRateChangeStrategy = row.LoanRateChangeStrategies[1];
        row.LoanClosureReasonText = "Unsaved closure reason";
        row.LoanActionDate = LiveRateTestData.Now;
        row.IsLoanPrepaymentEditorVisible = row.IsLoanRateEditorVisible = row.IsLoanClosureConfirmationVisible = true;
        var nativeOutstanding = row.LoanOutstandingLabel;
        loan = loan with { MonthlyAmountInInr = 999m };

        session.PublishRatesChanged();

        Assert.Same(row, Assert.Single(feature.Rows));
        Assert.Contains("999", row.Amount);
        Assert.Equal("Unsaved loan title", feature.NameText);
        Assert.Equal("42.75", feature.AmountText);
        Assert.Equal("20.42", row.LoanPrepaymentAmountText);
        Assert.Equal("Unsaved prepayment note", row.LoanPrepaymentNoteText);
        Assert.Same(row.LoanPrepaymentStrategies[1], row.SelectedLoanPrepaymentStrategy);
        Assert.Equal("11.75", row.LoanNewAnnualRateText);
        Assert.Equal("Unsaved rate reason", row.LoanRateReasonText);
        Assert.Same(row.LoanRateChangeStrategies[1], row.SelectedLoanRateChangeStrategy);
        Assert.Equal("Unsaved closure reason", row.LoanClosureReasonText);
        Assert.Equal(LiveRateTestData.Now, row.LoanActionDate);
        Assert.True(row.IsLoanPrepaymentEditorVisible && row.IsLoanRateEditorVisible && row.IsLoanClosureConfirmationVisible);
        Assert.Equal(nativeOutstanding, row.LoanOutstandingLabel);
    }

    [Fact]
    public async Task ExpandedAccountRateNotification_RetainsSelectedCardDetailAndThresholdDraft()
    {
        await RunAccountUiAsync(async () =>
        {
            var workspace = new RecordingValuationWorkspace();
            var session = new RecordingLiveRateSession();
            var accounts = RecordingServiceProxy.Create<IAccountService>((_, _) =>
                throw new InvalidOperationException("Workspace rate reads must not mutate native accounts."));
            var list = new AccountListViewModel(new LiveRateNavigation(), accounts,
                new LiveRateCurrentUser(), workspace, session);
            await list.OnNavigatedToAsync();
            await list.SetExpandedWorkspaceAsync(true);
            var selected = list.SelectedAccount!;
            selected.MinimumThresholdText = "77.25";
            workspace.PreferredValue = 1234m;

            session.PublishRatesChanged();

            Assert.Same(selected, list.SelectedAccount);
            Assert.Equal("77.25", selected.MinimumThresholdText);
            Assert.Single(list.Accounts);
            Assert.True(list.Accounts[0].IsSelected);
            Assert.Equal(workspace.AccountId, list.Accounts[0].Id);
            Assert.Equal(0, workspace.ThresholdWrites);

        });
    }

    [Theory]
    [InlineData(false, "success")]
    [InlineData(false, "fault")]
    [InlineData(false, "cancel")]
    [InlineData(true, "success")]
    [InlineData(true, "fault")]
    [InlineData(true, "cancel")]
    public async Task AccountFxDeparture_JoinsFullWrapperAndKeepsItsHandledOutcome(bool expanded, string outcome)
    {
        await RunAccountUiAsync(async () =>
        {
            var data = new RecordingValuationWorkspace();
            var session = new RecordingLiveRateSession();
            var workspaceRead = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var detailRead = new TaskCompletionSource<AccountWorkspaceDetailDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var hold = false;
            var detailCalls = 0;
            var workspaceCalls = 0;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) => method.Name switch
            {
                nameof(IAccountWorkspaceService.GetWorkspaceAsync) => WorkspaceRead(),
                nameof(IAccountWorkspaceService.GetDetailAsync) => DetailRead((Guid)args![0]!),
                _ => throw new InvalidOperationException("FX must not write native financial data."),
            });
            Task<AccountWorkspaceDto> WorkspaceRead()
            {
                workspaceCalls++;
                return hold ? workspaceRead.Task : data.GetWorkspaceAsync();
            }
            Task<AccountWorkspaceDetailDto?> DetailRead(Guid id)
            {
                detailCalls++;
                return hold ? detailRead.Task : data.GetDetailAsync(id);
            }
            AccountListViewModel? list = null;
            AccountWorkspaceDetailViewModel detail;
            Task? departure = null;
            Exception? observation = null;
            if (expanded)
            {
                list = new AccountListViewModel(new LiveRateNavigation(), null!, new LiveRateCurrentUser(), workspace, session);
                await list.OnNavigatedToAsync();
                await list.SetExpandedWorkspaceAsync(true);
                detail = Assert.IsType<AccountWorkspaceDetailViewModel>(list.SelectedAccount);
            }
            else
            {
                detail = new AccountWorkspaceDetailViewModel(workspace, new LiveRateNavigation(), session);
                await detail.ConfigureAndLoadAsync(data.AccountId);
            }
            try
            {
                detail.MinimumThresholdText = "77.25";
                var range = detail.SelectedRangeChoice;
                var trend = detail.TrendBalances.ToArray();
                var nativeBalance = detail.CurrentBalanceText;
                hold = true;
                session.PublishRatesChanged();
                Assert.Equal(2, detailCalls);
                Assert.Equal(expanded ? 2 : 0, workspaceCalls);
                Assert.Equal("77.25", detail.MinimumThresholdText);
                Assert.Same(range, detail.SelectedRangeChoice);
                Assert.Equal(trend, detail.TrendBalances.ToArray());
                Assert.Equal(nativeBalance, detail.CurrentBalanceText);
                departure = expanded ? list!.OnNavigatedFromAsync() : detail.ClearForDepartureAsync();
                Assert.False(departure.IsCompleted);
                Assert.Equal(Guid.Empty, detail.AccountId);
                Assert.Empty(detail.MinimumThresholdText);
                if (expanded)
                {
                    Assert.Null(list!.SelectedAccount);
                    SetOutcome(workspaceRead, await data.GetWorkspaceAsync(), outcome);
                    Assert.False(departure.IsCompleted); // The actual original detail wrapper is still held.
                }
                SetOutcome(detailRead, await data.GetDetailAsync(data.AccountId), outcome);
                await departure; // Original wrapper intentionally handles its raw fault/cancellation.
                Assert.Empty(detail.CurrentBalanceText);
                Assert.Empty(detail.TrendBalances);
                Assert.Equal(0, data.ThresholdWrites);
                var calls = detailCalls + workspaceCalls;
                session.PublishRatesChanged();
                Assert.Equal(calls, detailCalls + workspaceCalls);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                workspaceRead.TrySetResult(await data.GetWorkspaceAsync());
                detailRead.TrySetResult(await data.GetDetailAsync(data.AccountId));
                departure ??= expanded ? list!.OnNavigatedFromAsync() : detail.ClearForDepartureAsync();
                var failure = await Record.ExceptionAsync(() => departure);
                if (observation is not null)
                {
                    if (failure is not null && !ReferenceEquals(failure, observation))
                        throw new AggregateException(observation, failure);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observation).Throw();
                }
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }

        });
    }

    [Fact]
    public Task AccountFxWrapper_IsReservedBeforeItsServiceSynchronouslyDeparts()
        => OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var data = new RecordingValuationWorkspace();
            var read = new TaskCompletionSource<AccountWorkspaceDetailDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = new RecordingLiveRateSession();
            var hold = false;
            var calls = 0;
            AccountWorkspaceDetailViewModel? detail = null;
            Task? departure = null;
            Exception? observation = null;
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetDetailAsync), method.Name);
                calls++;
                if (!hold) return data.GetDetailAsync((Guid)args![0]!);
                departure = detail!.ClearForDepartureAsync();
                Assert.Same(departure, detail.ClearForDepartureAsync());
                Assert.False(departure.IsCompleted);
                return read.Task;
            });
            detail = new AccountWorkspaceDetailViewModel(workspace, new LiveRateNavigation(), session);
            await detail.ConfigureAndLoadAsync(data.AccountId);
            try
            {
                hold = true;
                session.PublishRatesChanged();
                Assert.Equal(2, calls);
                Assert.NotNull(departure);
                Assert.False(departure.IsCompleted);
                read.SetException(new IOException("Handled original FX read"));
                await departure;
                Assert.Equal(Guid.Empty, detail.AccountId);
                Assert.Empty(detail.CurrentBalanceText);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                read.TrySetResult(await data.GetDetailAsync(data.AccountId));
                departure ??= detail.ClearForDepartureAsync();
                var failure = await Record.ExceptionAsync(() => departure);
                if (observation is not null)
                {
                    if (failure is not null && !ReferenceEquals(failure, observation))
                        throw new AggregateException(observation, failure);
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observation).Throw();
                }
                if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
        });

    private static void SetOutcome<T>(TaskCompletionSource<T> original, T value, string outcome)
    {
        if (outcome == "fault") original.SetException(new IOException("Handled original FX read"));
        else if (outcome == "cancel") original.SetCanceled();
        else original.SetResult(value);
    }

    private static Task RecordWrite(List<ExchangeRateSetupDto> writes, ExchangeRateSetupDto rate)
    {
        writes.Add(rate);
        return Task.CompletedTask;
    }

    private sealed class RecordingValuationWorkspace : IAccountWorkspaceService
    {
        public Guid AccountId { get; } = Guid.NewGuid();
        public decimal PreferredValue { get; set; } = 750m;
        public ValuationExchangeRateProvenanceDto Provenance { get; set; } = ValuationExchangeRateProvenanceDto.Manual;
        public int Reads { get; private set; }
        public int ThresholdWrites { get; private set; }
        private AccountWorkspaceAccountDto Account => new(AccountId, "Foreign cash", AccountType.Cash,
            Currency.USD, 10m, PreferredValue, null, false, 0, AccountWorkspaceGroup.Everyday,
            AccountReportRole.LiquidAsset, 5m, 200m, AccountBalanceThresholdState.WithinRange, Provenance);

        public Task<AccountWorkspaceDto> GetWorkspaceAsync(bool includeArchived = false, CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult(new AccountWorkspaceDto(Currency.INR, PreferredValue, [], 1, 0,
                [new AccountWorkspaceGroupDto(AccountWorkspaceGroup.Everyday, "Cash", PreferredValue, [], [Account])], Provenance));
        }

        public Task<AccountWorkspaceDetailDto?> GetDetailAsync(Guid accountId,
            AccountTrendRange range = AccountTrendRange.NinetyDays, CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult<AccountWorkspaceDetailDto?>(new(Account, Currency.INR, range,
                new(2026, 9, 1), new(2026, 10, 1), 10m, 10m, 0m, 10m, 10m, 0,
                [new(new(2026, 10, 1), 10m)], [], Provenance));
        }

        public Task SaveThresholdsAsync(Guid accountId, decimal? minimumBalance, decimal? maximumBalance,
            CancellationToken ct = default)
        { ThresholdWrites++; return Task.CompletedTask; }
        public Task RestoreArchivedAsync(Guid accountId, CancellationToken ct = default)
            => throw new InvalidOperationException("A rate notification must not restore an account.");
    }
    private static async Task RunAccountUiAsync(Func<Task> body)
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }

}
