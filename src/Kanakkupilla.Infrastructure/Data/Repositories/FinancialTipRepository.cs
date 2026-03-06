using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class FinancialTipRepository : IFinancialTipRepository
{
    private readonly KanakkupillaDbContext _context;
    private DbSet<FinancialTip> DbSet => _context.FinancialTips;

    public FinancialTipRepository(KanakkupillaDbContext context)
    {
        _context = context;
    }

    public async Task<int> GetCountAsync(CancellationToken ct = default)
        => await DbSet.CountAsync(ct);

    public async Task<IReadOnlyList<FinancialTip>> GetTodaysShownAsync(DateOnly today, CancellationToken ct = default)
        => await DbSet.AsNoTracking()
            .Where(t => t.ShownDate == today)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FinancialTip>> GetRandomUnshownAsync(int count, CancellationToken ct = default)
    {
        // Loads all unshown IDs into memory for C# randomization.
        // Acceptable for ~100 tips. If >10K, use SQL RANDOM() or reservoir sampling.
        // EF.Functions.Random() is avoided for trimmer safety on iOS.
        var unshownIds = await DbSet
            .Where(t => !t.IsShown)
            .Select(t => t.Id)
            .ToListAsync(ct);

        var selectedIds = unshownIds.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();

        return await DbSet
            .Where(t => selectedIds.Contains(t.Id))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<FinancialTip>> GetRandomUnshownExcludingAsync(int count, IEnumerable<int> excludeIds, CancellationToken ct = default)
    {
        var excluded = excludeIds.ToList();

        var candidateIds = await DbSet
            .Where(t => !t.IsShown && !excluded.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(ct);

        var selectedIds = candidateIds.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();

        return await DbSet
            .Where(t => selectedIds.Contains(t.Id))
            .ToListAsync(ct);
    }

    public async Task MarkAsShownAsync(IEnumerable<int> tipIds, DateOnly date, CancellationToken ct = default)
    {
        var ids = tipIds.ToList();
        if (ids.Count == 0)
            return;

        var tips = await DbSet
            .Where(t => ids.Contains(t.Id))
            .ToListAsync(ct);

        foreach (var tip in tips)
        {
            tip.IsShown = true;
            tip.ShownDate = date;
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task BulkInsertAsync(IEnumerable<FinancialTip> tips, CancellationToken ct = default)
    {
        await DbSet.AddRangeAsync(tips, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task ResetAllShownAsync(CancellationToken ct = default)
    {
        // Use traditional update instead of ExecuteUpdateAsync for trimmer safety on iOS
        var shown = await DbSet.Where(t => t.IsShown).ToListAsync(ct);
        foreach (var tip in shown)
        {
            tip.IsShown = false;
            tip.ShownDate = null;
        }
        await _context.SaveChangesAsync(ct);
    }
}
