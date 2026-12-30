using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>One bounded Standard latest/INR request; failures contain no provider body or URL.</summary>
public interface IExchangeRateApiClient
{
    Task<ExchangeRateApiResultDto> FetchLatestAsync(string apiKey, CancellationToken ct = default);
}
