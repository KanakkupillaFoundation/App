using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Canonical balance-sheet use cases. All values stay local and every conversion exposes provenance.
/// </summary>
public interface IBalanceSheetService
{
    Task<BalanceSheetSnapshotDto> GetSnapshotAsync(CancellationToken ct = default);
    Task<AssetDetailDto?> GetAssetAsync(Guid assetId, CancellationToken ct = default);
    Task<Guid> CreateAssetAsync(CreateAssetDto input, CancellationToken ct = default);
    Task UpdateAssetAsync(Guid assetId, UpdateAssetDto input, CancellationToken ct = default);
    Task ArchiveAssetAsync(Guid assetId, CancellationToken ct = default);
    Task<Guid> RecordValuationAsync(
        Guid assetId,
        AssetValuationInputDto input,
        Guid? supersedesSnapshotId = null,
        CancellationToken ct = default);
    Task<Guid> CreateLiabilityAsync(SaveLiabilityDto input, CancellationToken ct = default);
    Task UpdateLiabilityAsync(Guid liabilityId, SaveLiabilityDto input, CancellationToken ct = default);
    Task ArchiveLiabilityAsync(Guid liabilityId, CancellationToken ct = default);
}
