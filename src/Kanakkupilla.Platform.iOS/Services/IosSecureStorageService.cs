using Foundation;
using Kanakkupilla.Application.Interfaces.Platform;
using Security;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Secure key-value storage backed by iOS Keychain Services (kSecClassGenericPassword).
/// Data is protected by the Secure Enclave and encrypted at rest.
/// Accessible only when the device is unlocked (kSecAttrAccessibleAfterFirstUnlock).
/// </summary>
public sealed class IosSecureStorageService : ISecureStorageService
{
    private const string ServiceName = "com.kanakkupilla.kanakkupilla";

    public Task<string?> GetAsync(string key)
    {
        var record = new SecRecord(SecKind.GenericPassword)
        {
            Service = ServiceName,
            Account = key,
        };

        var match = SecKeyChain.QueryAsRecord(record, out var status);

        if (status == SecStatusCode.Success && match?.ValueData != null)
        {
            var value = NSString.FromData(match.ValueData, NSStringEncoding.UTF8)?.ToString();
            return Task.FromResult(value);
        }

        return Task.FromResult<string?>(null);
    }

    public Task SetAsync(string key, string value)
    {
        // Remove existing entry first (Keychain requires remove-then-add for updates)
        var existing = new SecRecord(SecKind.GenericPassword)
        {
            Service = ServiceName,
            Account = key,
        };
        SecKeyChain.Remove(existing);

        var newRecord = new SecRecord(SecKind.GenericPassword)
        {
            Service = ServiceName,
            Account = key,
            ValueData = NSData.FromString(value, NSStringEncoding.UTF8),
            Accessible = SecAccessible.AfterFirstUnlock,
        };

        var status = SecKeyChain.Add(newRecord);
        if (status != SecStatusCode.Success)
        {
            throw new InvalidOperationException($"Keychain Add failed: {status}");
        }

        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key)
    {
        var record = new SecRecord(SecKind.GenericPassword)
        {
            Service = ServiceName,
            Account = key,
        };

        var status = SecKeyChain.Remove(record);
        return Task.FromResult(status == SecStatusCode.Success);
    }
}
