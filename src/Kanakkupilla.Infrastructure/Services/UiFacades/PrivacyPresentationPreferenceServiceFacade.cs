using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PrivacyPresentationPreferenceServiceFacade(ScopedDataOperationRunner runner) : IPrivacyPresentationPreferenceService
{
    public Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default)
        => runner.RunAsync<IPrivacyPresentationPreferenceService, bool>(
            (service, operationCt) => service.GetAmountsHiddenAsync(operationCt), ct);

    public Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPrivacyPresentationPreferenceService>(
            (service, operationCt) => service.SetAmountsHiddenAsync(hidden, operationCt), ct);
}
