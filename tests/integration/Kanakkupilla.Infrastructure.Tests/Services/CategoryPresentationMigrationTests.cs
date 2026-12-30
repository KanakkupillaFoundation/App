using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class CategoryPresentationMigrationTests
{
    private const string PreviousMigration = "20260802193133_AddAccountWorkspaceThresholds";

    [Fact]
    public async Task Migration_PreservesProfileAndAddsGuardedPresentationOverlay()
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
        context.Users.Add(new User
        {
            Id = userId,
            DisplayName = "Existing profile",
            HasCompletedSetup = true,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.Equal("Existing profile", (await context.Users.SingleAsync()).DisplayName);
        Assert.Empty(await context.CategoryPresentationPreferences.ToListAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());

        var now = DateTime.UtcNow;
        context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            Nature = SpendingNature.Need,
            SearchAliasesJson = "[\"Lunch\"]",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        Assert.Equal("food", (await context.CategoryPresentationPreferences.SingleAsync()).CanonicalCategoryKey);

        context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TransactionType = TransactionType.Income,
            CanonicalCategoryKey = "salary",
            GroupKey = "earned-income",
            IconKey = "IconSalary",
            ColorHex = "#1B5E3B",
            IsVisible = true,
            Nature = SpendingNature.Want,
            SearchAliasesJson = "[]",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }
}
