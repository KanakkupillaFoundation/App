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
    private const int MaximumNameLength = 100;
    private const int MaximumIconKeyLength = 50;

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
        if (accounts.Count == 0) return [];

        // Batch-compute all balances in a single database round-trip (avoids N+1)
        var balances = await _accountRepo.GetCurrentBalancesAsync(
            accounts.Select(a => a.Id), ct);

        var result = new List<AccountSummaryDto>(accounts.Count);
        foreach (var account in accounts)
        {
            balances.TryGetValue(account.Id, out var balance);
            result.Add(MapToDto(account, balance));
        }

        return result;
    }

    public async Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return null;

        var account = await _accountRepo.GetByIdAsync(id, ct);
        if (account is null || account.UserId != userId.Value) return null;

        var balance = await _accountRepo.GetCurrentBalanceAsync(id, ct);
        return MapToDto(account, balance);
    }

    public async Task<Guid> AddAsync(
        string name, AccountType accountType,
        decimal initialBalance, Currency currency = Currency.INR,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        var normalizedName = NormalizeRequiredText(name, MaximumNameLength, nameof(name));
        var normalizedIconKey = NormalizeOptionalText(iconKey, MaximumIconKeyLength, nameof(iconKey));
        ValidateAccountType(accountType);
        ValidateCurrency(currency);

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = normalizedName,
            AccountType = accountType,
            Currency = currency,
            InitialBalance = initialBalance,
            IconKey = normalizedIconKey,
        };

        await _accountRepo.AddAsync(account, ct);
        return account.Id;
    }

    public async Task UpdateAsync(
        Guid id, string name, AccountType accountType,
        string? iconKey = null,
        CancellationToken ct = default)
    {
        var normalizedName = NormalizeRequiredText(name, MaximumNameLength, nameof(name));
        var normalizedIconKey = NormalizeOptionalText(iconKey, MaximumIconKeyLength, nameof(iconKey));
        ValidateAccountType(accountType);

        var account = await GetOwnedAccountForMutationAsync(id, ct);

        account.Name = normalizedName;
        account.AccountType = accountType;
        account.IconKey = normalizedIconKey;

        await _accountRepo.UpdateAsync(account, ct);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var account = await GetOwnedAccountForMutationAsync(id, ct);

        if (account.IsArchived) return;
        account.IsArchived = true;
        await _accountRepo.UpdateAsync(account, ct);
    }

    public async Task<AccountDeletionResult> DeleteAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var account = await GetOwnedAccountForMutationAsync(id, ct);
        if (await _accountRepo.HasDependentsAsync(id, ct))
        {
            if (!account.IsArchived)
            {
                account.IsArchived = true;
                await _accountRepo.UpdateAsync(account, ct);
            }

            return AccountDeletionResult.Archived;
        }

        await _accountRepo.DeleteAsync(id, ct);
        return AccountDeletionResult.Deleted;
    }

    public async Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return 0m;

        // Single-query total balance across all active accounts (avoids N+1)
        return await _accountRepo.GetTotalBalanceForUserAsync(userId.Value, ct);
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

    private async Task<Account> GetOwnedAccountForMutationAsync(
        Guid id,
        CancellationToken ct)
    {
        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var account = await _accountRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Account {id} not found.");
        if (account.UserId != userId)
            throw new UnauthorizedAccessException(
                "The account does not belong to the current profile.");
        return account;
    }

    private static string NormalizeRequiredText(
        string value,
        int maximumLength,
        string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Value cannot exceed {maximumLength} characters.",
                parameterName);
        return normalized;
    }

    private static string? NormalizeOptionalText(
        string? value,
        int maximumLength,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Value cannot exceed {maximumLength} characters.",
                parameterName);
        return normalized;
    }

    private static void ValidateAccountType(AccountType accountType)
    {
        if (!Enum.IsDefined(accountType))
            throw new ArgumentOutOfRangeException(
                nameof(accountType),
                accountType,
                "Unknown account type.");
    }

    private static void ValidateCurrency(Currency currency)
    {
        if (!Enum.IsDefined(currency))
            throw new ArgumentOutOfRangeException(
                nameof(currency),
                currency,
                "Unknown currency.");
    }
}
