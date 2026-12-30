using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Audit;

/// <summary>
/// Test-scoped prefixing adapter isolating native-recovery secure-storage keys from production keys.
/// </summary>
internal sealed class AuditKeyNamespace(ISecureStorageService storage)
    : ISecureStorageService, IExistingSecureStorageDiscovery
{
    private const string KeyPrefix = "audit.20261004.native-recovery/";

    public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        if (storage is not IExistingSecureStorageDiscovery discovery)
        {
            throw new ProtectedStorageUnavailableException(
                "Configured secure storage does not support non-mutating existing-key discovery.",
                new NotSupportedException("Underlying storage does not implement IExistingSecureStorageDiscovery."));
        }

        return discovery.DiscoverExistingAsync(KeyPrefix + key);
    }

    public Task<string?> GetAsync(string key)
        => storage.GetAsync(KeyPrefix + key);

    public Task SetAsync(string key, string value)
        => storage.SetAsync(KeyPrefix + key, value);

    public Task<bool> RemoveAsync(string key)
        => storage.RemoveAsync(KeyPrefix + key);
}
