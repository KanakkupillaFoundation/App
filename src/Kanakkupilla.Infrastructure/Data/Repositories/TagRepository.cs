using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class TagRepository : ITagRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;

    public TagRepository(KanakkupillaDbContext context, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public async Task<Tag?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await _context.Tags.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<IReadOnlyList<Tag>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var idList = ids.ToList();
        if (idList.Count == 0) return [];

        return await _context.Tags.AsNoTracking()
            .Where(t => idList.Contains(t.Id))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default)
        => await _context.Tags.AsNoTracking()
            .OrderBy(t => t.Name)
            .ToListAsync(ct);

    public async Task<Tag?> GetByNameAsync(string name, CancellationToken ct = default)
        => await _context.Tags.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Name == name, ct);

    public async Task AddAsync(Tag tag, CancellationToken ct = default)
    {
        await _context.Tags.AddAsync(tag, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Tag tag, CancellationToken ct = default)
    {
        _context.Tags.Update(tag);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var tag = await _context.Tags.FindAsync([id], ct);
        if (tag is not null)
        {
            _context.Tags.Remove(tag);
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
    }
}
