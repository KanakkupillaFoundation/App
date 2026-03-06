using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI;

/// <summary>
/// AOT-safe view locator using a compile-time dictionary instead of reflection.
/// Add new ViewModel→View mappings here when adding new pages.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    /// <summary>
    /// Static mapping of ViewModel types to View factory functions.
    /// No reflection, no Type.GetType(), fully AOT/trimmer safe.
    /// </summary>
    private static readonly Dictionary<Type, Func<Control>> ViewMap = new()
    {
        [typeof(MainViewModel)] = () => new MainView(),
        [typeof(OnboardingViewModel)] = () => new OnboardingView(),
        [typeof(HomeViewModel)] = () => new HomeView(),
        [typeof(DashboardViewModel)] = () => new DashboardView(),
        [typeof(TransactionListViewModel)] = () => new TransactionListView(),
        [typeof(BudgetListViewModel)] = () => new BudgetListView(),
        [typeof(GoalListViewModel)] = () => new GoalListView(),
        [typeof(AccountListViewModel)] = () => new AccountListView(),
        [typeof(AddEditTransactionViewModel)] = () => new AddEditTransactionView(),
        [typeof(AddEditBudgetViewModel)] = () => new AddEditBudgetView(),
        [typeof(AddEditGoalViewModel)] = () => new AddEditGoalView(),
        [typeof(AddEditAccountViewModel)] = () => new AddEditAccountView(),
    };

    public Control? Build(object? param)
    {
        if (param is null)
            return null;

        if (ViewMap.TryGetValue(param.GetType(), out var factory))
            return factory();

        return new TextBlock { Text = $"View not found for: {param.GetType().Name}" };
    }

    public bool Match(object? data) => data is ViewModelBase;
}
