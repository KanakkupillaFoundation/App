using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class SetupPolicyRegressionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task EnabledPinWithoutCredential_FailsAndRetainsRetryPolicy(string? credential)
    {
        var data = new SetupData();
        data.User.IsPinEnabled = true;
        data.User.PinHash = credential;

        var first = await data.Service.VerifyPinAsync("4826");
        var retry = await data.Service.VerifyPinAsync("4826");

        Assert.False(first.Succeeded);
        Assert.True(first.IsLockedOut);
        Assert.True(first.RetryAfterSeconds > 0);
        Assert.Equal(1, first.FailedAttempts);
        Assert.False(retry.Succeeded);
        Assert.Equal(1, retry.FailedAttempts);
        Assert.Equal(1, data.UserUpdates);
        Assert.Equal("PinUnlockFailed", Assert.Single(data.Audits).Action);
        Assert.Equal(0, data.CredentialVerifications);
        Assert.True(data.User.IsPinEnabled);
        Assert.Equal(credential, data.User.PinHash);
    }

    [Fact]
    public async Task DisabledPinWithoutCredential_DoesNotRequireVerification()
    {
        var data = new SetupData();
        var result = await data.Service.VerifyPinAsync("4826");
        Assert.True(result.Succeeded);
        Assert.False(result.IsLockedOut);
        Assert.Equal(0, data.UserUpdates);
        Assert.Empty(data.Audits);
        Assert.Equal(0, data.CredentialVerifications);
    }

    [Fact]
    public async Task GoalRetry_PreservesCreationAndContributionEvidenceAndResumesLegacySteps()
    {
        var data = new SetupData();
        data.User.PreferredCurrency = Currency.USD;
        var input = new GoalSetupDto(" Home ", 1_000m, 200m, new(2026, 8, 20));
        await data.Service.SaveSetupGoalAsync(input);
        var goal = Assert.Single(data.Goals);
        var startDate = goal.StartDate;
        var creation = goal.CreatedAtUtc;
        var firstRevision = Assert.Single(data.Revisions);
        data.User.PreferredCurrency = Currency.INR;
        goal.SavedAmount += 75m;
        data.Progress.CompletedSteps = SetupStepFlags.Profile;
        data.Progress.SkippedSteps = SetupStepFlags.Income | SetupStepFlags.Account |
            SetupStepFlags.RecurringExpense | SetupStepFlags.LoanEmi | SetupStepFlags.Subscription;

        await data.Service.SaveSetupGoalAsync(input with { TargetAmount = 1_500m });
        await data.Service.SaveSetupGoalAsync(input with { TargetAmount = 1_500m });
        var progress = await data.Service.GetProgressAsync();

        Assert.Single(data.Goals);
        Assert.Equal(data.Progress.GoalId, goal.Id);
        Assert.Equal(data.User.Id, goal.UserId);
        Assert.Equal("Home", goal.Name);
        Assert.Null(goal.IconKey);
        Assert.Equal(Currency.USD, goal.Currency);
        Assert.Equal(startDate, goal.StartDate);
        Assert.Equal(creation, goal.CreatedAtUtc);
        Assert.Equal(200m, goal.ManualSavedAmount);
        Assert.Equal(275m, goal.SavedAmount);
        Assert.Equal(1_500m, goal.TargetAmount);
        Assert.Equal(2, data.Revisions.Count);
        Assert.Equal(1_000m, firstRevision.TargetAmount);
        Assert.Equal(200m, firstRevision.ManualSavedAmount);
        Assert.Equal(GoalRevisionKind.Updated, data.Revisions[1].RevisionKind);
        Assert.True(data.Progress.IsResolved(SetupStep.Goal));
        Assert.Equal((int)SetupStep.HealthPreview, progress.ResumeStepIndex);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("baseline")]
    [InlineData("owner")]
    [InlineData("archived")]
    public async Task ExistingSetupGoal_RejectsCreationEvidenceChanges(string change)
    {
        var data = new SetupData();
        var input = new GoalSetupDto("Home", 1_000m, 200m, null);
        await data.Service.SaveSetupGoalAsync(input);
        var goal = Assert.Single(data.Goals);
        if (change == "owner") goal.UserId = Guid.NewGuid();
        if (change == "archived") goal.IsArchived = true;
        var attempted = change switch
        {
            "name" => input with { Name = "Renamed" },
            "baseline" => input with { SavedAmount = 250m },
            _ => input,
        };
        data.GoalUpdates = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupGoalAsync(attempted));

        Assert.Equal("Home", goal.Name);
        Assert.Equal(200m, goal.ManualSavedAmount);
        Assert.Equal(200m, goal.SavedAmount);
        Assert.Equal(0, data.GoalUpdates);
        Assert.Single(data.Revisions);
        Assert.Equal(change == "archived", goal.IsArchived);
    }

    [Fact]
    public async Task ExistingGoalWithPastTarget_ResumesButRejectsChangedPastTarget()
    {
        var data = new SetupData();
        var goal = new Goal
        {
            Id = data.Progress.GoalId,
            UserId = data.User.Id,
            Name = "Home",
            TargetAmount = 1_000m,
            ManualSavedAmount = 200m,
            SavedAmount = 275m,
            StartDate = new(2026, 1, 1),
            TargetDate = new(2026, 2, 1),
            IconKey = "house"
        };
        data.Goals.Add(goal);
        var input = new GoalSetupDto(goal.Name, goal.TargetAmount, goal.ManualSavedAmount, goal.TargetDate);

        await data.Service.SaveSetupGoalAsync(input);
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupGoalAsync(
            input with { TargetDate = new(2026, 2, 2) }));

        Assert.Equal(new DateOnly(2026, 2, 1), goal.TargetDate);
        Assert.Equal(275m, goal.SavedAmount);
        Assert.Equal("house", goal.IconKey);
        Assert.Empty(data.Revisions);
        Assert.True(data.Progress.IsResolved(SetupStep.Goal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ProfileCannotEnablePinWithoutNewOrExistingCredential(string? credential)
    {
        var data = new SetupData();
        data.User.PinHash = credential;
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveProfileAsync(
            new("Local", "en", true, null, false)));
        Assert.False(data.User.IsPinEnabled);
        Assert.Equal(0, data.UserUpdates);
        Assert.Empty(data.Audits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewLoanPrincipalUsesRecordedOutstandingWithoutFutureInterest(bool legacy)
    {
        var data = new SetupData();
        var input = new LoanEmiSetupDto("Home", 1_000m, 100m, 12, 5, 12m, data.Account.Id);
        if (legacy) await data.Service.SaveSetupLoanEmiAsync(input);
        else await data.Service.AddLoanEmiAsync(input);
        var loan = Assert.Single(data.Loans);
        Assert.Equal(1_000m, loan.PrincipalAmount);
        Assert.Equal(1_000m, loan.OutstandingAmount);
        Assert.Equal(12m, loan.AnnualInterestRate);
        Assert.Equal(12, loan.OriginalTenureMonths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewLoanRequiresExplicitPositivePrincipalBeforeWrites(bool legacy)
    {
        var data = new SetupData();
        var input = new LoanEmiSetupDto("Loan", 0m, 100m, 12, 5, 12m, data.Account.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => legacy
            ? data.Service.SaveSetupLoanEmiAsync(input) : data.Service.AddLoanEmiAsync(input));
        Assert.Empty(data.Loans);
        Assert.Empty(data.Audits);
        Assert.Equal(0, data.AlertWrites);
    }

    [Fact]
    public async Task ResidualSetupMetadataPreservesZeroTenureAndOutstandingHistory()
    {
        var data = new SetupData();
        var loan = data.ExistingLoan();
        loan.RemainingMonths = 0;
        data.HasLoanEvents = true;
        await data.Service.SaveSetupLoanEmiAsync(LoanInput(loan) with { Name = "Renamed" });
        Assert.Equal("Renamed", loan.Name);
        Assert.Equal(0, loan.RemainingMonths);
        Assert.Equal(800m, loan.OutstandingAmount);
        Assert.Equal(1_000m, loan.PrincipalAmount);
        Assert.Equal(0, data.AlertWrites);
    }

    [Fact]
    public async Task LoanMetadataRetryPreservesPrincipalStartCurrencyAndPausedState()
    {
        var data = new SetupData();
        var loan = data.ExistingLoan();
        loan.IsActive = false;
        data.HasLoanEvents = true;
        var input = LoanInput(loan) with { Name = "Renamed", Currency = null, StartDate = null };
        data.User.PreferredCurrency = Currency.USD;
        await data.Service.SaveSetupLoanEmiAsync(input);
        Assert.Equal("Renamed", loan.Name);
        Assert.Equal(1_000m, loan.PrincipalAmount);
        Assert.Equal(12, loan.OriginalTenureMonths);
        Assert.Equal(new DateOnly(2026, 1, 5), loan.StartDate);
        Assert.Equal(Currency.INR, loan.Currency);
        Assert.False(loan.IsActive);
        Assert.Equal(0, data.AlertWrites);
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("closed")]
    [InlineData("financial")]
    [InlineData("serviced-shape")]
    [InlineData("skipped-shape")]
    public async Task LoanSetupRetryCannotRewriteLifecycleOrHistory(string change)
    {
        var data = new SetupData();
        var loan = data.ExistingLoan();
        if (change == "archived") loan.IsArchived = true;
        if (change == "closed") loan.ClosureDate = new(2026, 7, 1);
        data.HasLoanEvents = change is "financial" or "serviced-shape";
        data.HasSkips = change == "skipped-shape";
        var input = change switch
        {
            "financial" => LoanInput(loan) with { OutstandingAmount = 700m },
            "serviced-shape" or "skipped-shape" => LoanInput(loan) with { DueDayOfMonth = 6 },
            _ => LoanInput(loan),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupLoanEmiAsync(input));
        Assert.Equal(800m, loan.OutstandingAmount);
        Assert.Equal(5, loan.DueDayOfMonth);
        Assert.Equal(1_000m, loan.PrincipalAmount);
        Assert.Equal(0, data.LoanUpdates);
        Assert.Equal(0, data.AlertWrites);
    }

    [Fact]
    public async Task SubscriptionRetryPreservesPastAnchorPausedCurrencyAndResumeFields()
    {
        var data = new SetupData();
        var item = data.ExistingSubscription();
        item.IsActive = false;
        item.TrialEndDate = new(2026, 1, 4);
        item.IsAutoRenewing = false;
        data.HasRenewals = true;
        data.User.PreferredCurrency = Currency.USD;
        await data.Service.SaveSetupSubscriptionAsync(SubscriptionInput(item) with { Name = "Renamed", Currency = null });
        var resumed = (await data.Service.GetProgressAsync()).Subscription!;
        Assert.Equal("Renamed", item.Name);
        Assert.False(item.IsActive);
        Assert.Equal(Currency.INR, item.Currency);
        Assert.Equal(item.NextBillingDate, resumed.NextBillingDate);
        Assert.Equal(item.TrialEndDate, resumed.TrialEndDate);
        Assert.False(resumed.IsAutoRenewing);
        Assert.Equal(0, data.AlertWrites);
        Assert.Single(data.Prices);
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("cancelled")]
    [InlineData("renewal-shape")]
    [InlineData("skipped-shape")]
    [InlineData("changed-past-anchor")]
    public async Task SubscriptionSetupRetryCannotRewriteLifecycleOrOccurrenceIdentity(string change)
    {
        var data = new SetupData();
        var item = data.ExistingSubscription();
        if (change == "archived") item.IsArchived = true;
        if (change == "cancelled") { item.CancellationEffectiveDate = new(2026, 7, 1); item.IsAutoRenewing = false; }
        data.HasRenewals = change == "renewal-shape";
        data.HasSkips = change == "skipped-shape";
        var input = change switch
        {
            "cancelled" => SubscriptionInput(item) with { IsAutoRenewing = true },
            "renewal-shape" or "skipped-shape" => SubscriptionInput(item) with { EveryNMonths = 2 },
            "changed-past-anchor" => SubscriptionInput(item) with { NextBillingDate = new(2026, 1, 6) },
            _ => SubscriptionInput(item),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupSubscriptionAsync(input));
        Assert.Equal(1, item.EveryNMonths);
        Assert.Equal(new DateOnly(2026, 1, 5), item.NextBillingDate);
        Assert.Equal(0, data.SubscriptionUpdates);
        Assert.Empty(data.Prices);
        Assert.Empty(data.LifecycleEvents);
    }

    [Fact]
    public async Task AccountSetupRetryPreservesOpeningEvidenceAndCurrencyDuringMetadataEdit()
    {
        var data = new SetupData();
        data.Account.InitialBalance = 100m;
        data.Account.Currency = Currency.USD;
        data.User.PreferredCurrency = Currency.EUR;
        await data.Service.SaveSetupAccountAsync(new("Renamed", AccountType.Current, 100m));
        Assert.Equal("Renamed", data.Account.Name);
        Assert.Equal(AccountType.Current, data.Account.AccountType);
        Assert.Equal(100m, data.Account.InitialBalance);
        Assert.Equal(Currency.USD, data.Account.Currency);
        Assert.Equal(1, data.AccountUpdates);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("archived")]
    [InlineData("opening")]
    public async Task AccountSetupRetryRejectsOwnershipLifecycleOrOpeningRewrite(string change)
    {
        var data = new SetupData();
        if (change == "foreign") data.Account.UserId = Guid.NewGuid();
        if (change == "archived") data.Account.IsArchived = true;
        var input = new AccountSetupDto("Changed", AccountType.Current, change == "opening" ? 100m : 0m);
        if (change == "foreign")
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => data.Service.SaveSetupAccountAsync(input));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupAccountAsync(input));
        Assert.Equal("Main", data.Account.Name);
        Assert.Equal(0m, data.Account.InitialBalance);
        Assert.Equal(0, data.AccountUpdates);
        Assert.Empty(data.Audits);
    }

    [Fact]
    public async Task IncomeSetupRetryPreservesInactiveStateCurrencyAndAnchor()
    {
        var data = new SetupData();
        var item = new IncomeSource
        {
            Id = data.Progress.IncomeSourceId,
            UserId = data.User.Id,
            Name = "Salary",
            Amount = 100m,
            Currency = Currency.USD,
            IsActive = false,
            CreditAccountId = data.Account.Id,
            StartDate = new(2026, 1, 5)
        };
        data.Income.Add(item);
        data.User.PreferredCurrency = Currency.EUR;
        await data.Service.SaveSetupIncomeSourceAsync(new("Renamed", 120m, Frequency.Monthly, ExpectedDayOfMonth: null));
        Assert.Equal("Renamed", item.Name);
        Assert.False(item.IsActive);
        Assert.Equal(Currency.USD, item.Currency);
        Assert.Equal(new DateOnly(2026, 1, 5), item.StartDate);
        Assert.Equal(data.Account.Id, item.CreditAccountId);
    }

    [Fact]
    public async Task IncomeSetupRetryRejectsUnavailableExplicitAccountBeforeMutation()
    {
        var data = new SetupData();
        var item = new IncomeSource
        {
            Id = data.Progress.IncomeSourceId,
            UserId = data.User.Id,
            Name = "Salary",
            Amount = 100m,
            CreditAccountId = data.Account.Id
        };
        data.Income.Add(item);
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupIncomeSourceAsync(
            new("Changed", 120m, Frequency.Monthly, ExpectedDayOfMonth: null, CreditAccountId: Guid.NewGuid())));
        Assert.Equal("Salary", item.Name);
        Assert.Equal(0, data.IncomeUpdates);
    }

    [Fact]
    public async Task InitialIncomeSetupStillAllowsAccountStepToRemainPending()
    {
        var data = new SetupData();
        data.Progress.CompletedSteps = SetupStepFlags.None;
        await data.Service.SaveSetupIncomeSourceAsync(new("Salary", 100m, Frequency.Monthly, ExpectedDayOfMonth: null));
        Assert.Null(Assert.Single(data.Income).CreditAccountId);
        Assert.False(data.Progress.IsResolved(SetupStep.Account));
        Assert.True(data.Progress.IsResolved(SetupStep.Income));
    }

    [Fact]
    public async Task RecurringExpenseSetupRetryPreservesPausedStateCurrencyAndAnchor()
    {
        var data = new SetupData();
        var item = data.ExistingExpense();
        item.IsActive = false;
        item.Currency = Currency.USD;
        data.User.PreferredCurrency = Currency.EUR;
        data.HasSkips = true;
        await data.Service.SaveSetupRecurringExpenseAsync(ExpenseInput(item) with { Name = "Renamed", Currency = null, StartDate = null });
        Assert.Equal("Renamed", item.Name);
        Assert.False(item.IsActive);
        Assert.Equal(Currency.USD, item.Currency);
        Assert.Equal(new DateOnly(2026, 1, 5), item.StartDate);
        Assert.Equal(data.Account.Id, item.AccountId);
    }

    [Theory]
    [InlineData("archived")]
    [InlineData("frequency")]
    [InlineData("interval")]
    [InlineData("day")]
    [InlineData("start")]
    [InlineData("end")]
    public async Task RecurringExpenseSetupRetryRejectsArchivedOrSkippedCadenceRewrite(string change)
    {
        var data = new SetupData();
        var item = data.ExistingExpense();
        item.IsArchived = change == "archived";
        data.HasSkips = change != "archived";
        var input = change switch
        {
            "frequency" => ExpenseInput(item) with { Frequency = Frequency.Yearly },
            "interval" => ExpenseInput(item) with { EveryNMonths = 2 },
            "day" => ExpenseInput(item) with { DueDayOfMonth = 6 },
            "start" => ExpenseInput(item) with { StartDate = new(2026, 1, 6) },
            "end" => ExpenseInput(item) with { EndDate = new(2026, 12, 31) },
            _ => ExpenseInput(item),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.Service.SaveSetupRecurringExpenseAsync(input));
        Assert.Equal(new DateOnly(2026, 1, 5), item.StartDate);
        Assert.Equal(1, item.EveryNMonths);
        Assert.Equal(0, data.ExpenseUpdates);
        Assert.Empty(data.Audits);
    }

    private static RecurringExpenseSetupDto ExpenseInput(RecurringExpense item) => new(item.Name, item.Category,
        item.Amount, item.Frequency, item.DueDayOfMonth, item.AccountId, item.Currency, item.EveryNMonths, item.StartDate, item.EndDate);
    private static LoanEmiSetupDto LoanInput(LoanEmi item) => new(item.Name, item.OutstandingAmount,
        item.EmiAmount, item.RemainingMonths, item.DueDayOfMonth, item.AnnualInterestRate, item.DebitAccountId,
        item.Currency, item.StartDate, item.EndDate);
    private static SubscriptionSetupDto SubscriptionInput(Subscription item) => new(item.Name, item.Category,
        item.Amount, item.BillingFrequency, item.NextBillingDate, item.IsEssential, item.DebitAccountId,
        item.Currency, item.EveryNMonths, item.StartDate, item.EndDate, item.TrialEndDate, item.IsAutoRenewing);

    private sealed class SetupData
    {
        public User User { get; } = new() { Id = Guid.NewGuid(), DisplayName = "Local" };
        public SetupProgress Progress { get; }
        public Account Account { get; }
        public List<IncomeSource> Income { get; } = [];
        public List<RecurringExpense> Expenses { get; } = [];
        public int AccountUpdates { get; private set; }
        public int IncomeUpdates { get; private set; }
        public int ExpenseUpdates { get; private set; }
        public List<LoanEmi> Loans { get; } = [];
        public List<Subscription> Subscriptions { get; } = [];
        public List<SubscriptionPriceChange> Prices { get; } = [];
        public List<SubscriptionLifecycleEvent> LifecycleEvents { get; } = [];
        public bool HasLoanEvents { get; set; }
        public bool HasRenewals { get; set; }
        public bool HasSkips { get; set; }
        public int LoanUpdates { get; private set; }
        public int SubscriptionUpdates { get; private set; }
        public int AlertWrites { get; private set; }
        public List<Goal> Goals { get; } = [];
        public List<GoalRevision> Revisions { get; } = [];
        public List<AuditLogEntry> Audits { get; } = [];
        public int UserUpdates { get; private set; }
        public int GoalUpdates { get; set; }
        public int CredentialVerifications { get; private set; }
        public PhaseOneSetupService Service { get; }

        public SetupData()
        {
            Progress = new SetupProgress { UserId = User.Id };
            Account = new Account { Id = Progress.AccountId, UserId = User.Id, Name = "Main" };
            Progress.MarkCompleted(SetupStep.Account, new ServiceTestDoubles.Clock().GetUtcNow().UtcDateTime);
            Service = new PhaseOneSetupService(
                ServiceTestDoubles.Proxy<IUserRepository>((method, _) => method switch
                {
                    "GetAsync" => Task.FromResult<User?>(User),
                    "UpdateAsync" => UpdateUser(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IIncomeSourceRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<IncomeSource>>(Income),
                    "AddAsync" => AddIncome((IncomeSource)args[0]!),
                    "UpdateAsync" => UpdateIncome(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IAccountRepository>((method, args) => method switch
                {
                    "GetActiveByUserIdAsync" or "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<Account>>([Account]),
                    "GetByIdAsync" => Task.FromResult((Guid)args[0]! == Account.Id ? Account : null),
                    "UpdateAsync" => UpdateAccount(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<ILoanEmiRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<LoanEmi>>(Loans),
                    "AddAsync" => AddLoan((LoanEmi)args[0]!),
                    "UpdateAsync" => UpdateLoan(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<ISubscriptionRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<Subscription>>(Subscriptions),
                    "AddAsync" => AddSubscription((Subscription)args[0]!),
                    "UpdateAsync" => UpdateSubscription(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IRecurringExpenseRepository>((method, _) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<RecurringExpense>>(Expenses),
                    "UpdateAsync" => UpdateExpense(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IGoalRepository>((method, args) => method switch
                {
                    "GetByIdAsync" => Task.FromResult(Goals.FirstOrDefault(goal => goal.Id == (Guid)args[0]!)),
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<Goal>>(Goals),
                    "AddAsync" => AddGoal((Goal)args[0]!),
                    "UpdateAsync" => UpdateGoal(),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IFinancialAlertRepository>((method, _) => method switch
                {
                    "AddAsync" or "UpsertAsync" => WriteAlert(),
                    "DismissByRelatedEntityAsync" => Task.CompletedTask,
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IAuditLogRepository>((method, args) => method is "AddAsync" or "AddIfMissingAsync"
                    ? AddAudit((AuditLogEntry)args[0]!) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<ISetupProgressRepository>((method, _) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<SetupProgress?>(Progress),
                    "UpdateAsync" => Task.CompletedTask,
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<IPinCredentialHasher>((method, _) => VerifyCredential(method)),
                new ServiceTestDoubles.UnitOfWork(),
                ServiceTestDoubles.Proxy<ISubscriptionHistoryRepository>((method, args) => method switch
                {
                    "GetPriceHistoryByUserIdAsync" => Task.FromResult<IReadOnlyList<SubscriptionPriceChange>>(Prices),
                    "GetLifecycleEventsByUserIdAsync" => Task.FromResult<IReadOnlyList<SubscriptionLifecycleEvent>>(LifecycleEvents),
                    "AddPriceChangeAsync" => AddPrice((SubscriptionPriceChange)args[0]!),
                    "AddLifecycleEventAsync" => AddLifecycleEvent((SubscriptionLifecycleEvent)args[0]!),
                    _ => throw new NotSupportedException(method),
                }),
                new ServiceTestDoubles.Clock(),
                ServiceTestDoubles.Proxy<IGoalRevisionRepository>((method, args) => method switch
                {
                    "GetByGoalIdAsync" => Task.FromResult<IReadOnlyList<GoalRevision>>(Revisions),
                    "AddAsync" => AddRevision((GoalRevision)args[0]!),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<ILoanEmiServicingEventRepository>((method, _) => method == "AnyForLoanAsync"
                    ? Task.FromResult(HasLoanEvents) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<ISubscriptionRenewalRepository>((method, _) => method == "AnyForSubscriptionAsync"
                    ? Task.FromResult(HasRenewals) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IRecurringOccurrenceSkipRepository>((method, _) => method == "AnyForScheduleAsync"
                    ? Task.FromResult(HasSkips) : throw new NotSupportedException(method)));
        }

        public LoanEmi ExistingLoan()
        {
            var item = new LoanEmi
            {
                Id = Progress.LoanEmiId,
                UserId = User.Id,
                DebitAccountId = Account.Id,
                Name = "Home",
                PrincipalAmount = 1_000m,
                OutstandingAmount = 800m,
                EmiAmount = 100m,
                OriginalTenureMonths = 12,
                RemainingMonths = 8,
                DueDayOfMonth = 5,
                StartDate = new(2026, 1, 5)
            };
            Loans.Add(item);
            return item;
        }
        public RecurringExpense ExistingExpense()
        {
            var item = new RecurringExpense
            {
                Id = Progress.RecurringExpenseId,
                UserId = User.Id,
                AccountId = Account.Id,
                Name = "Rent",
                Category = "rent",
                Amount = 100m,
                DueDayOfMonth = 5,
                StartDate = new(2026, 1, 5)
            };
            Expenses.Add(item);
            return item;
        }
        public Subscription ExistingSubscription()
        {
            var item = new Subscription
            {
                Id = Progress.SubscriptionId,
                UserId = User.Id,
                DebitAccountId = Account.Id,
                Name = "Music",
                Amount = 100m,
                StartDate = new(2026, 1, 1),
                NextBillingDate = new(2026, 1, 5)
            };
            Subscriptions.Add(item);
            return item;
        }
        private Task AddLoan(LoanEmi item) { Loans.Add(item); return Task.CompletedTask; }
        private Task AddIncome(IncomeSource item) { Income.Add(item); return Task.CompletedTask; }
        private Task UpdateAccount() { AccountUpdates++; return Task.CompletedTask; }
        private Task UpdateIncome() { IncomeUpdates++; return Task.CompletedTask; }
        private Task UpdateExpense() { ExpenseUpdates++; return Task.CompletedTask; }
        private Task UpdateLoan() { LoanUpdates++; return Task.CompletedTask; }
        private Task AddSubscription(Subscription item) { Subscriptions.Add(item); return Task.CompletedTask; }
        private Task UpdateSubscription() { SubscriptionUpdates++; return Task.CompletedTask; }
        private Task AddPrice(SubscriptionPriceChange item) { Prices.Add(item); return Task.CompletedTask; }
        private Task AddLifecycleEvent(SubscriptionLifecycleEvent item) { LifecycleEvents.Add(item); return Task.CompletedTask; }
        private Task WriteAlert() { AlertWrites++; return Task.CompletedTask; }
        private Task UpdateUser() { UserUpdates++; return Task.CompletedTask; }
        private Task UpdateGoal() { GoalUpdates++; return Task.CompletedTask; }
        private Task AddGoal(Goal goal) { Goals.Add(goal); return Task.CompletedTask; }
        private Task AddRevision(GoalRevision revision) { Revisions.Add(revision); return Task.CompletedTask; }
        private Task AddAudit(AuditLogEntry audit) { Audits.Add(audit); return Task.CompletedTask; }
        private object VerifyCredential(string method)
        {
            CredentialVerifications++;
            throw new InvalidOperationException($"Unexpected credential operation {method}.");
        }
    }
}
