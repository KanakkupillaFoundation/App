using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class NativeSecureStoragePolicyTests
{
    [Fact]
    public void Android_primary_storage_uses_a_versioned_authenticated_keystore_envelope()
    {
        var source = Read("src/Kanakkupilla.Platform.Android/Services/AndroidSecureStorageService.cs");

        Assert.Contains("AES/GCM/NoPadding", source, StringComparison.Ordinal);
        Assert.Contains("kanakkupilla.secure-storage.wrap.v1", source, StringComparison.Ordinal);
        Assert.Contains("KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt", source, StringComparison.Ordinal);
        Assert.Contains("SetRandomizedEncryptionRequired(true)", source, StringComparison.Ordinal);
        Assert.Contains(
            "key = GetOrCreateWrappingKey(currentEvidence, requireOriginal);",
            source,
            StringComparison.Ordinal);
        Assert.Contains("cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);", source, StringComparison.Ordinal);
        Assert.Contains("nonce = cipher.GetIV()", source, StringComparison.Ordinal);
        Assert.Contains("GetExistingWrappingKey()", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EncryptedSharedPreferences", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Android_legacy_discovery_does_not_generate_provider_keys_or_write_legacy_values()
    {
        var source = Read("src/Kanakkupilla.Platform.Android/Services/LegacyEncryptedPreferencesMigrator.cs");

        Assert.DoesNotContain("EncryptedSharedPreferences.Create", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MasterKey.Builder", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AndroidKeysetManager", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PutString", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Apple_storage_is_fail_closed_and_device_only_while_unlocked()
    {
        var source = Read("src/Kanakkupilla.Platform.iOS/Services/IosSecureStorageService.cs");

        Assert.Contains("SecAccessible.WhenUnlockedThisDeviceOnly", source, StringComparison.Ordinal);
        Assert.Contains("SecKeyChain.Update", source, StringComparison.Ordinal);
        Assert.Contains("SecStatusCode.ItemNotFound", source, StringComparison.Ordinal);
        Assert.Contains("EnsureSuccess(status, \"query\")", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SecAccessible.AfterFirstUnlock", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Secure Enclave", source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Desktop_storage_uses_native_macos_keychain_and_windows_dpapi()
    {
        var factory = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/DesktopSecureStorageFactory.cs");
        var adapter = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/InnvtDesktopSecureStorageAdapter.cs");
        var macOs = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/MacOS/MacOsKeychainSecureStorageService.cs");
        var windows = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/Windows/WindowsDpapiSecureStorageService.cs");

        Assert.Contains("OperatingSystem.IsMacOS()", factory, StringComparison.Ordinal);
        Assert.Contains("OperatingSystem.IsWindows()", factory, StringComparison.Ordinal);
        Assert.Contains("InnvtDesktopSecureStorageAdapter", factory, StringComparison.Ordinal);
        Assert.Contains("InnvtSecureStorage.Create", adapter, StringComparison.Ordinal);
        Assert.Contains("secrets.v1.enc", adapter, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Delete", adapter, StringComparison.Ordinal);
        Assert.DoesNotContain("Directory.Delete", adapter, StringComparison.Ordinal);

        Assert.DoesNotContain("SecKeychainFindGenericPassword", macOs, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainAddGenericPassword", macOs, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainItemModifyAttributesAndData", macOs, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainItemDelete", macOs, StringComparison.Ordinal);
        Assert.Contains("kSecUseDataProtectionKeychain", macOs, StringComparison.Ordinal);
        Assert.Contains("SecItemCopyMatching", macOs, StringComparison.Ordinal);
        Assert.Contains("SecItemAdd", macOs, StringComparison.Ordinal);
        Assert.Contains("SecItemDelete", macOs, StringComparison.Ordinal);
        Assert.Contains("SecCodeCopySelf", macOs, StringComparison.Ordinal);
        Assert.Contains("SecCodeCopySigningInformation", macOs, StringComparison.Ordinal);
        Assert.Contains("LocalAdHocKeyCustody0600", macOs, StringComparison.Ordinal);
        Assert.Contains("AppleDataProtectionKeychain", macOs, StringComparison.Ordinal);
        Assert.DoesNotContain("File.WriteAllText", macOs, StringComparison.Ordinal);

        Assert.Contains("CryptProtectData", windows, StringComparison.Ordinal);
        Assert.Contains("CryptUnprotectData", windows, StringComparison.Ordinal);
        Assert.Contains("CryptProtectUiForbidden", windows, StringComparison.Ordinal);
        Assert.Contains("File.Move(temporaryPath, _path, true)", windows, StringComparison.Ordinal);
        Assert.False(File.Exists(FullPath(
            "src/Kanakkupilla.Platform.Desktop/Services/DesktopSecureStorageService.cs")));
    }

    [Fact]
    public void Macos_application_name_and_bundle_metadata_never_default_to_avalonia_application()
    {
        var appAxaml = Read("src/Kanakkupilla.UI/App.axaml");
        var appCode = Read("src/Kanakkupilla.UI/App.axaml.cs");
        var program = Read("src/Kanakkupilla.Platform.Desktop/Program.cs");
        var buildProps = Read("Directory.Build.props");
        var info = XDocument.Load(FullPath("packaging/macos/Info.plist"));

        Assert.Contains("Name=\"Kanakkupilla\"", appAxaml, StringComparison.Ordinal);
        Assert.Contains("Name = \"Kanakkupilla\"", appCode, StringComparison.Ordinal);
        Assert.Contains("InnvtDesktopBootstrap.Build<App>", program, StringComparison.Ordinal);
        Assert.Contains("CreateDesktopIdentity", program, StringComparison.Ordinal);
        Assert.Contains("<InnvtApplicationDisplayName>Kanakkupilla</InnvtApplicationDisplayName>", buildProps, StringComparison.Ordinal);
        Assert.Contains("<InnvtEnforceAppIdentity>true</InnvtEnforceAppIdentity>", buildProps, StringComparison.Ordinal);
        Assert.Equal("Kanakkupilla", PlistValue(info, "CFBundleName"));
        Assert.Equal("Kanakkupilla", PlistValue(info, "CFBundleDisplayName"));
    }

    private static string PlistValue(XDocument document, string key)
    {
        var keyElement = document.Descendants("key").Single(element => element.Value == key);
        return keyElement.ElementsAfterSelf().First().Value;
    }

    [Fact]
    public void Android_excludes_all_app_storage_from_cloud_backup_and_device_transfer()
    {
        var manifest = XDocument.Load(FullPath(
            "src/Kanakkupilla.Platform.Android/Properties/AndroidManifest.xml"));
        XNamespace android = "http://schemas.android.com/apk/res/android";
        var application = Assert.Single(manifest.Descendants("application"));

        Assert.Equal("false", application.Attribute(android + "allowBackup")?.Value);
        Assert.Equal("false", application.Attribute(android + "fullBackupContent")?.Value);
        Assert.Equal(
            "@xml/data_extraction_rules",
            application.Attribute(android + "dataExtractionRules")?.Value);

        var rules = XDocument.Load(FullPath(
            "src/Kanakkupilla.Platform.Android/Resources/xml/data_extraction_rules.xml"));
        var expectedDomains = new HashSet<string>(StringComparer.Ordinal)
        {
            "root",
            "file",
            "database",
            "sharedpref",
            "external",
            "device_root",
            "device_file",
            "device_database",
            "device_sharedpref",
        };

        foreach (var sectionName in new[] { "cloud-backup", "device-transfer" })
        {
            var section = Assert.Single(rules.Descendants(sectionName));
            var excludedDomains = section.Elements("exclude")
                .Where(element => element.Attribute("path")?.Value == ".")
                .Select(element => element.Attribute("domain")?.Value)
                .OfType<string>()
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(expectedDomains.SetEquals(excludedDomains));
        }
    }

    [Fact]
    public void Legacy_macos_keychain_migration_is_read_only_and_explicitly_user_initiated()
    {
        var migrator = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/MacOS/MacOsLegacyLoginKeychainMigrator.cs");
        var factory = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/DesktopSecureStorageFactory.cs");
        var registration = Read(
            "src/Kanakkupilla.Infrastructure/Services/ProtectedLocalDatabaseRegistration.cs");
        var macOsStorage = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/MacOS/MacOsKeychainSecureStorageService.cs");
        var recoveryCoordinator = Read(
            "src/Kanakkupilla.Platform.Desktop/Services/Startup/DesktopDatabaseRecoveryCoordinator.cs");
        var refusalView = Read(
            "src/Kanakkupilla.UI/Features/Startup/LocalStartupRefusalView.axaml.cs");
        var recoveryHandlers = Read(
            "src/Kanakkupilla.UI/Features/Startup/StartupDatabaseRecoveryHandlers.cs");

        Assert.Contains("SecKeychainFindGenericPassword", migrator, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainAddGenericPassword", migrator, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainItemModifyAttributesAndData", migrator, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKeychainItemDelete", migrator, StringComparison.Ordinal);

        Assert.DoesNotContain(
            "MacOsLegacyLoginKeychainMigrator",
            factory,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "MacOsLegacyLoginKeychainMigrator",
            registration,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "MacOsLegacyLoginKeychainMigrator",
            macOsStorage,
            StringComparison.Ordinal);

        Assert.False(File.Exists(FullPath(
            "src/Kanakkupilla.Platform.Desktop/Services/Startup/DesktopDatabaseArchiveHelper.cs")));
        foreach (var source in new[] { recoveryCoordinator, refusalView, recoveryHandlers })
        {
            Assert.DoesNotContain("ArchivedProfiles", source, StringComparison.Ordinal);
            Assert.DoesNotContain("ArchiveAndStartFresh", source, StringComparison.Ordinal);
            Assert.DoesNotContain("ArchiveAndResetAsync", source, StringComparison.Ordinal);
            Assert.DoesNotContain("ProfileArchiveCoordinator", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Shared_contract_does_not_overstate_platform_hardware_protection()
    {
        var source = Read("src/Kanakkupilla.Application/Interfaces/Platform/ISecureStorageService.cs");

        Assert.DoesNotContain("never leaves the hardware-backed", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hardware protection varies by device", source, StringComparison.OrdinalIgnoreCase);
    }

    private static string Read(string relativePath)
        => RepositoryFiles.Read(relativePath);

    private static string FullPath(string relativePath)
        => RepositoryFiles.FullPath(relativePath);
}
