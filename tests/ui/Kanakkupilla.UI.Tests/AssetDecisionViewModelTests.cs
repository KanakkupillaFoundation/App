using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class AssetDecisionViewModelTests
{
    [Fact]
    public void Analyze_MapsRecordedValueAndUserAssumptionsToFormulaRows()
    {
        var viewModel = new AssetDecisionViewModel();
        viewModel.Load("Home", AssetCategory.RealEstate, 1_000_000m, Currency.INR);
        viewModel.DebtPayoffText = "200000";
        viewModel.SellingCostsText = "50000";
        viewModel.RepairCostText = "100000";
        viewModel.ValueAfterRepairText = "1200000";
        viewModel.MonthlyCarryingCostText = "10000";
        viewModel.MonthlyCarryingCostAfterRepairText = "6000";
        viewModel.HoldMonthsText = "12";

        viewModel.AnalyzeCommand.Execute(null);

        Assert.True(viewModel.IsAvailable);
        Assert.True(viewModel.HasResults);
        Assert.Equal("1000000", viewModel.CurrentValueText);
        Assert.Equal(6, viewModel.Results.Count);
        Assert.Contains("25", viewModel.BreakEvenText, StringComparison.Ordinal);
        Assert.Contains("No option is ranked or recommended", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void InvestmentAndRetirementAssets_AreOutsideWorksheetBoundary()
    {
        var viewModel = new AssetDecisionViewModel();

        viewModel.Load("Index fund", AssetCategory.Investment, 100_000m, Currency.INR);

        Assert.True(viewModel.IsVisible);
        Assert.True(viewModel.IsUnsupportedCategory);
        Assert.False(viewModel.IsAvailable);
        Assert.Empty(viewModel.Results);
    }
}
