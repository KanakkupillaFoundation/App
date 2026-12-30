using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class BalanceSheetServiceFacade(ScopedDataOperationRunner runner) : IBalanceSheetService
{
    public Task<BalanceSheetSnapshotDto> GetSnapshotAsync(CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService, BalanceSheetSnapshotDto>(
            (service, operationCt) => service.GetSnapshotAsync(operationCt), ct);

    public Task<AssetDetailDto?> GetAssetAsync(Guid assetId, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService, AssetDetailDto?>(
            (service, operationCt) => service.GetAssetAsync(assetId, operationCt), ct);

    public Task<Guid> CreateAssetAsync(CreateAssetDto input, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService, Guid>(
            (service, operationCt) => service.CreateAssetAsync(input, operationCt), ct);

    public Task UpdateAssetAsync(Guid assetId, UpdateAssetDto input, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService>(
            (service, operationCt) => service.UpdateAssetAsync(assetId, input, operationCt), ct);

    public Task ArchiveAssetAsync(Guid assetId, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService>(
            (service, operationCt) => service.ArchiveAssetAsync(assetId, operationCt), ct);

    public Task<Guid> RecordValuationAsync(Guid assetId, AssetValuationInputDto input, Guid? supersedesSnapshotId = null, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService, Guid>(
            (service, operationCt) => service.RecordValuationAsync(assetId, input, supersedesSnapshotId, operationCt), ct);

    public Task<Guid> CreateLiabilityAsync(SaveLiabilityDto input, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService, Guid>(
            (service, operationCt) => service.CreateLiabilityAsync(input, operationCt), ct);

    public Task UpdateLiabilityAsync(Guid liabilityId, SaveLiabilityDto input, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService>(
            (service, operationCt) => service.UpdateLiabilityAsync(liabilityId, input, operationCt), ct);

    public Task ArchiveLiabilityAsync(Guid liabilityId, CancellationToken ct = default)
        => runner.RunAsync<IBalanceSheetService>(
            (service, operationCt) => service.ArchiveLiabilityAsync(liabilityId, operationCt), ct);
}
