using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class ExportServiceTests
{
    private static readonly DateOnly ReportDate = new(2026, 7, 19);

    [Fact]
    public async Task ExportToCsvAsync_LabelsOpeningBalanceProvenance()
    {
        var service = CreateService();
        await using var destination = new MemoryStream();

        await service.ExportToCsvAsync(destination, ReportDate, ReportDate);

        var csv = Encoding.UTF8.GetString(destination.ToArray());
        Assert.Contains(
            "Account,Source,Correction status,Correction reason,Note",
            csv,
            StringComparison.Ordinal);
        Assert.Contains("Opening balance", csv, StringComparison.Ordinal);
        Assert.Contains("Recorded transaction", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportToPdfAsync_ListsOpeningBalanceButExcludesItFromTotals()
    {
        var service = CreateService();
        await using var destination = new MemoryStream();

        await service.ExportToPdfAsync(destination, ReportDate, ReportDate);

        var pdf = Encoding.ASCII.GetString(destination.ToArray());
        Assert.Contains("Total Income:  USD 100.00", pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("Total Income:  USD 1,100.00", pdf, StringComparison.Ordinal);
        Assert.Contains("Opening", pdf, StringComparison.Ordinal);
        Assert.Contains("opening-balance", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exports_PreserveAuditRowsButTotalOnlyCurrentReplacement()
    {
        var originalId = Guid.NewGuid();
        var correctedAt = new DateTime(2026, 7, 19, 8, 0, 0, DateTimeKind.Utc);
        var transactions = new[]
        {
            CreateCorrectionTransaction(originalId, 100m, isCorrected: true, correctionReason: "Receipt"),
            CreateCorrectionTransaction(
                Guid.NewGuid(),
                100m,
                isReversal: true,
                correctionReason: "Receipt",
                correctedAt: correctedAt),
            CreateCorrectionTransaction(
                Guid.NewGuid(),
                120m,
                isReplacement: true,
                correctionReason: "Receipt",
                correctedAt: correctedAt),
        };
        var service = new ExportService(new StubTransactionService(transactions), TimeProvider.System);
        await using var csvDestination = new MemoryStream();
        await using var pdfDestination = new MemoryStream();

        await service.ExportToCsvAsync(csvDestination, ReportDate, ReportDate);
        await service.ExportToPdfAsync(pdfDestination, ReportDate, ReportDate);

        var csv = Encoding.UTF8.GetString(csvDestination.ToArray());
        Assert.Contains("Corrected original,Receipt", csv, StringComparison.Ordinal);
        Assert.Contains("Reversal,Receipt", csv, StringComparison.Ordinal);
        Assert.Contains("Replacement,Receipt", csv, StringComparison.Ordinal);
        var pdf = Encoding.ASCII.GetString(pdfDestination.ToArray());
        Assert.Contains("Total Income:  USD 120.00", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportToCsvAsync_PreservesSplitAllocationEvidence()
    {
        var transaction = new TransactionDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Main",
            1_000m,
            Currency.INR,
            TransactionType.Expense,
            "split",
            "Split transaction",
            null,
            ReportDate,
            [],
            false,
            SplitAllocations:
            [
                new TransactionSplitDto(Guid.NewGuid(), "food", "Food & Dining", 650m, 0),
                new TransactionSplitDto(Guid.NewGuid(), "transport", "Transport", 350m, 1),
            ]);
        var service = new ExportService(new StubTransactionService([transaction]), TimeProvider.System);
        await using var destination = new MemoryStream();

        await service.ExportToCsvAsync(destination, ReportDate, ReportDate);

        var csv = Encoding.UTF8.GetString(destination.ToArray());
        Assert.Contains("Split allocations", csv, StringComparison.Ordinal);
        Assert.Contains("Food & Dining: 650.00; Transport: 350.00", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportToCsvAsync_LabelsStatementProvenanceAndNeutralizesSpreadsheetFormulas()
    {
        var transaction = new TransactionDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Main",
            100m,
            Currency.INR,
            TransactionType.Expense,
            "food",
            "Food",
            "=HYPERLINK(\"https://invalid.example\")",
            ReportDate,
            ["@SUM(A1:A2)"],
            false,
            IsStatementImported: true,
            StatementReference: "BANK-REF-1");
        var service = new ExportService(new StubTransactionService([transaction]), TimeProvider.System);
        await using var destination = new MemoryStream();

        await service.ExportToCsvAsync(destination, ReportDate, ReportDate);

        var csv = Encoding.UTF8.GetString(destination.ToArray());
        Assert.Contains("Statement import: BANK-REF-1", csv, StringComparison.Ordinal);
        Assert.Contains("'=HYPERLINK", csv, StringComparison.Ordinal);
        Assert.Contains("'@SUM", csv, StringComparison.Ordinal);
    }

    private static ExportService CreateService()
        => new(
            new StubTransactionService(
            [
                CreateTransaction(1_000m, "opening-balance", true),
                CreateTransaction(100m, "salary", false),
            ]),
            TimeProvider.System);

    private static TransactionDto CreateTransaction(
        decimal amount,
        string category,
        bool isOpeningBalance)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Main",
            amount,
            Currency.USD,
            TransactionType.Income,
            category,
            category,
            null,
            ReportDate,
            [],
            false,
            IsOpeningBalance: isOpeningBalance);

    private static TransactionDto CreateCorrectionTransaction(
        Guid id,
        decimal amount,
        bool isReversal = false,
        bool isReplacement = false,
        bool isCorrected = false,
        string? correctionReason = null,
        DateTime? correctedAt = null)
        => new(
            id,
            Guid.NewGuid(),
            "Main",
            amount,
            Currency.USD,
            TransactionType.Income,
            "salary",
            "Salary",
            null,
            ReportDate,
            [],
            false,
            IsReversal: isReversal,
            IsReplacement: isReplacement,
            IsCorrected: isCorrected,
            CorrectionReason: correctionReason,
            CorrectionRecordedAtUtc: correctedAt);

    private sealed class StubTransactionService(IReadOnlyList<TransactionDto> transactions)
        : ITransactionService
    {
        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(transactions.FirstOrDefault(transaction => transaction.Id == id));

        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
            => Task.FromResult(transactions);

        public Task<Guid> AddAsync(
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task CorrectAsync(
            Guid id,
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string correctionReason,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
