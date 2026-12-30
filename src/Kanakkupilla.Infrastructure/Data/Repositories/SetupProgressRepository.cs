using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class SetupProgressRepository : ISetupProgressRepository
{
    private readonly KanakkupillaDbContext _context;

    private readonly DatabaseRequestConnection? _request;

    public SetupProgressRepository(KanakkupillaDbContext context,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public async Task<SetupProgress?> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.SetupProgress.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId, ct);

    public async Task AddAsync(SetupProgress progress, CancellationToken ct = default)
    {
        await _context.SetupProgress.AddAsync(progress, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(SetupProgress progress, CancellationToken ct = default)
    {
        var tracked = _context.SetupProgress.Local.FirstOrDefault(p => p.UserId == progress.UserId);
        if (tracked is not null && !ReferenceEquals(tracked, progress))
            _context.Entry(tracked).State = EntityState.Detached;

        _context.SetupProgress.Update(progress);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
