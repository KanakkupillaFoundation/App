using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class CategoryPresentationSnapshotTests
{
    [Fact]
    public async Task LoadAsync_ResolvesCustomHiddenMetadataWithoutChangingCanonicalKey()
    {
        var service = new StubCategoryPresentationService(CreateCatalog(
            TransactionType.Expense,
            "food",
            "Meals at home",
            "#B3261E",
            isVisible: false));

        var snapshot = await CategoryPresentationSnapshot.LoadAsync(
            service,
            [TransactionType.Expense]);
        var resolved = snapshot.Resolve(TransactionType.Expense, "food");

        Assert.Equal([TransactionType.Expense], service.RequestedTypes);
        Assert.Equal("Meals at home", resolved.DisplayName);
        Assert.Equal("#B3261E", resolved.ColorStart);
        Assert.Equal("#B3261E", resolved.ColorEnd);
        Assert.False(resolved.IsVisible);
    }

    [Fact]
    public async Task LoadAsync_UsesExpenseOverlayForInvestmentEvidence()
    {
        var service = new StubCategoryPresentationService(CreateCatalog(
            TransactionType.Expense,
            "sip",
            "Mutual fund contribution",
            "#1565C0",
            isVisible: true));

        var snapshot = await CategoryPresentationSnapshot.LoadAsync(
            service,
            [TransactionType.Investment]);
        var resolved = snapshot.Resolve(TransactionType.Investment, "sip");

        Assert.Equal([TransactionType.Expense], service.RequestedTypes);
        Assert.Equal("Mutual fund contribution", resolved.DisplayName);
    }

    [Fact]
    public async Task LoadAsync_WithoutService_FallsBackToCanonicalTheme()
    {
        var snapshot = await CategoryPresentationSnapshot.LoadAsync(
            null,
            [TransactionType.Expense]);

        var resolved = snapshot.Resolve(TransactionType.Expense, "food");

        Assert.Equal("Food & Dining", resolved.DisplayName);
        Assert.True(resolved.IsVisible);
    }

    private static CategoryPresentationCatalogDto CreateCatalog(
        TransactionType transactionType,
        string canonicalKey,
        string displayName,
        string colorHex,
        bool isVisible)
        => new(
            transactionType,
            isVisible ? 1 : 0,
            isVisible ? 0 : 1,
            [
                new CategoryPresentationGroupDto(
                    "essentials",
                    "Essentials",
                    "Category.Group.Essentials",
                    [
                        new CategoryPresentationItemDto(
                            transactionType,
                            canonicalKey,
                            canonicalKey,
                            displayName,
                            "essentials",
                            "Essentials",
                            "Category.Group.Essentials",
                            "IconFood",
                            colorHex,
                            isVisible,
                            SpendingNature.Need,
                            [],
                            0,
                            true),
                    ]),
            ]);

    private sealed class StubCategoryPresentationService(
        CategoryPresentationCatalogDto catalog) : ICategoryPresentationService
    {
        public List<TransactionType> RequestedTypes { get; } = [];

        public Task<CategoryPresentationCatalogDto> GetCatalogAsync(
            TransactionType transactionType,
            string? searchText = null,
            bool includeHidden = false,
            string? preserveCanonicalKey = null,
            CancellationToken ct = default)
        {
            RequestedTypes.Add(transactionType);
            Assert.True(includeHidden);
            return Task.FromResult(catalog);
        }

        public Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ResetAsync(
            TransactionType transactionType,
            string canonicalKey,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ResetAllAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
