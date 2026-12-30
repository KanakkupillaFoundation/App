using Avalonia.Platform.Storage;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class AvaloniaUserFileMimeFilterTests
{
    private static readonly UserFilePickerRequest Ofx = new(
        "Choose statement", "statement.ofx", "OFX statement", "ofx", "application/x-ofx", "public.data",
        UserFilePurpose.StatementImport, AdditionalExtensions: ["qfx"],
        AdditionalMimeTypes: ["application/vnd.intu.qfx"], AdditionalAppleUniformTypeIdentifiers: ["public.xml"]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenOptions_KeepDeclaredFiltersAndAddGenericAndroidStatementMimeHintsOnly(bool android)
    {
        FilePickerOpenOptions? captured = null;
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, arguments) => method.Name switch
        {
            "get_CanOpen" => true,
            nameof(IStorageProvider.OpenFilePickerAsync) => Capture(arguments),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<IReadOnlyList<IStorageFile>> Capture(object?[]? arguments)
        {
            captured = Assert.IsType<FilePickerOpenOptions>(Assert.Single(arguments!));
            return Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        }

        Assert.Null(await new AvaloniaUserFileService(() => provider, usesAndroidMimeFilters: android).OpenFileAsync(Ofx));
        Assert.NotNull(captured);
        Assert.False(captured.AllowMultiple);
        var filter = Assert.Single(captured.FileTypeFilter!);
        Assert.Equal(new[] { "*.ofx", "*.qfx" }, filter.Patterns);
        Assert.Equal(new[] { "public.data", "public.xml" }, filter.AppleUniformTypeIdentifiers);
        Assert.Contains("application/x-ofx", filter.MimeTypes!);
        Assert.Contains("application/vnd.intu.qfx", filter.MimeTypes!);
        foreach (var fallback in new[] { "application/octet-stream", "text/plain", "application/xml", "text/xml" })
            Assert.Equal(android, filter.MimeTypes!.Contains(fallback));
    }

    [Theory]
    [InlineData("statement.ofx", true)]
    [InlineData("statement.qfx", true)]
    [InlineData("statement.QFX", true)]
    [InlineData("statement.pdf", false)]
    [InlineData("statement.ofx.exe", false)]
    [InlineData("statement", false)]
    public async Task AndroidOpen_RejectsWrongExtensionsBeforeReadingAndDisposesEveryRejectedHandle(string name, bool accepted)
    {
        var disposal = 0;
        var extraDisposal = 0;
        var reads = 0;
        var file = RecordingServiceProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Name" => name,
            "Dispose" => Dispose(),
            nameof(IStorageFile.OpenReadAsync) => Read(),
            _ => throw new NotSupportedException(method.Name),
        });
        object? Dispose() { disposal++; return null; }
        Task<Stream> Read() { reads++; return Task.FromResult<Stream>(new MemoryStream()); }
        var extra = RecordingServiceProxy.Create<IStorageFile>((method, _) =>
        {
            if (method.Name != "Dispose") throw new NotSupportedException(method.Name);
            extraDisposal++;
            return null;
        });
        var service = CreateService([file, extra]);
        if (accepted)
        {
            using var selected = await service.OpenFileAsync(Ofx);
            Assert.NotNull(selected);
            Assert.Equal(name, selected.Name);
            Assert.Equal(0, disposal);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() => service.OpenFileAsync(Ofx));
            Assert.Contains(".ofx, .qfx", failure.Message, StringComparison.Ordinal);
        }
        Assert.Equal(1, disposal);
        Assert.Equal(1, extraDisposal);
        Assert.Equal(0, reads);
    }

    [Theory]
    [InlineData("csv", "text/csv")]
    [InlineData("kpbackup", "application/octet-stream")]
    public async Task AndroidOpen_GenericMimeFallbackKeepsOtherRequestedExtensionsScoped(string extension, string mime)
    {
        FilePickerOpenOptions? captured = null;
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, arguments) => method.Name switch
        {
            "get_CanOpen" => true,
            nameof(IStorageProvider.OpenFilePickerAsync) => Capture(arguments),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<IReadOnlyList<IStorageFile>> Capture(object?[]? arguments)
        {
            captured = Assert.IsType<FilePickerOpenOptions>(Assert.Single(arguments!));
            return Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        }
        var request = new UserFilePickerRequest("Choose audit file", $"audit.{extension}", "Audit file", extension, mime, "public.data");
        Assert.Null(await new AvaloniaUserFileService(() => provider, usesAndroidMimeFilters: true).OpenFileAsync(request));
        var filter = Assert.Single(captured!.FileTypeFilter!);
        Assert.Equal($"*.{extension}", Assert.Single(filter.Patterns!));
        var mimeTypes = filter.MimeTypes!;
        Assert.Contains("application/octet-stream", mimeTypes);
        Assert.Equal(mimeTypes.Count, mimeTypes.Distinct().Count());
        Assert.DoesNotContain("text/plain", mimeTypes);
    }

    [Fact]
    public async Task AndroidOpen_FailedDisplayNameReadDisposesTheSelectedHandle()
    {
        var disposals = 0;
        var file = RecordingServiceProxy.Create<IStorageFile>((method, _) =>
        {
            if (method.Name == "get_Name") throw new IOException("Missing provider metadata");
            if (method.Name != "Dispose") throw new NotSupportedException(method.Name);
            disposals++;
            return null;
        });
        await Assert.ThrowsAsync<IOException>(() => CreateService([file]).OpenFileAsync(Ofx));
        Assert.Equal(1, disposals);
    }

    private static AvaloniaUserFileService CreateService(IReadOnlyList<IStorageFile> files)
    {
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, _) => method.Name switch
        {
            "get_CanOpen" => true,
            nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult(files),
            _ => throw new NotSupportedException(method.Name),
        });
        return new(() => provider, usesAndroidMimeFilters: true);
    }
}
