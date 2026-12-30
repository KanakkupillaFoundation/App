using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class CashFlowAutomationServiceFacade(ScopedDataOperationRunner runner) : ICashFlowAutomationService
{
    public Task<CashFlowAutomationSummaryDto> GetSummaryAsync(DateOnly throughDate, CancellationToken ct = default)
        => runner.RunAsync<ICashFlowAutomationService, CashFlowAutomationSummaryDto>(
            (service, operationCt) => service.GetSummaryAsync(throughDate, operationCt), ct);

    public Task<Guid> CreateRuleAsync(CashFlowRuleSetupDto setup, CancellationToken ct = default)
        => runner.RunAsync<ICashFlowAutomationService, Guid>(
            (service, operationCt) => service.CreateRuleAsync(setup, operationCt), ct);

    public Task SetRuleEnabledAsync(Guid ruleId, bool isEnabled, CancellationToken ct = default)
        => runner.RunAsync<ICashFlowAutomationService>(
            (service, operationCt) => service.SetRuleEnabledAsync(ruleId, isEnabled, operationCt), ct);

    public Task<Guid> ConfirmSuggestionAsync(Guid ruleId, DateOnly occurrenceDate, CancellationToken ct = default)
        => runner.RunAsync<ICashFlowAutomationService, Guid>(
            (service, operationCt) => service.ConfirmSuggestionAsync(ruleId, occurrenceDate, operationCt), ct);

    public Task UndoConfirmedOccurrenceAsync(Guid transactionId, CancellationToken ct = default)
        => runner.RunAsync<ICashFlowAutomationService>(
            (service, operationCt) => service.UndoConfirmedOccurrenceAsync(transactionId, operationCt), ct);
}
