using Kanakkupilla.Application.Services;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class TransactionServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly TransactionService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public TransactionServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var txRepo = new TransactionRepository(_context, TimeProvider.System);
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var tagRepo = new TagRepository(_context);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new TransactionService(
            txRepo,
            accountRepo,
            tagRepo,
            currentUser,
            new InlineUnitOfWork(),
            TimeProvider.System);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.Accounts.Add(new Account
        {
            Id = _accountId,
            UserId = _userId,
            Name = "Main",
            AccountType = AccountType.Savings
        });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private void ClearTracker() => _context.ChangeTracker.Clear();

    [Fact]
    public async Task AddAsync_CreatesTransaction()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1), "Lunch");

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(500m, dto.Amount);
        Assert.Equal("food", dto.Category);
        Assert.Equal("Main", dto.AccountName);
        var posting = Assert.Single(_context.LedgerEntries);
        Assert.Equal(id, posting.TransactionId);
        Assert.Equal(_accountId, posting.AccountId);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
    }

    [Fact]
    public async Task GetByIdAsync_UsesPresentationLabelWithoutChangingCanonicalCategory()
    {
        var id = await _service.AddAsync(
            _accountId,
            500m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 3, 1));
        var decoratedService = new TransactionService(
            new TransactionRepository(_context, TimeProvider.System),
            new AccountRepository(_context, TimeProvider.System),
            new TagRepository(_context),
            new CurrentUserProvider(new UserRepository(_context, TimeProvider.System)),
            new InlineUnitOfWork(),
            TimeProvider.System,
            new StubCategoryPresentationService(
                StubCategoryPresentationService.CreateItem(
                    TransactionType.Expense,
                    "food",
                    "Meals out")));

        var dto = await decoratedService.GetByIdAsync(id);

        Assert.NotNull(dto);
        Assert.Equal("food", dto.Category);
        Assert.Equal("Meals out", dto.CategoryDisplayName);
    }

    [Fact]
    public async Task AddAsync_WithTags_AssociatesTags()
    {
        var id = await _service.AddAsync(
            _accountId, 1000m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1),
            tagNames: new[] { "wedding", "party" });

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(2, dto.Tags.Count);
        Assert.Contains("wedding", dto.Tags);
        Assert.Contains("party", dto.Tags);
    }

    [Fact]
    public async Task AddAsync_WithSplits_PreservesOnePostingAndExactAllocations()
    {
        var id = await _service.AddAsync(
            _accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2025, 3, 1),
            splits:
            [
                new TransactionSplitInput("food", 650m),
                new TransactionSplitInput("transport", 350m),
            ]);

        ClearTracker();
        var dto = await _service.GetByIdAsync(id);

        Assert.NotNull(dto);
        Assert.True(dto.IsSplit);
        Assert.Equal("split", dto.Category);
        Assert.Collection(
            dto.Splits,
            split => Assert.Equal(("food", 650m), (split.Category, split.Amount)),
            split => Assert.Equal(("transport", 350m), (split.Category, split.Amount)));
        var posting = Assert.Single(_context.LedgerEntries);
        Assert.Equal(1_000m, posting.Amount);
    }

    [Fact]
    public async Task AddAsync_WithInvalidSplits_RejectsBeforePersistence()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddAsync(
            _accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2025, 3, 1),
            splits:
            [
                new TransactionSplitInput("food", 650m),
                new TransactionSplitInput("food", 300m),
            ]));

        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.TransactionSplits);
        Assert.Empty(_context.LedgerEntries);
    }

    [Fact]
    public async Task GetByDateRangeAsync_FiltersCorrectly()
    {
        await _service.AddAsync(_accountId, 100m, TransactionType.Expense, "food", new DateOnly(2025, 1, 15));
        await _service.AddAsync(_accountId, 200m, TransactionType.Expense, "food", new DateOnly(2025, 2, 15));
        await _service.AddAsync(_accountId, 300m, TransactionType.Expense, "food", new DateOnly(2025, 3, 15));

        var result = await _service.GetByDateRangeAsync(
            new DateOnly(2025, 2, 1), new DateOnly(2025, 2, 28));

        Assert.Single(result);
        Assert.Equal(200m, result[0].Amount);
    }

    [Fact]
    public async Task GetByDateRangeAsync_ReturnsTagsAndAppliesNormalizedFilters()
    {
        await _service.AddAsync(
            _accountId,
            200m,
            TransactionType.Expense,
            "Dining",
            new DateOnly(2025, 2, 15),
            note: "Sunday dinner",
            tagNames: ["Family"]);

        var result = await _service.GetByDateRangeAsync(
            new DateOnly(2025, 2, 1),
            new DateOnly(2025, 2, 28),
            category: " dining ",
            searchText: " family ");

        var transaction = Assert.Single(result);
        Assert.Equal(["Family"], transaction.Tags);
    }

    [Fact]
    public async Task GetByDateRangeAsync_RejectsInvalidRangeAndCrossProfileAccountFilter()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GetByDateRangeAsync(
            new DateOnly(2025, 3, 1),
            new DateOnly(2025, 2, 1)));

        var otherUserId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        var otherAccountId = AddAccount(otherUserId, "Other account", Currency.INR);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetByDateRangeAsync(
            new DateOnly(2025, 2, 1),
            new DateOnly(2025, 2, 28),
            accountId: otherAccountId));
    }

    [Fact]
    public async Task GetByDateRangeAsync_NoUser_ReturnsEmpty()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new TransactionService(
            new TransactionRepository(ctx, TimeProvider.System), new AccountRepository(ctx, TimeProvider.System),
            new TagRepository(ctx), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)),
            new InlineUnitOfWork(), TimeProvider.System);

        var result = await svc.GetByDateRangeAsync(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task UpdateAsync_AppendsReversalAndReplacementWithoutMutatingOriginal()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1));
        ClearTracker();

        await _service.CorrectAsync(id, _accountId, 750m, TransactionType.Expense,
            "dining", new DateOnly(2025, 3, 2), "Receipt correction", "Dinner");

        var original = await _service.GetByIdAsync(id);
        Assert.NotNull(original);
        Assert.Equal(500m, original.Amount);
        Assert.Equal("food", original.Category);
        Assert.True(original.IsCorrected);

        var reversal = Assert.Single(
            _context.Transactions,
            transaction => transaction.ReversalOfTransactionId == id);
        var replacement = Assert.Single(
            _context.Transactions,
            transaction => transaction.SupersedesTransactionId == id);
        Assert.Equal(500m, reversal.Amount);
        Assert.Equal(750m, replacement.Amount);
        Assert.Equal("dining", replacement.Category);
        Assert.Equal(new DateOnly(2025, 3, 2), replacement.TransactionDate);
        Assert.Equal(750m, _context.LedgerEntries.Sum(entry =>
            entry.Direction == LedgerDirection.Debit ? entry.Amount : -entry.Amount));
    }

    [Fact]
    public async Task DeleteAsync_AppendsExactVoidReversal()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1));

        await _service.VoidAsync(id, "Entered twice");

        var original = await _service.GetByIdAsync(id);
        Assert.NotNull(original);
        Assert.True(original.IsVoided);
        var reversal = Assert.Single(
            _context.Transactions,
            transaction => transaction.ReversalOfTransactionId == id);
        Assert.Equal(500m, reversal.Amount);
        Assert.Equal(
            0m,
            _context.LedgerEntries.Sum(entry =>
                entry.Direction == LedgerDirection.Debit ? entry.Amount : -entry.Amount));
    }

    [Fact]
    public async Task CorrectAsync_CopiesOriginalSplitsToReversalAndUsesReplacementSplits()
    {
        var id = await _service.AddAsync(
            _accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2025, 3, 1),
            splits:
            [
                new TransactionSplitInput("food", 600m),
                new TransactionSplitInput("transport", 400m),
            ]);
        ClearTracker();

        await _service.CorrectAsync(
            id,
            _accountId,
            1_200m,
            TransactionType.Expense,
            "split",
            new DateOnly(2025, 3, 2),
            "Allocation corrected",
            splits:
            [
                new TransactionSplitInput("food", 500m),
                new TransactionSplitInput("health", 700m),
            ]);
        ClearTracker();

        var rows = await _context.Transactions
            .Include(transaction => transaction.Splits)
            .ToListAsync();
        var reversal = Assert.Single(rows, transaction => transaction.ReversalOfTransactionId == id);
        var replacement = Assert.Single(rows, transaction => transaction.SupersedesTransactionId == id);
        Assert.Equal([600m, 400m], reversal.Splits.OrderBy(split => split.SortOrder).Select(split => split.Amount));
        Assert.Equal([500m, 700m], replacement.Splits.OrderBy(split => split.SortOrder).Select(split => split.Amount));
    }

    [Fact]
    public async Task OpeningBalance_IsVisibleButCannotBeUpdatedOrDeleted()
    {
        var accountRepository = new AccountRepository(_context, TimeProvider.System);
        var account = await accountRepository.GetByIdAsync(_accountId)
            ?? throw new Xunit.Sdk.XunitException("Expected seeded account.");
        account.InitialBalance = 4_000m;
        await accountRepository.UpdateAsync(account);
        ClearTracker();

        var opening = Assert.Single(_context.Transactions, transaction => transaction.IsOpeningBalance);
        var visible = await _service.GetByDateRangeAsync(
            opening.TransactionDate,
            opening.TransactionDate,
            _accountId);
        var dto = Assert.Single(visible);
        Assert.True(dto.IsOpeningBalance);
        Assert.Equal(opening.Id, dto.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CorrectAsync(
            opening.Id,
            _accountId,
            5_000m,
            TransactionType.Income,
            "opening-balance",
            opening.TransactionDate,
            "Opening correction"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.VoidAsync(opening.Id, "Opening void"));

        Assert.NotNull(await _context.Transactions.FindAsync(opening.Id));
    }

    [Fact]
    public async Task GetSpendingBreakdownAsync_GroupsByCategory()
    {
        await _service.AddAsync(_accountId, 500m, TransactionType.Expense, "food", new DateOnly(2025, 3, 1));
        await _service.AddAsync(_accountId, 300m, TransactionType.Expense, "transport", new DateOnly(2025, 3, 2));
        await _service.AddAsync(_accountId, 200m, TransactionType.Expense, "food", new DateOnly(2025, 3, 3));
        // Income should be excluded from breakdown
        await _service.AddAsync(_accountId, 50000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1));

        var result = await _service.GetSpendingBreakdownAsync(
            new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 31));

        Assert.Equal(2, result.Count);
        // Food = 700, Transport = 300 → food should be first (ordered desc)
        Assert.Equal("food", result[0].CategoryKey);
        Assert.Equal(700m, result[0].TotalAmount);
        Assert.Equal("transport", result[1].CategoryKey);
    }

    [Fact]
    public async Task CorrectAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.CorrectAsync(Guid.NewGuid(), _accountId, 100m, TransactionType.Expense,
                "food", new DateOnly(2025, 1, 1), "Missing transaction"));
    }

    [Fact]
    public async Task GetByIdAsync_NonExistent_ReturnsNull()
    {
        Assert.Null(await _service.GetByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task TransferAsync_ReconcilesBothAccountsAndTotal()
    {
        var destinationId = AddAccount(_userId, "Reserve", Currency.INR);

        var id = await _service.AddAsync(
            _accountId,
            300m,
            TransactionType.Transfer,
            "transfer",
            new DateOnly(2025, 3, 1),
            transferToAccountId: destinationId);

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(destinationId, dto.TransferToAccountId);
        Assert.Equal("Reserve", dto.TransferToAccountName);

        var postings = _context.LedgerEntries
            .Where(entry => entry.TransactionId == id)
            .ToList();
        Assert.Equal(2, postings.Count);
        Assert.Equal(
            postings.Single(entry => entry.Direction == LedgerDirection.Debit).Amount,
            postings.Single(entry => entry.Direction == LedgerDirection.Credit).Amount);

        var balances = await new AccountRepository(_context, TimeProvider.System)
            .GetCurrentBalancesAsync([_accountId, destinationId]);
        Assert.Equal(-300m, balances[_accountId]);
        Assert.Equal(300m, balances[destinationId]);
        Assert.Equal(0m, balances.Values.Sum());

        var from = new DateOnly(2025, 3, 1);
        var to = new DateOnly(2025, 3, 31);
        var sourceActivity = await _service.GetByDateRangeAsync(from, to, _accountId);
        var destinationActivity = await _service.GetByDateRangeAsync(from, to, destinationId);
        Assert.Single(sourceActivity);
        Assert.Single(destinationActivity);
        Assert.Equal(id, sourceActivity[0].Id);
        Assert.Equal(id, destinationActivity[0].Id);
    }

    [Fact]
    public async Task AddAsync_RejectsInvalidTransferShapes()
    {
        var destinationId = AddAccount(_userId, "Reserve", Currency.INR);

        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddAsync(
            _accountId, 100m, TransactionType.Transfer, "transfer", new DateOnly(2025, 1, 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddAsync(
            _accountId, 100m, TransactionType.Transfer, "transfer", new DateOnly(2025, 1, 1),
            transferToAccountId: _accountId));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddAsync(
            _accountId, 100m, TransactionType.Expense, "food", new DateOnly(2025, 1, 1),
            transferToAccountId: destinationId));
    }

    [Fact]
    public async Task AddAsync_RejectsCrossProfileAndCrossCurrencyAccounts()
    {
        var otherUserId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        var otherAccountId = AddAccount(otherUserId, "Other account", Currency.INR);
        var usdAccountId = AddAccount(_userId, "USD account", Currency.USD);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.AddAsync(
            otherAccountId, 100m, TransactionType.Expense, "food", new DateOnly(2025, 1, 1)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.AddAsync(
            _accountId, 100m, TransactionType.Transfer, "transfer", new DateOnly(2025, 1, 1),
            transferToAccountId: otherAccountId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.AddAsync(
            _accountId, 100m, TransactionType.Transfer, "transfer", new DateOnly(2025, 1, 1),
            transferToAccountId: usdAccountId));
    }

    [Fact]
    public async Task AddAsync_RejectsArchivedAccount()
    {
        var archivedId = AddAccount(_userId, "Archived", Currency.INR, isArchived: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.AddAsync(
            archivedId, 100m, TransactionType.Expense, "food", new DateOnly(2025, 1, 1)));
    }

    [Fact]
    public async Task UpdateAsync_CanAppendTransferReplacementWithNormalizedTags()
    {
        var destinationId = AddAccount(_userId, "Reserve", Currency.INR);
        var id = await _service.AddAsync(
            _accountId, 100m, TransactionType.Expense, " food ", new DateOnly(2025, 1, 1),
            note: " first ", tagNames: ["Travel", "travel"]);

        await _service.CorrectAsync(
            id,
            _accountId,
            125m,
            TransactionType.Transfer,
            " transfer ",
            new DateOnly(2025, 1, 2),
            "Transfer correction",
            note: " moved ",
            transferToAccountId: destinationId,
            tagNames: ["Reserve"]);

        var replacementId = Assert.Single(
            _context.Transactions,
            transaction => transaction.SupersedesTransactionId == id).Id;
        var dto = await _service.GetByIdAsync(replacementId);
        Assert.NotNull(dto);
        Assert.Equal("transfer", dto.Category);
        Assert.Equal("moved", dto.Note);
        Assert.Equal(destinationId, dto.TransferToAccountId);
        Assert.Equal(["Reserve"], dto.Tags);
        Assert.Equal(3, _context.TransactionTags.Count());
        var postings = _context.LedgerEntries
            .Where(entry => entry.TransactionId == replacementId)
            .ToList();
        Assert.Equal(2, postings.Count);
        Assert.Contains(postings, entry =>
            entry.AccountId == _accountId && entry.Direction == LedgerDirection.Debit);
        Assert.Contains(postings, entry =>
            entry.AccountId == destinationId && entry.Direction == LedgerDirection.Credit);
    }

    [Fact]
    public async Task GetUpdateAndDeleteAsync_DoNotCrossProfileBoundary()
    {
        var otherUserId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        var otherAccountId = AddAccount(otherUserId, "Other account", Currency.INR);
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = otherAccountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2025, 1, 1),
        };
        _context.Transactions.Add(transaction);
        _context.SaveChanges();
        ClearTracker();

        Assert.Null(await _service.GetByIdAsync(transaction.Id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.CorrectAsync(
            transaction.Id,
            _accountId,
            100m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            "Cross-profile correction"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.VoidAsync(transaction.Id, "Cross-profile void"));
        Assert.NotNull(await _context.Transactions.FindAsync(transaction.Id));
    }

    [Fact]
    public async Task CorrectAndVoidAsync_RejectConfirmedCashFlowOccurrence()
    {
        var rule = new RecurringTransaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "utilities",
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2025, 1, 1),
        };
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "utilities",
            TransactionDate = new DateOnly(2025, 1, 1),
            RecurringTransactionId = rule.Id,
        };
        _context.RecurringTransactions.Add(rule);
        _context.Transactions.Add(transaction);
        await _context.SaveChangesAsync();
        ClearTracker();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CorrectAsync(
            transaction.Id,
            _accountId,
            125m,
            TransactionType.Expense,
            "utilities",
            transaction.TransactionDate,
            "Generated correction"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.VoidAsync(transaction.Id, "Generated void"));
        Assert.NotNull(await _context.Transactions.FindAsync(transaction.Id));
    }

    [Fact]
    public async Task CorrectAsync_RequiresReasonAndRejectsASecondCorrectionOfTheSameRecord()
    {
        var id = await _service.AddAsync(
            _accountId,
            100m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1));

        await Assert.ThrowsAsync<ArgumentException>(() => _service.CorrectAsync(
            id,
            _accountId,
            125m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            " "));

        await _service.CorrectAsync(
            id,
            _accountId,
            125m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            "Receipt showed a different amount.");
        ClearTracker();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CorrectAsync(
            id,
            _accountId,
            150m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            "Trying again."));
    }

    [Fact]
    public async Task VoidAsync_ReversesBothSidesOfATransferAndPreservesReason()
    {
        var destinationId = AddAccount(_userId, "Reserve", Currency.INR);
        var id = await _service.AddAsync(
            _accountId,
            300m,
            TransactionType.Transfer,
            "transfer",
            new DateOnly(2025, 1, 1),
            transferToAccountId: destinationId);

        await _service.VoidAsync(id, "Transfer was entered twice.");

        var balances = await new AccountRepository(_context, TimeProvider.System)
            .GetCurrentBalancesAsync([_accountId, destinationId]);
        Assert.Equal(0m, balances[_accountId]);
        Assert.Equal(0m, balances[destinationId]);
        var reversal = Assert.Single(
            _context.Transactions,
            transaction => transaction.ReversalOfTransactionId == id);
        Assert.Equal("Transfer was entered twice.", reversal.CorrectionReason);
        Assert.Contains(reversal.LedgerEntries, entry =>
            entry.AccountId == _accountId && entry.Direction == LedgerDirection.Credit);
        Assert.Contains(reversal.LedgerEntries, entry =>
            entry.AccountId == destinationId && entry.Direction == LedgerDirection.Debit);
    }

    private Guid AddAccount(
        Guid userId,
        string name,
        Currency currency,
        bool isArchived = false)
    {
        var id = Guid.NewGuid();
        _context.Accounts.Add(new Account
        {
            Id = id,
            UserId = userId,
            Name = name,
            AccountType = AccountType.Savings,
            Currency = currency,
            IsArchived = isArchived,
        });
        _context.SaveChanges();
        return id;
    }
}
