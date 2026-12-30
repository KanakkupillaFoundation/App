using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class FeatureIdsTests
{
    [Theory]
    [InlineData(FeatureIds.Transactions)]
    [InlineData(FeatureIds.Budgets)]
    [InlineData(FeatureIds.Goals)]
    [InlineData(FeatureIds.Assets)]
    public void AllBottomAssignable_IncludesLegacyCoreFeatures(string featureId)
    {
        Assert.Contains(featureId, FeatureIds.AllBottomAssignable);
    }

    [Theory]
    [InlineData("open transactions", FeatureIds.Transactions)]
    [InlineData("show spending", FeatureIds.Transactions)]
    [InlineData("open budgets", FeatureIds.Budgets)]
    [InlineData("show goals", FeatureIds.Goals)]
    [InlineData("show net worth", FeatureIds.Assets)]
    [InlineData("open assets", FeatureIds.Assets)]
    public void MatchFeature_MapsLegacyCoreFeatureCommands(string command, string expectedFeatureId)
    {
        Assert.Equal(expectedFeatureId, FeatureIds.MatchFeature(command));
    }

    [Theory]
    [InlineData(FeatureIds.Transactions, "Transactions")]
    [InlineData(FeatureIds.Budgets, "Budgets")]
    [InlineData(FeatureIds.Goals, "Goals")]
    [InlineData(FeatureIds.Assets, "Assets & Net Worth")]
    public void ToDisplayName_ReturnsLegacyCoreFeatureNames(string featureId, string expected)
    {
        Assert.Equal(expected, FeatureIds.ToDisplayName(featureId));
    }
}
