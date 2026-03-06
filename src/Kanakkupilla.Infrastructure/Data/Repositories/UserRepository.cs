using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;

    public UserRepository(KanakkupillaDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    public async Task<User?> GetAsync(CancellationToken ct = default)
        => await _context.Users.AsNoTracking().FirstOrDefaultAsync(ct);

    public async Task AddAsync(User user, CancellationToken ct = default)
    {
        await _context.Users.AddAsync(user, ct);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(User user, CancellationToken ct = default)
    {
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Users.Update(user);
        await _context.SaveChangesAsync(ct);
    }
}
