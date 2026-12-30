using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>Optional direct provider access, with a protected credential and shared local cache.</summary>
public interface ILiveExchangeRateService
{
    /// <summary>Notifies when protected configuration work actually finishes; read current safe state.</summary>
    event EventHandler? ConfigurationStateChanged;

    /// <summary>Reads safe in-memory state without starting or awaiting native storage or HTTP.</summary>
    LiveExchangeRateStatusDto GetCachedStatus();

    /// <summary>
    /// Starts or joins one background protected load with a bounded, cancellable caller wait.
    /// A pending load returns unknown configuration; this never requests HTTP.
    /// </summary>
    Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Stores a replacement locally, without HTTP; its validation becomes pending.</summary>
    Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string apiKey, CancellationToken ct = default);

    Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default);

    /// <summary>Disables updates and removes the key, retaining the public cached quote snapshot.</summary>
    Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default);

    /// <summary>Invalidates pending work and removes all provider credentials and cached state.</summary>
    Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default);

    /// <summary>
    /// Shares one request. A validated key uses cache until the provider's next update;
    /// a new key requires its own successful request. Failed requests use bounded backoff.
    /// The caller wait is bounded; an entered native persistence operation retains its lifetime.
    /// </summary>
    Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default);
}


/// <summary>
/// The same provider receiver exposes an original invocation task through this optional
/// capability. Retain that exact task; a separate WaitAsync observes it without starting
/// another call. Completion joins entered load/native/HTTP work and finalization even
/// after a setup budget or operation cancellation prevents later effects. A successful
/// task still carries the existing safe DTO's no-op/error/unknown outcome. No credentials
/// are included in action metadata, and this port supplies no native/profile admission.
/// </summary>
public interface ILiveExchangeRateOriginalOperations
{
    Task<LiveExchangeRateStatusDto> BeginGetStatusAsync(CancellationToken operationCt = default);
    Task<LiveExchangeRateStatusDto> BeginReplaceApiKeyAsync(string apiKey, CancellationToken operationCt = default);
    Task<LiveExchangeRateStatusDto> BeginSetEnabledAsync(bool enabled, CancellationToken operationCt = default);
    Task<LiveExchangeRateStatusDto> BeginRemoveApiKeyAsync(CancellationToken operationCt = default);
    Task<LiveExchangeRateStatusDto> BeginClearLocalConfigurationAsync(CancellationToken operationCt = default);
    Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken operationCt = default);
}
