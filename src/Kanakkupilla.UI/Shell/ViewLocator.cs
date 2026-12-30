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
        [typeof(StatementImportViewModel)] = () => new StatementImportView(),
        [typeof(StatementReviewViewModel)] = () => new StatementReviewView(),
        [typeof(BudgetListViewModel)] = () => new BudgetListView(),
        [typeof(GoalListViewModel)] = () => new GoalListView(),
        [typeof(AccountListViewModel)] = () => new AccountListView(),
        [typeof(AccountDetailViewModel)] = () => new AccountDetailView(),
        [typeof(PlanViewModel)] = () => new PlanView(),
        [typeof(ReportsViewModel)] = () => new ReportsView(),
        [typeof(SettingsViewModel)] = () => new SettingsView(),
        [typeof(MoreViewModel)] = () => new MoreView(),
        [typeof(NavCustomizationViewModel)] = () => new NavCustomizationView(),
        [typeof(FinanceFeatureViewModel)] = () => new FinanceFeatureView(),
        [typeof(LocalAssistantViewModel)] = () => new LocalAssistantView(),
        [typeof(AlertsCenterViewModel)] = () => new AlertsCenterView(),
        [typeof(LockViewModel)] = () => new LockView(),
        [typeof(SetupWizardViewModel)] = () => new SetupWizardView(),
        [typeof(AddEditTransactionViewModel)] = () => new AddEditTransactionView(),
        [typeof(AddEditBudgetViewModel)] = () => new AddEditBudgetView(),
        [typeof(AddEditGoalViewModel)] = () => new AddEditGoalView(),
        [typeof(AddEditAccountViewModel)] = () => new AddEditAccountView(),
        [typeof(BalanceSheetViewModel)] = () => new BalanceSheetView(),
        [typeof(CashFlowAutomationViewModel)] = () => new CashFlowAutomationView(),
        [typeof(CategoryPresentationViewModel)] = () => new CategoryPresentationView(),
        [typeof(CategoryPresentationEditorViewModel)] = () => new CategoryPresentationEditorView(),
    };

    public Control? Build(object? param)
    {
        if (param is null)
            return null;

        for (var type = param.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            if (ViewMap.TryGetValue(type, out var factory))
                return factory();
        }

        return null;
    }

    public bool Match(object? data) => data is ViewModelBase;
}
