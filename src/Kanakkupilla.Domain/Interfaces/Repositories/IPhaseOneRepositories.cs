using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

public interface IIncomeSourceRepository
{
    Task<IReadOnlyList<IncomeSource>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(IncomeSource item, CancellationToken ct = default);
    Task UpdateAsync(IncomeSource item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ILoanEmiRepository
{
    Task<IReadOnlyList<LoanEmi>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(LoanEmi item, CancellationToken ct = default);
    Task UpdateAsync(LoanEmi item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ILoanEmiServicingEventRepository
{
    Task<IReadOnlyList<LoanEmiServicingEvent>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task<bool> ExistsScheduledPaymentAsync(
        Guid loanEmiId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<bool> AnyForLoanAsync(Guid loanEmiId, CancellationToken ct = default);
    Task AddAsync(LoanEmiServicingEvent servicingEvent, CancellationToken ct = default);
}

public interface ISubscriptionRepository
{
    Task<IReadOnlyList<Subscription>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(Subscription item, CancellationToken ct = default);
    Task UpdateAsync(Subscription item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ISubscriptionHistoryRepository
{
    Task<IReadOnlyList<SubscriptionPriceChange>> GetPriceHistoryByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task<IReadOnlyList<SubscriptionLifecycleEvent>> GetLifecycleEventsByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task AddPriceChangeAsync(SubscriptionPriceChange priceChange, CancellationToken ct = default);
    Task AddLifecycleEventAsync(SubscriptionLifecycleEvent lifecycleEvent, CancellationToken ct = default);
}

public interface ISubscriptionRenewalRepository
{
    Task<IReadOnlyList<SubscriptionRenewal>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task<bool> ExistsForOccurrenceAsync(
        Guid subscriptionId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<bool> AnyForSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default);
    Task AddAsync(SubscriptionRenewal renewal, CancellationToken ct = default);
}

public interface IRecurringExpenseRepository
{
    Task<IReadOnlyList<RecurringExpense>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(RecurringExpense item, CancellationToken ct = default);
    Task UpdateAsync(RecurringExpense item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IHouseholdMemberRepository
{
    Task<IReadOnlyList<HouseholdMember>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(HouseholdMember item, CancellationToken ct = default);
    Task UpdateAsync(HouseholdMember item, CancellationToken ct = default);
}

public interface IExchangeRateRepository
{
    Task<IReadOnlyList<ExchangeRate>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task UpsertAsync(ExchangeRate item, CancellationToken ct = default);
}

public interface IRecurringInvestmentRepository
{
    Task<IReadOnlyList<RecurringInvestment>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(RecurringInvestment item, CancellationToken ct = default);
    Task UpdateAsync(RecurringInvestment item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IRecurringSavingRepository
{
    Task<IReadOnlyList<RecurringSaving>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(RecurringSaving item, CancellationToken ct = default);
    Task UpdateAsync(RecurringSaving item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IRecurringContributionRepository
{
    Task<IReadOnlyList<RecurringContribution>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<RecurringContribution>> GetByGoalIdAsync(Guid goalId, CancellationToken ct = default);
    Task<bool> ExistsForInvestmentOccurrenceAsync(
        Guid recurringInvestmentId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<bool> ExistsForSavingOccurrenceAsync(
        Guid recurringSavingId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<bool> AnyForInvestmentAsync(Guid recurringInvestmentId, CancellationToken ct = default);
    Task<bool> AnyForSavingAsync(Guid recurringSavingId, CancellationToken ct = default);
    Task AddAsync(RecurringContribution contribution, CancellationToken ct = default);
}

public interface IRecurringOccurrenceSkipRepository
{
    Task<IReadOnlyList<RecurringOccurrenceSkip>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default);
    Task<bool> AnyForScheduleAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        CancellationToken ct = default);
    Task AddAsync(RecurringOccurrenceSkip occurrenceSkip, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IFinancialAlertRepository
{
    Task<IReadOnlyList<FinancialAlert>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<FinancialAlert?> GetByRelatedEntityAsync(
        Guid userId,
        AlertType alertType,
        Guid relatedEntityId,
        CancellationToken ct = default);
    Task AddAsync(FinancialAlert item, CancellationToken ct = default);
    Task UpdateAsync(FinancialAlert item, CancellationToken ct = default);
    Task UpsertAsync(FinancialAlert item, CancellationToken ct = default);
    Task DismissAsync(Guid id, CancellationToken ct = default);
    Task DismissByRelatedEntityAsync(
        Guid userId,
        AlertType alertType,
        Guid relatedEntityId,
        CancellationToken ct = default);
}

public interface ISetupProgressRepository
{
    Task<SetupProgress?> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(SetupProgress progress, CancellationToken ct = default);
    Task UpdateAsync(SetupProgress progress, CancellationToken ct = default);
}

public interface IWhatIfScenarioRepository
{
    Task<IReadOnlyList<WhatIfScenario>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task AddAsync(WhatIfScenario item, CancellationToken ct = default);
    Task UpdateAsync(WhatIfScenario item, CancellationToken ct = default);
}

public interface IAuditLogRepository
{
    Task AddAsync(AuditLogEntry item, CancellationToken ct = default);
    Task AddIfMissingAsync(AuditLogEntry item, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(Guid? userId, int count, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetRecentByUserAndEntityTypeAsync(
        Guid userId,
        string entityType,
        int count,
        CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetByUserAndEntityTypeAndEntityIdsAsync(
        Guid userId,
        string entityType,
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken ct = default);
}
