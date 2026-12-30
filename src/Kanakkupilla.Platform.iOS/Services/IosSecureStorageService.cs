using Foundation;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Security;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Stores values as generic-password items protected by Apple Keychain data protection.
/// Items are available only while the device is unlocked and never migrate to another device.
/// </summary>
public sealed class IosSecureStorageService : ISecureStorageService, IExistingSecureStorageDiscovery
{
    private const string ServiceName = "com.kanakkupilla.kanakkupilla";
    private const SecAccessible TargetAccessibility = SecAccessible.WhenUnlockedThisDeviceOnly;
    private readonly string _serviceName;

    public IosSecureStorageService(MobileStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _serviceName = names.HostIdentifier == MobileStorageNames.InstalledIdentifier
            ? ServiceName : names.IosKeychainServiceName;
    }

    public Task<string?> GetAsync(string key)
        => Task.FromResult(ReadValue(key, upgradeAccessibility: true));

    public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        var value = ReadValue(key, upgradeAccessibility: false);
        return Task.FromResult(value is null ? SecureStorageDiscoveryResult.Absent()
            : SecureStorageDiscoveryResult.Existing(value));
    }

    private string? ReadValue(string key, bool upgradeAccessibility)
    {
        ValidateKey(key);
        var query = CreateQuery(key);
        var match = SecKeyChain.QueryAsRecord(query, out var status);

        if (status == SecStatusCode.ItemNotFound)
            return null;
        EnsureSuccess(status, "query");

        if (match?.ValueData is null)
            throw Unavailable(new InvalidDataException("Keychain query returned no value data."));

        if (!upgradeAccessibility && match.ValueData.Length > 1024 * 1024)
            throw Unavailable(new InvalidDataException("Protected value exceeds the discovery bound."));

        var value = NSString.FromData(match.ValueData, NSStringEncoding.UTF8)?.ToString()
            ?? throw Unavailable(new InvalidDataException("Keychain value is not valid UTF-8."));

        if (upgradeAccessibility && match.Accessible != TargetAccessibility)
            UpdateAccessibility(query);

        return value;
    }

    public Task SetAsync(string key, string value)
    {
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(value);

        using var valueData = NSData.FromString(value, NSStringEncoding.UTF8)
            ?? throw new InvalidOperationException("Keychain value could not be encoded.");
        var query = CreateQuery(key);
        var update = new SecRecord
        {
            ValueData = valueData,
            Accessible = TargetAccessibility,
        };

        var status = SecKeyChain.Update(query, update);
        if (status == SecStatusCode.ItemNotFound)
        {
            var record = CreateQuery(key);
            record.ValueData = valueData;
            record.Accessible = TargetAccessibility;
            status = SecKeyChain.Add(record);
        }

        EnsureSuccess(status, "update");
        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key)
    {
        ValidateKey(key);
        var status = SecKeyChain.Remove(CreateQuery(key));
        if (status == SecStatusCode.ItemNotFound)
            return Task.FromResult(false);

        EnsureSuccess(status, "remove");
        return Task.FromResult(true);
    }

    private SecRecord CreateQuery(string key)
        => new(SecKind.GenericPassword)
        {
            Service = _serviceName,
            Account = key,
        };

    private static void UpdateAccessibility(SecRecord query)
    {
        var update = new SecRecord
        {
            Accessible = TargetAccessibility,
        };
        EnsureSuccess(SecKeyChain.Update(query, update), "accessibility migration");
    }

    private static void EnsureSuccess(SecStatusCode status, string operation)
    {
        if (status != SecStatusCode.Success)
            throw Unavailable(new InvalidOperationException($"Keychain {operation} failed with status {(long)status}."));
    }

    private static ProtectedStorageUnavailableException Unavailable(Exception cause)
        => new("Protected storage is unavailable. Restore access to protected storage and reopen the app.", cause);

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("A secure-storage key is required.", nameof(key));
    }
}
