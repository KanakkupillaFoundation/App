using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Queries existing protected values without creating or upgrading provider state.</summary>
/// <remarks>
/// The original host must first admit the instance and existing entries under exclusive ownership.
/// This capability neither grants mutation authority nor establishes a complete protected baseline.
/// </remarks>
public interface IExistingSecureStorageDiscovery
{
    Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key);
}
