using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Configurations;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data;

public sealed class KanakkupillaDbContext : DbContext
{
    public KanakkupillaDbContext(DbContextOptions<KanakkupillaDbContext> options,
        OriginalDatabaseOperationScope? originalOperationScope = null)
        : base(options) { OriginalOperationScope = originalOperationScope; }

    // Same scoped receiver only; not a SQL/native grant or physical-disposal override.
    internal OriginalDatabaseOperationScope? OriginalOperationScope { get; }

    public DbSet<FinancialTip> FinancialTips => Set<FinancialTip>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionSplit> TransactionSplits => Set<TransactionSplit>();
    public DbSet<StatementImport> StatementImports => Set<StatementImport>();
    public DbSet<StatementImportRow> StatementImportRows => Set<StatementImportRow>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<BudgetRevision> BudgetRevisions => Set<BudgetRevision>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<GoalRevision> GoalRevisions => Set<GoalRevision>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TransactionTag> TransactionTags => Set<TransactionTag>();
    public DbSet<TransactionCaptureDefault> TransactionCaptureDefaults => Set<TransactionCaptureDefault>();
    public DbSet<TransactionCaptureTemplate> TransactionCaptureTemplates => Set<TransactionCaptureTemplate>();
    public DbSet<MerchantAlias> MerchantAliases => Set<MerchantAlias>();
    public DbSet<CategoryPresentationPreference> CategoryPresentationPreferences =>
        Set<CategoryPresentationPreference>();
    public DbSet<StatementReviewDecision> StatementReviewDecisions => Set<StatementReviewDecision>();
    public DbSet<IncomeSource> IncomeSources => Set<IncomeSource>();
    public DbSet<LoanEmi> LoanEmis => Set<LoanEmi>();
    public DbSet<LoanEmiServicingEvent> LoanEmiServicingEvents => Set<LoanEmiServicingEvent>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<SubscriptionPriceChange> SubscriptionPriceChanges => Set<SubscriptionPriceChange>();
    public DbSet<SubscriptionLifecycleEvent> SubscriptionLifecycleEvents => Set<SubscriptionLifecycleEvent>();
    public DbSet<SubscriptionRenewal> SubscriptionRenewals => Set<SubscriptionRenewal>();
    public DbSet<RecurringExpense> RecurringExpenses => Set<RecurringExpense>();
    public DbSet<HouseholdMember> HouseholdMembers => Set<HouseholdMember>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<RecurringInvestment> RecurringInvestments => Set<RecurringInvestment>();
    public DbSet<RecurringSaving> RecurringSavings => Set<RecurringSaving>();
    public DbSet<RecurringContribution> RecurringContributions => Set<RecurringContribution>();
    public DbSet<RecurringOccurrenceSkip> RecurringOccurrenceSkips => Set<RecurringOccurrenceSkip>();
    public DbSet<FinancialAlert> FinancialAlerts => Set<FinancialAlert>();
    public DbSet<WhatIfScenario> WhatIfScenarios => Set<WhatIfScenario>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<SetupProgress> SetupProgress => Set<SetupProgress>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetOwnership> AssetOwnerships => Set<AssetOwnership>();
    public DbSet<AssetValuationSnapshot> AssetValuationSnapshots => Set<AssetValuationSnapshot>();
    public DbSet<Liability> Liabilities => Set<Liability>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // Explicit registration instead of ApplyConfigurationsFromAssembly()
        // to avoid assembly scanning — fully AOT/trimmer safe.
        modelBuilder.ApplyConfiguration(new FinancialTipConfiguration());
        modelBuilder.ApplyConfiguration(new UserConfiguration());
        modelBuilder.ApplyConfiguration(new AccountConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionSplitConfiguration());
        modelBuilder.ApplyConfiguration(new StatementImportConfiguration());
        modelBuilder.ApplyConfiguration(new StatementImportRowConfiguration());
        modelBuilder.ApplyConfiguration(new LedgerEntryConfiguration());
        modelBuilder.ApplyConfiguration(new BudgetConfiguration());
        modelBuilder.ApplyConfiguration(new BudgetRevisionConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringTransactionConfiguration());
        modelBuilder.ApplyConfiguration(new GoalConfiguration());
        modelBuilder.ApplyConfiguration(new GoalRevisionConfiguration());
        modelBuilder.ApplyConfiguration(new TagConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionTagConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionCaptureDefaultConfiguration());
        modelBuilder.ApplyConfiguration(new TransactionCaptureTemplateConfiguration());
        modelBuilder.ApplyConfiguration(new MerchantAliasConfiguration());
        modelBuilder.ApplyConfiguration(new CategoryPresentationPreferenceConfiguration());
        modelBuilder.ApplyConfiguration(new StatementReviewDecisionConfiguration());
        modelBuilder.ApplyConfiguration(new IncomeSourceConfiguration());
        modelBuilder.ApplyConfiguration(new LoanEmiConfiguration());
        modelBuilder.ApplyConfiguration(new LoanEmiServicingEventConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionPriceChangeConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionLifecycleEventConfiguration());
        modelBuilder.ApplyConfiguration(new SubscriptionRenewalConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringExpenseConfiguration());
        modelBuilder.ApplyConfiguration(new HouseholdMemberConfiguration());
        modelBuilder.ApplyConfiguration(new ExchangeRateConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringInvestmentConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringSavingConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringContributionConfiguration());
        modelBuilder.ApplyConfiguration(new RecurringOccurrenceSkipConfiguration());
        modelBuilder.ApplyConfiguration(new FinancialAlertConfiguration());
        modelBuilder.ApplyConfiguration(new WhatIfScenarioConfiguration());
        modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
        modelBuilder.ApplyConfiguration(new SetupProgressConfiguration());
        modelBuilder.ApplyConfiguration(new AssetConfiguration());
        modelBuilder.ApplyConfiguration(new AssetOwnershipConfiguration());
        modelBuilder.ApplyConfiguration(new AssetValuationSnapshotConfiguration());
        modelBuilder.ApplyConfiguration(new LiabilityConfiguration());
    }

    /// <remarks>
    /// Schema strategy: runtime initialization uses EF Core migrations.
    /// Tests may still create isolated in-memory schemas directly.
    /// </remarks>
}
