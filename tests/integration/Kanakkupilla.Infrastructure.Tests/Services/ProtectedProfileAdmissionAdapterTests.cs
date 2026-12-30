using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using HostKind = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostKind;
using HostRoleExpectation = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostRoleExpectation;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class ProtectedProfileAdmissionAdapterTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "kp-admission-adapter-" + Guid.NewGuid().ToString("N"));

    private string ProfileDir => Path.Combine(_root, "profile");
    private string DatabasePath => Path.Combine(ProfileDir, "kanakkupilla.db");
    private string LockPath => DatabasePath + ".profile.lock";

    public ProtectedProfileAdmissionAdapterTests()
    {
        Directory.CreateDirectory(ProfileDir);
        SqlCipherTestRuntime.Configure();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(StartupDisposition.NoPriorDataVerified)]
    [InlineData(StartupDisposition.CurrentSchemaNoMigration)]
    [InlineData(StartupDisposition.UpgradeRequiresVerifiedBaseline)]
    public async Task Adapter_FullRegistrationAndShutdown_WiresAdmission_PreservesKey_AndRetiresBackendAfterLeaseClose(
        StartupDisposition disposition)
    {
        var roleBinding = new CanonicalLocalInstanceRoleSupplier().Bind(
            LocalInstanceRole.Development,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.development.test",
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop");
        var backend = new FakeNativeBackend(LockPath, disposition);
        using var core = new ProtectedProfileAdmission<ISecureStorageService>(roleBinding, backend);
        using var adapter = new ProtectedProfileAdmissionAdapter(core);

        var storage = new MemorySecureStorage();
        if (disposition != StartupDisposition.NoPriorDataVerified)
            await storage.SetAsync("db_encryption_key", Convert.ToBase64String(new byte[32]));

        var services = new ServiceCollection();
        var upgradeCalls = 0;
        IProcessProfileLease? capturedLease = null;
        var expectation = new HostRoleExpectation(LocalInstanceRole.Development, HostKind.Desktop);

        var originalInstance = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
            adapter, expectation, static () => { });

        var returnedLease = await services.AddProtectedLocalDatabaseAsync(
            DatabasePath,
            () => storage,
            s =>
            {
                Assert.Same(storage, s);
                upgradeCalls++;
            },
            lease => capturedLease = lease,
            adapter,
            static () => { },
            originalInstance,
            expectation);

        Assert.Same(capturedLease, returnedLease);
        Assert.Equal(1, upgradeCalls);
        Assert.Equal(1, backend.OwnerAcquireCount);
        Assert.True(backend.VerifyScopeCalls >= 4);
        Assert.Equal(0, backend.OwnerCloseCount);
        Assert.Equal(0, backend.RetireCount);

        await using (var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }))
        {
            var access = provider.GetRequiredService<IProtectedDatabaseCurrentAccess>();
            var resolvedInstance = provider.GetRequiredService<IOriginalLocalInstanceCapture>();
            var capturePort = provider.GetRequiredService<IRequestCapturePort>();
            var request = capturePort.CaptureRequest(resolvedInstance);

            var beforeVerify = backend.VerifyScopeCalls;
            request.VerifyBeforeScopeResolution();
            access.VerifyCurrentDatabaseAccess(resolvedInstance);
            Assert.True(backend.VerifyScopeCalls >= beforeVerify + 2);

            var readiness = new RecordingReadiness();
            var work = provider.GetRequiredService<IAppWorkLifetime>();
            var coordinator = new AppStartupCoordinator(
                provider.GetRequiredService<IServiceScopeFactory>(),
                new EmptyAssets(),
                readiness,
                NullLogger<AppStartupCoordinator>.Instance,
                provider.GetRequiredService<ILocalDataOperationCoordinator>(),
                work,
                capturePort,
                resolvedInstance);

            await coordinator.InitializeAsync();
            Assert.Contains("database-ready", readiness.Markers);

            await work.CloseAsync();
            await work.RequestStop();
        }

        // Provider disposal must NOT prematurely close the external admission or lease.
        Assert.Equal(0, backend.OwnerCloseCount);
        Assert.Equal(0, backend.RetireCount);

        // Disposing the lease closes sentinel first, then CompleteOriginalRelease retires the backend.
        returnedLease.Dispose();
        Assert.Equal(1, backend.OwnerCloseCount);
        Assert.Equal(1, backend.RetireCount);
        Assert.False(backend.IsActive);

        // Idempotent second disposal does not re-retire.
        adapter.Dispose();
        Assert.Equal(1, backend.RetireCount);

        // Post-dispose access check refuses fail-closed.
        Assert.ThrowsAny<InvalidOperationException>(() => adapter.VerifyCurrentDatabaseAccess(originalInstance));
    }

    [Theory]
    [InlineData(LocalInstanceRole.Development)]
    [InlineData(LocalInstanceRole.Test)]
    [InlineData(LocalInstanceRole.Audit)]
    public void RoleIsolation_NonInstalledRoles_RefuseInstalledIdentifier_AndAcceptDisjointScope(
        LocalInstanceRole role)
    {
        var supplier = new CanonicalLocalInstanceRoleSupplier();
        const string installedId = "com.kanakkupilla.kanakkupilla";

        Assert.Throws<InvalidOperationException>(() => supplier.Bind(
            role,
            LocalInstanceHostKind.Mobile,
            installedId,
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: installedId));

        var roleDir = Path.Combine(_root, $"role-{role}");
        Directory.CreateDirectory(roleDir);
        var binding = supplier.Bind(
            role,
            LocalInstanceHostKind.Mobile,
            $"{installedId}.{role.ToString().ToLowerInvariant()}",
            roleDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: installedId);

        Assert.Equal(role, binding.Role);
        Assert.Equal(Path.Combine(Path.GetFullPath(roleDir), ProtectedProfileAdmissionAdapter.DatabaseLockLeaf),
            binding.AbsolutePersistentLockPath);
    }

    [Fact]
    public void RoleIsolation_InstalledRole_RefusesMismatchedIdentifier_AndHostExpectationMismatchRefusesBeforeBackend()
    {
        var supplier = new CanonicalLocalInstanceRoleSupplier();
        Assert.Throws<InvalidOperationException>(() => supplier.Bind(
            LocalInstanceRole.Installed,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.development.abc",
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop"));

        var devBinding = supplier.Bind(
            LocalInstanceRole.Development,
            LocalInstanceHostKind.Mobile,
            MobileStorageNames.DevelopmentIdentifier,
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: MobileStorageNames.InstalledIdentifier);
        var backend = new FakeNativeBackend(LockPath, StartupDisposition.NoPriorDataVerified);
        using var core = new ProtectedProfileAdmission<ISecureStorageService>(devBinding, backend);
        using var adapter = new ProtectedProfileAdmissionAdapter(core);

        Assert.Throws<MobileProfileConfigurationException>(() =>
            ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                adapter,
                new HostRoleExpectation(LocalInstanceRole.Installed, HostKind.Mobile),
                static () => { }));
        Assert.Equal(0, backend.OwnerAcquireCount);
    }

    [Fact]
    public async Task DuplicateOwner_AlreadyOwned_RefusesWithoutTouchingStorage_AndAllowsReacquireAfterRelease()
    {
        var binding = new CanonicalLocalInstanceRoleSupplier().Bind(
            LocalInstanceRole.Test,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.test.dup",
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop");

        var blockingBackend = new FakeNativeBackend(LockPath, StartupDisposition.NoPriorDataVerified)
        {
            AcquireException = new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.AlreadyOwned)
        };
        using (var blockedCore = new ProtectedProfileAdmission<ISecureStorageService>(binding, blockingBackend))
        using (var blockedAdapter = new ProtectedProfileAdmissionAdapter(blockedCore))
        {
            var storageCreated = false;
            var services = new ServiceCollection();

            var ex = await Assert.ThrowsAsync<ProcessProfileLeaseUnavailableException>(() =>
                services.AddProtectedLocalDatabaseAsync(
                    DatabasePath,
                    () =>
                    {
                        storageCreated = true;
                        return new MemorySecureStorage();
                    },
                    _ => { },
                    _ => { },
                    blockedAdapter,
                    static () => { }));

            Assert.Equal(ProcessProfileLeaseUnavailableReason.AlreadyOwned, ex.Reason);
            Assert.False(storageCreated);
            Assert.Empty(services);
        }

        // After conflict clears, a fresh admission acquires cleanly.
        var clearBackend = new FakeNativeBackend(LockPath, StartupDisposition.NoPriorDataVerified);
        using var clearCore = new ProtectedProfileAdmission<ISecureStorageService>(binding, clearBackend);
        using var clearAdapter = new ProtectedProfileAdmissionAdapter(clearCore);
        using var lease = await new ServiceCollection().AddProtectedLocalDatabaseAsync(
            DatabasePath,
            () => new MemorySecureStorage(),
            _ => { },
            _ => { },
            clearAdapter,
            static () => { });

        Assert.Equal(1, clearBackend.OwnerAcquireCount);
        lease.Dispose();
        Assert.Equal(1, clearBackend.RetireCount);
    }

    [Fact]
    public void SymlinkDirectoryAndAncestor_RefuseFailClosedBeforeAdmission()
    {
        var realDir = Path.Combine(_root, "real-profile-parent");
        Directory.CreateDirectory(realDir);
        var symDir = Path.Combine(_root, "sym-profile");
        Directory.CreateSymbolicLink(symDir, realDir);

        var supplier = new CanonicalLocalInstanceRoleSupplier();

        // Direct symlinked profile directory
        Assert.Throws<InvalidOperationException>(() => supplier.Bind(
            LocalInstanceRole.Test,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.test.sym",
            symDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop"));

        // Child beneath symlinked ancestor directory
        var childUnderSym = Path.Combine(symDir, "nested");
        Directory.CreateDirectory(Path.Combine(realDir, "nested"));
        Assert.Throws<InvalidOperationException>(() => supplier.Bind(
            LocalInstanceRole.Test,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.test.symchild",
            childUnderSym,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop"));
    }

    [Fact]
    public async Task WrongLockLeaf_OrRefusedDisposition_FailsClosedBeforeStorageAccess()
    {
        var wrongBinding = new CanonicalLocalInstanceRoleSupplier().Bind(
            LocalInstanceRole.Development,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.development.leaf",
            ProfileDir,
            "profile.lock",
            installedHostIdentifier: "com.kanakkupilla.desktop");
        var wrongBackend = new FakeNativeBackend(Path.Combine(ProfileDir, "profile.lock"), StartupDisposition.NoPriorDataVerified);
        using (var wrongCore = new ProtectedProfileAdmission<ISecureStorageService>(wrongBinding, wrongBackend))
        using (var wrongAdapter = new ProtectedProfileAdmissionAdapter(wrongCore))
        {
            var ex = await Assert.ThrowsAsync<ProcessProfileLeaseUnavailableException>(() =>
                new ServiceCollection().AddProtectedLocalDatabaseAsync(
                    DatabasePath,
                    () => new MemorySecureStorage(),
                    _ => { },
                    _ => { },
                    wrongAdapter,
                    static () => { }));
            Assert.Equal(ProcessProfileLeaseUnavailableReason.LockingUnverified, ex.Reason);
            Assert.Equal(0, wrongBackend.OwnerAcquireCount);
        }

        // RefusedOrUnknown disposition refuses without storage writes or DI registration.
        var validBinding = new CanonicalLocalInstanceRoleSupplier().Bind(
            LocalInstanceRole.Development,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.development.refused",
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop");
        var refusedBackend = new FakeNativeBackend(LockPath, StartupDisposition.RefusedOrUnknown);
        using var refusedCore = new ProtectedProfileAdmission<ISecureStorageService>(validBinding, refusedBackend);
        using var refusedAdapter = new ProtectedProfileAdmissionAdapter(refusedCore);

        IProcessProfileLease? capturedLease = null;
        var storage = new MemorySecureStorage();
        var services = new ServiceCollection();

        var refusedEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            services.AddProtectedLocalDatabaseAsync(
                DatabasePath,
                () => storage,
                _ => { },
                lease => capturedLease = lease,
                refusedAdapter,
                static () => { }));

        Assert.Contains("RefusedOrUnknown", refusedEx.Message, StringComparison.Ordinal);
        Assert.Equal(0, storage.Writes);
        Assert.Empty(services);
        Assert.NotNull(capturedLease);
        capturedLease!.Dispose();
        Assert.Equal(1, refusedBackend.OwnerCloseCount);
        Assert.Equal(1, refusedBackend.RetireCount);
    }

    [Fact]
    public async Task SwappedStorage_DoubleCapture_AndFailingBaseline_EnforceNonOverride()
    {
        var binding = new CanonicalLocalInstanceRoleSupplier().Bind(
            LocalInstanceRole.Development,
            LocalInstanceHostKind.Desktop,
            "com.kanakkupilla.desktop.development.tamper",
            ProfileDir,
            ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
            installedHostIdentifier: "com.kanakkupilla.desktop");
        var backend = new FakeNativeBackend(LockPath, StartupDisposition.NoPriorDataVerified);
        using var core = new ProtectedProfileAdmission<ISecureStorageService>(binding, backend);
        using var adapter = new ProtectedProfileAdmissionAdapter(core);

        var instance = adapter.CaptureSelectedInstance();
        using var lease = DatabaseProfileLease.Acquire(adapter, DatabasePath);
        var cold = instance.CaptureOriginalColdStartup();

        var original = new MemorySecureStorage();
        var captured = adapter.CaptureOriginalProtectedStorage(instance, cold, () => original);
        Assert.Same(original, captured);

        // Second capture attempt throws without calling factory.
        var secondCalled = false;
        Assert.Throws<InvalidOperationException>(() =>
            adapter.CaptureOriginalProtectedStorage(instance, cold, () =>
            {
                secondCalled = true;
                return new MemorySecureStorage();
            }));
        Assert.False(secondCalled);

        var baseline = await cold.CaptureColdExistingBaselineAsync();
        // Swapped storage identity refuses before inner verification.
        Assert.Throws<InvalidOperationException>(() =>
            adapter.VerifyOriginalProtectedStorage(instance, cold, baseline, new MemorySecureStorage()));

        lease.Dispose();
        Assert.Equal(1, backend.RetireCount);
    }

    [Fact]
    public void PlatformEntrypoints_WireCompiledAdmissions_ThroughAdapter_AndPreserveFailClosedFallback()
    {
        var desktopProgram = File.ReadAllText(FindRepositoryFile("src", "Kanakkupilla.Platform.Desktop", "Program.cs"));
        var iosDelegate = File.ReadAllText(FindRepositoryFile("src", "Kanakkupilla.Platform.iOS", "AppDelegate.cs"));
        var androidApp = File.ReadAllText(FindRepositoryFile("src", "Kanakkupilla.Platform.Android", "Application.cs"));

        Assert.Contains("DarwinProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("ProtectedProfileAdmissionAdapter.DatabaseLockLeaf", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("new ProtectedProfileAdmissionAdapter(", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("ProcessProfileLeaseUnavailableReason.LockingUnverified", desktopProgram, StringComparison.Ordinal);

        Assert.Contains("IosNativeProfileAdmissionBackend.CreateAndAcquire", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("CanonicalLocalInstanceRoleSupplier", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("ProtectedProfileAdmissionAdapter.DatabaseLockLeaf", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("new ProtectedProfileAdmissionAdapter(", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("ProcessProfileLeaseUnavailableReason.LockingUnverified", iosDelegate, StringComparison.Ordinal);

        Assert.Contains("AndroidProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>", androidApp, StringComparison.Ordinal);
        Assert.Contains("originalDataDirectory?.CanonicalPath", androidApp, StringComparison.Ordinal);
        Assert.Contains("ProtectedProfileAdmissionAdapter.DatabaseLockLeaf", androidApp, StringComparison.Ordinal);
        Assert.Contains("new ProtectedProfileAdmissionAdapter(", androidApp, StringComparison.Ordinal);
        Assert.Contains("ProcessProfileLeaseUnavailableReason.LockingUnverified", androidApp, StringComparison.Ordinal);
    }

    private static string FindRepositoryFile(params string[] relativeParts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(new[] { current.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
                return candidate;
            current = current.Parent;
        }
        throw new FileNotFoundException(
            $"Could not locate repository file '{Path.Combine(relativeParts)}' from '{AppContext.BaseDirectory}'.");
    }

    private sealed class FakeNativeBackend(string expectedLockPath, StartupDisposition disposition)
        : IProtectedProfileNativeHostBackend, IProfileLeaseAdmissionBinding
    {
        public bool Retired { get; private set; }
        public int OwnerAcquireCount { get; private set; }
        public int OwnerCloseCount { get; private set; }
        public int RetireCount { get; private set; }
        public int VerifyScopeCalls { get; private set; }
        public Exception? AcquireException { get; set; }

        public IProfileLeaseAdmissionBinding LeaseBinding => this;
        public bool IsActive => !Retired;

        public StartupDisposition ObserveInitialDataPresence()
        {
            ObjectDisposedException.ThrowIf(Retired, this);
            return disposition;
        }

        public void VerifyNativeScopeCurrent()
        {
            ObjectDisposedException.ThrowIf(Retired, this);
            VerifyScopeCalls++;
        }

        public void RetireOnce()
        {
            if (!Retired)
            {
                Retired = true;
                RetireCount++;
            }
        }

        public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string absolutePersistentLockPath)
        {
            if (!string.Equals(absolutePersistentLockPath, expectedLockPath, StringComparison.Ordinal))
                throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
            if (AcquireException is not null)
                throw AcquireException;
            OwnerAcquireCount++;
            return new Owner(this);
        }

        private sealed class Owner(FakeNativeBackend backend) : IAdmittedProfileLeaseOwner
        {
            public void CloseOnce() => backend.OwnerCloseCount++;
        }
    }

    private sealed class MemorySecureStorage : ISecureStorageService, IExistingSecureStorageDiscovery
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public int Writes { get; private set; }

        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
            => Task.FromResult(_values.TryGetValue(key, out var value)
                ? SecureStorageDiscoveryResult.Existing(value)
                : SecureStorageDiscoveryResult.Absent());

        public Task<string?> GetAsync(string key)
            => Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string value)
        {
            Writes++;
            _values[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key) => Task.FromResult(_values.Remove(key));
    }

    private sealed class RecordingReadiness : IAppReadinessReporter
    {
        public List<string> Markers { get; } = [];
        public void Mark(string milestone) => Markers.Add(milestone);
        public void ReportFailure(string operation, Exception exception) { }
        public void ReportReady(string destination) { }
    }

    private sealed class EmptyAssets : IStartupAssetProvider
    {
        public Stream OpenFinancialLiteracyManifest() => new MemoryStream();
    }
}
