namespace Kanakkupilla.UI.Services;

public interface IUserFileService
{
    Task<IUserFile?> SaveFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default);

    Task<IUserFile?> OpenFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default);

    Task<string?> PickFolderAsync(
        string title,
        UserFilePurpose purpose = UserFilePurpose.Unspecified,
        CancellationToken ct = default)
        => Task.FromResult<string?>(null);
}

public interface IUserFile : IDisposable
{
    string Name { get; }

    Task<Stream> OpenReadAsync(CancellationToken ct = default);

    Task<Stream> OpenWriteAsync(CancellationToken ct = default);

    Task DeleteAsync(CancellationToken ct = default);
}

public enum UserFilePurpose
{
    Unspecified = 0,
    BackupSave = 1,
    BackupRestore = 2,
    PersonalDataExport = 3,
    StatementImport = 4,
    ReportExport = 5,
}

public sealed record UserFilePickerRequest(
    string Title,
    string SuggestedFileName,
    string TypeName,
    string Extension,
    string MimeType,
    string AppleUniformTypeIdentifier,
    UserFilePurpose Purpose = UserFilePurpose.Unspecified,
    IReadOnlyList<string>? AdditionalExtensions = null,
    IReadOnlyList<string>? AdditionalMimeTypes = null,
    IReadOnlyList<string>? AdditionalAppleUniformTypeIdentifiers = null);
