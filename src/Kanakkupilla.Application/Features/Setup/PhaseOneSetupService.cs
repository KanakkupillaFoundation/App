using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

public sealed class PhaseOneSetupService : IPhaseOneSetupService
{
    private const decimal MaximumMoneyAmount = 999_999_999_999.99m;
    private const int MaximumNameLength = 100;
    private const int MaximumCategoryLength = 80;
    private const int MaximumTenureMonths = 1_200;
    private readonly IUserRepository _users;
    private readonly IIncomeSourceRepository _incomeSources;
    private readonly IAccountRepository _accounts;
    private readonly ILoanEmiRepository _loanEmis;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly ISubscriptionHistoryRepository _subscriptionHistory;
    private readonly IRecurringExpenseRepository _recurringExpenses;
    private readonly IGoalRepository _goals;
    private readonly IGoalRevisionRepository _goalRevisions;
    private readonly ILoanEmiServicingEventRepository? _loanEmiEvents;
    private readonly ISubscriptionRenewalRepository? _subscriptionRenewals;
    private readonly IRecurringOccurrenceSkipRepository? _occurrenceSkips;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IAuditLogRepository _auditLog;
    private readonly ISetupProgressRepository _setupProgress;
    private readonly IPinCredentialHasher _pinCredentialHasher;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    private static readonly TimeSpan PinFailureResetWindow = TimeSpan.FromHours(24);

    public PhaseOneSetupService(
        IUserRepository users,
        IIncomeSourceRepository incomeSources,
        IAccountRepository accounts,
        ILoanEmiRepository loanEmis,
        ISubscriptionRepository subscriptions,
        IRecurringExpenseRepository recurringExpenses,
        IGoalRepository goals,
        IFinancialAlertRepository alerts,
        IAuditLogRepository auditLog,
        ISetupProgressRepository setupProgress,
        IPinCredentialHasher pinCredentialHasher,
        IUnitOfWork unitOfWork,
        ISubscriptionHistoryRepository subscriptionHistory,
        TimeProvider timeProvider,
        IGoalRevisionRepository goalRevisions,
        ILoanEmiServicingEventRepository? loanEmiEvents = null,
        ISubscriptionRenewalRepository? subscriptionRenewals = null,
        IRecurringOccurrenceSkipRepository? occurrenceSkips = null)
    {
        _users = users;
        _incomeSources = incomeSources;
        _accounts = accounts;
        _loanEmis = loanEmis;
        _subscriptions = subscriptions;
        _recurringExpenses = recurringExpenses;
        _goals = goals;
        _goalRevisions = goalRevisions;
        _alerts = alerts;
        _auditLog = auditLog;
        _setupProgress = setupProgress;
        _pinCredentialHasher = pinCredentialHasher;
        _unitOfWork = unitOfWork;
        _subscriptionHistory = subscriptionHistory;
        _timeProvider = timeProvider;
        _loanEmiEvents = loanEmiEvents;
        _subscriptionRenewals = subscriptionRenewals;
        _occurrenceSkips = occurrenceSkips;
    }

    public async Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
            return new PhaseOneSetupStatusDto(false, false, 0, 0, 0, 0, 0, 0);

        var progress = await _setupProgress.GetByUserIdAsync(user.Id, ct);

        var incomes = await _incomeSources.GetByUserIdAsync(user.Id, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(user.Id, ct);
        var emis = await _loanEmis.GetByUserIdAsync(user.Id, ct);
        var subscriptions = await _subscriptions.GetByUserIdAsync(user.Id, ct);
        var recurring = await _recurringExpenses.GetByUserIdAsync(user.Id, ct);
        var goals = await _goals.GetByUserIdAsync(user.Id, ct);

        return new PhaseOneSetupStatusDto(
            true,
            user.HasCompletedSetup,
            incomes.Count(i => i.IsActive),
            accounts.Count,
            emis.Count(e => e.IsActive && !e.IsArchived),
            subscriptions.Count(s => s.IsActive && !s.IsArchived),
            recurring.Count(e => e.IsActive && !e.IsArchived),
            goals.Count(g => !g.IsArchived),
            progress?.QuickStartState ?? (user.HasCompletedSetup ? SetupState.Completed : SetupState.NotStarted));
    }

    public async Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
            return EmptyQuickStartProgress();

        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        return MapQuickStartProgress(user, progress);
    }

    public Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(innerCt => SaveQuickStartCurrencyCoreAsync(currency, innerCt), ct);

    private async Task SaveQuickStartCurrencyCoreAsync(Currency currency, CancellationToken ct)
    {
        if (!Enum.IsDefined(currency))
            throw new InvalidOperationException("Select a supported base currency.");

        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                PreferredCurrency = currency,
                CreatedAtUtc = UtcNow(),
                LastModifiedAtUtc = UtcNow(),
            };
            await _users.AddAsync(user, ct);
        }
        else if (user.PreferredCurrency != currency)
        {
            user.PreferredCurrency = currency;
            user.LastModifiedAtUtc = UtcNow();
            await _users.UpdateAsync(user, ct);
        }

        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        progress.MarkQuickStartCompleted(QuickStartStep.BaseCurrency, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
        await AddSetupAuditAsync(
            user.Id,
            "QuickStartCurrencySaved",
            nameof(User),
            user.Id,
            $"Quick start base currency set to {currency}.",
            ct);
    }

    public Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(innerCt => SaveQuickStartMethodCoreAsync(method, innerCt), ct);

    private async Task SaveQuickStartMethodCoreAsync(QuickStartMethod method, CancellationToken ct)
    {
        if (method is not (QuickStartMethod.Empty or QuickStartMethod.Import or QuickStartMethod.Restore))
            throw new InvalidOperationException("Choose whether to start empty, import a statement, or restore a backup.");

        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        RequireQuickStartStep(progress, QuickStartStep.BaseCurrency);

        progress.QuickStartMethod = method;
        progress.MarkQuickStartCompleted(QuickStartStep.StartMethod, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
        await AddSetupAuditAsync(
            user.Id,
            "QuickStartMethodSaved",
            nameof(SetupProgress),
            user.Id,
            $"Quick start method set to {method}.",
            ct);
    }

    public Task SaveQuickStartLockAsync(
        bool enabled,
        string? pin,
        bool enableBiometric,
        CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveQuickStartLockCoreAsync(enabled, pin, enableBiometric, innerCt),
            ct);

    private async Task SaveQuickStartLockCoreAsync(
        bool enabled,
        string? pin,
        bool enableBiometric,
        CancellationToken ct)
    {
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        RequireQuickStartStep(progress, QuickStartStep.StartMethod);

        if (!enabled)
        {
            user.IsPinEnabled = false;
            user.IsBiometricEnabled = false;
            user.PinHash = null;
            ResetPinFailures(user);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(pin) && string.IsNullOrWhiteSpace(user.PinHash))
                throw new InvalidOperationException("Enter a PIN before enabling local app lock.");

            user.IsPinEnabled = true;
            user.IsBiometricEnabled = enableBiometric;
            if (!string.IsNullOrWhiteSpace(pin))
            {
                ValidatePin(pin.Trim());
                user.PinHash = await _pinCredentialHasher.HashAsync(pin.Trim(), ct);
                ResetPinFailures(user);
            }
        }

        user.LastModifiedAtUtc = UtcNow();
        await _users.UpdateAsync(user, ct);
        progress.MarkQuickStartCompleted(QuickStartStep.AppLock, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
        await AddSetupAuditAsync(
            user.Id,
            "QuickStartLockSaved",
            nameof(User),
            user.Id,
            enabled ? "Optional local app lock enabled during quick start." : "Optional local app lock declined during quick start.",
            ct);
    }

    public Task CompleteQuickStartAsync(CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(CompleteQuickStartCoreAsync, ct);

    private async Task CompleteQuickStartCoreAsync(CancellationToken ct)
    {
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        if (progress.QuickStartState == SetupState.Completed)
            return;

        RequireQuickStartStep(progress, QuickStartStep.AppLock);

        progress.MarkQuickStartCompleted(QuickStartStep.Home, UtcNow());
        progress.CompleteQuickStart(UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);

        if (!user.HasCompletedSetup)
        {
            user.HasCompletedSetup = true;
            user.LastModifiedAtUtc = UtcNow();
            await _users.UpdateAsync(user, ct);
        }

        await AddSetupAuditAsync(
            user.Id,
            "QuickStartCompleted",
            nameof(User),
            user.Id,
            "Four-decision local quick start completed.",
            ct);
    }

    public async Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
            return EmptySetupProgress();

        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);

        var incomes = await _incomeSources.GetByUserIdAsync(user.Id, ct);
        var accounts = await _accounts.GetByUserIdAsync(user.Id, ct);
        var recurringExpenses = await _recurringExpenses.GetByUserIdAsync(user.Id, ct);
        var loanEmis = await _loanEmis.GetByUserIdAsync(user.Id, ct);
        var subscriptions = await _subscriptions.GetByUserIdAsync(user.Id, ct);
        var goals = await _goals.GetByUserIdAsync(user.Id, ct);

        var income = incomes.FirstOrDefault(item => item.Id == progress.IncomeSourceId);
        var account = accounts.FirstOrDefault(item => item.Id == progress.AccountId);
        var expense = recurringExpenses.FirstOrDefault(item => item.Id == progress.RecurringExpenseId);
        var emi = loanEmis.FirstOrDefault(item => item.Id == progress.LoanEmiId);
        var subscription = subscriptions.FirstOrDefault(item => item.Id == progress.SubscriptionId);
        var goal = goals.FirstOrDefault(item => item.Id == progress.GoalId);

        return new SetupProgressDto(
            progress.SchemaVersion,
            progress.State,
            progress.CompletedSteps,
            progress.SkippedSteps,
            GetResumeStepIndex(progress),
            progress.IsResolved(SetupStep.Profile)
                ? new LocalProfileSetupDto(
                    user.DisplayName,
                    user.PreferredLanguage,
                    user.IsPinEnabled,
                    null,
                    user.IsBiometricEnabled)
                : null,
            income is null
                ? null
                : new IncomeSourceSetupDto(
                    income.Name,
                    income.Amount,
                    income.Frequency,
                    income.ExpectedDayOfMonth,
                    income.OwnerId,
                    income.CreditAccountId,
                    income.Currency,
                    income.EveryNMonths,
                    income.StartDate,
                    income.EndDate,
                    income.GrossAmount,
                    income.TaxWithheldAmount),
            account is null
                ? null
                : new AccountSetupDto(account.Name, account.AccountType, account.InitialBalance, account.OwnerId),
            expense is null
                ? null
                : new RecurringExpenseSetupDto(
                    expense.Name,
                    expense.Category,
                    expense.Amount,
                    expense.Frequency,
                    expense.DueDayOfMonth,
                    expense.AccountId,
                    expense.Currency,
                    expense.EveryNMonths,
                    expense.StartDate,
                    expense.EndDate),
            emi is null
                ? null
                : new LoanEmiSetupDto(
                    emi.Name,
                    emi.OutstandingAmount,
                    emi.EmiAmount,
                    emi.RemainingMonths,
                    emi.DueDayOfMonth,
                    emi.AnnualInterestRate,
                    emi.DebitAccountId,
                    emi.Currency,
                    emi.StartDate,
                    emi.EndDate),
            subscription is null
                ? null
                : new SubscriptionSetupDto(
                    subscription.Name,
                    subscription.Category,
                    subscription.Amount,
                    subscription.BillingFrequency,
                    subscription.NextBillingDate,
                    subscription.IsEssential,
                    subscription.DebitAccountId,
                    subscription.Currency,
                    subscription.EveryNMonths,
                    subscription.StartDate,
                    subscription.EndDate,
                    TrialEndDate: subscription.TrialEndDate,
                    IsAutoRenewing: subscription.IsAutoRenewing),
            goal is null
                ? null
                : new GoalSetupDto(goal.Name, goal.TargetAmount, goal.ManualSavedAmount, goal.TargetDate));
    }

    public Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveProfileCoreAsync(profile, innerCt),
            ct);

    private async Task SaveProfileCoreAsync(LocalProfileSetupDto profile, CancellationToken ct)
    {
        ValidateRequiredText(profile.DisplayName, "household name", MaximumNameLength);

        var language = string.IsNullOrWhiteSpace(profile.PreferredLanguage)
            ? "en"
            : NormalizeLanguage(profile.PreferredLanguage);
        var user = await _users.GetAsync(ct);

        if (profile.EnablePin && string.IsNullOrWhiteSpace(profile.Pin) && string.IsNullOrWhiteSpace(user?.PinHash))
            throw new InvalidOperationException("Enter a PIN before enabling local app lock.");

        if (user is null)
        {
            user = new User { Id = Guid.NewGuid(), CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime };
            await ApplyProfileAsync(user, profile, language, ct);
            await _users.AddAsync(user, ct);
        }
        else
        {
            await ApplyProfileAsync(user, profile, language, ct);
            await _users.UpdateAsync(user, ct);
        }

        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        progress.MarkCompleted(SetupStep.Profile, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
        await AddSetupAuditAsync(user.Id, "ProfileSaved", nameof(User), user.Id, "Local profile saved during setup.", ct);
    }

    public Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupIncomeSourceCoreAsync(income, innerCt),
            ct);

    private async Task SaveSetupIncomeSourceCoreAsync(IncomeSourceSetupDto income, CancellationToken ct)
    {
        ValidateIncomeSource(income);
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = (await _incomeSources.GetByUserIdAsync(user.Id, ct))
            .FirstOrDefault(item => item.Id == progress.IncomeSourceId);
        var accountId = existing is not null && (income.CreditAccountId.HasValue || existing.CreditAccountId.HasValue)
            ? await AccountAssignmentPolicy.ResolveRequiredAsync(
                _accounts, user.Id, income.CreditAccountId, existing.CreditAccountId, ct)
            : await GetSetupAccountIdIfAvailableAsync(progress, user.Id, ct);
        var now = UtcNow();
        var item = existing ?? new IncomeSource
        {
            Id = progress.IncomeSourceId,
            UserId = user.Id,
            CreatedAtUtc = now,
        };

        item.Name = income.Name.Trim();
        item.Amount = income.Amount;
        item.GrossAmount = income.GrossAmount;
        item.TaxWithheldAmount = income.TaxWithheldAmount;
        item.Currency = income.Currency ?? existing?.Currency ?? user.PreferredCurrency;
        item.Frequency = income.Frequency;
        item.EveryNMonths = NormalizeEveryNMonths(income.Frequency, income.EveryNMonths);
        item.ExpectedDayOfMonth = ValidateOptionalDay(income.ExpectedDayOfMonth, nameof(income.ExpectedDayOfMonth));
        item.OwnerId = income.OwnerId;
        item.CreditAccountId = accountId;
        item.StartDate = income.StartDate ?? item.StartDate ?? Today();
        item.EndDate = income.EndDate;

        if (existing is null)
            await _incomeSources.AddAsync(item, ct);
        else
            await _incomeSources.UpdateAsync(item, ct);

        await MarkSetupStepCompletedAsync(progress, SetupStep.Income, ct);
        await AddSetupAuditAsync(user.Id, "SetupIncomeSaved", nameof(IncomeSource), item.Id, "Setup income source saved.", ct);
    }

    public Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupAccountCoreAsync(account, innerCt),
            ct);

    private async Task SaveSetupAccountCoreAsync(AccountSetupDto account, CancellationToken ct)
    {
        ValidateAccount(account);
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = await _accounts.GetByIdAsync(progress.AccountId, ct);
        if (existing is not null)
        {
            if (existing.UserId != user.Id)
                throw new UnauthorizedAccessException("The setup account does not belong to the current local profile.");
            if (existing.IsArchived)
                throw new InvalidOperationException("An archived account cannot be edited during setup.");
            if (existing.InitialBalance != account.InitialBalance)
                throw new InvalidOperationException("The recorded opening balance cannot be changed during setup. Use a balance adjustment instead.");
        }
        var item = existing ?? new Account
        {
            Id = progress.AccountId,
            UserId = user.Id,
            CreatedAtUtc = UtcNow(),
        };

        item.Name = account.Name.Trim();
        item.AccountType = account.AccountType;
        if (existing is null)
        {
            item.Currency = user.PreferredCurrency;
            item.InitialBalance = account.InitialBalance;
        }
        item.OwnerId = account.OwnerId;

        if (existing is null)
            await _accounts.AddAsync(item, ct);
        else
            await _accounts.UpdateAsync(item, ct);

        var setupIncome = (await _incomeSources.GetByUserIdAsync(user.Id, ct))
            .FirstOrDefault(source => source.Id == progress.IncomeSourceId);
        if (setupIncome is not null && setupIncome.CreditAccountId != item.Id)
        {
            setupIncome.CreditAccountId = item.Id;
            await _incomeSources.UpdateAsync(setupIncome, ct);
        }

        await MarkSetupStepCompletedAsync(progress, SetupStep.Account, ct);
        await AddSetupAuditAsync(user.Id, "SetupAccountSaved", nameof(Account), item.Id, "Setup account saved.", ct);
    }

    public Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupRecurringExpenseCoreAsync(expense, innerCt),
            ct);

    private async Task SaveSetupRecurringExpenseCoreAsync(RecurringExpenseSetupDto expense, CancellationToken ct)
    {
        ValidateRecurringExpense(expense);
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = (await _recurringExpenses.GetByUserIdAsync(user.Id, ct))
            .FirstOrDefault(item => item.Id == progress.RecurringExpenseId);
        var requestedInterval = NormalizeEveryNMonths(expense.Frequency, expense.EveryNMonths);
        if (existing is not null)
        {
            if (existing.IsArchived)
                throw new InvalidOperationException("An archived recurring expense cannot be edited during setup.");
            var shapeChanged = existing.Frequency != expense.Frequency || existing.EveryNMonths != requestedInterval ||
                existing.DueDayOfMonth != expense.DueDayOfMonth ||
                (expense.StartDate.HasValue && existing.StartDate != expense.StartDate.Value) ||
                existing.EndDate != expense.EndDate;
            await EnsureRecurrenceShapeMutableAsync(RecurringPlanKind.RecurringExpense, existing.Id, shapeChanged, ct);
        }
        var accountId = existing is null
            ? await GetRequiredSetupAccountIdAsync(progress, user.Id, ct)
            : await AccountAssignmentPolicy.ResolveRequiredAsync(_accounts, user.Id, expense.DebitAccountId, existing.AccountId, ct);
        var item = existing ?? new RecurringExpense
        {
            Id = progress.RecurringExpenseId,
            UserId = user.Id,
            CreatedAtUtc = UtcNow(),
        };
        var category = existing is null
            ? RecurringExpenseCategoryPolicy.NormalizeForCreate(expense.Category)
            : RecurringExpenseCategoryPolicy.NormalizeForUpdate(expense.Category, existing.Category);

        item.Name = expense.Name.Trim();
        item.Category = category;
        item.Amount = expense.Amount;
        item.Currency = expense.Currency ?? existing?.Currency ?? user.PreferredCurrency;
        item.Frequency = expense.Frequency;
        item.EveryNMonths = requestedInterval;
        item.AccountId = accountId;
        item.DueDayOfMonth = ValidateOptionalDay(expense.DueDayOfMonth, nameof(expense.DueDayOfMonth));
        item.StartDate = expense.StartDate ?? existing?.StartDate ?? Today();
        item.EndDate = expense.EndDate;

        if (existing is null)
            await _recurringExpenses.AddAsync(item, ct);
        else
            await _recurringExpenses.UpdateAsync(item, ct);

        await MarkSetupStepCompletedAsync(progress, SetupStep.RecurringExpense, ct);
        await AddSetupAuditAsync(user.Id, "SetupRecurringExpenseSaved", nameof(RecurringExpense), item.Id, "Setup recurring expense saved.", ct);
    }

    public Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupLoanEmiCoreAsync(emi, innerCt),
            ct);

    private async Task SaveSetupLoanEmiCoreAsync(LoanEmiSetupDto emi, CancellationToken ct)
    {
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = (await _loanEmis.GetByUserIdAsync(user.Id, ct))
            .FirstOrDefault(item => item.Id == progress.LoanEmiId);
        ValidateLoanEmi(emi, existing);
        var financialStateChanged = false;
        if (existing is not null)
        {
            if (existing.IsArchived)
                throw new InvalidOperationException("An archived EMI cannot be edited during setup.");
            if (existing.ClosureDate.HasValue)
                throw new InvalidOperationException("A closed loan cannot be edited.");
            var shapeChanged = existing.DueDayOfMonth != emi.DueDayOfMonth ||
                (emi.StartDate.HasValue && existing.StartDate != emi.StartDate.Value) ||
                existing.EndDate != emi.EndDate;
            await EnsureRecurrenceShapeMutableAsync(RecurringPlanKind.LoanEmi, existing.Id, shapeChanged, ct);
            financialStateChanged = existing.OutstandingAmount != emi.OutstandingAmount ||
                existing.EmiAmount != emi.EmiAmount || existing.AnnualInterestRate != emi.AnnualInterestRate ||
                existing.RemainingMonths != emi.RemainingMonths ||
                (emi.Currency.HasValue && existing.Currency != emi.Currency.Value);
            if ((shapeChanged || financialStateChanged) && _loanEmiEvents is not null &&
                await _loanEmiEvents.AnyForLoanAsync(existing.Id, ct))
                throw new InvalidOperationException("Use the EMI payment, prepayment, or rate-change actions after servicing history exists.");
        }
        var item = existing ?? new LoanEmi
        {
            Id = progress.LoanEmiId,
            UserId = user.Id,
            CreatedAtUtc = UtcNow(),
        };
        var accountId = existing is null
            ? await GetRequiredSetupAccountIdAsync(progress, user.Id, ct)
            : await AccountAssignmentPolicy.ResolveRequiredAsync(_accounts, user.Id, emi.DebitAccountId, existing.DebitAccountId, ct);

        item.Name = emi.Name.Trim();
        if (existing is null)
            item.PrincipalAmount = emi.OutstandingAmount;
        else if (financialStateChanged)
            item.PrincipalAmount = Math.Max(item.PrincipalAmount, emi.OutstandingAmount);
        item.OutstandingAmount = emi.OutstandingAmount;
        item.EmiAmount = emi.EmiAmount;
        item.AnnualInterestRate = emi.AnnualInterestRate;
        item.OriginalTenureMonths = existing?.OriginalTenureMonths ?? emi.RemainingMonths;
        item.RemainingMonths = emi.RemainingMonths;
        item.DueDayOfMonth = ValidateDay(emi.DueDayOfMonth, nameof(emi.DueDayOfMonth));
        item.Currency = emi.Currency ?? existing?.Currency ?? user.PreferredCurrency;
        item.DebitAccountId = accountId;
        item.StartDate = emi.StartDate ?? existing?.StartDate ?? Today();
        item.EndDate = emi.EndDate;

        if (existing is null)
            await _loanEmis.AddAsync(item, ct);
        else
            await _loanEmis.UpdateAsync(item, ct);

        if (item.IsActive && item.RemainingMonths > 0 && item.OutstandingAmount > 0m)
            await _alerts.UpsertAsync(CreateSetupEmiAlert(user.Id, item), ct);
        else
            await _alerts.DismissByRelatedEntityAsync(user.Id, AlertType.EmiDue, item.Id, ct);
        await MarkSetupStepCompletedAsync(progress, SetupStep.LoanEmi, ct);
        await AddSetupAuditAsync(user.Id, "SetupLoanEmiSaved", nameof(LoanEmi), item.Id, "Setup EMI saved.", ct);
    }

    public Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupSubscriptionCoreAsync(subscription, innerCt),
            ct);

    private async Task SaveSetupSubscriptionCoreAsync(SubscriptionSetupDto subscription, CancellationToken ct)
    {
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = (await _subscriptions.GetByUserIdAsync(user.Id, ct))
            .FirstOrDefault(item => item.Id == progress.SubscriptionId);
        ValidateSubscription(subscription, existing?.NextBillingDate);
        if (existing is not null)
        {
            if (existing.IsArchived)
                throw new InvalidOperationException("An archived subscription cannot be edited during setup.");
            if (existing.CancellationEffectiveDate.HasValue && subscription.IsAutoRenewing)
                throw new InvalidOperationException("Restore the cancelled subscription before enabling automatic renewal.");
            var shapeChanged = existing.BillingFrequency != subscription.BillingFrequency ||
                existing.EveryNMonths != NormalizeEveryNMonths(subscription.BillingFrequency, subscription.EveryNMonths) ||
                existing.NextBillingDate != subscription.NextBillingDate || existing.StartDate != subscription.StartDate ||
                existing.EndDate != subscription.EndDate;
            await EnsureRecurrenceShapeMutableAsync(RecurringPlanKind.Subscription, existing.Id, shapeChanged, ct);
            if (shapeChanged && _subscriptionRenewals is not null &&
                await _subscriptionRenewals.AnyForSubscriptionAsync(existing.Id, ct))
                throw new InvalidOperationException("The subscription cadence cannot change after renewal history exists.");
        }
        var item = existing ?? new Subscription
        {
            Id = progress.SubscriptionId,
            UserId = user.Id,
            CreatedAtUtc = UtcNow(),
        };
        var accountId = existing is null
            ? await GetRequiredSetupAccountIdAsync(progress, user.Id, ct)
            : await AccountAssignmentPolicy.ResolveRequiredAsync(_accounts, user.Id, subscription.DebitAccountId, existing.DebitAccountId, ct);
        var now = UtcNow();
        var today = Today();
        var previousAmount = item.Amount;
        var previousCurrency = item.Currency;
        var previousTrialEndDate = item.TrialEndDate;
        var priceChanged = existing is not null &&
            (subscription.Amount != previousAmount ||
             (subscription.Currency ?? existing.Currency) != previousCurrency);
        if (priceChanged)
            ValidatePriceChangeEvidence(subscription);
        IReadOnlyList<SubscriptionPriceChange> existingPrices = [];
        IReadOnlyList<SubscriptionLifecycleEvent> existingEvents = [];
        if (existing is not null)
        {
            existingPrices = (await _subscriptionHistory.GetPriceHistoryByUserIdAsync(user.Id, ct))
                .Where(history => history.SubscriptionId == item.Id)
                .ToList();
            existingEvents = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(user.Id, ct))
                .Where(history => history.SubscriptionId == item.Id)
                .ToList();
            if (!existingPrices.Any(history => history.SubscriptionId == item.Id))
            {
                var initialRecordedAt = item.CreatedAtUtc < now
                    ? item.CreatedAtUtc
                    : now.AddTicks(-1);
                await _subscriptionHistory.AddPriceChangeAsync(
                    SubscriptionEvidenceFactory.CreateInitialPrice(item, item.StartDate ?? today, initialRecordedAt),
                    ct);
            }
        }

        item.Name = subscription.Name.Trim();
        item.Category = subscription.Category.Trim();
        item.Amount = subscription.Amount;
        item.Currency = subscription.Currency ?? existing?.Currency ?? user.PreferredCurrency;
        item.BillingFrequency = subscription.BillingFrequency;
        item.EveryNMonths = NormalizeEveryNMonths(subscription.BillingFrequency, subscription.EveryNMonths);
        item.NextBillingDate = subscription.NextBillingDate;
        item.DebitAccountId = accountId;
        item.StartDate = subscription.StartDate;
        item.EndDate = subscription.EndDate;
        item.TrialEndDate = subscription.TrialEndDate;
        item.IsEssential = subscription.IsEssential;
        item.IsAutoRenewing = item.CancellationEffectiveDate.HasValue ? false : subscription.IsAutoRenewing;

        if (existing is null)
            await _subscriptions.AddAsync(item, ct);
        else
            await _subscriptions.UpdateAsync(item, ct);

        if (existing is null)
        {
            await _subscriptionHistory.AddPriceChangeAsync(
                SubscriptionEvidenceFactory.CreateInitialPrice(item, item.StartDate ?? today, now),
                ct);
            await _subscriptionHistory.AddLifecycleEventAsync(
                SubscriptionEvidenceFactory.CreateLifecycleEvent(
                    item,
                    SubscriptionLifecycleEventType.Created,
                    item.StartDate ?? today,
                    null,
                    now),
                ct);
        }
        else if (priceChanged)
        {
            var priceRecordedAt = SubscriptionEvidenceFactory.NextRecordedAt(
                now,
                existingPrices.Select(history => history.RecordedAtUtc));
            await _subscriptionHistory.AddPriceChangeAsync(
                SubscriptionEvidenceFactory.CreatePriceChange(
                    item,
                    previousAmount,
                    previousCurrency,
                    subscription.PriceChangeEffectiveDate ?? today,
                    subscription.PriceChangeReason,
                    priceRecordedAt),
                ct);
        }

        if (item.TrialEndDate != previousTrialEndDate)
        {
            var eventRecordedAt = existing is null
                ? now.AddTicks(1)
                : SubscriptionEvidenceFactory.NextRecordedAt(
                    now,
                    existingEvents.Select(history => history.RecordedAtUtc));
            await _subscriptionHistory.AddLifecycleEventAsync(
                SubscriptionEvidenceFactory.CreateLifecycleEvent(
                    item,
                    item.TrialEndDate.HasValue
                        ? SubscriptionLifecycleEventType.TrialConfigured
                        : SubscriptionLifecycleEventType.TrialRemoved,
                    item.TrialEndDate ?? today,
                    null,
                    eventRecordedAt),
                ct);
        }

        if (item.IsActive)
            await _alerts.UpsertAsync(CreateSetupSubscriptionAlert(user.Id, item), ct);
        await MarkSetupStepCompletedAsync(progress, SetupStep.Subscription, ct);
        await AddSetupAuditAsync(user.Id, "SetupSubscriptionSaved", nameof(Subscription), item.Id, "Setup subscription saved.", ct);
    }

    public Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SaveSetupGoalCoreAsync(goal, innerCt),
            ct);

    private async Task SaveSetupGoalCoreAsync(GoalSetupDto goal, CancellationToken ct)
    {
        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var existing = await _goals.GetByIdAsync(progress.GoalId, ct);
        ValidateGoal(goal, existing?.TargetDate);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var recordedAt = UtcNow();
        var item = existing ?? new Goal
        {
            Id = progress.GoalId,
            UserId = user.Id,
            Currency = user.PreferredCurrency,
            StartDate = today,
            CreatedAtUtc = recordedAt,
        };

        GoalPolicy.ValidateAmounts(goal.TargetAmount, goal.SavedAmount);
        GoalPolicy.ValidateDateRange(item.StartDate, goal.TargetDate);
        var normalizedName = GoalPolicy.NormalizeName(goal.Name);
        if (existing is not null)
        {
            if (item.UserId != user.Id)
                throw new InvalidOperationException("The setup goal does not belong to this local profile.");
            if (item.IsArchived)
                throw new InvalidOperationException("Archived goals cannot be edited.");
            if (item.Name != normalizedName || item.ManualSavedAmount != goal.SavedAmount)
                throw new InvalidOperationException("Goal name and manual baseline are fixed after creation.");
        }
        var definitionChanged = existing is null ||
            item.TargetAmount != goal.TargetAmount ||
            item.TargetDate != goal.TargetDate;
        var recordedContributionAmount = existing is null
            ? 0m
            : item.SavedAmount - item.ManualSavedAmount;
        if (recordedContributionAmount < 0m)
            throw new InvalidOperationException("Goal progress evidence does not match its cached total.");

        if (existing is null)
        {
            item.Name = normalizedName;
            item.ManualSavedAmount = goal.SavedAmount;
        }
        item.TargetAmount = goal.TargetAmount;
        item.SavedAmount = goal.SavedAmount + recordedContributionAmount;
        item.TargetDate = goal.TargetDate;
        item.IsCompleted = item.SavedAmount >= goal.TargetAmount;

        if (existing is null)
            await _goals.AddAsync(item, ct);
        else
            await _goals.UpdateAsync(item, ct);

        if (definitionChanged)
        {
            var history = await _goalRevisions.GetByGoalIdAsync(item.Id, ct);
            await _goalRevisions.AddAsync(
                GoalPolicy.CreateRevision(
                    item,
                    history.Count + 1,
                    existing is null ? GoalRevisionKind.Created : GoalRevisionKind.Updated,
                    today,
                    recordedAt),
                ct);
        }

        await MarkSetupStepCompletedAsync(progress, SetupStep.Goal, ct);
        await AddSetupAuditAsync(user.Id, "SetupGoalSaved", nameof(Goal), item.Id, "Setup goal saved.", ct);
    }

    public Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SkipSetupStepCoreAsync(step, innerCt),
            ct);

    private async Task SkipSetupStepCoreAsync(SetupStep step, CancellationToken ct)
    {
        if (step is SetupStep.Profile or SetupStep.HealthPreview || !Enum.IsDefined(step))
            throw new InvalidOperationException("This setup step cannot be skipped.");

        var user = await GetRequiredUserAsync(ct);
        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        var flag = SetupProgress.ToFlag(step);
        if ((progress.CompletedSteps & flag) != 0)
            throw new InvalidOperationException("This setup step already has saved data and cannot be skipped.");
        if (step == SetupStep.Account &&
            (progress.CompletedSteps & SetupStepFlags.Income) != 0)
        {
            throw new InvalidOperationException("The saved income source requires an account assignment. Add an account to continue.");
        }

        progress.MarkSkipped(step, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
        await AddSetupAuditAsync(
            user.Id,
            $"Setup{step}Skipped",
            nameof(SetupProgress),
            user.Id,
            $"Setup step {step} skipped.",
            ct);
    }

    public async Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default)
    {
        ValidateIncomeSource(income);

        var user = await GetRequiredUserAsync(ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            user.Id,
            income.CreditAccountId,
            null,
            ct);
        var item = new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = income.Name.Trim(),
            Amount = income.Amount,
            GrossAmount = income.GrossAmount,
            TaxWithheldAmount = income.TaxWithheldAmount,
            Currency = income.Currency ?? user.PreferredCurrency,
            Frequency = income.Frequency,
            EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(
                income.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(income.Frequency)),
            ExpectedDayOfMonth = ClampOptionalDay(income.ExpectedDayOfMonth),
            OwnerId = income.OwnerId,
            CreditAccountId = accountId,
            StartDate = income.StartDate ?? Today(),
            EndDate = income.EndDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };

        await _incomeSources.AddAsync(item, ct);
        await AddAuditAsync(user.Id, "IncomeSourceAdded", nameof(IncomeSource), item.Id, $"Income source '{item.Name}' added.", ct);
    }

    public async Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Name);

        var user = await GetRequiredUserAsync(ct);
        var item = new Account
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = account.Name.Trim(),
            AccountType = account.AccountType,
            Currency = user.PreferredCurrency,
            InitialBalance = account.InitialBalance,
            OwnerId = account.OwnerId,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };

        await _accounts.AddAsync(item, ct);
        await AddAuditAsync(user.Id, "AccountAdded", nameof(Account), item.Id, $"Account '{item.Name}' added.", ct);
    }

    public async Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default)
    {
        ValidateRecurringExpense(expense);

        var user = await GetRequiredUserAsync(ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            user.Id,
            expense.DebitAccountId,
            null,
            ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var category = RecurringExpenseCategoryPolicy.NormalizeForCreate(expense.Category);
        var item = new RecurringExpense
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = expense.Name.Trim(),
            Category = category,
            Amount = expense.Amount,
            Currency = expense.Currency ?? user.PreferredCurrency,
            Frequency = expense.Frequency,
            EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(
                expense.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(expense.Frequency)),
            AccountId = accountId,
            DueDayOfMonth = ClampOptionalDay(expense.DueDayOfMonth),
            StartDate = expense.StartDate ?? today,
            EndDate = expense.EndDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };

        await _recurringExpenses.AddAsync(item, ct);
        await AddAuditAsync(user.Id, "RecurringExpenseAdded", nameof(RecurringExpense), item.Id, $"Recurring expense '{item.Name}' added.", ct);
    }

    public async Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default)
    {
        ValidateLoanEmi(emi);

        var user = await GetRequiredUserAsync(ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            user.Id,
            emi.DebitAccountId,
            null,
            ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var dueDay = ClampDay(emi.DueDayOfMonth);
        var item = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = emi.Name.Trim(),
            PrincipalAmount = emi.OutstandingAmount,
            OutstandingAmount = emi.OutstandingAmount,
            EmiAmount = emi.EmiAmount,
            AnnualInterestRate = Math.Max(0m, emi.AnnualInterestRate),
            OriginalTenureMonths = emi.RemainingMonths,
            RemainingMonths = emi.RemainingMonths,
            DueDayOfMonth = dueDay,
            Currency = emi.Currency ?? user.PreferredCurrency,
            DebitAccountId = accountId,
            StartDate = emi.StartDate ?? today,
            EndDate = emi.EndDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };

        await _loanEmis.AddAsync(item, ct);
        await _alerts.AddAsync(new FinancialAlert
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            AlertType = AlertType.EmiDue,
            Severity = AlertSeverity.Warning,
            Title = $"{item.Name} EMI due",
            Message = $"Monthly EMI {item.EmiAmount:N0} is due around day {dueDay}.",
            DueDate = GetNextDueDate(dueDay),
            RelatedEntityId = item.Id,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);
        await AddAuditAsync(user.Id, "LoanEmiAdded", nameof(LoanEmi), item.Id, $"EMI '{item.Name}' added.", ct);
    }

    public Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => AddSubscriptionCoreAsync(subscription, innerCt),
            ct);

    private async Task AddSubscriptionCoreAsync(SubscriptionSetupDto subscription, CancellationToken ct)
    {
        ValidateSubscription(subscription);

        var user = await GetRequiredUserAsync(ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            user.Id,
            subscription.DebitAccountId,
            null,
            ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var today = Today();
        var item = new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = subscription.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(subscription.Category) ? "subscription" : subscription.Category.Trim(),
            Amount = subscription.Amount,
            Currency = subscription.Currency ?? user.PreferredCurrency,
            BillingFrequency = subscription.BillingFrequency,
            EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(
                subscription.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(subscription.BillingFrequency)),
            NextBillingDate = subscription.NextBillingDate,
            DebitAccountId = accountId,
            StartDate = subscription.StartDate,
            EndDate = subscription.EndDate,
            TrialEndDate = subscription.TrialEndDate,
            IsEssential = subscription.IsEssential,
            IsAutoRenewing = subscription.IsAutoRenewing,
            CreatedAtUtc = now,
        };

        await _subscriptions.AddAsync(item, ct);
        await _subscriptionHistory.AddPriceChangeAsync(
            SubscriptionEvidenceFactory.CreateInitialPrice(item, item.StartDate ?? today, now),
            ct);
        await _subscriptionHistory.AddLifecycleEventAsync(
            SubscriptionEvidenceFactory.CreateLifecycleEvent(
                item,
                SubscriptionLifecycleEventType.Created,
                item.StartDate ?? today,
                null,
                now),
            ct);
        if (item.TrialEndDate is { } trialEndDate)
        {
            await _subscriptionHistory.AddLifecycleEventAsync(
                SubscriptionEvidenceFactory.CreateLifecycleEvent(
                    item,
                    SubscriptionLifecycleEventType.TrialConfigured,
                    trialEndDate,
                    null,
                    now.AddTicks(1)),
                ct);
        }
        await _alerts.AddAsync(new FinancialAlert
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            AlertType = AlertType.SubscriptionDue,
            Severity = subscription.IsEssential ? AlertSeverity.Info : AlertSeverity.Warning,
            Title = $"{item.Name} renews soon",
            Message = $"{item.Category} subscription renewal is {item.Amount:N0} on {item.NextBillingDate:dd MMM}.",
            DueDate = item.NextBillingDate,
            RelatedEntityId = item.Id,
            CreatedAtUtc = now,
        }, ct);
        await AddAuditAsync(user.Id, "SubscriptionAdded", nameof(Subscription), item.Id, $"Subscription '{item.Name}' added.", ct);
    }

    public Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => AddGoalCoreAsync(goal, innerCt),
            ct);

    private async Task AddGoalCoreAsync(GoalSetupDto goal, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goal.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(goal.TargetAmount);
        ArgumentOutOfRangeException.ThrowIfNegative(goal.SavedAmount);

        var user = await GetRequiredUserAsync(ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        GoalPolicy.ValidateAmounts(goal.TargetAmount, goal.SavedAmount);
        GoalPolicy.ValidateDateRange(today, goal.TargetDate);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var item = new Goal
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = GoalPolicy.NormalizeName(goal.Name),
            TargetAmount = goal.TargetAmount,
            SavedAmount = goal.SavedAmount,
            ManualSavedAmount = goal.SavedAmount,
            Currency = user.PreferredCurrency,
            StartDate = today,
            TargetDate = goal.TargetDate,
            IsCompleted = goal.SavedAmount >= goal.TargetAmount,
            CreatedAtUtc = recordedAt,
        };

        await _goals.AddAsync(item, ct);
        await _goalRevisions.AddAsync(
            GoalPolicy.CreateRevision(
                item,
                1,
                GoalRevisionKind.Created,
                today,
                recordedAt),
            ct);
        await AddAuditAsync(user.Id, "GoalAdded", nameof(Goal), item.Id, $"Goal '{item.Name}' added.", ct);
    }

    public async Task<string> GetPreferredLanguageAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        return string.IsNullOrWhiteSpace(user?.PreferredLanguage) ? "en" : user.PreferredLanguage;
    }

    public async Task SetPreferredLanguageAsync(string language, CancellationToken ct = default)
    {
        var normalized = NormalizeLanguage(language);
        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                PreferredLanguage = normalized,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            };
            await _users.AddAsync(user, ct);
            await AddAuditAsync(user.Id, "LanguagePreferenceChanged", nameof(User), user.Id, $"Language preference changed to {normalized}.", ct);
            return;
        }

        if (user.PreferredLanguage == normalized)
            return;

        user.PreferredLanguage = normalized;
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _users.UpdateAsync(user, ct);
        await AddAuditAsync(user.Id, "LanguagePreferenceChanged", nameof(User), user.Id, $"Language preference changed to {normalized}.", ct);
    }

    public async Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        return user?.ThemePreference ?? ThemePreference.Light;
    }

    public async Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                ThemePreference = preference,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            };
            await _users.AddAsync(user, ct);
            await AddAuditAsync(user.Id, "ThemePreferenceChanged", nameof(User), user.Id, $"Theme preference changed to {preference}.", ct);
            return;
        }

        if (user.ThemePreference == preference)
            return;

        user.ThemePreference = preference;
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _users.UpdateAsync(user, ct);
        await AddAuditAsync(user.Id, "ThemePreferenceChanged", nameof(User), user.Id, $"Theme preference changed to {preference}.", ct);
    }

    public async Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        return user?.AreLocalNotificationsEnabled ?? false;
    }

    public async Task SetLocalNotificationsEnabledAsync(
        bool enabled,
        CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            if (!enabled)
                return;

            throw new InvalidOperationException(
                "Create a local profile before changing reminder settings.");
        }

        if (user.AreLocalNotificationsEnabled == enabled)
            return;

        user.AreLocalNotificationsEnabled = enabled;
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _users.UpdateAsync(user, ct);
        await AddAuditAsync(
            user.Id,
            enabled ? "LocalNotificationsEnabled" : "LocalNotificationsDisabled",
            nameof(User),
            user.Id,
            enabled ? "Local reminders enabled." : "Local reminders disabled.",
            ct);
    }

    public async Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        return new SecuritySettingsDto(
            user?.IsPinEnabled ?? false,
            user?.IsBiometricEnabled ?? false,
            !string.IsNullOrWhiteSpace(user?.PinHash));
    }

    public async Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        return new AppStartupPreferencesDto(
            user?.ThemePreference ?? ThemePreference.Light,
            user?.PreferredLanguage ?? "en",
            new SecuritySettingsDto(
                user?.IsPinEnabled ?? false,
                user?.IsBiometricEnabled ?? false,
                !string.IsNullOrWhiteSpace(user?.PinHash)));
    }

    public Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => SetPinLockCoreAsync(enabled, pin, enableBiometric, innerCt),
            ct);

    private async Task SetPinLockCoreAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct)
    {
        var user = await _users.GetAsync(ct)
            ?? throw new InvalidOperationException("Create a local profile before changing security settings.");

        if (!enabled)
        {
            user.IsPinEnabled = false;
            user.IsBiometricEnabled = false;
            user.PinHash = null;
            ResetPinFailures(user);
            await _users.UpdateAsync(user, ct);
            await AddAuditAsync(user.Id, "PinLockDisabled", nameof(User), user.Id, "Local PIN lock disabled.", ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(pin) && string.IsNullOrWhiteSpace(user.PinHash))
            throw new InvalidOperationException("Enter a PIN before enabling local app lock.");
        if (!string.IsNullOrWhiteSpace(pin))
            ValidatePin(pin.Trim());

        user.IsPinEnabled = true;
        user.IsBiometricEnabled = enableBiometric;
        if (!string.IsNullOrWhiteSpace(pin))
        {
            user.PinHash = await _pinCredentialHasher.HashAsync(pin.Trim(), ct);
            ResetPinFailures(user);
        }

        await _users.UpdateAsync(user, ct);
        await AddAuditAsync(user.Id, "PinLockEnabled", nameof(User), user.Id, "Local PIN lock enabled.", ct);
    }

    public async Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null || !user.IsPinEnabled)
            return new PinVerificationResultDto(true, false, 0, 0);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (user.PinLockedUntilUtc is { } lockedUntil && lockedUntil > now)
        {
            return new PinVerificationResultDto(
                false,
                true,
                ToRetrySeconds(lockedUntil - now),
                user.FailedPinAttempts);
        }

        if (user.LastFailedPinAttemptUtc is { } lastFailure && now - lastFailure >= PinFailureResetWindow)
            ResetPinFailures(user);

        var verification = string.IsNullOrWhiteSpace(pin) || string.IsNullOrWhiteSpace(user.PinHash)
            ? default
            : await _pinCredentialHasher.VerifyAsync(pin.Trim(), user.PinHash, ct);

        if (verification.Succeeded)
        {
            var hadFailures = user.FailedPinAttempts > 0 || user.PinLockedUntilUtc is not null;
            ResetPinFailures(user);

            if (verification.NeedsUpgrade)
                user.PinHash = await _pinCredentialHasher.HashAsync(pin.Trim(), ct);

            if (hadFailures || verification.NeedsUpgrade)
                await _users.UpdateAsync(user, ct);

            if (verification.NeedsUpgrade)
            {
                await AddAuditAsync(
                    user.Id,
                    "PinCredentialUpgraded",
                    nameof(User),
                    user.Id,
                    "Legacy local PIN credential upgraded to Argon2id.",
                    ct);
            }

            return new PinVerificationResultDto(true, false, 0, 0, verification.NeedsUpgrade);
        }

        user.FailedPinAttempts = Math.Min(user.FailedPinAttempts + 1, 100);
        user.LastFailedPinAttemptUtc = now;
        var retryDelay = GetPinRetryDelay(user.FailedPinAttempts);
        user.PinLockedUntilUtc = now.Add(retryDelay);
        await _users.UpdateAsync(user, ct);
        await AddAuditAsync(
            user.Id,
            "PinUnlockFailed",
            nameof(User),
            user.Id,
            $"Local PIN verification failed. Attempt {user.FailedPinAttempts}; retry delayed {retryDelay.TotalSeconds:0} seconds.",
            ct);

        return new PinVerificationResultDto(
            false,
            true,
            ToRetrySeconds(retryDelay),
            user.FailedPinAttempts);
    }

    public Task MarkSetupCompleteAsync(CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(MarkSetupCompleteCoreAsync, ct);

    private async Task MarkSetupCompleteCoreAsync(CancellationToken ct)
    {
        var user = await _users.GetAsync(ct)
            ?? throw new InvalidOperationException("Create a local profile before completing setup.");

        var progress = await GetOrCreateSetupProgressAsync(user, ct);
        EnsureSupportedSetupSchema(progress);
        if (progress.State != SetupState.Completed)
        {
            progress.MarkCompleted(SetupStep.HealthPreview, UtcNow());
            progress.Complete(UtcNow());
        }

        if (progress.QuickStartState != SetupState.Completed)
        {
            progress.QuickStartCompletedSteps = QuickStartStepFlags.All;
            progress.QuickStartMethod = QuickStartMethod.ExistingLocalData;
            progress.CompleteQuickStart(UtcNow());
        }

        await _setupProgress.UpdateAsync(progress, ct);

        if (!user.HasCompletedSetup)
        {
            user.HasCompletedSetup = true;
            await _users.UpdateAsync(user, ct);
        }

        await AddSetupAuditAsync(
            user.Id,
            "SetupCompleted",
            nameof(User),
            user.Id,
            "Local Phase 1 setup marked complete.",
            ct);
    }

    private async Task ApplyProfileAsync(
        User user,
        LocalProfileSetupDto profile,
        string language,
        CancellationToken ct)
    {
        user.DisplayName = profile.DisplayName.Trim();
        user.PreferredLanguage = language;
        user.IsBiometricEnabled = profile.EnableBiometric;
        user.IsPinEnabled = profile.EnablePin;

        if (!profile.EnablePin)
        {
            user.PinHash = null;
            ResetPinFailures(user);
            return;
        }

        if (!string.IsNullOrWhiteSpace(profile.Pin))
        {
            ValidatePin(profile.Pin.Trim());
            user.PinHash = await _pinCredentialHasher.HashAsync(profile.Pin.Trim(), ct);
            ResetPinFailures(user);
        }
    }

    private async Task<User> GetRequiredUserAsync(CancellationToken ct)
        => await _users.GetAsync(ct)
            ?? throw new InvalidOperationException("Create a local profile before adding setup data.");

    private async Task AddAuditAsync(
        Guid userId,
        string action,
        string entityType,
        Guid entityId,
        string summary,
        CancellationToken ct)
        => await _auditLog.AddAsync(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Summary = summary,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);

    private async Task AddSetupAuditAsync(
        Guid userId,
        string action,
        string entityType,
        Guid entityId,
        string summary,
        CancellationToken ct)
        => await _auditLog.AddIfMissingAsync(new AuditLogEntry
        {
            Id = CreateDeterministicId(entityId, $"kanakkupilla:setup:audit:{action}"),
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Summary = summary,
            CreatedAtUtc = UtcNow(),
        }, ct);

    private async Task<SetupProgress> GetOrCreateSetupProgressAsync(User user, CancellationToken ct)
    {
        var progress = await _setupProgress.GetByUserIdAsync(user.Id, ct);
        if (progress is not null)
            return progress;

        var now = UtcNow();
        var existingIncome = (await _incomeSources.GetByUserIdAsync(user.Id, ct)).FirstOrDefault(item => item.IsActive);
        var existingAccount = (await _accounts.GetActiveByUserIdAsync(user.Id, ct)).FirstOrDefault();
        var existingExpense = (await _recurringExpenses.GetByUserIdAsync(user.Id, ct)).FirstOrDefault(item => item.IsActive && !item.IsArchived);
        var existingEmi = (await _loanEmis.GetByUserIdAsync(user.Id, ct)).FirstOrDefault(item => item.IsActive && !item.IsArchived);
        var existingSubscription = (await _subscriptions.GetByUserIdAsync(user.Id, ct)).FirstOrDefault(item => item.IsActive && !item.IsArchived);
        var existingGoal = (await _goals.GetByUserIdAsync(user.Id, ct)).FirstOrDefault(item => !item.IsArchived);
        var hasExplicitProfile = user.HasCompletedSetup ||
            user.IsPinEnabled ||
            (!string.IsNullOrWhiteSpace(user.DisplayName) &&
             !string.Equals(user.DisplayName, "Local user", StringComparison.Ordinal));
        var adoptedSteps = SetupStepFlags.None;
        if (hasExplicitProfile) adoptedSteps |= SetupStepFlags.Profile;
        if (existingIncome is not null) adoptedSteps |= SetupStepFlags.Income;
        if (existingAccount is not null) adoptedSteps |= SetupStepFlags.Account;
        if (existingExpense is not null) adoptedSteps |= SetupStepFlags.RecurringExpense;
        if (existingEmi is not null) adoptedSteps |= SetupStepFlags.LoanEmi;
        if (existingSubscription is not null) adoptedSteps |= SetupStepFlags.Subscription;
        if (existingGoal is not null) adoptedSteps |= SetupStepFlags.Goal;
        if (user.HasCompletedSetup) adoptedSteps = SetupStepFlags.All;

        progress = new SetupProgress
        {
            UserId = user.Id,
            SchemaVersion = SetupProgress.CurrentSchemaVersion,
            State = user.HasCompletedSetup
                ? SetupState.Completed
                : adoptedSteps == SetupStepFlags.None ? SetupState.NotStarted : SetupState.InProgress,
            CompletedSteps = adoptedSteps,
            QuickStartState = user.HasCompletedSetup ? SetupState.Completed : SetupState.NotStarted,
            QuickStartCompletedSteps = user.HasCompletedSetup
                ? QuickStartStepFlags.All
                : QuickStartStepFlags.None,
            QuickStartMethod = user.HasCompletedSetup
                ? QuickStartMethod.ExistingLocalData
                : QuickStartMethod.NotSelected,
            IncomeSourceId = existingIncome?.Id ?? Guid.NewGuid(),
            AccountId = existingAccount?.Id ?? Guid.NewGuid(),
            RecurringExpenseId = existingExpense?.Id ?? Guid.NewGuid(),
            LoanEmiId = existingEmi?.Id ?? Guid.NewGuid(),
            SubscriptionId = existingSubscription?.Id ?? Guid.NewGuid(),
            GoalId = existingGoal?.Id ?? Guid.NewGuid(),
            StartedAtUtc = adoptedSteps == SetupStepFlags.None ? null : user.CreatedAtUtc,
            CompletedAtUtc = user.HasCompletedSetup ? now : null,
            QuickStartStartedAtUtc = user.HasCompletedSetup ? user.CreatedAtUtc : null,
            QuickStartCompletedAtUtc = user.HasCompletedSetup ? now : null,
            LastModifiedAtUtc = now,
        };
        await _setupProgress.AddAsync(progress, ct);
        return progress;
    }

    private static SetupProgressDto EmptySetupProgress()
        => new(
            SetupProgress.CurrentSchemaVersion,
            SetupState.NotStarted,
            SetupStepFlags.None,
            SetupStepFlags.None,
            (int)SetupStep.Profile,
            null,
            null,
            null,
            null,
            null,
            null,
            null);

    private static QuickStartProgressDto EmptyQuickStartProgress()
        => new(
            SetupProgress.CurrentSchemaVersion,
            SetupState.NotStarted,
            QuickStartStepFlags.None,
            (int)QuickStartStep.BaseCurrency,
            Currency.INR,
            QuickStartMethod.NotSelected,
            new SecuritySettingsDto(false, false, false));

    private static QuickStartProgressDto MapQuickStartProgress(User user, SetupProgress progress)
        => new(
            progress.SchemaVersion,
            progress.QuickStartState,
            progress.QuickStartCompletedSteps,
            GetQuickStartResumeStepIndex(progress),
            user.PreferredCurrency,
            progress.QuickStartMethod,
            new SecuritySettingsDto(
                user.IsPinEnabled,
                user.IsBiometricEnabled,
                !string.IsNullOrWhiteSpace(user.PinHash)));

    private static int GetQuickStartResumeStepIndex(SetupProgress progress)
    {
        if (progress.QuickStartState == SetupState.Completed)
            return (int)QuickStartStep.Home;

        foreach (var step in Enum.GetValues<QuickStartStep>())
        {
            if (!progress.IsQuickStartCompleted(step))
                return (int)step;
        }

        return (int)QuickStartStep.Home;
    }

    private static void RequireQuickStartStep(SetupProgress progress, QuickStartStep step)
    {
        if (!progress.IsQuickStartCompleted(step))
        {
            throw new InvalidOperationException(
                $"Complete the {step} quick-start decision before continuing.");
        }
    }

    private static void EnsureSupportedSetupSchema(SetupProgress progress)
    {
        if (progress.SchemaVersion != SetupProgress.CurrentSchemaVersion)
        {
            throw new InvalidOperationException(
                $"Setup schema {progress.SchemaVersion} is unsupported; expected {SetupProgress.CurrentSchemaVersion}.");
        }
    }

    private static int GetResumeStepIndex(SetupProgress progress)
    {
        if (progress.State == SetupState.Completed)
            return (int)SetupStep.HealthPreview;

        foreach (var step in Enum.GetValues<SetupStep>())
        {
            if (!progress.IsResolved(step))
                return (int)step;
        }

        return (int)SetupStep.HealthPreview;
    }

    private async Task MarkSetupStepCompletedAsync(
        SetupProgress progress,
        SetupStep step,
        CancellationToken ct)
    {
        progress.MarkCompleted(step, UtcNow());
        await _setupProgress.UpdateAsync(progress, ct);
    }

    private async Task<Guid?> GetSetupAccountIdIfAvailableAsync(
        SetupProgress progress,
        Guid userId,
        CancellationToken ct)
    {
        if (!progress.IsResolved(SetupStep.Account) ||
            (progress.SkippedSteps & SetupStepFlags.Account) != 0)
        {
            return null;
        }

        var account = await _accounts.GetByIdAsync(progress.AccountId, ct);
        return account is { IsArchived: false } && account.UserId == userId ? account.Id : null;
    }

    private async Task<Guid> GetRequiredSetupAccountIdAsync(
        SetupProgress progress,
        Guid userId,
        CancellationToken ct)
        => await GetSetupAccountIdIfAvailableAsync(progress, userId, ct)
            ?? throw new InvalidOperationException(
                "Add an account before saving this item, or skip this setup step and add it later.");

    private FinancialAlert CreateSetupEmiAlert(Guid userId, LoanEmi item)
        => new()
        {
            Id = CreateDeterministicId(item.Id, "kanakkupilla:setup:emi-alert"),
            UserId = userId,
            AlertType = AlertType.EmiDue,
            Severity = AlertSeverity.Warning,
            Title = $"{item.Name} EMI due",
            Message = $"Monthly EMI {item.EmiAmount:N0} is due around day {item.DueDayOfMonth}.",
            DueDate = GetNextDueDate(item.DueDayOfMonth),
            RelatedEntityId = item.Id,
            CreatedAtUtc = UtcNow(),
        };

    private FinancialAlert CreateSetupSubscriptionAlert(Guid userId, Subscription item)
        => new()
        {
            Id = CreateDeterministicId(item.Id, "kanakkupilla:setup:subscription-alert"),
            UserId = userId,
            AlertType = AlertType.SubscriptionDue,
            Severity = item.IsEssential ? AlertSeverity.Info : AlertSeverity.Warning,
            Title = $"{item.Name} renews soon",
            Message = $"{item.Category} subscription renewal is {item.Amount:N0} on {item.NextBillingDate:dd MMM}.",
            DueDate = item.NextBillingDate,
            RelatedEntityId = item.Id,
            CreatedAtUtc = UtcNow(),
        };

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private DateOnly Today() => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    private static Guid CreateDeterministicId(Guid namespaceId, string purpose)
    {
        Span<byte> namespaceBytes = stackalloc byte[16];
        namespaceId.TryWriteBytes(namespaceBytes);
        var purposeBytes = Encoding.UTF8.GetBytes(purpose);
        var input = new byte[namespaceBytes.Length + purposeBytes.Length];
        namespaceBytes.CopyTo(input);
        purposeBytes.CopyTo(input.AsSpan(namespaceBytes.Length));
        var digest = SHA256.HashData(input);
        return new Guid(digest.AsSpan(0, 16));
    }

    private static void ValidateIncomeSource(IncomeSourceSetupDto income)
    {
        ValidateRequiredText(income.Name, "income name", MaximumNameLength);
        IncomeAmountPolicy.Validate(income.Amount, income.GrossAmount, income.TaxWithheldAmount);
        ValidateCurrency(income.Currency);
        ValidateFrequency(income.Frequency);
        ValidateOptionalDay(income.ExpectedDayOfMonth, nameof(income.ExpectedDayOfMonth));
        ValidateDateRange(income.StartDate, income.EndDate);
        NormalizeEveryNMonths(income.Frequency, income.EveryNMonths);
    }

    private static void ValidateAccount(AccountSetupDto account)
    {
        ValidateRequiredText(account.Name, "account name", MaximumNameLength);
        if (!Enum.IsDefined(account.AccountType))
            throw new InvalidOperationException("Select a valid account type.");
        if (Math.Abs(account.InitialBalance) > MaximumMoneyAmount)
            throw new InvalidOperationException($"Account balance must be between {-MaximumMoneyAmount:N2} and {MaximumMoneyAmount:N2}.");
    }

    private static void ValidateRecurringExpense(RecurringExpenseSetupDto expense)
    {
        ValidateRequiredText(expense.Name, "expense name", MaximumNameLength);
        ValidateRequiredText(expense.Category, "expense category", MaximumCategoryLength);
        ValidatePositiveMoney(expense.Amount, "expense amount");
        ValidateCurrency(expense.Currency);
        ValidateFrequency(expense.Frequency);
        ValidateOptionalDay(expense.DueDayOfMonth, nameof(expense.DueDayOfMonth));
        ValidateDateRange(expense.StartDate, expense.EndDate);
        NormalizeEveryNMonths(expense.Frequency, expense.EveryNMonths);
    }

    private static void ValidateLoanEmi(LoanEmiSetupDto emi, LoanEmi? existing = null)
    {
        ValidateRequiredText(emi.Name, "loan name", MaximumNameLength);
        ValidateNonNegativeMoney(emi.OutstandingAmount, "outstanding amount");
        if (emi.OutstandingAmount == 0m && existing?.OutstandingAmount != emi.OutstandingAmount)
            throw new InvalidOperationException("Record explicit positive outstanding principal, or settle an existing loan with a servicing action.");
        if (emi.EmiAmount == 0m && existing?.EmiAmount == emi.EmiAmount)
            ValidateNonNegativeMoney(emi.EmiAmount, "EMI amount");
        else
            ValidatePositiveMoney(emi.EmiAmount, "EMI amount");
        ValidateCurrency(emi.Currency);
        if (emi.RemainingMonths < 0 || emi.RemainingMonths > MaximumTenureMonths ||
            (emi.RemainingMonths == 0 && existing?.RemainingMonths != emi.RemainingMonths))
            throw new InvalidOperationException($"Remaining months must be between 1 and {MaximumTenureMonths}.");
        ValidateDay(emi.DueDayOfMonth, nameof(emi.DueDayOfMonth));
        if (emi.AnnualInterestRate is < 0m or > 100m)
            throw new InvalidOperationException("Annual interest rate must be between 0 and 100.");
        ValidateDateRange(emi.StartDate, emi.EndDate);
    }

    private async Task EnsureRecurrenceShapeMutableAsync(
        RecurringPlanKind kind, Guid id, bool changed, CancellationToken ct)
    {
        if (changed && _occurrenceSkips is not null && await _occurrenceSkips.AnyForScheduleAsync(kind, id, ct))
            throw new InvalidOperationException("The recurring cadence cannot change after skipped-occurrence history exists.");
    }

    private void ValidateSubscription(SubscriptionSetupDto subscription, DateOnly? existingNextBillingDate = null)
    {
        ValidateRequiredText(subscription.Name, "subscription name", MaximumNameLength);
        ValidateRequiredText(subscription.Category, "subscription category", MaximumCategoryLength);
        ValidatePositiveMoney(subscription.Amount, "subscription amount");
        ValidateCurrency(subscription.Currency);
        ValidateFrequency(subscription.BillingFrequency);
        NormalizeEveryNMonths(subscription.BillingFrequency, subscription.EveryNMonths);
        ValidateDateRange(subscription.StartDate, subscription.EndDate);
        if (subscription.NextBillingDate < Today() && subscription.NextBillingDate != existingNextBillingDate)
            throw new InvalidOperationException("Next billing date cannot be in the past.");
        if (subscription.StartDate is { } startDate && subscription.NextBillingDate < startDate)
            throw new InvalidOperationException("Next billing date cannot be before the subscription start date.");
        if (subscription.EndDate is { } endDate && subscription.NextBillingDate > endDate)
            throw new InvalidOperationException("Next billing date cannot be after the subscription end date.");
        if (subscription.TrialEndDate is { } trialEndDate)
        {
            if (subscription.StartDate is { } trialStartDate && trialEndDate < trialStartDate)
                throw new InvalidOperationException("Trial end date cannot be before the subscription start date.");
            if (trialEndDate > subscription.NextBillingDate)
                throw new InvalidOperationException("Trial end date cannot be after the next billing date.");
        }
        if (subscription.PriceChangeReason?.Length > SubscriptionEvidenceFactory.MaximumNoteLength)
            throw new InvalidOperationException("Price-change reason cannot exceed 300 characters.");
    }

    private void ValidatePriceChangeEvidence(SubscriptionSetupDto subscription)
    {
        if (subscription.PriceChangeEffectiveDate is not { } priceEffectiveDate)
            return;
        if (priceEffectiveDate > Today())
            throw new InvalidOperationException("A current price change cannot be future-dated.");
        if (subscription.StartDate is { } priceStartDate && priceEffectiveDate < priceStartDate)
            throw new InvalidOperationException("Price change date cannot be before the subscription start date.");
    }

    private void ValidateGoal(GoalSetupDto goal, DateOnly? existingTargetDate = null)
    {
        ValidateRequiredText(goal.Name, "goal name", MaximumNameLength);
        ValidatePositiveMoney(goal.TargetAmount, "goal target amount");
        ValidateNonNegativeMoney(goal.SavedAmount, "goal saved amount");
        if (goal.TargetDate is { } targetDate && targetDate < Today() && targetDate != existingTargetDate)
            throw new InvalidOperationException("Goal target date cannot be in the past.");
    }

    private static void ValidateRequiredText(string value, string label, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Enter a {label}.");

        var trimmed = value.Trim();
        if (trimmed.Length > maximumLength)
            throw new InvalidOperationException($"{label} cannot exceed {maximumLength} characters.");
        if (trimmed.Any(char.IsControl))
            throw new InvalidOperationException($"{label} contains unsupported characters.");
    }

    private static void ValidatePositiveMoney(decimal amount, string label)
    {
        if (amount <= 0m || amount > MaximumMoneyAmount)
            throw new InvalidOperationException($"{label} must be greater than zero and no more than {MaximumMoneyAmount:N2}.");
        if (decimal.Round(amount, 2) != amount)
            throw new InvalidOperationException($"{label} cannot have more than two decimal places.");
    }

    private static void ValidateNonNegativeMoney(decimal amount, string label)
    {
        if (amount < 0m || amount > MaximumMoneyAmount)
            throw new InvalidOperationException($"{label} must be between zero and {MaximumMoneyAmount:N2}.");
        if (decimal.Round(amount, 2) != amount)
            throw new InvalidOperationException($"{label} cannot have more than two decimal places.");
    }

    private static void ValidateFrequency(Frequency frequency)
    {
        if (!Enum.IsDefined(frequency))
            throw new InvalidOperationException("Select a valid frequency.");
    }

    private static void ValidateCurrency(Currency? currency)
    {
        if (currency is { } value && !Enum.IsDefined(value))
            throw new InvalidOperationException("Select a supported currency.");
    }

    private static int NormalizeEveryNMonths(Frequency frequency, int? everyNMonths)
    {
        if (frequency == Frequency.OneTime)
        {
            if (everyNMonths is not null and not 0)
                throw new InvalidOperationException("A one-time item cannot have a recurrence interval.");
            return 0;
        }

        var normalized = everyNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(frequency);
        if (normalized is < 1 or > 1_200)
            throw new InvalidOperationException("Recurrence interval must be between 1 and 1200 months.");
        return PhaseOneFinanceCalculator.NormalizeEveryNMonths(normalized);
    }

    private static int ValidateDay(int day, string label)
    {
        if (day is < 1 or > 31)
            throw new InvalidOperationException($"{label} must be between 1 and 31.");
        return day;
    }

    private static int? ValidateOptionalDay(int? day, string label)
        => day is null ? null : ValidateDay(day.Value, label);

    private static void ValidateDateRange(DateOnly? startDate, DateOnly? endDate)
    {
        if (startDate is { } start && endDate is { } end && end < start)
            throw new InvalidOperationException("End date cannot be before start date.");
    }

    private DateOnly GetNextDueDate(int dueDay)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var day = Math.Min(dueDay, DateTime.DaysInMonth(today.Year, today.Month));
        var candidate = new DateOnly(today.Year, today.Month, day);
        if (candidate >= today)
            return candidate;

        var nextMonth = today.AddMonths(1);
        day = Math.Min(dueDay, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
        return new DateOnly(nextMonth.Year, nextMonth.Month, day);
    }

    private static int ClampDay(int day) => Math.Clamp(day, 1, 31);

    private static int? ClampOptionalDay(int? day) => day is null ? null : ClampDay(day.Value);

    private static string NormalizeLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return "en";

        return language.Trim().ToLowerInvariant() switch
        {
            "english" or "en-in" => "en",
            "malayalam" => "ml",
            "tamil" => "ta",
            "hindi" => "hi",
            "bengali" => "bn",
            "telugu" => "te",
            "marathi" => "mr",
            "kannada" => "kn",
            "gujarati" => "gu",
            "odia" or "oriya" => "or",
            "punjabi" => "pa",
            "assamese" => "as",
            "en" or "ml" or "ta" or "hi" or "bn" or "te" or "mr" or "kn" or "gu" or "or" or "pa" or "as" => language.Trim().ToLowerInvariant(),
            _ => throw new InvalidOperationException("Select a supported language."),
        };
    }

    private static void ValidatePin(string pin)
    {
        if (pin.Length is < 4 or > 8 || pin.Any(character => !char.IsAsciiDigit(character)))
            throw new InvalidOperationException("PIN must contain 4 to 8 digits.");
    }

    private static void ResetPinFailures(User user)
    {
        user.FailedPinAttempts = 0;
        user.LastFailedPinAttemptUtc = null;
        user.PinLockedUntilUtc = null;
    }

    private static TimeSpan GetPinRetryDelay(int failedAttempts) => failedAttempts switch
    {
        <= 1 => TimeSpan.FromSeconds(1),
        2 => TimeSpan.FromSeconds(2),
        3 => TimeSpan.FromSeconds(5),
        4 => TimeSpan.FromSeconds(15),
        5 => TimeSpan.FromMinutes(1),
        6 => TimeSpan.FromMinutes(5),
        _ => TimeSpan.FromMinutes(15),
    };

    private static int ToRetrySeconds(TimeSpan retryDelay)
        => Math.Max(1, (int)Math.Ceiling(retryDelay.TotalSeconds));
}
