using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Local-only deterministic review of statement categories and labels. Suggestions never mutate
/// financial history until the user explicitly applies them.
/// </summary>
public interface IStatementReviewService
{
    Task<StatementReviewQueueDto> GetQueueAsync(
        string? searchText = null,
        int limit = 100,
        CancellationToken ct = default);

    Task ApplyAsync(
        StatementReviewApplyRequest request,
        CancellationToken ct = default);

    Task ApplySuggestedBulkAsync(
        IReadOnlyList<Guid> statementImportRowIds,
        CancellationToken ct = default);

    Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default);

    Task UndoLatestAsync(CancellationToken ct = default);

    Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default);
}
