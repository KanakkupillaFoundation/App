using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class RecurringLifecyclePersistenceTests
{
    private const string PreviousMigration = "20260719154355_AddCanonicalOpeningBalances";

    [Fact]
    public async Task Migration_PreservesLegacyInactiveRowsAsArchived()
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
        context.Users.Add(new User { Id = userId, DisplayName = "Lifecycle migration" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var subscriptionId = Guid.NewGuid();
        var expenseId = Guid.NewGuid();
        var investmentId = Guid.NewGuid();
        var savingId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Subscriptions"
                ("Id", "UserId", "Name", "Category", "Amount", "Currency",
                 "BillingFrequency", "EveryNMonths", "NextBillingDate", "IsEssential",
                 "IsActive", "CreatedAtUtc")
            VALUES
                ({subscriptionId}, {userId}, {"Legacy subscription"}, {"media"}, {499m},
                 {"INR"}, {"Monthly"}, {1}, {new DateOnly(2026, 7, 1)}, {false}, {false}, {now});

            INSERT INTO "RecurringExpenses"
                ("Id", "UserId", "Name", "Category", "Amount", "Currency", "Frequency",
                 "EveryNMonths", "StartDate", "IsActive", "CreatedAtUtc")
            VALUES
                ({expenseId}, {userId}, {"Legacy expense"}, {"home"}, {5000m}, {"INR"},
                 {"Monthly"}, {1}, {new DateOnly(2026, 1, 1)}, {false}, {now});

            INSERT INTO "RecurringInvestments"
                ("Id", "UserId", "Name", "AssetClass", "Amount", "Currency",
                 "EveryNMonths", "IsActive", "CreatedAtUtc")
            VALUES
                ({investmentId}, {userId}, {"Legacy investment"}, {"fund"}, {3000m},
                 {"INR"}, {1}, {false}, {now});

            INSERT INTO "RecurringSavings"
                ("Id", "UserId", "Name", "Amount", "Currency", "EveryNMonths",
                 "IsActive", "CreatedAtUtc")
            VALUES
                ({savingId}, {userId}, {"Legacy saving"}, {2000m}, {"INR"}, {1}, {false}, {now});
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.True((await context.Subscriptions.SingleAsync(row => row.Id == subscriptionId)).IsArchived);
        Assert.True((await context.RecurringExpenses.SingleAsync(row => row.Id == expenseId)).IsArchived);
        Assert.True((await context.RecurringInvestments.SingleAsync(row => row.Id == investmentId)).IsArchived);
        Assert.True((await context.RecurringSavings.SingleAsync(row => row.Id == savingId)).IsArchived);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Subscriptions\" SET \"IsActive\" = {true} WHERE \"Id\" = {subscriptionId}"));
    }

    [Fact]
    public async Task LatestSchema_AllowsPausedButRejectsArchivedActiveRows()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var userId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Lifecycle checks" });
        context.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = "Paused plan",
            Category = "media",
            Amount = 100m,
            NextBillingDate = new DateOnly(2026, 8, 1),
            IsActive = false,
            IsArchived = false,
        });
        await context.SaveChangesAsync();

        context.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = "Invalid lifecycle",
            Category = "media",
            Amount = 100m,
            NextBillingDate = new DateOnly(2026, 8, 1),
            IsActive = true,
            IsArchived = true,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }
}
