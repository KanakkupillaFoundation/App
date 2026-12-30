using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Infrastructure.Tests.Services;

internal sealed class StubCategoryPresentationService(
    params CategoryPresentationItemDto[] items) : ICategoryPresentationService
{
    private readonly IReadOnlyList<CategoryPresentationItemDto> _items = items;

    public static CategoryPresentationItemDto CreateItem(
        TransactionType transactionType,
        string canonicalKey,
        string displayName,
        string colorHex = "#006A60")
    {
        var theme = CategoryThemeConfig.GetTheme(canonicalKey);
        var group = CategoryPresentationPolicy.GetGroups(transactionType)
            .Single(candidate => candidate.Key ==
                CategoryPresentationPolicy.GetDefaultGroupKey(
                    transactionType,
                    canonicalKey));
        return new CategoryPresentationItemDto(
            transactionType,
            canonicalKey,
            theme.DisplayName,
            displayName,
            group.Key,
            group.DisplayName,
            group.LocalizationKey,
            theme.IconKey,
            colorHex,
            true,
            SpendingNature.Unspecified,
            [],
            0,
            true);
    }

    public Task<CategoryPresentationCatalogDto> GetCatalogAsync(
        TransactionType transactionType,
        string? searchText = null,
        bool includeHidden = false,
        string? preserveCanonicalKey = null,
        CancellationToken ct = default)
    {
        var matches = _items
            .Where(item => item.TransactionType == transactionType)
            .ToList();
        var groups = matches
            .GroupBy(item => new
            {
                item.GroupKey,
                item.GroupDisplayName,
                item.GroupLocalizationKey,
            })
            .Select(group => new CategoryPresentationGroupDto(
                group.Key.GroupKey,
                group.Key.GroupDisplayName,
                group.Key.GroupLocalizationKey,
                group.ToList()))
            .ToList();
        return Task.FromResult(new CategoryPresentationCatalogDto(
            transactionType,
            matches.Count,
            0,
            groups));
    }

    public Task SaveAsync(
        CategoryPresentationUpdateDto update,
        CancellationToken ct = default) => throw new NotSupportedException();

    public Task ResetAsync(
        TransactionType transactionType,
        string canonicalKey,
        CancellationToken ct = default) => throw new NotSupportedException();

    public Task ResetAllAsync(CancellationToken ct = default) =>
        throw new NotSupportedException();
}
