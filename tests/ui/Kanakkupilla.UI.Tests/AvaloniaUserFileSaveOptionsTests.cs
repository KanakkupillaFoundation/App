using Avalonia.Platform.Storage;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class AvaloniaUserFileSaveOptionsTests
{
    [Theory]
    [InlineData("report.csv", "csv", true, null, "report.csv")]
    [InlineData("report.pdf", "pdf", true, null, "report.pdf")]
    [InlineData("report.xlsx", "xlsx", true, null, "report.xlsx")]
    [InlineData("backup.kpbackup", "kpbackup", true, null, "backup.kpbackup")]
    [InlineData("personal-data.json", "json", true, null, "personal-data.json")]
    [InlineData("report.CSV", "csv", true, null, "report.CSV")]
    [InlineData("report.csv", ".csv", true, null, "report.csv")]
    [InlineData("report", "csv", true, "csv", "report.csv")]
    [InlineData("report.phase1", "csv", true, "csv", "report.phase1.csv")]
    [InlineData("report.csv", "csv", false, "csv", "report.csv")]
    [InlineData("report.csv", ".csv", false, ".csv", "report.csv")]
    public async Task NativeSaveOptions_AvoidAndroidDuplicateSuffixAndRetainOtherProviderDefaults(
        string suggestedName,
        string extension,
        bool appendsUnconditionally,
        string? expectedDefaultExtension,
        string expectedNativeName)
    {
        FilePickerSaveOptions? captured = null;
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, arguments) => method.Name switch
        {
            "get_CanSave" => true,
            nameof(IStorageProvider.SaveFilePickerAsync) => CaptureOptions(arguments),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<IStorageFile?> CaptureOptions(object?[]? arguments)
        {
            captured = Assert.IsType<FilePickerSaveOptions>(Assert.Single(arguments!));
            return Task.FromResult<IStorageFile?>(null);
        }
        var request = new UserFilePickerRequest(
            "Save audit document", suggestedName, "Audit document", extension,
            "application/vnd.kanakkupilla.audit", "public.data");
        var service = new AvaloniaUserFileService(() => provider, appendsUnconditionally);

        var selected = await service.SaveFileAsync(request);

        Assert.Null(selected);
        Assert.NotNull(captured);
        Assert.Equal(suggestedName, captured.SuggestedFileName);
        Assert.Equal(expectedDefaultExtension, captured.DefaultExtension);
        Assert.True(captured.ShowOverwritePrompt);
        var type = Assert.Single(captured.FileTypeChoices!);
        Assert.Same(type, captured.SuggestedFileType);
        Assert.Equal($"*.{extension.TrimStart('.')}", Assert.Single(type.Patterns!));
        Assert.Equal(request.MimeType, Assert.Single(type.MimeTypes!));
        Assert.Equal(request.AppleUniformTypeIdentifier, Assert.Single(type.AppleUniformTypeIdentifiers!));

        // Reproduce the foreign Android12.1 provider's unconditional title append,
        // rather than merely checking an application formatter against itself.
        var nativeName = captured.SuggestedFileName!;
        if (appendsUnconditionally && captured.DefaultExtension is { } defaultExtension)
            nativeName += defaultExtension.StartsWith('.') ? defaultExtension : $".{defaultExtension}";
        Assert.Equal(expectedNativeName, nativeName);
    }
}
