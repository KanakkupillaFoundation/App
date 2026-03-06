using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for account management.
/// Orchestrates repository calls and maps entities to DTOs.
/// </summary>
public sealed class AccountService : IAccountService
{
    private readonly IAccountRepository _accountRepo;
    private readonly ICurrentUserProvider _currentUser;

    public AccountService(IAccountRepository accountRepo, ICurrentUserProvider currentUser)
    {
        _accountRepo = accountRepo;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var accounts = await _accountRepo.GetByUserIdAsync(userId.Value, ct);
        var result = new List<AccountSummaryDto>(accounts.Count);

        foreach (var account in accounts)
        {
            var balance = await _accountRepo.GetCurrentBalanceAsync(account.Id, ct);
            result.Add(MapToDto(account, balance));
        }

        return result;
    }

    public async Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var account = await _accountRepo.GetByIdAsync(id, ct);
        if (account is null) return null;

        var balance = await _accountRepo.GetCurrentBalanceAsync(id, ct);
        return MapToDto(account, balance);
    }

    public async Task<Guid> AddAsync(
        string name, AccountType accountType,
        decimal initialBalance, Currency currency = Currency.INR,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            AccountType = accountType,
            Currency = currency,
            InitialBalance = initialBalance,
            IconKey = iconKey,
        };

        await _accountRepo.AddAsync(account, ct);
        return account.Id;
    }

    public async Task UpdateAsync(
        Guid id, string name, AccountType accountType,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var account = await _accountRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Account {id} not found.");

        account.Name = name;
        account.AccountType = accountType;
        account.IconKey = iconKey;

        await _accountRepo.UpdateAsync(account, ct);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var account = await _accountRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Account {id} not found.");

        account.IsArchived = true;
        await _accountRepo.UpdateAsync(account, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _accountRepo.DeleteAsync(id, ct);
    }

    public async Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return 0m;

        var accounts = await _accountRepo.GetActiveByUserIdAsync(userId.Value, ct);

        decimal total = 0m;
        foreach (var account in accounts)
        {
            total += await _accountRepo.GetCurrentBalanceAsync(account.Id, ct);
        }

        return total;
    }

    private static AccountSummaryDto MapToDto(Account account, decimal currentBalance) =>
        new(
            account.Id,
            account.Name,
            account.AccountType,
            account.Currency,
            currentBalance,
            account.IconKey,
            account.IsArchived,
            account.SortOrder);
}
