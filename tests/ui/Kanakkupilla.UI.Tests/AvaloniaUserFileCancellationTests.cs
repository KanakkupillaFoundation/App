using Avalonia.Platform.Storage;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class AvaloniaUserFileCancellationTests
{
    private static readonly UserFilePickerRequest Request = new("Choose document", "data.csv", "CSV", "csv", "text/csv", "public.data");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelAsPickerReturns_DisposesAcquiredNativeHandle(bool save)
    {
        using var cancellation = new CancellationTokenSource();
        var disposals = 0;
        var file = RecordingServiceProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "Dispose" => CountDispose(),
            _ => throw new NotSupportedException(method.Name),
        });
        object? CountDispose() { disposals++; return null; }
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, _) =>
        {
            if (method.Name is "get_CanSave" or "get_CanOpen") return true;
            cancellation.Cancel();
            return method.Name == nameof(IStorageProvider.SaveFilePickerAsync)
                ? Task.FromResult<IStorageFile?>(file)
                : Task.FromResult<IReadOnlyList<IStorageFile>>([file]);
        });
        var service = new AvaloniaUserFileService(() => provider);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save
            ? service.SaveFileAsync(Request, cancellation.Token)
            : service.OpenFileAsync(Request, cancellation.Token));

        Assert.Equal(1, disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelAsStreamOpens_DisposesStreamBeforeReturningCancellation(bool write)
    {
        using var cancellation = new CancellationTokenSource();
        var stream = new TrackingStream();
        var file = RecordingServiceProxy.Create<IStorageFile>((method, _) =>
        {
            if (method.Name == "Dispose") return null;
            if (method.Name is nameof(IStorageFile.OpenReadAsync) or nameof(IStorageFile.OpenWriteAsync))
            {
                cancellation.Cancel();
                return Task.FromResult<Stream>(stream);
            }
            throw new NotSupportedException(method.Name);
        });
        var provider = RecordingServiceProxy.Create<IStorageProvider>((method, _) => method.Name switch
        {
            "get_CanOpen" => true,
            nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult<IReadOnlyList<IStorageFile>>([file]),
            _ => throw new NotSupportedException(method.Name),
        });
        var service = new AvaloniaUserFileService(() => provider);
        using var selected = await service.OpenFileAsync(Request);
        Assert.NotNull(selected);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write
            ? selected.OpenWriteAsync(cancellation.Token)
            : selected.OpenReadAsync(cancellation.Token));

        Assert.True(stream.WasDisposed);
    }

    private sealed class TrackingStream : MemoryStream
    {
        public bool WasDisposed { get; private set; }
        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
