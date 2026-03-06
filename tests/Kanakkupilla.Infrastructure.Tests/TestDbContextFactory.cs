using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests;

/// <summary>
/// Creates a fresh in-memory KanakkupillaDbContext for each test.
/// Each call gets a unique database name to ensure test isolation.
/// </summary>
internal static class TestDbContextFactory
{
    public static KanakkupillaDbContext Create()
    {
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        var context = new KanakkupillaDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }
}

