using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAvalonia.Styling;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SelectorPresentationContractTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<SelectorTestApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public async Task SharedSelectorModelsAnnouncePresentationLabelsAndPreserveRecordCopies()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(SelectorPresentationContractTests));
        await session.Dispatch(() =>
        {
            var window = new Window();
            try
            {
                window.Show();
                foreach (var (item, label) in Cases())
                {
                    var combo = new ComboBox { ItemsSource = new[] { item }, SelectedItem = item };
                    var list = new ListBox { ItemsSource = new[] { item }, SelectedItem = item };
                    window.Content = new StackPanel { Children = { combo, list } };
                    window.UpdateLayout();
                    var comboPeer = ControlAutomationPeer.CreatePeerForElement(combo);
                    Assert.Equal(label, Assert.IsAssignableFrom<IValueProvider>(comboPeer).Value);
                    Assert.Equal(label, Assert.Single(Assert.IsAssignableFrom<ISelectionProvider>(comboPeer).GetSelection()).GetName());
                    var listPeer = ControlAutomationPeer.CreatePeerForElement(list);
                    Assert.Equal(label, Assert.Single(Assert.IsAssignableFrom<ISelectionProvider>(listPeer).GetSelection()).GetName());

                    if (item is LabeledChoice original)
                    {
                        var copy = original with { Label = "Alternate label" };
                        Assert.Equal(original.GetType(), copy.GetType());
                        Assert.NotEqual(original, copy);
                        Assert.Equal(original, copy with { Label = label });
                        combo.ItemsSource = new[] { original, copy };
                        combo.SelectedItem = copy;
                        Assert.Equal("Alternate label", Assert.IsAssignableFrom<IValueProvider>(comboPeer).Value);
                    }
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static IEnumerable<(object Item, string Label)> Cases()
    {
        yield return (new SelectionChoice<Currency>(Currency.INR, "Indian rupee"), "Indian rupee");
        yield return (new AccountChoice(Guid.NewGuid(), "Audit savings", 123456789m, Currency.INR), "Audit savings");
        yield return (new AccountTypeChoice(AccountType.Savings, "Savings"), "Savings");
        yield return (new TransactionTypeChoice(TransactionType.Expense, "Expense"), "Expense");
        yield return (new AccountTrendRangeChoice(default, "Account trend"), "Account trend");
        yield return (new FrequencyChoice(Frequency.Monthly, "Monthly"), "Monthly");
        yield return (new AssetLinkChoice(Guid.NewGuid(), "Linked asset"), "Linked asset");
        yield return (new LoanLinkChoice(Guid.NewGuid(), "Linked loan"), "Linked loan");
        yield return (new TransactionAccountFilterOption(Guid.NewGuid(), "Account filter"), "Account filter");
        yield return (new TransactionTypeFilterOption(TransactionType.Expense, "Expense filter"), "Expense filter");
        yield return (new TransactionCategoryFilterOption("INTERNAL_CATEGORY", "Category filter"), "Category filter");
        yield return (new StatementImportFormatChoice("CSV", default), "CSV");
        yield return (new LanguageChoice("en", "English", AppLanguage.English), "English");
        yield return (new OwnerChoice(Guid.NewGuid(), "Household owner"), "Household owner");
        yield return (new InvestmentInstrumentChoice(default, "Investment"), "Investment");
        yield return (new SavingInstrumentChoice(default, "Saving"), "Saving");
        yield return (new LoanPrepaymentStrategyChoice(default, "Prepayment"), "Prepayment");
        yield return (new LoanRateChangeStrategyChoice(default, "Rate change"), "Rate change");
        yield return (new PlanLinkChoice(Guid.NewGuid(), "Linked goal"), "Linked goal");
        yield return (new FeatureCatalogItem("INTERNAL_FEATURE", "Accounts", "Accts", "Group", "Description"), "Accounts");
        yield return (new CategoryOptionViewModel("INTERNAL_GROUP", "Food"), "Food");
        yield return (new CategoryNatureOptionViewModel(SpendingNature.Need, "Need"), "Need");
        yield return (new CategoryColorOptionViewModel("#004D40"), "#004D40");
        yield return (new CashFlowAccountChoice(Guid.NewGuid(), "Audit cash", Currency.INR), "Audit cash (INR)");
        yield return (new TransactionCategoryChoice("FOOD_DINING", "Food and dining"), "Food and dining");
        yield return (new GoalTemplateOption("INTERNAL_GOAL", "Emergency fund", "INTERNAL_ICON"), "Emergency fund");
        yield return (new AssetRowViewModel(Guid.NewGuid(), "Audit asset", "Other", "₹42000", "2026-09-30", false), "Audit asset");
        var liability = new LiabilitySummaryDto(Guid.NewGuid(), "Audit loan", default, 5000m, Currency.INR, 0m, null, null, null, null, false);
        yield return (new LiabilityRowViewModel(liability.Id, liability.Name, "Loan", "₹5000", false, liability), "Audit loan");
    }

    public sealed class SelectorTestApplication : Avalonia.Application
    {
        public override void Initialize() => Styles.Add(new FluentAvaloniaTheme());
    }
}
