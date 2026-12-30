using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.SyntheticUiPreview;

/// <summary>One volatile demo state. No repository, file, credential, native or HTTP dependency.</summary>
public sealed class SyntheticFinanceAdapter : ITransactionService, IAccountService, ITransactionCaptureService
{
    public static readonly Guid AccountId = Guid.Parse("47111111-1111-4111-8111-111111111111");
    private readonly object _sync = new();
    private readonly List<TransactionDto> _transactions;
    private TransactionCaptureDefaultDto? _default;
    public const decimal OpeningBalance = 1000m;

    public SyntheticFinanceAdapter(TimeProvider clock)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        _transactions = [new(Guid.Parse("47222222-2222-4222-8222-222222222222"), AccountId,
            "SYNTHETIC cash", 105m, Currency.INR, TransactionType.Expense, "food", "Food",
            "Synthetic seed: no bank or saved history", today, ["synthetic"], false)];
    }

    public IReadOnlyList<TransactionDto> Snapshot()
    {
        lock (_sync) return _transactions.ToArray();
    }

    public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(DateOnly from, DateOnly to,
        Guid? accountId = null, TransactionType? type = null, string? category = null,
        string? searchText = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var query = Snapshot().Where(row => row.TransactionDate >= from && row.TransactionDate <= to
            && (accountId is null || row.AccountId == accountId)
            && (type is null || row.TransactionType == type)
            && (string.IsNullOrWhiteSpace(category) || row.Category == category));
        if (!string.IsNullOrWhiteSpace(searchText))
            query = query.Where(row => string.Join(" ", row.CategoryDisplayName, row.Note,
                string.Join(" ", row.Tags)).Contains(searchText.Trim(), StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<IReadOnlyList<TransactionDto>>(query.OrderByDescending(row => row.TransactionDate).ToArray());
    }

    Task<TransactionDto?> ITransactionService.GetByIdAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Snapshot().FirstOrDefault(row => row.Id == id));
    }

    public Task<Guid> AddAsync(Guid accountId, decimal amount, TransactionType type, string category,
        DateOnly date, string? note = null, Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null, IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (accountId != AccountId || type != TransactionType.Expense || transferToAccountId is not null
            || splits is { Count: > 0 }) return Unsupported<Guid>("Only an unsplit manual Expense on SYNTHETIC cash is available.");
        if (amount <= 0 || amount > TransactionCaptureService.MaximumAmount
            || decimal.Round(amount, 2) != amount || string.IsNullOrWhiteSpace(category))
            return Task.FromException<Guid>(new ArgumentException("Enter a positive two-decimal amount and category."));
        var id = Guid.NewGuid();
        var tags = tagNames?.ToArray() ?? [];
        var row = new TransactionDto(id, AccountId, "SYNTHETIC cash", amount, Currency.INR,
            TransactionType.Expense, category, category, note, date, tags, false);
        lock (_sync) _transactions.Add(row);
        return Task.FromResult(id);
    }

    public Task CorrectAsync(Guid id, Guid accountId, decimal amount, TransactionType type, string category,
        DateOnly date, string correctionReason, string? note = null, Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null, IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default) => Unsupported("Corrections are outside this synthetic preview.");
    public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
        => Unsupported("Voiding is outside this synthetic preview.");
    public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(DateOnly from, DateOnly to,
        CancellationToken ct = default) => Unsupported<IReadOnlyList<CategorySummaryDto>>("Reports are outside this synthetic preview.");

    public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<AccountSummaryDto>>([Account()]);
    }
    Task<AccountSummaryDto?> IAccountService.GetByIdAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<AccountSummaryDto?>(id == AccountId ? Account() : null);
    }
    private AccountSummaryDto Account() => new(AccountId, "SYNTHETIC cash", AccountType.Cash, Currency.INR,
        OpeningBalance - Snapshot().Sum(row => row.Amount), null, false, 0);
    public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Account().CurrentBalance);
    }
    public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance,
        Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default)
        => Unsupported<Guid>("Account writes are outside this synthetic preview.");
    public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null,
        CancellationToken ct = default) => Unsupported("Account writes are outside this synthetic preview.");
    public Task ArchiveAsync(Guid id, CancellationToken ct = default) => Unsupported("Account writes are outside this synthetic preview.");
    public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
        => Unsupported<AccountDeletionResult>("Account writes are outside this synthetic preview.");

    public Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync) return Task.FromResult(new TransactionCaptureStateDto(_default is null ? [] : [_default], []));
    }
    public Task RememberDefaultAsync(TransactionType transactionType, Guid accountId, string category,
        Guid? transferToAccountId = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (transactionType != TransactionType.Expense || accountId != AccountId || transferToAccountId is not null)
            return Unsupported("Only manual Expense defaults are available in memory.");
        lock (_sync) _default = new(transactionType, accountId, category, null);
        return Task.CompletedTask;
    }
    public Task<TransactionCaptureTemplateDto> SaveTemplateAsync(string name, decimal amount,
        TransactionType transactionType, Guid accountId, string category, Guid? transferToAccountId = null,
        CancellationToken ct = default) => Unsupported<TransactionCaptureTemplateDto>("Templates are outside this synthetic preview.");
    public Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
        => Unsupported("Templates are outside this synthetic preview.");
    private static Task Unsupported(string reason) => Task.FromException(new NotSupportedException(reason));
    private static Task<T> Unsupported<T>(string reason) => Task.FromException<T>(new NotSupportedException(reason));
}
