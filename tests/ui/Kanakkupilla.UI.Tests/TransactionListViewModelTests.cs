using System.Xml.Linq;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class TransactionListViewModelTests
{
    private static readonly Guid SourceAccountId = Guid.NewGuid();
    private static readonly Guid DestinationAccountId = Guid.NewGuid();

    [Fact]
    public async Task LoadAndApplyFilters_ExposeAccountTagAndNormalizedQueryChoices()
    {
        var service = new RecordingTransactionService(
        [
            new TransactionDto(
                Guid.NewGuid(),
                SourceAccountId,
                "Main account",
                500m,
                Currency.INR,
                TransactionType.Transfer,
                "transfer",
                "Transfer",
                "Reserve move",
                new DateOnly(2025, 6, 15),
                ["Family"],
                false,
                DestinationAccountId,
                "Reserve account"),
        ]);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2025, 6, 30, 12, 0, 0, TimeSpan.Zero)));

        await viewModel.OnNavigatedToAsync();

        Assert.False(viewModel.IsEmpty);
        Assert.Equal("1 transaction", viewModel.FilterResultLabel);
        Assert.Contains(viewModel.AccountFilters, option => option.AccountId == SourceAccountId);
        Assert.Contains(viewModel.AccountFilters, option => option.AccountId == DestinationAccountId);
        Assert.Contains(viewModel.CategoryFilters, option => option.Category == "transfer");
        var row = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);
        Assert.Equal("Main account -> Reserve account", row.AccountSummary);
        Assert.Equal("Family", row.TagsSummary);

        viewModel.SearchText = " family ";
        viewModel.SelectedAccountFilter = viewModel.AccountFilters.Single(
            option => option.AccountId == DestinationAccountId);
        viewModel.SelectedTypeFilter = viewModel.TypeFilters.Single(
            option => option.TransactionType == TransactionType.Transfer);
        viewModel.SelectedCategoryFilter = viewModel.CategoryFilters.Single(
            option => option.Category == "transfer");
        await viewModel.ApplyFiltersCommand.ExecuteAsync(null);

        Assert.True(viewModel.HasActiveFilters);
        Assert.Equal(DestinationAccountId, service.LastAccountId);
        Assert.Equal(TransactionType.Transfer, service.LastType);
        Assert.Equal("transfer", service.LastCategory);
        Assert.Equal(" family ", service.LastSearchText);

        await viewModel.ClearFiltersCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasActiveFilters);
        Assert.Equal(string.Empty, viewModel.SearchText);
        Assert.Null(service.LastAccountId);
        Assert.Null(service.LastType);
        Assert.Null(service.LastCategory);
        Assert.Equal(string.Empty, service.LastSearchText);
    }

    [Fact]
    public async Task VoidFlow_RequiresAReasonBeforeCallingAppendOnlyService()
    {
        var transactionId = Guid.NewGuid();
        var service = new RecordingTransactionService(
        [
            new TransactionDto(
                transactionId,
                SourceAccountId,
                "Main account",
                500m,
                Currency.INR,
                TransactionType.Expense,
                "food",
                "Food",
                null,
                new DateOnly(2025, 6, 15),
                [],
                false),
        ]);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2025, 6, 30, 12, 0, 0, TimeSpan.Zero)));
        await viewModel.OnNavigatedToAsync();
        var row = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);

        await row.VoidCommand.ExecuteAsync(row);
        Assert.True(row.IsVoidPending);
        Assert.Null(service.LastVoid);

        await row.VoidCommand.ExecuteAsync(row);
        Assert.Null(service.LastVoid);
        Assert.Contains("reason", viewModel.TransactionActionStatus, StringComparison.OrdinalIgnoreCase);

        row.VoidReason = "Entered twice.";
        await row.VoidCommand.ExecuteAsync(row);

        Assert.Equal((transactionId, "Entered twice."), service.LastVoid);
    }

    [Fact]
    public async Task SplitExpense_ExposesAllocationFiltersAndReadableRowSummary()
    {
        var service = new RecordingTransactionService(
        [
            new TransactionDto(
                Guid.NewGuid(),
                SourceAccountId,
                "Main account",
                1_000m,
                Currency.INR,
                TransactionType.Expense,
                "split",
                "Split transaction",
                "Mixed purchase",
                new DateOnly(2025, 6, 15),
                [],
                false,
                SplitAllocations:
                [
                    new TransactionSplitDto(Guid.NewGuid(), "food", "Food & Dining", 650m, 0),
                    new TransactionSplitDto(Guid.NewGuid(), "transport", "Transport", 350m, 1),
                ]),
        ]);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2025, 6, 30, 12, 0, 0, TimeSpan.Zero)));

        await viewModel.OnNavigatedToAsync();

        Assert.Contains(viewModel.CategoryFilters, option => option.Category == "food");
        Assert.Contains(viewModel.CategoryFilters, option => option.Category == "transport");
        Assert.DoesNotContain(viewModel.CategoryFilters, option => option.Category == "split");
        var row = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);
        Assert.Contains("Food & Dining", row.SplitSummary, StringComparison.Ordinal);
        Assert.Contains("Transport", row.SplitSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CategoryEvidencePresetAppliesExactTypeCategoryAndDateRangeWhenEmpty()
    {
        var service = new RecordingTransactionService([]);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero)));
        var from = new DateOnly(2026, 8, 1);
        var to = new DateOnly(2026, 8, 31);

        viewModel.ConfigureForCategoryEvidence(
            TransactionType.Expense,
            "food",
            "Household meals",
            from,
            to);
        await viewModel.OnNavigatedToAsync();

        Assert.Equal(from, viewModel.FromDate);
        Assert.Equal(to, viewModel.ToDate);
        Assert.True(viewModel.HasActiveFilters);
        Assert.Equal(TransactionType.Expense, viewModel.SelectedTypeFilter?.TransactionType);
        Assert.Equal("food", viewModel.SelectedCategoryFilter?.Category);
        Assert.Equal("Household meals", viewModel.SelectedCategoryFilter?.Label);
        Assert.Equal(from, service.LastFrom);
        Assert.Equal(to, service.LastTo);
        Assert.Equal(TransactionType.Expense, service.LastType);
        Assert.Equal("food", service.LastCategory);
    }

    [Fact]
    public async Task BudgetSpendingEvidence_ReconcilesDisplayedRowsWithBudgetPolicyAndSplitAllocations()
    {
        var includedExpenseId = Guid.NewGuid();
        var includedReplacementId = Guid.NewGuid();
        var includedSplitId = Guid.NewGuid();
        var openingBalanceId = Guid.NewGuid();
        var reversalId = Guid.NewGuid();
        var correctedId = Guid.NewGuid();
        var voidedId = Guid.NewGuid();
        var otherCategoryId = Guid.NewGuid();
        var incomeId = Guid.NewGuid();
        var date = new DateOnly(2026, 8, 12);

        IReadOnlyList<TransactionDto> rows =
        [
            new(includedExpenseId, SourceAccountId, "Main", 250m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Lunch", date, [], false),
            new(includedReplacementId, SourceAccountId, "Main", 175m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Corrected lunch", date, [], false, IsReplacement: true),
            new(includedSplitId, SourceAccountId, "Main", 1000m, Currency.INR, TransactionType.Expense,
                "split", "Split", "Shared bill", date, [], false, SplitAllocations:
                [
                    new TransactionSplitDto(Guid.NewGuid(), "food", "Food", 325m, 0),
                    new TransactionSplitDto(Guid.NewGuid(), "transport", "Transport", 675m, 1),
                ]),
            new(openingBalanceId, SourceAccountId, "Main", 900m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Opening", date, [], false, IsOpeningBalance: true),
            new(reversalId, SourceAccountId, "Main", 250m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Reversal", date, [], false, IsReversal: true),
            new(correctedId, SourceAccountId, "Main", 300m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Old entry", date, [], false, IsCorrected: true),
            new(voidedId, SourceAccountId, "Main", 400m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Voided", date, [], false, IsVoided: true),
            new(otherCategoryId, SourceAccountId, "Main", 120m, Currency.INR, TransactionType.Expense,
                "transport", "Transport", "Cab", date, [], false),
            new(incomeId, SourceAccountId, "Main", 500m, Currency.INR, TransactionType.Income,
                "food", "Food", "Refund", date, [], false),
        ];

        var service = new RecordingTransactionService(rows);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero)));
        var from = new DateOnly(2026, 8, 1);
        var to = new DateOnly(2026, 8, 31);

        viewModel.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food", from, to);
        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.BudgetEvidenceDisclosureText));
        Assert.Equal("3 transactions", viewModel.FilterResultLabel);
        var displayed = Assert.Single(viewModel.TransactionGroups).Transactions;
        Assert.Equal([includedExpenseId, includedReplacementId, includedSplitId], displayed.Select(x => x.Id).ToArray());
        Assert.Equal(CurrencyFormatter.Format(250m, Currency.INR), displayed[0].FormattedAmount);
        Assert.Equal(CurrencyFormatter.Format(175m, Currency.INR), displayed[1].FormattedAmount);
        Assert.Equal(CurrencyFormatter.Format(325m, Currency.INR), displayed[2].FormattedAmount);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        Assert.Equal("3 transactions", viewModel.FilterResultLabel);
        Assert.Equal(CurrencyFormatter.Format(325m, Currency.INR),
            Assert.Single(viewModel.TransactionGroups).Transactions[2].FormattedAmount);
    }

    [Fact]
    public async Task BudgetSpendingEvidence_ClearsReconciliationWhenFiltersResetOrChangePeriod()
    {
        var activeId = Guid.NewGuid();
        var voidedId = Guid.NewGuid();
        var splitId = Guid.NewGuid();
        var date = new DateOnly(2026, 8, 12);
        IReadOnlyList<TransactionDto> rows =
        [
            new(activeId, SourceAccountId, "Main", 200m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Groceries", date, [], false),
            new(voidedId, SourceAccountId, "Main", 400m, Currency.INR, TransactionType.Expense,
                "food", "Food", "Voided bill", date, [], false, IsVoided: true),
            new(splitId, SourceAccountId, "Main", 800m, Currency.INR, TransactionType.Expense,
                "split", "Split", "Market", date, [], false, SplitAllocations:
                [
                    new TransactionSplitDto(Guid.NewGuid(), "food", "Food", 150m, 0),
                    new TransactionSplitDto(Guid.NewGuid(), "other", "Other", 650m, 1),
                ]),
        ];

        var service = new RecordingTransactionService(rows);
        var viewModel = new TransactionListViewModel(
            new StubNavigationService(),
            service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero)));
        var from = new DateOnly(2026, 8, 1);
        var to = new DateOnly(2026, 8, 31);

        viewModel.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food", from, to);
        await viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        Assert.Equal("2 transactions", viewModel.FilterResultLabel);

        // Narrowing search within the same category keeps budget reconciliation active.
        viewModel.SearchText = "Groceries";
        await viewModel.ApplyFiltersCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);

        // Diverging to another category/all categories clears budget reconciliation.
        viewModel.SearchText = string.Empty;
        viewModel.SelectedCategoryFilter = viewModel.CategoryFilters[0];
        await viewModel.ApplyFiltersCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsBudgetSpendingEvidenceActive);
        Assert.Equal(string.Empty, viewModel.BudgetEvidenceDisclosureText);
        Assert.Equal("3 transactions", viewModel.FilterResultLabel);
        Assert.Equal(CurrencyFormatter.Format(800m, Currency.INR),
            Assert.Single(viewModel.TransactionGroups).Transactions[2].FormattedAmount);

        // ClearFiltersCommand, period shifts, and OnNavigatedFromAsync all clear budget evidence mode.
        viewModel.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food", from, to);
        await viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        await viewModel.ClearFiltersCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsBudgetSpendingEvidenceActive);

        viewModel.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food", from, to);
        await viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        await viewModel.PreviousPeriodCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsBudgetSpendingEvidenceActive);

        viewModel.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food", from, to);
        await viewModel.OnNavigatedToAsync();
        Assert.True(viewModel.IsBudgetSpendingEvidenceActive);
        await viewModel.OnNavigatedFromAsync();
        Assert.False(viewModel.IsBudgetSpendingEvidenceActive);
        Assert.Equal(string.Empty, viewModel.BudgetEvidenceDisclosureText);
    }

    [Fact]
    public void FilterResources_ExistInEveryLanguageDictionary()
    {
        var repositoryRoot = FindRepositoryRoot();
        var stringsDirectory = Path.Combine(
            repositoryRoot.FullName,
            "src",
            "Kanakkupilla.UI",
            "Localization");
        var expectedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "Transaction.Query.Loading",
            "Transaction.Query.LoadFailed",
            "Transaction.Filter.NoMatches",
            "Transaction.Filter.Search",
            "Transaction.Filter.Account",
            "Transaction.Filter.Type",
            "Transaction.Filter.Category",
            "Transaction.Filter.Apply",
            "Transaction.Filter.Clear",
            "Transaction.Filter.AllAccounts",
            "Transaction.Filter.AllTypes",
            "Transaction.Filter.AllCategories",
            "Transaction.Filter.OneResult",
            "Transaction.Filter.ManyResults",
            "Transaction.CorrectionReason",
            "Transaction.CorrectionDisclosure",
            "Transaction.VoidReason",
            "Transaction.Correction.Reversal",
            "Transaction.Correction.Corrected",
            "Transaction.Correction.Voided",
            "Transaction.Correction.Replacement",
            "Transaction.Split",
            "Transaction.SplitDisclosure",
            "Transaction.SplitCategory",
            "Transaction.SplitAmount",
            "Transaction.AddSplit",
            "Transaction.ImportStatement",
            "StatementImport.Title",
            "StatementImport.Account",
            "StatementImport.PeriodStart",
            "StatementImport.PeriodEnd",
            "StatementImport.OpeningBalance",
            "StatementImport.ClosingBalance",
            "StatementImport.ChooseFile",
            "StatementImport.Preview",
            "StatementImport.Confirm",
            "StatementImport.ReconcileDisclosure",
            "Action.Remove",
            "Action.Void",
            "Action.ConfirmVoid",
            "Action.Pause",
            "Action.Resume",
        };

        // Primary language files use Strings.<language>.axaml; modules add another segment.
        var dictionaries = Directory.GetFiles(stringsDirectory, "Strings.*.axaml")
            .Where(path => Path.GetFileName(path).Split('.').Length == 3)
            .ToArray();
        Assert.Equal(12, dictionaries.Length);
        foreach (var path in dictionaries)
        {
            var keys = XDocument.Load(path)
                .Root!
                .Elements()
                .Select(element => element.Attribute(
                    XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(
                expectedKeys.IsSubsetOf(keys),
                $"{Path.GetFileName(path)} is missing one or more transaction-filter resources.");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task VoidBusyCallback_RefusesObsoleteEntryOrPreservesOriginalReason(int callback)
    {
        var (viewModel, service, row) = await CreateVoidCallbackViewAsync();
        var originalReason = "  original reason  ";
        row.IsVoidPending = true;
        row.VoidReason = originalReason;
        var failure = new InvalidOperationException("original void publisher failure");
        var armed = true;
        Task? command = null, departure = null, nextVisit = null, probe = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsLoading) || !viewModel.IsLoading) return;
            armed = false;
            if (callback == 0) throw failure;
            if (callback == 1)
            {
                departure = viewModel.OnNavigatedFromAsync();
                nextVisit = viewModel.OnNavigatedToAsync();
            }
            else row.VoidReason = "later input";
        };
        viewModel.PropertyChanged += handler;
        try
        {
            command = row.VoidCommand.ExecuteAsync(row);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (nextVisit is not null) await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.False(viewModel.IsLoading);
            if (callback == 2)
            {
                Assert.Equal((row.Id, originalReason), service.LastVoid);
                Assert.Equal(1, service.VoidCalls);
            }
            else
            {
                Assert.Equal(0, service.VoidCalls);
                if (callback == 0) Assert.Equal(failure.Message, viewModel.TransactionActionStatus);
                viewModel.PropertyChanged -= handler;
                var current = Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions);
                current.IsVoidPending = true;
                current.VoidReason = "current retry";
                probe = current.VoidCommand.ExecuteAsync(current);
                await probe.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Equal(1, service.VoidCalls);
                Assert.Equal((current.Id, "current retry"), service.LastVoid);
            }
        }
        catch (Exception error) { observation = error; }
        finally
        {
            viewModel.PropertyChanged -= handler;
            service.VoidCompletion?.TrySetResult();
        }
        await SettleVoidCallbackTestAsync(viewModel, observation, null,
            service.OriginalVoidTasks.Concat(new[] { command, departure, nextVisit, probe }).Concat(service.OriginalReadTasks));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoidHeldOriginalChild_CannotPublishOrReloadForDepartedVisit(bool fail)
    {
        var (viewModel, service, row) = await CreateVoidCallbackViewAsync();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.VoidCompletion = completion;
        row.IsVoidPending = true;
        row.VoidReason = "original held reason";
        var failure = new IOException("original held void child");
        Task? command = null, departure = null, nextVisit = null;
        Exception? observation = null;
        try
        {
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.Same(completion.Task, Assert.Single(service.OriginalVoidTasks));
            Assert.False(command.IsCompleted);
            departure = viewModel.OnNavigatedFromAsync();
            await departure;
            nextVisit = viewModel.OnNavigatedToAsync();
            Assert.False(nextVisit.IsCompleted);
            if (fail) completion.SetException(failure); else completion.SetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, service.VoidCalls);
            Assert.Equal((row.Id, "original held reason"), service.LastVoid);
            Assert.Empty(viewModel.TransactionActionStatus);
            Assert.False(viewModel.IsLoading);
            Assert.Equal(row.Id, Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions).Id);
            if (fail) Assert.Same(failure, await Record.ExceptionAsync(() => completion.Task));
        }
        catch (Exception error) { observation = error; }
        finally { completion.TrySetResult(); }
        await SettleVoidCallbackTestAsync(viewModel, observation, fail ? failure : null,
            service.OriginalVoidTasks.Concat(new[] { command, departure, nextVisit }).Concat(service.OriginalReadTasks));
    }

    private static async Task<(TransactionListViewModel View, RecordingTransactionService Service, TransactionItemViewModel Row)>
        CreateVoidCallbackViewAsync()
    {
        var service = new RecordingTransactionService(new[]
        {
            new TransactionDto(Guid.NewGuid(), SourceAccountId, "Main account", 500m,
                Currency.INR, TransactionType.Expense, "food", "Food", null,
                new DateOnly(2025, 6, 15), Array.Empty<string>(), false),
        });
        var viewModel = new TransactionListViewModel(new StubNavigationService(), service,
            new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2025, 6, 30, 12, 0, 0, TimeSpan.Zero)));
        await viewModel.OnNavigatedToAsync();
        return (viewModel, service, Assert.Single(Assert.Single(viewModel.TransactionGroups).Transactions));
    }

    private static async Task SettleVoidCallbackTestAsync(
        TransactionListViewModel viewModel, Exception? observation, Exception? expectedChildFailure,
        IEnumerable<Task?> tasks)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        Task? retirement = null;
        Exception? retirementFailure = null;
        try { retirement = viewModel.OnNavigatedFromAsync(); }
        catch (Exception error) { retirementFailure = error; }
        foreach (var task in tasks.Append(retirement).Where(task => task is not null).Distinct())
        {
            try { await task!; }
            catch (Exception error)
            {
                if (observation is null && ReferenceEquals(error, expectedChildFailure)) continue;
                if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
            }
        }
        if (retirementFailure is not null) failures.Add(retirementFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Void observation and ordered original cleanup.", failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueryEmpty_UsesTheExecutedFiltersRatherThanLaterUnappliedDrafts(bool filtered)
    {
        var service = new RecordingTransactionService([]);
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = CreateQueryView(service);
        var evidenceFrom = new DateOnly(2026, 10, 1);
        var evidenceTo = new DateOnly(2026, 10, 26);
        if (filtered)
        {
            service.ReadResults.Enqueue(Task.FromResult<IReadOnlyList<TransactionDto>>([]));
            model.ConfigureForCategoryEvidence(TransactionType.Expense, "food", "Food",
                evidenceFrom, evidenceTo);
        }
        else
        {
            await model.OnNavigatedToAsync();
            model.SearchText = " \t "; // Exact optional-text argument normalizes to no filter.
        }
        service.ReadResults.Enqueue(held.Task);
        Task? command = null;
        Exception? observation = null;
        try
        {
            command = filtered ? model.OnNavigatedToAsync() : model.RefreshCommand.ExecuteAsync(null);
            Assert.False(command.IsCompleted);
            Assert.Same(held.Task, service.OriginalReadTasks.Last());
            Assert.Equal(2, service.ReadCalls.Count);
            AssertQueryCues(model, loading: true);
            model.SearchText = filtered ? string.Empty : "unapplied later search";
            model.SelectedTypeFilter = model.TypeFilters[0];
            model.SelectedCategoryFilter = model.CategoryFilters[0];
            held.SetResult([]);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, empty: !filtered, noMatches: filtered);
            Assert.Equal(filtered ? TransactionType.Expense : (TransactionType?)null, service.ReadCalls.Last().Type);
            Assert.Null(service.ReadCalls[0].Search);
            Assert.Equal(filtered ? string.Empty : " \t ", service.ReadCalls.Last().Search);
            Assert.Equal(filtered ? "food" : null, service.ReadCalls.Last().Category);
            if (filtered)
            {
                Assert.Equal(evidenceFrom, service.ReadCalls[0].From);
                Assert.Equal(evidenceTo, service.ReadCalls[0].To);
                Assert.Null(service.ReadCalls[0].Type);
                Assert.Null(service.ReadCalls[0].Category);
                Assert.Equal(evidenceFrom, service.ReadCalls[1].From);
                Assert.Equal(evidenceTo, service.ReadCalls[1].To);
                Assert.Null(model.SelectedTypeFilter?.TransactionType);
                Assert.Null(model.SelectedCategoryFilter?.Category);
            }
        }
        catch (Exception error) { observation = error; }
        finally { held.TrySetResult([]); }
        await SettleVoidCallbackTestAsync(model, observation, null,
            service.OriginalReadTasks.Append(command));
    }

    [Fact]
    public async Task QueryFailure_HidesRetainedRowsUsesSafeCopyAndRefreshDoesNotRepeatFinancialWork()
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        await model.OnNavigatedToAsync();
        var oldRow = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
        model.TransactionActionStatus = "Existing financial outcome";
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ReadResults.Enqueue(held.Task);
        var failure = new IOException("Private account /Users/test/secret.db token=DO-NOT-DISPLAY");
        Task? command = null, recovery = null;
        Exception? observation = null;
        try
        {
            command = model.RefreshCommand.ExecuteAsync(null);
            AssertQueryCues(model, loading: true);
            Assert.Same(oldRow, Assert.Single(Assert.Single(model.TransactionGroups).Transactions));
            held.SetException(failure);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, error: true);
            Assert.Same(failure, CurrentQueryFailure(model));
            Assert.Same(failure, await Record.ExceptionAsync(() => held.Task));
            Assert.Equal("Existing financial outcome", model.TransactionActionStatus);
            Assert.DoesNotContain(failure.Message, model.TransactionActionStatus, StringComparison.Ordinal);
            recovery = model.RefreshCommand.ExecuteAsync(null);
            await recovery.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal("Existing financial outcome", model.TransactionActionStatus);
            Assert.Equal(0, service.VoidCalls);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally { held.TrySetResult([]); }
        await SettleVoidCallbackTestAsync(model, observation, failure,
            service.OriginalReadTasks.Concat(new[] { command, recovery }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupersededOriginalRead_IsJoinedWithoutPublishingOverTheNewQuery(bool failOld)
    {
        var service = new RecordingTransactionService([]);
        var first = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ReadResults.Enqueue(first.Task); service.ReadResults.Enqueue(second.Task);
        var model = CreateQueryView(service);
        var failure = new IOException("obsolete original read");
        Task? old = null, current = null;
        Exception? observation = null;
        try
        {
            old = model.OnNavigatedToAsync();
            model.SearchText = "current query";
            current = model.RefreshCommand.ExecuteAsync(null);
            Assert.Single(service.OriginalReadTasks);
            if (failOld) first.SetException(failure); else first.SetResult([]);
            await old.WaitAsync(TimeSpan.FromSeconds(2));
            await WaitForReadCountAsync(service, 2);
            Assert.False(current.IsCompleted);
            Assert.Same(second.Task, service.OriginalReadTasks.Last());
            AssertQueryCues(model, loading: true);
            second.SetResult([QueryRow(Guid.NewGuid())]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal("current query", service.ReadCalls.Last().Search);
        }
        catch (Exception error) { observation = error; }
        finally { first.TrySetResult([]); second.TrySetResult([]); }
        await SettleVoidCallbackTestAsync(model, observation, failOld ? failure : null,
            service.OriginalReadTasks.Concat(new[] { old, current }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Departure_CancelsTheWaitingReadAndKeepsTheNextVisitOriginal(bool failOld)
    {
        var service = new RecordingTransactionService([]);
        var first = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ReadResults.Enqueue(first.Task); service.ReadResults.Enqueue(next.Task);
        var model = CreateQueryView(service);
        var failure = new IOException("departed original read");
        Task? old = null, waiting = null, departure = null, current = null;
        Exception? observation = null;
        try
        {
            old = model.OnNavigatedToAsync();
            waiting = model.RefreshCommand.ExecuteAsync(null);
            departure = model.OnNavigatedFromAsync();
            await departure;
            AssertQueryCues(model);
            Assert.Null(CurrentQueryFailure(model));
            Assert.True(service.ReadCalls[0].Token.IsCancellationRequested);
            current = model.OnNavigatedToAsync();
            if (failOld) first.SetException(failure); else first.SetResult([QueryRow(Guid.NewGuid())]);
            await old.WaitAsync(TimeSpan.FromSeconds(2));
            await waiting.WaitAsync(TimeSpan.FromSeconds(2));
            await WaitForReadCountAsync(service, 2);
            Assert.Same(next.Task, service.OriginalReadTasks.Last());
            AssertQueryCues(model, loading: true);
            next.SetResult([]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, empty: true);
            Assert.Empty(model.TransactionGroups);
            Assert.Null(CurrentQueryFailure(model));
        }
        catch (Exception error) { observation = error; }
        finally { first.TrySetResult([]); next.TrySetResult([]); }
        await SettleVoidCallbackTestAsync(model, observation, failOld ? failure : null,
            service.OriginalReadTasks.Concat(new[] { old, waiting, departure, current }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueryLoadingNotification_FailureOrNewVisitCannotEnterTheObsoleteRead(bool reenter)
    {
        var service = new RecordingTransactionService([]);
        var model = CreateQueryView(service);
        var failure = new InvalidOperationException("query cue observer");
        Task? command = null, departure = null, nextVisit = null, probe = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(model.IsQueryLoading) || !model.IsQueryLoading) return;
            armed = false;
            if (!reenter) throw failure;
            departure = model.OnNavigatedFromAsync();
            nextVisit = model.OnNavigatedToAsync();
        };
        model.PropertyChanged += handler;
        try
        {
            command = model.OnNavigatedToAsync();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (nextVisit is not null) await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            if (reenter) { Assert.Single(service.OriginalReadTasks); AssertQueryCues(model, empty: true); }
            else { Assert.Empty(service.OriginalReadTasks); AssertQueryCues(model, error: true); Assert.Same(failure, CurrentQueryFailure(model)); }
            model.PropertyChanged -= handler;
            probe = model.RefreshCommand.ExecuteAsync(null);
            await probe.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, empty: true);
            Assert.Null(CurrentQueryFailure(model));
        }
        catch (Exception error) { observation = error; }
        finally { model.PropertyChanged -= handler; }
        await SettleVoidCallbackTestAsync(model, observation, null,
            service.OriginalReadTasks.Concat(new[] { command, departure, nextVisit, probe }));
    }

    [Theory]
    [InlineData("IsEmpty")]
    [InlineData("FilterResultLabel")]
    [InlineData("Rows")]
    [InlineData("Accounts")]
    [InlineData("Categories")]
    [InlineData("SelectedAccountFilter")]
    public async Task ResultPublicationReentry_StopsOldRowsAndCuesAfterTheActualCallback(string publication)
    {
        var freshId = Guid.NewGuid();
        var service = new RecordingTransactionService([QueryRow(freshId)]);
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = CreateQueryView(service);
        if (publication == nameof(model.SelectedAccountFilter))
        {
            // Real loaded non-null account choice: resetting to AllAccounts must be unequal.
            await model.OnNavigatedToAsync();
            model.SelectedAccountFilter = model.AccountFilters.Single(x => x.AccountId == SourceAccountId);
        }
        service.ReadResults.Enqueue(held.Task);
        Task? command = null, departure = null, nextVisit = null;
        Exception? observation = null;
        var armed = true;
        void Reenter()
        {
            if (!armed) return;
            armed = false;
            departure = model.OnNavigatedFromAsync();
            nextVisit = model.OnNavigatedToAsync();
        }
        System.ComponentModel.PropertyChangedEventHandler property = (_, args) =>
        { if (args.PropertyName == publication) Reenter(); };
        System.Collections.Specialized.NotifyCollectionChangedEventHandler rows = (_, _) =>
        { if (publication == "Rows") Reenter(); };
        System.Collections.Specialized.NotifyCollectionChangedEventHandler accounts = (_, _) =>
        { if (publication == "Accounts") Reenter(); };
        System.Collections.Specialized.NotifyCollectionChangedEventHandler categories = (_, _) =>
        { if (publication == "Categories") Reenter(); };
        model.PropertyChanged += property; model.TransactionGroups.CollectionChanged += rows;
        model.AccountFilters.CollectionChanged += accounts; model.CategoryFilters.CollectionChanged += categories;
        try
        {
            command = model.OnNavigatedToAsync();
            held.SetResult([QueryRow(Guid.NewGuid())]);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(nextVisit);
            await nextVisit!.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.Equal(publication == nameof(model.SelectedAccountFilter) ? 3 : 2, service.OriginalReadTasks.Count);
            Assert.Equal(freshId, Assert.Single(Assert.Single(model.TransactionGroups).Transactions).Id);
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
        }
        catch (Exception error) { observation = error; }
        finally
        {
            model.PropertyChanged -= property; model.TransactionGroups.CollectionChanged -= rows;
            model.AccountFilters.CollectionChanged -= accounts; model.CategoryFilters.CollectionChanged -= categories;
            held.TrySetResult([]);
        }
        await SettleVoidCallbackTestAsync(model, observation, null,
            service.OriginalReadTasks.Concat(new[] { command, departure, nextVisit }));
    }

    [Fact]
    public async Task FinalBusyNotificationFailure_RetainsTheFailureAndReleasesTheOriginalReadGate()
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        var failure = new InvalidOperationException("finished read observer");
        var armed = true;
        Task? command = null, probe = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(model.IsLoading) || model.IsLoading) return;
            armed = false; throw failure;
        };
        model.PropertyChanged += handler;
        try
        {
            command = model.OnNavigatedToAsync();
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            AssertQueryCues(model, error: true);
            Assert.Same(failure, CurrentQueryFailure(model));
            model.PropertyChanged -= handler;
            probe = model.RefreshCommand.ExecuteAsync(null);
            await probe.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, content: true);
        }
        catch (Exception error) { observation = error; }
        finally { model.PropertyChanged -= handler; }
        await SettleVoidCallbackTestAsync(model, observation, failure,
            service.OriginalReadTasks.Concat(new[] { command, probe }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalVoidBusyAndFailure_AreNotQueryLoadingOrQueryError(bool fail)
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        await model.OnNavigatedToAsync();
        var row = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
        row.IsVoidPending = true; row.VoidReason = "original reason";
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.VoidCompletion = held;
        var failure = new IOException("original financial failure");
        Task? command = null;
        Exception? observation = null;
        try
        {
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.True(model.IsLoading);
            AssertQueryCues(model, content: true);
            if (fail) held.SetException(failure); else held.SetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal(fail ? failure.Message : "Food voided with immutable reversal evidence.", model.TransactionActionStatus);
            Assert.Equal(fail ? 1 : 2, service.OriginalReadTasks.Count);
        }
        catch (Exception error) { observation = error; }
        finally { held.TrySetResult(); }
        await SettleVoidCallbackTestAsync(model, observation, fail ? failure : null,
            service.OriginalReadTasks.Concat(service.OriginalVoidTasks).Append(command));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalQueryFinally_ReentryKeepsNewerHeldOriginalQuery(bool changing)
    {
        var oldId = Guid.NewGuid();
        var currentId = Guid.NewGuid();
        var service = new RecordingTransactionService([]);
        var original = Task.FromResult<IReadOnlyList<TransactionDto>>([QueryRow(oldId)]);
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.ReadResults.Enqueue(original); service.ReadResults.Enqueue(held.Task);
        var model = CreateQueryView(service);
        Task? command = null, current = null, retirement = null;
        Exception? observation = null;
        var armed = true;
        void Reenter(bool inChanging)
        {
            if (!armed || inChanging != changing || model.IsLoading != inChanging) return;
            armed = false;
            current = model.RefreshCommand.ExecuteAsync(null);
        }
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Reenter(true); };
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Reenter(false); };
        model.PropertyChanging += before; model.PropertyChanged += after;
        try
        {
            command = model.OnNavigatedToAsync();
            Assert.True(command.IsCompletedSuccessfully); // Never await an obsolete outer while its replacement is held.
            Assert.NotNull(current);
            Assert.False(current!.IsCompleted);
            Assert.Collection(service.OriginalReadTasks,
                task => Assert.Same(original, task), task => Assert.Same(held.Task, task));
            Assert.True(model.IsLoading);
            AssertQueryCues(model, loading: true);
            Assert.Null(CurrentQueryFailure(model));
            await command;
            held.SetResult([QueryRow(currentId)]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: true);
            Assert.Equal(currentId, Assert.Single(Assert.Single(model.TransactionGroups).Transactions).Id);
            Assert.Equal(2, service.ReadCalls.Count);
            Assert.Equal(0, service.VoidCalls);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; model.PropertyChanged -= after;
            held.TrySetResult([]);
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Query observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(new[] { command, current, retirement }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalQueryFinally_AlreadyClearedOrDepartedDoesNotRepeatChanged(bool depart)
    {
        var service = new RecordingTransactionService([]);
        var original = Task.FromResult<IReadOnlyList<TransactionDto>>([QueryRow(Guid.NewGuid())]);
        service.ReadResults.Enqueue(original);
        var model = CreateQueryView(service);
        var notifications = new List<string>();
        Task? command = null, departure = null, retirement = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        {
            if (args.PropertyName != nameof(model.IsLoading) || !model.IsLoading) return;
            notifications.Add("Changing:True");
            if (!armed) return;
            armed = false;
            if (depart) departure = model.OnNavigatedFromAsync();
            else model.IsLoading = false;
        };
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading) && !model.IsLoading) notifications.Add("Changed:False"); };
        model.PropertyChanging += before; model.PropertyChanged += after;
        try
        {
            command = model.OnNavigatedToAsync();
            Assert.True(command.IsCompletedSuccessfully);
            await command;
            if (departure is not null) await departure;
            Assert.False(armed);
            Assert.False(model.IsLoading);
            Assert.Collection(notifications,
                item => Assert.Equal("Changing:True", item),
                item => Assert.Equal("Changing:True", item),
                item => Assert.Equal("Changed:False", item));
            Assert.Same(original, Assert.Single(service.OriginalReadTasks));
            AssertQueryCues(model, content: !depart);
            if (depart)
            {
                Assert.Empty(model.TransactionGroups);
                Assert.True(service.ReadCalls[0].Token.IsCancellationRequested);
            }
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal(1, service.ReadCalls.Count);
            Assert.Equal(0, service.VoidCalls);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; model.PropertyChanged -= after;
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Query observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(new[] { command, departure, retirement }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalQueryFinally_ChangingFailurePreservesExistingQueryFailurePolicy(bool readFails)
    {
        var readFailure = new IOException("original query failure before final notification");
        var notificationFailure = new InvalidOperationException("original final Changing observer");
        var original = readFails
            ? Task.FromException<IReadOnlyList<TransactionDto>>(readFailure)
            : Task.FromResult<IReadOnlyList<TransactionDto>>([QueryRow(Guid.NewGuid())]);
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        service.ReadResults.Enqueue(original);
        var model = CreateQueryView(service);
        var verifiedFailures = new HashSet<Task>();
        Task? command = null, probe = null, retirement = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(model.IsLoading) || !model.IsLoading) return;
            armed = false; throw notificationFailure;
        };
        model.PropertyChanging += before;
        try
        {
            command = model.OnNavigatedToAsync();
            Assert.True(command.IsFaulted);
            Assert.Same(notificationFailure, await Record.ExceptionAsync(() => command));
            verifiedFailures.Add(command);
            if (readFails)
            {
                Assert.Same(readFailure, await Record.ExceptionAsync(() => original));
                verifiedFailures.Add(original);
            }
            Assert.False(armed);
            Assert.True(model.IsLoading); // Existing direct Changing failure does not promise a backing clear.
            AssertQueryCues(model, error: true);
            Assert.Same(readFails ? readFailure : notificationFailure, CurrentQueryFailure(model));
            Assert.Same(original, Assert.Single(service.OriginalReadTasks));
            model.PropertyChanging -= before;
            probe = model.RefreshCommand.ExecuteAsync(null);
            await probe.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal(2, service.ReadCalls.Count);
            Assert.Equal(0, service.VoidCalls);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before;
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Query observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(new[] { command, probe, retirement }), verifiedFailures);
    }

    [Fact]
    public async Task NormalQueryFinally_NewerHeldVisitThenChangingFailureKeepsNewerState()
    {
        var currentId = Guid.NewGuid();
        var original = Task.FromResult<IReadOnlyList<TransactionDto>>([QueryRow(Guid.NewGuid())]);
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new RecordingTransactionService([]);
        service.ReadResults.Enqueue(original); service.ReadResults.Enqueue(held.Task);
        var model = CreateQueryView(service);
        var failure = new InvalidOperationException("obsolete final Changing observer");
        var verifiedFailures = new HashSet<Task>();
        Task? command = null, current = null, retirement = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(model.IsLoading) || !model.IsLoading) return;
            armed = false;
            current = model.OnNavigatedToAsync();
            throw failure;
        };
        model.PropertyChanging += before;
        try
        {
            command = model.OnNavigatedToAsync();
            Assert.True(command.IsFaulted); // The newer actual supplier must not block observation of the older fault.
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            verifiedFailures.Add(command);
            Assert.NotNull(current);
            Assert.False(current!.IsCompleted);
            Assert.Collection(service.OriginalReadTasks,
                task => Assert.Same(original, task), task => Assert.Same(held.Task, task));
            Assert.True(service.ReadCalls[0].Token.IsCancellationRequested);
            Assert.True(model.IsLoading);
            AssertQueryCues(model, loading: true);
            Assert.Null(CurrentQueryFailure(model));
            held.SetResult([QueryRow(currentId)]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal(currentId, Assert.Single(Assert.Single(model.TransactionGroups).Transactions).Id);
            Assert.Equal(2, service.ReadCalls.Count);
            Assert.Equal(0, service.VoidCalls);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; held.TrySetResult([]);
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Query observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(new[] { command, current, retirement }), verifiedFailures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoidFinally_NewerQueuedOriginalQueryOwnsBusy(bool failVoid)
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        var heldVoid = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heldRead = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("original queued void failure");
        var currentId = Guid.NewGuid();
        var verifiedFailures = new HashSet<Task>();
        Task? initial = null, command = null, current = null, retirement = null;
        Exception? observation = null;
        var observingQueuedOwner = false;
        var falseBusyPublications = 0;
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (observingQueuedOwner && args.PropertyName == nameof(model.IsLoading) && !model.IsLoading)
                falseBusyPublications++;
        };
        model.PropertyChanged += changed;
        try
        {
            initial = model.OnNavigatedToAsync();
            await initial;
            var row = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
            row.IsVoidPending = true; row.VoidReason = "original queued reason";
            service.VoidCompletion = heldVoid;
            service.ReadResults.Enqueue(heldRead.Task);
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.Same(heldVoid.Task, Assert.Single(service.OriginalVoidTasks));
            Assert.False(command.IsCompleted);
            current = model.RefreshCommand.ExecuteAsync(null);
            Assert.False(current.IsCompleted);
            Assert.Single(service.OriginalReadTasks); // The newer actual query still waits for Void's gate.
            Assert.True(model.IsLoading);
            AssertQueryCues(model, loading: true);
            observingQueuedOwner = true;
            if (failVoid) heldVoid.SetException(failure); else heldVoid.SetResult();
            await WaitForReadCountAsync(service, 2);
            // Bound the original outer's settlement without awaiting a possibly incorrect reload of the held read.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (!command.IsCompleted) await Task.Delay(1, timeout.Token);
            Assert.True(command.IsCompletedSuccessfully);
            await command;
            if (failVoid)
            {
                Assert.Same(failure, await Record.ExceptionAsync(() => heldVoid.Task));
                verifiedFailures.Add(heldVoid.Task);
            }
            Assert.Same(heldRead.Task, service.OriginalReadTasks[1]);
            Assert.False(current.IsCompleted);
            Assert.True(model.IsLoading);
            Assert.Equal(0, falseBusyPublications); // No obsolete false even if the waiter later reasserts true.
            AssertQueryCues(model, loading: true);
            Assert.Equal(failVoid ? failure.Message : "Food voided with immutable reversal evidence.", model.TransactionActionStatus);
            Assert.Equal(1, service.VoidCalls);
            Assert.Equal((row.Id, "original queued reason"), service.LastVoid);
            observingQueuedOwner = false;
            heldRead.SetResult([QueryRow(currentId)]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: true);
            Assert.Equal(currentId, Assert.Single(Assert.Single(model.TransactionGroups).Transactions).Id);
            Assert.Equal(2, service.ReadCalls.Count);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            observingQueuedOwner = false; model.PropertyChanged -= changed;
            heldVoid.TrySetResult(); heldRead.TrySetResult([]);
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Void observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(service.OriginalVoidTasks).Concat(new[] { initial, command, current, retirement }), verifiedFailures);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task VoidFinally_ReentryRetainsNewerOriginalQuery(int reentry)
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        var held = new TaskCompletionSource<IReadOnlyList<TransactionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completedVoid = new TaskCompletionSource();
        var currentId = Guid.NewGuid();
        Task? initial = null, command = null, current = null, departure = null, retirement = null;
        Exception? observation = null;
        var armed = false;
        void Reenter(bool changing)
        {
            if (!armed || changing != (reentry != 1) || model.IsLoading != changing) return;
            armed = false;
            if (reentry == 2)
            {
                departure = model.OnNavigatedFromAsync();
                current = model.OnNavigatedToAsync();
            }
            else current = model.RefreshCommand.ExecuteAsync(null);
        }
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Reenter(true); };
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Reenter(false); };
        model.PropertyChanging += before; model.PropertyChanged += after;
        try
        {
            initial = model.OnNavigatedToAsync();
            await initial;
            var firstRead = Assert.Single(service.OriginalReadTasks);
            var row = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
            row.IsVoidPending = true; row.VoidReason = "original reentrant reason";
            completedVoid.SetResult(); service.VoidCompletion = completedVoid;
            service.ReadResults.Enqueue(held.Task);
            armed = true;
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.True(command.IsCompletedSuccessfully); // No older outer may await the newer held supplier.
            Assert.False(armed);
            Assert.NotNull(current);
            Assert.False(current!.IsCompleted);
            Assert.Collection(service.OriginalReadTasks,
                task => Assert.Same(firstRead, task), task => Assert.Same(held.Task, task));
            Assert.Same(completedVoid.Task, Assert.Single(service.OriginalVoidTasks));
            Assert.True(completedVoid.Task.IsCompletedSuccessfully);
            Assert.True(model.IsLoading);
            AssertQueryCues(model, loading: true);
            Assert.Equal(1, service.VoidCalls);
            Assert.Equal((row.Id, "original reentrant reason"), service.LastVoid);
            Assert.Equal(reentry == 2 ? string.Empty : "Food voided with immutable reversal evidence.", model.TransactionActionStatus);
            await command;
            if (departure is not null)
            {
                Assert.True(departure.IsCompletedSuccessfully);
                await departure;
                Assert.True(service.ReadCalls[0].Token.IsCancellationRequested);
            }
            held.SetResult([QueryRow(currentId)]);
            await current.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: true);
            Assert.Equal(currentId, Assert.Single(Assert.Single(model.TransactionGroups).Transactions).Id);
            Assert.Equal(2, service.ReadCalls.Count);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; model.PropertyChanged -= after;
            held.TrySetResult([]); completedVoid.TrySetResult();
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Void observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(service.OriginalVoidTasks).Concat(new[] { initial, command, current, departure, retirement }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoidFinally_AlreadyClearedOrDepartedDoesNotRepeatChanged(bool depart)
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        var failedVoid = new TaskCompletionSource();
        var failure = new IOException("original failed void before callback clear");
        var notifications = new List<string>();
        var verifiedFailures = new HashSet<Task>();
        Task? initial = null, command = null, departure = null, retirement = null;
        Exception? observation = null;
        var armed = false;
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        {
            if (args.PropertyName != nameof(model.IsLoading) || !model.IsLoading) return;
            notifications.Add("Changing:True");
            if (!armed) return;
            armed = false;
            if (depart) departure = model.OnNavigatedFromAsync();
            else model.IsLoading = false;
        };
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading) && !model.IsLoading) notifications.Add("Changed:False"); };
        model.PropertyChanging += before; model.PropertyChanged += after;
        try
        {
            initial = model.OnNavigatedToAsync();
            await initial;
            notifications.Clear();
            var row = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
            row.IsVoidPending = true; row.VoidReason = "original clear callback reason";
            failedVoid.SetException(failure);
            service.VoidCompletion = failedVoid;
            armed = true;
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.True(command.IsCompletedSuccessfully);
            Assert.False(armed);
            await command;
            Assert.Same(failedVoid.Task, Assert.Single(service.OriginalVoidTasks));
            Assert.Same(failure, await Record.ExceptionAsync(() => failedVoid.Task));
            verifiedFailures.Add(failedVoid.Task);
            if (departure is not null)
            {
                Assert.True(departure.IsCompletedSuccessfully);
                await departure;
            }
            Assert.Collection(notifications,
                text => Assert.Equal("Changing:True", text),
                text => Assert.Equal("Changing:True", text),
                text => Assert.Equal("Changed:False", text));
            Assert.False(model.IsLoading);
            AssertQueryCues(model, content: !depart);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal(depart ? string.Empty : failure.Message, model.TransactionActionStatus);
            Assert.Single(service.OriginalReadTasks); // Failed financial work never takes the committed reload tail.
            Assert.Equal(1, service.VoidCalls);
            Assert.Equal((row.Id, "original clear callback reason"), service.LastVoid);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; model.PropertyChanged -= after;
            failedVoid.TrySetResult();
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Void observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(service.OriginalVoidTasks).Concat(new[] { initial, command, departure, retirement }), verifiedFailures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoidFinally_NotificationFailureKeepsOriginalFailFastIdentity(bool changing)
    {
        var service = new RecordingTransactionService([QueryRow(Guid.NewGuid())]);
        var model = CreateQueryView(service);
        var failure = new InvalidOperationException("original void-finally notification failure");
        var completedVoid = new TaskCompletionSource();
        var verifiedFailures = new HashSet<Task>();
        Task? initial = null, command = null, retirement = null;
        Exception? observation = null;
        var armed = false;
        void Fail(bool before)
        {
            if (!armed || before != changing || model.IsLoading != before) return;
            armed = false; throw failure;
        }
        System.ComponentModel.PropertyChangingEventHandler before = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Fail(true); };
        System.ComponentModel.PropertyChangedEventHandler after = (_, args) =>
        { if (args.PropertyName == nameof(model.IsLoading)) Fail(false); };
        model.PropertyChanging += before; model.PropertyChanged += after;
        try
        {
            initial = model.OnNavigatedToAsync();
            await initial;
            var row = Assert.Single(Assert.Single(model.TransactionGroups).Transactions);
            row.IsVoidPending = true; row.VoidReason = "original notification reason";
            completedVoid.SetResult(); service.VoidCompletion = completedVoid;
            armed = true;
            command = row.VoidCommand.ExecuteAsync(row);
            Assert.True(command.IsFaulted);
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            verifiedFailures.Add(command);
            Assert.False(armed);
            Assert.Equal(changing, model.IsLoading); // Throwing Changing does not promise a backing clear.
            AssertQueryCues(model, content: true);
            Assert.Null(CurrentQueryFailure(model));
            Assert.Equal("Food voided with immutable reversal evidence.", model.TransactionActionStatus);
            Assert.Same(completedVoid.Task, Assert.Single(service.OriginalVoidTasks));
            Assert.True(completedVoid.Task.IsCompletedSuccessfully);
            Assert.Single(service.OriginalReadTasks); // The failed finally does not reach the post-commit reload tail.
            Assert.Equal(1, service.VoidCalls);
            Assert.Equal((row.Id, "original notification reason"), service.LastVoid);
            Assert.Equal(0, service.UnexpectedFinancialCalls);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            armed = false; model.PropertyChanging -= before; model.PropertyChanged -= after;
            completedVoid.TrySetResult();
            try { retirement = model.OnNavigatedFromAsync(); }
            catch (Exception error)
            { observation = observation is null ? error : new AggregateException("Void observation then retirement.", observation, error); }
        }
        await OriginalUiTaskSettlement.JoinAsync(observation,
            service.OriginalReadTasks.Concat(service.OriginalVoidTasks).Concat(new[] { initial, command, retirement }), verifiedFailures);
    }

    private static TransactionListViewModel CreateQueryView(RecordingTransactionService service)
        => new(new StubNavigationService(), service, new FallbackLocalizationService(),
            new FixedTimeProvider(new DateTimeOffset(2026, 10, 26, 12, 0, 0, TimeSpan.Zero)));

    private static TransactionDto QueryRow(Guid id)
        => new(id, SourceAccountId, "Account", 120m, Currency.INR, TransactionType.Expense,
            "food", "Food", null, new DateOnly(2026, 10, 20), [], false);

    private static Exception? CurrentQueryFailure(TransactionListViewModel model)
        => (Exception?)typeof(TransactionListViewModel).GetField("_queryFailure",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(model);

    private static void AssertQueryCues(TransactionListViewModel model, bool loading = false,
        bool content = false, bool empty = false, bool noMatches = false, bool error = false)
        => Assert.Equal(new[] { loading, content, empty, noMatches, error },
            new[] { model.IsQueryLoading, model.HasCurrentQueryResults, model.IsQueryEmpty,
                model.IsQueryNoMatches, model.HasQueryLoadError });

    private static async Task WaitForReadCountAsync(RecordingTransactionService service, int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (service.OriginalReadTasks.Count < count) await Task.Delay(1, timeout.Token);
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Kanakkupilla.slnx")))
            directory = directory.Parent;
        return directory ?? throw new InvalidOperationException("Repository root was not found.");
    }

    private sealed class RecordingTransactionService(IReadOnlyList<TransactionDto> transactions)
        : ITransactionService
    {
        public Guid? LastAccountId { get; private set; }
        public DateOnly LastFrom { get; private set; }
        public DateOnly LastTo { get; private set; }
        public TransactionType? LastType { get; private set; }
        public string? LastCategory { get; private set; }
        public string? LastSearchText { get; private set; }
        public int VoidCalls { get; private set; }
        public int UnexpectedFinancialCalls { get; private set; }
        public Queue<Task<IReadOnlyList<TransactionDto>>> ReadResults { get; } = new();
        public List<(DateOnly From, DateOnly To, Guid? AccountId, TransactionType? Type,
            string? Category, string? Search, CancellationToken Token)> ReadCalls
        { get; } = [];
        public TaskCompletionSource? VoidCompletion { get; set; }
        public List<Task> OriginalVoidTasks { get; } = [];
        public List<Task> OriginalReadTasks { get; } = [];
        public (Guid Id, string Reason)? LastVoid { get; private set; }

        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(transactions.FirstOrDefault(transaction => transaction.Id == id));

        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
        {
            LastFrom = from;
            LastTo = to;
            LastAccountId = accountId;
            LastType = type;
            LastCategory = category;
            LastSearchText = searchText;
            var original = ReadResults.Count > 0 ? ReadResults.Dequeue() : Task.FromResult(transactions);
            ReadCalls.Add((from, to, accountId, type, category, searchText, ct));
            OriginalReadTasks.Add(original);
            return original;
        }

        public Task<Guid> AddAsync(
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
        {
            UnexpectedFinancialCalls++;
            throw new NotSupportedException();
        }

        public Task CorrectAsync(
            Guid id,
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string correctionReason,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
        {
            UnexpectedFinancialCalls++;
            throw new NotSupportedException();
        }

        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
        {
            LastVoid = (id, reason);
            VoidCalls++;
            var original = VoidCompletion?.Task ?? Task.CompletedTask;
            OriginalVoidTasks.Add(original);
            return original;
        }

        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
