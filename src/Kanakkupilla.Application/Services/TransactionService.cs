using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for transaction operations.
/// Orchestrates repository calls, tag management, and DTO mapping.
/// </summary>
public sealed class TransactionService : ITransactionService
{
    private const string UnknownAccountName = "Unknown";

    private readonly ITransactionRepository _transactionRepo;
    private readonly IAccountRepository _accountRepo;
    private readonly ITagRepository _tagRepo;
    private readonly ICurrentUserProvider _currentUser;

    public TransactionService(
        ITransactionRepository transactionRepo,
        IAccountRepository accountRepo,
        ITagRepository tagRepo,
        ICurrentUserProvider currentUser)
    {
        _transactionRepo = transactionRepo;
        _accountRepo = accountRepo;
        _tagRepo = tagRepo;
        _currentUser = currentUser;
    }

    public async Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var tx = await _transactionRepo.GetByIdAsync(id, ct);
        if (tx is null) return null;

        var account = await _accountRepo.GetByIdAsync(tx.AccountId, ct);
        var tagNames = await GetTagNamesAsync(tx, ct);

        return MapToDto(tx, account?.Name ?? UnknownAccountName, tagNames);
    }

    public async Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
        DateOnly from, DateOnly to,
        Guid? accountId = null,
        TransactionType? type = null,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var transactions = await _transactionRepo.GetByDateRangeAsync(
            userId.Value, from, to, accountId, type, ct);

        // Pre-load account names for efficiency
        var accountNames = new Dictionary<Guid, string>();
        var result = new List<TransactionDto>(transactions.Count);

        foreach (var tx in transactions)
        {
            if (!accountNames.TryGetValue(tx.AccountId, out var accountName))
            {
                var account = await _accountRepo.GetByIdAsync(tx.AccountId, ct);
                accountName = account?.Name ?? UnknownAccountName;
                accountNames[tx.AccountId] = accountName;
            }

            var tagNames = await GetTagNamesAsync(tx, ct);
            result.Add(MapToDto(tx, accountName, tagNames));
        }

        return result;
    }

    public async Task<Guid> AddAsync(
        Guid accountId, decimal amount, TransactionType type,
        string category, DateOnly date,
        string? note = null,
        Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);

        var tx = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            TransactionType = type,
            Category = category,
            TransactionDate = date,
            Note = note,
            TransferToAccountId = transferToAccountId,
        };

        if (tagNames is not null)
        {
            foreach (var tagName in tagNames)
            {
                var tag = await GetOrCreateTagAsync(tagName, ct);
                tx.TransactionTags.Add(new TransactionTag
                {
                    TransactionId = tx.Id,
                    TagId = tag.Id,
                });
            }
        }

        await _transactionRepo.AddAsync(tx, ct);
        return tx.Id;
    }

    public async Task UpdateAsync(
        Guid id, decimal amount, TransactionType type,
        string category, DateOnly date,
        string? note = null,
        IEnumerable<string>? tagNames = null,
        CancellationToken ct = default)
    {
        var tx = await _transactionRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Transaction {id} not found.");

        tx.Amount = amount;
        tx.TransactionType = type;
        tx.Category = category;
        tx.TransactionDate = date;
        tx.Note = note;

        // Replace tags if provided
        if (tagNames is not null)
        {
            tx.TransactionTags.Clear();
            foreach (var tagName in tagNames)
            {
                var tag = await GetOrCreateTagAsync(tagName, ct);
                tx.TransactionTags.Add(new TransactionTag
                {
                    TransactionId = tx.Id,
                    TagId = tag.Id,
                });
            }
        }

        await _transactionRepo.UpdateAsync(tx, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _transactionRepo.DeleteAsync(id, ct);
    }

    public async Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var categoryTotals = await _transactionRepo.GetSpendingByCategoryAsync(
            userId.Value, from, to, ct);

        var grandTotal = categoryTotals.Sum(c => c.Total);
        if (grandTotal == 0m) return [];

        return categoryTotals
            .OrderByDescending(c => c.Total)
            .Select(c =>
            {
                var theme = CategoryThemeConfig.GetTheme(c.Category);
                return new CategorySummaryDto(
                    c.Category,
                    theme.DisplayName,
                    c.Total,
                    Currency.INR,
                    grandTotal > 0 ? (double)(c.Total / grandTotal) : 0,
                    theme.GradientStart,
                    theme.GradientEnd);
            })
            .ToList();
    }

    private async Task<IReadOnlyList<string>> GetTagNamesAsync(Transaction tx, CancellationToken ct)
    {
        if (tx.TransactionTags.Count == 0) return [];

        var tagIds = tx.TransactionTags.Select(tt => tt.TagId);
        var tags = await _tagRepo.GetByIdsAsync(tagIds, ct);
        return tags.Select(t => t.Name).ToList();
    }

    private async Task<Tag> GetOrCreateTagAsync(string name, CancellationToken ct)
    {
        var tag = await _tagRepo.GetByNameAsync(name, ct);
        if (tag is not null) return tag;

        tag = new Tag
        {
            Id = Guid.NewGuid(),
            Name = name,
        };
        await _tagRepo.AddAsync(tag, ct);
        return tag;
    }

    private static TransactionDto MapToDto(
        Transaction tx, string accountName, IReadOnlyList<string> tagNames)
    {
        var theme = CategoryThemeConfig.GetTheme(tx.Category);
        return new TransactionDto(
            tx.Id,
            tx.AccountId,
            accountName,
            tx.Amount,
            tx.Currency,
            tx.TransactionType,
            tx.Category,
            theme.DisplayName,
            tx.Note,
            tx.TransactionDate,
            tagNames,
            tx.RecurringTransactionId.HasValue);
    }
}
