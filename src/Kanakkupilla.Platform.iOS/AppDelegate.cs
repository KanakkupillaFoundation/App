using Avalonia;
using Innvt.Framework.Abstractions.Lifecycle;
using Avalonia.iOS;
using Foundation;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.iOS.Presentation;
using Innvt.Framework.Platform.iOS.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Platform.Apple;
using Kanakkupilla.Platform.iOS.Services;
using Kanakkupilla.UI;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using UIKit;

namespace Kanakkupilla.Platform.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<App>
{
    private readonly NSBundle _originalBundle;
    private readonly MobileStorageNames? _storageNames;
    private readonly string? _originalDocumentsDirectory;
    private readonly MobileProfileConfigurationException? _hostIdentityFailure;
    private readonly Exception? _hostPathFailure;
    private uint? _compiledProfileNativeAbiVersion;
    private int? _compiledProfileNativeExportCount;
    private int? _compiledProfileNativeWireResultBytes;
    private string? _compiledProfileNativeProbeError;

    public AppDelegate()
    {
        _originalBundle = NSBundle.MainBundle;
        var originalHostIdentifier = _originalBundle.BundleIdentifier;
        try { _storageNames = CompiledMobileStorageIdentity.Bind(originalHostIdentifier); }
        catch (MobileProfileConfigurationException failure)
        {
            // Retain the refusal for the UI composition boundary, without
            // constructing native observers or protected providers first.
            _hostIdentityFailure = failure;
            return;
        }

        try
        {
            // Preserve the original iOS LocalApplicationData (Documents) selector.
            // Its default lookup selects a name without creating that directory.
            var capturedParent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(capturedParent) || !Path.IsPathFullyQualified(capturedParent))
                throw new InvalidOperationException("The original mobile storage root is unavailable.");
            _originalDocumentsDirectory = capturedParent;
        }
        catch (Exception failure)
        {
            _hostPathFailure = failure;
            return;
        }
    }

    internal uint? CompiledProfileNativeAbiVersion => _compiledProfileNativeAbiVersion;

    internal int? CompiledProfileNativeExportCount => _compiledProfileNativeExportCount;

    internal int? CompiledProfileNativeWireResultBytes => _compiledProfileNativeWireResultBytes;

    internal string? CompiledProfileNativeProbeError => _compiledProfileNativeProbeError;

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        => CustomizeOriginalAppBuilder(builder, originalAdmission: null, useCompiledAdmission: true);

    private AppBuilder CustomizeOriginalAppBuilder(AppBuilder builder,
        IProtectedDatabaseProfileAdmission? originalAdmission)
        => CustomizeOriginalAppBuilder(builder, originalAdmission, useCompiledAdmission: false);

    // No names/context-derived binding. A real original native supplier is required.
    private AppBuilder CustomizeOriginalAppBuilder(AppBuilder builder,
        IProtectedDatabaseProfileAdmission? originalAdmission,
        bool useCompiledAdmission)
    {
        App.PlatformServiceRegistration = (services, retainOwnership, verifyContinuingStartup) =>
        {
            if (_hostIdentityFailure is { } failure)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            if (_hostPathFailure is { } pathFailure)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(pathFailure).Throw();
            var storageNames = _storageNames
                ?? throw new InvalidOperationException("The original mobile host was not captured.");
            var probeOk = IosCompiledProfileNativeSupplier.TryProbeCompiledContract(
                out var abiVersion,
                out var exportCount,
                out var wireResultBytes,
                out var probeError);
            _compiledProfileNativeAbiVersion = abiVersion;
            _compiledProfileNativeExportCount = exportCount;
            _compiledProfileNativeWireResultBytes = wireResultBytes;
            _compiledProfileNativeProbeError = probeOk
                ? null
                : probeError ?? "Compiled iOS profile native contract probe failed.";

            var documentsParent = ResolveCanonicalDocumentsParent(_originalDocumentsDirectory!);
            var databasePath = DatabasePathProvider.GetDatabasePathFromCapturedParent(documentsParent);
            var profileDirectory = Path.GetDirectoryName(databasePath)
                ?? throw new InvalidOperationException("The original mobile profile directory is unavailable.");

            IProtectedDatabaseProfileAdmission? admission = originalAdmission;
            ProtectedProfileAdmissionAdapter? ownedAdapter = null;
            if (admission is null && useCompiledAdmission)
            {
                if (!probeOk)
                    throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);

                verifyContinuingStartup();
                Directory.CreateDirectory(profileDirectory);
                var roleSupplier = new CanonicalLocalInstanceRoleSupplier();
                var roleBinding = roleSupplier.Bind(
                    expectedRole: storageNames.ExpectedRole,
                    hostKind: LocalInstanceHostKind.Mobile,
                    hostIdentifier: storageNames.HostIdentifier,
                    absoluteProfileDirectory: profileDirectory,
                    persistentLockLeaf: ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
                    installedHostIdentifier: MobileStorageNames.InstalledIdentifier);
                var backend = IosNativeProfileAdmissionBackend.CreateAndAcquire(
                    roleBinding,
                    ProtectedProfileAdmissionAdapter.DatabaseDataLeaves);
                try
                {
                    var coreAdmission = new ProtectedProfileAdmission<ISecureStorageService>(roleBinding, backend);
                    ownedAdapter = new ProtectedProfileAdmissionAdapter(coreAdmission);
                    admission = ownedAdapter;
                }
                catch
                {
                    backend.RetireOnce();
                    throw;
                }
            }

            // Missing native/cold/full-baseline authority refuses before protected effects.
            if (admission is null)
                throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
            var leaseRetained = false;
            try
            {
                var roleExpectation = new ProtectedLocalDatabaseRegistration.HostRoleExpectation(
                    storageNames.ExpectedRole, ProtectedLocalDatabaseRegistration.HostKind.Mobile);
                var originalInstance = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                    admission, roleExpectation, verifyContinuingStartup);
                verifyContinuingStartup();
                SqlCipherRuntime.Configure(SqlCipherProviderMode.StaticIos);
                // Platform-specific services (registered before Infrastructure so they're available)
                services.AddSingleton<IAccessibilityService, IosAccessibilityService>();
                services.AddSingleton<PresentationPreferencesPresenter>(_ => new(
                    new IosSystemPresentationPreferencesSource()));
                services.AddSingleton<IBiometricUnlockService, IosBiometricUnlockService>();
                services.AddSingleton<ILocalNotificationService, AppleLocalNotificationService>();
                services.AddSingleton<IosAdaptiveViewportObserver>();
                services.AddSingleton<IPlatformCallbackLifetime>(provider =>
                    provider.GetRequiredService<IosAdaptiveViewportObserver>());
                services.AddSingleton<IPlatformCallbackLifetime>(provider => new IosLifecycleObservers(
                    provider.GetRequiredService<IAppWorkLifetime>(),
                    provider.GetRequiredService<IAppLifecycleCoordinator>(),
                    App.CaptureOriginalPresentationActivity()));

                // Acquire profile ownership before native key access or database initialization.
                return services.AddProtectedLocalDatabaseAsync(
                    databasePath,
                    () => new IosSecureStorageService(storageNames), static _ => { },
                    lease =>
                    {
                        leaseRetained = true;
                        retainOwnership(lease);
                    },
                    admission, verifyContinuingStartup, originalInstance, roleExpectation);
            }
            catch
            {
                if (!leaseRetained)
                    ownedAdapter?.Dispose();
                throw;
            }
        };

        return base.CustomizeAppBuilder(builder)
            .WithInterFont();
    }

    private static string ResolveCanonicalDocumentsParent(string originalDocumentsDirectory)
    {
        if (originalDocumentsDirectory.StartsWith("/var/", StringComparison.Ordinal))
        {
            var varDir = new DirectoryInfo("/var");
            if (string.Equals(varDir.LinkTarget, "private/var", StringComparison.Ordinal))
                return "/private" + originalDocumentsDirectory;
        }

        return originalDocumentsDirectory;
    }
}
