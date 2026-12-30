using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class PhaseOneSetupServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly PhaseOneSetupService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly MutableTimeProvider _timeProvider = new(new DateTimeOffset(2026, 7, 17, 12, 0, 0, TimeSpan.Zero));

    public PhaseOneSetupServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User { Id = _userId, DisplayName = "Setup" });
        _context.SaveChanges();

        var phaseRepo = new PhaseOneRepository(_context, _timeProvider);
        var userRepo = new UserRepository(_context, _timeProvider);
        var accountRepo = new AccountRepository(_context, _timeProvider);
        var goalRepo = new GoalRepository(_context, _timeProvider);
        var setupProgressRepo = new SetupProgressRepository(_context);

        _service = new PhaseOneSetupService(
            userRepo,
            phaseRepo,
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalRepo,
            phaseRepo,
            phaseRepo,
            setupProgressRepo,
            new Argon2PinCredentialHasher(),
            new InlineUnitOfWork(),
            new SubscriptionHistoryRepository(_context),
            _timeProvider,
            new GoalRevisionRepository(_context));
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task SetPreferredLanguageAsync_NormalizesAndPersistsLanguageCode()
    {
        await _service.SetPreferredLanguageAsync("Hindi");

        var result = await _service.GetPreferredLanguageAsync();

        Assert.Equal("hi", result);
    }

    [Fact]
    public async Task GetStartupPreferencesAsync_ReturnsThemeLanguageAndSecuritySnapshot()
    {
        var user = _context.Users.Single();
        user.ThemePreference = ThemePreference.Dark;
        user.PreferredLanguage = "ta";
        user.IsPinEnabled = true;
        user.IsBiometricEnabled = true;
        user.PinHash = "credential";
        _context.SaveChanges();

        var result = await _service.GetStartupPreferencesAsync();

        Assert.Equal(ThemePreference.Dark, result.ThemePreference);
        Assert.Equal("ta", result.LanguageCode);
        Assert.Equal(new(true, true, true), result.SecuritySettings);
    }

    [Fact]
    public async Task QuickStart_FourDecisionsPersistWithoutCreatingFinancialRecords()
    {
        var initial = await _service.GetQuickStartProgressAsync();
        Assert.Equal(SetupState.NotStarted, initial.State);
        Assert.Equal((int)QuickStartStep.BaseCurrency, initial.ResumeStepIndex);

        await _service.SaveQuickStartCurrencyAsync(Currency.EUR);
        var afterCurrency = await _service.GetQuickStartProgressAsync();
        Assert.Equal(Currency.EUR, afterCurrency.BaseCurrency);
        Assert.Equal((int)QuickStartStep.StartMethod, afterCurrency.ResumeStepIndex);

        await _service.SaveQuickStartMethodAsync(QuickStartMethod.Empty);
        Assert.Equal(
            (int)QuickStartStep.AppLock,
            (await _service.GetQuickStartProgressAsync()).ResumeStepIndex);

        await _service.SaveQuickStartLockAsync(false, null, false);
        Assert.Equal(
            (int)QuickStartStep.Home,
            (await _service.GetQuickStartProgressAsync()).ResumeStepIndex);

        await _service.CompleteQuickStartAsync();
        await _service.CompleteQuickStartAsync();

        var completed = await _service.GetQuickStartProgressAsync();
        Assert.Equal(SetupState.Completed, completed.State);
        Assert.Equal(QuickStartStepFlags.All, completed.CompletedSteps);
        Assert.Equal(QuickStartMethod.Empty, completed.StartMethod);
        Assert.True(_context.Users.Single().HasCompletedSetup);
        Assert.Empty(_context.Accounts);
        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.IncomeSources);
        Assert.Empty(_context.RecurringExpenses);
        Assert.Empty(_context.LoanEmis);
        Assert.Empty(_context.Subscriptions);
        Assert.Empty(_context.Goals);
        Assert.Single(_context.AuditLogEntries.Where(item => item.Action == "QuickStartCompleted"));
    }

    [Fact]
    public async Task QuickStart_EnforcesDecisionOrderAndUserSelectableMethods()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveQuickStartMethodAsync(QuickStartMethod.Import));

        await _service.SaveQuickStartCurrencyAsync(Currency.INR);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveQuickStartMethodAsync(QuickStartMethod.ExistingLocalData));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveQuickStartLockAsync(false, null, false));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CompleteQuickStartAsync());
    }

    [Fact]
    public async Task QuickStart_AppLockStoresArgon2CredentialAndNeverReturnsPin()
    {
        await _service.SaveQuickStartCurrencyAsync(Currency.INR);
        await _service.SaveQuickStartMethodAsync(QuickStartMethod.Restore);
        await _service.SaveQuickStartLockAsync(true, "4826", false);

        var user = _context.Users.Single();
        Assert.StartsWith("argon2id$v=19$m=19456,t=2,p=1$", user.PinHash);
        Assert.DoesNotContain("4826", user.PinHash!, StringComparison.Ordinal);
        var progress = await _service.GetQuickStartProgressAsync();
        Assert.True(progress.SecuritySettings.IsPinEnabled);
        Assert.True(progress.SecuritySettings.HasPin);
    }

    [Fact]
    public async Task LocalNotificationPreference_IsOptInPersistedAndAudited()
    {
        Assert.False(await _service.GetLocalNotificationsEnabledAsync());

        await _service.SetLocalNotificationsEnabledAsync(true);
        await _service.SetLocalNotificationsEnabledAsync(true);

        Assert.True(await _service.GetLocalNotificationsEnabledAsync());
        Assert.True(_context.Users.Single().AreLocalNotificationsEnabled);
        Assert.Single(_context.AuditLogEntries.Where(
            entry => entry.Action == "LocalNotificationsEnabled"));

        await _service.SetLocalNotificationsEnabledAsync(false);

        Assert.False(await _service.GetLocalNotificationsEnabledAsync());
        Assert.False(_context.Users.Single().AreLocalNotificationsEnabled);
        Assert.Single(_context.AuditLogEntries.Where(
            entry => entry.Action == "LocalNotificationsDisabled"));
    }

    [Fact]
    public async Task LocalNotificationPreference_DisablingWithoutProfileIsIdempotent()
    {
        _context.Users.RemoveRange(_context.Users);
        await _context.SaveChangesAsync();

        await _service.SetLocalNotificationsEnabledAsync(false);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SetLocalNotificationsEnabledAsync(true));
        Assert.Empty(_context.AuditLogEntries);
    }

    [Fact]
    public async Task SetPinLockAsync_StoresSaltedArgon2idCredentialAndVerifiesPin()
    {
        await _service.SetPinLockAsync(true, "4826", false);

        var user = _context.Users.Single();
        Assert.StartsWith("argon2id$v=19$m=19456,t=2,p=1$", user.PinHash);
        Assert.DoesNotContain("4826", user.PinHash!, StringComparison.Ordinal);

        var result = await _service.VerifyPinAsync("4826");

        Assert.True(result.Succeeded);
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Null(user.PinLockedUntilUtc);
    }

    [Fact]
    public async Task VerifyPinAsync_PersistsDelayAndRejectsImmediateCorrectRetry()
    {
        await _service.SetPinLockAsync(true, "4826", false);

        var failed = await _service.VerifyPinAsync("1111");
        var blocked = await _service.VerifyPinAsync("4826");

        Assert.False(failed.Succeeded);
        Assert.True(failed.IsLockedOut);
        Assert.Equal(1, failed.RetryAfterSeconds);
        Assert.False(blocked.Succeeded);
        Assert.True(blocked.IsLockedOut);

        var user = _context.Users.Single();
        Assert.Equal(1, user.FailedPinAttempts);
        Assert.Equal(_timeProvider.GetUtcNow().UtcDateTime.AddSeconds(1), user.PinLockedUntilUtc);
    }

    [Fact]
    public async Task VerifyPinAsync_UsesProgressiveDelaysAndResetsAfterSuccess()
    {
        await _service.SetPinLockAsync(true, "4826", false);
        var expectedDelays = new[] { 1, 2, 5, 15, 60 };

        for (var index = 0; index < expectedDelays.Length; index++)
        {
            var result = await _service.VerifyPinAsync("1111");
            Assert.Equal(expectedDelays[index], result.RetryAfterSeconds);
            Assert.Equal(index + 1, result.FailedAttempts);
            _timeProvider.Advance(TimeSpan.FromSeconds(expectedDelays[index]));
        }

        var success = await _service.VerifyPinAsync("4826");
        var user = _context.Users.Single();

        Assert.True(success.Succeeded);
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Null(user.LastFailedPinAttemptUtc);
        Assert.Null(user.PinLockedUntilUtc);
    }

    [Fact]
    public async Task VerifyPinAsync_UpgradesLegacySha256CredentialAfterSuccessfulUnlock()
    {
        var user = _context.Users.Single();
        user.IsPinEnabled = true;
        user.PinHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("4826")));
        _context.SaveChanges();

        var result = await _service.VerifyPinAsync("4826");

        Assert.True(result.Succeeded);
        Assert.True(result.CredentialUpgraded);
        Assert.StartsWith("argon2id$v=19$", user.PinHash);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12ab")]
    public async Task SetPinLockAsync_RejectsInvalidPinFormat(string pin)
    {
        var action = () => _service.SetPinLockAsync(true, pin, false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(action);
        Assert.Equal("PIN must contain 4 to 8 digits.", exception.Message);
    }

    [Fact]
    public async Task SetupSteps_AreIdempotentAssignedAndResumable()
    {
        await _service.SaveProfileAsync(new("Household", "en", false, null, false));
        Assert.Equal((int)SetupStep.Income, (await _service.GetProgressAsync()).ResumeStepIndex);

        var income = new IncomeSourceSetupDto(
            "Salary",
            80_000m,
            Frequency.Monthly,
            1,
            GrossAmount: 100_000m,
            TaxWithheldAmount: 15_000m);
        await _service.SaveSetupIncomeSourceAsync(income);
        await _service.SaveSetupIncomeSourceAsync(income with { Amount = 82_000m });
        Assert.Equal((int)SetupStep.Account, (await _service.GetProgressAsync()).ResumeStepIndex);
        Assert.Single(_context.IncomeSources);
        Assert.Equal(82_000m, _context.IncomeSources.Single().Amount);
        Assert.Equal(100_000m, _context.IncomeSources.Single().GrossAmount);
        Assert.Equal(15_000m, _context.IncomeSources.Single().TaxWithheldAmount);
        Assert.Equal(100_000m, (await _service.GetProgressAsync()).Income?.GrossAmount);

        var account = new AccountSetupDto("Bank", AccountType.Savings, 10_000m);
        await _service.SaveSetupAccountAsync(account);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveSetupAccountAsync(account with { InitialBalance = 12_000m }));
        await _service.SaveSetupAccountAsync(account with { Name = "Bank updated" });
        Assert.Equal((int)SetupStep.RecurringExpense, (await _service.GetProgressAsync()).ResumeStepIndex);
        Assert.Single(_context.Accounts);
        Assert.Equal("Bank updated", _context.Accounts.Single().Name);
        Assert.Equal(10_000m, _context.Accounts.Single().InitialBalance);
        Assert.Equal(_context.Accounts.Single().Id, _context.IncomeSources.Single().CreditAccountId);
        var openingBalance = Assert.Single(
            _context.Transactions,
            transaction => transaction.IsOpeningBalance);
        Assert.Equal(10_000m, openingBalance.Amount);
        Assert.Equal(TransactionType.Income, openingBalance.TransactionType);
        Assert.Single(openingBalance.LedgerEntries);
        Assert.Equal(
            10_000m,
            await new AccountRepository(_context, _timeProvider)
                .GetCurrentBalanceAsync(_context.Accounts.Single().Id));

        var expense = new RecurringExpenseSetupDto("Rent", "rent", 20_000m, Frequency.Monthly, 5);
        await _service.SaveSetupRecurringExpenseAsync(expense);
        await _service.SaveSetupRecurringExpenseAsync(expense with { Amount = 21_000m });
        Assert.Single(_context.RecurringExpenses);
        Assert.Equal(_context.Accounts.Single().Id, _context.RecurringExpenses.Single().AccountId);

        var emi = new LoanEmiSetupDto("Loan", 500_000m, 12_000m, 48, 7, 8.5m);
        await _service.SaveSetupLoanEmiAsync(emi);
        await _service.SaveSetupLoanEmiAsync(emi with { EmiAmount = 12_500m });
        Assert.Single(_context.LoanEmis);
        Assert.Equal(_context.Accounts.Single().Id, _context.LoanEmis.Single().DebitAccountId);

        var subscription = new SubscriptionSetupDto(
            "Phone",
            "Utilities",
            500m,
            Frequency.Monthly,
            new DateOnly(2026, 8, 1),
            true,
            StartDate: new DateOnly(2026, 7, 1),
            TrialEndDate: new DateOnly(2026, 7, 31),
            IsAutoRenewing: false);
        await _service.SaveSetupSubscriptionAsync(subscription);
        await _service.SaveSetupSubscriptionAsync(subscription with
        {
            Amount = 550m,
            PriceChangeEffectiveDate = new DateOnly(2026, 7, 17),
            PriceChangeReason = "Setup price correction",
        });
        Assert.Single(_context.Subscriptions);
        Assert.Equal(_context.Accounts.Single().Id, _context.Subscriptions.Single().DebitAccountId);
        Assert.False(_context.Subscriptions.Single().IsAutoRenewing);
        Assert.Collection(
            _context.SubscriptionPriceChanges.OrderBy(item => item.RecordedAtUtc).ToList(),
            initial => Assert.True(initial.IsInitial),
            change =>
            {
                Assert.Equal(500m, change.PreviousAmount);
                Assert.Equal(550m, change.NewAmount);
                Assert.Equal("Setup price correction", change.Reason);
            });
        Assert.Contains(
            _context.SubscriptionLifecycleEvents,
            item => item.EventType == SubscriptionLifecycleEventType.TrialConfigured);

        var goal = new GoalSetupDto("Reserve", 100_000m, 10_000m, new DateOnly(2027, 7, 17));
        await _service.SaveSetupGoalAsync(goal);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveSetupGoalAsync(goal with { SavedAmount = 12_000m }));
        await _service.SaveSetupGoalAsync(goal with { TargetAmount = 120_000m });
        Assert.Single(_context.Goals);
        Assert.Equal(10_000m, _context.Goals.Single().ManualSavedAmount);
        Assert.Equal(10_000m, _context.Goals.Single().SavedAmount);
        Assert.Equal(120_000m, _context.Goals.Single().TargetAmount);

        var beforeComplete = await _service.GetProgressAsync();
        Assert.Equal((int)SetupStep.HealthPreview, beforeComplete.ResumeStepIndex);
        Assert.Equal(SetupState.InProgress, beforeComplete.State);
        Assert.Equal(2, _context.FinancialAlerts.Count());

        await _service.MarkSetupCompleteAsync();
        await _service.MarkSetupCompleteAsync();

        var completed = await _service.GetProgressAsync();
        Assert.Equal(SetupState.Completed, completed.State);
        Assert.Equal(SetupStepFlags.All, completed.CompletedSteps);
        Assert.True(_context.Users.Single().HasCompletedSetup);
        Assert.Single(_context.AuditLogEntries.Where(entry => entry.Action == "SetupCompleted"));
    }

    [Fact]
    public async Task SaveSetupIncomeSourceAsync_OneTimeIncomeUsesZeroIntervalAndLocalDate()
    {
        await _service.SaveSetupIncomeSourceAsync(new(
            "Freelance project",
            45_000m,
            Frequency.OneTime,
            null));

        var income = Assert.Single(_context.IncomeSources);
        Assert.Equal(Frequency.OneTime, income.Frequency);
        Assert.Equal(0, income.EveryNMonths);
        Assert.Equal(new DateOnly(2026, 7, 17), income.StartDate);
    }

    [Fact]
    public async Task SaveSetupGoalAsync_PreservesOverfundingAndImmutableCurrencyAcrossEdits()
    {
        await _service.SaveSetupGoalAsync(new GoalSetupDto(
            "Reserve",
            1_000m,
            1_200m,
            new DateOnly(2027, 7, 17)));

        var created = _context.Goals.Single();
        Assert.Equal(1_200m, created.ManualSavedAmount);
        Assert.Equal(1_200m, created.SavedAmount);
        Assert.True(created.IsCompleted);
        Assert.Equal(Currency.INR, created.Currency);

        var user = _context.Users.Single();
        user.PreferredCurrency = Currency.USD;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SaveSetupGoalAsync(new GoalSetupDto(
            "Reserve updated",
            1_500m,
            1_300m,
            new DateOnly(2028, 7, 17))));
        await _service.SaveSetupGoalAsync(new GoalSetupDto(
            "Reserve",
            1_500m,
            1_200m,
            new DateOnly(2028, 7, 17)));

        var updated = _context.Goals.Single();
        Assert.Equal(Currency.INR, updated.Currency);
        Assert.Equal("Reserve", updated.Name);
        Assert.Equal(1_200m, updated.ManualSavedAmount);
        Assert.Equal(1_200m, updated.SavedAmount);
        Assert.False(updated.IsCompleted);
        Assert.Equal(2, _context.GoalRevisions.Count());
        Assert.All(_context.GoalRevisions, revision => Assert.Equal(Currency.INR, revision.Currency));
    }

    [Fact]
    public async Task SaveSetupIncomeSourceAsync_RejectsRecurrenceIntervalForOneTimeIncome()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveSetupIncomeSourceAsync(new(
                "Freelance project",
                45_000m,
                Frequency.OneTime,
                null,
                EveryNMonths: 1)));

        Assert.Contains("cannot have a recurrence interval", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FeatureIds.Income)]
    [InlineData(FeatureIds.RecurringExpenses)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.Subscriptions)]
    public async Task PostSetupCashMovingItem_WithoutExplicitAccount_DefaultsToActiveAccount(string featureId)
    {
        await _service.AddAccountAsync(new("Primary", AccountType.Savings, 1_000m));
        var accountId = _context.Accounts.Single().Id;

        await AddCashMovingItemAsync(featureId, null);

        var assignedAccountId = featureId switch
        {
            FeatureIds.Income => _context.IncomeSources.Single().CreditAccountId,
            FeatureIds.RecurringExpenses => _context.RecurringExpenses.Single().AccountId,
            FeatureIds.Emis => _context.LoanEmis.Single().DebitAccountId,
            FeatureIds.Subscriptions => _context.Subscriptions.Single().DebitAccountId,
            _ => throw new InvalidOperationException($"Unsupported test feature {featureId}."),
        };
        Assert.Equal(accountId, assignedAccountId);
    }

    [Theory]
    [InlineData(FeatureIds.Income)]
    [InlineData(FeatureIds.RecurringExpenses)]
    [InlineData(FeatureIds.Emis)]
    [InlineData(FeatureIds.Subscriptions)]
    public async Task PostSetupCashMovingItem_WithoutAnyActiveAccount_IsRejected(string featureId)
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AddCashMovingItemAsync(featureId, null));

        Assert.Contains("active account", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PostSetupCashMovingItem_WithForeignOrArchivedAccount_IsRejected()
    {
        var foreignUserId = Guid.NewGuid();
        var foreignAccountId = Guid.NewGuid();
        var archivedAccountId = Guid.NewGuid();
        _context.Users.Add(new User { Id = foreignUserId, DisplayName = "Other profile" });
        _context.Accounts.AddRange(
            new Account
            {
                Id = foreignAccountId,
                UserId = foreignUserId,
                Name = "Other account",
                AccountType = AccountType.Savings,
            },
            new Account
            {
                Id = archivedAccountId,
                UserId = _userId,
                Name = "Archived account",
                AccountType = AccountType.Savings,
                IsArchived = true,
            });
        await _context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AddCashMovingItemAsync(FeatureIds.Income, foreignAccountId));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AddCashMovingItemAsync(FeatureIds.RecurringExpenses, archivedAccountId));

        Assert.Empty(_context.IncomeSources);
        Assert.Empty(_context.RecurringExpenses);
    }

    [Theory]
    [InlineData("xx")]
    [InlineData("unsupported")]
    public async Task SaveProfileAsync_RejectsUnsupportedLanguage(string language)
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveProfileAsync(new("Household", language, false, null, false)));

        Assert.Contains("supported language", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetupDataSteps_RejectUnsupportedCurrencyValues()
    {
        var unsupported = (Currency)999;
        Func<Task>[] actions =
        [
            () => _service.SaveSetupIncomeSourceAsync(
                new("Income", 1_000m, Frequency.Monthly, 1, Currency: unsupported)),
            () => _service.SaveSetupRecurringExpenseAsync(
                new("Expense", "household", 500m, Frequency.Monthly, 1, Currency: unsupported)),
            () => _service.SaveSetupLoanEmiAsync(
                new("Loan", 10_000m, 1_000m, 10, 1, 5m, Currency: unsupported)),
            () => _service.SaveSetupSubscriptionAsync(
                new("Service", "Utilities", 100m, Frequency.Monthly, new(2026, 8, 1), true, Currency: unsupported)),
        ];

        foreach (var action in actions)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(action);
            Assert.Contains("supported currency", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task SkippedOptionalSteps_PersistAndAllowEmptyCompletion()
    {
        await _service.SaveProfileAsync(new("Household", "en", false, null, false));
        foreach (var step in Enum.GetValues<SetupStep>().Where(step => step is not SetupStep.Profile and not SetupStep.HealthPreview))
            await _service.SkipSetupStepAsync(step);

        var beforeComplete = await _service.GetProgressAsync();
        Assert.Equal(SetupStepFlags.Profile, beforeComplete.CompletedSteps);
        Assert.Equal(
            SetupStepFlags.Income |
            SetupStepFlags.Account |
            SetupStepFlags.RecurringExpense |
            SetupStepFlags.LoanEmi |
            SetupStepFlags.Subscription |
            SetupStepFlags.Goal,
            beforeComplete.SkippedSteps);

        await _service.MarkSetupCompleteAsync();

        var status = await _service.GetStatusAsync();
        Assert.False(status.NeedsSetup);
        Assert.Equal(SetupState.Completed, status.SetupState);
        Assert.Empty(_context.IncomeSources);
        Assert.Empty(_context.Accounts);
    }

    [Fact]
    public async Task GetProgressAsync_AdoptsLegacyPartialRecordsWithoutDuplicatingThem()
    {
        var incomeId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = incomeId,
            UserId = _userId,
            Name = "Legacy income",
            Amount = 50_000m,
            Frequency = Frequency.Monthly,
        });
        _context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = _userId,
            Name = "Legacy account",
            AccountType = AccountType.Savings,
        });
        await _context.SaveChangesAsync();

        var progress = await _service.GetProgressAsync();

        Assert.Equal(
            SetupStepFlags.Profile | SetupStepFlags.Income | SetupStepFlags.Account,
            progress.CompletedSteps);
        Assert.Equal((int)SetupStep.RecurringExpense, progress.ResumeStepIndex);
        Assert.Equal("Legacy income", progress.Income?.Name);
        Assert.Equal("Legacy account", progress.Account?.Name);

        await _service.SaveSetupIncomeSourceAsync(new("Legacy income", 55_000m, Frequency.Monthly, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveSetupAccountAsync(new("Legacy account", AccountType.Savings, 1_000m)));
        await _service.SaveSetupAccountAsync(new("Legacy account updated", AccountType.Savings, 0m));

        Assert.Single(_context.IncomeSources);
        Assert.Single(_context.Accounts);
        Assert.Equal(incomeId, _context.IncomeSources.Single().Id);
        Assert.Equal(accountId, _context.Accounts.Single().Id);
        Assert.Equal("Legacy account updated", _context.Accounts.Single().Name);
        Assert.Equal(0m, _context.Accounts.Single().InitialBalance);
        Assert.Empty(_context.Transactions);
    }

    [Theory]
    [InlineData(0, "Net amount credited must be between")]
    [InlineData(1000000000000, "Net amount credited must be between")]
    public async Task SaveSetupIncomeSourceAsync_RejectsOutOfRangeMoney(
        decimal amount,
        string expectedMessage)
    {
        await _service.SaveProfileAsync(new("Household", "en", false, null, false));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.SaveSetupIncomeSourceAsync(new("Income", amount, Frequency.Monthly, 1)));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private Task AddCashMovingItemAsync(string featureId, Guid? accountId) => featureId switch
    {
        FeatureIds.Income => _service.AddIncomeSourceAsync(
            new("Income", 1_000m, Frequency.Monthly, 1, CreditAccountId: accountId)),
        FeatureIds.RecurringExpenses => _service.AddRecurringExpenseAsync(
            new("Expense", "household", 500m, Frequency.Monthly, 1, DebitAccountId: accountId)),
        FeatureIds.Emis => _service.AddLoanEmiAsync(
            new("Loan", 10_000m, 1_000m, 10, 1, 5m, DebitAccountId: accountId)),
        FeatureIds.Subscriptions => _service.AddSubscriptionAsync(
            new(
                "Service",
                "Utilities",
                100m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                true,
                DebitAccountId: accountId)),
        _ => throw new InvalidOperationException($"Unsupported test feature {featureId}."),
    };

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }

    private sealed class InlineUnitOfWork : IUnitOfWork
    {
        public Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
            => operation(ct);
    }
}
