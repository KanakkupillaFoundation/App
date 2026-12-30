using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>Persistence boundary for the balance-sheet aggregate.</summary>
public interface IBalanceSheetRepository
{
    Task<IReadOnlyList<Asset>> GetAssetsByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<Asset?> GetAssetByIdAsync(Guid userId, Guid assetId, CancellationToken ct = default);
    Task AddAssetAsync(
        Asset asset,
        IReadOnlyCollection<AssetOwnership> ownerships,
        AssetValuationSnapshot? initialValuation,
        CancellationToken ct = default);
    Task UpdateAssetAsync(
        Asset asset,
        IReadOnlyCollection<AssetOwnership>? replacementOwnerships,
        CancellationToken ct = default);
    Task AddValuationAsync(AssetValuationSnapshot valuation, CancellationToken ct = default);
    Task<IReadOnlyList<Liability>> GetLiabilitiesByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<Liability?> GetLiabilityByIdAsync(Guid userId, Guid liabilityId, CancellationToken ct = default);
    Task AddLiabilityAsync(Liability liability, CancellationToken ct = default);
    Task UpdateLiabilityAsync(Liability liability, CancellationToken ct = default);
}
