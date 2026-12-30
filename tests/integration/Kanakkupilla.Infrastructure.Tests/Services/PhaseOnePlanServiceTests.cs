using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class PhaseOnePlanServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly PhaseOnePlanService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _loanId = Guid.NewGuid();
    private readonly Guid _subscriptionId = Guid.NewGuid();
    private readonly Guid _recurringExpenseId = Guid.NewGuid();
    private readonly Guid _goalId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _secondaryAccountId = Guid.NewGuid();
    private readonly Guid _incomeId = Guid.NewGuid();
    private readonly Guid _investmentId = Guid.NewGuid();
    private readonly Guid _savingId = Guid.NewGuid();
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(
        new DateTimeOffset(2026, 7, 19, 10, 0, 0, TimeSpan.Zero));

    public PhaseOnePlanServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User { Id = _userId, DisplayName = "Plan", HasCompletedSetup = true });
        _context.Accounts.AddRange(
            new Account
            {
                Id = _accountId,
                UserId = _userId,
                Name = "Planning account",
                AccountType = AccountType.Savings,
                SortOrder = 0,
            },
            new Account
            {
                Id = _secondaryAccountId,
                UserId = _userId,
                Name = "Saving source",
                AccountType = AccountType.Savings,
                SortOrder = 1,
            });
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = _incomeId,
            UserId = _userId,
            Name = "Old income",
            Amount = 80000m,
            CreditAccountId = _accountId,
        });
        _context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = _investmentId,
            UserId = _userId,
            Name = "Old investment",
            AssetClass = "fund",
            Amount = 5000m,
            DebitAccountId = _accountId,
        });
        _context.RecurringSavings.Add(new RecurringSaving
        {
            Id = _savingId,
            UserId = _userId,
            Name = "Old saving",
            Amount = 3000m,
            BankAccountId = _accountId,
        });
        _context.LoanEmis.Add(new LoanEmi
        {
            Id = _loanId,
            UserId = _userId,
            Name = "Old loan",
            OutstandingAmount = 1000m,
            EmiAmount = 100m,
            RemainingMonths = 10,
            DueDayOfMonth = 5,
            StartDate = new DateOnly(2026, 7, 5),
        });
        _context.Subscriptions.Add(new Subscription
        {
            Id = _subscriptionId,
            UserId = _userId,
            Name = "Old subscription",
            Category = "media",
            Amount = 499m,
            BillingFrequency = Frequency.Monthly,
            NextBillingDate = new DateOnly(2026, 6, 1),
        });
        _context.RecurringExpenses.Add(new RecurringExpense
        {
            Id = _recurringExpenseId,
            UserId = _userId,
            Name = "Old expense",
            Category = "home",
            Amount = 5000m,
            Frequency = Frequency.Monthly,
            DueDayOfMonth = 3,
        });
        _context.Goals.Add(new Goal
        {
            Id = _goalId,
            UserId = _userId,
            Name = "Old goal",
            TargetAmount = 10000m,
            SavedAmount = 1000m,
            ManualSavedAmount = 1000m,
            Currency = Currency.INR,
            StartDate = new DateOnly(2026, 7, 1),
        });
        _context.GoalRevisions.Add(new GoalRevision
        {
            Id = Guid.NewGuid(),
            GoalId = _goalId,
            UserId = _userId,
            Sequence = 1,
            RevisionKind = GoalRevisionKind.Created,
            Name = "Old goal",
            TargetAmount = 10000m,
            ManualSavedAmount = 1000m,
            Currency = Currency.INR,
            StartDate = new DateOnly(2026, 7, 1),
            EffectiveFromDate = new DateOnly(2026, 7, 1),
            RecordedAtUtc = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        _context.FinancialAlerts.AddRange(
            new FinancialAlert
            {
                Id = Guid.NewGuid(),
                UserId = _userId,
                AlertType = AlertType.EmiDue,
                Severity = AlertSeverity.Warning,
                Title = "Old loan EMI due",
                Message = "Old EMI details",
                DueDate = new DateOnly(2026, 6, 5),
                RelatedEntityId = _loanId,
            },
            new FinancialAlert
            {
                Id = Guid.NewGuid(),
                UserId = _userId,
                AlertType = AlertType.SubscriptionDue,
                Severity = AlertSeverity.Warning,
                Title = "Old subscription renews soon",
                Message = "Old subscription details",
                DueDate = new DateOnly(2026, 6, 1),
                RelatedEntityId = _subscriptionId,
            });
        _context.SaveChanges();

        var phaseRepo = new PhaseOneRepository(_context, _timeProvider);
        var userRepo = new UserRepository(_context, _timeProvider);
        var currentUser = new CurrentUserProvider(userRepo);
        var goalRepo = new GoalRepository(_context, _timeProvider);
        var goalService = new GoalService(
            goalRepo,
            new GoalRevisionRepository(_context),
            new RecurringContributionRepository(_context),
            phaseRepo,
            currentUser,
            new InlineUnitOfWork(),
            _timeProvider);

        _service = new PhaseOnePlanService(
            new StubDashboardService(),
            currentUser,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalService,
            goalRepo,
            new AccountRepository(_context, _timeProvider),
            _timeProvider,
            new SubscriptionHistoryRepository(_context),
            new InlineUnitOfWork(),
            null,
            new RecurringContributionRepository(_context),
            new RecurringOccurrenceSkipRepository(_context),
            new SubscriptionRenewalRepository(_context),
            new LoanEmiServicingEventRepository(_context));
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetPlanSummaryAsync_DisclosesForeignValuesExcludedWithoutManualRate()
    {
        _context.RecurringExpenses.Add(new RecurringExpense
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Foreign expense",
            Category = "travel",
            Amount = 10m,
            Currency = Currency.EUR,
            Frequency = Frequency.Monthly,
        });
        _context.SaveChanges();

        var result = await _service.GetPlanSummaryAsync();
        var foreignExpense = Assert.Single(
            await _service.GetRecurringExpensesAsync(),
            expense => expense.Currency == Currency.EUR);

        Assert.False(result.IsCurrencyComplete);
        Assert.Contains(Currency.EUR, result.MissingExchangeRates ?? []);
        Assert.Equal(5000m, result.MonthlyRecurringExpenseTotal);
        Assert.False(foreignExpense.HasExchangeRate);
        Assert.Empty(result.Projection);
    }

    [Fact]
    public async Task GetPlanSummaryAsync_ConvertsTotalsToPreferredCurrency()
    {
        var user = await _context.Users.SingleAsync();
        user.PreferredCurrency = Currency.EUR;
        _context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Currency = Currency.EUR,
            RateToInr = 100m,
            Notes = "User-entered bank quote",
        });
        _context.SaveChanges();

        var result = await _service.GetPlanSummaryAsync();

        Assert.True(result.IsCurrencyComplete);
        Assert.Equal(1m, result.MonthlyEmiTotal);
        Assert.Equal(4.99m, result.MonthlySubscriptionTotal);
        Assert.Equal(50m, result.MonthlyRecurringExpenseTotal);
    }

    [Fact]
    public async Task UpdateAndDeleteAsync_CoversPhaseOnePlanItems()
    {
        await _service.UpdateLoanEmiAsync(_loanId, new LoanEmiSetupDto("Updated loan", 800m, 200m, 4, 9, 7.5m));
        await _service.UpdateSubscriptionAsync(_subscriptionId, new SubscriptionSetupDto("Updated subscription", "utilities", 999m, Frequency.Yearly, new DateOnly(2026, 8, 15), true));
        await _service.UpdateRecurringExpenseAsync(_recurringExpenseId, new RecurringExpenseSetupDto("Updated expense", "education", 12000m, Frequency.Quarterly, 12));
        await _service.UpdateGoalAsync(
            _goalId,
            new GoalSetupDto("Old goal", 20000m, 1000m, new DateOnly(2026, 12, 31)));

        var loan = Assert.Single(await _service.GetLoanEmisAsync());
        Assert.Equal("Updated loan", loan.Name);
        Assert.Equal(200m, loan.EmiAmount);
        Assert.Equal(9, loan.DueDayOfMonth);

        var subscription = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.Equal("Updated subscription", subscription.Name);
        Assert.Equal(Frequency.Yearly, subscription.BillingFrequency);
        Assert.True(subscription.IsEssential);

        var updatedAlerts = await _context.FinancialAlerts.AsNoTracking().ToListAsync();
        var loanAlert = Assert.Single(updatedAlerts, a => a.RelatedEntityId == _loanId);
        Assert.Equal("Updated loan EMI due", loanAlert.Title);
        Assert.Equal(new DateOnly(2026, 7, 9), loanAlert.DueDate);
        Assert.Contains("09 Jul 2026", loanAlert.Message, StringComparison.Ordinal);
        Assert.False(loanAlert.IsDismissed);
        var subscriptionAlert = Assert.Single(updatedAlerts, a => a.RelatedEntityId == _subscriptionId);
        Assert.Equal("Updated subscription renews soon", subscriptionAlert.Title);
        Assert.Equal(new DateOnly(2026, 8, 15), subscriptionAlert.DueDate);
        Assert.Equal(AlertSeverity.Info, subscriptionAlert.Severity);

        var expense = Assert.Single(await _service.GetRecurringExpensesAsync());
        Assert.Equal("Updated expense", expense.Name);
        Assert.Equal(12, expense.DueDayOfMonth);
        Assert.Equal(Frequency.Quarterly, expense.Frequency);

        var goal = Assert.Single(await _service.GetGoalsAsync());
        Assert.Equal("Old goal", goal.Name);
        Assert.Equal(1000m, goal.SavedAmount);
        Assert.Equal(new DateOnly(2026, 12, 31), goal.TargetDate);

        await _service.DeleteLoanEmiAsync(_loanId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteSubscriptionAsync(_subscriptionId));
        await _service.ArchiveSubscriptionAsync(_subscriptionId);
        await _service.DeleteRecurringExpenseAsync(_recurringExpenseId);
        await _service.ArchiveGoalAsync(_goalId);

        Assert.Empty(await _service.GetLoanEmisAsync());
        Assert.Empty(await _service.GetSubscriptionsAsync());
        Assert.Empty(await _service.GetRecurringExpensesAsync());
        Assert.Empty(await _service.GetGoalsAsync());
        Assert.NotNull(await _context.Goals.FindAsync(_goalId));

        var dismissedAlerts = await _context.FinancialAlerts.AsNoTracking().ToListAsync();
        Assert.All(dismissedAlerts, alert => Assert.True(alert.IsDismissed));
    }

    [Fact]
    public async Task SubscriptionUpdate_RecordsTrialAndImmutablePriceEvidence()
    {
        var startDate = new DateOnly(2026, 7, 1);
        var trialEndDate = new DateOnly(2026, 7, 31);

        await _service.UpdateSubscriptionAsync(
            _subscriptionId,
            new SubscriptionSetupDto(
                "Auditable subscription",
                "software",
                699m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                true,
                DebitAccountId: _accountId,
                Currency: Currency.INR,
                EveryNMonths: 1,
                StartDate: startDate,
                TrialEndDate: trialEndDate,
                IsAutoRenewing: false,
                PriceChangeEffectiveDate: new DateOnly(2026, 7, 19),
                PriceChangeReason: "Annual vendor adjustment"));

        var result = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.Equal(SubscriptionTrialStatus.Active, result.TrialStatus);
        Assert.Equal(trialEndDate, result.TrialEndDate);
        Assert.False(result.IsAutoRenewing);
        Assert.Collection(
            Assert.IsAssignableFrom<IReadOnlyList<SubscriptionPriceChangeDto>>(result.PriceHistory),
            initial =>
            {
                Assert.True(initial.IsInitial);
                Assert.Equal(499m, initial.NewAmount);
            },
            change =>
            {
                Assert.False(change.IsInitial);
                Assert.Equal(499m, change.PreviousAmount);
                Assert.Equal(699m, change.NewAmount);
                Assert.Equal("Annual vendor adjustment", change.Reason);
            });
        Assert.Contains(
            Assert.IsAssignableFrom<IReadOnlyList<SubscriptionLifecycleEventDto>>(result.LifecycleHistory),
            item => item.EventType == SubscriptionLifecycleEventType.TrialConfigured &&
                item.EffectiveDate == trialEndDate);

        var persisted = await _context.Subscriptions.AsNoTracking().SingleAsync(item => item.Id == _subscriptionId);
        Assert.Equal(699m, persisted.Amount);
        Assert.Equal(2, await _context.SubscriptionPriceChanges.CountAsync());
    }

    [Fact]
    public async Task SubscriptionCancellationAndRestore_PreserveLifecycleAndPriorPauseState()
    {
        await _service.UpdateSubscriptionAsync(
            _subscriptionId,
            new SubscriptionSetupDto(
                "Cancelable subscription",
                "media",
                499m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                false,
                DebitAccountId: _accountId,
                StartDate: new DateOnly(2026, 7, 1)));

        await _service.CancelSubscriptionAsync(
            _subscriptionId,
            new SubscriptionCancellationDto(new DateOnly(2026, 8, 1), "No longer needed"));

        var canceled = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.False(canceled.IsActive);
        Assert.False(canceled.IsAutoRenewing);
        Assert.Equal(new DateOnly(2026, 8, 1), canceled.CancellationEffectiveDate);
        Assert.Null(canceled.NextOccurrenceDate);
        Assert.True((await _context.FinancialAlerts.AsNoTracking()
            .SingleAsync(item => item.RelatedEntityId == _subscriptionId)).IsDismissed);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.SetSubscriptionActiveAsync(_subscriptionId, true));

        await _service.UndoSubscriptionCancellationAsync(_subscriptionId);

        var restored = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.True(restored.IsActive);
        Assert.True(restored.IsAutoRenewing);
        Assert.Null(restored.CancellationEffectiveDate);
        Assert.Equal(new DateOnly(2026, 8, 1), restored.NextOccurrenceDate);
        var lifecycle = Assert.IsAssignableFrom<IReadOnlyList<SubscriptionLifecycleEventDto>>(restored.LifecycleHistory);
        Assert.Contains(lifecycle, item => item.EventType == SubscriptionLifecycleEventType.CancellationScheduled);
        Assert.Contains(lifecycle, item => item.EventType == SubscriptionLifecycleEventType.CancellationReversed);
        Assert.False((await _context.FinancialAlerts.AsNoTracking()
            .SingleAsync(item => item.RelatedEntityId == _subscriptionId)).IsDismissed);

        await _service.UpdateSubscriptionAsync(
            _subscriptionId,
            new SubscriptionSetupDto(
                "Cancelable subscription",
                "media",
                499m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                false,
                DebitAccountId: _accountId,
                StartDate: new DateOnly(2026, 7, 1),
                IsAutoRenewing: false));
        await _service.SetSubscriptionActiveAsync(_subscriptionId, false);
        await _service.CancelSubscriptionAsync(
            _subscriptionId,
            new SubscriptionCancellationDto(new DateOnly(2026, 8, 1)));
        await _service.UndoSubscriptionCancellationAsync(_subscriptionId);
        var restoredPausedManual = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.False(restoredPausedManual.IsActive);
        Assert.False(restoredPausedManual.IsAutoRenewing);
    }

    [Fact]
    public async Task SubscriptionCancellation_RejectsInvalidDateAndHistoryBackedDelete()
    {
        await _service.UpdateSubscriptionAsync(
            _subscriptionId,
            new SubscriptionSetupDto(
                "Priced subscription",
                "media",
                599m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                false,
                DebitAccountId: _accountId,
                PriceChangeEffectiveDate: new DateOnly(2026, 7, 19)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CancelSubscriptionAsync(
            _subscriptionId,
            new SubscriptionCancellationDto(new DateOnly(2026, 8, 2))));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteSubscriptionAsync(_subscriptionId));
    }

    [Fact]
    public async Task SubscriptionRenewalEvidence_AdvancesOutstandingDateAndCancellationBoundary()
    {
        var subscription = await _context.Subscriptions.SingleAsync(item => item.Id == _subscriptionId);
        subscription.Name = "Recorded subscription";
        subscription.DebitAccountId = _accountId;
        subscription.StartDate = new DateOnly(2026, 5, 1);
        subscription.NextBillingDate = new DateOnly(2026, 6, 20);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 499m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "media",
            Note = "Recorded subscription renewal",
            TransactionDate = new DateOnly(2026, 6, 20),
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in Kanakkupilla.Domain.Services.LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        _context.Transactions.Add(transaction);
        _context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            SubscriptionId = _subscriptionId,
            TransactionId = transaction.Id,
            OccurrenceDate = transaction.TransactionDate,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            RecordedAtUtc = transaction.CreatedAtUtc,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var result = Assert.Single(await _service.GetSubscriptionsAsync());
        Assert.Equal(new DateOnly(2026, 7, 20), result.NextOccurrenceDate);
        Assert.Equal(transaction.Id, Assert.Single(result.RenewalHistory!).TransactionId);
        var cadenceError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateSubscriptionAsync(
                _subscriptionId,
                new SubscriptionSetupDto(
                    "Recorded subscription",
                    "media",
                    499m,
                    Frequency.Monthly,
                    new DateOnly(2026, 7, 20),
                    false,
                    DebitAccountId: _accountId,
                    StartDate: new DateOnly(2026, 5, 1))));
        Assert.Contains("recorded renewals", cadenceError.Message, StringComparison.OrdinalIgnoreCase);

        await _service.CancelSubscriptionAsync(
            _subscriptionId,
            new SubscriptionCancellationDto(new DateOnly(2026, 7, 20)));
        Assert.Equal(
            new DateOnly(2026, 7, 20),
            Assert.Single(await _service.GetSubscriptionsAsync()).CancellationEffectiveDate);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.DeleteSubscriptionAsync(_subscriptionId));
    }

    [Fact]
    public async Task IncomeInvestmentAndSavingLifecycle_PreservesEditableMetadata()
    {
        var start = new DateOnly(2026, 7, 1);
        var end = new DateOnly(2027, 6, 30);

        await _service.UpdateIncomeSourceAsync(
            _incomeId,
            new IncomeSourceSetupDto(
                "Updated income",
                90000m,
                Frequency.Quarterly,
                10,
                CreditAccountId: _accountId,
                Currency: Currency.INR,
                EveryNMonths: 3,
                StartDate: start,
                EndDate: end,
                GrossAmount: 100000m,
                TaxWithheldAmount: 7500m));
        await _service.UpdateRecurringInvestmentAsync(
            _investmentId,
            new RecurringInvestmentSetupDto(
                "Updated investment",
                "index fund",
                7500m,
                Currency.INR,
                2,
                _accountId,
                start,
                end));
        await _service.UpdateRecurringSavingAsync(
            _savingId,
            new RecurringSavingSetupDto(
                "Updated saving",
                4500m,
                Currency.INR,
                2,
                _accountId,
                start,
                end));

        var income = Assert.Single(await _service.GetIncomeSourcesAsync());
        Assert.Equal("Updated income", income.Name);
        Assert.Equal(3, income.EveryNMonths);
        Assert.Equal(10, income.ExpectedDayOfMonth);
        Assert.Equal(_accountId, income.CreditAccountId);
        Assert.Equal(start, income.StartDate);
        Assert.Equal(end, income.EndDate);
        Assert.Equal(new DateOnly(2026, 10, 10), income.NextOccurrenceDate);
        Assert.Equal(100000m, income.GrossAmount);
        Assert.Equal(7500m, income.TaxWithheldAmount);

        var investment = Assert.Single(await _service.GetRecurringInvestmentsAsync());
        Assert.Equal("Updated investment", investment.Name);
        Assert.Equal("index fund", investment.AssetClass);
        Assert.Equal(2, investment.EveryNMonths);
        Assert.Equal(_accountId, investment.DebitAccountId);

        var saving = Assert.Single(await _service.GetRecurringSavingsAsync());
        Assert.Equal("Updated saving", saving.Name);
        Assert.Equal(2, saving.EveryNMonths);
        Assert.Equal(_accountId, saving.BankAccountId);

        await _service.ArchiveIncomeSourceAsync(_incomeId);
        await _service.ArchiveRecurringInvestmentAsync(_investmentId);
        await _service.ArchiveRecurringSavingAsync(_savingId);

        Assert.Empty(await _service.GetIncomeSourcesAsync());
        Assert.Empty(await _service.GetRecurringInvestmentsAsync());
        Assert.Empty(await _service.GetRecurringSavingsAsync());

        await _service.DeleteIncomeSourceAsync(_incomeId);
        await _service.DeleteRecurringInvestmentAsync(_investmentId);
        await _service.DeleteRecurringSavingAsync(_savingId);

        Assert.False(await _context.IncomeSources.AnyAsync(item => item.Id == _incomeId));
        Assert.False(await _context.RecurringInvestments.AnyAsync(item => item.Id == _investmentId));
        Assert.False(await _context.RecurringSavings.AnyAsync(item => item.Id == _savingId));
    }

    [Fact]
    public async Task OneTimeIncome_IsPreservedButExcludedFromRecurringMonthlyProjection()
    {
        await _service.UpdateIncomeSourceAsync(
            _incomeId,
            new IncomeSourceSetupDto(
                "Project payment",
                50_000m,
                Frequency.OneTime,
                null,
                CreditAccountId: _accountId,
                Currency: Currency.INR,
                EveryNMonths: 0));

        var income = Assert.Single(await _service.GetIncomeSourcesAsync());
        Assert.Equal(Frequency.OneTime, income.Frequency);
        Assert.Equal(0, income.EveryNMonths);
        Assert.Equal(50_000m, income.AmountInInr);
        Assert.Equal(0m, income.MonthlyAmountInInr);
        Assert.NotNull(income.StartDate);
        Assert.Equal(new DateOnly(2026, 7, 19), income.NextOccurrenceDate);
    }

    [Fact]
    public async Task WeeklyIncome_UsesCalendarCadenceInsteadOfMonthlyInterval()
    {
        await _service.UpdateIncomeSourceAsync(
            _incomeId,
            new IncomeSourceSetupDto(
                "Weekly contract",
                1_200m,
                Frequency.Weekly,
                null,
                CreditAccountId: _accountId,
                Currency: Currency.INR,
                EveryNMonths: 1));

        var income = Assert.Single(await _service.GetIncomeSourcesAsync());
        Assert.Equal(5_200m, income.MonthlyAmountInInr);
        Assert.Equal(new DateOnly(2026, 7, 19), income.StartDate);
        Assert.Equal(new DateOnly(2026, 7, 19), income.NextOccurrenceDate);
    }

    [Theory]
    [InlineData(FeatureIds.RecurringInvestments)]
    [InlineData(FeatureIds.RecurringSavings)]
    public async Task NewRecurringContribution_WithoutExplicitAccount_DefaultsToActiveAccount(string featureId)
    {
        if (featureId == FeatureIds.RecurringInvestments)
        {
            await _service.AddRecurringInvestmentAsync(
                new("New investment", "index fund", 2_000m, Currency.INR, 1));
            Assert.Equal(
                _accountId,
                _context.RecurringInvestments.Single(item => item.Name == "New investment").DebitAccountId);
            return;
        }

        await _service.AddRecurringSavingAsync(
            new("New saving", 2_000m, Currency.INR, 1));
        var saving = _context.RecurringSavings.Single(item => item.Name == "New saving");
        Assert.Equal(_accountId, saving.BankAccountId);
        Assert.Equal(_secondaryAccountId, saving.SourceAccountId);
    }

    [Fact]
    public async Task IncomeInvestmentAndSavingLifecycle_RejectsOtherProfileItems()
    {
        var otherUserId = Guid.NewGuid();
        var otherIncomeId = Guid.NewGuid();
        var otherInvestmentId = Guid.NewGuid();
        var otherSavingId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        _context.Accounts.Add(new Account
        {
            Id = otherAccountId,
            UserId = otherUserId,
            Name = "Other account",
            AccountType = AccountType.Savings,
        });
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = otherIncomeId,
            UserId = otherUserId,
            Name = "Other income",
            Amount = 1m,
        });
        _context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = otherInvestmentId,
            UserId = otherUserId,
            Name = "Other investment",
            Amount = 1m,
        });
        _context.RecurringSavings.Add(new RecurringSaving
        {
            Id = otherSavingId,
            UserId = otherUserId,
            Name = "Other saving",
            Amount = 1m,
        });
        await _context.SaveChangesAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.ArchiveIncomeSourceAsync(otherIncomeId));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.ArchiveRecurringInvestmentAsync(otherInvestmentId));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.ArchiveRecurringSavingAsync(otherSavingId));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.UpdateRecurringInvestmentAsync(
                _investmentId,
                new RecurringInvestmentSetupDto(
                    "Own investment",
                    "fund",
                    100m,
                    Currency.INR,
                    1,
                    otherAccountId)));
    }

    [Fact]
    public async Task RecurringPlanLifecycle_PauseEditResumeAndArchiveRemainDistinct()
    {
        await _service.SetLoanEmiActiveAsync(_loanId, false);
        await _service.SetSubscriptionActiveAsync(_subscriptionId, false);
        await _service.SetRecurringExpenseActiveAsync(_recurringExpenseId, false);
        await _service.SetRecurringInvestmentActiveAsync(_investmentId, false);
        await _service.SetRecurringSavingActiveAsync(_savingId, false);

        Assert.False(Assert.Single(await _service.GetLoanEmisAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetSubscriptionsAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringExpensesAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringInvestmentsAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringSavingsAsync()).IsActive);
        var pausedSummary = await _service.GetPlanSummaryAsync();
        Assert.Equal(0, pausedSummary.ActiveLoanEmiCount);
        Assert.Equal(0, pausedSummary.ActiveSubscriptionCount);
        Assert.Equal(0, pausedSummary.ActiveRecurringExpenseCount);
        Assert.Equal(0m, pausedSummary.MonthlyRecurringInvestmentTotal);
        Assert.Equal(0m, pausedSummary.MonthlyRecurringSavingTotal);
        Assert.All(
            await _context.FinancialAlerts.AsNoTracking().ToListAsync(),
            alert => Assert.True(alert.IsDismissed));

        await _service.UpdateLoanEmiAsync(
            _loanId,
            new LoanEmiSetupDto("Edited paused loan", 900m, 100m, 9, 5, 0m));
        await _service.UpdateSubscriptionAsync(
            _subscriptionId,
            new SubscriptionSetupDto(
                "Edited paused subscription",
                "media",
                499m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                false));
        await _service.UpdateRecurringExpenseAsync(
            _recurringExpenseId,
            new RecurringExpenseSetupDto("Edited paused expense", "household", 5000m, Frequency.Monthly, 3));
        await _service.UpdateRecurringInvestmentAsync(
            _investmentId,
            new RecurringInvestmentSetupDto("Edited paused investment", "fund", 5000m, Currency.INR, 1));
        await _service.UpdateRecurringSavingAsync(
            _savingId,
            new RecurringSavingSetupDto("Edited paused saving", 3000m, Currency.INR, 1));

        Assert.False(Assert.Single(await _service.GetLoanEmisAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetSubscriptionsAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringExpensesAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringInvestmentsAsync()).IsActive);
        Assert.False(Assert.Single(await _service.GetRecurringSavingsAsync()).IsActive);

        await _service.SetLoanEmiActiveAsync(_loanId, true);
        await _service.SetSubscriptionActiveAsync(_subscriptionId, true);
        await _service.SetRecurringExpenseActiveAsync(_recurringExpenseId, true);
        await _service.SetRecurringInvestmentActiveAsync(_investmentId, true);
        await _service.SetRecurringSavingActiveAsync(_savingId, true);

        Assert.All(
            await _context.FinancialAlerts.AsNoTracking().ToListAsync(),
            alert => Assert.False(alert.IsDismissed));
        var resumedSummary = await _service.GetPlanSummaryAsync();
        Assert.Equal(1, resumedSummary.ActiveLoanEmiCount);
        Assert.Equal(1, resumedSummary.ActiveSubscriptionCount);
        Assert.Equal(1, resumedSummary.ActiveRecurringExpenseCount);

        await _service.ArchiveLoanEmiAsync(_loanId);
        await _service.ArchiveSubscriptionAsync(_subscriptionId);
        await _service.ArchiveRecurringExpenseAsync(_recurringExpenseId);
        await _service.ArchiveRecurringInvestmentAsync(_investmentId);
        await _service.ArchiveRecurringSavingAsync(_savingId);

        Assert.Empty(await _service.GetLoanEmisAsync());
        Assert.Empty(await _service.GetSubscriptionsAsync());
        Assert.Empty(await _service.GetRecurringExpensesAsync());
        Assert.Empty(await _service.GetRecurringInvestmentsAsync());
        Assert.Empty(await _service.GetRecurringSavingsAsync());
        Assert.True((await _context.Subscriptions.AsNoTracking().SingleAsync()).IsArchived);
        Assert.True((await _context.RecurringExpenses.AsNoTracking().SingleAsync()).IsArchived);
        Assert.True((await _context.RecurringInvestments.AsNoTracking().SingleAsync()).IsArchived);
        Assert.True((await _context.RecurringSavings.AsNoTracking().SingleAsync()).IsArchived);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.SetSubscriptionActiveAsync(_subscriptionId, true));
    }

    [Fact]
    public async Task OccurrenceSkipAndUndo_AdvanceEveryScheduleAndPreserveAuditEvidence()
    {
        var loan = await _context.LoanEmis.SingleAsync(item => item.Id == _loanId);
        loan.StartDate = new DateOnly(2026, 6, 5);
        loan.DueDayOfMonth = 5;
        var subscription = await _context.Subscriptions.SingleAsync(item => item.Id == _subscriptionId);
        subscription.NextBillingDate = new DateOnly(2026, 6, 1);
        var expense = await _context.RecurringExpenses.SingleAsync(item => item.Id == _recurringExpenseId);
        expense.StartDate = new DateOnly(2026, 6, 3);
        expense.DueDayOfMonth = 3;
        var investment = await _context.RecurringInvestments.SingleAsync(item => item.Id == _investmentId);
        investment.StartDate = new DateOnly(2026, 6, 30);
        investment.InstrumentName = investment.Name;
        var saving = await _context.RecurringSavings.SingleAsync(item => item.Id == _savingId);
        saving.StartDate = new DateOnly(2026, 6, 15);
        await _context.SaveChangesAsync();

        await _service.SkipNextOccurrenceAsync(RecurringPlanKind.LoanEmi, _loanId, "Payment holiday");
        await _service.SkipNextOccurrenceAsync(RecurringPlanKind.Subscription, _subscriptionId);
        await _service.SkipNextOccurrenceAsync(RecurringPlanKind.RecurringExpense, _recurringExpenseId);
        await _service.SkipNextOccurrenceAsync(RecurringPlanKind.RecurringInvestment, _investmentId);
        await _service.SkipNextOccurrenceAsync(RecurringPlanKind.RecurringSaving, _savingId);

        var skips = await _context.RecurringOccurrenceSkips.AsNoTracking().ToListAsync();
        Assert.Equal(5, skips.Count);
        Assert.Contains(skips, item => item.LoanEmiId == _loanId &&
            item.OccurrenceDate == new DateOnly(2026, 6, 5) && item.Reason == "Payment holiday");
        Assert.Contains(skips, item => item.SubscriptionId == _subscriptionId &&
            item.OccurrenceDate == new DateOnly(2026, 6, 1));
        Assert.Equal(new DateOnly(2026, 7, 5), Assert.Single(await _service.GetLoanEmisAsync()).NextDueDate);
        Assert.Equal(new DateOnly(2026, 7, 1), Assert.Single(await _service.GetSubscriptionsAsync()).NextOccurrenceDate);
        Assert.Equal(new DateOnly(2026, 9, 3), Assert.Single(await _service.GetRecurringExpensesAsync()).NextOccurrenceDate);
        Assert.Equal(new DateOnly(2026, 7, 30), Assert.Single(await _service.GetRecurringInvestmentsAsync()).NextOccurrenceDate);
        Assert.Equal(new DateOnly(2026, 7, 15), Assert.Single(await _service.GetRecurringSavingsAsync()).NextOccurrenceDate);
        Assert.Equal(new DateOnly(2026, 7, 5),
            (await _context.FinancialAlerts.AsNoTracking().SingleAsync(item => item.RelatedEntityId == _loanId)).DueDate);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteLoanEmiAsync(_loanId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateLoanEmiAsync(
            _loanId,
            new LoanEmiSetupDto("Changed cadence", 1000m, 100m, 10, 6, 0m)));

        await _service.UndoLatestSkippedOccurrenceAsync(RecurringPlanKind.Subscription, _subscriptionId);

        Assert.Equal(4, await _context.RecurringOccurrenceSkips.CountAsync());
        Assert.Equal(new DateOnly(2026, 6, 1), Assert.Single(await _service.GetSubscriptionsAsync()).NextOccurrenceDate);
        Assert.Equal(new DateOnly(2026, 6, 1),
            (await _context.FinancialAlerts.AsNoTracking().SingleAsync(item => item.RelatedEntityId == _subscriptionId)).DueDate);
    }

    [Fact]
    public async Task ServicingHistory_RequiresActionsForFinancialChangesAndArchiveInsteadOfDelete()
    {
        var loan = await _context.LoanEmis.SingleAsync(item => item.Id == _loanId);
        loan.AnnualInterestRate = 1m;
        loan.DebitAccountId = _accountId;
        _context.LoanEmiServicingEvents.Add(new LoanEmiServicingEvent
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            LoanEmiId = _loanId,
            EventType = LoanEmiEventType.RateChanged,
            EffectiveDate = loan.StartDate,
            RateChangeStrategy = LoanRateChangeStrategy.KeepEmi,
            PreviousOutstandingAmount = 1000m,
            NewOutstandingAmount = 1000m,
            PreviousAnnualInterestRate = 0m,
            NewAnnualInterestRate = 1m,
            PreviousEmiAmount = 100m,
            NewEmiAmount = 100m,
            PreviousRemainingMonths = 10,
            NewRemainingMonths = 10,
            PreviousIsActive = true,
            NewIsActive = true,
            Note = "Initial servicing evidence",
            RecordedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var change = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateLoanEmiAsync(
                _loanId,
                new LoanEmiSetupDto(
                    "Changed snapshot",
                    900m,
                    100m,
                    9,
                    5,
                    1m,
                    _accountId,
                    Currency.INR,
                    loan.StartDate)));
        Assert.Contains("payment, prepayment, or rate-change", change.Message, StringComparison.OrdinalIgnoreCase);
        var delete = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.DeleteLoanEmiAsync(_loanId));
        Assert.Contains("Archive", delete.Message, StringComparison.OrdinalIgnoreCase);

        await _service.ArchiveLoanEmiAsync(_loanId);
        var archived = await _context.LoanEmis.AsNoTracking().SingleAsync(item => item.Id == _loanId);
        Assert.True(archived.IsArchived);
        Assert.False(archived.IsActive);
        Assert.Single(await _context.LoanEmiServicingEvents.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task SkipNextOccurrence_RejectsPausedScheduleAndUndoWithoutHistory()
    {
        await _service.SetRecurringExpenseActiveAsync(_recurringExpenseId, false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SkipNextOccurrenceAsync(
            RecurringPlanKind.RecurringExpense,
            _recurringExpenseId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UndoLatestSkippedOccurrenceAsync(
            RecurringPlanKind.RecurringExpense,
            _recurringExpenseId));
    }

    private sealed class StubDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                0m,
                0m,
                0m,
                0m,
                0,
                0,
                0,
                0m,
                0,
                0m,
                [],
                new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0)));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class InlineUnitOfWork : IUnitOfWork
    {
        public Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
            => operation(ct);
    }
}
