using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

public sealed class LocalNotificationDataAccess(ScopedDataOperationRunner runner)
    : ILocalNotificationDataAccess
{
    public Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct = default)
        => runner.RunAsync<ScopedNotificationDataService, LocalNotificationDataIdentity>(
            (service, operationCt) => service.GetIdentityAsync(operationCt), ct);

    public async Task<LocalNotificationDataSnapshot?> ReadAsync(LocalNotificationDataIdentity identity,
        CancellationToken ct = default)
    {
        try
        {
            return await runner.RunAsync<ScopedNotificationDataService, LocalNotificationDataSnapshot?>(
                (service, operationCt) => service.ReadAsync(identity, operationCt), ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && runner.Generation != identity.Generation)
        {
            return null;
        }
    }

    public async Task<bool> SetEnabledAsync(LocalNotificationDataIdentity identity, bool enabled,
        CancellationToken ct = default)
    {
        try
        {
            return await runner.RunAsync<ScopedNotificationDataService, bool>(
                (service, operationCt) => service.SetEnabledAsync(identity, enabled, operationCt), ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && runner.Generation != identity.Generation)
        {
            return false;
        }
    }
}
