using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests;

internal static class LegacyMigrationSeeder
{
    public static Task InsertAccountAsync(
        KanakkupillaDbContext context,
        Guid userId,
        Guid accountId,
        string name,
        AccountType accountType = AccountType.Savings,
        Currency currency = Currency.INR,
        decimal initialBalance = 0m,
        DateTime? createdAtUtc = null)
        => InsertAccountAsync(context, new Account
        {
            Id = accountId,
            UserId = userId,
            Name = name,
            AccountType = accountType,
            Currency = currency,
            InitialBalance = initialBalance,
            CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow,
        });

    public static async Task InsertAccountAsync(
        KanakkupillaDbContext context,
        Account account)
    {
        if (!context.Database.IsRelational())
        {
            context.Accounts.Add(account);
            await context.SaveChangesAsync();
            return;
        }

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Accounts"
                ("Id", "UserId", "Name", "AccountType", "Currency", "InitialBalance",
                 "IconKey", "IsArchived", "CreatedAtUtc", "LastModifiedAtUtc", "SortOrder")
            VALUES
                ({account.Id}, {account.UserId}, {account.Name}, {account.AccountType.ToString()},
                 {account.Currency.ToString()}, {account.InitialBalance}, {account.IconKey},
                 {account.IsArchived}, {account.CreatedAtUtc}, {account.LastModifiedAtUtc},
                 {account.SortOrder})
            """);
    }
}
