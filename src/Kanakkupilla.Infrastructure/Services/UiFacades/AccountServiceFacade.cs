using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class AccountServiceFacade(ScopedDataOperationRunner runner) : IAccountService
{
    public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
        => runner.RunAsync<IAccountService, IReadOnlyList<AccountSummaryDto>>(
            (service, operationCt) => service.GetAllAsync(operationCt), ct);

    public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IAccountService, AccountSummaryDto?>(
            (service, operationCt) => service.GetByIdAsync(id, operationCt), ct);

    public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance, Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default)
        => runner.RunAsync<IAccountService, Guid>(
            (service, operationCt) => service.AddAsync(name, accountType, initialBalance, currency, iconKey, operationCt), ct);

    public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null, CancellationToken ct = default)
        => runner.RunAsync<IAccountService>(
            (service, operationCt) => service.UpdateAsync(id, name, accountType, iconKey, operationCt), ct);

    public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IAccountService>(
            (service, operationCt) => service.ArchiveAsync(id, operationCt), ct);

    public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<IAccountService, AccountDeletionResult>(
            (service, operationCt) => service.DeleteAsync(id, operationCt), ct);

    public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
        => runner.RunAsync<IAccountService, decimal>(
            (service, operationCt) => service.GetTotalBalanceAsync(operationCt), ct);
}
