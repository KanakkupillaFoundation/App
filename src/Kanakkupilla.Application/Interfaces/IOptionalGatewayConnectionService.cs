using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface IOptionalGatewayConnectionService
{
    /// <summary>Settled current-state notification; observers must reread the safe memory cache.</summary>
    event EventHandler? StateChanged;

    /// <summary>Never starts or waits for native storage or HTTP.</summary>
    GatewayConnectionStatusDto GetCachedStatus();

    /// <summary>Explicit shared native load with a two-second cancellable caller wait; no HTTP.</summary>
    Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default);

    /// <summary>Requires a complete replacement. Never retains a token for a changed recipient or spends HTTP.</summary>
    Task<GatewayConnectionStatusDto> SaveConfigurationAsync(
        string baseAddress, string accessToken, bool consentEnabled, CancellationToken ct = default);

    /// <summary>Explicit consent-only discovery. Callers share work; invalidation retains its admission slot until actual settlement.</summary>
    Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default);

    /// <summary>Disables consent before restore/reset, retaining device-owned configuration; no HTTP.</summary>
    Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default);

    /// <summary>Explicit removal, including before local-data erase; no native load or HTTP is needed.</summary>
    Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default);

    /// <summary>Owner invalidation on departure/background/lock. Does not release entered native operations.</summary>
    void CancelPendingCheck();
}


/// <summary>
/// Optional capability on the same configuration receiver. Begin returns its exact
/// original work task, covering entered child operations and finalization. Observe the
/// retained task boundedly with WaitAsync; never invoke the bounded API again to obtain
/// an observer. Operation cancellation may prevent effects but does not shorten entered
/// native/HTTP custody. Existing safe DTO outcomes and credential privacy remain in force;
/// this capability supplies no native/profile admission or baseline proof.
/// </summary>
public interface IOptionalGatewayOriginalOperations
{
    Task<GatewayConnectionStatusDto> BeginLoadConfigurationAsync(CancellationToken operationCt = default);
    Task<GatewayConnectionStatusDto> BeginSaveConfigurationAsync(
        string baseAddress, string accessToken, bool consentEnabled, CancellationToken operationCt = default);
    Task<GatewayConnectionStatusDto> BeginCheckCapabilitiesAsync(CancellationToken operationCt = default);
    Task<GatewayConnectionStatusDto> BeginDisableAsync(CancellationToken operationCt = default);
    Task<GatewayConnectionStatusDto> BeginForgetAsync(CancellationToken operationCt = default);
}
