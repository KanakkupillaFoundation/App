namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Writes a versioned, human-readable copy of all user-owned data. The output is intentionally
/// plaintext and excludes PIN credentials and lockout internals.
/// </summary>
public interface IPersonalDataExportService
{
    Task<PersonalDataExportMetadata> ExportJsonAsync(
        Stream destination,
        CancellationToken ct = default);
}

public sealed record PersonalDataExportMetadata(
    int FormatVersion,
    DateTimeOffset ExportedAtUtc,
    string AppVersion,
    int RecordCount);
