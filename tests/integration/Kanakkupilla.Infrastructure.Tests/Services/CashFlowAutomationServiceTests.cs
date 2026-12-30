using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class CashFlowAutomationServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 10, 0, 0, TimeSpan.FromHours(5.5));

    private readonly Data.KanakkupillaDbContext _context;
    private readonly CashFlowAutomationService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public CashFlowAutomationServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var timeProvider = new FixedTimeProvider(Now);
        var rules = new RecurringTransactionRepository(_context, timeProvider);
        var transactions = new TransactionRepository(_context, timeProvider);
        var accounts = new AccountRepository(_context, timeProvider);
        var audit = new PhaseOneRepository(_context, timeProvider);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, timeProvider));
        _service = new CashFlowAutomationService(
            rules,
            transactions,
            accounts,
            audit,
            currentUser,
            new InlineUnitOfWork(),
            timeProvider);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.Accounts.Add(new Account
        {
            Id = _accountId,
            UserId = _userId,
            Name = "Main account",
            AccountType = AccountType.Savings,
            Currency = Currency.INR,
        });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task CreateAndConfirm_RequiresSuggestionAndBuildsAuditedLedgerEntry()
    {
        var ruleId = await CreateRuleAsync();

        var before = await _service.GetSummaryAsync(new DateOnly(2026, 7, 19));

        var rule = Assert.Single(before.Rules);
        Assert.Equal(ruleId, rule.Id);
        Assert.Contains("Monthly on day 1", rule.Trigger);
        Assert.Contains("No bank payment is initiated", rule.ProposedAction);
        var suggestion = Assert.Single(before.Suggestions);
        Assert.Equal(new DateOnly(2026, 7, 1), suggestion.OccurrenceDate);
        Assert.Empty(_context.Transactions);

        var transactionId = await _service.ConfirmSuggestionAsync(
            ruleId,
            suggestion.OccurrenceDate);
        var confirmedAudit = await _context.AuditLogEntries
            .SingleAsync(item => item.Action == "CashFlowSuggestionConfirmed");
        confirmedAudit.CreatedAtUtc = Now.AddYears(-1).UtcDateTime;
        var legacyRuleId = Guid.NewGuid();
        _context.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = legacyRuleId,
            AccountId = _accountId,
            Amount = 10m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "legacy",
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 7, 5),
            LastGeneratedDate = new DateOnly(2026, 7, 5),
            DayOfMonth = 5,
            IsActive = false,
            CreatedAtUtc = Now.UtcDateTime,
        });
        var legacyTransactionId = Guid.NewGuid();
        _context.Transactions.Add(new Transaction
        {
            Id = legacyTransactionId,
            AccountId = _accountId,
            Amount = 10m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "legacy",
            TransactionDate = new DateOnly(2026, 7, 5),
            RecurringTransactionId = legacyRuleId,
            CreatedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var after = await _service.GetSummaryAsync(new DateOnly(2026, 7, 19));

        var transaction = await _context.Transactions
            .Include(item => item.LedgerEntries)
            .SingleAsync(item => item.Id == transactionId);
        Assert.Equal(transactionId, transaction.Id);
        var posting = Assert.Single(transaction.LedgerEntries);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(_accountId, posting.AccountId);
        Assert.Equal(transaction.Amount, posting.Amount);
        Assert.Equal(transaction.Currency, posting.Currency);
        Assert.Equal(1, after.TimeReclaimed.HandledEventCount);
        Assert.Equal(8, after.TimeReclaimed.EstimatedMinutes);
        var audit = Assert.Single(after.AuditHistory, item => item.Action == "Confirmed");
        Assert.True(audit.CanUndo);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UndoConfirmedOccurrenceAsync(legacyTransactionId));
    }

    [Fact]
    public async Task ConfirmSuggestion_RejectsFutureAndStaleOccurrence()
    {
        var ruleId = await CreateRuleAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ConfirmSuggestionAsync(ruleId, new DateOnly(2026, 8, 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ConfirmSuggestionAsync(ruleId, new DateOnly(2026, 7, 2)));
    }

    [Fact]
    public async Task UndoConfirmedOccurrence_RemovesLedgerEntryAndRestoresSuggestion()
    {
        var ruleId = await CreateRuleAsync();
        var transactionId = await _service.ConfirmSuggestionAsync(
            ruleId,
            new DateOnly(2026, 7, 1));

        await _service.UndoConfirmedOccurrenceAsync(transactionId);
        _context.ChangeTracker.Clear();
        var summary = await _service.GetSummaryAsync(new DateOnly(2026, 7, 19));

        Assert.Empty(_context.Transactions);
        Assert.Equal(new DateOnly(2026, 7, 1), Assert.Single(summary.Suggestions).OccurrenceDate);
        Assert.Equal(0, summary.TimeReclaimed.HandledEventCount);
        Assert.Contains(summary.AuditHistory, item => item.Action == "Undone");
        Assert.DoesNotContain(summary.AuditHistory, item => item.CanUndo);
    }

    [Fact]
    public async Task UndoConfirmedOccurrence_OnlyAllowsLatestRuleOccurrence()
    {
        var ruleId = await CreateRuleAsync(Frequency.Weekly, dayOfMonth: null);
        var firstId = await _service.ConfirmSuggestionAsync(ruleId, new DateOnly(2026, 7, 1));
        var secondId = await _service.ConfirmSuggestionAsync(ruleId, new DateOnly(2026, 7, 8));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UndoConfirmedOccurrenceAsync(firstId));

        await _service.UndoConfirmedOccurrenceAsync(secondId);
        Assert.NotNull(await _context.Transactions.FindAsync(firstId));
        Assert.Null(await _context.Transactions.FindAsync(secondId));
    }

    [Fact]
    public async Task SetRuleEnabledAsync_PausesAndRestoresSuggestionsWithAudit()
    {
        var ruleId = await CreateRuleAsync();

        await _service.SetRuleEnabledAsync(ruleId, false);
        var paused = await _service.GetSummaryAsync(new DateOnly(2026, 7, 19));
        Assert.Empty(paused.Suggestions);
        Assert.False(Assert.Single(paused.Rules).IsEnabled);

        await _service.SetRuleEnabledAsync(ruleId, true);
        var enabled = await _service.GetSummaryAsync(new DateOnly(2026, 7, 19));
        Assert.Single(enabled.Suggestions);
        Assert.Contains(enabled.AuditHistory, item => item.Action == "Rule paused");
        Assert.Contains(enabled.AuditHistory, item => item.Action == "Rule enabled");
    }

    [Fact]
    public async Task CreateRuleAsync_RejectsTransferForeignAndArchivedAccounts()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateRuleAsync(
            Setup(_accountId) with { TransactionType = TransactionType.Transfer }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateRuleAsync(
            Setup(_accountId) with { Frequency = Frequency.Daily }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateRuleAsync(
            Setup(_accountId) with { Frequency = Frequency.Weekly, DayOfMonth = 1 }));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateRuleAsync(
            Setup(_accountId) with { Frequency = Frequency.Monthly, DayOfMonth = null }));

        var otherUserId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        _context.Accounts.Add(new Account
        {
            Id = otherAccountId,
            UserId = otherUserId,
            Name = "Other account",
            AccountType = AccountType.Savings,
        });
        var ownAccount = await _context.Accounts.FindAsync(_accountId);
        ownAccount!.IsArchived = true;
        await _context.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CreateRuleAsync(Setup(otherAccountId)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateRuleAsync(Setup(_accountId)));
    }

    [Fact]
    public async Task FinalOccurrence_DisablesRuleAndUndoReactivatesIt()
    {
        var ruleId = await _service.CreateRuleAsync(
            Setup(_accountId) with { EndDate = new DateOnly(2026, 7, 1) });

        var transactionId = await _service.ConfirmSuggestionAsync(
            ruleId,
            new DateOnly(2026, 7, 1));
        var completed = await _context.RecurringTransactions.FindAsync(ruleId);
        Assert.False(completed!.IsActive);

        _context.ChangeTracker.Clear();
        await _service.UndoConfirmedOccurrenceAsync(transactionId);
        var restored = await _context.RecurringTransactions.FindAsync(ruleId);
        Assert.True(restored!.IsActive);
    }

    private Task<Guid> CreateRuleAsync(
        Frequency frequency = Frequency.Monthly,
        int? dayOfMonth = 1)
        => _service.CreateRuleAsync(
            Setup(_accountId) with
            {
                Frequency = frequency,
                DayOfMonth = dayOfMonth,
            });

    private static CashFlowRuleSetupDto Setup(Guid accountId) => new(
        accountId,
        1500m,
        TransactionType.Expense,
        "utilities",
        Frequency.Monthly,
        new DateOnly(2026, 7, 1),
        "Monthly electricity",
        1);

    private sealed class FixedTimeProvider(DateTimeOffset localNow) : TimeProvider
    {
        private static readonly TimeZoneInfo IndiaTimeZone = TimeZoneInfo.CreateCustomTimeZone(
            "CashFlowAutomationTests-IST",
            TimeSpan.FromHours(5.5),
            "IST",
            "IST");

        public override DateTimeOffset GetUtcNow() => localNow.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => IndiaTimeZone;
    }
}
