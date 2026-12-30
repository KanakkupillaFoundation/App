using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class AccountWorkspaceServiceFacade(ScopedDataOperationRunner runner) : IAccountWorkspaceService
{
    public Task<AccountWorkspaceDto> GetWorkspaceAsync(bool includeArchived = false, CancellationToken ct = default)
        => runner.RunAsync<IAccountWorkspaceService, AccountWorkspaceDto>(
            (service, operationCt) => service.GetWorkspaceAsync(includeArchived, operationCt), ct);

    public Task<AccountWorkspaceDetailDto?> GetDetailAsync(Guid accountId, AccountTrendRange range = AccountTrendRange.NinetyDays, CancellationToken ct = default)
        => runner.RunAsync<IAccountWorkspaceService, AccountWorkspaceDetailDto?>(
            (service, operationCt) => service.GetDetailAsync(accountId, range, operationCt), ct);

    public Task SaveThresholdsAsync(Guid accountId, decimal? minimumBalance, decimal? maximumBalance, CancellationToken ct = default)
        => runner.RunAsync<IAccountWorkspaceService>(
            (service, operationCt) => service.SaveThresholdsAsync(accountId, minimumBalance, maximumBalance, operationCt), ct);

    public Task RestoreArchivedAsync(Guid accountId, CancellationToken ct = default)
        => runner.RunAsync<IAccountWorkspaceService>(
            (service, operationCt) => service.RestoreArchivedAsync(accountId, operationCt), ct);
}
