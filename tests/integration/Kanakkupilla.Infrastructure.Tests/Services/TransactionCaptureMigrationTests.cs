using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class TransactionCaptureMigrationTests
{
    private const string PreviousMigration = "20260801230238_AddPrivacyPresentationPreference";

    [Fact]
    public async Task Migration_PreservesExistingProfileAndAddsGuardedPreferenceTables()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User
        {
            Id = userId,
            DisplayName = "Existing profile",
            CreatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(
            context,
            userId,
            accountId,
            "Existing account");

        await migrator.MigrateAsync();

        Assert.Equal("Existing account", (await context.Accounts.SingleAsync()).Name);
        Assert.Empty(await context.TransactionCaptureDefaults.ToListAsync());
        Assert.Empty(await context.TransactionCaptureTemplates.ToListAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());

        context.TransactionCaptureTemplates.Add(new TransactionCaptureTemplate
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = "Malformed transfer",
            Amount = 100m,
            TransactionType = TransactionType.Transfer,
            AccountId = accountId,
            Category = "transfer",
            TransferToAccountId = null,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }
}
