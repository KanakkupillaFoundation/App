using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Shell ViewModel managing bottom tab navigation.
/// After onboarding, this is the root content view.
/// Tabs are lazily resolved from DI and cached for the session.
/// </summary>
public partial class DashboardViewModel : ViewModelBase
{
    private readonly IServiceProvider _serviceProvider;
    private readonly Dictionary<TabItem, ViewModelBase> _tabCache = new();

    public override string Title => "Dashboard";

    [ObservableProperty]
    private ViewModelBase? _activeTab;

    [ObservableProperty]
    private TabItem _selectedTab = TabItem.Home;

    public DashboardViewModel(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public override Task OnNavigatedToAsync()
    {
        // Activate the Home tab on first navigation
        if (ActiveTab is null)
            SwitchTab(TabItem.Home);

        return Task.CompletedTask;
    }

    partial void OnSelectedTabChanged(TabItem value)
    {
        SwitchTab(value);
    }

    [RelayCommand]
    private void SwitchTab(TabItem tab)
    {
        SelectedTab = tab;

        if (!_tabCache.TryGetValue(tab, out var vm))
        {
            vm = ResolveTab(tab);
            _tabCache[tab] = vm;
        }

        ActiveTab = vm;
    }

    private ViewModelBase ResolveTab(TabItem tab) => tab switch
    {
        TabItem.Home => Resolve<HomeViewModel>(),
        TabItem.Transactions => Resolve<TransactionListViewModel>(),
        TabItem.Budgets => Resolve<BudgetListViewModel>(),
        TabItem.Goals => Resolve<GoalListViewModel>(),
        _ => Resolve<HomeViewModel>(),
    };

    private T Resolve<T>() where T : notnull =>
        (T)_serviceProvider.GetService(typeof(T))!;
}

/// <summary>
/// Bottom navigation tab identifiers.
/// </summary>
public enum TabItem
{
    Home = 0,
    Transactions = 1,
    Budgets = 2,
    Goals = 3,
}

