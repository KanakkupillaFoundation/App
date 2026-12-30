using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class RationaleGatedUserFileServiceTests
{
    [Fact]
    public async Task CancelingExplanation_DoesNotOpenNativePicker()
    {
        var nativeFiles = new RecordingFileService();
        var rationale = CreateRationale();
        var service = new RationaleGatedUserFileService(nativeFiles, rationale);

        var operation = service.OpenFileAsync(Request(UserFilePurpose.StatementImport));
        Assert.Equal(NativeAccessPurpose.StatementImport, rationale.CurrentPurpose);

        rationale.CancelCommand.Execute(null);

        Assert.Null(await operation);
        Assert.Equal(0, nativeFiles.OpenCalls);
        Assert.Equal(0, nativeFiles.SaveCalls);
    }

    [Fact]
    public async Task ContinuingExplanation_DelegatesExactRequestOnce()
    {
        var nativeFiles = new RecordingFileService();
        var rationale = CreateRationale();
        var service = new RationaleGatedUserFileService(nativeFiles, rationale);
        var request = Request(UserFilePurpose.PersonalDataExport);

        var operation = service.SaveFileAsync(request);
        Assert.Equal(NativeAccessPurpose.PersonalDataExport, rationale.CurrentPurpose);
        rationale.ContinueCommand.Execute(null);

        Assert.Null(await operation);
        Assert.Equal(1, nativeFiles.SaveCalls);
        Assert.Same(request, nativeFiles.LastRequest);
    }

    [Fact]
    public async Task AcceptedPurpose_DoesNotRepeatExplanationWithinSession()
    {
        var nativeFiles = new RecordingFileService();
        var rationale = CreateRationale();
        var service = new RationaleGatedUserFileService(nativeFiles, rationale);
        var request = Request(UserFilePurpose.ReportExport);
        var first = service.SaveFileAsync(request);
        rationale.ContinueCommand.Execute(null);
        await first;

        await service.SaveFileAsync(request);

        Assert.False(rationale.IsVisible);
        Assert.Equal(2, nativeFiles.SaveCalls);
    }

    private static UserFilePickerRequest Request(UserFilePurpose purpose) => new(
        "Choose file",
        "test.dat",
        "Test file",
        "dat",
        "application/octet-stream",
        "public.data",
        purpose);

    private static NativeAccessRationaleState CreateRationale()
        => new(new FallbackLocalizationService());

    private sealed class RecordingFileService : IUserFileService
    {
        public int SaveCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public UserFilePickerRequest? LastRequest { get; private set; }

        public Task<IUserFile?> SaveFileAsync(
            UserFilePickerRequest request,
            CancellationToken ct = default)
        {
            SaveCalls++;
            LastRequest = request;
            return Task.FromResult<IUserFile?>(null);
        }

        public Task<IUserFile?> OpenFileAsync(
            UserFilePickerRequest request,
            CancellationToken ct = default)
        {
            OpenCalls++;
            LastRequest = request;
            return Task.FromResult<IUserFile?>(null);
        }
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
