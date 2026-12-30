using System.Xml.Linq;

namespace Kanakkupilla.Architecture.Tests;

public sealed class PermissionRationalePolicyTests
{
    [Fact]
    public void Shared_root_owns_one_accessible_cancelable_native_access_explanation()
    {
        var app = RepositoryFiles.Read("src/Kanakkupilla.UI/App.axaml.cs");
        var mainView = RepositoryFiles.Read("src/Kanakkupilla.UI/Views/MainView.axaml");
        var mainViewCode = RepositoryFiles.Read("src/Kanakkupilla.UI/Views/MainView.axaml.cs");
        var state = RepositoryFiles.Read(
            "src/Kanakkupilla.UI/Services/NativeAccessRationaleState.cs");

        Assert.Contains("AddSingleton<INativeAccessRationaleState, NativeAccessRationaleState>()", app, StringComparison.Ordinal);
        Assert.Contains("NativeAccessRationale.IsVisible", mainView, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"{Binding NativeAccessRationale.Title}\"", mainView, StringComparison.Ordinal);
        Assert.Contains("NativeAccessRationale.CancelCommand", mainView, StringComparison.Ordinal);
        Assert.Contains("NativeAccessRationale.ContinueCommand", mainView, StringComparison.Ordinal);
        Assert.Contains("_nativeAccessRationale?.TryCancel()", mainViewCode, StringComparison.Ordinal);
        Assert.Contains("Another native-access explanation is already active", state, StringComparison.Ordinal);
        Assert.Contains("_acknowledged", state, StringComparison.Ordinal);
    }

    [Fact]
    public void Native_file_access_is_decorated_once_and_every_workflow_declares_its_purpose()
    {
        var app = RepositoryFiles.Read("src/Kanakkupilla.UI/App.axaml.cs");
        var settings = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Settings/SettingsViewModel.cs");
        var reports = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Reports/ReportsViewModel.cs");
        var import = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Statements/StatementImportViewModel.cs");
        var decorator = RepositoryFiles.Read(
            "src/Kanakkupilla.UI/Services/RationaleGatedUserFileService.cs");

        Assert.Contains("RationaleGatedUserFileService", app, StringComparison.Ordinal);
        Assert.Contains("_rationale.RequestAsync", decorator, StringComparison.Ordinal);
        Assert.Contains("UserFilePurpose.BackupSave", settings, StringComparison.Ordinal);
        Assert.Contains("UserFilePurpose.BackupRestore", settings, StringComparison.Ordinal);
        Assert.Contains("UserFilePurpose.PersonalDataExport", settings, StringComparison.Ordinal);
        Assert.Contains("UserFilePurpose.ReportExport", reports, StringComparison.Ordinal);
        Assert.Contains("UserFilePurpose.StatementImport", import, StringComparison.Ordinal);
    }

    [Fact]
    public void Hosts_declare_no_unused_camera_photo_audio_location_or_broad_storage_permission()
    {
        var manifest = RepositoryFiles.LoadXml(
            "src/Kanakkupilla.Platform.Android/Properties/AndroidManifest.xml");
        XNamespace android = "http://schemas.android.com/apk/res/android";
        var permissions = manifest
            .Descendants("uses-permission")
            .Select(element => (string?)element.Attribute(android + "name"))
            .Where(name => name is not null)
            .ToArray();
        string[] prohibitedAndroid =
        [
            "android.permission.CAMERA",
            "android.permission.RECORD_AUDIO",
            "android.permission.ACCESS_COARSE_LOCATION",
            "android.permission.ACCESS_FINE_LOCATION",
            "android.permission.ACCESS_BACKGROUND_LOCATION",
            "android.permission.READ_MEDIA_IMAGES",
            "android.permission.READ_MEDIA_VIDEO",
            "android.permission.READ_EXTERNAL_STORAGE",
            "android.permission.WRITE_EXTERNAL_STORAGE",
        ];

        Assert.Empty(permissions.Intersect(prohibitedAndroid, StringComparer.Ordinal));

        var appleInfo = RepositoryFiles.Read("src/Kanakkupilla.Platform.iOS/Info.plist");
        Assert.DoesNotContain("NSCameraUsageDescription", appleInfo, StringComparison.Ordinal);
        Assert.DoesNotContain("NSPhotoLibraryUsageDescription", appleInfo, StringComparison.Ordinal);
        Assert.DoesNotContain("NSMicrophoneUsageDescription", appleInfo, StringComparison.Ordinal);
        Assert.DoesNotContain("NSLocation", appleInfo, StringComparison.Ordinal);
    }

    [Fact]
    public void App_startup_never_requests_native_authorization()
    {
        var app = RepositoryFiles.Read("src/Kanakkupilla.UI/App.axaml.cs");
        var startup = RepositoryFiles.Read("src/Kanakkupilla.UI/Services/AppStartupCoordinator.cs");
        var settings = RepositoryFiles.Read("src/Kanakkupilla.UI/Features/Settings/SettingsViewModel.cs");

        Assert.DoesNotContain("RequestAuthorizationAsync", app, StringComparison.Ordinal);
        Assert.DoesNotContain("RequestAuthorizationAsync", startup, StringComparison.Ordinal);
        Assert.Contains("ToggleNotificationsAsync", settings, StringComparison.Ordinal);
        Assert.Contains("NativeAccessPurpose.LocalNotifications", settings, StringComparison.Ordinal);
    }
}
