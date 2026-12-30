using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class WorkbookSetupServiceFacade(ScopedDataOperationRunner runner) : IWorkbookSetupService
{
    public Task<IReadOnlyList<HouseholdMemberDto>> GetMembersAsync(CancellationToken ct = default)
        => runner.RunAsync<IWorkbookSetupService, IReadOnlyList<HouseholdMemberDto>>(
            (service, operationCt) => service.GetMembersAsync(operationCt), ct);

    public Task AddMemberAsync(HouseholdMemberSetupDto member, CancellationToken ct = default)
        => runner.RunAsync<IWorkbookSetupService>(
            (service, operationCt) => service.AddMemberAsync(member, operationCt), ct);

    public Task<IReadOnlyList<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default)
        => runner.RunAsync<IWorkbookSetupService, IReadOnlyList<ExchangeRateDto>>(
            (service, operationCt) => service.GetExchangeRatesAsync(operationCt), ct);

    public Task UpsertExchangeRateAsync(ExchangeRateSetupDto rate, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IWorkbookSetupService>(
            (service, operationCt) => service.UpsertExchangeRateAsync(rate, operationCt), ct);
}
