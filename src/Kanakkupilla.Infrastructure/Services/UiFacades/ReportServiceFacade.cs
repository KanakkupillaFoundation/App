using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class ReportServiceFacade(ScopedDataOperationRunner runner) : IReportService
{
    public Task<MonthlyReportDto> GetMonthlyReportAsync(int year, int month, CancellationToken ct = default)
        => runner.RunAsync<IReportService, MonthlyReportDto>(
            (service, operationCt) => service.GetMonthlyReportAsync(year, month, operationCt), ct);

    public Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(int fromYear, int fromMonth, int toYear, int toMonth, CancellationToken ct = default)
        => runner.RunAsync<IReportService, IReadOnlyList<MonthlyReportDto>>(
            (service, operationCt) => service.GetMonthlyTrendAsync(fromYear, fromMonth, toYear, toMonth, operationCt), ct);
}
