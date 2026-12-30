using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record CategoryPresentationCatalogDto(
    TransactionType TransactionType,
    int VisibleCount,
    int HiddenCount,
    IReadOnlyList<CategoryPresentationGroupDto> Groups);

public sealed record CategoryPresentationGroupDto(
    string Key,
    string DisplayName,
    string LocalizationKey,
    IReadOnlyList<CategoryPresentationItemDto> Categories);

public sealed record CategoryPresentationItemDto(
    TransactionType TransactionType,
    string CanonicalKey,
    string CanonicalDisplayName,
    string DisplayName,
    string GroupKey,
    string GroupDisplayName,
    string GroupLocalizationKey,
    string IconKey,
    string ColorHex,
    bool IsVisible,
    SpendingNature Nature,
    IReadOnlyList<string> SearchAliases,
    int SortOrder,
    bool IsCustomized);

public sealed record CategoryPresentationUpdateDto(
    TransactionType TransactionType,
    string CanonicalKey,
    string? DisplayNameOverride,
    string GroupKey,
    string IconKey,
    string ColorHex,
    bool IsVisible,
    SpendingNature Nature,
    IReadOnlyList<string> SearchAliases,
    int SortOrder);
