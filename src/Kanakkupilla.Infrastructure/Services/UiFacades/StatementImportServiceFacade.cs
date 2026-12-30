using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class StatementImportServiceFacade(ScopedDataOperationRunner runner) : IStatementImportService
{
    public Task<StatementImportPreviewDto> PreviewAsync(Stream source, string sourceFileName, StatementImportRequest request, CancellationToken ct = default)
        => runner.RunAsync<IStatementImportService, StatementImportPreviewDto>(
            (service, operationCt) => service.PreviewAsync(source, sourceFileName, request, operationCt), ct);

    public Task<StatementImportPreviewDto> PreviewOfxAsync(Stream source, string sourceFileName, Guid accountId, CancellationToken ct = default)
        => runner.RunAsync<IStatementImportService, StatementImportPreviewDto>(
            (service, operationCt) => service.PreviewOfxAsync(source, sourceFileName, accountId, operationCt), ct);

    public Task<StatementImportResultDto> CommitAsync(Guid previewId, CancellationToken ct = default)
        => runner.RunAsync<IStatementImportService, StatementImportResultDto>(
            (service, operationCt) => service.CommitAsync(previewId, operationCt), ct);
}
