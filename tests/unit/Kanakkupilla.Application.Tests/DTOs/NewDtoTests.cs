using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.DTOs;

public class AccountSummaryDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new AccountSummaryDto(
            Guid.NewGuid(), "Savings SBI", AccountType.Savings,
            Currency.INR, 50000m, "IconSaving", false, 1);

        Assert.Equal("Savings SBI", dto.Name);
        Assert.Equal(AccountType.Savings, dto.AccountType);
        Assert.Equal(Currency.INR, dto.Currency);
        Assert.Equal(50000m, dto.CurrentBalance);
        Assert.False(dto.IsArchived);
    }

    [Fact]
    public void Record_SupportsValueEquality()
    {
        var id = Guid.NewGuid();
        var a = new AccountSummaryDto(id, "A", AccountType.Cash, Currency.INR, 100, null, false, 0);
        var b = new AccountSummaryDto(id, "A", AccountType.Cash, Currency.INR, 100, null, false, 0);
        Assert.Equal(a, b);
    }
}

public class TransactionDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new TransactionDto(
            Guid.NewGuid(), Guid.NewGuid(), "SBI Savings",
            250m, Currency.INR, TransactionType.Expense,
            "food", "Food & Dining", "Lunch at Saravana Bhavan",
            new DateOnly(2025, 1, 15),
            new List<string> { "work", "lunch" }, false);

        Assert.Equal("food", dto.Category);
        Assert.Equal("Food & Dining", dto.CategoryDisplayName);
        Assert.Equal(TransactionType.Expense, dto.TransactionType);
        Assert.Equal(2, dto.Tags.Count);
        Assert.False(dto.IsRecurring);
    }
}

public class BudgetStatusDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new BudgetStatusDto(
            Guid.NewGuid(), "food", "Food & Dining",
            5000m, 3500m, 1500m,
            Currency.INR, Frequency.Monthly,
            0.7, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));

        Assert.Equal(5000m, dto.LimitAmount);
        Assert.Equal(3500m, dto.SpentAmount);
        Assert.Equal(1500m, dto.RemainingAmount);
        Assert.Equal(0.7, dto.UsagePercentage);
    }

    [Fact]
    public void OverBudget_UsagePercentageExceedsOne()
    {
        var dto = new BudgetStatusDto(
            Guid.NewGuid(), "food", "Food & Dining",
            5000m, 6000m, -1000m,
            Currency.INR, Frequency.Monthly,
            1.2, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 31));

        Assert.True(dto.UsagePercentage > 1.0);
        Assert.True(dto.RemainingAmount < 0);
    }
}

public class GoalProgressDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new GoalProgressDto(
            Guid.NewGuid(), "Emergency Fund",
            100000m, 75000m, 25000m,
            Currency.INR, 0.75,
            new DateOnly(2025, 12, 31), "IconEmergencyFund",
            true, 2500m, false);

        Assert.Equal("Emergency Fund", dto.Name);
        Assert.Equal(0.75, dto.CompletionPercentage);
        Assert.True(dto.IsOnTrack);
        Assert.Equal(2500m, dto.RequiredMonthlySavings);
        Assert.False(dto.IsCompleted);
    }
}

public class CategorySummaryDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new CategorySummaryDto(
            "food", "Food & Dining", 3500m, Currency.INR,
            0.35, "#D84315", "#FF7043");

        Assert.Equal("food", dto.CategoryKey);
        Assert.Equal(0.35, dto.Percentage);
        Assert.StartsWith("#", dto.GradientStart);
    }
}

public class MonthlyReportDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var categories = new List<CategorySummaryDto>
        {
            new("food", "Food & Dining", 3500m, Currency.INR, 0.5, "#D84315", "#FF7043"),
            new("transport", "Transport", 2000m, Currency.INR, 0.29, "#0277BD", "#29B6F6"),
        };

        var dto = new MonthlyReportDto(
            2025, 1, Currency.INR,
            50000m, 20000m, 30000m,
            0.6, categories, 45);

        Assert.Equal(2025, dto.Year);
        Assert.Equal(1, dto.Month);
        Assert.Equal(50000m, dto.TotalIncome);
        Assert.Equal(30000m, dto.NetAmount);
        Assert.Equal(0.6, dto.SavingsRate);
        Assert.Equal(2, dto.SpendingByCategory.Count);
        Assert.Equal(45, dto.TransactionCount);
    }

    [Fact]
    public void SavingsRate_IsNull_WhenNoIncome()
    {
        var dto = new MonthlyReportDto(
            2025, 1, Currency.INR,
            0m, 5000m, -5000m,
            null, [], 10);

        Assert.Null(dto.SavingsRate);
    }
}

