using Kanakkupilla.Application.Config;

namespace Kanakkupilla.Application.Services;

public static class RecurringExpenseCategoryPolicy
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
                "Select a supported household expense category.",
                nameof(category));
        }

        return normalized;
    }

    public static string NormalizeForUpdate(string category, string existingCategory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        if (category.Trim().Equals(existingCategory.Trim(), StringComparison.OrdinalIgnoreCase))
            return existingCategory.Trim();

        return NormalizeForCreate(category);
    }

    public static bool IsSupported(string? category)
        => !string.IsNullOrWhiteSpace(category) &&
           SupportedKeys.Contains(category.Trim(), StringComparer.OrdinalIgnoreCase);
}
