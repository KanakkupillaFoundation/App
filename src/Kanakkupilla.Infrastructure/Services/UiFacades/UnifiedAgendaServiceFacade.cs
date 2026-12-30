using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class UnifiedAgendaServiceFacade(ScopedDataOperationRunner runner) : IUnifiedAgendaService
{
    public Task<UnifiedAgendaDto> GetAsync(DateOnly anchorDate, AgendaPeriod period, CancellationToken ct = default)
        => runner.RunAsync<IUnifiedAgendaService, UnifiedAgendaDto>(
            (service, operationCt) => service.GetAsync(anchorDate, period, operationCt), ct);
}
