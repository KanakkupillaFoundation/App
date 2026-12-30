using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.UI.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using HostKind = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostKind;
using HostRoleExpectation = Kanakkupilla.Infrastructure.Services.ProtectedLocalDatabaseRegistration.HostRoleExpectation;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class DatabaseProfileLeaseC04AndNewProfileTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "kanakkupilla-lease-c04-new-profile-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");

    public DatabaseProfileLeaseC04AndNewProfileTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void DatabaseProfileLease_AbsentDatabaseAndSidecars_PassesThroughToC04BindingOnce()
    {
        var binding = new RecordingLeaseAdmissionBinding();

        using var lease = DatabaseProfileLease.Acquire(binding, DatabasePath);

        Assert.Equal(1, binding.AcquireCalls);
        Assert.Equal(DatabasePath + ".profile.lock", binding.LastLockPath);
        Assert.False(binding.Closed);
        lease.Dispose();
        Assert.True(binding.Closed);
        Assert.Equal(1, binding.CloseCalls);
    }

    [Fact]
    public void DatabaseProfileLease_OrdinaryDatabaseAndSidecars_PassesThroughToBindingAndAdmissionOnce()
    {
        File.WriteAllBytes(DatabasePath, [1, 2, 3, 4]);
        File.WriteAllBytes(DatabasePath + "-wal", [5, 6]);
        File.WriteAllBytes(DatabasePath + "-shm", [7, 8]);

        var binding = new RecordingLeaseAdmissionBinding();
        using (var bindingLease = DatabaseProfileLease.Acquire(binding, DatabasePath))
        {
            Assert.Equal(1, binding.AcquireCalls);
            Assert.Equal(DatabasePath + ".profile.lock", binding.LastLockPath);
            Assert.False(binding.Closed);
        }
        Assert.True(binding.Closed);

        var admission = new RecordingProtectedAdmission(new RecordingLease([])) { Role = LocalInstanceRole.Development };
        using var admissionLease = DatabaseProfileLease.Acquire(admission, DatabasePath);
        Assert.Equal(1, admission.LeaseCalls);
        Assert.Equal(DatabasePath + ".profile.lock", admission.LastLockPath);
    }

    [Theory]
    [InlineData("", "symlink")]
    [InlineData("-wal", "symlink")]
    [InlineData("-shm", "symlink")]
    [InlineData("", "dangling-symlink")]
    [InlineData("-wal", "dangling-symlink")]
    [InlineData("-shm", "dangling-symlink")]
    [InlineData("", "directory")]
    [InlineData("-wal", "directory")]
    [InlineData("-shm", "directory")]
    public void DatabaseProfileLease_NonOrdinaryDatabaseOrSidecar_RefusesBeforeInvokingC04Binding(
        string suffix, string kind)
    {
        var targetEntry = DatabasePath + suffix;
        if (kind == "symlink")
        {
            var realTarget = Path.Combine(_directory, "real-target.bin");
            File.WriteAllBytes(realTarget, [9, 8, 7]);
            _ = File.CreateSymbolicLink(targetEntry, realTarget);
        }
        else if (kind == "dangling-symlink")
        {
            var missingTarget = Path.Combine(_directory, "missing-target.bin");
            _ = File.CreateSymbolicLink(targetEntry, missingTarget);
        }
        else
        {
            Directory.CreateDirectory(targetEntry);
        }

        var binding = new RecordingLeaseAdmissionBinding();
        var refusal = Assert.Throws<ProcessProfileLeaseUnavailableException>(
            () => DatabaseProfileLease.Acquire(binding, DatabasePath));

        Assert.Equal(ProcessProfileLeaseUnavailableReason.AccessFailure, refusal.Reason);
        Assert.Equal(0, binding.AcquireCalls);
        Assert.Null(binding.LastLockPath);
    }

    [Fact]
    public void DatabaseProfileLease_SourceContainsNoUnixDeviceAttributeHeuristic()
    {
        var sourcePath = FindRepositoryFile("src", "Kanakkupilla.Infrastructure", "Services", "DatabaseProfileLease.cs");
        var source = File.ReadAllText(sourcePath);

        Assert.DoesNotContain("FileAttributes.Device", source, StringComparison.Ordinal);
        Assert.Contains("IProfileLeaseAdmissionBinding", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FirstUseNewProfile_PostKeyBoundaryFailure_RetainsGeneratedKeyWithoutRetryOrRegistration()
    {
        var events = new List<string>();
        var owner = new RecordingLease(events);
        var admission = new RecordingProtectedAdmission(owner)
        {
            Role = LocalInstanceRole.Development,
            Disposition = StartupDisposition.NoPriorDataVerified,
            Events = events,
            ThrowOnVerificationCall = 3,
            VerificationFailure = new InvalidOperationException("Exclusive database creation failed after key write."),
        };
        var storage = new RecordingNewProfileStorage(events);
        var services = new ServiceCollection();
        IProcessProfileLease? capturedLease = null;

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            services.AddProtectedLocalDatabaseAsync(
                DatabasePath,
                () =>
                {
                    events.Add("storage-created");
                    return storage;
                },
                actual =>
                {
                    Assert.Same(storage, actual);
                    events.Add("storage-upgraded");
                },
                lease =>
                {
                    capturedLease = lease;
                    events.Add("lease-retained");
                },
                admission,
                static () => { },
                ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
                    admission,
                    new HostRoleExpectation(LocalInstanceRole.Development, HostKind.Desktop),
                    static () => { }),
                new HostRoleExpectation(LocalInstanceRole.Development, HostKind.Desktop)));

        try
        {
            Assert.Same(admission.VerificationFailure, failure);
            Assert.NotNull(capturedLease);
            Assert.False(owner.Disposed); // Partial failure retains lease custody with root.
            Assert.Empty(services); // No DI registration or readiness on partial failure.
            Assert.Equal(1, storage.Writes);
            Assert.Equal(0, storage.Removals);
            Assert.NotNull(storage.StoredKey);
            Assert.Equal(32, Convert.FromBase64String(storage.StoredKey!).Length);
            Assert.Equal(
                ["get:db_encryption_key", "set:db_encryption_key", "get:db_encryption_key"],
                storage.Operations);
            Assert.Equal(
                [
                    "capture-instance",
                    "lease-acquired",
                    "lease-retained",
                    "cold-startup",
                    "storage-created",
                    "provider-captured",
                    "baseline-captured",
                    "disposition-observed",
                    "verify-before-open",
                    "verify-current-access",
                    "verify-provider",
                    "storage-upgraded",
                    "verify-before-open",
                    "verify-current-access",
                    "verify-provider",
                    "get:db_encryption_key",
                    "set:db_encryption_key",
                    "get:db_encryption_key",
                    "verify-before-open",
                ],
                events);
        }
        finally
        {
            capturedLease?.Dispose();
        }
        Assert.True(owner.Disposed);
    }

    [Fact]
    public async Task FirstUseNewProfile_SchemaInitializationFailure_RetainsGeneratedKeyAndRefusesReadiness()
    {
        SqlCipherTestRuntime.Configure();
        var events = new List<string>();
        var owner = new RecordingLease(events);
        var admission = new RecordingProtectedAdmission(owner)
        {
            Role = LocalInstanceRole.Development,
            Disposition = StartupDisposition.NoPriorDataVerified,
            Events = events,
        };
        var storage = new RecordingNewProfileStorage(events);
        var services = new ServiceCollection();
        IProcessProfileLease? capturedLease = null;

        var expectation = new HostRoleExpectation(LocalInstanceRole.Development, HostKind.Desktop);
        var originalInstance = ProtectedLocalDatabaseRegistration.CaptureOriginalHostInstance(
            admission, expectation, static () => { });

        var returnedLease = await services.AddProtectedLocalDatabaseAsync(
            DatabasePath,
            () => storage,
            static _ => { },
            lease => capturedLease = lease,
            admission,
            static () => { },
            originalInstance,
            expectation);

        Assert.NotNull(capturedLease);
        Assert.Same(capturedLease, returnedLease);
        Assert.False(owner.Disposed);
        var generatedKey = storage.StoredKey;
        Assert.NotNull(generatedKey);
        Assert.Equal(32, Convert.FromBase64String(generatedKey!).Length);
        Assert.Equal(1, storage.Writes);
        Assert.Equal(0, storage.Removals);

        // Simulate corrupted/non-initializable database bytes encountered during schema initialization after key generation.
        File.WriteAllBytes(DatabasePath, "corrupt-first-use-database"u8.ToArray());

        var readiness = new RecordingReadinessReporter();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var work = provider.GetRequiredService<IAppWorkLifetime>();
        var coordinator = new AppStartupCoordinator(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new EmptyStartupAssetProvider(),
            readiness,
            NullLogger<AppStartupCoordinator>.Instance,
            provider.GetRequiredService<ILocalDataOperationCoordinator>(),
            work,
            provider.GetRequiredService<IRequestCapturePort>(),
            provider.GetRequiredService<IOriginalLocalInstanceCapture>());

        try
        {
            var schemaFailure = await Assert.ThrowsAsync<SqliteException>(() => coordinator.InitializeAsync());
            Assert.NotEqual(0, schemaFailure.SqliteErrorCode);
            Assert.Empty(readiness.Markers); // Readiness ("database-ready"/"settings-ready") must never be published.
            Assert.Empty(readiness.ReadyDestinations);
            Assert.False(owner.Disposed); // Held producer / lease stays retained on failure.
            Assert.Equal(1, storage.Writes); // Key was NOT replaced/retried.
            Assert.Equal(0, storage.Removals); // Key was NOT deleted/reset.
            Assert.Equal(generatedKey, storage.StoredKey);
            Assert.Equal(
                ["get:db_encryption_key", "set:db_encryption_key", "get:db_encryption_key"],
                storage.Operations);

            // Re-discovering existing key observes the exact retained key without regenerating.
            var discovered = EncryptionKeyProvider.DiscoverExisting(storage);
            Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, discovered.State);
            Assert.Equal(generatedKey, discovered.GetExistingValue());
            Assert.Equal(1, storage.Writes);
        }
        finally
        {
            await work.CloseAsync();
            await work.RequestStop();
            capturedLease?.Dispose();
        }

        Assert.True(owner.Disposed);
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

    private sealed class RecordingLeaseAdmissionBinding : IProfileLeaseAdmissionBinding, IAdmittedProfileLeaseOwner
    {
        public int AcquireCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public string? LastLockPath { get; private set; }
        public bool Closed { get; private set; }

        public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string absolutePersistentLockPath)
        {
            AcquireCalls++;
            LastLockPath = absolutePersistentLockPath;
            return this;
        }

        public void CloseOnce()
        {
            CloseCalls++;
            Closed = true;
        }
    }

    private sealed class RecordingLease(List<string> events) : IProcessProfileLease
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            events.Add("lease-retired");
        }
    }

    private sealed class RecordingProtectedAdmission(RecordingLease lease)
        : IProtectedDatabaseProfileAdmission, IOriginalLocalInstanceCapture,
          IOriginalColdStartupCapture, IOriginalBaselineCapture, IAdmittedProfileLeaseOwner
    {
        private ISecureStorageService? _capturedStorage;
        private int _verificationCount;

        public LocalInstanceRole Role { get; init; } = LocalInstanceRole.Development;
        public StartupDisposition Disposition { get; init; } = StartupDisposition.NoPriorDataVerified;
        public List<string>? Events { get; init; }
        public int ThrowOnVerificationCall { get; init; }
        public Exception? VerificationFailure { get; init; }
        public int LeaseCalls { get; private set; }
        public string? LastLockPath { get; private set; }

        public IOriginalLocalInstanceCapture CaptureSelectedInstance()
        {
            Events?.Add("capture-instance");
            return this;
        }

        public IOriginalColdStartupCapture CaptureOriginalColdStartup()
        {
            Events?.Add("cold-startup");
            return this;
        }

        public ISecureStorageService CaptureOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance,
            IOriginalColdStartupCapture originalCold,
            Func<ISecureStorageService> createInertOriginalProvider)
        {
            Assert.Same(this, originalInstance);
            Assert.Same(this, originalCold);
            _capturedStorage = createInertOriginalProvider();
            Events?.Add("provider-captured");
            return _capturedStorage;
        }

        public void VerifyOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance,
            IOriginalColdStartupCapture originalCold,
            IOriginalBaselineCapture originalBaseline,
            ISecureStorageService originalStorage)
        {
            Assert.Same(this, originalInstance);
            Assert.Same(this, originalCold);
            Assert.Same(this, originalBaseline);
            Assert.Same(_capturedStorage, originalStorage);
            Events?.Add("verify-provider");
        }

        public Task<IOriginalBaselineCapture> CaptureColdExistingBaselineAsync()
        {
            Events?.Add("baseline-captured");
            return Task.FromResult<IOriginalBaselineCapture>(this);
        }

        public StartupDisposition ObserveStartupDisposition()
        {
            Events?.Add("disposition-observed");
            return Disposition;
        }

        public void VerifyBeforeMigratoryOpen()
        {
            _verificationCount++;
            Events?.Add("verify-before-open");
            if (ThrowOnVerificationCall > 0 && _verificationCount == ThrowOnVerificationCall && VerificationFailure is not null)
                throw VerificationFailure;
        }

        public void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance)
        {
            Assert.Same(this, originalInstance);
            Events?.Add("verify-current-access");
        }

        public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string absolutePersistentLockPath)
        {
            LeaseCalls++;
            LastLockPath = absolutePersistentLockPath;
            Events?.Add("lease-acquired");
            return this;
        }

        public void CloseOnce() => lease.Dispose();
    }

    private sealed class RecordingNewProfileStorage(List<string> events)
        : ISecureStorageService, IExistingSecureStorageDiscovery
    {
        private string? _key;

        public string? StoredKey => _key;
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public int Removals { get; private set; }
        public List<string> Operations { get; } = [];

        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
        {
            Operations.Add("discover:" + key);
            return Task.FromResult(_key is null
                ? SecureStorageDiscoveryResult.Absent()
                : SecureStorageDiscoveryResult.Existing(_key));
        }

        public Task<string?> GetAsync(string key)
        {
            Reads++;
            Operations.Add("get:" + key);
            events.Add("get:" + key);
            return Task.FromResult(_key);
        }

        public Task SetAsync(string key, string value)
        {
            Writes++;
            _key = value;
            Operations.Add("set:" + key);
            events.Add("set:" + key);
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key)
        {
            Removals++;
            Operations.Add("remove:" + key);
            events.Add("remove:" + key);
            var had = _key is not null;
            _key = null;
            return Task.FromResult(had);
        }
    }

    private sealed class RecordingReadinessReporter : IAppReadinessReporter
    {
        public List<string> Markers { get; } = [];
        public List<(string Operation, Exception Failure)> Failures { get; } = [];
        public List<string> ReadyDestinations { get; } = [];

        public void Mark(string milestone) => Markers.Add(milestone);

        public void ReportFailure(string operation, Exception exception) => Failures.Add((operation, exception));

        public void ReportReady(string destination) => ReadyDestinations.Add(destination);
    }

    private sealed class EmptyStartupAssetProvider : IStartupAssetProvider
    {
        public Stream OpenFinancialLiteracyManifest() => new MemoryStream();
    }
}
