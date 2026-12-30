using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class TransactionServiceFacade(ScopedDataOperationRunner runner) : ITransactionService
{
    public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService, TransactionDto?>(
            (service, operationCt) => service.GetByIdAsync(id, operationCt), ct);

    public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(DateOnly from, DateOnly to, Guid? accountId = null, TransactionType? type = null, string? category = null, string? searchText = null, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService, IReadOnlyList<TransactionDto>>(
            (service, operationCt) => service.GetByDateRangeAsync(from, to, accountId, type, category, searchText, operationCt), ct);

    public Task<Guid> AddAsync(Guid accountId, decimal amount, TransactionType type, string category, DateOnly date, string? note = null, Guid? transferToAccountId = null, IEnumerable<string>? tagNames = null, IReadOnlyList<TransactionSplitInput>? splits = null, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService, Guid>(
            (service, operationCt) => service.AddAsync(accountId, amount, type, category, date, note, transferToAccountId, tagNames, splits, operationCt), ct);

    public Task CorrectAsync(Guid id, Guid accountId, decimal amount, TransactionType type, string category, DateOnly date, string correctionReason, string? note = null, Guid? transferToAccountId = null, IEnumerable<string>? tagNames = null, IReadOnlyList<TransactionSplitInput>? splits = null, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService>(
            (service, operationCt) => service.CorrectAsync(id, accountId, amount, type, category, date, correctionReason, note, transferToAccountId, tagNames, splits, operationCt), ct);

    public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService>(
            (service, operationCt) => service.VoidAsync(id, reason, operationCt), ct);

    public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        => runner.RunAsync<ITransactionService, IReadOnlyList<CategorySummaryDto>>(
            (service, operationCt) => service.GetSpendingBreakdownAsync(from, to, operationCt), ct);
}
