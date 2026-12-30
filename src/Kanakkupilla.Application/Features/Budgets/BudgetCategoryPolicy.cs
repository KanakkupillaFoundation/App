using Kanakkupilla.Application.Config;

namespace Kanakkupilla.Application.Services;

public static class BudgetCategoryPolicy
{
    public static IReadOnlyList<string> SupportedKeys =>
        CategoryThemeConfig.ExpenseTransactionCategoryKeys;

    public static string NormalizeForCreate(string category)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        var normalized = category.Trim().ToLowerInvariant();
        if (!SupportedKeys.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Select a supported expense category for this budget.",
                nameof(category));
        }

        return normalized;
    }
}
