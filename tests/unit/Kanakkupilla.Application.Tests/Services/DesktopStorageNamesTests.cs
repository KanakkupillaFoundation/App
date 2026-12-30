using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Platform.Desktop.Services.Startup;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class DesktopStorageNamesTests
{
    private static string Root => Path.Combine(
        Path.GetPathRoot(Environment.CurrentDirectory)!, "kanakkupilla-profile-policy");
    private static string AppData => Path.Combine(Root, "appdata");

    [Fact]
    public void InstalledNames_RetainExistingDatabaseAndProtectedStorageIdentity()
    {
        var names = DesktopStorageNames.Installed(AppData);
        var home = Path.Combine(AppData, "Kanakkupilla");

        Assert.Equal(home, names.DataDirectory);
        Assert.Equal(LocalInstanceRole.Installed, names.ExpectedRole);
        Assert.Equal(Path.Combine(home, "kanakkupilla.db"), names.DatabasePath);
        Assert.Equal("com.kanakkupilla.desktop", names.MacKeychainService);
        Assert.Equal(Path.Combine(home, "secure-storage.v1.json"), names.WindowsProtectedStoragePath);
        Assert.Equal("Kanakkupilla desktop secure storage v1", names.WindowsEntropyName);
        Assert.Equal(Path.Combine(home, "secure-storage.json"), names.LegacyStoragePath);
    }

    [Fact]
    public void DeclaredDevelopment_SameNormalizedHomeRetainsNamesAcrossLaunches()
    {
        var home = Path.Combine(Root, "development", "first");
        var first = DesktopStorageNames.DeclaredDevelopment(home, AppData);
        var second = DesktopStorageNames.DeclaredDevelopment(home + Path.DirectorySeparatorChar, AppData);

        Assert.Equal(first.DataDirectory, second.DataDirectory);
        Assert.Equal(LocalInstanceRole.Development, first.ExpectedRole);
        Assert.Equal(first.ExpectedRole, second.ExpectedRole);
        Assert.Equal(first.DatabasePath, second.DatabasePath);
        Assert.Equal(first.MacKeychainService, second.MacKeychainService);
        Assert.Equal(first.WindowsProtectedStoragePath, second.WindowsProtectedStoragePath);
        Assert.Equal(first.WindowsEntropyName, second.WindowsEntropyName);
        Assert.Null(first.LegacyStoragePath);
        Assert.Null(second.LegacyStoragePath);
    }

    [Fact]
    public void DeclaredDevelopment_DifferentHomesSeparateDatabaseAndProtectedStorageNames()
    {
        var installed = DesktopStorageNames.Installed(AppData);
        var first = DesktopStorageNames.DeclaredDevelopment(Path.Combine(Root, "development", "first"), AppData);
        var second = DesktopStorageNames.DeclaredDevelopment(Path.Combine(Root, "development", "second"), AppData);

        Assert.NotEqual(installed.DatabasePath, first.DatabasePath);
        Assert.Equal(LocalInstanceRole.Installed, installed.ExpectedRole);
        Assert.Equal(LocalInstanceRole.Development, first.ExpectedRole);
        Assert.Equal(LocalInstanceRole.Development, second.ExpectedRole);
        Assert.NotEqual(installed.MacKeychainService, first.MacKeychainService);
        Assert.NotEqual(installed.WindowsProtectedStoragePath, first.WindowsProtectedStoragePath);
        Assert.NotEqual(installed.WindowsEntropyName, first.WindowsEntropyName);
        Assert.NotEqual(first.DatabasePath, second.DatabasePath);
        Assert.NotEqual(first.MacKeychainService, second.MacKeychainService);
        Assert.NotEqual(first.WindowsProtectedStoragePath, second.WindowsProtectedStoragePath);
        Assert.NotEqual(first.WindowsEntropyName, second.WindowsEntropyName);
        Assert.Null(first.LegacyStoragePath);
        Assert.Null(second.LegacyStoragePath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("relative-development-home")]
    public void DeclaredDevelopment_MissingOrRelativeHomeRefuses(string? home)
        => Assert.Throws<DesktopProfileConfigurationException>(
            () => DesktopStorageNames.DeclaredDevelopment(home, AppData));

    [Fact]
    public void DeclaredDevelopment_InstalledEqualNestedAndAncestorHomesRefuse()
    {
        var installed = DesktopStorageNames.Installed(AppData).DataDirectory;
        foreach (var home in new[] { installed, Path.Combine(installed, "development"), AppData })
            Assert.Throws<DesktopProfileConfigurationException>(
                () => DesktopStorageNames.DeclaredDevelopment(home, AppData));
    }

    [Fact]
    public void DeclaredDevelopment_InstalledPrefixSiblingRemainsDistinct()
    {
        var sibling = Path.Combine(AppData, "Kanakkupilla.Development");
        var names = DesktopStorageNames.DeclaredDevelopment(sibling, AppData);

        Assert.Equal(sibling, names.DataDirectory);
        Assert.Null(names.LegacyStoragePath);
    }

    [Fact]
    public void DeclaredDevelopment_AmbiguousWhitespaceDoesNotChangeTheConfiguredHome()
        => Assert.Throws<DesktopProfileConfigurationException>(
            () => DesktopStorageNames.DeclaredDevelopment(" " + Path.Combine(Root, "development"), AppData));

    [Fact]
    public void DeclaredDevelopment_DotSegmentsNormalizeToTheSameNames()
    {
        var home = Path.Combine(Root, "development", "first");
        var first = DesktopStorageNames.DeclaredDevelopment(home, AppData);
        var second = DesktopStorageNames.DeclaredDevelopment(
            Path.Combine(home, "..", "first"), AppData);

        Assert.Equal(first.DatabasePath, second.DatabasePath);
        Assert.Equal(first.MacKeychainService, second.MacKeychainService);
        Assert.Equal(first.WindowsEntropyName, second.WindowsEntropyName);
    }

    [Fact]
    public void DeclaredDevelopment_WindowsCaseVariantRetainsNames()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var home = Path.Combine(Root, "development", "first");
        var first = DesktopStorageNames.DeclaredDevelopment(home, AppData);
        var second = DesktopStorageNames.DeclaredDevelopment(home.ToUpperInvariant(), AppData);

        Assert.Equal(first.DatabasePath, second.DatabasePath, ignoreCase: true);
        Assert.Equal(first.MacKeychainService, second.MacKeychainService);
        Assert.Equal(first.WindowsEntropyName, second.WindowsEntropyName);
    }
    [Fact]
    public void ActualManagedProviderGate_BorrowRetainsSamePrimitiveAndRefusesReplacement()
    {
        var provider = new object();
        var gate = new OriginalMacKeychainProviderGate(provider);
        var borrow = gate.CaptureOriginalBorrowOnce(provider);

        Assert.Same(provider, borrow.OriginalProvider);
        Assert.Same(borrow, borrow.OriginalGateLoan);
        Assert.Same(borrow.OriginalGate, borrow.OriginalGate);
        borrow.RequireOriginalProvider(provider);
        Assert.Throws<InvalidOperationException>(() => borrow.RequireOriginalProvider(new object()));
        Assert.Throws<InvalidOperationException>(() => gate.CaptureOriginalBorrowOnce(provider));
    }

    [Fact]
    public void ActualManagedProviderGate_CommonHeldPrimitiveRefusesBeforeBodyAndReturnsNoFakeSuccess()
    {
        var provider = new object();
        var gate = new OriginalMacKeychainProviderGate(provider);
        var borrow = gate.CaptureOriginalBorrowOnce(provider);
        var entered = 0;
        Assert.True(borrow.OriginalGate.Wait(0));
        try
        {
            Assert.Throws<ProtectedStorageUnavailableException>(() =>
                gate.RunSynchronousCall(provider, () => ++entered));
            Assert.Equal(0, entered);
        }
        finally { borrow.OriginalGate.Release(); }

        Assert.Equal(1, gate.RunSynchronousCall(provider, () => ++entered));
    }

    [Fact]
    public void ActualManagedProviderGate_BodyFailureReturnsPrimitiveAndPreservesRawFailure()
    {
        var provider = new object();
        var gate = new OriginalMacKeychainProviderGate(provider);
        var failure = new InvalidOperationException("actual managed body failure");

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            gate.RunSynchronousCall<int>(provider, () => throw failure)));
        Assert.Equal(7, gate.RunSynchronousCall(provider, () => 7));
    }

    [Fact]
    public void ActualManagedProviderGate_RecursiveRawCallHasNoThreadBasedAdmission()
    {
        var provider = new object();
        var gate = new OriginalMacKeychainProviderGate(provider);
        var nestedEntered = false;

        Assert.Equal(7, gate.RunSynchronousCall(provider, () =>
        {
            Assert.Throws<ProtectedStorageUnavailableException>(() =>
                gate.RunSynchronousCall(provider, () => nestedEntered = true));
            return 7;
        }));
        Assert.False(nestedEntered);
        Assert.Equal(8, gate.RunSynchronousCall(provider, () => 8));
    }

    [Fact]
    public async Task ActualManagedProviderGate_OrdinaryConcurrentBodiesRemainSerialized()
    {
        var provider = new object();
        var gate = new OriginalMacKeychainProviderGate(provider);
        using var firstEntered = new ManualResetEventSlim();
        using var releaseFirst = new ManualResetEventSlim();
        using var secondAttempted = new ManualResetEventSlim();
        using var secondReturned = new ManualResetEventSlim();
        var secondBodyEntered = false;
        var first = Task.Run(() => gate.RunSynchronousCall(provider, () =>
        {
            firstEntered.Set();
            if (!releaseFirst.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("The actual first managed call was not released.");
            return 1;
        }));
        Task<int>? second = null;
        try
        {
            Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));
            second = Task.Run(() =>
            {
                secondAttempted.Set();
                try { return gate.RunSynchronousCall(provider, () => { secondBodyEntered = true; return 2; }); }
                finally { secondReturned.Set(); }
            });
            Assert.True(secondAttempted.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(secondReturned.Wait(TimeSpan.FromMilliseconds(100)));
            Assert.False(secondBodyEntered);
        }
        finally
        {
            releaseFirst.Set();
            if (second is not null) await Task.WhenAll(first, second);
            else await first;
        }
        Assert.Equal(1, await first);
        Assert.NotNull(second);
        Assert.Equal(2, await second);
        Assert.True(secondBodyEntered);
    }

}
