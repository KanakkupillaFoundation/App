using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Suggestion-only local cash-flow rules. Confirming records a ledger event;
/// this service never initiates or claims to initiate a bank payment.
/// </summary>
public interface ICashFlowAutomationService
{
    Task<CashFlowAutomationSummaryDto> GetSummaryAsync(
        DateOnly throughDate,
        CancellationToken ct = default);

    Task<Guid> CreateRuleAsync(
        CashFlowRuleSetupDto setup,
        CancellationToken ct = default);

    Task SetRuleEnabledAsync(
        Guid ruleId,
        bool isEnabled,
        CancellationToken ct = default);

    Task<Guid> ConfirmSuggestionAsync(
        Guid ruleId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);

    Task UndoConfirmedOccurrenceAsync(
        Guid transactionId,
        CancellationToken ct = default);
}
