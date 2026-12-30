using Avalonia.Collections;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Post-unlock Spatial Glassmorphism v3 application shell (Overview, Accounts, Cashflow &amp; Budget, Goals &amp; Assets).
/// </summary>
public partial class DashboardViewModel : ViewModelBase, IBackNavigationHandler
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IAppWorkLifetime? _work;
    private readonly INavigationPreferenceService _navigationPreferences;
    private readonly IAccountService? _accountService;
    private readonly IPhaseOneDashboardService? _dashboardService;
    private readonly IThemeService? _themeService;
    private readonly IPrivacyPresentationState? _privacyPresentationState;
    private readonly INavigationService? _navigationService;
    private readonly IAppLockState? _lockState;
    private readonly Dictionary<string, ViewModelBase> _featureCache = new(StringComparer.Ordinal);
    private int _tabTransitionVersion;
    private long _navigationVersion;
    private long _layoutRequestVersion;
    private bool _isActive = true;
    private CancellationTokenSource _visitCancellation = new();
    private IReadOnlyList<string> _slotFeatureIds =
    [
        FeatureIds.Dashboard,
        FeatureIds.Accounts,
        FeatureIds.Plan,
        FeatureIds.Goals,
    ];

    public override string Title => "Dashboard";

    private ViewModelBase? _activeTab;
    private string _selectedFeatureId = FeatureIds.Dashboard;
    internal OwnedNavigationPublication OwnedNavigation { get; }

    [ObservableProperty]
    private string? _activeSpatialNavId = "overview";

    [ObservableProperty]
    private string? _activeSpatialSectionTitle = "Overview";

    [ObservableProperty]
    private bool _areAmountsMasked;

    [ObservableProperty]
    private bool _isDarkTheme;

    [ObservableProperty]
    private string _privacyToggleLabel = "Mask";

    [ObservableProperty]
    private string _compactPrimaryActionLabel = "Add Entry";

    [ObservableProperty]
    private bool _isCompactViewport;

    [ObservableProperty]
    private bool _isAskAvaActive;

    [ObservableProperty]
    private bool _isSettingsActive;

    public AvaloniaList<SpatialNavItem> SpatialPrimaryNavItems { get; } =
    [
        new() { Id = "overview", Label = "Overview", IconId = "home", IsActive = true },
        new() { Id = "accounts", Label = "Accounts", IconId = "wallet" },
        new() { Id = "cashflow", Label = "Cashflow & Budget", IconId = "chart" },
        new() { Id = "goals", Label = "Goals & Assets", IconId = "target" },
    ];

    public AvaloniaList<SpatialCollectionItem> SpatialCollectionItems { get; } = [];

    public ViewModelBase? ActiveTab
    {
        get => _activeTab;
        set
        {
            if (ReferenceEquals(_activeTab, value)) return;
            var epoch = OwnedNavigation.Begin();
            OwnedNavigation.Publish(epoch, () =>
            {
                OnPropertyChanging(nameof(ActiveTab));
                if (!OwnedNavigation.IsPending(epoch)) return;
                _activeTab = value;
                OnPropertyChanged(nameof(ActiveTab));
            });
            OwnedNavigation.Complete(epoch);
        }
    }

    public string SelectedFeatureId
    {
        get => _selectedFeatureId;
        set
        {
            if (string.Equals(_selectedFeatureId, value, StringComparison.Ordinal)) return;
            var epoch = OwnedNavigation.Begin();
            OwnedNavigation.Publish(epoch, () =>
            {
                OnPropertyChanging(nameof(SelectedFeatureId));
                if (!OwnedNavigation.IsPending(epoch)) return;
                _selectedFeatureId = value;
                SyncSpatialNavState(value);
                Navigation.RefreshSelectionCore(epoch);
                if (!OwnedNavigation.IsPending(epoch)) return;
                BackNavigationStateChanged?.Invoke();
                if (OwnedNavigation.IsPending(epoch)) OnPropertyChanged(nameof(SelectedFeatureId));
            });
            OwnedNavigation.Complete(epoch);
        }
    }

    public DashboardNavigationPresentation Navigation { get; }

    public bool CanHandleBackRequest => SelectedFeatureId != FeatureIds.Dashboard;

    public event Action? BackNavigationStateChanged;

    public DashboardViewModel(
        IServiceProvider serviceProvider,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] INavigationPreferenceService navigationPreferences,
        IAppWorkLifetime? work = null)
    {
        _serviceProvider = serviceProvider;
        _work = work;
        _navigationPreferences = navigationPreferences;
        _accountService = serviceProvider.GetKeyedService<IAccountService>(LocalDataServiceKeys.Ui)
            ?? serviceProvider.GetService<IAccountService>();
        _dashboardService = serviceProvider.GetKeyedService<IPhaseOneDashboardService>(LocalDataServiceKeys.Ui)
            ?? serviceProvider.GetService<IPhaseOneDashboardService>();
        _themeService = serviceProvider.GetService<IThemeService>();
        _privacyPresentationState = serviceProvider.GetService<IPrivacyPresentationState>();
        _navigationService = serviceProvider.GetService<INavigationService>();
        _lockState = serviceProvider.GetService<IAppLockState>();
        _areAmountsMasked = _privacyPresentationState?.AreAmountsHidden == true;
        _privacyToggleLabel = _areAmountsMasked ? "Show" : "Mask";
        _isDarkTheme = _themeService?.CurrentTheme == AppTheme.Dark
            || Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        if (_themeService is not null)
            _themeService.ThemeChanged += OnThemeServiceChanged;
        if (_privacyPresentationState is not null)
            _privacyPresentationState.PropertyChanged += OnPrivacyStatePropertyChanged;
        OwnedNavigation = new OwnedNavigationPublication(this);
        Navigation = new DashboardNavigationPresentation(this, serviceProvider, () => _slotFeatureIds);
        SyncSpatialNavState(_selectedFeatureId);
    }

    private void OnThemeServiceChanged(AppTheme theme)
    {
        IsDarkTheme = theme == AppTheme.Dark
            || (theme == AppTheme.System && Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
    }

    private void OnPrivacyStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && e.PropertyName != nameof(IPrivacyPresentationState.AreAmountsHidden))
            return;
        OnPrivacyStateChanged();
    }

    private void OnPrivacyStateChanged()
    {
        AreAmountsMasked = _privacyPresentationState?.AreAmountsHidden == true;
        PrivacyToggleLabel = AreAmountsMasked ? "Show" : "Mask";
        if (_isActive)
            _ = RefreshSpatialSidebarCollectionsAsync(_navigationVersion, _visitCancellation.Token);
    }

    public void OpenSpatialDestination(string? spatialId)
    {
        var targetFeatureId = spatialId switch
        {
            "overview" => FeatureIds.Dashboard,
            "accounts" => FeatureIds.Accounts,
            "cashflow" => FeatureIds.Plan,
            "goals" => FeatureIds.Goals,
            _ => FeatureIds.Dashboard,
        };
        OpenFeature(targetFeatureId);
    }

    public void OpenSpatialCollection(string? collectionId)
        => OpenFeature(collectionId == "obligations" ? FeatureIds.Plan : FeatureIds.Accounts);

    [RelayCommand]
    private void OpenSearch() => OpenFeature(FeatureIds.Assistant);

    [RelayCommand]
    private void OpenAskAva() => OpenFeature(FeatureIds.Assistant);

    [RelayCommand]
    private void OpenSettings() => OpenFeature(FeatureIds.Settings);

    [RelayCommand]
    private void OpenWorkspace() => OpenFeature(FeatureIds.More);

    [RelayCommand]
    private void AddEntry()
    {
        if (_navigationService is not null && (_lockState is null || _lockState.IsUnlocked))
        {
            _navigationService.NavigateTo<AddEditTransactionViewModel>();
            return;
        }
        OpenFeature(FeatureIds.Income);
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        var nextDark = !IsDarkTheme;
        IsDarkTheme = nextDark;
        if (_themeService is not null)
        {
            _themeService.SetTheme(nextDark ? AppTheme.Dark : AppTheme.Light);
            return;
        }
        if (Avalonia.Application.Current is { } app)
            app.RequestedThemeVariant = nextDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    [RelayCommand]
    private void ToggleAmountMask()
    {
        if (_lockState is not null && !_lockState.IsUnlocked)
            return;
        var next = !AreAmountsMasked;
        AreAmountsMasked = next;
        PrivacyToggleLabel = next ? "Show" : "Mask";
        _privacyPresentationState?.SetAmountsHidden(next);
    }

    private void SyncSpatialNavState(string featureId)
    {
        var (navId, title) = featureId switch
        {
            FeatureIds.Dashboard => ("overview", "Overview"),
            FeatureIds.Accounts => ("accounts", "Accounts"),
            FeatureIds.Plan or FeatureIds.Budgets or FeatureIds.Transactions or FeatureIds.Income
                or FeatureIds.Subscriptions or FeatureIds.Emis or FeatureIds.RecurringExpenses
                or FeatureIds.Automation or FeatureIds.AccountFunding
                => ("cashflow", featureId == FeatureIds.Plan ? "Cashflow & Budget" : UiFeatureCatalog.Get(featureId).Label),
            FeatureIds.Goals or FeatureIds.Assets or FeatureIds.RecurringInvestments
                or FeatureIds.RecurringSavings
                => ("goals", featureId == FeatureIds.Goals ? "Goals & Assets" : UiFeatureCatalog.Get(featureId).Label),
            FeatureIds.Assistant => (null, "Ask Ava"),
            FeatureIds.Settings => (null, "Settings"),
            FeatureIds.More => (null, "Workspace Tools"),
            _ => (null, UiFeatureCatalog.Get(featureId).Label),
        };

        foreach (var item in SpatialPrimaryNavItems)
            item.IsActive = navId is not null && string.Equals(item.Id, navId, StringComparison.Ordinal);

        IsAskAvaActive = string.Equals(featureId, FeatureIds.Assistant, StringComparison.Ordinal);
        IsSettingsActive = string.Equals(featureId, FeatureIds.Settings, StringComparison.Ordinal);
        ActiveSpatialNavId = navId;
        ActiveSpatialSectionTitle = title;
    }

    public override async Task OnNavigatedToAsync()
    {
        OwnedNavigation.Invalidate();
        _isActive = true;
        var visit = ++_navigationVersion;
        var request = ++_layoutRequestVersion;
        _tabTransitionVersion++;
        _visitCancellation.Cancel();
        _visitCancellation.Dispose();
        _visitCancellation = new CancellationTokenSource();
        var ct = _visitCancellation.Token;
        Navigation.Enter();
        if (!IsCurrentLayout(visit, request)) return;
        NavigationLayoutDto layout;
        try
        {
            layout = await _navigationPreferences.GetLayoutAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        if (!IsCurrentLayout(visit, request)) return;
        ApplySlots(layout.SlotFeatureIds);

        // Preserve the launch contract: splash/loading always hands off to Dashboard Overview (#1).
        if (ActiveTab is null)
            OpenFeature(FeatureIds.Dashboard);
        else
            await RunTabLifecycleAsync(ActiveTab, isNavigatingTo: true);

        await RefreshSpatialSidebarCollectionsAsync(visit, ct);
    }

    private async Task RefreshSpatialSidebarCollectionsAsync(long visit, CancellationToken ct)
    {
        if (_accountService is null && _dashboardService is null)
            return;

        try
        {
            var accounts = _accountService is not null
                ? await _accountService.GetAllAsync()
                : [];
            var summary = _dashboardService is not null
                ? await _dashboardService.GetSummaryAsync()
                : null;
            if (ct.IsCancellationRequested || _work?.IsClosing == true || !_isActive || visit != _navigationVersion)
                return;

            var activeAccounts = accounts
                .Where(a => !a.IsArchived)
                .OrderBy(a => a.SortOrder)
                .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var accountsNav = SpatialPrimaryNavItems.FirstOrDefault(i => i.Id == "accounts");
            if (accountsNav is not null)
                accountsNav.Badge = activeAccounts.Count > 0 ? activeAccounts.Count.ToString() : null;

            SpatialCollectionItems.Clear();
            foreach (var account in activeAccounts.Take(3))
            {
                var meta = AreAmountsMasked
                    ? "Hidden"
                    : CurrencyFormatter.FormatCompact(account.CurrentBalance, account.Currency);
                SpatialCollectionItems.Add(new SpatialCollectionItem
                {
                    Id = account.Id.ToString(),
                    Label = account.Name,
                    Meta = meta,
                });
            }

            if (summary is { MonthlyRequiredObligations: > 0m })
            {
                SpatialCollectionItems.Add(new SpatialCollectionItem
                {
                    Id = "obligations",
                    Label = "Fixed Obligations",
                    Meta = AreAmountsMasked
                        ? "Hidden"
                        : $"{CurrencyFormatter.FormatCompact(summary.MonthlyRequiredObligations, summary.Currency)}/mo",
                });
            }

            if (SpatialCollectionItems.Count == 0)
            {
                SpatialCollectionItems.Add(new SpatialCollectionItem
                {
                    Id = "empty-accounts",
                    Label = "Add local account",
                    Meta = "Local",
                });
            }
        }
        catch (Exception)
        {
            // Keep shell navigation resilient if account preview is unavailable.
        }
    }

    public override async Task OnNavigatedFromAsync()
    {
        OwnedNavigation.Invalidate();
        _isActive = false;
        Navigation.Leave();
        _navigationVersion++;
        _layoutRequestVersion++;
        _visitCancellation.Cancel();
        _tabTransitionVersion++;
        if (ActiveTab is not null)
            await RunTabLifecycleAsync(ActiveTab, isNavigatingTo: false);
        // Surface original presentation failures only after the existing departure effects and Task.
        OwnedNavigation.ThrowRetainedFailures();
    }

    public async Task<bool> SaveSlotsAsync(IReadOnlyList<string> featureIds, CancellationToken publicationToken = default)
    {
        if (!_isActive || publicationToken.IsCancellationRequested) return false;
        var visit = _navigationVersion;
        var request = ++_layoutRequestVersion;
        var slots = featureIds.ToArray();
        using var publication = CancellationTokenSource.CreateLinkedTokenSource(_visitCancellation.Token, publicationToken);
        try
        {
            await _navigationPreferences.SaveLayoutAsync(slots);
            if (!IsCurrentLayout(visit, request) || publication.IsCancellationRequested) return false;
            var layout = await _navigationPreferences.GetLayoutAsync(publication.Token);
            if (!IsCurrentLayout(visit, request) || publication.IsCancellationRequested) return false;
            ApplySlots(layout.SlotFeatureIds);
            return true;
        }
        catch (Exception)
        {
            // Requested persistence may finish; a failed or stale refresh cannot claim visible success.
            return false;
        }
    }

    private bool IsCurrentLayout(long visit, long request)
        => _work?.IsClosing != true && _isActive && visit == _navigationVersion && request == _layoutRequestVersion;

    public IReadOnlyList<string> GetCurrentSlotFeatureIds() => _slotFeatureIds;

    public void OpenFeature(string featureId)
        => AppWorkPrelude.Run(_work, () => OpenFeatureCore(featureId),
            () => !_isActive || _work?.IsClosing == true);

    private Task OpenFeatureCore(string featureId)
    {
        if (_work?.IsClosing == true || !_isActive) return Task.CompletedTask;
        var visit = _navigationVersion;
        var transitionVersion = ++_tabTransitionVersion;
        bool IsCurrent() => _isActive && _work?.IsClosing != true
            && visit == _navigationVersion && transitionVersion == _tabTransitionVersion;
        var normalized = string.IsNullOrWhiteSpace(featureId)
            ? FeatureIds.Dashboard
            : featureId.Trim().ToLowerInvariant();

        SelectedFeatureId = normalized;
        if (!IsCurrent()) return Task.CompletedTask;
        Navigation.RefreshSelection();
        if (!IsCurrent()) return Task.CompletedTask;

        if (!_featureCache.TryGetValue(normalized, out var vm))
        {
            vm = ResolveFeature(normalized);
            if (!IsCurrent())
                return _featureCache.Values.Contains(vm) ? Task.CompletedTask : vm.OnNavigatedFromAsync();
            _featureCache[normalized] = vm;
        }

        var previous = ActiveTab;
        if (ReferenceEquals(previous, vm))
        {
            _ = RunTabLifecycleAsync(vm, isNavigatingTo: true);
            return Task.CompletedTask;
        }

        ActiveTab = vm;
        if (!IsCurrent() || !ReferenceEquals(ActiveTab, vm)) return Task.CompletedTask;
        _ = TransitionTabAsync(previous, vm, transitionVersion);
        return Task.CompletedTask;
    }

    public bool HandleBackRequested()
    {
        if (!CanHandleBackRequest)
            return false;

        OpenFeature(FeatureIds.Dashboard);
        return true;
    }

    private ViewModelBase ResolveFeature(string featureId) => featureId switch
    {
        FeatureIds.Dashboard => Resolve<HomeViewModel>(),
        FeatureIds.Accounts => Resolve<AccountListViewModel>(),
        FeatureIds.Plan => Resolve<PlanViewModel>(),
        FeatureIds.Reports => Resolve<ReportsViewModel>(),
        FeatureIds.Settings => Resolve<SettingsViewModel>(),
        FeatureIds.Alerts => Resolve<AlertsCenterViewModel>(),
        FeatureIds.Transactions => Resolve<TransactionListViewModel>(),
        FeatureIds.Budgets => Resolve<BudgetListViewModel>(),
        FeatureIds.Goals => Resolve<GoalListViewModel>(),
        FeatureIds.Assets => Resolve<BalanceSheetViewModel>(),
        FeatureIds.Automation => Resolve<CashFlowAutomationViewModel>(),
        FeatureIds.Categories => Resolve<CategoryPresentationViewModel>(),
        FeatureIds.Setup => Resolve<SetupWizardViewModel>(),
        FeatureIds.More => new MoreViewModel(OpenFeature),
        FeatureIds.Customization => new NavCustomizationViewModel(this),
        FeatureIds.Assistant => new LocalAssistantViewModel(
            _serviceProvider.GetRequiredKeyedService<ILocalAssistantService>(LocalDataServiceKeys.Ui),
            OpenFeature, this, _serviceProvider,
            _serviceProvider.GetService<IFinanceAiIntelligenceService>()),
        FeatureIds.Income or
        FeatureIds.Subscriptions or
        FeatureIds.Emis or
        FeatureIds.RecurringExpenses or
        FeatureIds.RecurringInvestments or
        FeatureIds.RecurringSavings or
        FeatureIds.AccountFunding => CreateFinanceFeature(featureId),
        _ => Resolve<HomeViewModel>(),
    };

    private FinanceFeatureViewModel CreateFinanceFeature(string featureId)
    {
        var work = _work ?? throw new InvalidOperationException("The original application work owner is required for the financial editor.");
        return new FinanceFeatureViewModel(
            featureId,
            _serviceProvider.GetRequiredKeyedService<IPhaseOneSetupService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<IPhaseOnePlanService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<IWorkbookSetupService>(LocalDataServiceKeys.Ui),
            work,
            _serviceProvider.GetService<ILocalNotificationCoordinator>(),
            OpenFeature,
            _serviceProvider.GetRequiredKeyedService<IAccountService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<IBalanceSheetService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<IRecurringContributionService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<ISubscriptionRenewalService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<ILoanEmiServicingService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetRequiredKeyedService<ICategoryPresentationService>(LocalDataServiceKeys.Ui),
            _serviceProvider.GetService<ILiveExchangeRateSession>(),
            _serviceProvider.GetService<IFormRecoveryStoreFactory>(),
            _serviceProvider.GetService<IAppLockState>(),
            _serviceProvider.GetRequiredKeyedService<FormRecoveryRetentionScope>(FormRecoveryKind.Finance));
    }

    private T Resolve<T>() where T : notnull =>
        _serviceProvider.GetRequiredService<T>();

    private void ApplySlots(IReadOnlyList<string> slotFeatureIds)
    {
        OwnedNavigation.Invalidate();
        _slotFeatureIds = slotFeatureIds.Count >= 4
            ? slotFeatureIds.Take(4).ToArray()
            : [FeatureIds.Dashboard, FeatureIds.Accounts, FeatureIds.Plan, FeatureIds.Goals];

        Navigation.RefreshItems();
    }

    private Task TransitionTabAsync(ViewModelBase? previous, ViewModelBase destination, int transitionVersion)
        => _work is null ? TransitionTabCoreAsync(previous, destination, transitionVersion)
            : _work.RunAsync(_ => TransitionTabCoreAsync(previous, destination, transitionVersion));

    private async Task TransitionTabCoreAsync(
        ViewModelBase? previous,
        ViewModelBase destination,
        int transitionVersion)
    {
        if (previous is not null)
            await RunTabLifecycleAsync(previous, isNavigatingTo: false);

        if (_work?.IsClosing != true && _isActive && transitionVersion == _tabTransitionVersion && ReferenceEquals(ActiveTab, destination))
            await RunTabLifecycleAsync(destination, isNavigatingTo: true);
    }

    private Task RunTabLifecycleAsync(ViewModelBase viewModel, bool isNavigatingTo)
        => _work is null || (!isNavigatingTo && _work.IsClosing)
            ? RunTabLifecycleCoreAsync(viewModel, isNavigatingTo)
            : _work.RunAsync(_ => RunTabLifecycleCoreAsync(viewModel, isNavigatingTo));

    private static async Task RunTabLifecycleCoreAsync(
        ViewModelBase viewModel,
        bool isNavigatingTo)
    {
        try
        {
            if (isNavigatingTo)
                await viewModel.OnNavigatedToAsync();
            else
                await viewModel.OnNavigatedFromAsync();
        }
        catch
        {
            // Tab lifecycle failures are surfaced by the tab view model state where possible.
        }
    }
}

public sealed record FeatureCatalogItem(
    string FeatureId,
    string Label,
    string ShortLabel,
    string Category,
    string Description) : LabeledChoice(Label);

public static class UiFeatureCatalog
{
    private static readonly IReadOnlyList<FeatureCatalogItem> Items =
    [
        new(FeatureIds.Income, "Income", "Income", "Income & Accounts", "Salary, rent, freelance and other predictable inflows."),
        new(FeatureIds.Subscriptions, "Subscriptions", "Subs", "Subscriptions & EMIs", "Digital services, memberships and amortized renewals."),
        new(FeatureIds.Dashboard, "Dashboard", "Dashboard", "Overview", "Selected-month household summary."),
        new(FeatureIds.Emis, "EMIs", "EMIs", "Subscriptions & EMIs", "Loan payments, due dates and pending balance."),
        new(FeatureIds.Accounts, "Accounts", "Accounts", "Income & Accounts", "Local bank, wallet and cash accounts."),
        new(FeatureIds.RecurringExpenses, "Recurring Expenses", "Expenses", "Recurring Expenses", "Rent, food, utilities and household commitments."),
        new(FeatureIds.RecurringInvestments, "Recurring Investments", "Invest", "Recurring Investments", "SIP, RD, NPS and recurring investment allocations."),
        new(FeatureIds.RecurringSavings, "Recurring Savings", "Savings", "Recurring Savings", "Emergency funds and planned reserve allocations."),
        new(FeatureIds.AccountFunding, "Account Funding", "Funding", "Account Funding", "Calendar-month scheduled movements, including confirmed occurrences and excluding skips. Planned top-up is the outflow shortfall after scheduled inflow, with a minimum of zero. Current and opening balances are excluded; this is not the remaining unpaid agenda."),
        new(FeatureIds.Reports, "Reports & Export", "Reports", "Reports, Alerts, Settings", "PDF, Excel and CSV local exports."),
        new(FeatureIds.Alerts, "Alerts", "Alerts", "Reports, Alerts, Settings", "Due payments and local risk notices."),
        new(FeatureIds.Settings, "Settings", "Settings", "Reports, Alerts, Settings", "Theme, backup, security and privacy controls."),
        new(FeatureIds.Transactions, "Transactions", "Txn", "Daily Tracking", "Manual spending, income and transfer history."),
        new(FeatureIds.Budgets, "Budgets", "Budget", "Daily Tracking", "Classic category budget limits and spend status."),
        new(FeatureIds.Goals, "Goals", "Goals", "Daily Tracking", "Standalone savings goals from the original app flow."),
        new(FeatureIds.Assets, "Assets & Net Worth", "Assets", "Balance Sheet", "Valuation history, ownership, liabilities and reconciled household net worth."),
        new(FeatureIds.Automation, "Cash Flow Automation", "Automate", "Planning", "Confirmation-only recurring ledger suggestions, audit history and estimated time reclaimed."),
        new(FeatureIds.Categories, "Categories", "Categories", "Daily Tracking", "Local category names, groups, icons, colors, visibility and search aliases."),
        new(FeatureIds.Setup, "Setup", "Setup", "Setup", "Profile, people, accounts and first-run local data."),
        new(FeatureIds.Customization, "Customization", "Customize", "Setup", "Choose which features sit in the bottom bar."),
        new(FeatureIds.Assistant, "Local Command Helper", "Helper", "Local Command Helper", "Rule-based local navigation and account-funding summaries."),
        new(FeatureIds.Plan, "Plan", "Plan", "Planning", "Goals, projection and what-if planning."),
    ];

    public static IReadOnlyList<FeatureCatalogItem> All => Items;

    public static FeatureCatalogItem Get(string featureId)
        => Items.FirstOrDefault(item => item.FeatureId == featureId)
            ?? Items.First(item => item.FeatureId == FeatureIds.Dashboard);
}
