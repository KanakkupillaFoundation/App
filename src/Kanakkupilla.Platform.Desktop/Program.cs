using Avalonia;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Avalonia.Desktop;
using Innvt.Framework.Core.Lifetime;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Avalonia.Logging;
using Innvt.Framework.Platform.Desktop.Presentation;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Platform.Desktop.Services;
using Kanakkupilla.Platform.Desktop.Services.Startup;
using Kanakkupilla.UI;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using ISecureStorageService = Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService;

namespace Kanakkupilla.Platform.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var original = new OriginalDesktopLoop(args, actualNativeSource: null);
        original.RunOnce();
    }

    public static AppBuilder BuildAvaloniaApp() => BuildOriginalAvaloniaApp(originalAdmission: null);

    internal static InnvtAppIdentity CreateDesktopIdentity(DesktopStorageNames? storageNames = null) =>
        InnvtDesktopSecureStorageAdapter.CreateDesktopIdentity(storageNames);

    // The original native root may supply its SAME already-admitted receiver here.
    // The ordinary entry remains unbound until that real supplier is installed.
    private static AppBuilder BuildOriginalAvaloniaApp(IProtectedDatabaseProfileAdmission? originalAdmission,
        OriginalDarwinExistingStartup? originalNativeStartup = null,
        Func<bool>? probeCompiledDarwinProfile = null,
        OriginalDarwinNewProfileStartup? originalNewProfileStartup = null,
        Func<DesktopStorageNames, IProtectedDatabaseProfileAdmission>? createCompiledAdmission = null,
        Action<IProcessProfileLease>? captureCompiledLease = null,
        Action<IProtectedDatabaseProfileAdmission>? onCompiledAdmissionFailure = null,
        Action? releaseAndRelaunchForRecovery = null)
    {
        if (originalNativeStartup is not null && originalNewProfileStartup is not null)
            throw new ArgumentException("Select either existing-profile or verified-new-profile startup, not both.");
        var localApplicationData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
#if DEBUG
        // Capture the explicit host input once; Debug has no installed-profile fallback.
        var developmentHome = Environment.GetEnvironmentVariable(
            DesktopStorageNames.DevelopmentHomeEnvironmentVariable);
#endif
        App.PlatformServiceRegistration = (services, retainOwnership, verifyContinuingStartup) =>
        {
            App.DatabaseRecoveryHandlers = null;
#if DEBUG
            var storageNames = DesktopStorageNames.DeclaredDevelopment(developmentHome, localApplicationData);
#else
            var storageNames = DesktopStorageNames.Installed(localApplicationData);
#endif
            App.DatabaseRecoveryHandlers = DesktopDatabaseRecoveryCoordinator.CreateHandlers(
                storageNames,
                releaseAndRelaunchForRecovery ?? (() => { }));
            if (originalNativeStartup is not null || originalNewProfileStartup is not null)
            {
                verifyContinuingStartup();
                // Probe staged ABI 1 Darwin profile library metadata when available on macOS without
                // granting or substituting missing cold, Keychain, or SQLCipher admission.
                _ = probeCompiledDarwinProfile?.Invoke();
                // SAME original root is consumed; no admitted source is fabricated by naming or this callback.
                SqlCipherRuntime.Configure(SqlCipherProviderMode.Dynamic);
                services.AddSingleton<IAccessibilityService, DesktopAccessibilityService>();
                services.AddSingleton<PresentationPreferencesPresenter>(_ => new(
                    new DesktopSystemPresentationPreferencesSource()));
                services.AddSingleton<ILocalNotificationService>(provider => DesktopLocalNotificationFactory.Create(
                    provider.GetRequiredService<IAppWorkLifetime>()));
                return originalNewProfileStartup is not null
                    ? originalNewProfileStartup.RegisterOnceAsync(services, storageNames,
                        retainOwnership, verifyContinuingStartup)
                    : originalNativeStartup!.RegisterOnceAsync(services, storageNames,
                        retainOwnership, verifyContinuingStartup);
            }
            var admission = originalAdmission;
            if (admission is null && createCompiledAdmission is not null)
            {
                verifyContinuingStartup();
                _ = probeCompiledDarwinProfile?.Invoke();
                admission = createCompiledAdmission(storageNames);
            }
            // Missing native/cold/full-baseline authority refuses before protected effects.
            if (admission is null)
                throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
            var leaseRetained = false;
            try
            {
                var roleExpectation = new ProtectedLocalDatabaseRegistration.HostRoleExpectation(
                    storageNames.ExpectedRole, ProtectedLocalDatabaseRegistration.HostKind.Desktop);
                var originalInstance = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                    admission, roleExpectation, verifyContinuingStartup);
                verifyContinuingStartup();
                SqlCipherRuntime.Configure(SqlCipherProviderMode.Dynamic);
                services.AddSingleton<IAccessibilityService, DesktopAccessibilityService>();
                services.AddSingleton<PresentationPreferencesPresenter>(_ => new(
                    new DesktopSystemPresentationPreferencesSource()));
                services.AddSingleton<ILocalNotificationService>(provider => DesktopLocalNotificationFactory.Create(
                    provider.GetRequiredService<IAppWorkLifetime>()));

                return services.AddProtectedLocalDatabaseAsync(
                    DatabasePathProvider.GetDatabasePath(storageNames),
                    () =>
                    {
                        var storage = DesktopSecureStorageFactory.CreateForDiscovery(storageNames);
                        if (storage is IInnvtSecureStorageController controller)
                            App.AttachDesktopSecureStorage(controller);
                        return storage;
                    },
                    storage => DesktopSecureStorageFactory.CompleteLegacyUpgrade(storage, storageNames),
                    lease =>
                    {
                        leaseRetained = true;
                        captureCompiledLease?.Invoke(lease);
                        retainOwnership(lease);
                    },
                    admission, verifyContinuingStartup, originalInstance, roleExpectation);
            }
            catch
            {
                if (!leaseRetained)
                    onCompiledAdmissionFailure?.Invoke(admission);
                throw;
            }
        };

        return InnvtDesktopBootstrap.Build<App>(
            CreateDesktopIdentity(),
            options: new InnvtDesktopBootstrapOptions(
                UseInterFont: true,
                ShowInDockOnMacOs: true,
                EnableTraceLogging: true));
    }

    internal static ProtectedProfileAdmissionAdapter CreateCompiledDarwinAdmission(
        DesktopStorageNames storageNames,
        string? stagedOrArtifactsRoot = null)
    {
        ArgumentNullException.ThrowIfNull(storageNames);
        if (!OperatingSystem.IsMacOS())
            throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);

        if (OperatingSystem.IsMacOS() && !Directory.Exists(storageNames.DataDirectory))
        {
            Directory.CreateDirectory(
                storageNames.DataDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var admission = DarwinProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>(
            expectedRole: storageNames.ExpectedRole,
            hostIdentifier: storageNames.MacKeychainService,
            absoluteProfileDirectory: storageNames.DataDirectory,
            persistentLockLeaf: ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            dataLeaves: ProtectedProfileAdmissionAdapter.DatabaseDataLeaves,
            installedHostIdentifier: "com.kanakkupilla.desktop",
            stagedOrArtifactsRoot: stagedOrArtifactsRoot);
        return new ProtectedProfileAdmissionAdapter(admission);
    }

    /// <summary>Actual consumed managed loop; native/profile integration remains unavailable.</summary>
    private sealed class OriginalDesktopLoop : IOriginalSynchronousLoopBody, IOriginalDesktopLoopOwner
    {
        private readonly string[] _args;
        private readonly OriginalDarwinExistingStartup? _nativeStartup;
        private readonly OriginalDarwinNewProfileStartup? _newProfileStartup;
        private ProtectedProfileAdmissionAdapter? _compiledAdmission;
        private IProcessProfileLease? _compiledLease;
        private readonly Thread _originalThread = Thread.CurrentThread;
        private App? _application;
        private Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime? _lifetime;
        private Task? _children;
        private bool _runClaimed, _actualRunReturned, _actualFullTaskOutcomeReceived;
        private int _actualResult;
        private Exception? _actualRunFailure, _actualFullTaskFailure, _managedReturnFailure;
        private bool _loopBodyClaimed, _contextScopeClaimed, _contextScopeReceived, _contextScopeReturned;
        private AvaloniaSynchronizationContext.RestoreContext _originalContextScope;
        private SynchronizationContext? _actualPriorContext, _actualOwnedContext;
        private Exception? _actualLoopCallFailure, _contextScopeFailure;
        private string? _compiledDarwinProfileImagePath;
        private DarwinProfileNativeManifest? _compiledDarwinProfileManifest;
        private string? _compiledDarwinProfileProbeError;

        public OriginalDesktopLoop(string[] args,
            IOriginalDarwinExistingStartupSource? actualNativeSource,
            IOriginalDarwinNewProfileStartupSource? actualNewProfileSource = null)
        {
            if (actualNativeSource is not null && actualNewProfileSource is not null)
                throw new ArgumentException("Select either existing-profile or verified-new-profile startup, not both.");
            _args = args;
            Producer = new OriginalSynchronousLoopProducer(this, this, laterFailureCapacity: 16);
            _nativeStartup = actualNativeSource is not null
                ? new OriginalDarwinExistingStartup(Producer, actualNativeSource)
                : null;
            _newProfileStartup = actualNewProfileSource is not null
                ? new OriginalDarwinNewProfileStartup(Producer, actualNewProfileSource)
                : null;
            // SAME pending FullTask before Build/registration. No proxy, scheduler or short startup Task.
        }

        private OriginalSynchronousLoopProducer Producer { get; }

        public string? CompiledDarwinProfileImagePath => _compiledDarwinProfileImagePath;

        public DarwinProfileNativeManifest? CompiledDarwinProfileManifest => _compiledDarwinProfileManifest;

        public string? CompiledDarwinProfileProbeError => _compiledDarwinProfileProbeError;

        public int RunOnce()
        {
            RequireThread();
            if (_runClaimed) throw new InvalidOperationException("The original Desktop loop was already selected.");
            _runClaimed = true;
            App.SelectOriginalDesktopLoopOwner(this);
            App.SelectOriginalCapturedDesktopRegistration(this);
            try { _actualResult = Producer.RunOnce(); _actualRunReturned = true; }
            catch (Exception actual) { _actualRunFailure = actual; }
            if (Producer.FullTask.IsCompleted)
            {
                try { _ = Producer.FullTask.GetAwaiter().GetResult(); }
                catch (Exception actual) { _actualFullTaskFailure = actual; }
                _actualFullTaskOutcomeReceived = true; // SAME Task independently observed AFTER actual RunOnce return/throw.
            }
            if (!Producer.IsHeld && Producer.RunBodyStopped && _actualFullTaskOutcomeReceived
                && _application is not null && _children is not null)
            {
                try
                {
                    _application.ReceiveOriginalManagedDesktopReturn(this);
                    if (_newProfileStartup is not null)
                    {
                        _newProfileStartup.ReturnAfterOriginalLoopOnce();
                        if (_newProfileStartup.HasCapturedGraph)
                            _application.CompleteOriginalCapturedProviderReturnAsync(this,
                                _newProfileStartup.ActualReturnedLifecycleTask).GetAwaiter().GetResult();
                    }
                    else if (_nativeStartup is not null)
                    {
                        _nativeStartup.ReturnAfterOriginalLoopOnce();
                        if (_nativeStartup.HasCapturedGraph)
                            _application.CompleteOriginalCapturedProviderReturnAsync(this,
                                _nativeStartup.ActualReturnedLifecycleTask).GetAwaiter().GetResult();
                    }
                    else if (_compiledAdmission is not null)
                    {
                        if (_application.HasCapturedDesktopProvider)
                            _application.CompleteOriginalCapturedProviderReturnAsync(
                                this, Task.CompletedTask).GetAwaiter().GetResult();
                    }
                }
                catch (Exception actual) { _managedReturnFailure = actual; }
            }
            else if (_actualRunFailure is null)
                _actualRunFailure = new InvalidOperationException("The original loop/child return is held; resources remain owned.");
            try
            {
                _compiledLease?.Dispose();
                _compiledLease = null;
            }
            catch (Exception actual) { _managedReturnFailure ??= actual; }
            try
            {
                _compiledAdmission?.Dispose();
                _compiledAdmission = null;
            }
            catch (Exception actual) { _managedReturnFailure ??= actual; }
            var failures = new List<Exception>();
            if (_actualRunFailure is not null) failures.Add(_actualRunFailure);
            if (_actualFullTaskFailure is not null && !ReferenceEquals(_actualFullTaskFailure, _actualRunFailure))
                failures.Add(_actualFullTaskFailure);
            if (_managedReturnFailure is not null && !failures.Any(f => ReferenceEquals(f, _managedReturnFailure)))
                failures.Add(_managedReturnFailure);
            if (failures.Count > 1) throw new AggregateException("Original Desktop loop/child return failed.", failures);
            if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
            return _actualResult; // Genuine loop return, historically ignored by void Main.
        }

        public void CheckOriginalEntry(OriginalSynchronousLoopProducer sameProducer)
        {
            RequireThread();
            if (!ReferenceEquals(sameProducer, Producer) || !ReferenceEquals(App.OriginalDesktopLoopOwner, this)
                || !Producer.RunIsActive || Producer.LoopCallStopped)
                throw new InvalidOperationException("The actual original Desktop entry differs.");
        }

        public int RunOriginalLoop(OriginalSynchronousLoopProducer sameProducer)
        {
            CheckOriginalEntry(sameProducer);
            if (_loopBodyClaimed) throw new InvalidOperationException("The actual original loop body cannot be reentered.");
            _loopBodyClaimed = true;
            try
            {
                Func<DesktopStorageNames, IProtectedDatabaseProfileAdmission>? createCompiled =
                    _nativeStartup is null && _newProfileStartup is null && OperatingSystem.IsMacOS()
                        ? storageNames => _compiledAdmission = CreateCompiledDarwinAdmission(storageNames)
                        : null;
                var builder = BuildOriginalAvaloniaApp(
                    originalAdmission: null,
                    originalNativeStartup: _nativeStartup,
                    probeCompiledDarwinProfile: TryProbeCompiledDarwinProfileSupplier,
                    originalNewProfileStartup: _newProfileStartup,
                    createCompiledAdmission: createCompiled,
                    captureCompiledLease: lease => _compiledLease = lease,
                    onCompiledAdmissionFailure: failedAdmission =>
                    {
                        if (ReferenceEquals(failedAdmission, _compiledAdmission))
                        {
                            _compiledAdmission.Dispose();
                            _compiledAdmission = null;
                        }
                    },
                    releaseAndRelaunchForRecovery: ReleaseAndRelaunchForRecovery);
                builder.AfterPlatformServicesSetup(actualBuilder =>
                {
                    // Actual public hook: native platform services have initialized,
                    // while App factory/RegisterServices have not yet installed context.
                    RequireThread();
                    if (!ReferenceEquals(actualBuilder, builder) || _contextScopeClaimed)
                        throw new InvalidOperationException("The original context scope cannot be replaced/reentered.");
                    _contextScopeClaimed = true;
                    _actualPriorContext = SynchronizationContext.Current;
                    if (_actualPriorContext is AvaloniaSynchronizationContext)
                        throw new InvalidOperationException("An existing Avalonia context has no owned restoration scope here.");
                    _originalContextScope = AvaloniaSynchronizationContext.Ensure(
                        Dispatcher.UIThread, DispatcherPriority.Normal);
                    _contextScopeReceived = true; // Exact actual returned struct BEFORE later getters/checks.
                    _actualOwnedContext = SynchronizationContext.Current;
                    if (_actualOwnedContext is not AvaloniaSynchronizationContext)
                        throw new InvalidOperationException("The actual platform context scope was not installed.");
                });
                // REAL direct Build/loop body; no scheduler, replay or short startup Task.
                return builder.StartWithClassicDesktopLifetime(_args);
            }
            catch (Exception actual)
            {
                _actualLoopCallFailure = actual;
                throw;
            }
            finally
            {
                if (_contextScopeReceived)
                {
                    try
                    {
                        RequireThread();
                        if (!ReferenceEquals(SynchronizationContext.Current, _actualOwnedContext))
                            throw new InvalidOperationException("The actual owned context has an unreturned replacement.");
                        _originalContextScope.Dispose(); // Once, SAME thread, real lexical scope owns its actual prior.
                        if (!ReferenceEquals(SynchronizationContext.Current, _actualPriorContext))
                            throw new InvalidOperationException("The actual original context scope did not restore its prior.");
                        _contextScopeReturned = true; // BEFORE this body returns/Core publishes the loop FullTask.
                    }
                    catch (Exception actual)
                    {
                        _contextScopeFailure = actual; // Raw cleanup failure before any aggregate/throw.
                        if (_actualLoopCallFailure is not null)
                            throw new AggregateException("Original loop and context-scope return failed.",
                                _actualLoopCallFailure, actual);
                        throw;
                    }
                }
            }
        }

        public void ReceiveOriginalApplication(App sameApplication,
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime actualLifetime)
        {
            RequireThread();
            if (!Producer.RunIsActive || Producer.LoopCallStopped
                || (_application is not null && !ReferenceEquals(_application, sameApplication))
                || (_lifetime is not null && !ReferenceEquals(_lifetime, actualLifetime)))
                throw new InvalidOperationException("The actual Desktop application/lifetime differs.");
            _application = sameApplication;
            _lifetime = actualLifetime;
        }

        public void ReceiveOriginalChildrenDrain(App sameApplication, Task exactChildrenFullTask)
        {
            RequireThread();
            if (!ReferenceEquals(_application, sameApplication)
                || (_children is not null && !ReferenceEquals(_children, exactChildrenFullTask)))
                throw new InvalidOperationException("The original Desktop child producer differs.");
            _children = exactChildrenFullTask; // Raw actual producer BEFORE terminal/outcome inspection.
            Producer.ReceiveOriginalChildrenDrain(sameApplication, exactChildrenFullTask);
        }

        public void CheckOriginalChildrenReturned(OriginalSynchronousLoopProducer sameProducer,
            object actualChildrenReceiver, Task exactChildrenFullTask)
        {
            RequireThread();
            if (!ReferenceEquals(sameProducer, Producer) || _application is null
                || !_contextScopeReturned || _contextScopeFailure is not null
                || !ReferenceEquals(actualChildrenReceiver, _application)
                || !ReferenceEquals(exactChildrenFullTask, _children))
                throw new InvalidOperationException("The actual closed Desktop children differ.");
            _application.RequireOriginalClosedDesktopChildren(this, exactChildrenFullTask);
        }

        public void RequireOriginalLoopReturned(App sameApplication, Task exactChildrenFullTask)
        {
            RequireThread();
            if (!ReferenceEquals(_application, sameApplication) || !ReferenceEquals(_children, exactChildrenFullTask)
                || Producer.RunIsActive || !Producer.RunBodyStopped || !Producer.LoopCallStopped
                || Producer.IsHeld || !_actualFullTaskOutcomeReceived
                || !_contextScopeReturned || _contextScopeFailure is not null
                || (!_actualRunReturned && _actualRunFailure is null))
                throw new InvalidOperationException("The actual original caller has not received loop return/throw.");
        }

        private bool TryProbeCompiledDarwinProfileSupplier()
            => TryProbeCompiledDarwinProfileSupplier(stagedOrArtifactsRoot: null, out _, out _, out _);

        private bool TryProbeCompiledDarwinProfileSupplier(
            string? stagedOrArtifactsRoot,
            [NotNullWhen(true)] out string? verifiedImagePath,
            [NotNullWhen(true)] out DarwinProfileNativeManifest? manifest,
            out string? errorMessage)
        {
            if (!OperatingSystem.IsMacOS())
            {
                verifiedImagePath = null;
                manifest = null;
                errorMessage = "Compiled Darwin profile native supplier is only supported on macOS.";
                _compiledDarwinProfileImagePath = null;
                _compiledDarwinProfileManifest = null;
                _compiledDarwinProfileProbeError = errorMessage;
                return false;
            }

            var resolved = DarwinCompiledProfileNativeSupplier.TryResolveStagedImage(
                stagedOrArtifactsRoot,
                out verifiedImagePath,
                out manifest,
                out errorMessage);
            _compiledDarwinProfileImagePath = verifiedImagePath;
            _compiledDarwinProfileManifest = manifest;
            _compiledDarwinProfileProbeError = errorMessage;
            return resolved;
        }

        private void ReleaseAndRelaunchForRecovery()
        {
            RequireThread();
            _application?.ClearBorrowedProfileLeaseAfterHostRelease();
            try
            {
                _compiledLease?.Dispose();
                _compiledLease = null;
            }
            catch
            {
                // Best-effort lease release before spawning the clean relaunch process.
            }
            try
            {
                _compiledAdmission?.Dispose();
                _compiledAdmission = null;
            }
            catch
            {
                // Best-effort admission release before spawning the clean relaunch process.
            }

            TryLaunchDetachedRelaunch(_args);

            _lifetime?.TryShutdown();
        }

        private static void TryLaunchDetachedRelaunch(string[] args)
        {
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath)
                || !File.Exists(processPath)
                || !string.Equals(
                    Path.GetFileNameWithoutExtension(processPath),
                    "Kanakkupilla",
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var forwardedArgs = args
                .Where(arg => !string.IsNullOrEmpty(arg)
                    && !arg.StartsWith("-psn_", StringComparison.Ordinal))
                .ToArray();

            if (OperatingSystem.IsMacOS()
                && TryResolveMacAppBundleRoot(processPath, out var bundleRoot))
            {
                var openInfo = new ProcessStartInfo("/usr/bin/open")
                {
                    UseShellExecute = false,
                };
                openInfo.ArgumentList.Add("-n");
                openInfo.ArgumentList.Add(bundleRoot);
                if (forwardedArgs.Length > 0)
                {
                    openInfo.ArgumentList.Add("--args");
                    foreach (var arg in forwardedArgs)
                        openInfo.ArgumentList.Add(arg);
                }
                Process.Start(openInfo);
                return;
            }

            var directInfo = new ProcessStartInfo(processPath)
            {
                UseShellExecute = false,
            };
            foreach (var arg in forwardedArgs)
                directInfo.ArgumentList.Add(arg);
            Process.Start(directInfo);
        }

        private static bool TryResolveMacAppBundleRoot(
            string processPath,
            [NotNullWhen(true)] out string? bundleRoot)
        {
            bundleRoot = null;
            var macOsDir = Path.GetDirectoryName(processPath);
            if (string.IsNullOrEmpty(macOsDir)
                || !string.Equals(Path.GetFileName(macOsDir), "MacOS", StringComparison.Ordinal))
            {
                return false;
            }

            var contentsDir = Path.GetDirectoryName(macOsDir);
            if (string.IsNullOrEmpty(contentsDir)
                || !string.Equals(Path.GetFileName(contentsDir), "Contents", StringComparison.Ordinal))
            {
                return false;
            }

            var candidate = Path.GetDirectoryName(contentsDir);
            if (string.IsNullOrEmpty(candidate)
                || !candidate.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(candidate))
            {
                return false;
            }

            bundleRoot = candidate;
            return true;
        }

        private void RequireThread()
        {
            if (!ReferenceEquals(Thread.CurrentThread, _originalThread))
                throw new InvalidOperationException("The original Desktop calling thread is required.");
        }
    }
}
