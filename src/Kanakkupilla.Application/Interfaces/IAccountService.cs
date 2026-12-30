using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Application service for account management.
/// </summary>
public interface IAccountService
{
    Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default);
    Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<Guid> AddAsync(
        string name, AccountType accountType,
        decimal initialBalance, Currency currency = Currency.INR,
        string? iconKey = null,
        CancellationToken ct = default);

    Task UpdateAsync(
        Guid id, string name, AccountType accountType,
        string? iconKey = null,
        CancellationToken ct = default);

    Task ArchiveAsync(Guid id, CancellationToken ct = default);
    Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>Returns the total balance across all active accounts.</summary>
    Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default);
}

public enum AccountDeletionResult
{
    Deleted,
    Archived,
}
