using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class MobileStorageNamesTests
{
    [Theory]
    [InlineData(MobileStorageNames.InstalledIdentifier, LocalInstanceRole.Installed)]
    [InlineData(MobileStorageNames.DevelopmentIdentifier, LocalInstanceRole.Development)]
    public void MatchingOriginalHostRetainsExactIdentityAndKeychainService(
        string identifier, LocalInstanceRole expectedRole)
    {
        var names = MobileStorageNames.Bind(identifier, identifier);

        Assert.Equal(identifier, names.HostIdentifier);
        Assert.Equal(identifier, names.IosKeychainServiceName);
        Assert.Equal(expectedRole, names.ExpectedRole);
    }

    [Theory]
    [InlineData(MobileStorageNames.InstalledIdentifier, MobileStorageNames.DevelopmentIdentifier)]
    [InlineData(MobileStorageNames.DevelopmentIdentifier, MobileStorageNames.InstalledIdentifier)]
    [InlineData(MobileStorageNames.InstalledIdentifier, null)]
    [InlineData(MobileStorageNames.InstalledIdentifier, "")]
    [InlineData(MobileStorageNames.InstalledIdentifier, " com.kanakkupilla.kanakkupilla")]
    [InlineData(MobileStorageNames.InstalledIdentifier, "com.kanakkupilla.kanakkupilla ")]
    [InlineData(MobileStorageNames.InstalledIdentifier, "COM.kanakkupilla.kanakkupilla")]
    [InlineData(MobileStorageNames.InstalledIdentifier, "another.app")]
    [InlineData("another.app", "another.app")]
    public void MismatchedOrUnknownIdentityRefusesBeforeAStorageTupleExists(
        string declaredIdentifier, string? originalHostIdentifier)
        => Assert.Throws<MobileProfileConfigurationException>(
            () => MobileStorageNames.Bind(declaredIdentifier, originalHostIdentifier));

    [Fact]
    public void CapturedInstalledTupleCannotBecomeDevelopmentAfterBinding()
    {
        var mutableNativeIdentifier = MobileStorageNames.InstalledIdentifier;
        var original = MobileStorageNames.Bind(MobileStorageNames.InstalledIdentifier, mutableNativeIdentifier);
        mutableNativeIdentifier = MobileStorageNames.DevelopmentIdentifier;

        Assert.Equal(MobileStorageNames.InstalledIdentifier, original.HostIdentifier);
        Assert.Equal(MobileStorageNames.InstalledIdentifier, original.IosKeychainServiceName);
        Assert.Equal(LocalInstanceRole.Installed, original.ExpectedRole);
        Assert.Throws<MobileProfileConfigurationException>(() =>
            MobileStorageNames.Bind(MobileStorageNames.InstalledIdentifier, mutableNativeIdentifier));
    }
}
