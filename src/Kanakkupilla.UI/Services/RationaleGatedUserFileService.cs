namespace Kanakkupilla.UI.Services;

/// <summary>
/// Applies the shared contextual explanation before delegating to the platform document picker.
/// The native picker remains the authority that grants access to a user-selected file.
/// </summary>
public sealed class RationaleGatedUserFileService : IUserFileService
{
    private readonly IUserFileService _nativeFiles;
    private readonly INativeAccessRationaleState _rationale;

    public RationaleGatedUserFileService(
        IUserFileService nativeFiles,
        INativeAccessRationaleState rationale)
    {
        _nativeFiles = nativeFiles;
        _rationale = rationale;
    }

    public async Task<IUserFile?> SaveFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default)
    {
        var purpose = request.Purpose == UserFilePurpose.Unspecified
            ? NativeAccessPurpose.GenericFileSave
            : MapPurpose(request.Purpose);
        if (!await _rationale.RequestAsync(purpose, ct: ct))
            return null;

        return await _nativeFiles.SaveFileAsync(request, ct);
    }

    public async Task<IUserFile?> OpenFileAsync(
        UserFilePickerRequest request,
        CancellationToken ct = default)
    {
        var purpose = request.Purpose == UserFilePurpose.Unspecified
            ? NativeAccessPurpose.GenericFileOpen
            : MapPurpose(request.Purpose);
        if (!await _rationale.RequestAsync(purpose, ct: ct))
            return null;

        return await _nativeFiles.OpenFileAsync(request, ct);
    }

    public async Task<string?> PickFolderAsync(
        string title,
        UserFilePurpose purpose = UserFilePurpose.Unspecified,
        CancellationToken ct = default)
    {
        var nativePurpose = purpose == UserFilePurpose.Unspecified
            ? NativeAccessPurpose.GenericFileOpen
            : MapPurpose(purpose);
        if (!await _rationale.RequestAsync(nativePurpose, ct: ct))
            return null;

        return await _nativeFiles.PickFolderAsync(title, purpose, ct);
    }

    private static NativeAccessPurpose MapPurpose(UserFilePurpose purpose) => purpose switch
    {
        UserFilePurpose.BackupSave => NativeAccessPurpose.BackupSave,
        UserFilePurpose.BackupRestore => NativeAccessPurpose.BackupRestore,
        UserFilePurpose.PersonalDataExport => NativeAccessPurpose.PersonalDataExport,
        UserFilePurpose.StatementImport => NativeAccessPurpose.StatementImport,
        UserFilePurpose.ReportExport => NativeAccessPurpose.ReportExport,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, null),
    };
}
