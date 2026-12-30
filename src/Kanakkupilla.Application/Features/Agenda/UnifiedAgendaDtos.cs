using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public enum AgendaPeriod
{
    Day = 0,
    Week = 1,
    Month = 2,
}

public enum AgendaItemKind
{
    Income = 0,
    RecurringExpense = 1,
    LoanEmi = 2,
    Subscription = 3,
    RecurringSaving = 4,
    RecurringInvestment = 5,
    GoalReview = 6,
}

public enum AgendaAmountDirection
{
    None = 0,
    Inflow = 1,
    Outflow = 2,
    Allocation = 3,
}

public enum AgendaAction
{
    None = 0,
    RecordLoanPayment = 1,
    RecordSubscriptionRenewal = 2,
    RecordSavingContribution = 3,
    RecordInvestmentContribution = 4,
    ReviewGoal = 5,
}

public sealed record AgendaDateRangeDto(DateOnly StartDate, DateOnly EndDate);

public sealed record UnifiedAgendaItemDto(
    string OccurrenceKey,
    AgendaItemKind Kind,
    Guid SourceId,
    string Title,
    DateOnly OccurrenceDate,
    decimal? Amount,
    Currency? Currency,
    AgendaAmountDirection AmountDirection,
    bool IsOverdue,
    AgendaAction Action,
    bool CanActNow,
    string Context);

public sealed record UnifiedAgendaDto(
    DateOnly Today,
    AgendaPeriod Period,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    IReadOnlyList<UnifiedAgendaItemDto> Items,
    int OverdueCount,
    bool IsTruncated);
