using System.Runtime.InteropServices;
using System.Text;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Platform.Desktop.Services.MacOS;

internal sealed record DesktopRecoveryResult(bool Succeeded, string Message);

/// <summary>Read-only abstraction for one-time user-initiated legacy macOS login Keychain recovery.</summary>
internal interface ILegacyMacKeychainReader
{
    bool TryReadGenericPassword(string service, string account, out string? secret, out int osStatus);
}

/// <summary>
/// Explicitly user-initiated one-time migrator from legacy macOS "login" Keychain items
/// (`SecKeychainFindGenericPassword`) into local encrypted vault custody via Framework
/// <see cref="LegacyKeychainMigrationCoordinator"/>. Cold launch never invokes this class automatically.
/// </summary>
internal static class MacOsLegacyLoginKeychainMigrator
{
    internal const string DbEncryptionKeyName = "db_encryption_key";
    internal const string LiveExchangeRateKeyName = "exchange_rate_api_configuration_v1";
    internal const string OptionalGatewayKeyName = "optional_gateway_configuration_v1";

    private const int ErrSecSuccess = 0;
    private const int ErrSecUserCanceled = -128;
    private const int ErrSecAuthFailed = -25293;
    private const int ErrSecItemNotFound = -25300;
    private const int ErrSecInteractionNotAllowed = -25308;

    private const string SecurityFramework =
        "/System/Library/Frameworks/Security.framework/Versions/Current/Security";
    private const string CoreFoundationFramework =
        "/System/Library/Frameworks/CoreFoundation.framework/Versions/Current/CoreFoundation";

    public static async Task<DesktopRecoveryResult> MigrateOnceAsync(
        DesktopStorageNames storageNames,
        Func<string, bool> verifyKeyOpensDatabase,
        ILegacyMacKeychainReader? legacyReader = null,
        Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService? destinationStorage = null)
    {
        ArgumentNullException.ThrowIfNull(storageNames);
        ArgumentNullException.ThrowIfNull(verifyKeyOpensDatabase);

        var reader = legacyReader ?? NativeLegacyMacKeychainReader.Instance;
        DesktopRecoveryResult? earlyFailure = null;
        string? ReadAndVerifyLegacyKeyOnce()
        {
            if (!reader.TryReadGenericPassword(storageNames.MacKeychainService, DbEncryptionKeyName, out var candidate, out var status))
            {
                earlyFailure = status switch
                {
                    ErrSecUserCanceled or ErrSecAuthFailed or ErrSecInteractionNotAllowed => new DesktopRecoveryResult(
                        false,
                        "Keychain access was declined. No changes were made to your existing data."),
                    ErrSecItemNotFound => new DesktopRecoveryResult(
                        false,
                        $"No legacy Keychain key was found for \"{storageNames.MacKeychainService}\". You can archive the unreadable data and start fresh instead."),
                    _ => new DesktopRecoveryResult(
                        false,
                        $"macOS Keychain could not read the legacy key (status {status}). Your existing files remain untouched."),
                };
                return null;
            }

            if (string.IsNullOrEmpty(candidate))
            {
                earlyFailure = new DesktopRecoveryResult(
                    false,
                    "The legacy Keychain entry is empty. No changes were made to your existing data.");
                return null;
            }

            bool verified;
            try
            {
                verified = verifyKeyOpensDatabase(candidate);
            }
            catch (Exception ex)
            {
                earlyFailure = new DesktopRecoveryResult(
                    false,
                    $"The legacy Keychain key could not unlock your existing database ({ex.Message}). No changes were made.");
                return null;
            }

            if (!verified)
            {
                earlyFailure = new DesktopRecoveryResult(
                    false,
                    "The legacy Keychain key did not match the existing database on disk. Your local files were left unchanged.");
                return null;
            }

            return candidate;
        }

        var destination = destinationStorage ?? new InnvtDesktopSecureStorageAdapter(storageNames);
        if (destination is IInnvtSecureStorageController controller)
        {
            Directory.CreateDirectory(storageNames.DataDirectory);
            var coordinator = new LegacyKeychainMigrationCoordinator();
            var coordinatorResult = await coordinator.MigrateOnceAsync(
                storageNames.DataDirectory,
                controller,
                DbEncryptionKeyName,
                _ => Task.FromResult(ReadAndVerifyLegacyKeyOnce()),
                writeMarkerWhenAbsent: false).ConfigureAwait(false);

            if (earlyFailure is not null)
                return earlyFailure;

            if (coordinatorResult.Status is not (LegacyKeychainMigrationStatus.Migrated or LegacyKeychainMigrationStatus.SkippedAlreadyMigrated))
            {
                return new DesktopRecoveryResult(
                    false,
                    coordinatorResult.DiagnosticMessage ?? "The migrated key could not be verified in the local protected vault.");
            }
        }
        else
        {
            var dbKey = ReadAndVerifyLegacyKeyOnce();
            if (earlyFailure is not null)
                return earlyFailure;

            await destination.SetAsync(DbEncryptionKeyName, dbKey!).ConfigureAwait(false);
            if (destination is IExistingSecureStorageDiscovery discoverySource)
            {
                var discovery = await discoverySource.DiscoverExistingAsync(DbEncryptionKeyName).ConfigureAwait(false);
                if (discovery.State != SecureStorageDiscoveryResult.DiscoveryState.Existing
                    || !string.Equals(discovery.GetExistingValue(), dbKey, StringComparison.Ordinal))
                {
                    return new DesktopRecoveryResult(
                        false,
                        "The migrated key could not be verified in the local protected vault.");
                }
            }
            else
            {
                var readBack = await destination.GetAsync(DbEncryptionKeyName).ConfigureAwait(false);
                if (!string.Equals(readBack, dbKey, StringComparison.Ordinal))
                {
                    return new DesktopRecoveryResult(
                        false,
                        "The migrated key could not be verified in the local protected vault.");
                }
            }
        }

        // Best-effort copy of optional configuration keys if already present in legacy login Keychain.
        foreach (var optionalKey in new[] { LiveExchangeRateKeyName, OptionalGatewayKeyName })
        {
            try
            {
                if (reader.TryReadGenericPassword(storageNames.MacKeychainService, optionalKey, out var optionalValue, out var optStatus)
                    && optStatus == ErrSecSuccess
                    && !string.IsNullOrEmpty(optionalValue))
                {
                    await destination.SetAsync(optionalKey, optionalValue).ConfigureAwait(false);
                }
            }
            catch
            {
                // Optional FX/Gateway migration failures never block database recovery.
            }
        }

        return new DesktopRecoveryResult(
            true,
            "Legacy encryption key verified and moved into Kanakkupilla's local vault. Reopening now...");
    }

    private sealed class NativeLegacyMacKeychainReader : ILegacyMacKeychainReader
    {
        public static readonly NativeLegacyMacKeychainReader Instance = new();

        public bool TryReadGenericPassword(string service, string account, out string? secret, out int osStatus)
        {
            secret = null;
            if (!OperatingSystem.IsMacOS())
            {
                osStatus = ErrSecItemNotFound;
                return false;
            }

            var serviceBytes = Encoding.UTF8.GetBytes(service);
            var accountBytes = Encoding.UTF8.GetBytes(account);
            var passwordData = IntPtr.Zero;
            var itemRef = IntPtr.Zero;
            osStatus = SecKeychainFindGenericPassword(
                IntPtr.Zero,
                checked((uint)serviceBytes.Length),
                serviceBytes,
                checked((uint)accountBytes.Length),
                accountBytes,
                out var passwordLength,
                out passwordData,
                out itemRef);

            try
            {
                if (osStatus != ErrSecSuccess || passwordData == IntPtr.Zero || passwordLength == 0 || passwordLength > 1024 * 1024)
                    return false;

                var buffer = new byte[checked((int)passwordLength)];
                Marshal.Copy(passwordData, buffer, 0, buffer.Length);
                secret = Encoding.UTF8.GetString(buffer);
                Array.Clear(buffer, 0, buffer.Length);
                return true;
            }
            finally
            {
                if (passwordData != IntPtr.Zero)
                    SecKeychainItemFreeContent(IntPtr.Zero, passwordData);
                if (itemRef != IntPtr.Zero)
                    CFRelease(itemRef);
            }
        }
    }

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainFindGenericPassword(
        IntPtr keychainOrArray,
        uint serviceNameLength,
        byte[] serviceName,
        uint accountNameLength,
        byte[] accountName,
        out uint passwordLength,
        out IntPtr passwordData,
        out IntPtr itemRef);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [DllImport(CoreFoundationFramework)]
    private static extern void CFRelease(IntPtr value);
}
