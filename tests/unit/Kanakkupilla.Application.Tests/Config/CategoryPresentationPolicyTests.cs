using Kanakkupilla.Application.Config;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Config;

public sealed class CategoryPresentationPolicyTests
{
    [Theory]
    [InlineData(TransactionType.Expense)]
    [InlineData(TransactionType.Income)]
    [InlineData(TransactionType.Transfer)]
    public void CanonicalDefaults_AreValidEditorChoices(TransactionType transactionType)
    {
        foreach (var key in CategoryThemeConfig.GetTransactionCategoryKeys(transactionType))
        {
            var theme = CategoryThemeConfig.GetTheme(key);
            CategoryPresentationPolicy.ValidateUpdate(
                transactionType,
                key,
                null,
                CategoryPresentationPolicy.GetDefaultGroupKey(transactionType, key),
                theme.IconKey,
                theme.GradientStart,
                true,
                SpendingNature.Unspecified,
                [],
                0);
        }
    }

    [Fact]
    public void NormalizeSearchText_IsUnicodeAndPunctuationStable()
    {
        Assert.Equal("CAFÉ DINING", CategoryPresentationPolicy.NormalizeSearchText("  Cafe\u0301 / dining! "));
        Assert.True(CategoryPresentationPolicy.MatchesSearch(
            "cafe dining",
            "food",
            "Food & Dining",
            "Meals",
            ["Cafe\u0301/dining"]));
    }

    [Fact]
    public void ValidateUpdate_RejectsAliasesThatCollideAfterNormalization()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CategoryPresentationPolicy.ValidateUpdate(
                TransactionType.Expense,
                "food",
                null,
                "lifestyle",
                "IconFood",
                "#D84315",
                true,
                SpendingNature.Want,
                ["Dining-out", "dining out"],
                0));

        Assert.Contains("unique", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("കാ", "ക")]
    [InlineData("கா", "க")]
    [InlineData("कि", "क")]
    public void SearchAndAliasUniqueness_PreserveIndicVowelSigns(string withMark, string withoutMark)
    {
        Assert.NotEqual(CategoryPresentationPolicy.NormalizeSearchText(withMark),
            CategoryPresentationPolicy.NormalizeSearchText(withoutMark));
        Assert.False(CategoryPresentationPolicy.MatchesSearch(withMark, "food", "Food", "Meals", [withoutMark]));
        Assert.True(CategoryPresentationPolicy.MatchesSearch(withMark, "food", "Food", "Meals", [withMark]));
        CategoryPresentationPolicy.ValidateUpdate(TransactionType.Expense, "food", null, "lifestyle",
            "IconFood", "#D84315", true, SpendingNature.Want, [withMark, withoutMark], 0);
    }

    [Fact]
    public void ValidateUpdate_RejectsAccountingOnlyTransactionTypes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CategoryPresentationPolicy.ValidateUpdate(
                TransactionType.Investment,
                "sip",
                null,
                "wealth-and-giving",
                "IconSip",
                "#1565C0",
                true,
                SpendingNature.Unspecified,
                [],
                0));
    }
}
