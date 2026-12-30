using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Tests.Entities;

public sealed class BalanceSheetEntityTests
{
    private static readonly DateTime Now = new(2026, 7, 18, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Asset_CreateAndUpdate_NormalizesBoundedDetails()
    {
        var asset = Asset.Create(Guid.NewGuid(), "  Family home  ", AssetCategory.RealEstate, "  Main residence  ", Now);

        asset.UpdateDetails(" Home ", AssetCategory.RealEstate, null, Now.AddMinutes(1));

        Assert.Equal("Home", asset.Name);
        Assert.Null(asset.Notes);
        Assert.Equal(Now.AddMinutes(1), asset.LastModifiedAtUtc);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.01)]
    public void AssetOwnership_Create_RejectsInvalidShare(decimal share)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AssetOwnership.Create(Guid.NewGuid(), null, share, Now));
    }

    [Fact]
    public void AssetValuationSnapshot_ExposesNoPublicMutationPath()
    {
        var valuation = AssetValuationSnapshot.Create(
            Guid.NewGuid(),
            1_250_000m,
            Currency.INR,
            new DateOnly(2026, 7, 18),
            AssetValuationMethod.ProfessionalAppraisal,
            "Registered valuer report",
            ValuationConfidence.High,
            null,
            null,
            Now);

        Assert.Equal(1_250_000m, valuation.Amount);
        Assert.All(
            typeof(AssetValuationSnapshot).GetProperties(),
            property => Assert.False(property.SetMethod?.IsPublic ?? false));
    }

    [Fact]
    public void Liability_Create_RejectsOutOfRangeFinancialValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Liability.Create(
            Guid.NewGuid(),
            "Mortgage",
            LiabilityCategory.Mortgage,
            -1m,
            Currency.INR,
            8m,
            null,
            null,
            null,
            Now));

        Assert.Throws<ArgumentOutOfRangeException>(() => Liability.Create(
            Guid.NewGuid(),
            "Mortgage",
            LiabilityCategory.Mortgage,
            1m,
            Currency.INR,
            101m,
            null,
            null,
            null,
            Now));
    }
}
