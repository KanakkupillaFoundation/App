using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Uses the host platform's native document provider through Avalonia.
/// </summary>
public sealed class AvaloniaUserFileService : IUserFileService
{
    private readonly Func<IStorageProvider> _storageProviderFactory;
    private readonly bool _appendsDefaultExtensionUnconditionally;
    private readonly INativeDocumentSession? _nativeDocumentSession;
    private readonly bool _usesAndroidMimeFilters;

    public AvaloniaUserFileService(
        Func<IStorageProvider>? storageProviderFactory = null,
        bool? appendsDefaultExtensionUnconditionally = null,
        INativeDocumentSession? nativeDocumentSession = null,
        bool? usesAndroidMimeFilters = null,
        IHostTopLevelAccessor? hostTopLevels = null)
    {
        _storageProviderFactory = storageProviderFactory ?? (() => GetStorageProvider(hostTopLevels));
        _appendsDefaultExtensionUnconditionally =
            appendsDefaultExtensionUnconditionally ?? OperatingSystem.IsAndroid();
        _nativeDocumentSession = nativeDocumentSession;
        _usesAndroidMimeFilters = usesAndroidMimeFilters ?? OperatingSystem.IsAndroid();
    }

    public async Task<IUserFile?> SaveFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var provider = _storageProviderFactory();
        if (!provider.CanSave)
            throw new NotSupportedException("This device does not provide a document save picker.");

        var fileType = CreateFileType(request);
        using var documentRequest = _nativeDocumentSession?.Begin(ct);
        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = request.Title,
            SuggestedFileName = request.SuggestedFileName,
            DefaultExtension = GetDefaultExtension(request),
            SuggestedFileType = fileType,
            FileTypeChoices = [fileType],
            ShowOverwritePrompt = true,
        });
        try
        {
            if (documentRequest is not null) await documentRequest.WaitForAccessAsync();
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            file?.Dispose();
            throw;
        }
        return file is null ? null : new AvaloniaUserFile(file);
    }

    public async Task<IUserFile?> OpenFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var provider = _storageProviderFactory();
        if (!provider.CanOpen)
            throw new NotSupportedException("This device does not provide a document open picker.");

        var fileType = CreateFileType(request, _usesAndroidMimeFilters);
        using var documentRequest = _nativeDocumentSession?.Begin(ct);
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = request.Title,
            AllowMultiple = false,
            SuggestedFileType = fileType,
            FileTypeFilter = [fileType],
        });
        try
        {
            if (documentRequest is not null) await documentRequest.WaitForAccessAsync();
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            foreach (var file in files)
                file.Dispose();
            throw;
        }
        // A native provider may return multiple handles even for a single-file request.
        foreach (var extraFile in files.Skip(1))
            extraFile.Dispose();
        if (files.Count == 0) return null;
        var selected = files[0];
        try
        {
            // Android's picker filters MIME metadata and ignores filename patterns.
            // Generic MIME fallbacks need a filename check before any stream opens.
            if (_usesAndroidMimeFilters)
            {
                var name = selected.Name;
                var extensions = GetExtensions(request);
                if (!extensions.Any(extension => name.EndsWith($".{extension}", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException($"Choose a {request.TypeName} file with a supported extension: " +
                        string.Join(", ", extensions.Select(extension => $".{extension}")) + ".");
            }
            return new AvaloniaUserFile(selected);
        }
        catch
        {
            selected.Dispose();
            throw;
        }
    }

    private string? GetDefaultExtension(UserFilePickerRequest request)
    {
        // Avalonia's Android provider appends the default suffix even when the
        // suggested name already includes it. Keep other providers' defaults.
        var extension = request.Extension.Trim().TrimStart('.');
        return _appendsDefaultExtensionUnconditionally && extension.Length > 0
            && request.SuggestedFileName.EndsWith($".{extension}", StringComparison.OrdinalIgnoreCase)
                ? null
                : request.Extension;
    }

    private static string[] GetExtensions(UserFilePickerRequest request)
        => new[] { request.Extension }
            .Concat(request.AdditionalExtensions ?? [])
            .Select(extension => extension.Trim().TrimStart('.'))
            .Where(extension => extension.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static FilePickerFileType CreateFileType(UserFilePickerRequest request, bool useAndroidFallbacks = false)
    {
        var extensions = GetExtensions(request);
        // DownloadsUI commonly identifies OFX/QFX as octet-stream or plain/XML
        // text. These are picker compatibility hints; content parsing remains
        // the statement service's responsibility after the explicit filename gate.
        string[] fallbacks = !useAndroidFallbacks ? []
            : extensions.Any(extension => extension.Equals("ofx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals("qfx", StringComparison.OrdinalIgnoreCase))
                ? ["application/octet-stream", "text/plain", "application/xml", "text/xml"]
                : ["application/octet-stream"];
        var mimeTypes = new[] { request.MimeType }
            .Concat(request.AdditionalMimeTypes ?? [])
            .Concat(fallbacks)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var uniformTypeIdentifiers = new[] { request.AppleUniformTypeIdentifier }
            .Concat(request.AdditionalAppleUniformTypeIdentifiers ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return new FilePickerFileType(request.TypeName)
        {
            Patterns = extensions.Select(extension => $"*.{extension}").ToArray(),
            MimeTypes = mimeTypes.ToArray(),
            AppleUniformTypeIdentifiers = uniformTypeIdentifiers.ToArray(),
        };
    }

    private static IStorageProvider GetStorageProvider(IHostTopLevelAccessor? hostTopLevels)
    {
        var lifetime = Avalonia.Application.Current?.ApplicationLifetime;
        // The app-owned accessor also covers Android's per-Activity view factory.
        // An injected but detached root must fail rather than reuse an obsolete view.
        TopLevel? topLevel = hostTopLevels is not null ? hostTopLevels.Current : lifetime switch
        {
            ISingleViewApplicationLifetime { MainView: { } mainView } =>
                TopLevel.GetTopLevel(mainView),
            IClassicDesktopStyleApplicationLifetime { MainWindow: { } mainWindow } => mainWindow,
            _ => null,
        };

        return topLevel?.StorageProvider
            ?? throw new InvalidOperationException("The native document provider is not ready.");
    }

    public async Task<string?> PickFolderAsync(
        string title,
        UserFilePurpose purpose = UserFilePurpose.Unspecified,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var provider = _storageProviderFactory();
        if (!provider.CanPickFolder)
            return null;

        using var documentRequest = _nativeDocumentSession?.Begin(ct);
        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        try
        {
            if (documentRequest is not null) await documentRequest.WaitForAccessAsync();
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            foreach (var folder in folders)
                folder.Dispose();
            throw;
        }

        foreach (var extra in folders.Skip(1))
            extra.Dispose();
        if (folders.Count == 0)
            return null;

        using var selected = folders[0];
        return selected.TryGetLocalPath();
    }

    private sealed class AvaloniaUserFile(IStorageFile file) : IUserFile
    {
        public string Name => file.Name;

        public async Task<Stream> OpenReadAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var stream = await file.OpenReadAsync();
            if (ct.IsCancellationRequested)
            {
                await stream.DisposeAsync();
                ct.ThrowIfCancellationRequested();
            }
            return stream;
        }

        public async Task<Stream> OpenWriteAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var stream = await file.OpenWriteAsync();
            if (ct.IsCancellationRequested)
            {
                await stream.DisposeAsync();
                ct.ThrowIfCancellationRequested();
            }
            return stream;
        }

        public async Task DeleteAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            await file.DeleteAsync();
            ct.ThrowIfCancellationRequested();
        }

        public void Dispose() => file.Dispose();
    }
}
