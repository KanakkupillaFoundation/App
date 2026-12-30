using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface ISubscriptionRenewalService
{
    Task<IReadOnlyList<SubscriptionRenewalDto>> GetHistoryAsync(
        Guid? subscriptionId = null,
        CancellationToken ct = default);
    Task<Guid> RecordAsync(
        Guid subscriptionId,
        DateOnly occurrenceDate,
        CancellationToken ct = default);
}
