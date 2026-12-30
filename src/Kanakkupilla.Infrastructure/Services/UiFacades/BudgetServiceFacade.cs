using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class BudgetServiceFacade(ScopedDataOperationRunner runner) : IBudgetService
{
    public Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default)
        => runner.RunAsync<IBudgetService, IReadOnlyList<BudgetStatusDto>>(
            (service, operationCt) => service.GetAllStatusAsync(operationCt), ct);

    public Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IBudgetService, BudgetStatusDto?>(
            (service, operationCt) => service.GetStatusByIdAsync(id, operationCt), ct);

    public Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IBudgetService, IReadOnlyList<BudgetRevisionDto>>(
            (service, operationCt) => service.GetHistoryAsync(id, operationCt), ct);

    public Task<Guid> AddAsync(string category, decimal limitAmount, Frequency frequency = Frequency.Monthly, Currency currency = Currency.INR, DateOnly? startDate = null, DateOnly? endDate = null, CancellationToken ct = default)
        => runner.RunAsync<IBudgetService, Guid>(
            (service, operationCt) => service.AddAsync(category, limitAmount, frequency, currency, startDate, endDate, operationCt), ct);

    public Task UpdateAsync(Guid id, decimal limitAmount, Frequency frequency, DateOnly? endDate = null, CancellationToken ct = default)
        => runner.RunAsync<IBudgetService>(
            (service, operationCt) => service.UpdateAsync(id, limitAmount, frequency, endDate, operationCt), ct);

    public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IBudgetService>(
            (service, operationCt) => service.ArchiveAsync(id, operationCt), ct);
}
