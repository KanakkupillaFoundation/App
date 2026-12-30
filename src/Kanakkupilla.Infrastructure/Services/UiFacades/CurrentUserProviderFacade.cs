using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class CurrentUserProviderFacade(ScopedDataOperationRunner runner) : ICurrentUserProvider
{
    public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        => runner.RunAsync<ICurrentUserProvider, CurrentUserSnapshot>(
            (service, operationCt) => service.GetSnapshotAsync(operationCt), ct);

    public Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
        => runner.RunAsync<ICurrentUserProvider, Guid?>(
            (service, operationCt) => service.GetUserIdAsync(operationCt), ct);

    public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
        => runner.RunAsync<ICurrentUserProvider, Currency>(
            (service, operationCt) => service.GetPreferredCurrencyAsync(operationCt), ct);
}
