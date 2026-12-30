using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class AssetDecisionViewModel : ObservableObject
{
    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private bool _isAvailable;
    [ObservableProperty] private bool _isUnsupportedCategory;
    [ObservableProperty] private string _assetName = string.Empty;
    [ObservableProperty] private string _currencyLabel = "INR";
    [ObservableProperty] private string _currentValueText = "0";
    [ObservableProperty] private string _debtPayoffText = "0";
    [ObservableProperty] private string _sellingCostsText = "0";
    [ObservableProperty] private string _repairCostText = "0";
    [ObservableProperty] private string _valueAfterRepairText = "0";
    [ObservableProperty] private string _monthlyCarryingCostText = "0";
    [ObservableProperty] private string _monthlyCarryingCostAfterRepairText = "0";
    [ObservableProperty] private string _holdMonthsText = "12";
    [ObservableProperty] private string _statusText = "Enter assumptions to compare the arithmetic.";
    [ObservableProperty] private string _breakEvenText = string.Empty;
    [ObservableProperty] private bool _hasResults;

    private Currency _currency = Currency.INR;

    public ObservableCollection<AssetDecisionResultRowViewModel> Results { get; } = new();

    public void Reset()
    {
        IsVisible = false;
        IsAvailable = false;
        IsUnsupportedCategory = false;
        AssetName = string.Empty;
        _currency = Currency.INR;
        CurrencyLabel = Currency.INR.ToString();
        CurrentValueText = "0";
        DebtPayoffText = "0";
        SellingCostsText = "0";
        RepairCostText = "0";
        ValueAfterRepairText = "0";
        MonthlyCarryingCostText = "0";
        MonthlyCarryingCostAfterRepairText = "0";
        HoldMonthsText = "12";
        ClearResults("Enter assumptions to compare the arithmetic.");
    }

    public void Load(
        string assetName,
        AssetCategory category,
        decimal? currentValue,
        Currency? currency)
    {
        IsVisible = true;
        AssetName = assetName;
        _currency = currency ?? Currency.INR;
        CurrencyLabel = _currency.ToString();
        CurrentValueText = (currentValue ?? 0m).ToString(CultureInfo.CurrentCulture);
        ValueAfterRepairText = CurrentValueText;
        DebtPayoffText = "0";
        SellingCostsText = "0";
        RepairCostText = "0";
        MonthlyCarryingCostText = "0";
        MonthlyCarryingCostAfterRepairText = "0";
        HoldMonthsText = "12";
        SetCategory(category);
        ClearResults("Enter assumptions to compare the arithmetic.");
    }

    public void SetCategory(AssetCategory category)
    {
        IsUnsupportedCategory = category is AssetCategory.Investment or AssetCategory.Retirement;
        IsAvailable = IsVisible && !IsUnsupportedCategory;
        ClearResults(IsUnsupportedCategory
            ? "This worksheet does not evaluate investment or retirement assets."
            : "Enter assumptions to compare the arithmetic.");
    }

    public void SetAssetName(string assetName) => AssetName = assetName;

    [RelayCommand]
    private void Analyze()
    {
        if (!IsAvailable)
            return;

        if (!TryParseNonNegative(CurrentValueText, "current value", out var currentValue)
            || !TryParseNonNegative(DebtPayoffText, "debt payoff", out var debtPayoff)
            || !TryParseNonNegative(SellingCostsText, "selling costs", out var sellingCosts)
            || !TryParseNonNegative(RepairCostText, "repair cost", out var repairCost)
            || !TryParseNonNegative(ValueAfterRepairText, "value after repair", out var valueAfterRepair)
            || !TryParseNonNegative(MonthlyCarryingCostText, "monthly carrying cost", out var monthlyCarryingCost)
            || !TryParseNonNegative(
                MonthlyCarryingCostAfterRepairText,
                "monthly carrying cost after repair",
                out var monthlyCarryingCostAfterRepair))
        {
            return;
        }

        if (!int.TryParse(HoldMonthsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var holdMonths)
            || holdMonths is < 1 or > AssetDecisionCalculator.MaximumHoldMonths)
        {
            ClearResults($"Hold months must be between 1 and {AssetDecisionCalculator.MaximumHoldMonths}.");
            return;
        }

        AssetDecisionAnalysis analysis;
        try
        {
            analysis = AssetDecisionCalculator.Analyze(new AssetDecisionInput(
                currentValue,
                debtPayoff,
                sellingCosts,
                repairCost,
                valueAfterRepair,
                monthlyCarryingCost,
                monthlyCarryingCostAfterRepair,
                holdMonths));
        }
        catch (OverflowException)
        {
            ClearResults("One or more assumptions are too large to compare safely.");
            return;
        }

        Results.Clear();
        foreach (var formula in analysis.Formulas)
        {
            Results.Add(new AssetDecisionResultRowViewModel(
                formula.Label,
                CurrencyFormatter.Format(formula.Value, _currency),
                formula.Formula));
        }

        BreakEvenText = analysis.OperatingCostBreakEvenMonths is { } months
            ? $"Operating-cost break-even: {months:0.##} months. This excludes value change, financing, tax, inflation, depreciation, and opportunity cost."
            : "Operating-cost break-even is unavailable because repair does not lower the monthly carrying cost.";
        StatusText = "Comparison complete. No option is ranked or recommended.";
        HasResults = true;
    }

    private bool TryParseNonNegative(string text, string label, out decimal value)
    {
        if ((decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
            && value >= 0m)
        {
            return true;
        }

        ClearResults($"Enter a non-negative {label} in {CurrencyLabel}.");
        value = 0m;
        return false;
    }

    private void ClearResults(string status)
    {
        Results.Clear();
        BreakEvenText = string.Empty;
        HasResults = false;
        StatusText = status;
    }
}

public sealed record AssetDecisionResultRowViewModel(
    string Label,
    string Value,
    string Formula);
