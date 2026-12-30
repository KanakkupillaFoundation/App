using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Config;

/// <summary>
/// Centralized category visual theming for tips and transactions.
/// Gradient colors are hex strings consumed by UI gradient generation.
/// Single source of truth for category display names, gradient colors, and icon keys.
/// </summary>
public static class CategoryThemeConfig
{
    public record CategoryTheme(
        string DisplayName,
        string GradientStart,
        string GradientEnd,
        string IconKey);

    /// <summary>Fallback theme when category is not found.</summary>
    public static readonly CategoryTheme Default =
        new("General", "#6B4C1E", "#C8A94E", "IconGeneral");

    /// <summary>
    /// Unified category dictionary: tip categories + transaction categories.
    /// Keys are lowercase snake_case identifiers used as the Category field
    /// on <c>Transaction</c>, <c>Budget</c>, and <c>FinancialTip</c> entities.
    /// </summary>
    public static readonly Dictionary<string, CategoryTheme> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── Tip / Educational categories (20) ──────────────────────────
        ["budgeting"] = new("Budgeting", "#6B4C1E", "#C8A94E", "IconBudgeting"),
        ["saving"] = new("Savings", "#1B5E3B", "#4CAF50", "IconSaving"),
        ["sip"] = new("SIP & Mutual Funds", "#1565C0", "#42A5F5", "IconSip"),
        ["tax_saving"] = new("Tax Saving", "#4A148C", "#9C27B0", "IconTaxSaving"),
        ["emergency_fund"] = new("Emergency Fund", "#B71C1C", "#EF5350", "IconEmergencyFund"),
        ["credit_score"] = new("Credit Score", "#E65100", "#FF9800", "IconCreditScore"),
        ["insurance"] = new("Insurance", "#00695C", "#26A69A", "IconInsurance"),
        ["upi_safety"] = new("UPI & Digital Safety", "#283593", "#5C6BC0", "IconUpiSafety"),
        ["retirement"] = new("Retirement Planning", "#F57F17", "#FDD835", "IconRetirement"),
        ["gold"] = new("Gold Investment", "#8B6914", "#E8C547", "IconGold"),
        ["debt"] = new("Debt Management", "#880E4F", "#EC407A", "IconDebt"),
        ["real_estate"] = new("Real Estate", "#33691E", "#8BC34A", "IconRealEstate"),
        ["epf_ppf"] = new("EPF & PPF", "#0D47A1", "#2196F3", "IconEpfPpf"),
        ["nps"] = new("NPS", "#004D40", "#009688", "IconNps"),
        ["fd_rd"] = new("FD & RD", "#3E2723", "#795548", "IconFdRd"),
        ["stock_market"] = new("Stock Market", "#1A237E", "#3F51B5", "IconStockMarket"),
        ["gst"] = new("GST & Compliance", "#827717", "#CDDC39", "IconGst"),
        ["family_finance"] = new("Family Finance", "#AD1457", "#F06292", "IconFamilyFinance"),
        ["digital_banking"] = new("Digital Banking", "#006064", "#00BCD4", "IconDigitalBanking"),
        ["financial_literacy"] = new("Financial Literacy", "#4E342E", "#A1887F", "IconFinancialLiteracy"),

        // ── Expense categories (16) ────────────────────────────────────
        ["food"] = new("Food & Dining", "#D84315", "#FF7043", "IconFood"),
        ["groceries"] = new("Groceries", "#2E7D32", "#66BB6A", "IconGroceries"),
        ["rent"] = new("Rent", "#5D4037", "#8D6E63", "IconRent"),
        ["transport"] = new("Transport", "#0277BD", "#29B6F6", "IconTransport"),
        ["fuel"] = new("Fuel", "#F57F17", "#FFCA28", "IconFuel"),
        ["utilities"] = new("Utilities", "#455A64", "#78909C", "IconUtilities"),
        ["mobile_recharge"] = new("Mobile & Internet", "#00838F", "#26C6DA", "IconMobile"),
        ["shopping"] = new("Shopping", "#C62828", "#EF5350", "IconShopping"),
        ["entertainment"] = new("Entertainment", "#6A1B9A", "#AB47BC", "IconEntertainment"),
        ["health"] = new("Health & Medical", "#1B5E20", "#43A047", "IconHealth"),
        ["education"] = new("Education", "#1565C0", "#42A5F5", "IconEducation"),
        ["travel"] = new("Travel", "#00695C", "#4DB6AC", "IconTravel"),
        ["emi"] = new("EMI Payments", "#BF360C", "#E64A19", "IconEmi"),
        ["household"] = new("Household", "#4E342E", "#8D6E63", "IconHousehold"),
        ["personal_care"] = new("Personal Care", "#AD1457", "#EC407A", "IconPersonalCare"),
        ["subscriptions"] = new("Subscriptions", "#4527A0", "#7E57C2", "IconSubscriptions"),

        // ── Income categories (8) ─────────────────────────────────────
        ["salary"] = new("Salary", "#1B5E3B", "#66BB6A", "IconSalary"),
        ["freelance"] = new("Freelance Income", "#00695C", "#26A69A", "IconFreelance"),
        ["interest"] = new("Interest Income", "#0D47A1", "#42A5F5", "IconInterest"),
        ["dividend"] = new("Dividends", "#1A237E", "#5C6BC0", "IconDividend"),
        ["rental_income"] = new("Rental Income", "#5D4037", "#A1887F", "IconRentalIncome"),
        ["cashback"] = new("Cashback & Rewards", "#E65100", "#FFA726", "IconCashback"),
        ["refund"] = new("Refund", "#2E7D32", "#81C784", "IconRefund"),
        ["other_income"] = new("Other Income", "#37474F", "#78909C", "IconOtherIncome"),

        // ── Internal movement ──────────────────────────────────────────
        ["transfer"] = new("Account Transfer", "#455A64", "#90A4AE", "IconGeneral"),
        ["split"] = new("Split transaction", "#37474F", "#78909C", "IconGeneral"),

        // ── General / catch-all (2) ───────────────────────────────────
        ["gifts"] = new("Gifts & Donations", "#C2185B", "#F06292", "IconGifts"),
        ["other"] = new("Other", "#546E7A", "#90A4AE", "IconOther"),
    };

    public static readonly IReadOnlyList<string> ExpenseTransactionCategoryKeys =
    [
        "food", "groceries", "rent", "transport", "fuel", "utilities",
        "mobile_recharge", "shopping", "entertainment", "health", "education",
        "travel", "emi", "household", "personal_care", "subscriptions",
        "insurance", "debt", "gold", "sip", "real_estate",
        "epf_ppf", "nps", "fd_rd", "stock_market",
        "gifts", "other",
    ];

    public static readonly IReadOnlyList<string> IncomeTransactionCategoryKeys =
    [
        "salary", "freelance", "interest", "dividend", "rental_income",
        "cashback", "refund", "gifts", "other_income",
    ];

    /// <summary>
    /// Keys that are valid for transaction categorization (expense + income + general).
    /// Tip-only and reserved split-parent categories are excluded.
    /// </summary>
    public static readonly HashSet<string> TransactionCategoryKeys = new(
        ExpenseTransactionCategoryKeys
            .Concat(IncomeTransactionCategoryKeys)
            .Append("transfer"),
        StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> GetTransactionCategoryKeys(TransactionType type) => type switch
    {
        TransactionType.Income => IncomeTransactionCategoryKeys,
        TransactionType.Transfer => ["transfer"],
        _ => ExpenseTransactionCategoryKeys,
    };

    /// <summary>
    /// Resolves a category key to its theme. Falls back to <see cref="Default"/> for unknown keys.
    /// </summary>
    public static CategoryTheme GetTheme(string? categoryKey)
    {
        if (string.IsNullOrWhiteSpace(categoryKey))
            return Default;

        return Categories.GetValueOrDefault(categoryKey) ?? Default;
    }
}
