using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly DatabaseRequestConnection? _request;

    public UserRepository(KanakkupillaDbContext context, TimeProvider timeProvider, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<User?> GetAsync(CancellationToken ct = default)
        => await _context.Users.FirstOrDefaultAsync(ct);

    public async Task AddAsync(User user, CancellationToken ct = default)
    {
        await _context.Users.AddAsync(user, ct);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(User user, CancellationToken ct = default)
    {
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _context.Users.Update(user);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
