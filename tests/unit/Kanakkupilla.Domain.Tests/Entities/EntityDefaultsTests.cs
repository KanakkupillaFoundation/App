using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Tests.Entities;

/// <summary>
/// Verifies default values and navigation property initialization for all domain entities.
/// Mirrors the existing FinancialTipTests pattern.
/// </summary>
public class EntityDefaultsTests
{
    [Fact]
    public void User_HasCorrectDefaults()
    {
        var user = new User();

        Assert.Equal(Guid.Empty, user.Id);
        Assert.Equal(string.Empty, user.DisplayName);
        Assert.Equal(Currency.INR, user.PreferredCurrency);
        Assert.Null(user.LastModifiedAtUtc);
        Assert.NotNull(user.Accounts);
        Assert.NotNull(user.Budgets);
        Assert.NotNull(user.Goals);
        Assert.Empty(user.Accounts);
    }

    [Fact]
    public void Account_HasCorrectDefaults()
    {
        var account = new Account();

        Assert.Equal(Guid.Empty, account.Id);
        Assert.Equal(Guid.Empty, account.UserId);
        Assert.Equal(string.Empty, account.Name);
        Assert.Equal(AccountType.Savings, account.AccountType);
        Assert.Equal(Currency.INR, account.Currency);
        Assert.Equal(0m, account.InitialBalance);
        Assert.Null(account.IconKey);
        Assert.False(account.IsArchived);
        Assert.Equal(0, account.SortOrder);
        Assert.NotNull(account.Transactions);
    }

    [Fact]
    public void Transaction_HasCorrectDefaults()
    {
        var tx = new Transaction();

        Assert.Equal(Guid.Empty, tx.Id);
        Assert.Equal(Guid.Empty, tx.AccountId);
        Assert.Equal(0m, tx.Amount);
        Assert.Equal(Currency.INR, tx.Currency);
        Assert.Equal(TransactionType.Expense, tx.TransactionType);
        Assert.Equal(string.Empty, tx.Category);
        Assert.Null(tx.Note);
        Assert.Null(tx.TransferToAccountId);
        Assert.Null(tx.RecurringTransactionId);
        Assert.NotNull(tx.TransactionTags);
    }

    [Fact]
    public void Budget_HasCorrectDefaults()
    {
        var budget = new Budget();

        Assert.Equal(Guid.Empty, budget.Id);
        Assert.Equal(string.Empty, budget.Category);
        Assert.Equal(0m, budget.LimitAmount);
        Assert.Equal(Currency.INR, budget.Currency);
        Assert.Equal(Frequency.Monthly, budget.Frequency);
        Assert.Null(budget.EndDate);
        Assert.True(budget.IsActive);
    }

    [Fact]
    public void RecurringTransaction_HasCorrectDefaults()
    {
        var rule = new RecurringTransaction();

        Assert.Equal(Guid.Empty, rule.Id);
        Assert.Equal(0m, rule.Amount);
        Assert.Equal(Currency.INR, rule.Currency);
        Assert.Equal(string.Empty, rule.Category);
        Assert.Null(rule.Note);
        Assert.Null(rule.EndDate);
        Assert.Null(rule.LastGeneratedDate);
        Assert.Null(rule.DayOfMonth);
        Assert.True(rule.IsActive);
        Assert.NotNull(rule.GeneratedTransactions);
    }

    [Fact]
    public void Goal_HasCorrectDefaults()
    {
        var goal = new Goal();

        Assert.Equal(Guid.Empty, goal.Id);
        Assert.Equal(string.Empty, goal.Name);
        Assert.Equal(0m, goal.TargetAmount);
        Assert.Equal(0m, goal.SavedAmount);
        Assert.Equal(Currency.INR, goal.Currency);
        Assert.Null(goal.TargetDate);
        Assert.Null(goal.IconKey);
        Assert.False(goal.IsCompleted);
        Assert.False(goal.IsArchived);
    }

    [Fact]
    public void Tag_HasCorrectDefaults()
    {
        var tag = new Tag();

        Assert.Equal(Guid.Empty, tag.Id);
        Assert.Equal(string.Empty, tag.Name);
        Assert.Null(tag.ColorHex);
        Assert.NotNull(tag.TransactionTags);
    }

    [Fact]
    public void TransactionTag_HasCorrectDefaults()
    {
        var tt = new TransactionTag();

        Assert.Equal(Guid.Empty, tt.TransactionId);
        Assert.Equal(Guid.Empty, tt.TagId);
    }
}

