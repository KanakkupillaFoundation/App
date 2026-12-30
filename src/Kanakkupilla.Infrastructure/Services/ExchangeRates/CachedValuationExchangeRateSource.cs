using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Infrastructure.Services.ExchangeRates;

/// <summary>Uses a complete enabled indicative cache; otherwise preserves local manual rates.</summary>
public sealed class CachedValuationExchangeRateSource(
    ILiveExchangeRateService liveExchangeRates,
    IExchangeRateRepository manualExchangeRates) : IValuationExchangeRateSource, IDisposable
{
    private static readonly Currency[] ProviderCurrencies =
        [Currency.USD, Currency.EUR, Currency.GBP, Currency.AED, Currency.SGD];
    private readonly SemaphoreSlim _snapshotGate = new(1, 1);
    private readonly Dictionary<Guid, ValuationExchangeRateSnapshotDto> _snapshots = [];

    public async Task<ValuationExchangeRateSnapshotDto> GetSnapshotAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        // The scoped source freezes the same map for nested dashboard, plan and export reads.
        // Repository reads share a scoped DbContext and must remain sequential.
        await _snapshotGate.WaitAsync(ct);
        try
        {
            if (_snapshots.TryGetValue(userId, out var existing))
                return existing;

            var snapshot = await ReadSnapshotAsync(userId, ct);
            ct.ThrowIfCancellationRequested();
            _snapshots.Add(userId, snapshot);
            return snapshot;
        }
        finally
        {
            _snapshotGate.Release();
        }
    }

    public void Dispose() => _snapshotGate.Dispose();

    private async Task<ValuationExchangeRateSnapshotDto> ReadSnapshotAsync(Guid userId, CancellationToken ct)
    {
        // Optional protected storage and HTTP never retain this local-data operation.
        ct.ThrowIfCancellationRequested();
        var status = liveExchangeRates.GetCachedStatus();
        if (status.IsConfigurationLoaded && status.Enabled && TryReadCompleteCache(status, out var cachedRates))
        {
            return new ValuationExchangeRateSnapshotDto(
                cachedRates,
                new ValuationExchangeRateProvenanceDto(
                    ValuationExchangeRateSourceKind.ExchangeRateApiCache,
                    status.AsOfUtc,
                    status.LastFetchUtc,
                    status.NextUpdateUtc,
                    status.IsStale));
        }

        var manualRates = await manualExchangeRates.GetByUserIdAsync(userId, ct);
        var rates = manualRates
            .Where(rate => rate.IsActive && rate.RateToInr > 0m)
            .GroupBy(rate => rate.Currency)
            .ToImmutableDictionary(
                group => group.Key,
                group => group.OrderByDescending(rate => rate.UpdatedAtUtc).First().RateToInr)
            .SetItem(Currency.INR, 1m);
        return new ValuationExchangeRateSnapshotDto(rates, ValuationExchangeRateProvenanceDto.Manual);
    }

    private static bool TryReadCompleteCache(
        LiveExchangeRateStatusDto status,
        out ImmutableDictionary<Currency, decimal> rates)
    {
        rates = ImmutableDictionary<Currency, decimal>.Empty;
        if (status.Quotes.IsDefaultOrEmpty || status.Quotes.Length != ProviderCurrencies.Length ||
            status.AsOfUtc is null || status.LastFetchUtc is null || status.NextUpdateUtc is null)
        {
            return false;
        }

        var builder = ImmutableDictionary.CreateBuilder<Currency, decimal>();
        foreach (var quote in status.Quotes)
        {
            if (quote is null || !ProviderCurrencies.Contains(quote.Currency) ||
                !LiveExchangeRateQuotePolicy.IsSupportedQuote(quote.Currency, quote.RateToInr) ||
                !builder.TryAdd(quote.Currency, quote.RateToInr))
            {
                return false;
            }
        }

        builder[Currency.INR] = 1m;
        rates = builder.ToImmutable();
        return true;
    }
}
