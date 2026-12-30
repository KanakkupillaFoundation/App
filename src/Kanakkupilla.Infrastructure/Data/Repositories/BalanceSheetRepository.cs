using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

/// <summary>
/// EF persistence for the balance-sheet aggregate. Valuations expose only an append operation.
/// </summary>
public sealed class BalanceSheetRepository : IBalanceSheetRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;

    public BalanceSheetRepository(KanakkupillaDbContext context, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public async Task<IReadOnlyList<Asset>> GetAssetsByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await AssetQuery()
            .Where(asset => asset.UserId == userId)
            .OrderBy(asset => asset.IsArchived)
            .ThenBy(asset => asset.Name)
            .ToListAsync(ct);

    public async Task<Asset?> GetAssetByIdAsync(
        Guid userId,
        Guid assetId,
        CancellationToken ct = default)
        => await AssetQuery().FirstOrDefaultAsync(
            asset => asset.UserId == userId && asset.Id == assetId,
            ct);

    public async Task AddAssetAsync(
        Asset asset,
        IReadOnlyCollection<AssetOwnership> ownerships,
        AssetValuationSnapshot? initialValuation,
        CancellationToken ct = default)
    {
        await _context.Assets.AddAsync(asset, ct);
        await _context.AssetOwnerships.AddRangeAsync(ownerships, ct);
        if (initialValuation is not null)
            await _context.AssetValuationSnapshots.AddAsync(initialValuation, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAssetAsync(
        Asset asset,
        IReadOnlyCollection<AssetOwnership>? replacementOwnerships,
        CancellationToken ct = default)
    {
        _context.Entry(asset).State = EntityState.Modified;

        if (replacementOwnerships is not null)
        {
            var existing = await _context.AssetOwnerships
                .Where(ownership => ownership.AssetId == asset.Id)
                .ToListAsync(ct);
            _context.AssetOwnerships.RemoveRange(existing);
            await _context.AssetOwnerships.AddRangeAsync(replacementOwnerships, ct);
        }

        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task AddValuationAsync(
        AssetValuationSnapshot valuation,
        CancellationToken ct = default)
    {
        await _context.AssetValuationSnapshots.AddAsync(valuation, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Liability>> GetLiabilitiesByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await _context.Liabilities.AsNoTracking()
            .Include(liability => liability.SecuredAsset)
            .Include(liability => liability.LoanEmi)
            .Where(liability => liability.UserId == userId)
            .OrderBy(liability => liability.IsArchived)
            .ThenBy(liability => liability.Name)
            .ToListAsync(ct);

    public async Task<Liability?> GetLiabilityByIdAsync(
        Guid userId,
        Guid liabilityId,
        CancellationToken ct = default)
        => await _context.Liabilities.AsNoTracking()
            .Include(liability => liability.SecuredAsset)
            .Include(liability => liability.LoanEmi)
            .FirstOrDefaultAsync(
                liability => liability.UserId == userId && liability.Id == liabilityId,
                ct);

    public async Task AddLiabilityAsync(Liability liability, CancellationToken ct = default)
    {
        await _context.Liabilities.AddAsync(liability, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateLiabilityAsync(Liability liability, CancellationToken ct = default)
    {
        _context.Entry(liability).State = EntityState.Modified;
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    private IQueryable<Asset> AssetQuery()
        => _context.Assets.AsNoTracking()
            .AsSplitQuery()
            .Include(asset => asset.Ownerships)
                .ThenInclude(ownership => ownership.HouseholdMember)
            .Include(asset => asset.Valuations);
}
