using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface IRecurringContributionService
{
    Task<IReadOnlyList<RecurringContributionDto>> GetHistoryAsync(
        Guid? scheduleId = null,
        CancellationToken ct = default);
    Task<Guid> RecordInvestmentAsync(
        Guid recurringInvestmentId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
    Task<Guid> RecordSavingAsync(
        Guid recurringSavingId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
}
