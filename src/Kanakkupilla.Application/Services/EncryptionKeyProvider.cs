using System.Security.Cryptography;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Retrieves or creates the SQLCipher database encryption key via platform secure storage.
/// Shared by Android (MainActivity) and iOS (AppDelegate) composition roots.
/// </summary>
public static class EncryptionKeyProvider
{
    private const string DbEncryptionKeyName = "db_encryption_key";

    /// <summary>
    /// Returns the existing encryption key from secure storage, or generates a new
    /// cryptographically random 256-bit key on first launch and persists it.
    /// </summary>
    /// <remarks>
    /// Called synchronously during app startup (before the async pipeline is available).
    /// The <see cref="ISecureStorageService"/> implementations are lightweight wrappers
    /// around platform keystores, so blocking here is acceptable.
    /// </remarks>
    public static string GetOrCreate(ISecureStorageService secureStorage)
    {
        var existing = secureStorage.GetAsync(DbEncryptionKeyName).GetAwaiter().GetResult();
        if (!string.IsNullOrEmpty(existing))
            return existing;

        // Generate 256-bit key, encode as base64 (44 chars, safe for connection strings)
        var keyBytes = RandomNumberGenerator.GetBytes(32);
        var newKey = Convert.ToBase64String(keyBytes);
        secureStorage.SetAsync(DbEncryptionKeyName, newKey).GetAwaiter().GetResult();
        return newKey;
    }
}

