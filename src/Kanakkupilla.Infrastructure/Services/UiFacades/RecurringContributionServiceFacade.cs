using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class RecurringContributionServiceFacade(ScopedDataOperationRunner runner) : IRecurringContributionService
{
    public Task<IReadOnlyList<RecurringContributionDto>> GetHistoryAsync(Guid? scheduleId = null, CancellationToken ct = default)
        => runner.RunAsync<IRecurringContributionService, IReadOnlyList<RecurringContributionDto>>(
            (service, operationCt) => service.GetHistoryAsync(scheduleId, operationCt), ct);

    public Task<Guid> RecordInvestmentAsync(Guid recurringInvestmentId, DateOnly occurrenceDate, CancellationToken ct = default)
        => runner.RunAsync<IRecurringContributionService, Guid>(
            (service, operationCt) => service.RecordInvestmentAsync(recurringInvestmentId, occurrenceDate, operationCt), ct);

    public Task<Guid> RecordSavingAsync(Guid recurringSavingId, DateOnly occurrenceDate, CancellationToken ct = default)
        => runner.RunAsync<IRecurringContributionService, Guid>(
            (service, operationCt) => service.RecordSavingAsync(recurringSavingId, occurrenceDate, operationCt), ct);
}
