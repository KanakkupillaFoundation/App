using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record CashFlowRuleSetupDto(
    Guid AccountId,
    decimal Amount,
    TransactionType TransactionType,
    string Category,
    Frequency Frequency,
    DateOnly StartDate,
    string? Note = null,
    int? DayOfMonth = null,
    DateOnly? EndDate = null);

public sealed record CashFlowRuleDto(
    Guid Id,
    string AccountName,
    decimal Amount,
    Currency Currency,
    TransactionType TransactionType,
    string Category,
    string Trigger,
    string Conditions,
    string ProposedAction,
    bool IsEnabled,
    DateOnly? NextOccurrenceDate);

public sealed record CashFlowSuggestionDto(
    Guid RuleId,
    DateOnly OccurrenceDate,
    string AccountName,
    decimal Amount,
    Currency Currency,
    TransactionType TransactionType,
    string Category,
    string Explanation);

public sealed record CashFlowAuditDto(
    Guid Id,
    string Action,
    string Summary,
    DateTime CreatedAtUtc,
    Guid? TransactionId,
    bool CanUndo);

public sealed record TimeReclaimedDto(
    int HandledEventCount,
    int EstimatedMinutes,
    decimal EstimatedHours,
    string Formula,
    string ChangeExplanation);

public sealed record CashFlowAutomationSummaryDto(
    IReadOnlyList<CashFlowRuleDto> Rules,
    IReadOnlyList<CashFlowSuggestionDto> Suggestions,
    IReadOnlyList<CashFlowAuditDto> AuditHistory,
    TimeReclaimedDto TimeReclaimed);
