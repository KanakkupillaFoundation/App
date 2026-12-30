using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.UI.Services;

public static class ExchangeRatePresentation
{
    public static string Describe(ValuationExchangeRateProvenanceDto? provenance)
    {
        if (provenance?.Source != ValuationExchangeRateSourceKind.ExchangeRateApiCache)
            return "Currency estimates use saved manual rates.";
        var date = provenance.AsOfUtc?.UtcDateTime.ToString("dd MMM yyyy, HH:mm") ?? "unknown date";
        return $"Currency estimates use {(provenance.IsStale ? "stale " : string.Empty)}cached ExchangeRate-API rates as of {date} UTC. Recorded native amounts and saved contribution rates stay unchanged.";
    }
}

/// <summary>Refreshes one visible visit and removes its subscription on departure.</summary>
public sealed class LiveExchangeRateVisitBinding(
    ILiveExchangeRateSession? session,
    Func<Task> refresh,
    Func<Func<Task>, Task>? ownRefresh = null) : IDisposable
{
    private Action? _handler;
    private long _version;

    public void Attach()
    {
        Dispose();
        if (session is null) return;
        var version = _version;
        _handler = () =>
        {
            if (version != _version) return;
            _ = ownRefresh is null ? RefreshSafelyAsync(version)
                : ownRefresh(() => RefreshSafelyAsync(version));
        };
        session.RatesChanged += _handler;
    }

    private async Task RefreshSafelyAsync(long version)
    {
        if (version != _version) return;
        try { await refresh(); }
        catch (OperationCanceledException) { }
        catch (Exception) { /* The owning view presents its safe load status. */ }
    }

    public void Dispose()
    {
        _version++;
        if (session is not null && _handler is not null) session.RatesChanged -= _handler;
        _handler = null;
    }
}
