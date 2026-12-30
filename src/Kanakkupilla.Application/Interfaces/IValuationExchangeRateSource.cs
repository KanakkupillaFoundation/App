using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>Reads cached or manual current-valuation rates without starting or awaiting HTTP.</summary>
public interface IValuationExchangeRateSource
{
    Task<ValuationExchangeRateSnapshotDto> GetSnapshotAsync(Guid userId, CancellationToken ct = default);
}
