using Android.Runtime;
using Avalonia;
using Innvt.Framework.Abstractions.Lifecycle;
using Avalonia.Android;
using Innvt.Framework.Platform.Android.Presentation;
using Innvt.Framework.Platform.Android.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Platform.Android.Services;
using Kanakkupilla.UI;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Platform.Android;

[global::Android.App.Application]
public sealed class KanakkupillaApplication : AvaloniaAndroidApplication<App>
{
    private string? _compiledNativeLibraryPath;
    private string? _compiledNativeResolutionError;

    public KanakkupillaApplication(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    internal string? CompiledNativeLibraryPath => _compiledNativeLibraryPath;

    internal string? CompiledNativeResolutionError => _compiledNativeResolutionError;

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
        // Retain the original application context and identifier, rather than
        // selecting a profile from a later Activity, intent or global reread.
        var originalContext = this;
        var originalHostIdentifier = originalContext.PackageName;
        App.PlatformServiceRegistration = (services, retainOwnership, verifyContinuingStartup) =>
        {
            var storageNames = CompiledMobileStorageIdentity.Bind(originalHostIdentifier);
            // DataDir is the original context's non-creating selector. FilesDir
            // would create its files child before cold/root admission.
            string? capturedDataParent;
            string? declaredDataParent;
            string? canonicalDataParent;
            var originalDeviceProtectedStorage = originalContext.IsDeviceProtectedStorage;
            using (var originalDataDirectory = originalContext.DataDir)
            using (var originalApplicationInfo = originalContext.ApplicationInfo)
            {
                capturedDataParent = originalDataDirectory?.AbsolutePath;
                declaredDataParent = originalApplicationInfo?.DataDir;
                canonicalDataParent = originalDataDirectory?.CanonicalPath;
            }
            if (originalDeviceProtectedStorage
                || string.IsNullOrWhiteSpace(capturedDataParent)
                || !Path.IsPathFullyQualified(capturedDataParent)
                || !string.Equals(capturedDataParent, declaredDataParent, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(canonicalDataParent)
                || !Path.IsPathFullyQualified(canonicalDataParent))
                throw new InvalidOperationException("The original mobile storage root is unavailable.");
            var capturedFilesParent = Path.Combine(canonicalDataParent, "files");
            var databasePath = DatabasePathProvider.GetDatabasePathFromCapturedParent(capturedFilesParent);
            var profileDirectory = Path.GetDirectoryName(databasePath)
                ?? throw new InvalidOperationException("The original mobile profile directory is unavailable.");
            if (AndroidCompiledProfileNativeSupplier.TryResolvePackagedImage(
                    originalContext,
                    out var compiledNativePath,
                    out var compiledNativeError))
            {
                _compiledNativeLibraryPath = compiledNativePath;
                _compiledNativeResolutionError = null;
            }
            else
            {
                _compiledNativeLibraryPath = null;
                _compiledNativeResolutionError = compiledNativeError;
            }

            IProtectedDatabaseProfileAdmission? admission = originalAdmission;
            ProtectedProfileAdmissionAdapter? ownedAdapter = null;
            if (admission is null && useCompiledAdmission)
            {
                if (_compiledNativeLibraryPath is null)
                    throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);

                verifyContinuingStartup();
                Directory.CreateDirectory(profileDirectory);
                var coreAdmission = AndroidProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>(
                    applicationContext: originalContext,
                    expectedRole: storageNames.ExpectedRole,
                    hostIdentifier: storageNames.HostIdentifier,
                    absoluteProfileDirectory: profileDirectory,
                    persistentLockLeaf: ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
                    dataLeaves: ProtectedProfileAdmissionAdapter.DatabaseDataLeaves,
                    installedHostIdentifier: MobileStorageNames.InstalledIdentifier);
                ownedAdapter = new ProtectedProfileAdmissionAdapter(coreAdmission);
                admission = ownedAdapter;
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
                SqlCipherRuntime.Configure(SqlCipherProviderMode.Dynamic);
                var activityProvider = new AndroidActivityProvider();

                services.AddSingleton(activityProvider);
                services.AddSingleton<IAccessibilityService, AndroidAccessibilityService>();
                services.AddSingleton<PresentationPreferencesPresenter>(_ => new(
                    new AndroidSystemPresentationPreferencesSource(originalContext)));
                services.AddSingleton<IBiometricUnlockService>(
                    new AndroidBiometricUnlockService(activityProvider));
                var notificationRoleBinding = new CanonicalLocalInstanceRoleBinding(
                    storageNames.ExpectedRole,
                    LocalInstanceHostKind.Mobile,
                    storageNames.HostIdentifier,
                    profileDirectory,
                    ProtectedProfileAdmissionAdapter.DatabaseLockLeaf);
                services.AddSingleton<ILocalNotificationService>(sp =>
                    new AndroidLocalNotificationService(
                        activityProvider,
                        originalContext,
                        sp.GetRequiredService<IAppWorkLifetime>(),
                        roleBinding: notificationRoleBinding));
                services.AddSingleton<IAppReadinessReporter>(
                    new AndroidAppReadinessReporter(activityProvider));

                return services.AddProtectedLocalDatabaseAsync(
                    databasePath,
                    () => new AndroidSecureStorageService(originalContext, canonicalDataParent),
                    static storage =>
                    {
                        if (storage is AndroidSecureStorageService androidStorage)
                            _ = androidStorage.CompleteLegacyUpgrade();
                    },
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
}
