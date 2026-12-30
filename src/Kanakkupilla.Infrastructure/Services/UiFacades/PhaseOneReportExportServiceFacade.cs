using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PhaseOneReportExportServiceFacade(ScopedDataOperationRunner runner) : IPhaseOneReportExportService
{
    public Task ExportSummaryCsvAsync(Stream destination, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneReportExportService>(
            (service, operationCt) => service.ExportSummaryCsvAsync(destination, operationCt), ct);

    public Task ExportSummaryXlsxAsync(Stream destination, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneReportExportService>(
            (service, operationCt) => service.ExportSummaryXlsxAsync(destination, operationCt), ct);

    public Task ExportSummaryPdfAsync(Stream destination, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneReportExportService>(
            (service, operationCt) => service.ExportSummaryPdfAsync(destination, operationCt), ct);
}
