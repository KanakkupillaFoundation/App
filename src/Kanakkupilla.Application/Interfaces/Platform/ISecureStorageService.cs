namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>
/// Platform abstraction for secure key-value storage.
/// Android: EncryptedSharedPreferences backed by Android Keystore.
/// iOS: Keychain Services (kSecClassGenericPassword).
/// 
/// Used primarily to store the SQLCipher database encryption key.
/// DPDPA 2023 compliance: encryption key never leaves the hardware-backed keystore.
/// </summary>
public interface ISecureStorageService
{
    /// <summary>
    /// Retrieves a value by key, or null if not found.
    /// </summary>
    Task<string?> GetAsync(string key);

    /// <summary>
    /// Stores a value under the given key. Overwrites if already exists.
    /// </summary>
    Task SetAsync(string key, string value);

    /// <summary>
    /// Removes the value associated with the given key.
    /// Returns true if the key existed and was removed.
    /// </summary>
    Task<bool> RemoveAsync(string key);
}

