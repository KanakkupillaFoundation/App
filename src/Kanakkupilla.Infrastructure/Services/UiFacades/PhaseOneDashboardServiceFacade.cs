using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PhaseOneDashboardServiceFacade(ScopedDataOperationRunner runner) : IPhaseOneDashboardService
{
    public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneDashboardService, DashboardSummaryDto>(
            (service, operationCt) => service.GetSummaryAsync(operationCt), ct);
}
