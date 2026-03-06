using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data;

public sealed class KanakkupillaDbContext : DbContext
{
    public KanakkupillaDbContext(DbContextOptions<KanakkupillaDbContext> options)
        : base(options) { }

    public DbSet<FinancialTip> FinancialTips => Set<FinancialTip>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TransactionTag> TransactionTags => Set<TransactionTag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Explicit registration instead of ApplyConfigurationsFromAssembly()
        // to avoid assembly scanning — fully AOT/trimmer safe.
        modelBuilder.ApplyConfiguration(new FinancialTipConfiguration());
        modelBuilder.ApplyConfiguration(new UserConfiguration());
        modelBuilder.ApplyConfiguration(new AccountConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionConfiguration());
        modelBuilder.ApplyConfiguration(new BudgetConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new GoalConfiguration());
        modelBuilder.ApplyConfiguration(new TagConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionTagConfiguration());
    }

    /// <remarks>
    /// Schema strategy: EnsureCreatedAsync() is used because the app is pre-production.
    /// Before shipping schema changes:
    /// 1. dotnet ef migrations add Initial -p src/Kanakkupilla.Infrastructure
    /// 2. Replace EnsureCreatedAsync() with MigrateAsync() in DatabaseInitializationService
    /// 3. Test with existing database — migration should be a no-op for current schema
    /// </remarks>
}
