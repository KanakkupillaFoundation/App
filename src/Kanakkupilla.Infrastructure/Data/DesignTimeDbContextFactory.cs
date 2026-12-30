using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kanakkupilla.Infrastructure.Data;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<KanakkupillaDbContext>
{
    public KanakkupillaDbContext CreateDbContext(string[] args)
    {
        SqlCipherRuntime.Configure(SqlCipherProviderMode.Dynamic);
        SqlCipherRuntime.EnsureInitialized();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite("Data Source=kanakkupilla-design-time.db")
            .Options;

        return new KanakkupillaDbContext(options);
    }
}
