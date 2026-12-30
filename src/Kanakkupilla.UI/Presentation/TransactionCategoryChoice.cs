using Avalonia.Controls;
using Avalonia.Media;
using System.Globalization;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.ViewModels;

public sealed class TransactionCategoryChoice
{
    public override string ToString() => Label;

    public string Key { get; }
    public string Label { get; }
    public string GroupLabel { get; }
    public string IconKey { get; }
    public string ColorHex { get; }
    public IBrush ColorBrush { get; }
    public SpendingNature Nature { get; }
    public bool IsVisible { get; }
    public IReadOnlyList<string> SearchAliases { get; }
    public string NatureLabel => Nature switch
    {
        SpendingNature.Must => TransactionCategoryChoiceLoader.GetString("Category.Nature.Must", "Must"),
        SpendingNature.Need => TransactionCategoryChoiceLoader.GetString("Category.Nature.Need", "Need"),
        SpendingNature.Want => TransactionCategoryChoiceLoader.GetString("Category.Nature.Want", "Want"),
        _ => string.Empty,
    };
    public bool HasSecondaryLabel => GroupLabel.Length > 0 || NatureLabel.Length > 0;
    public string SecondaryLabel => NatureLabel.Length == 0
        ? GroupLabel
        : GroupLabel.Length == 0
            ? NatureLabel
            : $"{GroupLabel} · {NatureLabel}";

    public TransactionCategoryChoice(
        string key,
        string label,
        string? groupLabel = null,
        string? iconKey = null,
        string? colorHex = null,
        SpendingNature nature = SpendingNature.Unspecified,
        bool isVisible = true,
        IReadOnlyList<string>? searchAliases = null)
    {
        var theme = CategoryThemeConfig.GetTheme(key);
        Key = key;
        Label = label;
        GroupLabel = groupLabel ?? string.Empty;
        IconKey = iconKey ?? theme.IconKey;
        ColorHex = colorHex ?? theme.GradientStart;
        ColorBrush = new SolidColorBrush(Color.Parse(ColorHex));
        Nature = nature;
        IsVisible = isVisible;
        SearchAliases = searchAliases?
            .Where(alias => !string.IsNullOrWhiteSpace(alias))
            .Select(alias => alias.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];
    }

    public bool MatchesSearch(string? searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
            return true;

        var terms = new[] { Label, GroupLabel, Key.Replace('_', ' ') }
            .Concat(SearchAliases);
        var tokens = searchText.Split(
            ' ',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return tokens.All(token => terms.Any(term =>
            CultureInfo.InvariantCulture.CompareInfo.IndexOf(
                term,
                token,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0));
    }
}

public static class TransactionCategoryChoiceLoader
{
    public static IReadOnlyList<TransactionCategoryChoice> CreateDefaults(
        TransactionType transactionType,
        IEnumerable<string>? allowedKeys = null)
    {
        var allowed = allowedKeys?.ToHashSet(StringComparer.Ordinal);
        return CategoryThemeConfig.GetTransactionCategoryKeys(transactionType)
            .Where(key => allowed is null || allowed.Contains(key))
            .Select(key =>
            {
                var theme = CategoryThemeConfig.GetTheme(key);
                var group = CategoryPresentationPolicy.GetGroups(transactionType)
                    .Single(item => item.Key == CategoryPresentationPolicy.GetDefaultGroupKey(
                        transactionType,
                        key));
                return new TransactionCategoryChoice(
                    key,
                    GetString($"Category.Name.{key}", theme.DisplayName),
                    GetString(group.LocalizationKey, group.DisplayName),
                    theme.IconKey,
                    theme.GradientStart);
            })
            .ToList();
    }

    public static async Task<IReadOnlyList<TransactionCategoryChoice>> LoadAsync(
        ICategoryPresentationService? service,
        TransactionType transactionType,
        IEnumerable<string>? preserveCanonicalKeys = null,
        IEnumerable<string>? allowedKeys = null,
        CancellationToken ct = default)
    {
        if (service is null)
            return CreateDefaults(transactionType, allowedKeys);

        var preserved = preserveCanonicalKeys?
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal) ?? [];
        var allowed = allowedKeys?.ToHashSet(StringComparer.Ordinal);
        var catalog = await service.GetCatalogAsync(
            transactionType,
            includeHidden: true,
            ct: ct);
        return catalog.Groups
            .SelectMany(group => group.Categories)
            .Where(item => item.IsVisible || preserved.Contains(item.CanonicalKey))
            .Where(item => allowed is null || allowed.Contains(item.CanonicalKey))
            .Select(item => new TransactionCategoryChoice(
                item.CanonicalKey,
                item.DisplayName.Equals(item.CanonicalDisplayName, StringComparison.Ordinal)
                    ? GetString($"Category.Name.{item.CanonicalKey}", item.CanonicalDisplayName)
                    : item.DisplayName,
                GetString(item.GroupLocalizationKey, item.GroupDisplayName),
                item.IconKey,
                item.ColorHex,
                item.Nature,
                item.IsVisible,
                item.SearchAliases))
            .ToList();
    }

    internal static string GetString(string key, string englishFallback)
        => Avalonia.Application.Current?.TryFindResource(key, out var value) == true &&
           value is string text &&
           !string.IsNullOrWhiteSpace(text)
            ? text
            : englishFallback;
}
