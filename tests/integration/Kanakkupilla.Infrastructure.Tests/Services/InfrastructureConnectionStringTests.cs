using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class InfrastructureConnectionStringTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("device;Password=other;Pooling=False\"quoted'key")]
    public void RegisteredOptions_PreserveExactPathAndKeyWithoutChangingDefaultPooling(string? key)
    {
        var path = Path.Combine(Path.GetTempPath(), "profile;Mode=ReadOnly;Data Source=other\"name'", "local.db");
        SqlCipherTestRuntime.Configure();
        var services = new ServiceCollection().AddInfrastructure(path, key);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<KanakkupillaDbContext>>();
        var original = options.Extensions.OfType<RelationalOptionsExtension>().Single().ConnectionString;
        Assert.NotNull(original);
        var parsed = new SqliteConnectionStringBuilder(original);

        Assert.Equal(path, parsed.DataSource);
        Assert.Equal(string.IsNullOrEmpty(key) ? "" : key, parsed.Password);
        Assert.Equal(SqliteOpenMode.ReadWriteCreate, parsed.Mode);
        Assert.True(parsed.Pooling);
    }
}
