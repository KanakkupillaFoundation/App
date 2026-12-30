using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class BudgetRevisionRepository : IBudgetRevisionRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;

    public BudgetRevisionRepository(KanakkupillaDbContext context, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public async Task<IReadOnlyList<BudgetRevision>> GetByBudgetIdAsync(
        Guid budgetId,
        CancellationToken ct = default)
        => await _context.BudgetRevisions.AsNoTracking()
            .Where(revision => revision.BudgetId == budgetId)
            .OrderBy(revision => revision.Sequence)
            .ToListAsync(ct);

    public async Task AddAsync(BudgetRevision revision, CancellationToken ct = default)
    {
        await _context.BudgetRevisions.AddAsync(revision, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
