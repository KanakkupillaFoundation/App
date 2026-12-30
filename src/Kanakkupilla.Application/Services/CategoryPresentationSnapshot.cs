using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Resolves profile presentation metadata in one bounded load while preserving canonical keys.
/// </summary>
public sealed class CategoryPresentationSnapshot
{
    private readonly IReadOnlyDictionary<(TransactionType Type, string Key), CategoryPresentationItemDto> _items;

    private CategoryPresentationSnapshot(
        IReadOnlyDictionary<(TransactionType Type, string Key), CategoryPresentationItemDto> items)
    {
        _items = items;
    }

    public static async Task<CategoryPresentationSnapshot> LoadAsync(
        ICategoryPresentationService? service,
        IEnumerable<TransactionType> transactionTypes,
        CancellationToken ct = default)
    {
        if (service is null)
            return new CategoryPresentationSnapshot(
                new Dictionary<(TransactionType Type, string Key), CategoryPresentationItemDto>());

        var items = new Dictionary<(TransactionType Type, string Key), CategoryPresentationItemDto>();
        foreach (var type in transactionTypes
                     .Select(ToPresentationType)
                     .Where(CategoryPresentationPolicy.IsSupportedTransactionType)
                     .Distinct())
        {
            var catalog = await service.GetCatalogAsync(type, includeHidden: true, ct: ct);
            foreach (var item in catalog.Groups.SelectMany(group => group.Categories))
                items[(type, item.CanonicalKey)] = item;
        }

        return new CategoryPresentationSnapshot(items);
    }

    public ResolvedCategoryPresentation Resolve(TransactionType transactionType, string canonicalKey)
    {
        var presentationType = ToPresentationType(transactionType);
        if (_items.TryGetValue((presentationType, canonicalKey), out var item))
        {
            return new ResolvedCategoryPresentation(
                item.DisplayName,
                item.GroupDisplayName,
                item.IconKey,
                item.ColorHex,
                item.ColorHex,
                item.Nature,
                item.IsVisible);
        }

        var theme = CategoryThemeConfig.GetTheme(canonicalKey);
        return new ResolvedCategoryPresentation(
            theme.DisplayName,
            string.Empty,
            theme.IconKey,
            theme.GradientStart,
            theme.GradientEnd,
            SpendingNature.Unspecified,
            true);
    }

    public static TransactionType ToPresentationType(TransactionType transactionType)
        => transactionType == TransactionType.Investment
            ? TransactionType.Expense
            : transactionType;
}

public sealed record ResolvedCategoryPresentation(
    string DisplayName,
    string GroupDisplayName,
    string IconKey,
    string ColorStart,
    string ColorEnd,
    SpendingNature Nature,
    bool IsVisible);
