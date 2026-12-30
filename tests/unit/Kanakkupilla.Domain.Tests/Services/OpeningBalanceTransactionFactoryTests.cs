using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class OpeningBalanceTransactionFactoryTests
{
    private static readonly DateOnly OpeningDate = new(2026, 7, 19);
    private static readonly DateTime CreatedAtUtc = new(2026, 7, 19, 8, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_PositiveBalance_ProducesCanonicalIncomeCredit()
    {
        var account = CreateAccount(12_500m, Currency.USD);

        var transaction = OpeningBalanceTransactionFactory.Create(account, OpeningDate, CreatedAtUtc);

        Assert.True(transaction.IsOpeningBalance);
        Assert.Equal(account.Id, transaction.AccountId);
        Assert.Equal(12_500m, transaction.Amount);
        Assert.Equal(Currency.USD, transaction.Currency);
        Assert.Equal(TransactionType.Income, transaction.TransactionType);
        Assert.Equal(OpeningBalanceTransactionFactory.Category, transaction.Category);
        Assert.Equal(OpeningBalanceTransactionFactory.Note, transaction.Note);
        Assert.Equal(OpeningDate, transaction.TransactionDate);
        Assert.Equal(CreatedAtUtc, transaction.CreatedAtUtc);
        Assert.Null(transaction.LastModifiedAtUtc);
        Assert.Null(transaction.TransferToAccountId);
        Assert.Null(transaction.RecurringTransactionId);

        var posting = Assert.Single(transaction.LedgerEntries);
        Assert.Equal(transaction.Id, posting.TransactionId);
        Assert.Equal(account.Id, posting.AccountId);
        Assert.Equal(LedgerDirection.Credit, posting.Direction);
        Assert.Equal(12_500m, posting.Amount);
        Assert.Equal(Currency.USD, posting.Currency);
    }

    [Fact]
    public void Create_NegativeBalance_ProducesCanonicalExpenseDebit()
    {
        var account = CreateAccount(-2_750m, Currency.INR);

        var transaction = OpeningBalanceTransactionFactory.Create(account, OpeningDate, CreatedAtUtc);

        Assert.Equal(2_750m, transaction.Amount);
        Assert.Equal(TransactionType.Expense, transaction.TransactionType);
        var posting = Assert.Single(transaction.LedgerEntries);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(2_750m, posting.Amount);
    }

    [Fact]
    public void Create_ZeroBalance_Throws()
    {
        var account = CreateAccount(0m, Currency.INR);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            OpeningBalanceTransactionFactory.Create(account, OpeningDate, CreatedAtUtc));
    }

    [Fact]
    public void Synchronize_PreservesIdentityAndDateWhileReplacingPosting()
    {
        var account = CreateAccount(500m, Currency.INR);
        var transaction = OpeningBalanceTransactionFactory.Create(account, OpeningDate, CreatedAtUtc);
        var transactionId = transaction.Id;
        var originalPostingId = Assert.Single(transaction.LedgerEntries).Id;
        var modifiedAtUtc = CreatedAtUtc.AddDays(1);
        account.InitialBalance = -900m;
        account.Currency = Currency.USD;

        OpeningBalanceTransactionFactory.Synchronize(transaction, account, modifiedAtUtc);

        Assert.Equal(transactionId, transaction.Id);
        Assert.Equal(OpeningDate, transaction.TransactionDate);
        Assert.Equal(CreatedAtUtc, transaction.CreatedAtUtc);
        Assert.Equal(modifiedAtUtc, transaction.LastModifiedAtUtc);
        Assert.Equal(900m, transaction.Amount);
        Assert.Equal(Currency.USD, transaction.Currency);
        Assert.Equal(TransactionType.Expense, transaction.TransactionType);
        var posting = Assert.Single(transaction.LedgerEntries);
        Assert.NotEqual(originalPostingId, posting.Id);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(Currency.USD, posting.Currency);
    }

    private static Account CreateAccount(decimal initialBalance, Currency currency)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Opening balance test",
            AccountType = AccountType.Savings,
            Currency = currency,
            InitialBalance = initialBalance,
            CreatedAtUtc = CreatedAtUtc,
        };
}
