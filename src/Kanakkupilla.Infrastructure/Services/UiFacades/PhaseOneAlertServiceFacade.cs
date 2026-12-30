using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PhaseOneAlertServiceFacade(ScopedDataOperationRunner runner) : IPhaseOneAlertService
{
    public Task<IReadOnlyList<FinancialAlertDto>> GetActiveAlertsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneAlertService, IReadOnlyList<FinancialAlertDto>>(
            (service, operationCt) => service.GetActiveAlertsAsync(operationCt), ct);

    public Task DismissAlertAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneAlertService>(
            (service, operationCt) => service.DismissAlertAsync(id, operationCt), ct);
}
