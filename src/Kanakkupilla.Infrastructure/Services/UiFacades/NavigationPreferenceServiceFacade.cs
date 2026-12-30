using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class NavigationPreferenceServiceFacade(ScopedDataOperationRunner runner) : INavigationPreferenceService
{
    public Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default)
        => runner.RunAsync<INavigationPreferenceService, NavigationLayoutDto>(
            (service, operationCt) => service.GetLayoutAsync(operationCt), ct);

    public Task SaveLayoutAsync(IReadOnlyList<string> slotFeatureIds, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<INavigationPreferenceService>(
            (service, operationCt) => service.SaveLayoutAsync(slotFeatureIds, operationCt), ct);
}
