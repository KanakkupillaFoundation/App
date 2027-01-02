using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Media;
using Innvt.Framework.Contracts.Crypto;
using Innvt.Framework.Core.Lifecycle;
using Innvt.Framework.Core.Media;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Lifecycle;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Ai;
using Kanakkupilla.Infrastructure.Services.ExchangeRates;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Lifecycle;
using Kanakkupilla.Infrastructure.Services.Media;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Services.Sovereign;
using Kanakkupilla.Infrastructure.Services.UiFacades;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure;

public static class DependencyInjection
{
    private const string UseCallerThreadForCompiledModelInitialization =
        "Microsoft.EntityFrameworkCore.Issue31751";

    /// <summary>
    /// Registers Infrastructure services: DbContext, repositories, and application services.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="dbPath">Path to the SQLite database file.</param>
    /// <param name="encryptionKey">
    /// Optional SQLCipher encryption key. When provided, the connection string includes
    /// "Password={key}" for local at-rest encryption.
    /// When null, the database is unencrypted (suitable for tests / development).
    /// </param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, string dbPath, string? encryptionKey = null,
        bool existingDatabaseOnly = false, ILocalDataOperationCoordinator? originalDataOperations = null)
    {
        if (originalDataOperations is not null
            && services.Any(s => s.ServiceType == typeof(ILocalDataOperationCoordinator)))
            throw new InvalidOperationException("The captured original data coordinator cannot replace an existing registration.");
        // EF's generated helper-thread initializer deadlocks under Android Mono AOT.
        // This generated-code compatibility switch initializes this small model on
        // the startup coordinator's worker thread instead.
        AppContext.SetSwitch(UseCallerThreadForCompiledModelInitialization, true);

        var connectionStringBuilder = new SqliteConnectionStringBuilder { DataSource = dbPath };
        if (existingDatabaseOnly)
        {
            connectionStringBuilder.Mode = SqliteOpenMode.ReadWrite; // Existing file only; never RWCreate.
            connectionStringBuilder.Cache = SqliteCacheMode.Private;
            connectionStringBuilder.Pooling = false;
        }
        if (!string.IsNullOrEmpty(encryptionKey))
            connectionStringBuilder.Password = encryptionKey;
        var connectionString = connectionStringBuilder.ToString();

        services.AddScoped<OriginalDatabaseOperationScope>();
        services.AddScoped<IOriginalDatabaseOperationScope>(sp =>
            sp.GetRequiredService<OriginalDatabaseOperationScope>());
        services.AddDbContext<KanakkupillaDbContext>((sp, options) =>
        {
            var originalScope = sp.GetRequiredService<OriginalDatabaseOperationScope>();
            originalScope.RequireOriginalBinding(sp.GetRequiredService<ILocalDataOperationCoordinator>(), sp);
            // This binding check precedes native initialization, but is not its permission or outcome proof.
            SqlCipherRuntime.EnsureInitialized();
            options
                .UseApplicationModel()
                .UseSqlite(connectionString);
        });

        // Repositories
        services.AddScoped<IFinancialTipRepository, FinancialTipRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IBudgetRepository, BudgetRepository>();
        services.AddScoped<IBudgetRevisionRepository, BudgetRevisionRepository>();
        services.AddScoped<IRecurringTransactionRepository, RecurringTransactionRepository>();
        services.AddScoped<IRecurringContributionRepository, RecurringContributionRepository>();
        services.AddScoped<IRecurringOccurrenceSkipRepository, RecurringOccurrenceSkipRepository>();
        services.AddScoped<ISubscriptionHistoryRepository, SubscriptionHistoryRepository>();
        services.AddScoped<ISubscriptionRenewalRepository, SubscriptionRenewalRepository>();
        services.AddScoped<ILoanEmiServicingEventRepository, LoanEmiServicingEventRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IGoalRevisionRepository, GoalRevisionRepository>();
        services.AddScoped<ISetupProgressRepository, SetupProgressRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<ITransactionCaptureRepository, TransactionCaptureRepository>();
        services.AddScoped<IBalanceSheetRepository, BalanceSheetRepository>();
        services.AddScoped<PhaseOneRepository>();
        services.AddScoped<IIncomeSourceRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<ILoanEmiRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<ISubscriptionRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IRecurringExpenseRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IHouseholdMemberRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IExchangeRateRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IRecurringInvestmentRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IRecurringSavingRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IFinancialAlertRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IWhatIfScenarioRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());
        services.AddScoped<IAuditLogRepository>(sp => sp.GetRequiredService<PhaseOneRepository>());

        // Shared providers
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DatabaseReplacementGeneration>();
        services.AddSingleton<IAppWorkLifetime, AppWorkLifetime>();
        services.AddInnvtPqcCrypto();
        services.AddSingleton<IPinCredentialHasher, Argon2PinCredentialHasher>();
        if (originalDataOperations is null)
            services.AddSingleton<ILocalDataOperationCoordinator, LocalDataOperationCoordinator>();
        else
            services.AddSingleton<ILocalDataOperationCoordinator>(originalDataOperations);
        // One protected configuration and one complete quote cache serve every view.
        // Construction and local status reads never initiate a provider request.
        services.AddSingleton<IExchangeRateApiClient>(sp =>
            new ExchangeRateApiClient(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ILiveExchangeRateService, LiveExchangeRateService>();
        // Optional gateway construction and cached status do not access native storage or HTTP.
        services.AddSingleton<IGatewayCapabilitiesClient>(sp =>
            new GatewayCapabilitiesClient(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IOptionalGatewayConnectionService, OptionalGatewayConnectionService>();
        services.AddSingleton<IProviderCapabilitySource, GatewayProviderCapabilitySource>();
        services.AddSingleton<IPlatformLocalModelCapabilities, UnsupportedPlatformLocalModelCapabilities>();
        services.AddSingleton<IAvaLocalRuntimeService>(_ => new AvaLocalRuntimeService());
        KanakkupillaUnifiedAiHost.RegisterUnifiedAiServices(
            services,
            KanakkupillaUnifiedAiHost.CreateFailClosedDefault());
        var onboardingStateDirectory = OnboardingExperienceService.ResolveStateDirectoryFromDatabasePath(dbPath);
        services.AddSingleton<IOnboardingExperienceService>(sp =>
            new OnboardingExperienceService(onboardingStateDirectory, timeProvider: sp.GetService<TimeProvider>()));
        services.AddSingleton(new KanakkupillaBackupVaultConfiguration(dbPath, encryptionKey));
#if !INNVT_FRAMEWORK_OPENSOURCE
        services.AddSingleton<Innvt.Framework.Abstractions.Onboarding.IBackupScheduledSyncPauseHandle>(
            new BackupScheduledSyncPauseHandle());
#endif
        services.AddSingleton<IAppUpdateManifestEvaluator, AppUpdateManifestEvaluator>();
        services.AddSingleton<IAppUninstallPlanner, AppUninstallPlanner>();
        services.AddSingleton<IKanakkupillaReleaseLifecycleService, KanakkupillaReleaseLifecycleService>();
        services.AddSingleton<IBoundedRasterHeaderInspector, SupportedRasterHeaderAdmission>();
        services.AddSingleton<KanakkupillaRasterAdmissionPolicy>();
        services.AddSingleton<KanakkupillaSovereignBaselineService>();
        services.AddSingleton<ISovereignBaselineService>(sp =>
            sp.GetRequiredService<KanakkupillaSovereignBaselineService>());
        services.AddScoped<IValuationExchangeRateSource, CachedValuationExchangeRateSource>();
        services.AddSingleton<ScopedDataOperationRunner>();
        services.AddScoped<ScopedNotificationDataService>();
        services.AddSingleton<ILocalNotificationDataAccess, LocalNotificationDataAccess>();
        services.AddSingleton<StatementImportPreviewStore>();
        services.AddSingleton<IStatementImportPreviewLifetime>(sp =>
            sp.GetRequiredService<StatementImportPreviewStore>());
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<ICurrentUserProvider, CurrentUserProvider>();

        // Application services
        services.AddScoped<IDailyTipService, DailyTipService>();
        services.AddScoped<IDatabaseInitializationService, DatabaseInitializationService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<AccountWorkspaceService>();
        services.AddScoped<IAccountWorkspaceService>(sp =>
            sp.GetRequiredService<AccountWorkspaceService>());
        services.AddScoped<IAccountBalanceAlertService>(sp =>
            sp.GetRequiredService<AccountWorkspaceService>());
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<ITransactionCaptureService, TransactionCaptureService>();
        services.AddScoped<IStatementImportService, StatementImportService>();
        services.AddScoped<IStatementReviewService, StatementReviewService>();
        services.AddScoped<ICategoryPresentationService, CategoryPresentationService>();
        services.AddScoped<ICashFlowAutomationService, CashFlowAutomationService>();
        services.AddScoped<IRecurringContributionService, RecurringContributionService>();
        services.AddScoped<ISubscriptionRenewalService, SubscriptionRenewalService>();
        services.AddScoped<ILoanEmiServicingService, LoanEmiServicingService>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<IGoalService, GoalService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IBackupDestinationMigrationService, BackupDestinationMigrationService>();
        services.AddScoped<IPersonalDataExportService, PersonalDataExportService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IPhaseOneSetupService, PhaseOneSetupService>();
        services.AddScoped<IPhaseOneDashboardService, PhaseOneDashboardService>();
        services.AddScoped<IPhaseOneAlertService, PhaseOneAlertService>();
        // Native permission prompts run outside the local-data gate. Each data access
        // made by this coordinator independently uses a root-safe keyed facade.
        services.AddSingleton<ILocalNotificationCoordinator>(sp => new LocalNotificationCoordinator(
            sp.GetRequiredKeyedService<IPhaseOneAlertService>(LocalDataServiceKeys.Ui),
            sp.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui),
            sp.GetRequiredService<ILocalNotificationService>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredKeyedService<IUnifiedAgendaService>(LocalDataServiceKeys.Ui),
            sp.GetRequiredService<ILocalDataOperationCoordinator>(),
            sp.GetRequiredService<ILocalNotificationDataAccess>(),
            sp.GetRequiredService<IAppWorkLifetime>()));
        services.AddScoped<IPhaseOnePlanService, PhaseOnePlanService>();
        services.AddScoped<IUnifiedAgendaService, UnifiedAgendaService>();
        services.AddScoped<IPhaseOneReportExportService, PhaseOneReportExportService>();
        services.AddScoped<IWorkbookSetupService, WorkbookSetupService>();
        services.AddScoped<INavigationPreferenceService, NavigationPreferenceService>();
        services.AddScoped<IFontScalePreferenceService, FontScalePreferenceService>();
        services.AddScoped<IPrivacyPresentationPreferenceService, PrivacyPresentationPreferenceService>();
        services.AddScoped<IUserPreferenceResetService, UserPreferenceResetService>();
        services.AddScoped<ILocalAssistantService, LocalAssistantService>();
        services.AddScoped<IBalanceSheetService, BalanceSheetService>();
        services.AddScoped<ICompanionExperienceService, CompanionExperienceService>();

        // Presentation graphs capture singleton facades, never a scoped DbContext.
        services.AddKeyedSingleton<ICurrentUserProvider, CurrentUserProviderFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IDatabaseInitializationService, DatabaseInitializationServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IAccountService, AccountServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IAccountWorkspaceService, AccountWorkspaceServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ITransactionService, TransactionServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ITransactionCaptureService, TransactionCaptureServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IStatementImportService, StatementImportServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IStatementReviewService, StatementReviewServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ICategoryPresentationService, CategoryPresentationServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ICashFlowAutomationService, CashFlowAutomationServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IRecurringContributionService, RecurringContributionServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ISubscriptionRenewalService, SubscriptionRenewalServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ILoanEmiServicingService, LoanEmiServicingServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IBudgetService, BudgetServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IGoalService, GoalServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IReportService, ReportServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IBackupService, BackupServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IBackupDestinationMigrationService, BackupDestinationMigrationServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPersonalDataExportService, PersonalDataExportServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPhaseOneSetupService, PhaseOneSetupServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPhaseOneDashboardService, PhaseOneDashboardServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPhaseOneAlertService, PhaseOneAlertServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPhaseOnePlanService, PhaseOnePlanServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IUnifiedAgendaService, UnifiedAgendaServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPhaseOneReportExportService, PhaseOneReportExportServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IWorkbookSetupService, WorkbookSetupServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<INavigationPreferenceService, NavigationPreferenceServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IFontScalePreferenceService, FontScalePreferenceServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IPrivacyPresentationPreferenceService, PrivacyPresentationPreferenceServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IUserPreferenceResetService, UserPreferenceResetServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<ILocalAssistantService, LocalAssistantServiceFacade>(LocalDataServiceKeys.Ui);
        services.AddKeyedSingleton<IBalanceSheetService, BalanceSheetServiceFacade>(LocalDataServiceKeys.Ui);

        return services;
    }
}
