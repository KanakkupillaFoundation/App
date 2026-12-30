using System.Text;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class ProtectedLocalDatabaseRecoveryVerificationTests : IDisposable
{
    private const string ValidPassphrase = "wave411-verified-sqlcipher-passphrase";
    private const string WrongPassphrase = "wave411-wrong-sqlcipher-passphrase";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"kanakkupilla-recovery-verify-{Guid.NewGuid():N}");

    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");

    public ProtectedLocalDatabaseRecoveryVerificationTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task VerifyDatabaseOpensWithKey_accepts_matching_passphrase_and_rejects_wrong_or_missing_targets()
    {
        SqlCipherTestRuntime.Configure();

        var services = new ServiceCollection();
        services.AddInfrastructure(DatabasePath, ValidPassphrase);
        await using (var provider = services.BuildServiceProvider())
        await using (var scope = provider.CreateAsyncScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
            await initializer.InitializeSchemaAsync();

            var dbContext = scope.ServiceProvider.GetRequiredService<KanakkupillaDbContext>();
            Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        }

        Assert.True(File.Exists(DatabasePath));
        var header = new byte[16];
        await using (var stream = File.OpenRead(DatabasePath))
        {
            await stream.ReadExactlyAsync(header);
        }
        Assert.NotEqual("SQLite format 3\0", Encoding.ASCII.GetString(header));

        var snapshotBeforeVerification = await File.ReadAllBytesAsync(DatabasePath);

        Assert.True(ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(DatabasePath, ValidPassphrase));
        Assert.False(ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(DatabasePath, WrongPassphrase));
        Assert.False(ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(DatabasePath, string.Empty));
        Assert.False(ProtectedLocalDatabaseRegistration.VerifyDatabaseOpensWithKey(
            Path.Combine(_directory, "nonexistent.db"),
            ValidPassphrase));

        var snapshotAfterVerification = await File.ReadAllBytesAsync(DatabasePath);
        Assert.Equal(snapshotBeforeVerification, snapshotAfterVerification);
    }
}
