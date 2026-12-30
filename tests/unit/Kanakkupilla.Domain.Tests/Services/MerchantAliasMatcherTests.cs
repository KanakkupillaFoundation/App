using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class MerchantAliasMatcherTests
{
    [Theory]
    [InlineData("  Cafe--Roma / Bengaluru ", "CAFE ROMA BENGALURU")]
    [InlineData("Ｓｗｉｇｇｙ  order", "SWIGGY ORDER")]
    [InlineData("Uber\tTrip\nIndia", "UBER TRIP INDIA")]
    [InlineData("Café Roma", "CAFÉ ROMA")]
    [InlineData("കാ / ക", "കാ ക")]
    [InlineData("கா  க", "கா க")]
    [InlineData("कि-क", "कि क")]
    public void Normalize_HasDeterministicUnicodePunctuationAndWhitespaceVectors(
        string source,
        string expected)
    {
        Assert.Equal(expected, MerchantAliasMatcher.Normalize(source));
    }

    [Fact]
    public void Match_UsesTheLongestWholePhraseForTheSameTransactionType()
    {
        var shortAlias = Rule(TransactionType.Expense, "Fresh", "groceries");
        var specificAlias = Rule(TransactionType.Expense, "Fresh Market", "food");

        var match = MerchantAliasMatcher.Match(
            "UPI / Fresh Market / Kochi",
            TransactionType.Expense,
            [shortAlias, specificAlias]);

        Assert.True(match.HasSuggestion);
        Assert.Equal(specificAlias.Id, match.AliasId);
        Assert.Equal("food", match.Category);
        Assert.Contains("complete phrase", match.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_DoesNotUsePartialWordsOrTheWrongTransactionType()
    {
        var expenseAlias = Rule(TransactionType.Expense, "Cred", "shopping");

        var partial = MerchantAliasMatcher.Match(
            "CREDIT CARD PAYMENT",
            TransactionType.Expense,
            [expenseAlias]);
        var wrongType = MerchantAliasMatcher.Match(
            "CRED",
            TransactionType.Income,
            [expenseAlias]);

        Assert.False(partial.HasSuggestion);
        Assert.False(wrongType.HasSuggestion);
    }

    [Fact]
    public void Match_RejectsEquallySpecificAmbiguityInsteadOfGuessing()
    {
        var first = Rule(TransactionType.Expense, "ABC SHOP", "shopping");
        var second = Rule(TransactionType.Expense, "SHOP XYZ", "groceries");

        var match = MerchantAliasMatcher.Match(
            "ABC SHOP XYZ",
            TransactionType.Expense,
            [first, second]);

        Assert.False(match.HasSuggestion);
        Assert.True(match.IsAmbiguous);
        Assert.Contains("equally specific", match.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_ExplainsMissingSourceAndNoLocalMatch()
    {
        var missing = MerchantAliasMatcher.Match(null, TransactionType.Expense, []);
        var unmatched = MerchantAliasMatcher.Match("Unknown shop", TransactionType.Expense, []);

        Assert.Contains("No statement description", missing.Reason, StringComparison.Ordinal);
        Assert.Contains("No active local alias", unmatched.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_PreservesIndicMarksAndRepairsLegacyDerivedKeysAtUseTime()
    {
        var alias = Rule(TransactionType.Expense, "കാ", "food") with { NormalizedAlias = "ക" };
        Assert.False(MerchantAliasMatcher.Match("ക", TransactionType.Expense, [alias]).HasSuggestion);
        Assert.Equal(alias.Id, MerchantAliasMatcher.Match("UPI / കാ / Kochi", TransactionType.Expense, [alias]).AliasId);
    }

    private static MerchantAliasRule Rule(
        TransactionType type,
        string alias,
        string category)
        => new(
            Guid.NewGuid(),
            type,
            alias,
            MerchantAliasMatcher.Normalize(alias),
            category,
            "reviewed");
}
