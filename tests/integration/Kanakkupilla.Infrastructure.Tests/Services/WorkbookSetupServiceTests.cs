using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class WorkbookSetupServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 8, 30, 0, TimeSpan.Zero);
    private readonly Data.KanakkupillaDbContext _context = TestDbContextFactory.Create();
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(Now);

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetExchangeRatesAsync_WithoutProfile_ReturnsOnlyImplicitInrBaseRate()
    {
        var service = CreateService();

        var rates = await service.GetExchangeRatesAsync();

        var rate = Assert.Single(rates);
        Assert.Equal(Currency.INR, rate.Currency);
        Assert.Equal(1m, rate.RateToInr);
        Assert.Equal("Base currency", rate.Notes);
        Assert.DoesNotContain(rates, item => item.Currency == Currency.USD);
    }

    [Fact]
    public async Task GetExchangeRatesAsync_WithProfile_DoesNotFabricateForeignRates()
    {
        AddUser();
        var service = CreateService();

        var rates = await service.GetExchangeRatesAsync();

        Assert.Collection(
            rates,
            rate =>
            {
                Assert.Equal(Currency.INR, rate.Currency);
                Assert.Equal(1m, rate.RateToInr);
            });
    }

    [Fact]
    public async Task UpsertExchangeRateAsync_PersistsManualRateProvenanceAndRecordedTime()
    {
        var userId = AddUser();
        var service = CreateService();

        await service.UpsertExchangeRateAsync(new ExchangeRateSetupDto(
            Currency.USD,
            83.25m,
            "  RBI reference rate  "));

        var saved = await _context.ExchangeRates.SingleAsync();
        Assert.Equal(userId, saved.UserId);
        Assert.Equal(Currency.USD, saved.Currency);
        Assert.Equal(83.25m, saved.RateToInr);
        Assert.Equal("RBI reference rate", saved.Notes);
        Assert.Equal(Now.UtcDateTime, saved.CreatedAtUtc);
        Assert.Equal(Now.UtcDateTime, saved.UpdatedAtUtc);

        var visible = Assert.Single(
            await service.GetExchangeRatesAsync(),
            rate => rate.Currency == Currency.USD);
        Assert.Equal(saved.Id, visible.Id);
        Assert.Equal(Now.UtcDateTime, visible.UpdatedAtUtc);
    }

    [Fact]
    public async Task UpsertExchangeRateAsync_RejectsInvalidRateCurrencyAndMissingProvenance()
    {
        AddUser();
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.UpsertExchangeRateAsync(new ExchangeRateSetupDto(Currency.USD, 0m, "Bank quote")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.UpsertExchangeRateAsync(new ExchangeRateSetupDto((Currency)999, 1m, "Bank quote")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpsertExchangeRateAsync(new ExchangeRateSetupDto(Currency.EUR, 90m, " ")));
        Assert.Empty(_context.ExchangeRates);
    }

    private WorkbookSetupService CreateService()
    {
        var repository = new PhaseOneRepository(_context, _timeProvider);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, _timeProvider));
        return new WorkbookSetupService(currentUser, repository, repository, _timeProvider);
    }

    private Guid AddUser()
    {
        var id = Guid.NewGuid();
        _context.Users.Add(new User
        {
            Id = id,
            DisplayName = "Exchange-rate test",
            PreferredCurrency = Currency.INR,
            HasCompletedSetup = true,
        });
        _context.SaveChanges();
        return id;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
