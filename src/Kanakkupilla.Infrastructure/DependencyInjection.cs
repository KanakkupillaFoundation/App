using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers Infrastructure services: DbContext, repositories, and application services.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="dbPath">Path to the SQLite database file.</param>
    /// <param name="encryptionKey">
    /// Optional SQLCipher encryption key. When provided, the connection string includes
    /// "Password={key}" for at-rest encryption (DPDPA 2023 compliance).
    /// When null, the database is unencrypted (suitable for tests / development).
    /// </param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, string dbPath, string? encryptionKey = null)
    {
        var connectionString = string.IsNullOrEmpty(encryptionKey)
            ? $"Data Source={dbPath}"
            : $"Data Source={dbPath};Password={encryptionKey}";

        services.AddDbContext<KanakkupillaDbContext>(options =>
            options.UseSqlite(connectionString));

        // Repositories
        services.AddScoped<IFinancialTipRepository, FinancialTipRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IBudgetRepository, BudgetRepository>();
        services.AddScoped<IRecurringTransactionRepository, RecurringTransactionRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<ITagRepository, TagRepository>();

        // Shared providers
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUserProvider, CurrentUserProvider>();

        // Application services
        services.AddScoped<IDailyTipService, DailyTipService>();
        services.AddScoped<IDatabaseInitializationService, DatabaseInitializationService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<IGoalService, GoalService>();
        services.AddScoped<IRecurringTransactionService, RecurringTransactionService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IExportService, ExportService>();

        return services;
    }
}
