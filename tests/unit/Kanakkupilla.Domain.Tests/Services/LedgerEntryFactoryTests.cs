using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class LedgerEntryFactoryTests
{
    [Theory]
    [InlineData(TransactionType.Income, LedgerDirection.Credit)]
    [InlineData(TransactionType.Expense, LedgerDirection.Debit)]
    public void Create_NonTransfer_ProducesOneMatchingPosting(
        TransactionType transactionType,
        LedgerDirection direction)
    {
        var transaction = CreateTransaction(transactionType);

        var entry = Assert.Single(LedgerEntryFactory.Create(transaction));

        Assert.Equal(transaction.Id, entry.TransactionId);
        Assert.Equal(transaction.AccountId, entry.AccountId);
        Assert.Equal(direction, entry.Direction);
        Assert.Equal(transaction.Amount, entry.Amount);
        Assert.Equal(transaction.Currency, entry.Currency);
    }

    [Fact]
    public void Create_Transfer_ProducesLinkedBalancedDebitAndCredit()
    {
        var transaction = CreateTransaction(TransactionType.Transfer);
        transaction.TransferToAccountId = Guid.NewGuid();

        var entries = LedgerEntryFactory.Create(transaction);

        Assert.Equal(2, entries.Count);
        var debit = Assert.Single(entries, entry => entry.Direction == LedgerDirection.Debit);
        var credit = Assert.Single(entries, entry => entry.Direction == LedgerDirection.Credit);
        Assert.Equal(transaction.Id, debit.TransactionId);
        Assert.Equal(transaction.Id, credit.TransactionId);
        Assert.Equal(transaction.AccountId, debit.AccountId);
        Assert.Equal(transaction.TransferToAccountId, credit.AccountId);
        Assert.Equal(debit.Amount, credit.Amount);
        Assert.Equal(debit.Currency, credit.Currency);
    }

    [Fact]
    public void Create_InvalidTransfer_Throws()
    {
        var transaction = CreateTransaction(TransactionType.Transfer);

        Assert.Throws<ArgumentException>(() => LedgerEntryFactory.Create(transaction));

        transaction.TransferToAccountId = transaction.AccountId;
        Assert.Throws<ArgumentException>(() => LedgerEntryFactory.Create(transaction));
    }

    [Theory]
    [InlineData(TransactionType.Income, LedgerDirection.Debit)]
    [InlineData(TransactionType.Expense, LedgerDirection.Credit)]
    public void CreateReversal_NonTransfer_ProducesExactCounterPosting(
        TransactionType type,
        LedgerDirection expectedDirection)
    {
        var original = CreateTransaction(type);
        var reversal = CreateReversal(original);

        var posting = Assert.Single(LedgerEntryFactory.CreateReversal(original, reversal));

        Assert.Equal(expectedDirection, posting.Direction);
        Assert.Equal(original.AccountId, posting.AccountId);
        Assert.Equal(original.Amount, posting.Amount);
    }

    [Fact]
    public void CreateReversal_Transfer_InvertsBothAccounts()
    {
        var original = CreateTransaction(TransactionType.Transfer);
        original.TransferToAccountId = Guid.NewGuid();
        var reversal = CreateReversal(original);

        var postings = LedgerEntryFactory.CreateReversal(original, reversal);

        Assert.Contains(postings, posting =>
            posting.AccountId == original.AccountId && posting.Direction == LedgerDirection.Credit);
        Assert.Contains(postings, posting =>
            posting.AccountId == original.TransferToAccountId && posting.Direction == LedgerDirection.Debit);
    }

    private static Transaction CreateReversal(Transaction original)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = original.AccountId,
            Amount = original.Amount,
            Currency = original.Currency,
            TransactionType = original.TransactionType,
            Category = original.Category,
            TransactionDate = original.TransactionDate,
            TransferToAccountId = original.TransferToAccountId,
            ReversalOfTransactionId = original.Id,
        };

    private static Transaction CreateTransaction(TransactionType type)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            Amount = 125m,
            Currency = Currency.INR,
            TransactionType = type,
            Category = "test",
            TransactionDate = new DateOnly(2026, 7, 18),
        };
}
