using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class SubscriptionRenewalServiceFacade(ScopedDataOperationRunner runner) : ISubscriptionRenewalService
{
    public Task<IReadOnlyList<SubscriptionRenewalDto>> GetHistoryAsync(Guid? subscriptionId = null, CancellationToken ct = default)
        => runner.RunAsync<ISubscriptionRenewalService, IReadOnlyList<SubscriptionRenewalDto>>(
            (service, operationCt) => service.GetHistoryAsync(subscriptionId, operationCt), ct);

    public Task<Guid> RecordAsync(Guid subscriptionId, DateOnly occurrenceDate, CancellationToken ct = default)
        => runner.RunAsync<ISubscriptionRenewalService, Guid>(
            (service, operationCt) => service.RecordAsync(subscriptionId, occurrenceDate, operationCt), ct);
}
