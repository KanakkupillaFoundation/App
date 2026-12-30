using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Previews and atomically confirms a versioned local statement import.
/// </summary>
public interface IStatementImportService
{
    Task<StatementImportPreviewDto> PreviewAsync(
        Stream source,
        string sourceFileName,
        StatementImportRequest request,
        CancellationToken ct = default);

    Task<StatementImportPreviewDto> PreviewOfxAsync(
        Stream source,
        string sourceFileName,
        Guid accountId,
        CancellationToken ct = default);

    Task<StatementImportResultDto> CommitAsync(
        Guid previewId,
        CancellationToken ct = default);
}
