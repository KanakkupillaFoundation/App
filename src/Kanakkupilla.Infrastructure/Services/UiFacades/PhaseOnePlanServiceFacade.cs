using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PhaseOnePlanServiceFacade(ScopedDataOperationRunner runner) : IPhaseOnePlanService
{
    public Task<PlanSummaryDto> GetPlanSummaryAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, PlanSummaryDto>(
            (service, operationCt) => service.GetPlanSummaryAsync(operationCt), ct);

    public Task<IReadOnlyList<LoanEmiDto>> GetLoanEmisAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<LoanEmiDto>>(
            (service, operationCt) => service.GetLoanEmisAsync(operationCt), ct);

    public Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<SubscriptionDto>>(
            (service, operationCt) => service.GetSubscriptionsAsync(operationCt), ct);

    public Task<IReadOnlyList<RecurringExpenseDto>> GetRecurringExpensesAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<RecurringExpenseDto>>(
            (service, operationCt) => service.GetRecurringExpensesAsync(operationCt), ct);

    public Task<IReadOnlyList<IncomeSourceDto>> GetIncomeSourcesAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<IncomeSourceDto>>(
            (service, operationCt) => service.GetIncomeSourcesAsync(operationCt), ct);

    public Task<IReadOnlyList<RecurringInvestmentDto>> GetRecurringInvestmentsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<RecurringInvestmentDto>>(
            (service, operationCt) => service.GetRecurringInvestmentsAsync(operationCt), ct);

    public Task<IReadOnlyList<RecurringSavingDto>> GetRecurringSavingsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<RecurringSavingDto>>(
            (service, operationCt) => service.GetRecurringSavingsAsync(operationCt), ct);

    public Task<IReadOnlyList<AccountFundingRowDto>> GetAccountFundingAsync(DateOnly? selectedMonth = null, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<AccountFundingRowDto>>(
            (service, operationCt) => service.GetAccountFundingAsync(selectedMonth, operationCt), ct);

    public Task<IReadOnlyList<GoalProgressDto>> GetGoalsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<GoalProgressDto>>(
            (service, operationCt) => service.GetGoalsAsync(operationCt), ct);

    public Task UpdateIncomeSourceAsync(Guid id, IncomeSourceSetupDto income, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateIncomeSourceAsync(id, income, operationCt), ct);

    public Task ArchiveIncomeSourceAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveIncomeSourceAsync(id, operationCt), ct);

    public Task DeleteIncomeSourceAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteIncomeSourceAsync(id, operationCt), ct);

    public Task UpdateLoanEmiAsync(Guid id, LoanEmiSetupDto emi, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateLoanEmiAsync(id, emi, operationCt), ct);

    public Task SetLoanEmiActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SetLoanEmiActiveAsync(id, isActive, operationCt), ct);

    public Task ArchiveLoanEmiAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveLoanEmiAsync(id, operationCt), ct);

    public Task DeleteLoanEmiAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteLoanEmiAsync(id, operationCt), ct);

    public Task UpdateSubscriptionAsync(Guid id, SubscriptionSetupDto subscription, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateSubscriptionAsync(id, subscription, operationCt), ct);

    public Task SetSubscriptionActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SetSubscriptionActiveAsync(id, isActive, operationCt), ct);

    public Task CancelSubscriptionAsync(Guid id, SubscriptionCancellationDto cancellation, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.CancelSubscriptionAsync(id, cancellation, operationCt), ct);

    public Task UndoSubscriptionCancellationAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UndoSubscriptionCancellationAsync(id, operationCt), ct);

    public Task ArchiveSubscriptionAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveSubscriptionAsync(id, operationCt), ct);

    public Task DeleteSubscriptionAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteSubscriptionAsync(id, operationCt), ct);

    public Task UpdateRecurringExpenseAsync(Guid id, RecurringExpenseSetupDto expense, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateRecurringExpenseAsync(id, expense, operationCt), ct);

    public Task SetRecurringExpenseActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SetRecurringExpenseActiveAsync(id, isActive, operationCt), ct);

    public Task ArchiveRecurringExpenseAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveRecurringExpenseAsync(id, operationCt), ct);

    public Task DeleteRecurringExpenseAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteRecurringExpenseAsync(id, operationCt), ct);

    public Task AddRecurringInvestmentAsync(RecurringInvestmentSetupDto investment, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.AddRecurringInvestmentAsync(investment, operationCt), ct);

    public Task UpdateRecurringInvestmentAsync(Guid id, RecurringInvestmentSetupDto investment, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateRecurringInvestmentAsync(id, investment, operationCt), ct);

    public Task SetRecurringInvestmentActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SetRecurringInvestmentActiveAsync(id, isActive, operationCt), ct);

    public Task ArchiveRecurringInvestmentAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveRecurringInvestmentAsync(id, operationCt), ct);

    public Task DeleteRecurringInvestmentAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteRecurringInvestmentAsync(id, operationCt), ct);

    public Task AddRecurringSavingAsync(RecurringSavingSetupDto saving, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.AddRecurringSavingAsync(saving, operationCt), ct);

    public Task UpdateRecurringSavingAsync(Guid id, RecurringSavingSetupDto saving, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateRecurringSavingAsync(id, saving, operationCt), ct);

    public Task SetRecurringSavingActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SetRecurringSavingActiveAsync(id, isActive, operationCt), ct);

    public Task ArchiveRecurringSavingAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveRecurringSavingAsync(id, operationCt), ct);

    public Task DeleteRecurringSavingAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.DeleteRecurringSavingAsync(id, operationCt), ct);

    public Task SkipNextOccurrenceAsync(RecurringPlanKind kind, Guid scheduleId, string? reason = null, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.SkipNextOccurrenceAsync(kind, scheduleId, reason, operationCt), ct);

    public Task UndoLatestSkippedOccurrenceAsync(RecurringPlanKind kind, Guid scheduleId, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UndoLatestSkippedOccurrenceAsync(kind, scheduleId, operationCt), ct);

    public Task UpdateGoalAsync(Guid id, GoalSetupDto goal, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.UpdateGoalAsync(id, goal, operationCt), ct);

    public Task ArchiveGoalAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService>(
            (service, operationCt) => service.ArchiveGoalAsync(id, operationCt), ct);

    public Task<IReadOnlyList<ProjectionPointDto>> RunProjectionAsync(WhatIfScenarioDto? scenario = null, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOnePlanService, IReadOnlyList<ProjectionPointDto>>(
            (service, operationCt) => service.RunProjectionAsync(scenario, operationCt), ct);
}
