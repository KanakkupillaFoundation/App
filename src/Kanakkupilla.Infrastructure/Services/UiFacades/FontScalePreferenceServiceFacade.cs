using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class FontScalePreferenceServiceFacade(ScopedDataOperationRunner runner) : IFontScalePreferenceService
{
    public Task<double> GetScaleAsync(CancellationToken ct = default)
        => runner.RunAsync<IFontScalePreferenceService, double>(
            (service, operationCt) => service.GetScaleAsync(operationCt), ct);

    public Task SetScaleAsync(double scale, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IFontScalePreferenceService>(
            (service, operationCt) => service.SetScaleAsync(scale, operationCt), ct);
}
