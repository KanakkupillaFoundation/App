using System.Text.Json;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class CategoryPresentationServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 3, 8, 15, 0, TimeSpan.Zero);
    private readonly Data.KanakkupillaDbContext _context = TestDbContextFactory.Create();
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(Now);

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetCatalogAsync_WithoutProfileReturnsCanonicalDefaults()
    {
        var catalog = await CreateService().GetCatalogAsync(TransactionType.Expense);

        Assert.Equal(CategoryThemeConfig.ExpenseTransactionCategoryKeys.Count, catalog.VisibleCount);
        Assert.Equal(0, catalog.HiddenCount);
        Assert.Equal(CategoryPresentationPolicy.ExpenseGroups.Count, catalog.Groups.Count);
        Assert.All(catalog.Groups.SelectMany(group => group.Categories), item =>
        {
            Assert.Equal(item.CanonicalDisplayName, item.DisplayName);
            Assert.True(item.IsVisible);
            Assert.False(item.IsCustomized);
            Assert.Empty(item.SearchAliases);
        });
    }

    [Fact]
    public async Task SaveAsync_PersistsBoundedOverlayAndSearchesAliases()
    {
        var user = await AddUserAsync(hasCompletedSetup: true);
        var service = CreateService();

        await service.SaveAsync(new CategoryPresentationUpdateDto(
            TransactionType.Expense,
            "food",
            "Meals out",
            "lifestyle",
            "IconFood",
            "#d84315",
            false,
            SpendingNature.Want,
            [" Lunch ", "Dining Out"],
            7));

        var persisted = await _context.CategoryPresentationPreferences.SingleAsync();
        Assert.Equal(user.Id, persisted.UserId);
        Assert.Equal("food", persisted.CanonicalCategoryKey);
        Assert.Equal("#D84315", persisted.ColorHex);
        Assert.Equal("[\"Dining Out\",\"Lunch\"]", persisted.SearchAliasesJson);
        Assert.Equal(Now.UtcDateTime, persisted.CreatedAtUtc);
        Assert.Equal(Now.UtcDateTime, persisted.UpdatedAtUtc);
        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.Budgets);

        var defaultCatalog = await service.GetCatalogAsync(TransactionType.Expense);
        Assert.Equal(1, defaultCatalog.HiddenCount);
        Assert.DoesNotContain(
            defaultCatalog.Groups.SelectMany(group => group.Categories),
            item => item.CanonicalKey == "food");

        var searched = await service.GetCatalogAsync(
            TransactionType.Expense,
            searchText: "dining out",
            includeHidden: true);
        var customized = Assert.Single(searched.Groups.SelectMany(group => group.Categories));
        Assert.Equal("food", customized.CanonicalKey);
        Assert.Equal("Meals out", customized.DisplayName);
        Assert.Equal(SpendingNature.Want, customized.Nature);
        Assert.True(customized.IsCustomized);

        var preserved = await service.GetCatalogAsync(
            TransactionType.Expense,
            preserveCanonicalKey: "food");
        Assert.Contains(
            preserved.Groups.SelectMany(group => group.Categories),
            item => item.CanonicalKey == "food");
    }

    [Fact]
    public async Task SaveAsync_RequiresCompletedLocalSetup()
    {
        await AddUserAsync(hasCompletedSetup: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService().SaveAsync(CreateDefaultUpdate("food")));

        Assert.Contains("Complete local setup", exception.Message, StringComparison.Ordinal);
        Assert.Empty(_context.CategoryPresentationPreferences);
    }

    [Fact]
    public async Task ResetAsync_RemovesOnlySelectedPresentationOverlay()
    {
        await AddUserAsync(hasCompletedSetup: true);
        var service = CreateService();
        await service.SaveAsync(CreateDefaultUpdate("food") with { DisplayNameOverride = "Meals" });
        await service.SaveAsync(CreateDefaultUpdate("travel") with { DisplayNameOverride = "Trips" });

        await service.ResetAsync(TransactionType.Expense, "food");

        var remaining = Assert.Single(_context.CategoryPresentationPreferences);
        Assert.Equal("travel", remaining.CanonicalCategoryKey);
        var food = (await service.GetCatalogAsync(TransactionType.Expense, searchText: "food"))
            .Groups.SelectMany(group => group.Categories)
            .Single();
        Assert.Equal("Food & Dining", food.DisplayName);
        Assert.False(food.IsCustomized);
    }

    [Fact]
    public async Task ResetAllAsync_RemovesOnlyCurrentProfilesPresentationOverlays()
    {
        var user = await AddUserAsync(hasCompletedSetup: true);
        var service = CreateService();
        await service.SaveAsync(CreateDefaultUpdate("food") with { DisplayNameOverride = "Meals" });
        await service.SaveAsync(CreateDefaultUpdate("travel") with { DisplayNameOverride = "Trips" });

        var otherUser = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Other profile",
            HasCompletedSetup = true,
            CreatedAtUtc = Now.UtcDateTime,
        };
        _context.Users.Add(otherUser);
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = otherUser.Id,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Other meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            SearchAliasesJson = "[]",
            CreatedAtUtc = Now.UtcDateTime,
            UpdatedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();

        await service.ResetAllAsync();

        var remaining = Assert.Single(_context.CategoryPresentationPreferences);
        Assert.Equal(otherUser.Id, remaining.UserId);
        Assert.DoesNotContain(
            _context.CategoryPresentationPreferences,
            preference => preference.UserId == user.Id);
        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.Budgets);
    }

    [Fact]
    public async Task CorruptAliasJson_FailsCatalogAndDatabaseInvariantValidation()
    {
        var user = await AddUserAsync(hasCompletedSetup: true);
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            SearchAliasesJson = "{\"not\":\"an array\"}",
            CreatedAtUtc = Now.UtcDateTime,
            UpdatedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService().GetCatalogAsync(TransactionType.Expense));
        var invariantFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(_context, CancellationToken.None));
        Assert.Contains("Category presentation preference", invariantFailure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PersonalDataExport_WritesAliasesAsStructuredArray()
    {
        await AddUserAsync(hasCompletedSetup: true);
        await CreateService().SaveAsync(CreateDefaultUpdate("food") with
        {
            DisplayNameOverride = "Meals",
            SearchAliases = ["Lunch", "Dining"],
            Nature = SpendingNature.Need,
        });
        await using var destination = new MemoryStream();

        await new PersonalDataExportService(_context, _timeProvider)
            .ExportJsonAsync(destination);

        using var document = JsonDocument.Parse(destination.ToArray());
        var exported = Assert.Single(document.RootElement
            .GetProperty("data")
            .GetProperty("categoryPresentationPreferences")
            .EnumerateArray());
        Assert.Equal("food", exported.GetProperty("canonicalCategoryKey").GetString());
        Assert.Equal("Meals", exported.GetProperty("displayNameOverride").GetString());
        Assert.Equal("Need", exported.GetProperty("nature").GetString());
        Assert.Equal(
            ["Dining", "Lunch"],
            exported.GetProperty("searchAliases").EnumerateArray().Select(item => item.GetString()));
    }

    private CategoryPresentationService CreateService()
    {
        var repository = new UserRepository(_context, _timeProvider);
        return new CategoryPresentationService(
            _context,
            new CurrentUserProvider(repository),
            _timeProvider);
    }

    private async Task<User> AddUserAsync(bool hasCompletedSetup)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Local profile",
            HasCompletedSetup = hasCompletedSetup,
            CreatedAtUtc = Now.UtcDateTime,
        };
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    private static CategoryPresentationUpdateDto CreateDefaultUpdate(string canonicalKey)
    {
        var theme = CategoryThemeConfig.GetTheme(canonicalKey);
        return new CategoryPresentationUpdateDto(
            TransactionType.Expense,
            canonicalKey,
            null,
            CategoryPresentationPolicy.GetDefaultGroupKey(TransactionType.Expense, canonicalKey),
            theme.IconKey,
            theme.GradientStart,
            true,
            SpendingNature.Unspecified,
            [],
            0);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
