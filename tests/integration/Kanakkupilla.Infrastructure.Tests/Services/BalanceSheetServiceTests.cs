using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class BalanceSheetServiceTests : IDisposable
{
    private static readonly DateOnly ValuationDate = new(2026, 7, 18);
    private readonly Data.KanakkupillaDbContext _context = TestDbContextFactory.Create();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly BalanceSheetService _service;

    public BalanceSheetServiceTests()
    {
        _context.Users.Add(new User
        {
            Id = _userId,
            DisplayName = "Balance sheet",
            PreferredCurrency = Currency.INR,
            HasCompletedSetup = true,
        });
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Cash account",
            AccountType = AccountType.Savings,
            Currency = Currency.INR,
            InitialBalance = 50_000m,
        };
        _context.Accounts.Add(account);
        _context.Transactions.Add(OpeningBalanceTransactionFactory.Create(
            account,
            ValuationDate,
            account.CreatedAtUtc));
        _context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Currency = Currency.USD,
            RateToInr = 83m,
            Notes = "Manual test rate",
        });
        _context.LoanEmis.Add(new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Tracked loan",
            OutstandingAmount = 100_000m,
            EmiAmount = 10_000m,
            RemainingMonths = 10,
            Currency = Currency.INR,
        });
        _context.SaveChanges();

        var userRepository = new UserRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(userRepository);
        var phaseRepository = new PhaseOneRepository(_context, TimeProvider.System);
        _service = new BalanceSheetService(
            currentUser,
            new BalanceSheetRepository(_context),
            new AccountRepository(_context, TimeProvider.System),
            phaseRepository,
            phaseRepository,
            phaseRepository,
            TimeProvider.System);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetSnapshotAsync_ReconcilesCashAssetsAndLiabilitiesExactlyOnce()
    {
        await _service.CreateAssetAsync(CreateAsset(
            "Index fund",
            AssetCategory.Investment,
            1_000m,
            Currency.USD));
        await _service.CreateAssetAsync(CreateAsset(
            "Family home",
            AssetCategory.RealEstate,
            1_000_000m,
            Currency.INR));
        await _service.CreateLiabilityAsync(new SaveLiabilityDto(
            "Family debt",
            LiabilityCategory.PersonalLoan,
            200_000m,
            Currency.INR,
            8m));

        var snapshot = await _service.GetSnapshotAsync();

        Assert.True(snapshot.IsComplete);
        Assert.Equal(50_000m, snapshot.CashAndAccounts);
        Assert.Equal(83_000m, snapshot.Investments);
        Assert.Equal(1_000_000m, snapshot.OtherAssets);
        Assert.Equal(300_000m, snapshot.Liabilities);
        Assert.Equal(833_000m, snapshot.NetWorth);
        Assert.Equal(snapshot.TotalAssets - snapshot.Liabilities, snapshot.NetWorth);
        Assert.Equal(5, snapshot.Lines.Count);
    }

    [Fact]
    public async Task RecordValuationAsync_CorrectionAppendsAndSupersedesWithoutMutation()
    {
        var assetId = await _service.CreateAssetAsync(CreateAsset(
            "Vehicle",
            AssetCategory.Vehicle,
            500_000m,
            Currency.INR));
        var original = Assert.Single((await _service.GetAssetAsync(assetId))!.Valuations);

        var replacementId = await _service.RecordValuationAsync(
            assetId,
            new AssetValuationInputDto(
                475_000m,
                Currency.INR,
                original.AsOfDate,
                AssetValuationMethod.MarketComparison,
                "Comparable listings",
                ValuationConfidence.Medium),
            original.Id);

        var detail = await _service.GetAssetAsync(assetId);
        Assert.NotNull(detail);
        Assert.Equal(2, detail.Valuations.Count);
        Assert.True(detail.Valuations.Single(value => value.Id == original.Id).IsSuperseded);
        Assert.Equal(original.Id, detail.Valuations.Single(value => value.Id == replacementId).SupersedesSnapshotId);
        Assert.Equal(500_000m, detail.Valuations.Single(value => value.Id == original.Id).Amount);
    }

    [Fact]
    public async Task CreateAssetAsync_RejectsOwnershipTotalsOtherThanOneHundredPercent()
    {
        var input = CreateAsset("Shared asset", AssetCategory.Other, 10m, Currency.INR) with
        {
            Ownerships = [new AssetOwnershipInputDto(null, 75m)],
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAssetAsync(input));
        Assert.Empty(_context.Assets);
    }

    [Fact]
    public async Task GetSnapshotAsync_MarksMissingCurrencyRatesInsteadOfUsingFallbacks()
    {
        await _service.CreateAssetAsync(CreateAsset(
            "Euro asset",
            AssetCategory.Investment,
            100m,
            Currency.EUR));

        var snapshot = await _service.GetSnapshotAsync();

        Assert.False(snapshot.IsComplete);
        Assert.Contains(Currency.EUR, snapshot.MissingExchangeRates);
        Assert.DoesNotContain(snapshot.Lines, line => line.Name == "Euro asset");
    }

    private static CreateAssetDto CreateAsset(
        string name,
        AssetCategory category,
        decimal amount,
        Currency currency)
        => new(
            name,
            category,
            null,
            [new AssetOwnershipInputDto(null, 100m)],
            new AssetValuationInputDto(
                amount,
                currency,
                ValuationDate,
                AssetValuationMethod.ManualEstimate,
                "Manual test value",
                ValuationConfidence.Medium));
}
