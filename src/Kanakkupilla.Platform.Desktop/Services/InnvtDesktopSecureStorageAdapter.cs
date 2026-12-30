using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Core.Protection;
using Innvt.Framework.Profile.Desktop.Security;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Desktop.Services.Startup;
using ISecureStorageService = Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService;
#if MACOS
using Kanakkupilla.Platform.Desktop.Services.MacOS;
#elif WINDOWS
using Kanakkupilla.Platform.Desktop.Services.Windows;
#else
using Kanakkupilla.Platform.Desktop.Services.MacOS;
using Kanakkupilla.Platform.Desktop.Services.Windows;
#endif

namespace Kanakkupilla.Platform.Desktop.Services;

/// <summary>
/// Cross-platform desktop secure-storage adapter backed by Framework
/// <see cref="InnvtSecureStorage"/> (<c>secrets.v1.enc</c> AES-256-GCM vault with Master KEK custody
/// via Apple Data Protection Keychain when entitled, Windows DPAPI, Linux Secret Service, or <c>0600</c> local custody),
/// preserving read-only discovery compatibility with prior Wave 41 desktop vaults.
/// </summary>
internal sealed class InnvtDesktopSecureStorageAdapter
    : ISecureStorageService,
      IExistingSecureStorageDiscovery,
      IOriginalDarwinProviderGateSource,
      IInnvtSecureStorageController
{
    public const string DefaultVaultFileName = "secrets.v1.enc";
    public const string DefaultMasterKeyAccount = "innvt-master-kek-v1";

    private static readonly string[] UpgradeCandidateKeys =
    [
        "db_encryption_key",
        "exchange_rate_api_configuration_v1",
        "optional_gateway_configuration_v1",
    ];

    private readonly DesktopStorageNames _names;
    private readonly IInnvtSecureStorageController _controller;
    private readonly string _vaultFilePath;
    private readonly OriginalMacKeychainProviderGate _gate;
    private readonly Func<ISecureStorageService?> _priorVaultFactory;

    public InnvtDesktopSecureStorageAdapter(DesktopStorageNames names)
        : this(names, controllerOverride: null, priorVaultFactory: null)
    {
    }

    internal InnvtDesktopSecureStorageAdapter(
        DesktopStorageNames names,
        IInnvtSecureStorageController? controllerOverride,
        Func<ISecureStorageService?>? priorVaultFactory = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        _names = names;
        _gate = new OriginalMacKeychainProviderGate(this);
        _vaultFilePath = Path.Combine(names.DataDirectory, DefaultVaultFileName);

        var options = new InnvtSecureStorageOptions(
            AppIdentity: CreateDesktopIdentity(names),
            VaultDirectory: names.DataDirectory,
            VaultFileName: DefaultVaultFileName,
            MasterKeyAccount: DefaultMasterKeyAccount,
            AllowPosixFallbackWhenDesktopKeyringUnavailable: true,
            ClearCachedKeyOnShutdown: true);

        _controller = controllerOverride ?? InnvtSecureStorage.Create(options);
        _priorVaultFactory = priorVaultFactory ?? (() => CreatePriorVaultForDiscovery(names));
    }

    public string VaultFilePath => _vaultFilePath;
    public InnvtSecureStorageCustodyMode CustodyMode => _controller.CustodyMode;
    public MasterKeyCustodyStatus LastCustodyStatus => _controller.LastCustodyStatus;
    public bool HasUserDeniedKeychain => _controller.HasUserDeniedKeychain;
    public bool IsShuttingDown => _controller.IsShuttingDown;

    public void NotifyShuttingDown() => _controller.NotifyShuttingDown();

    public void ResetDenyLatchForExplicitRetry() => _controller.ResetDenyLatchForExplicitRetry();

    OriginalMacKeychainProviderGate.Borrow IOriginalDarwinProviderGateSource.CaptureOriginalProviderGateOnce()
        => _gate.CaptureOriginalBorrowOnce(this);

    public async Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = SecureStorageRequestText.GetUtf8ByteCount(key);

        if (_controller.IsShuttingDown)
        {
            throw new ProtectedStorageUnavailableException(
                "Protected storage discovery aborted because application shutdown is in progress.",
                new OperationCanceledException("Application shutdown is in progress."));
        }

        var currentValue = await _controller.GetAsync(key).ConfigureAwait(false);
        if (currentValue is not null)
            return SecureStorageDiscoveryResult.Existing(currentValue);

        if (_controller.HasUserDeniedKeychain
            || (File.Exists(_vaultFilePath) && _controller.LastCustodyStatus != MasterKeyCustodyStatus.Success))
        {
            throw new ProtectedStorageUnavailableException(
                "Protected local vault access was refused or unavailable. Existing files were retained.",
                new UnauthorizedAccessException($"Master key custody status: {_controller.LastCustodyStatus}."));
        }

        if (_priorVaultFactory() is { } priorStorage)
        {
            if (priorStorage is IExistingSecureStorageDiscovery priorDiscovery)
            {
                var priorResult = await priorDiscovery.DiscoverExistingAsync(key).ConfigureAwait(false);
                if (priorResult.State == SecureStorageDiscoveryResult.DiscoveryState.Existing)
                    return priorResult;
            }
            else
            {
                var priorValue = await priorStorage.GetAsync(key).ConfigureAwait(false);
                if (priorValue is not null)
                    return SecureStorageDiscoveryResult.Existing(priorValue);
            }
        }

        return LegacySecureStorageMigration.HasExistingValues(_names.LegacyStoragePath)
            ? SecureStorageDiscoveryResult.LegacyUpgradeRequired()
            : SecureStorageDiscoveryResult.Absent();
    }

    public async Task<string?> GetAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = SecureStorageRequestText.GetUtf8ByteCount(key);

        if (_controller.IsShuttingDown || _controller.HasUserDeniedKeychain)
            return null;

        var currentValue = await _controller.GetAsync(key).ConfigureAwait(false);
        if (currentValue is not null || _controller.IsShuttingDown || _controller.HasUserDeniedKeychain)
            return currentValue;

        if (_priorVaultFactory() is { } priorStorage)
            return await priorStorage.GetAsync(key).ConfigureAwait(false);

        return null;
    }

    public Task SetAsync(string key, string value) => _controller.SetAsync(key, value);

    public Task<bool> RemoveAsync(string key) => _controller.RemoveAsync(key);

    public Task<IReadOnlyList<string>> ListKeysAsync() => _controller.ListKeysAsync();

    public void Dispose() => _controller.Dispose();

    internal static InnvtAppIdentity CreateDesktopIdentity(DesktopStorageNames? storageNames = null) =>
        new(
            brandId: "kanakkupilla",
            displayName: "Kanakkupilla",
            applicationId: "com.kanakkupilla.kanakkupilla",
            keychainService: storageNames?.MacKeychainService ?? "com.kanakkupilla.desktop");

    /// <summary>
    /// Seamlessly upgrades any keys from prior Wave 41/41.1 desktop vaults (<c>secure-storage.mac.v1.vault</c>
    /// or <c>secure-storage.v1.json</c>) into <c>secrets.v1.enc</c> after cold admission completes.
    /// Original prior-version files are left untouched as non-destructive fallback evidence.
    /// </summary>
    internal void UpgradePriorVaultEntries()
    {
        if (_controller.IsShuttingDown || _controller.HasUserDeniedKeychain)
            return;

        var priorStorage = _priorVaultFactory();
        if (priorStorage is null)
            return;

        UpgradePriorVaultEntriesAsync(priorStorage).GetAwaiter().GetResult();
    }

    private async Task UpgradePriorVaultEntriesAsync(ISecureStorageService priorStorage)
    {
        foreach (var candidateKey in UpgradeCandidateKeys)
        {
            var existing = await _controller.GetAsync(candidateKey).ConfigureAwait(false);
            if (existing is not null)
                continue;

            string? priorValue = null;
            if (priorStorage is IExistingSecureStorageDiscovery priorDiscovery)
            {
                var found = await priorDiscovery.DiscoverExistingAsync(candidateKey).ConfigureAwait(false);
                if (found.State == SecureStorageDiscoveryResult.DiscoveryState.Existing)
                    priorValue = found.GetExistingValue();
            }
            else
            {
                priorValue = await priorStorage.GetAsync(candidateKey).ConfigureAwait(false);
            }

            if (string.IsNullOrEmpty(priorValue))
                continue;

            await _controller.SetAsync(candidateKey, priorValue).ConfigureAwait(false);
            var readBack = await _controller.GetAsync(candidateKey).ConfigureAwait(false);
            if (!string.Equals(readBack, priorValue, StringComparison.Ordinal))
            {
                throw new ProtectedStorageUnavailableException(
                    "Desktop vault upgrade could not verify migrated entry in secrets.v1.enc.",
                    new InvalidOperationException("Migrated entry read-back mismatch."));
            }
        }
    }

    private static ISecureStorageService? CreatePriorVaultForDiscovery(DesktopStorageNames names)
    {
#if MACOS
        return CreateMacPriorIfPresent(names);
#elif WINDOWS
        return CreateWindowsPriorIfPresent(names);
#else
        if (OperatingSystem.IsMacOS())
            return CreateMacPriorIfPresent(names);
        if (OperatingSystem.IsWindows())
            return CreateWindowsPriorIfPresent(names);
        return null;
#endif
    }

#if !WINDOWS
    private static ISecureStorageService? CreateMacPriorIfPresent(DesktopStorageNames names)
    {
        var priorVaultPath = Path.Combine(names.DataDirectory, "secure-storage.mac.v1.vault");
        return File.Exists(priorVaultPath) ? new MacOsKeychainSecureStorageService(names) : null;
    }
#endif

#if !MACOS
    private static ISecureStorageService? CreateWindowsPriorIfPresent(DesktopStorageNames names)
    {
        return File.Exists(names.WindowsProtectedStoragePath) ? new WindowsDpapiSecureStorageService(names) : null;
    }
#endif
}
