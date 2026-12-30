using Kanakkupilla.Application.Config;

namespace Kanakkupilla.Application.Tests.Config;

public class CategoryThemeConfigTests
{
    [Fact]
    public void Categories_Contains48Entries()
    {
        // 20 tip + 16 expense + 8 income + transfer + split + 2 general = 48
        Assert.Equal(48, CategoryThemeConfig.Categories.Count);
    }

    [Fact]
    public void Default_HasValidValues()
    {
        var d = CategoryThemeConfig.Default;
        Assert.Equal("General", d.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(d.GradientStart));
        Assert.False(string.IsNullOrWhiteSpace(d.GradientEnd));
        Assert.False(string.IsNullOrWhiteSpace(d.IconKey));
    }

    // ── Tip categories ─────────────────────────────────────────────────
    [Theory]
    [InlineData("budgeting", "Budgeting")]
    [InlineData("saving", "Savings")]
    [InlineData("sip", "SIP & Mutual Funds")]
    [InlineData("tax_saving", "Tax Saving")]
    [InlineData("emergency_fund", "Emergency Fund")]
    [InlineData("credit_score", "Credit Score")]
    [InlineData("insurance", "Insurance")]
    [InlineData("upi_safety", "UPI & Digital Safety")]
    [InlineData("retirement", "Retirement Planning")]
    [InlineData("gold", "Gold Investment")]
    [InlineData("debt", "Debt Management")]
    [InlineData("real_estate", "Real Estate")]
    [InlineData("epf_ppf", "EPF & PPF")]
    [InlineData("nps", "NPS")]
    [InlineData("fd_rd", "FD & RD")]
    [InlineData("stock_market", "Stock Market")]
    [InlineData("gst", "GST & Compliance")]
    [InlineData("family_finance", "Family Finance")]
    [InlineData("digital_banking", "Digital Banking")]
    [InlineData("financial_literacy", "Financial Literacy")]
    // ── Expense categories ─────────────────────────────────────────────
    [InlineData("food", "Food & Dining")]
    [InlineData("groceries", "Groceries")]
    [InlineData("rent", "Rent")]
    [InlineData("transport", "Transport")]
    [InlineData("fuel", "Fuel")]
    [InlineData("utilities", "Utilities")]
    [InlineData("mobile_recharge", "Mobile & Internet")]
    [InlineData("shopping", "Shopping")]
    [InlineData("entertainment", "Entertainment")]
    [InlineData("health", "Health & Medical")]
    [InlineData("education", "Education")]
    [InlineData("travel", "Travel")]
    [InlineData("emi", "EMI Payments")]
    [InlineData("household", "Household")]
    [InlineData("personal_care", "Personal Care")]
    [InlineData("subscriptions", "Subscriptions")]
    // ── Income categories ──────────────────────────────────────────────
    [InlineData("salary", "Salary")]
    [InlineData("freelance", "Freelance Income")]
    [InlineData("interest", "Interest Income")]
    [InlineData("dividend", "Dividends")]
    [InlineData("rental_income", "Rental Income")]
    [InlineData("cashback", "Cashback & Rewards")]
    [InlineData("refund", "Refund")]
    [InlineData("other_income", "Other Income")]
    // ── Internal movement ─────────────────────────────────────────────
    [InlineData("transfer", "Account Transfer")]
    [InlineData("split", "Split transaction")]
    // ── General ────────────────────────────────────────────────────────
    [InlineData("gifts", "Gifts & Donations")]
    [InlineData("other", "Other")]
    public void Category_HasCorrectDisplayName(string key, string expectedName)
    {
        Assert.True(CategoryThemeConfig.Categories.ContainsKey(key), $"Missing key: {key}");
        Assert.Equal(expectedName, CategoryThemeConfig.Categories[key].DisplayName);
    }

    [Fact]
    public void AllCategories_HaveValidGradientColors()
    {
        foreach (var (key, theme) in CategoryThemeConfig.Categories)
        {
            Assert.Matches("^#[0-9A-Fa-f]{6}$", theme.GradientStart);
            Assert.Matches("^#[0-9A-Fa-f]{6}$", theme.GradientEnd);
        }
    }

    [Fact]
    public void AllCategories_HaveNonEmptyIconKey()
    {
        foreach (var (key, theme) in CategoryThemeConfig.Categories)
        {
            Assert.False(string.IsNullOrWhiteSpace(theme.IconKey),
                $"Category '{key}' has empty IconKey");
        }
    }

    [Fact]
    public void AllCategoryKeys_AreLowercase()
    {
        foreach (var key in CategoryThemeConfig.Categories.Keys)
        {
            Assert.Equal(key, key.ToLowerInvariant());
        }
    }

    [Fact]
    public void TransactionCategoryKeys_AllExistInCategories()
    {
        foreach (var key in CategoryThemeConfig.TransactionCategoryKeys)
        {
            Assert.True(CategoryThemeConfig.Categories.ContainsKey(key),
                $"TransactionCategoryKey '{key}' not found in Categories dictionary");
        }
    }

    [Fact]
    public void TransactionCategoryKeys_HasExpectedCount()
    {
        // 25 expense + 8 income + 1 transfer + 2 general = 36
        Assert.Equal(36, CategoryThemeConfig.TransactionCategoryKeys.Count);
    }

    [Fact]
    public void GetTheme_ReturnsCorrectTheme()
    {
        var theme = CategoryThemeConfig.GetTheme("food");
        Assert.Equal("Food & Dining", theme.DisplayName);
    }

    [Fact]
    public void GetTheme_ReturnsDefault_ForUnknownKey()
    {
        var theme = CategoryThemeConfig.GetTheme("nonexistent_key");
        Assert.Equal(CategoryThemeConfig.Default, theme);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetTheme_ReturnsDefault_ForNullOrWhitespace(string? key)
    {
        var theme = CategoryThemeConfig.GetTheme(key);
        Assert.Equal(CategoryThemeConfig.Default, theme);
    }
}
