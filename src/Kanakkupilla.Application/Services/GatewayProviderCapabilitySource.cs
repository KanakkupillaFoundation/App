using System.Collections.Immutable;
using Innvt.Framework.AI.Abstractions;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Projects the optional gateway's safe metadata into the shared provider port.
/// Configuration, consent, credentials and request admission stay with the host service.
/// Construction and cached reads never load protected storage or contact a provider.
/// </summary>
public sealed class GatewayProviderCapabilitySource(IOptionalGatewayConnectionService connection)
    : IProviderCapabilitySource
{
    public event EventHandler? StateChanged
    {
        add => connection.StateChanged += value;
        remove => connection.StateChanged -= value;
    }

    public ProviderCapabilitySnapshot GetCachedStatus() => Project(connection.GetCachedStatus());

    public async Task<ProviderCapabilitySnapshot> DiscoverAsync(CancellationToken ct = default)
        => Project(await connection.CheckCapabilitiesAsync(ct).ConfigureAwait(false));

    /// <summary>Checks actual receiver correspondence; it grants no native admission.</summary>
    public bool UsesConnection(IOptionalGatewayConnectionService expected)
        => ReferenceEquals(connection, expected);

    /// <summary>Returns the SAME receiver's original Task literally, never a projection.</summary>
    public Task<GatewayConnectionStatusDto> BeginCheckCapabilitiesAsync(CancellationToken operationCt = default)
        => connection is IOptionalGatewayOriginalOperations original
            ? original.BeginCheckCapabilitiesAsync(operationCt)
            : throw new InvalidOperationException("The original gateway operation is unavailable.");

    // Project the action's returned outcome, rather than replacing it with a later cache read.
    public static ProviderCapabilitySnapshot Project(GatewayConnectionStatusDto status)
        => new(
            status.ConfigurationKnowledge switch
            {
                GatewayConfigurationKnowledge.Loaded => ProviderConfigurationKnowledge.Loaded,
                GatewayConfigurationKnowledge.ProtectedStorageUnavailable => ProviderConfigurationKnowledge.ProtectedStorageUnavailable,
                _ => ProviderConfigurationKnowledge.Unknown,
            },
            status.ConnectionState switch
            {
                GatewayConnectionState.Disabled => ProviderConnectionState.Disabled,
                GatewayConnectionState.NotConfigured => ProviderConnectionState.NotConfigured,
                GatewayConnectionState.ReadyToCheck => ProviderConnectionState.ReadyToCheck,
                GatewayConnectionState.Checking => ProviderConnectionState.Checking,
                GatewayConnectionState.Connected => ProviderConnectionState.Connected,
                GatewayConnectionState.Failed => ProviderConnectionState.Failed,
                _ => ProviderConnectionState.Unknown,
            },
            status.HasConfiguration, status.ConsentEnabled, status.HasAccessToken, status.CheckedAtUtc,
            status.Capabilities.IsDefault ? [] : status.Capabilities.Select(row => new ProviderCapability(
                row.Id,
                row.State switch
                {
                    GatewayCapabilityState.Disabled => ProviderCapabilityState.Disabled,
                    GatewayCapabilityState.NotConfigured => ProviderCapabilityState.NotConfigured,
                    GatewayCapabilityState.NotVerified => ProviderCapabilityState.NotVerified,
                    GatewayCapabilityState.Available => ProviderCapabilityState.Available,
                    GatewayCapabilityState.Unavailable => ProviderCapabilityState.Unavailable,
                    _ => ProviderCapabilityState.Unsupported,
                },
                row.ExecutionLocation switch
                {
                    GatewayCapabilityExecutionLocation.ServerLocal => ProviderExecutionLocation.PrivateServer,
                    GatewayCapabilityExecutionLocation.RemoteProvider => ProviderExecutionLocation.RemoteProvider,
                    GatewayCapabilityExecutionLocation.PlatformManagedLocal => ProviderExecutionLocation.PlatformManagedLocal,
                    GatewayCapabilityExecutionLocation.NotApplicable => ProviderExecutionLocation.NotApplicable,
                    _ => ProviderExecutionLocation.Unknown,
                })).ToImmutableArray(),
            status.Error switch
            {
                GatewayConnectionError.None => ProviderDiscoveryError.None,
                GatewayConnectionError.Disabled => ProviderDiscoveryError.Disabled,
                GatewayConnectionError.NotConfigured => ProviderDiscoveryError.NotConfigured,
                GatewayConnectionError.InvalidConfiguration => ProviderDiscoveryError.InvalidConfiguration,
                GatewayConnectionError.ConfigurationLoading => ProviderDiscoveryError.ConfigurationLoading,
                GatewayConnectionError.SecureStorageUnavailable => ProviderDiscoveryError.SecureStorageUnavailable,
                GatewayConnectionError.Unauthorized => ProviderDiscoveryError.Unauthorized,
                GatewayConnectionError.GatewayDisabled => ProviderDiscoveryError.GatewayDisabled,
                GatewayConnectionError.GatewayUnavailable => ProviderDiscoveryError.GatewayUnavailable,
                GatewayConnectionError.RateLimited => ProviderDiscoveryError.RateLimited,
                GatewayConnectionError.NetworkUnavailable => ProviderDiscoveryError.NetworkUnavailable,
                GatewayConnectionError.TimedOut => ProviderDiscoveryError.TimedOut,
                GatewayConnectionError.UnsupportedProtocol => ProviderDiscoveryError.UnsupportedProtocol,
                _ => ProviderDiscoveryError.InvalidResponse,
            });
}
