using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class StatementReviewServiceFacade(ScopedDataOperationRunner runner) : IStatementReviewService
{
    public Task<StatementReviewQueueDto> GetQueueAsync(string? searchText = null, int limit = 100, CancellationToken ct = default)
        => runner.RunAsync<IStatementReviewService, StatementReviewQueueDto>(
            (service, operationCt) => service.GetQueueAsync(searchText, limit, operationCt), ct);

    public Task ApplyAsync(StatementReviewApplyRequest request, CancellationToken ct = default)
        => runner.RunAsync<IStatementReviewService>(
            (service, operationCt) => service.ApplyAsync(request, operationCt), ct);

    public Task ApplySuggestedBulkAsync(IReadOnlyList<Guid> statementImportRowIds, CancellationToken ct = default)
        => runner.RunAsync<IStatementReviewService>(
            (service, operationCt) => service.ApplySuggestedBulkAsync(statementImportRowIds, operationCt), ct);

    public Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default)
        => runner.RunAsync<IStatementReviewService>(
            (service, operationCt) => service.DismissAsync(statementImportRowId, operationCt), ct);

    public Task UndoLatestAsync(CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IStatementReviewService>(
            (service, operationCt) => service.UndoLatestAsync(operationCt), ct);

    public Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default)
        => runner.RunAsync<IStatementReviewService>(
            (service, operationCt) => service.SetAliasActiveAsync(aliasId, isActive, operationCt), ct);
}
