using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class UserPreferenceResetServiceFacade(
    ScopedDataOperationRunner runner,
    ILiveExchangeRateService? liveExchangeRates = null,
    IOptionalGatewayConnectionService? gatewayConnection = null) : IUserPreferenceResetService
{
    public Task ResetAsync(CancellationToken ct = default)
        => runner.RunPreludeAsync(token => ResetCoreAsync(token), ct);

    private async Task ResetCoreAsync(CancellationToken ct)
    {
        var generation = runner.Generation;
        if (liveExchangeRates is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            var status = await liveExchangeRates.SetEnabledAsync(false, ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error == LiveExchangeRateError.SecureStorageUnavailable || status.Enabled)
                throw new InvalidOperationException(
                    "Exchange-rate updates could not be disabled. Other preferences were not reset.");
        }
        if (gatewayConnection is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            var status = await gatewayConnection.DisableAsync(ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error != GatewayConnectionError.None || status.ConsentEnabled)
                throw new InvalidOperationException(
                    "Gateway consent could not be disabled. Other preferences were not reset.");
        }
        await runner.RunForCurrentLifecycleAsync<IUserPreferenceResetService>(
            (service, operationCt) => service.ResetAsync(operationCt),
            ct, generation).ConfigureAwait(false);
    }
}
