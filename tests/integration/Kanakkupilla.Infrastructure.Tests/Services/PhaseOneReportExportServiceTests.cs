using System.IO.Compression;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class PhaseOneReportExportServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly PhaseOneReportExportService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public PhaseOneReportExportServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User
        {
            Id = _userId,
            DisplayName = "Report",
            HasCompletedSetup = true,
        });
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Savings",
            AccountType = AccountType.Savings,
            InitialBalance = 50000m,
        };
        _context.Accounts.Add(account);
        _context.Transactions.Add(OpeningBalanceTransactionFactory.Create(
            account,
            DateOnly.FromDateTime(account.CreatedAtUtc),
            account.CreatedAtUtc));
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Salary",
            Amount = 90000m,
            GrossAmount = 120000m,
            TaxWithheldAmount = 20000m,
        });
        _context.SaveChanges();

        var phaseRepo = new PhaseOneRepository(_context, TimeProvider.System);
        var userRepo = new UserRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(userRepo);
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var goalRepo = new GoalRepository(_context, TimeProvider.System);
        var goalService = new GoalService(
            goalRepo,
            new GoalRevisionRepository(_context),
            new RecurringContributionRepository(_context),
            phaseRepo,
            currentUser,
            new InlineUnitOfWork(),
            TimeProvider.System);
        var balanceSheet = new BalanceSheetService(
            currentUser,
            new BalanceSheetRepository(_context),
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            TimeProvider.System);
        var dashboard = new PhaseOneDashboardService(
            currentUser,
            accountRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalRepo,
            balanceSheet,
            TimeProvider.System);
        var plan = new PhaseOnePlanService(
            dashboard,
            currentUser,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            phaseRepo,
            goalService,
            goalRepo,
            accountRepo,
            TimeProvider.System,
            new SubscriptionHistoryRepository(_context),
            new EfUnitOfWork(_context));
        var reports = new ReportService(
            new TransactionRepository(_context, TimeProvider.System),
            currentUser,
            phaseRepo);
        _service = new PhaseOneReportExportService(reports, dashboard, plan, TimeProvider.System);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task ExportSummaryXlsxAsync_WritesOpenXmlWorkbook()
    {
        await using var stream = new MemoryStream();

        await _service.ExportSummaryXlsxAsync(stream);

        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/sheet1.xml"));
    }

    [Fact]
    public async Task ExportSummaryCsvAsync_SeparatesRecordedActualsFromPlannedRecurringAmounts()
    {
        await using var stream = new MemoryStream();

        await _service.ExportSummaryCsvAsync(stream);

        var csv = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("Recorded income,INR 0.00", csv);
        Assert.Contains("Planned recurring income,INR 90000.00", csv);
        Assert.Contains("Recorded-data snapshot,", csv);
        Assert.Contains("recorded-data-v1; unvalidated product index", csv);
        Assert.Contains("not the CFPB Financial Well-Being Scale", csv);
        Assert.Contains("not a credit score or lending decision", csv);
        Assert.Contains("not a household comparison", csv);
        Assert.Contains("not personalized advice", csv);
        Assert.DoesNotContain("Health score,", csv);
        Assert.DoesNotContain("Monthly income,INR 90000.00", csv);
    }
}
