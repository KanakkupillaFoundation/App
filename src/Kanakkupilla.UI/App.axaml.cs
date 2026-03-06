using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI;

public partial class App : Avalonia.Application
{
    /// <summary>
    /// Maximum time to wait for database initialization before falling back to defaults.
    /// Prevents infinite hang on corrupted or locked DB files.
    /// </summary>
    private static readonly TimeSpan DatabaseInitTimeout = TimeSpan.FromSeconds(30);

    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary>
    /// Set by each platform project (Android/iOS) before Avalonia initialization
    /// to register platform-specific service implementations.
    /// </summary>
    public static Action<IServiceCollection>? PlatformServiceRegistration { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Initialization order (order matters):
    /// 1. DI container: register all services (logging, UI, infra, platform)
    /// 2. Database: EnsureCreatedAsync + seed tips (must be before ViewModel resolution)
    /// 3. MainView: create and set as root (must be before theme/insets)
    /// 4. Theme: set initial theme + status bar color (needs MainView attached)
    /// 5. FontScale: read system accessibility scale, apply to typography tokens
    /// 6. Localization: load string dictionary (needs app resources available)
    /// 7. Navigation: push OnboardingViewModel (needs DI, tips, localization)
    /// 8. TokenSync: DEBUG-only validation (needs all resources loaded)
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        DisableAvaloniaDataAnnotationValidation();

        var services = new ServiceCollection();

        // Logging — AddDebug() outputs to IDE console; in RELEASE builds consider
        // adding Serilog file/crash sink for production diagnostics.
        services.AddLogging(builder => builder.AddDebug());

        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IFontScaleService, FontScaleService>();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddTransient<MainViewModel>();
        services.AddTransient<OnboardingViewModel>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<TransactionListViewModel>();
        services.AddTransient<BudgetListViewModel>();
        services.AddTransient<GoalListViewModel>();
        services.AddTransient<AccountListViewModel>();
        services.AddTransient<AddEditTransactionViewModel>();
        services.AddTransient<AddEditBudgetViewModel>();
        services.AddTransient<AddEditGoalViewModel>();
        services.AddTransient<AddEditAccountViewModel>();

        // Platform-specific services including Infrastructure (composition root)
        // Infrastructure registration (AddInfrastructure) is done by platform entry points
        // to maintain Clean Architecture: UI never references Infrastructure directly.
        PlatformServiceRegistration?.Invoke(services);

        Services = services.BuildServiceProvider();

        // Ensure database is created and seed financial tips
        InitializeDatabase();

        // Catch up on any recurring transactions that were due while the app was closed
        GeneratePendingRecurringTransactions();

        var mainVm = Services.GetRequiredService<MainViewModel>();

        if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = new MainView { DataContext = mainVm };
        }

        // Apply default theme (Light); later: load saved preference
        var theme = Services.GetRequiredService<IThemeService>();
        theme.SetTheme(AppTheme.Light);

        // Apply system font scale to typography tokens
        var fontScale = Services.GetRequiredService<IFontScaleService>();
        fontScale.Initialize();

        // Load default language (English); later: load saved preference
        var localization = Services.GetRequiredService<ILocalizationService>();
        localization.SetLanguage(AppLanguage.English);

        var nav = Services.GetRequiredService<INavigationService>();
        nav.NavigateTo<OnboardingViewModel>();

#if DEBUG
        // Validate C# token mirrors match AXAML resource values
        Tokens.TokenSyncValidator.Validate();
#endif

        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeDatabase()
    {
        try
        {
            using var scope = Services.CreateScope();
            var dbInit = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();

            // Open asset stream on UI thread (AssetLoader may not be thread-safe on iOS)
            using var jsonStream = AssetLoader.Open(
                new Uri("avares://Kanakkupilla.UI/Assets/Data/financial-tips.json"));

            // Copy to a MemoryStream so it can be safely used on a background thread
            var memoryStream = new MemoryStream();
            jsonStream.CopyTo(memoryStream);
            memoryStream.Position = 0;

            // Run DB initialization on thread pool to avoid SynchronizationContext deadlock.
            // OnFrameworkInitializationCompleted is synchronous, so we must block here.
            // Task.Run avoids deadlocking on the Avalonia SynchronizationContext.
            using var cts = new CancellationTokenSource(DatabaseInitTimeout);
            Task.Run(async () =>
            {
                using (memoryStream)
                {
                    await dbInit.InitializeAsync(memoryStream, cts.Token);
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // ILogger is available after DI is built — use it for structured logging
            Services.GetService<ILogger<App>>()
                ?.LogWarning(ex, "DB initialization failed — app will use fallback tips");
        }
    }

    private void GeneratePendingRecurringTransactions()
    {
        try
        {
            using var scope = Services.CreateScope();
            var recurringService = scope.ServiceProvider.GetService<IRecurringTransactionService>();
            if (recurringService is null) return;

            using var cts = new CancellationTokenSource(DatabaseInitTimeout);
            var timeProvider = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
            var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
            Task.Run(() => recurringService.GeneratePendingTransactionsAsync(today, cts.Token))
                .GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Services.GetService<ILogger<App>>()
                ?.LogWarning(ex, "Recurring transaction generation failed — will retry next launch");
        }
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();
        foreach (var plugin in dataValidationPluginsToRemove)
            BindingPlugins.DataValidators.Remove(plugin);
    }
}
