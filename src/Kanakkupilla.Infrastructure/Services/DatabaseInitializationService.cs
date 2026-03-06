using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Data;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Handles database schema creation and seed data loading.
/// Encapsulates direct EF Core access so the UI layer never touches Infrastructure directly.
/// Note: The caller (App.axaml.cs) already wraps this in Task.Run to avoid
/// SynchronizationContext deadlock — no need for Task.Run here.
/// </summary>
public sealed class DatabaseInitializationService : IDatabaseInitializationService
{
    private readonly KanakkupillaDbContext _db;
    private readonly IDailyTipService _tipService;

    public DatabaseInitializationService(KanakkupillaDbContext db, IDailyTipService tipService)
    {
        _db = db;
        _tipService = tipService;
    }

    public async Task InitializeAsync(Stream? seedDataStream = null, CancellationToken ct = default)
    {
        await _db.Database.EnsureCreatedAsync(ct);

        if (seedDataStream != null)
        {
            await _tipService.SeedTipsIfNeededAsync(seedDataStream, ct);
        }
    }
}
