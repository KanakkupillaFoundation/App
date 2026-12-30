using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class CategoryPresentationService : ICategoryPresentationService
{
    private readonly KanakkupillaDbContext _db;
    private readonly ICurrentUserProvider _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly DatabaseRequestConnection? _request;

    public CategoryPresentationService(
        KanakkupillaDbContext db,
        ICurrentUserProvider currentUser,
        TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _db = db;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<CategoryPresentationCatalogDto> GetCatalogAsync(
        TransactionType transactionType,
        string? searchText = null,
        bool includeHidden = false,
        string? preserveCanonicalKey = null,
        CancellationToken ct = default)
    {
        CategoryPresentationPolicy.EnsureSupportedTransactionType(transactionType);
        var canonicalKeys = CategoryThemeConfig.GetTransactionCategoryKeys(transactionType);
        if (preserveCanonicalKey is not null &&
            !canonicalKeys.Contains(preserveCanonicalKey, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                "The category to preserve is not valid for this transaction type.",
                nameof(preserveCanonicalKey));
        }

        var snapshot = await _currentUser.GetSnapshotAsync(ct);
        var preferences = snapshot.UserId.HasValue
            ? await _db.CategoryPresentationPreferences.AsNoTracking()
                .Where(preference =>
                    preference.UserId == snapshot.UserId.Value &&
                    preference.TransactionType == transactionType)
                .ToListAsync(ct)
            : [];

        Dictionary<string, StoredPreference> preferencesByKey;
        try
        {
            preferencesByKey = preferences
                .Select(MapStoredPreference)
                .ToDictionary(preference => preference.Entity.CanonicalCategoryKey, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            throw new InvalidOperationException(
                "Stored category presentation preferences are invalid and must be reset before use.",
                ex);
        }

        var allItems = canonicalKeys
            .Select((canonicalKey, index) => MapItem(
                transactionType,
                canonicalKey,
                index * 10,
                preferencesByKey.GetValueOrDefault(canonicalKey)))
            .ToList();
        var filteredItems = allItems
            .Where(item =>
                includeHidden ||
                item.IsVisible ||
                item.CanonicalKey.Equals(preserveCanonicalKey, StringComparison.Ordinal))
            .Where(item => CategoryPresentationPolicy.MatchesSearch(
                searchText ?? string.Empty,
                item.CanonicalKey,
                item.CanonicalDisplayName,
                item.DisplayName,
                item.SearchAliases))
            .ToList();

        var groups = CategoryPresentationPolicy.GetGroups(transactionType)
            .Select(group => new CategoryPresentationGroupDto(
                group.Key,
                group.DisplayName,
                group.LocalizationKey,
                filteredItems
                    .Where(item => item.GroupKey.Equals(group.Key, StringComparison.Ordinal))
                    .OrderBy(item => item.SortOrder)
                    .ThenBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => item.CanonicalKey, StringComparer.Ordinal)
                    .ToList()))
            .Where(group => group.Categories.Count > 0)
            .ToList();

        return new CategoryPresentationCatalogDto(
            transactionType,
            allItems.Count(item => item.IsVisible),
            allItems.Count(item => !item.IsVisible),
            groups);
    }

    public async Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(update.SearchAliases);
        CategoryPresentationPolicy.EnsureSupportedTransactionType(update.TransactionType);

        var displayNameOverride = string.IsNullOrWhiteSpace(update.DisplayNameOverride)
            ? null
            : update.DisplayNameOverride.Trim();
        var canonicalKey = update.CanonicalKey.Trim();
        var groupKey = update.GroupKey.Trim();
        var iconKey = update.IconKey.Trim();
        var colorHex = update.ColorHex.Trim().ToUpperInvariant();
        var aliases = CategoryPresentationPolicy.NormalizeAliases(update.SearchAliases);
        CategoryPresentationPolicy.ValidateUpdate(
            update.TransactionType,
            canonicalKey,
            displayNameOverride,
            groupKey,
            iconKey,
            colorHex,
            update.IsVisible,
            update.Nature,
            aliases,
            update.SortOrder);

        var userId = await GetReadyUserIdAsync(ct);
        var preference = await _db.CategoryPresentationPreferences.SingleOrDefaultAsync(
            item =>
                item.UserId == userId &&
                item.TransactionType == update.TransactionType &&
                item.CanonicalCategoryKey == canonicalKey,
            ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (preference is null)
        {
            preference = new CategoryPresentationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TransactionType = update.TransactionType,
                CanonicalCategoryKey = canonicalKey,
                CreatedAtUtc = now,
            };
            _db.CategoryPresentationPreferences.Add(preference);
        }

        preference.DisplayNameOverride = displayNameOverride;
        preference.GroupKey = groupKey;
        preference.IconKey = iconKey;
        preference.ColorHex = colorHex;
        preference.IsVisible = update.IsVisible;
        preference.Nature = update.Nature;
        preference.SearchAliasesJson = CategoryPresentationAliasSerializer.Serialize(aliases);
        preference.SortOrder = update.SortOrder;
        preference.UpdatedAtUtc = new[] { now, preference.CreatedAtUtc, preference.UpdatedAtUtc }.Max();
        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
    }

    public async Task ResetAsync(
        TransactionType transactionType,
        string canonicalKey,
        CancellationToken ct = default)
    {
        CategoryPresentationPolicy.EnsureSupportedTransactionType(transactionType);
        var normalizedKey = canonicalKey.Trim();
        if (!CategoryThemeConfig.GetTransactionCategoryKeys(transactionType)
                .Contains(normalizedKey, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                "The category to reset is not valid for this transaction type.",
                nameof(canonicalKey));
        }

        var userId = await GetReadyUserIdAsync(ct);
        var preference = await _db.CategoryPresentationPreferences.SingleOrDefaultAsync(
            item =>
                item.UserId == userId &&
                item.TransactionType == transactionType &&
                item.CanonicalCategoryKey == normalizedKey,
            ct);
        if (preference is null)
            return;

        _db.CategoryPresentationPreferences.Remove(preference);
        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
    }

    public async Task ResetAllAsync(CancellationToken ct = default)
    {
        var userId = await GetReadyUserIdAsync(ct);
        var preferences = await _db.CategoryPresentationPreferences
            .Where(item => item.UserId == userId)
            .ToListAsync(ct);
        if (preferences.Count == 0)
            return;

        _db.CategoryPresentationPreferences.RemoveRange(preferences);
        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Guid> GetReadyUserIdAsync(CancellationToken ct)
    {
        var snapshot = await _currentUser.GetSnapshotAsync(ct);
        if (!snapshot.UserId.HasValue || !snapshot.HasCompletedSetup)
            throw new InvalidOperationException("Complete local setup before changing category preferences.");
        return snapshot.UserId.Value;
    }

    private static StoredPreference MapStoredPreference(CategoryPresentationPreference preference)
    {
        if (preference.Id == Guid.Empty ||
            preference.UserId == Guid.Empty ||
            preference.CreatedAtUtc == default ||
            preference.UpdatedAtUtc < preference.CreatedAtUtc)
        {
            throw new InvalidDataException("Category preference identity or timestamps are invalid.");
        }

        var aliases = CategoryPresentationAliasSerializer.Deserialize(preference.SearchAliasesJson);
        CategoryPresentationPolicy.ValidateUpdate(
            preference.TransactionType,
            preference.CanonicalCategoryKey,
            preference.DisplayNameOverride,
            preference.GroupKey,
            preference.IconKey,
            preference.ColorHex,
            preference.IsVisible,
            preference.Nature,
            aliases,
            preference.SortOrder);
        return new StoredPreference(preference, aliases);
    }

    private static CategoryPresentationItemDto MapItem(
        TransactionType transactionType,
        string canonicalKey,
        int defaultSortOrder,
        StoredPreference? preference)
    {
        var theme = CategoryThemeConfig.GetTheme(canonicalKey);
        var groupKey = preference?.Entity.GroupKey ??
            CategoryPresentationPolicy.GetDefaultGroupKey(transactionType, canonicalKey);
        var group = CategoryPresentationPolicy.GetGroups(transactionType)
            .Single(item => item.Key.Equals(groupKey, StringComparison.Ordinal));
        return new CategoryPresentationItemDto(
            transactionType,
            canonicalKey,
            theme.DisplayName,
            preference?.Entity.DisplayNameOverride ?? theme.DisplayName,
            group.Key,
            group.DisplayName,
            group.LocalizationKey,
            preference?.Entity.IconKey ?? theme.IconKey,
            preference?.Entity.ColorHex ?? theme.GradientStart,
            preference?.Entity.IsVisible ?? true,
            preference?.Entity.Nature ?? SpendingNature.Unspecified,
            preference?.Aliases ?? [],
            preference?.Entity.SortOrder ?? defaultSortOrder,
            preference is not null);
    }

    private sealed record StoredPreference(
        CategoryPresentationPreference Entity,
        IReadOnlyList<string> Aliases);
}
