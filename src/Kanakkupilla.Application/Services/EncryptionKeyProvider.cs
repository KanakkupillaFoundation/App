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

    /// <summary>Discovers the existing key without migration, replacement, RNG or writes.</summary>
    /// <remarks>Startup must retain its original instance ownership and admit a full baseline separately.</remarks>
    public static SecureStorageDiscoveryResult DiscoverExisting(ISecureStorageService secureStorage)
    {
        ArgumentNullException.ThrowIfNull(secureStorage);
        if (secureStorage is not IExistingSecureStorageDiscovery discovery)
            throw new ProtectedStorageUnavailableException(
                "Protected storage does not support safe startup discovery.",
                new NotSupportedException("Nonmutating protected-storage discovery is required."));

        var result = discovery.DiscoverExistingAsync(DbEncryptionKeyName).GetAwaiter().GetResult()
            ?? throw new ProtectedStorageUnavailableException(
                "Protected storage discovery is unavailable.",
                new InvalidDataException("Protected storage returned no discovery result."));
        if (result.State == SecureStorageDiscoveryResult.DiscoveryState.Existing
            && result.GetExistingValue().Length == 0)
            throw new DatabaseKeyRecoveryRequiredException(
                "The existing protected database key is empty. A replacement key was not created.");
        return result;
    }

    /// <summary>
    /// Returns the existing key, or persists a new 256-bit key only for an empty profile
    /// without protected recovery data. The caller must hold the profile's process ownership.
    /// </summary>
    /// <remarks>
    /// Called synchronously during app startup (before the async pipeline is available).
    /// The <see cref="ISecureStorageService"/> implementations are lightweight wrappers
    /// around platform keystores, so blocking here is acceptable.
    /// </remarks>
    public static string GetOrCreate(
        ISecureStorageService secureStorage,
        string databasePath,
        IDatabaseKeyCreationGuard keyCreationGuard)
    {
        ArgumentNullException.ThrowIfNull(secureStorage);
        ArgumentNullException.ThrowIfNull(keyCreationGuard);
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (!Path.IsPathFullyQualified(databasePath))
            throw new ArgumentException("Supply the profile's absolute database path.", nameof(databasePath));

        databasePath = Path.GetFullPath(databasePath);
        var existing = secureStorage.GetAsync(DbEncryptionKeyName).GetAwaiter().GetResult();
        if (existing is not null)
        {
            if (existing.Length == 0)
                throw new DatabaseKeyRecoveryRequiredException(
                    "The protected database key is empty. Recover protected storage or restore "
                    + "an authenticated backup; a replacement key was not created.");

            return existing;
        }

        RequireNoActiveDatabase(databasePath);
        keyCreationGuard.RequireNoProtectedRecoveryData(databasePath);

        // Do not generate or persist a replacement until both local-data checks succeed.
        var keyBytes = RandomNumberGenerator.GetBytes(32);
        try
        {
            var newKey = Convert.ToBase64String(keyBytes);
            secureStorage.SetAsync(DbEncryptionKeyName, newKey).GetAwaiter().GetResult();
            var saved = secureStorage.GetAsync(DbEncryptionKeyName).GetAwaiter().GetResult();
            if (!string.Equals(saved, newKey, StringComparison.Ordinal))
                throw new InvalidOperationException("The new database key could not be verified in protected storage.");

            return newKey;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    private static void RequireNoActiveDatabase(string databasePath)
    {
        foreach (var path in new[] { databasePath, databasePath + "-wal", databasePath + "-shm" })
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (FileNotFoundException)
            {
                continue;
            }

            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0
                || new FileInfo(path).Length > 0)
            {
                throw new DatabaseKeyRecoveryRequiredException(
                    "Protected local database data exists, but its encryption key is unavailable. "
                    + "Keep the local files and recover protected storage or restore an authenticated backup.");
            }
        }
    }
}

