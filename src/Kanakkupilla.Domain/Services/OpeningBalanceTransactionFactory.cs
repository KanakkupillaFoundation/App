using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

public static class OpeningBalanceTransactionFactory
{
    public const string Category = "opening-balance";
    public const string Note = "Opening balance recorded when the account was created.";

    public static Transaction Create(
        Account account,
        DateOnly transactionDate,
        DateTime createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (account.InitialBalance == 0m)
            throw new ArgumentOutOfRangeException(
                nameof(account),
                "A zero opening balance does not require a transaction.");

        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            TransactionDate = transactionDate,
            CreatedAtUtc = createdAtUtc,
        };
        Synchronize(transaction, account, createdAtUtc);
        transaction.LastModifiedAtUtc = null;
        return transaction;
    }

    public static void Synchronize(
        Transaction transaction,
        Account account,
        DateTime modifiedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(account);
        if (account.InitialBalance == 0m)
            throw new ArgumentOutOfRangeException(
                nameof(account),
                "A zero opening balance does not require a transaction.");

        transaction.AccountId = account.Id;
        transaction.Amount = Math.Abs(account.InitialBalance);
        transaction.Currency = account.Currency;
        transaction.TransactionType = account.InitialBalance > 0m
            ? TransactionType.Income
            : TransactionType.Expense;
        transaction.Category = Category;
        transaction.Note = Note;
        transaction.TransferToAccountId = null;
        transaction.RecurringTransactionId = null;
        transaction.IsOpeningBalance = true;
        transaction.LastModifiedAtUtc = modifiedAtUtc;

        transaction.LedgerEntries.Clear();
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
    }
}
