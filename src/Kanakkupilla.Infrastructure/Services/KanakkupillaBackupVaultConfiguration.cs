using System.Security.Cryptography;
using System.Text;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Holds the active workspace SQLCipher database location and non-exportable SHA-256 key fingerprint
/// needed for backup snapshot export, read-only integrity verification, and key-continuity checks.
/// </summary>
internal sealed class KanakkupillaBackupVaultConfiguration
{
    public const string SnapshotFileName = "kanakkupilla-backup.enc";

    public KanakkupillaBackupVaultConfiguration(string databasePath, string? encryptionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (databasePath.Trim().Equals(":memory:", StringComparison.OrdinalIgnoreCase)
            || databasePath.Contains("mode=memory", StringComparison.OrdinalIgnoreCase)
            || databasePath.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            DatabasePath = databasePath;
            LiveVaultDirectory = OnboardingExperienceService.ResolveStateDirectoryFromDatabasePath(databasePath);
        }
        else
        {
            DatabasePath = Path.GetFullPath(databasePath);
            LiveVaultDirectory = Path.GetDirectoryName(DatabasePath) ?? Path.GetTempPath();
        }
        HasEncryptionKey = !string.IsNullOrEmpty(encryptionKey);
        EncryptionKey = HasEncryptionKey ? encryptionKey : null;
        KeyFingerprintSha256 = HasEncryptionKey
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(encryptionKey!))).ToLowerInvariant()
            : string.Empty;
    }

    public string DatabasePath { get; }
    public string LiveVaultDirectory { get; }
    public bool HasEncryptionKey { get; }
    internal string? EncryptionKey { get; }
    public string KeyFingerprintSha256 { get; }
}
