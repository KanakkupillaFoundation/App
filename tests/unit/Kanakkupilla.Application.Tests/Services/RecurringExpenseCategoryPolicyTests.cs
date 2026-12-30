using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class RecurringExpenseCategoryPolicyTests
{
    [Theory]
    [InlineData(" Rent ", "rent")]
    [InlineData("UTILITIES", "utilities")]
    [InlineData("insurance", "insurance")]
    [InlineData("travel", "travel")]
    public void NormalizeForCreate_AcceptsCanonicalHouseholdCategories(
        string input,
        string expected)
        => Assert.Equal(expected, RecurringExpenseCategoryPolicy.NormalizeForCreate(input));

    [Theory]
    [InlineData("salary")]
    [InlineData("transfer")]
    [InlineData("custom value")]
    public void NormalizeForCreate_RejectsNonExpenseAndFreeTextCategories(string input)
        => Assert.Throws<ArgumentException>(
            () => RecurringExpenseCategoryPolicy.NormalizeForCreate(input));

    [Fact]
    public void NormalizeForUpdate_PreservesAnUnchangedLegacyCategory()
        => Assert.Equal(
            "School fees",
            RecurringExpenseCategoryPolicy.NormalizeForUpdate(" school fees ", "School fees"));

    [Fact]
    public void NormalizeForUpdate_RequiresCanonicalCategoryWhenChangingLegacyValue()
    {
        Assert.Equal(
            "education",
            RecurringExpenseCategoryPolicy.NormalizeForUpdate("Education", "School fees"));
        Assert.Throws<ArgumentException>(
            () => RecurringExpenseCategoryPolicy.NormalizeForUpdate("Another custom value", "School fees"));
    }
}
