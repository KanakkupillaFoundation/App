using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Config;

/// <summary>
/// Defines the bounded presentation layer over canonical transaction category keys.
/// None of these values participate in ledger, budget, report, or import aggregation.
/// </summary>
public static class CategoryPresentationPolicy
{
    public const int MaximumDisplayNameLength = 60;
    public const int MaximumAliasLength = 40;
    public const int MaximumAliasCount = 12;
    public const int MaximumSortOrder = 999;

    public sealed record GroupDefinition(string Key, string DisplayName, string LocalizationKey);

    public static readonly IReadOnlyList<GroupDefinition> ExpenseGroups =
    [
        new("essentials", "Essentials", "Category.Group.Essentials"),
        new("lifestyle", "Lifestyle", "Category.Group.Lifestyle"),
        new("financial-commitments", "Financial commitments", "Category.Group.FinancialCommitments"),
        new("wealth-and-giving", "Wealth and giving", "Category.Group.WealthAndGiving"),
    ];

    public static readonly IReadOnlyList<GroupDefinition> IncomeGroups =
    [
        new("earned-income", "Earned income", "Category.Group.EarnedIncome"),
        new("investment-income", "Investment income", "Category.Group.InvestmentIncome"),
        new("adjustments", "Adjustments and other income", "Category.Group.Adjustments"),
    ];

    public static readonly IReadOnlyList<GroupDefinition> TransferGroups =
    [
        new("movement", "Account movement", "Category.Group.Movement"),
    ];

    public static readonly IReadOnlyList<string> ColorChoices =
        new[]
        {
            TransactionType.Expense,
            TransactionType.Income,
            TransactionType.Transfer,
        }
        .SelectMany(CategoryThemeConfig.GetTransactionCategoryKeys)
        .Select(key => CategoryThemeConfig.GetTheme(key).GradientStart)
        .Concat(["#B3261E", "#8C1D40", "#827717"])
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public static bool IsSupportedTransactionType(TransactionType type)
        => type is TransactionType.Expense or TransactionType.Income or TransactionType.Transfer;

    public static void EnsureSupportedTransactionType(TransactionType type)
    {
        if (!IsSupportedTransactionType(type))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Category presentation supports expense, income, and transfer categories only.");
    }

    public static IReadOnlyList<GroupDefinition> GetGroups(TransactionType type) => type switch
    {
        TransactionType.Expense => ExpenseGroups,
        TransactionType.Income => IncomeGroups,
        TransactionType.Transfer => TransferGroups,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown transaction type."),
    };

    public static string GetDefaultGroupKey(TransactionType type, string canonicalKey)
    {
        ValidateCanonicalKey(type, canonicalKey);
        return type switch
        {
            TransactionType.Expense => canonicalKey switch
            {
                "food" or "shopping" or "entertainment" or "travel" or "subscriptions" => "lifestyle",
                "emi" or "debt" => "financial-commitments",
                "gold" or "sip" or "real_estate" or "epf_ppf" or "nps" or "fd_rd" or
                    "stock_market" or "gifts" or "other" => "wealth-and-giving",
                _ => "essentials",
            },
            TransactionType.Income => canonicalKey switch
            {
                "interest" or "dividend" or "rental_income" => "investment-income",
                "cashback" or "refund" or "gifts" or "other_income" => "adjustments",
                _ => "earned-income",
            },
            TransactionType.Transfer => "movement",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown transaction type."),
        };
    }

    public static IReadOnlyList<string> GetIconChoices(TransactionType type)
        => CategoryThemeConfig.GetTransactionCategoryKeys(type)
            .Select(key => CategoryThemeConfig.GetTheme(key).IconKey)
            .Append("IconGeneral")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    public static void ValidateUpdate(
        TransactionType type,
        string canonicalKey,
        string? displayNameOverride,
        string groupKey,
        string iconKey,
        string colorHex,
        bool isVisible,
        SpendingNature nature,
        IReadOnlyList<string> aliases,
        int sortOrder)
    {
        ValidateCanonicalKey(type, canonicalKey);

        var displayName = displayNameOverride?.Trim();
        if (displayName?.Length > MaximumDisplayNameLength)
            throw new ArgumentException($"A category display name cannot exceed {MaximumDisplayNameLength} characters.", nameof(displayNameOverride));

        if (!GetGroups(type).Any(group => group.Key.Equals(groupKey, StringComparison.Ordinal)))
            throw new ArgumentException("Choose a supported presentation group for this transaction type.", nameof(groupKey));

        if (!GetIconChoices(type).Contains(iconKey, StringComparer.Ordinal))
            throw new ArgumentException("Choose a supported category icon.", nameof(iconKey));

        if (!ColorChoices.Contains(colorHex, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a color from the accessible category palette.", nameof(colorHex));

        if (!Enum.IsDefined(nature) || (type != TransactionType.Expense && nature != SpendingNature.Unspecified))
            throw new ArgumentException("Must, Need, and Want apply only to expense presentation.", nameof(nature));

        if (aliases.Count > MaximumAliasCount)
            throw new ArgumentException($"A category can have at most {MaximumAliasCount} search aliases.", nameof(aliases));

        var normalizedAliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alias in aliases)
        {
            var trimmed = alias.Trim();
            if (trimmed.Length == 0 || trimmed.Length > MaximumAliasLength)
                throw new ArgumentException($"Each category alias must contain 1 to {MaximumAliasLength} characters.", nameof(aliases));
            if (!normalizedAliases.Add(NormalizeSearchText(trimmed)))
                throw new ArgumentException("Category aliases must be unique after normalization.", nameof(aliases));
        }

        if (sortOrder is < 0 or > MaximumSortOrder)
            throw new ArgumentOutOfRangeException(nameof(sortOrder), sortOrder, $"Sort order must be between 0 and {MaximumSortOrder}.");

        _ = isVisible;
    }

    public static IReadOnlyList<string> NormalizeAliases(IEnumerable<string> aliases)
        => aliases
            .Select(alias => alias.Trim())
            .Where(alias => alias.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static string NormalizeSearchText(string? value) => TextNormalization.NormalizePhrase(value);

    public static bool MatchesSearch(
        string searchText,
        string canonicalKey,
        string canonicalDisplayName,
        string displayName,
        IEnumerable<string> aliases)
    {
        var normalizedSearch = TextNormalization.FoldLatinAccents(NormalizeSearchText(searchText));
        if (normalizedSearch.Length == 0)
            return true;

        return new[] { canonicalKey, canonicalDisplayName, displayName }
            .Concat(aliases)
            .Select(candidate => TextNormalization.FoldLatinAccents(NormalizeSearchText(candidate)))
            .Any(candidate => candidate.Contains(normalizedSearch, StringComparison.Ordinal));
    }

    private static void ValidateCanonicalKey(TransactionType type, string canonicalKey)
    {
        EnsureSupportedTransactionType(type);
        if (string.IsNullOrWhiteSpace(canonicalKey) ||
            !CategoryThemeConfig.GetTransactionCategoryKeys(type).Contains(canonicalKey, StringComparer.Ordinal))
        {
            throw new ArgumentException("Choose a canonical category valid for this transaction type.", nameof(canonicalKey));
        }
    }
}
