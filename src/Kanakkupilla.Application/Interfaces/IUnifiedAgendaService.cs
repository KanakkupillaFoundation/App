using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface IUnifiedAgendaService
{
    Task<UnifiedAgendaDto> GetAsync(
        DateOnly anchorDate,
        AgendaPeriod period,
        CancellationToken ct = default);
}
