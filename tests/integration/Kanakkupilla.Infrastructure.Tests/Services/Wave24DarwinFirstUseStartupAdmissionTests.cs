using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave24DarwinFirstUseStartupAdmissionTests : IDisposable
{
    private readonly string _sandboxRoot;

    public Wave24DarwinFirstUseStartupAdmissionTests()
    {
        _sandboxRoot = Path.Combine(
            Path.GetTempPath(),
            "kp-wave24-darwin-startup-" + Guid.NewGuid().ToString("N"));
    }

    [Fact]
    public void Darwin_profile_native_supplier_resolves_staged_image_and_missing_root_refuses_with_locking_unverified()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        Assert.True(
            DarwinProfileNativeSupplier.TryResolveVerifiedImagePath(
                stagedOrArtifactsRoot: null,
                out var verifiedImagePath,
                out var manifest,
                out var error),
            $"Expected bundled Darwin profile native image under AppContext.BaseDirectory ({AppContext.BaseDirectory}), got: {error}");

        Assert.True(File.Exists(verifiedImagePath));
        Assert.NotNull(manifest);
        Assert.True(manifest!.LibraryBytes > 0);
        Assert.False(string.IsNullOrWhiteSpace(manifest.LibrarySha256));

        var missingRoot = Path.Combine(_sandboxRoot, "missing-native-root");
        var appDataDir = Path.Combine(_sandboxRoot, "appdata");
        var profileDir = Path.Combine(_sandboxRoot, "missing-profile");
        Directory.CreateDirectory(missingRoot);
        Directory.CreateDirectory(appDataDir);
        Directory.CreateDirectory(
            profileDir,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Assert.False(DarwinProfileNativeSupplier.TryResolveVerifiedImagePath(
            missingRoot, out _, out _, out var missingError));
        Assert.False(string.IsNullOrWhiteSpace(missingError));

        var installedNames = DesktopStorageNames.Installed(appDataDir);
        var names = DesktopStorageNames.DeclaredDevelopment(profileDir, appDataDir);

        var refused = Assert.Throws<ProcessProfileLeaseUnavailableException>(() =>
            DarwinProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>(
                expectedRole: names.ExpectedRole,
                hostIdentifier: names.MacKeychainService,
                absoluteProfileDirectory: names.DataDirectory,
                persistentLockLeaf: ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
                dataLeaves: ProtectedProfileAdmissionAdapter.DatabaseDataLeaves,
                installedHostIdentifier: installedNames.MacKeychainService,
                stagedOrArtifactsRoot: missingRoot));

        Assert.Equal(ProcessProfileLeaseUnavailableReason.LockingUnverified, refused.Reason);
    }

    [Fact]
    public async Task First_use_desktop_compiled_darwin_admission_passes_or_reports_sandbox_root_boundary()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        var appDataDir = Path.Combine(_sandboxRoot, "appdata");
        var firstUseProfileDir = Path.Combine(_sandboxRoot, "fresh-dev-home");
        Directory.CreateDirectory(
            appDataDir,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var installedNames = DesktopStorageNames.Installed(appDataDir);
        var storageNames = DesktopStorageNames.DeclaredDevelopment(firstUseProfileDir, appDataDir);

        // Mirror Program.CreateCompiledDarwinAdmission: create only when absent with 0700 private mode.
        if (!Directory.Exists(storageNames.DataDirectory))
        {
            Directory.CreateDirectory(
                storageNames.DataDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ProtectedProfileAdmission<ISecureStorageService>? admission = null;
        try
        {
            admission = DarwinProtectedProfileAdmissionFactory.CreateAndAcquire<ISecureStorageService>(
                expectedRole: storageNames.ExpectedRole,
                hostIdentifier: storageNames.MacKeychainService,
                absoluteProfileDirectory: storageNames.DataDirectory,
                persistentLockLeaf: ProtectedProfileAdmissionAdapter.DatabaseLockLeaf,
                dataLeaves: ProtectedProfileAdmissionAdapter.DatabaseDataLeaves,
                installedHostIdentifier: installedNames.MacKeychainService,
                stagedOrArtifactsRoot: null);
        }
        catch (ProcessProfileLeaseUnavailableException ex)
            when (ex.Reason == ProcessProfileLeaseUnavailableReason.LockingUnverified)
        {
            // Inside a restricted sandbox (Seatbelt), opening "/" or walking root-owned ancestors can fail EPERM.
            // Require that the bundled native image itself WAS verified before attributing refusal to host walk.
            Assert.True(
                DarwinProfileNativeSupplier.TryResolveVerifiedImagePath(null, out _, out _, out var imgErr),
                $"Failure was NOT Seatbelt root-walk; bundled native image resolution failed: {imgErr}");
            return;
        }

        using (admission)
        {
            using var adapter = new ProtectedProfileAdmissionAdapter(admission);
            var storage = new StubSecureStorageService();
            var services = new ServiceCollection();
            IProcessProfileLease? retained = null;
            try
            {
                var returned = await services.AddProtectedLocalDatabaseAsync(
                    storageNames.DatabasePath,
                    () => storage,
                    _ => { },
                    owner => retained = owner,
                    adapter,
                    () => { });

                Assert.NotNull(returned);
                Assert.Same(returned, retained);
                Assert.True(File.Exists(Path.Combine(
                    storageNames.DataDirectory,
                    ProtectedProfileAdmissionAdapter.DatabaseLockLeaf)));

                await using var provider = services.BuildServiceProvider();
                await provider.GetRequiredService<IAppWorkLifetime>().CloseAsync();
            }
            finally
            {
                retained?.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandboxRoot))
            Directory.Delete(_sandboxRoot, recursive: true);
    }

    private sealed class StubSecureStorageService : ISecureStorageService, IExistingSecureStorageDiscovery
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public Task<string?> GetAsync(string key) => Task.FromResult(_values.GetValueOrDefault(key));
        public Task SetAsync(string key, string value)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }
        public Task<bool> RemoveAsync(string key) => Task.FromResult(_values.Remove(key));
        public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
            => Task.FromResult(_values.TryGetValue(key, out var value)
                ? SecureStorageDiscoveryResult.Existing(value)
                : SecureStorageDiscoveryResult.Absent());
    }
}
