using System.Data.Common;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Infrastructure.Services.Startup;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.ExchangeRates;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("cancel")]
    [InlineData("retire")]
    public async Task ActualOpenOutcome_RetainsOriginalTaskAcrossItsHeldSuccessCancellationOrRetirement(string finish)
    {
        var opening = new HeldOriginalConnectionOpening();
        await using var fixture = await Fixture.CreateAsync(openThroughContext: true, openingObserver: opening);
        using var cancellation = new CancellationTokenSource();
        opening.Armed = true;
        var originalRequest = fixture.Requests.CaptureRequest(fixture.Admission);
        var actualLoad = fixture.Loan.OpenAndVerifyAsync(originalRequest, cancellation.Token);
        Exception? observationFailure = null;
        Exception? actualObservedFailure = null;
        try
        {
            await opening.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var actualOpen = Assert.IsType<OriginalSqlOperationOutcome>(fixture.Loan.ActualOpenOperation);
            Assert.Same(fixture.Loan, actualOpen.OriginalProducer);
            Assert.Same(fixture.Connection, actualOpen.ActualReceiver);
            Assert.Equal(OriginalSqlOperationKind.Open, actualOpen.Kind);
            Assert.True(actualOpen.Entered);
            Assert.True(actualOpen.ReturnReceived);
            Assert.NotNull(actualOpen.OriginalTask);
            Assert.False(actualOpen.Returned);
            Assert.False(actualOpen.OriginalTask!.IsCompleted);
            Assert.Null(fixture.Loan.ActualHandleOperation); // No handle read while the SAME real Open is suspended.
            if (finish == "retire")
            {
                fixture.Loan.Dispose();
                var actualReturn = fixture.Loan.ActualBorrowerReturn;
                Assert.True(actualReturn!.Returned);
                Assert.False(actualOpen.Returned); // Borrower retirement did not join the physical Open.
                opening.Release.SetResult();
                actualObservedFailure = await Assert.ThrowsAsync<InvalidOperationException>(() => actualLoad);
                Assert.True(actualOpen.Returned); // SAME actual EF call returned despite the retired borrower.
                Assert.Null(actualOpen.OriginalFailure);
                Assert.True(actualOpen.OriginalTask.IsCompletedSuccessfully);
                Assert.Null(fixture.Loan.ActualHandleOperation);
                Assert.Null(fixture.Loan.ActualReceivedHandle);
                Assert.Same(actualReturn, fixture.Loan.ActualBorrowerReturn);
                Assert.Equal(System.Data.ConnectionState.Open, fixture.Connection.State);
            }
            else if (finish == "cancel")
            {
                cancellation.Cancel();
                actualObservedFailure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => actualLoad);
                Assert.Same(actualObservedFailure, actualOpen.OriginalFailure);
                Assert.False(actualOpen.Returned);
                Assert.True(actualOpen.OriginalTask.IsCanceled);
                Assert.Null(fixture.Loan.ActualReceivedHandle);
            }
            else
            {
                opening.Release.SetResult();
                await actualLoad;
                Assert.True(actualOpen.Returned);
                Assert.Same(fixture.Connection, actualOpen.ActualReturnedResource);
                Assert.Null(actualOpen.OriginalFailure);
                Assert.Same(fixture.Connection.Handle, fixture.Loan.ActualReceivedHandle);
                Assert.True(fixture.Loan.ActualHandleOperation!.Returned);
                fixture.Loan.Dispose();
                var actualReturn = fixture.Loan.ActualBorrowerReturn;
                Assert.NotNull(actualReturn);
                Assert.True(actualReturn!.Returned);
                Assert.Equal(OriginalSqlOperationKind.BorrowerReturn, actualReturn.Kind);
                Assert.Equal(System.Data.ConnectionState.Open, fixture.Connection.State); // Borrower did not close EF's owner.
                fixture.Loan.Dispose();
                Assert.Same(actualReturn, fixture.Loan.ActualBorrowerReturn);
            }
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            opening.Release.TrySetResult();
            try { await actualLoad; }
            catch (Exception settlementFailure)
            {
                if (actualObservedFailure is null)
                    observationFailure = observationFailure is null ? settlementFailure
                        : new AggregateException(observationFailure, settlementFailure);
            }
            if (observationFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observationFailure).Throw();
        }
    }

    [Fact]
    public async Task ActualOpenFailure_IsRetainedBeforeAnyTypedHandleReception()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Connection.CloseAsync();
        fixture.Connection.ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Path.GetTempPath(), "missing-original-" + Guid.NewGuid().ToString("N"), "none.db"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        var request = fixture.Requests.CaptureRequest(fixture.Admission);
        var actual = fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None);
        var failure = await Assert.ThrowsAsync<SqliteException>(() => actual);
        var outcome = Assert.IsType<OriginalSqlOperationOutcome>(fixture.Loan.ActualOpenOperation);
        Assert.Same(failure, outcome.OriginalFailure);
        Assert.True(outcome.Entered);
        Assert.True(outcome.ReturnReceived);
        Assert.True(outcome.OriginalTask!.IsFaulted);
        Assert.False(outcome.Returned);
        Assert.Null(fixture.Loan.ActualHandleOperation);
        Assert.Null(fixture.Loan.ActualReceivedHandle);
    }

    private sealed class HeldOriginalConnectionOpening : DbConnectionInterceptor
    {
        public bool Armed { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!Armed) return result;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    [Theory]
    [InlineData("tips-daily-mark", "retirement")]
    [InlineData("tips-daily-mark", "replacement")]
    [InlineData("tips-daily-mark", "valid")]
    [InlineData("tips-daily-mark", "presentation")]
    [InlineData("tips-daily-reset", "retirement")]
    [InlineData("tips-daily-reset", "replacement")]
    [InlineData("tips-daily-reset", "valid")]
    [InlineData("tips-daily-reset", "presentation")]
    [InlineData("income-delete", "retirement")]
    [InlineData("income-delete", "replacement")]
    [InlineData("income-delete", "presentation")]
    [InlineData("income-delete", "valid")]
    [InlineData("income-delete", "cancellation")]
    [InlineData("loan-update", "retirement")]
    [InlineData("loan-update", "replacement")]
    [InlineData("loan-update", "presentation")]
    [InlineData("loan-update", "valid")]
    [InlineData("loan-update", "cancellation")]
    [InlineData("loan-delete", "retirement")]
    [InlineData("loan-delete", "replacement")]
    [InlineData("loan-delete", "presentation")]
    [InlineData("loan-delete", "valid")]
    [InlineData("loan-delete", "cancellation")]
    [InlineData("income-update", "retirement")]
    [InlineData("income-archive", "retirement")]
    [InlineData("setup-quick", "retirement")]
    [InlineData("setup-full", "retirement")]
    [InlineData("tips", "retirement")]
    [InlineData("income-update", "replacement")]
    [InlineData("income-archive", "replacement")]
    [InlineData("setup-quick", "replacement")]
    [InlineData("setup-full", "replacement")]
    [InlineData("tips", "replacement")]
    [InlineData("income-update", "presentation")]
    [InlineData("income-archive", "presentation")]
    [InlineData("setup-quick", "presentation")]
    [InlineData("setup-full", "presentation")]
    [InlineData("tips", "presentation")]
    [InlineData("income-update", "valid")]
    [InlineData("income-archive", "valid")]
    [InlineData("setup-quick", "valid")]
    [InlineData("setup-full", "valid")]
    [InlineData("tips", "valid")]
    [InlineData("income-update", "cancellation")]
    [InlineData("income-archive", "cancellation")]
    [InlineData("setup-quick", "cancellation")]
    [InlineData("setup-full", "cancellation")]
    [InlineData("tips", "cancellation")]
    [InlineData("setup-quick", "existing")]
    [InlineData("setup-full", "existing")]
    [InlineData("setup-quick", "no-user")]
    [InlineData("setup-full", "no-user")]
    public async Task Ordinary_repository_saves_recheck_the_same_loan_after_original_caller_awaits(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var admitted = new RetainedPostskipAlertWork(work); // Existing observer returns the actual work envelope.
        var clock = new AccountMutationTimeProvider();
        var cancellation = new CancellationTokenSource();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null, verification = null;
        DatabaseRequestConnection? loan = null;
        GatedOrdinaryIncomeRepository? incomes = null;
        GatedOrdinaryLoanRepository? loanRepository = null;
        Task<LoanEmi?>? selectedLoanTask = null;
        GatedOrdinaryGoalRepository? goals = null;
        RetainedOrdinaryProgressRepository? progress = null;
        RetainedOrdinaryTipRepository? tips = null;
        GatedPreferenceUserRepository? noWriteUsers = null;
        RetainedOrdinaryManifestStream? stream = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servicePublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, body = null, serviceTask = null;
        Task<User?>? selection = null;
        Task<IncomeSource?>? trackedIncome = null;
        Task<QuickStartProgressDto>? quickTask = null;
        Task<SetupProgressDto>? fullTask = null;
        Task<IReadOnlyList<DailyTipDto>>? dailyTipsTask = null;
        var dailyTips = route is "tips-daily-mark" or "tips-daily-reset";
        Guid? selectedUser = null;
        CancellationToken operationToken = default;
        Exception? observationFailure = null;
        var expectedFailures = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var observedReadCancellations = new Dictionary<Task, (CancellationToken Token, TaskStatus Status)>(ReferenceEqualityComparer.Instance);
        List<Exception> failures = [];
        var noWrite = change is "existing" or "no-user";
        try
        {
            var seeds = await SeedOrdinarySaveRowsAsync(fixture.Context, clock, change);
            if (dailyTips)
            {
                var resetNeeded = route == "tips-daily-reset";
                foreach (var row in await fixture.Context.FinancialTips.ToListAsync())
                {
                    row.IsShown = resetNeeded;
                    row.ShownDate = resetNeeded ? new DateOnly(2026, 9, 30) : null;
                }
                fixture.Context.FinancialTips.Add(new FinancialTip
                {
                    Id = 4103,
                    Category = "budgeting",
                    Title = "Third original daily tip",
                    Content = "Third original daily content",
                    IsShown = resetNeeded,
                    ShownDate = resetNeeded ? new DateOnly(2026, 9, 30) : null
                });
                await fixture.Context.SaveChangesAsync(); // Three factual candidates make random selection deterministic as a set.
            }
            fixture.Context.ChangeTracker.Clear();
            var beforeIncome = await ReadOrdinaryIncomeRowsAsync(fixture.Context);
            var beforeProgress = await ReadOrdinaryProgressRowsAsync(fixture.Context);
            var beforeTips = await ReadOrdinaryTipRowsAsync(fixture.Context);
            var beforeAccounts = await ReadAccountStateAsync(fixture.Context);
            var beforeUsers = await ReadPreferenceUserRowsAsync(fixture.Context);
            var beforeSchedules = await ReadRecurringSkipScheduleControlsAsync(fixture.Context);
            var beforeGoals = await ReadOrdinaryGoalRowsAsync(fixture.Context);
            var beforeSkips = await ReadRecurringSkipRowsAsync(fixture.Context);
            var beforeHistory = ReadOriginalMainHistory(fixture.Connection);
            stream = new RetainedOrdinaryManifestStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
                """
                {"schemaVersion":1,"contentVersion":"1.0.0","locale":"en-IN","status":"approved",
                 "reviewedOn":"2026-10-01","reviewOwner":"Synthetic source regression","adviceBoundary":"Education only",
                 "sources":[{"id":"source","publisher":"Synthetic","title":"Original source","url":"https://example.test/source","accessedOn":"2026-10-01"}],
                 "items":[{"id":4101,"category":"saving","title":"Revised retained title","content":"Revised retained content","sourceIds":["source"],"contextKeys":["local"]},
                          {"id":4103,"category":"budgeting","title":"New approved title","content":"New approved content","sourceIds":["source"],"contextKeys":["local"]}]}
                """)), entered, release);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddSingleton<IPinCredentialHasher, Argon2PinCredentialHasher>()
                .AddScoped(_ =>
                {
                    scopedContext = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    return scopedContext;
                })
                .AddScoped(services =>
                {
                    loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    return loan;
                })
                .AddScoped<PhaseOneRepository>()
                .AddScoped<IUserRepository>(services =>
                {
                    var real = new UserRepository(services.GetRequiredService<KanakkupillaDbContext>(), clock,
                        services.GetRequiredService<DatabaseRequestConnection>());
                    if (!noWrite) return real;
                    noWriteUsers = new GatedPreferenceUserRepository(real, entered, release);
                    return noWriteUsers;
                })
                .AddScoped<ICurrentUserProvider, CurrentUserProvider>()
                .AddScoped<IAccountRepository, AccountRepository>()
                .AddScoped<IIncomeSourceRepository>(services =>
                {
                    var real = services.GetRequiredService<PhaseOneRepository>();
                    if (!route.StartsWith("income-", StringComparison.Ordinal)) return real;
                    incomes = new GatedOrdinaryIncomeRepository(real,
                        services.GetRequiredService<KanakkupillaDbContext>(), entered, release);
                    return incomes;
                })
                .AddScoped<IGoalRepository>(services =>
                {
                    var real = new GoalRepository(services.GetRequiredService<KanakkupillaDbContext>(), clock);
                    if (!route.StartsWith("setup-", StringComparison.Ordinal) || noWrite) return real;
                    goals = new GatedOrdinaryGoalRepository(real, entered, release);
                    return goals;
                })
                .AddScoped<ISetupProgressRepository>(services =>
                {
                    progress = new RetainedOrdinaryProgressRepository(new SetupProgressRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(),
                        services.GetRequiredService<DatabaseRequestConnection>()));
                    return progress;
                })
                .AddScoped<IFinancialTipRepository>(services =>
                {
                    tips = new RetainedOrdinaryTipRepository(new FinancialTipRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(),
                        services.GetRequiredService<DatabaseRequestConnection>()),
                        dailyTips ? entered : null, dailyTips ? release : null);
                    return tips;
                })
                .AddScoped<ILoanEmiRepository>(services =>
                {
                    var actual = services.GetRequiredService<PhaseOneRepository>();
                    if (!route.StartsWith("loan-", StringComparison.Ordinal)) return actual;
                    loanRepository = new GatedOrdinaryLoanRepository(actual, entered, release);
                    return loanRepository;
                })
                .AddScoped<ISubscriptionRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IRecurringExpenseRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IFinancialAlertRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IAuditLogRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IGoalRevisionRepository, GoalRevisionRepository>()
                .AddScoped<ISubscriptionHistoryRepository, SubscriptionHistoryRepository>()
                .AddScoped<IUnitOfWork, EfUnitOfWork>()
                .AddScoped<IPhaseOneSetupService, PhaseOneSetupService>()
                .AddScoped<IDailyTipService, DailyTipService>()
                .AddScoped<IDatabaseInitializationService>(services => new DatabaseInitializationService(
                    services.GetRequiredService<KanakkupillaDbContext>(), services.GetRequiredService<IDailyTipService>(),
                    clock, fixture.Replacements, services.GetRequiredService<DatabaseRequestConnection>()))
                .AddScoped<IPhaseOnePlanService>(services =>
                {
                    var context = services.GetRequiredService<KanakkupillaDbContext>();
                    var owner = services.GetRequiredService<DatabaseRequestConnection>();
                    var phase = services.GetRequiredService<PhaseOneRepository>();
                    var users = services.GetRequiredService<ICurrentUserProvider>();
                    var accounts = services.GetRequiredService<IAccountRepository>();
                    var originalGoals = services.GetRequiredService<IGoalRepository>();
                    var balance = new BalanceSheetRepository(context, owner);
                    var contributions = new RecurringContributionRepository(context);
                    var unit = services.GetRequiredService<IUnitOfWork>();
                    var goalService = new GoalService(originalGoals, new GoalRevisionRepository(context),
                        contributions, phase, users, unit, clock);
                    var balanceService = new BalanceSheetService(users, balance, accounts, phase, phase, phase, clock);
                    var dashboard = new PhaseOneDashboardService(users, accounts, phase, phase, phase, phase,
                        phase, phase, phase, phase, originalGoals, balanceService, clock);
                    return new PhaseOnePlanService(dashboard, users,
                        services.GetRequiredService<ILoanEmiRepository>(), phase, phase,
                        services.GetRequiredService<IIncomeSourceRepository>(), phase, phase, phase, phase,
                        goalService, originalGoals, accounts, clock, new SubscriptionHistoryRepository(context), unit,
                        occurrenceSkips: new RecurringOccurrenceSkipRepository(context, owner),
                        loanEmiEvents: new LoanEmiServicingEventRepository(context));
                })
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, admitted, fixture.Requests);
            async Task InvokeIncomeAsync(IPhaseOnePlanService service, CancellationToken ct)
            {
                operationToken = ct;
                selection = new UserRepository(scopedContext!, clock, loan).GetAsync(ct);
                selectedUser = (await selection)!.Id; // Actual selected original row, never seeded-order authority.
                var id = seeds.IncomeIds[selectedUser.Value];
                trackedIncome = scopedContext!.IncomeSources.FindAsync([id], ct).AsTask();
                Assert.NotNull(await trackedIncome); // Existing tracked root exercises the original detach policy.
                serviceTask = route == "income-update"
                    ? service.UpdateIncomeSourceAsync(id, new IncomeSourceSetupDto("  Revised original income  ",
                        210m, Frequency.Monthly, 12, CreditAccountId: seeds.AccountIds[selectedUser.Value],
                        Currency: Currency.USD, EveryNMonths: 2, StartDate: new DateOnly(2026, 10, 1),
                        EndDate: new DateOnly(2027, 10, 1), GrossAmount: 250m, TaxWithheldAmount: 40m), ct)
                    : route == "income-delete" ? service.DeleteIncomeSourceAsync(id, ct)
                    : service.ArchiveIncomeSourceAsync(id, ct);
                servicePublished.TrySetResult();
                await serviceTask;
            }
            async Task InvokeLoanAsync(IPhaseOnePlanService service, CancellationToken ct)
            {
                operationToken = ct;
                selection = new UserRepository(scopedContext!, clock, loan).GetAsync(ct);
                selectedUser = (await selection)!.Id;
                var id = seeds.LoanIds[selectedUser.Value]; // Actual original selected user chooses the seeded target.
                selectedLoanTask = scopedContext!.LoanEmis.FindAsync([id], ct).AsTask();
                var original = await selectedLoanTask
                    ?? throw new InvalidOperationException("The original selected loan was absent.");
                serviceTask = route == "loan-update"
                    ? service.UpdateLoanEmiAsync(id, new LoanEmiSetupDto("  Revised original loan  ",
                        original.OutstandingAmount, original.EmiAmount, original.RemainingMonths,
                        original.DueDayOfMonth, original.AnnualInterestRate, original.DebitAccountId,
                        original.Currency, original.StartDate, original.EndDate), ct)
                    : service.DeleteLoanEmiAsync(id, ct);
                servicePublished.TrySetResult();
                await serviceTask;
            }
            async Task InvokeSetupAsync(IPhaseOneSetupService service, CancellationToken ct)
            {
                operationToken = ct;
                if (route == "setup-quick") { quickTask = service.GetQuickStartProgressAsync(ct); serviceTask = quickTask; }
                else { fullTask = service.GetProgressAsync(ct); serviceTask = fullTask; }
                servicePublished.TrySetResult(); // Typed original DTO task is assigned before readiness.
                await serviceTask;
            }
            async Task InvokeDailyTipsAsync(IDailyTipService service, CancellationToken ct)
            {
                operationToken = ct;
                dailyTipsTask = service.GetTodaysTipsAsync(ct);
                serviceTask = dailyTipsTask;
                servicePublished.TrySetResult(); // Actual typed service producer is retained before readiness.
                await dailyTipsTask;
            }
            async Task InvokeTipsAsync(IDatabaseInitializationService service, CancellationToken ct)
            {
                operationToken = ct;
                serviceTask = service.SynchronizeReferenceDataAsync(stream, ct);
                servicePublished.TrySetResult();
                await serviceTask;
            }
            producer = route.StartsWith("income-", StringComparison.Ordinal) || route.StartsWith("loan-", StringComparison.Ordinal)
                ? runner.RunAsync<IPhaseOnePlanService>((service, ct) =>
                {
                    body = route.StartsWith("loan-", StringComparison.Ordinal)
                        ? InvokeLoanAsync(service, ct) : InvokeIncomeAsync(service, ct);
                    bodyPublished.TrySetResult(); return body;
                }, cancellation.Token)
                : route.StartsWith("setup-", StringComparison.Ordinal)
                    ? runner.RunAsync<IPhaseOneSetupService>((service, ct) =>
                    { body = InvokeSetupAsync(service, ct); bodyPublished.TrySetResult(); return body; }, cancellation.Token)
                    : dailyTips
                        ? runner.RunAsync<IDailyTipService>((service, ct) =>
                        { body = InvokeDailyTipsAsync(service, ct); bodyPublished.TrySetResult(); return body; }, cancellation.Token)
                        : runner.RunAsync<IDatabaseInitializationService>((service, ct) =>
                        { body = InvokeTipsAsync(service, ct); bodyPublished.TrySetResult(); return body; }, cancellation.Token);
            var first = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(first, entered.Task))
            {
                await producer.WaitAsync(TimeSpan.FromSeconds(2));
                throw new InvalidOperationException("The original ordinary caller did not enter its held read.");
            }
            await Task.WhenAll(entered.Task, bodyPublished.Task, servicePublished.Task, admitted.Published.Task)
                .WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(loan);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.Same(producer, admitted.OriginalEnvelope);
            Assert.NotSame(body, producer);
            Assert.NotSame(serviceTask, body);
            Assert.False(producer.IsCompleted);
            if (incomes is not null)
            {
                Assert.Equal(selectedUser, incomes.ReadUser);
                Assert.Same(incomes.OriginalRows, await incomes.OriginalReadTask!.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.False(incomes.HeldReadTask!.IsCompleted);
                Assert.Null(incomes.WriteTask);
            }
            if (loanRepository is not null)
            {
                Assert.Equal(selectedUser, loanRepository.ReadUser);
                Assert.Same(loanRepository.OriginalRows,
                    await loanRepository.OriginalReadTask!.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.False(loanRepository.HeldReadTask!.IsCompleted);
                Assert.Null(loanRepository.WriteTask);
            }
            if (goals is not null)
            {
                Assert.Same(goals.OriginalRows, await goals.FirstReadTask!.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.Null(progress!.AddTask);
                Assert.Null(await progress.LookupTasks[0].WaitAsync(TimeSpan.FromSeconds(2))); // Factual original absence.
                Assert.False(goals.HeldReadTask!.IsCompleted);
            }
            if (noWriteUsers is not null)
            {
                Assert.Same(noWriteUsers.OriginalUser, await noWriteUsers.OriginalGetTask!.WaitAsync(TimeSpan.FromSeconds(2)));
                if (change == "no-user") Assert.Null(noWriteUsers.OriginalUser);
                else Assert.NotNull(noWriteUsers.OriginalUser);
            }
            if (dailyTips)
            {
                Assert.Same(dailyTipsTask, serviceTask);
                Assert.NotNull(tips);
                Assert.True(tips.OriginalRandomTask!.IsCompletedSuccessfully);
                Assert.Same(tips.OriginalRandomRows,
                    await tips.OriginalRandomTask.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.False(tips.HeldRandomTask!.IsCompleted);
                Assert.Equal(operationToken, tips.RandomToken);
                if (route == "tips-daily-reset") Assert.Empty(tips.OriginalRandomRows!);
                else Assert.Equal(beforeTips.Select(row => row.Id), tips.OriginalRandomRows!.Select(row => row.Id).OrderBy(id => id));
                Assert.Null(tips.ResetTask); Assert.Null(tips.MarkTask); Assert.Null(tips.SynchronizeTask);
            }
            if (route == "tips")
            {
                Assert.True(stream.OriginalFirstReadTask!.IsCompletedSuccessfully);
                Assert.True(await stream.OriginalFirstReadTask > 0);
                Assert.False(stream.HeldFirstReadTask!.IsCompleted);
                Assert.Null(tips!.SynchronizeTask);
                Assert.Equal(operationToken, stream.FirstReadToken);
            }
            if (change is "retirement" or "existing" or "no-user") loan.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            if (change == "cancellation") cancellation.Cancel();
            release.TrySetResult();
            async Task<Exception?> Observe(Task task)
            {
                var failure = await Record.ExceptionAsync(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
                if (failure is TimeoutException) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return failure;
            }
            var producerFailure = await Observe(producer);
            var bodyFailure = await Observe(body!);
            var serviceFailure = await Observe(serviceTask!);
            var originalWrite = incomes?.WriteTask ?? loanRepository?.WriteTask ?? progress?.AddTask ?? tips?.SynchronizeTask
                ?? tips?.ResetTask ?? tips?.MarkTask;
            var writeFailure = originalWrite is null ? null : await Observe(originalWrite);
            var resetFailure = tips?.ResetTask is null ? null
                : ReferenceEquals(tips.ResetTask, originalWrite) ? writeFailure : await Observe(tips.ResetTask);
            var markFailure = tips?.MarkTask is null ? null
                : ReferenceEquals(tips.MarkTask, originalWrite) ? writeFailure : await Observe(tips.MarkTask);
            if (dailyTips)
            {
                Assert.Null(tips!.SynchronizeTask);
                if (route == "tips-daily-reset")
                {
                    Assert.NotNull(tips.ResetTask); Assert.Same(tips.ResetTask, originalWrite);
                    Assert.Equal(operationToken, tips.ResetToken);
                    if (change is "retirement" or "replacement")
                    {
                        Assert.Null(tips.MarkTask); Assert.Same(writeFailure, resetFailure);
                    }
                    else { Assert.Null(resetFailure); Assert.NotNull(tips.MarkTask); Assert.Null(markFailure); }
                }
                else
                {
                    Assert.Null(tips.ResetTask); Assert.NotNull(tips.MarkTask);
                    Assert.Same(tips.MarkTask, originalWrite); Assert.Same(writeFailure, markFailure);
                }
                if (tips.MarkTask is not null)
                {
                    Assert.Equal(operationToken, tips.MarkToken);
                    Assert.Equal(beforeTips.Select(row => row.Id), tips.MarkedIds!.OrderBy(id => id));
                    Assert.Equal(DateOnly.FromDateTime(clock.GetLocalNow().DateTime), tips.MarkedDate);
                }
            }
            if (originalWrite is not null)
                Assert.Equal(operationToken, incomes?.WriteToken ?? loanRepository?.WriteToken ?? progress?.WriteToken ?? tips!.WriteToken);
            verification = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                .UseSqlite(fixture.Connection).Options);
            var afterIncome = await ReadOrdinaryIncomeRowsAsync(verification);
            var afterProgress = await ReadOrdinaryProgressRowsAsync(verification);
            var afterTips = await ReadOrdinaryTipRowsAsync(verification);
            if (change is "retirement" or "replacement")
            {
                Assert.NotNull(originalWrite);
                var refusal = Assert.IsType<InvalidOperationException>(writeFailure);
                Assert.Same(refusal, serviceFailure);
                Assert.Same(refusal, bodyFailure);
                Assert.Same(refusal, producerFailure);
                Assert.Equal(beforeIncome, afterIncome);
                Assert.Equal(beforeProgress, afterProgress);
                Assert.Equal(beforeTips, afterTips);
            }
            else if (change == "cancellation")
            {
                Assert.IsAssignableFrom<OperationCanceledException>(producerFailure);
                Assert.IsAssignableFrom<OperationCanceledException>(bodyFailure);
                Assert.IsAssignableFrom<OperationCanceledException>(serviceFailure);
                Assert.True(operationToken.IsCancellationRequested);
                if (originalWrite is not null)
                {
                    var actualCancellation = Assert.IsAssignableFrom<OperationCanceledException>(writeFailure);
                    Assert.Equal(operationToken, actualCancellation.CancellationToken);
                }
                // An intervening original account query or Deserialize may observe ct before Save; no fake child entry.
                Assert.Equal(beforeIncome, afterIncome);
                Assert.Equal(beforeProgress, afterProgress);
                Assert.Equal(beforeTips, afterTips);
            }
            else
            {
                Assert.Null(producerFailure); Assert.Null(bodyFailure); Assert.Null(serviceFailure); Assert.Null(writeFailure);
                if (noWrite)
                {
                    Assert.Null(originalWrite);
                    Assert.Null(noWriteUsers!.OriginalWriteTask);
                    Assert.Equal(beforeProgress, afterProgress);
                    if (change == "no-user")
                    {
                        if (quickTask is not null) Assert.Equal(SetupState.NotStarted, (await quickTask).State);
                        if (fullTask is not null) Assert.Null((await fullTask).Profile);
                    }
                    else
                    {
                        var actualUser = noWriteUsers.OriginalUser!;
                        var retained = Assert.Single(beforeProgress, row => row.User == actualUser.Id);
                        if (quickTask is not null) Assert.Equal(retained.QuickState, (await quickTask).State);
                        if (fullTask is not null) Assert.Equal(retained.State, (await fullTask).State);
                    }
                    Assert.Equal(beforeIncome, afterIncome); Assert.Equal(beforeTips, afterTips);
                }
                else if (incomes is not null)
                {
                    Assert.NotNull(originalWrite);
                    if (route == "income-delete")
                    {
                        var deleted = seeds.IncomeIds[selectedUser!.Value];
                        Assert.DoesNotContain(afterIncome, row => row.Id == deleted);
                        Assert.Equal(beforeIncome.Where(row => row.Id != deleted), afterIncome);
                    }
                    else
                    {
                        Assert.Equal(EntityState.Detached, incomes.PreviousRootStateAfterEntry);
                        var submitted = incomes.Submitted!;
                        var old = Assert.Single(beforeIncome, row => row.Id == submitted.Id);
                        var expected = route == "income-archive" ? old with { Active = false, Modified = clock.GetUtcNow().UtcDateTime }
                            : old with
                            {
                                Name = "Revised original income",
                                Amount = 210m,
                                Gross = 250m,
                                Tax = 40m,
                                Frequency = Frequency.Monthly,
                                Every = 2,
                                Day = 12,
                                Currency = Currency.USD,
                                Active = true,
                                Start = new DateOnly(2026, 10, 1),
                                End = new DateOnly(2027, 10, 1),
                                Modified = clock.GetUtcNow().UtcDateTime
                            };
                        Assert.Equal(expected, Assert.Single(afterIncome, row => row.Id == submitted.Id));
                        Assert.Equal(beforeIncome.Where(row => row.Id != submitted.Id), afterIncome.Where(row => row.Id != submitted.Id));
                    }
                    Assert.Equal(beforeProgress, afterProgress); Assert.Equal(beforeTips, afterTips);
                }
                else if (loanRepository is not null)
                {
                    Assert.NotNull(originalWrite);
                    Assert.Equal(seeds.LoanIds[selectedUser!.Value], loanRepository.WrittenId);
                    Assert.Equal(beforeIncome, afterIncome);
                    Assert.Equal(beforeProgress, afterProgress); Assert.Equal(beforeTips, afterTips);
                }
                else if (goals is not null)
                {
                    Assert.NotNull(originalWrite);
                    var submitted = progress!.Submitted!;
                    var persisted = Assert.Single(afterProgress, row => row.User == submitted.User);
                    Assert.Equal(submitted, persisted); // All nineteen persisted scalar fields, including fallback IDs/timestamps.
                    Assert.Equal(SetupProgress.CurrentSchemaVersion, persisted.Schema);
                    Assert.Equal(SetupState.Completed, persisted.State);
                    Assert.Equal(SetupStepFlags.All, persisted.Completed);
                    Assert.Equal(SetupStepFlags.None, persisted.Skipped);
                    Assert.Equal(SetupState.Completed, persisted.QuickState);
                    Assert.Equal(QuickStartStepFlags.All, persisted.QuickCompleted);
                    Assert.Equal(QuickStartMethod.ExistingLocalData, persisted.Method);
                    Assert.Equal(seeds.IncomeIds[persisted.User], persisted.Income);
                    Assert.Equal(seeds.AccountIds[persisted.User], persisted.Account);
                    Assert.Equal(Assert.Single(goals.OriginalRows!).Id, persisted.Goal);
                    Assert.NotEqual(Guid.Empty, persisted.Expense); Assert.NotEqual(Guid.Empty, persisted.Subscription);
                    Assert.Equal(clock.GetUtcNow().UtcDateTime, persisted.Modified);
                    if (quickTask is not null) Assert.Equal(persisted.QuickCompleted, (await quickTask).CompletedSteps);
                    if (fullTask is not null) Assert.Equal(persisted.Completed, (await fullTask).CompletedSteps);
                    Assert.Equal(beforeProgress, afterProgress.Where(row => row.User != persisted.User));
                    Assert.Equal(beforeIncome, afterIncome); Assert.Equal(beforeTips, afterTips);
                }
                else if (dailyTips)
                {
                    Assert.NotNull(originalWrite);
                    var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                    Assert.Equal(beforeTips.Select(row => row with { Shown = true, Date = today }), afterTips);
                    var returned = await dailyTipsTask!.WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.Equal(beforeTips.Select(row => row.Id), returned.Select(row => row.Id).OrderBy(id => id));
                    foreach (var dto in returned)
                    {
                        var original = Assert.Single(beforeTips, row => row.Id == dto.Id);
                        Assert.Equal(original.Category, dto.Category);
                        Assert.Equal(original.Title, dto.Title); Assert.Equal(original.Content, dto.Content);
                    }
                    Assert.Equal(beforeIncome, afterIncome); Assert.Equal(beforeProgress, afterProgress);
                }
                else
                {
                    Assert.NotNull(originalWrite);
                    Assert.Equal(new OrdinaryTipRow(4101, "saving", "Revised retained title", "Revised retained content",
                        true, new DateOnly(2026, 9, 30)), Assert.Single(afterTips, row => row.Id == 4101));
                    Assert.Equal(new OrdinaryTipRow(4103, "budgeting", "New approved title", "New approved content", false, null),
                        Assert.Single(afterTips, row => row.Id == 4103));
                    Assert.Equal(2, afterTips.Length); // Only the removed unapproved ID disappears; retained history stays.
                    Assert.Equal(beforeIncome, afterIncome); Assert.Equal(beforeProgress, afterProgress);
                }
            }
            var afterAccounts = await ReadAccountStateAsync(verification);
            Assert.Equal(beforeAccounts.Accounts, afterAccounts.Accounts);
            if (route == "loan-update" && producerFailure is null)
            {
                var id = seeds.LoanIds[selectedUser!.Value];
                var oldAlert = Assert.Single(beforeAccounts.Alerts, row => row.RelatedEntityId == id && row.Type == AlertType.EmiDue);
                var due = new DateOnly(2026, 10, 1); // The original target has no skipped/servicing occurrence.
                var expectedAlert = oldAlert with
                {
                    Title = "Revised original loan EMI due",
                    Message = $"EMI {100m:N0} is due on {due:dd MMM yyyy}.",
                    DueDate = due,
                    Read = false
                };
                Assert.Equal(expectedAlert, Assert.Single(afterAccounts.Alerts, row => row.Id == oldAlert.Id));
                Assert.Equal(beforeAccounts.Alerts.Where(row => row.Id != oldAlert.Id),
                    afterAccounts.Alerts.Where(row => row.Id != oldAlert.Id));
            }
            else Assert.Equal(beforeAccounts.Alerts, afterAccounts.Alerts);
            Assert.Equal(beforeAccounts.Transactions, afterAccounts.Transactions); Assert.Equal(beforeAccounts.Ledger, afterAccounts.Ledger);
            Assert.Equal(beforeUsers, await ReadPreferenceUserRowsAsync(verification));
            Assert.Equal(beforeGoals, await ReadOrdinaryGoalRowsAsync(verification));
            var afterSchedules = await ReadRecurringSkipScheduleControlsAsync(verification);
            if (loanRepository is not null && producerFailure is null)
            {
                // Compare every captured schedule scalar; permit only the original selected-row effect.
                var expectedSchedules = System.Text.Json.Nodes.JsonNode.Parse(beforeSchedules)!.AsObject();
                var loans = expectedSchedules["loans"]!.AsArray();
                var selected = Assert.Single(loans, row => row!["Id"]!.GetValue<Guid>() == loanRepository.WrittenId);
                if (route == "loan-delete") loans.Remove(selected);
                else
                {
                    selected!["Name"] = "Revised original loan";
                    selected["LastModifiedAtUtc"] = System.Text.Json.Nodes.JsonValue.Create(
                        DateTime.SpecifyKind(clock.GetUtcNow().UtcDateTime, DateTimeKind.Unspecified));
                }
                Assert.Equal(expectedSchedules.ToJsonString(), afterSchedules);
            }
            else Assert.Equal(beforeSchedules, afterSchedules);
            Assert.Equal(beforeSkips, await ReadRecurringSkipRowsAsync(verification));
            Assert.Equal(beforeHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            foreach (var failure in new[] { producerFailure, bodyFailure, serviceFailure, writeFailure, resetFailure, markFailure })
                if (failure is not null) expectedFailures.Add(failure); // Suppression only after successful factual observations.
            if (change == "cancellation")
            {
                // Deserialize can retain a later canceled original read distinct from its caller's cancellation.
                foreach (var task in stream.OriginalTasks)
                {
                    var failure = await Observe(task);
                    if (failure is null) continue;
                    var actualCancellation = Assert.IsAssignableFrom<OperationCanceledException>(failure);
                    Assert.True(task.IsCanceled);
                    Assert.Equal(operationToken, actualCancellation.CancellationToken);
                    Assert.True(operationToken.IsCancellationRequested);
                    observedReadCancellations.Add(task, (actualCancellation.CancellationToken, task.Status));
                    expectedFailures.Add(failure);
                }
            }
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Every actual read is forwarded before joining the original owners.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure, Task? originalTask = null)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null)
                {
                    if (expectedFailures.Contains(failure)) return;
                    if (originalTask is not null && observedReadCancellations.TryGetValue(originalTask, out var observed) &&
                        observed.Status == TaskStatus.Canceled && originalTask.Status == observed.Status &&
                        failure is OperationCanceledException canceled && canceled.CancellationToken == observed.Token &&
                        observed.Token == operationToken && observed.Token.IsCancellationRequested) return;
                }
                if (!failures.Any(old => ReferenceEquals(old, failure))) failures.Add(failure);
            }
            IEnumerable<Task?> Originals()
            {
                yield return producer; yield return admitted.OriginalEnvelope; yield return body; yield return serviceTask;
                yield return selection; yield return trackedIncome; yield return selectedLoanTask; yield return quickTask; yield return fullTask;
                if (incomes is not null) foreach (var task in incomes.OriginalTasks) yield return task;
                if (loanRepository is not null) foreach (var task in loanRepository.OriginalTasks) yield return task;
                if (goals is not null) foreach (var task in goals.OriginalTasks) yield return task;
                if (progress is not null) foreach (var task in progress.OriginalTasks) yield return task;
                if (tips is not null) foreach (var task in tips.OriginalTasks) yield return task;
                if (noWriteUsers is not null)
                { yield return noWriteUsers.OriginalGetTask; yield return noWriteUsers.HeldGetTask; yield return noWriteUsers.OriginalWriteTask; }
                if (stream is not null) foreach (var task in stream.OriginalTasks) yield return task;
            }
            foreach (var task in Originals())
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task), task);
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null) try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            if (verification is not null) try { await verification.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            if (stream is not null) try { await stream.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { cancellation.Dispose(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) failures.Insert(0, observationFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original ordinary save observation and settlement failed.", failures);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Empty_and_identical_tip_synchronization_still_use_the_original_save(bool empty, bool retire)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        DatabaseRequestConnection? loan = null;
        Task? producer = null, child = null;
        Exception? observationFailure = null, expectedFailure = null;
        List<Exception> failures = [];
        try
        {
            var old = new FinancialTip
            {
                Id = 4201,
                Category = "saving",
                Title = "Same title",
                Content = "Same content",
                IsShown = true,
                ShownDate = new DateOnly(2026, 9, 30)
            };
            fixture.Context.FinancialTips.Add(old);
            await fixture.Context.SaveChangesAsync(); fixture.Context.ChangeTracker.Clear();
            var before = await ReadOrdinaryTipRowsAsync(fixture.Context);
            provider = new ServiceCollection().AddScoped(_ => new KanakkupillaDbContext(
                    new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(fixture.Connection).Options))
                .AddScoped(services => loan = new DatabaseRequestConnection(
                    services.GetRequiredService<KanakkupillaDbContext>(), fixture.Requests, fixture.Baseline))
                .AddScoped<IFinancialTipRepository, FinancialTipRepository>().BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            producer = runner.RunAsync<IFinancialTipRepository>((repository, ct) =>
            {
                if (retire) loan!.Dispose();
                child = repository.SynchronizeAsync(empty ? [] : [new FinancialTip
                    { Id = old.Id, Category = old.Category, Title = old.Title, Content = old.Content }], ct);
                return child;
            }, CancellationToken.None);
            var failure = await Record.ExceptionAsync(() => producer.WaitAsync(TimeSpan.FromSeconds(2)));
            if (failure is TimeoutException) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            Assert.NotNull(child);
            var childFailure = await Record.ExceptionAsync(() => child!.WaitAsync(TimeSpan.FromSeconds(2)));
            if (childFailure is TimeoutException) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(childFailure).Throw();
            var after = await ReadOrdinaryTipRowsAsync(fixture.Context);
            if (retire)
            {
                Assert.IsType<InvalidOperationException>(failure); Assert.Same(failure, childFailure);
                Assert.Equal(before, after); expectedFailure = failure;
            }
            else
            {
                Assert.Null(failure); Assert.Null(childFailure);
                if (empty) Assert.Empty(after); else Assert.Equal(before, after); // Identical content still preserves history.
            }
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && ReferenceEquals(failure, expectedFailure)) return;
                if (!failures.Any(old => ReferenceEquals(old, failure))) failures.Add(failure);
            }
            foreach (var task in new[] { producer, child })
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync())); Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null) try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) failures.Insert(0, observationFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original unchanged-content save observation and settlement failed.", failures);
    }

    private sealed record OrdinarySaveSeeds(Dictionary<Guid, Guid> IncomeIds, Dictionary<Guid, Guid> AccountIds, Dictionary<Guid, Guid> LoanIds);
    private static async Task<OrdinarySaveSeeds> SeedOrdinarySaveRowsAsync(
        KanakkupillaDbContext context, TimeProvider clock, string change)
    {
        var incomes = new Dictionary<Guid, Guid>(); var accounts = new Dictionary<Guid, Guid>();
        var loanIds = new Dictionary<Guid, Guid>();
        if (change != "no-user")
        {
            var schedules = await SeedRecurringSkipProfilesAsync(context, clock, RecurringPlanKind.LoanEmi, "skip");
            loanIds = schedules.Targets;
            foreach (var user in await context.Users.AsNoTracking().ToArrayAsync())
            {
                var account = await context.Accounts.AsNoTracking().SingleAsync(row => row.UserId == user.Id);
                accounts.Add(user.Id, account.Id);
                var income = new IncomeSource
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    CreditAccountId = account.Id,
                    Name = "Original income",
                    Amount = 90m,
                    GrossAmount = 100m,
                    TaxWithheldAmount = 10m,
                    Currency = Currency.INR,
                    Frequency = Frequency.Monthly,
                    EveryNMonths = 1,
                    ExpectedDayOfMonth = 3,
                    StartDate = new DateOnly(2026, 9, 1),
                    EndDate = null,
                    IsActive = true,
                    CreatedAtUtc = user.CreatedAtUtc,
                    LastModifiedAtUtc = user.LastModifiedAtUtc
                };
                incomes.Add(user.Id, income.Id); context.IncomeSources.Add(income);
                context.Goals.Add(new Goal
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Name = "Original goal",
                    TargetAmount = 500m,
                    SavedAmount = 10m,
                    ManualSavedAmount = 10m,
                    Currency = Currency.INR,
                    StartDate = new DateOnly(2026, 9, 1),
                    IconKey = "OriginalIcon",
                    CreatedAtUtc = user.CreatedAtUtc
                });
                if (change == "existing") context.SetupProgress.Add(new SetupProgress
                {
                    UserId = user.Id,
                    State = SetupState.InProgress,
                    CompletedSteps = SetupStepFlags.Profile | SetupStepFlags.Income,
                    SkippedSteps = SetupStepFlags.LoanEmi,
                    QuickStartState = SetupState.InProgress,
                    QuickStartCompletedSteps = QuickStartStepFlags.BaseCurrency,
                    IncomeSourceId = income.Id,
                    AccountId = account.Id,
                    StartedAtUtc = user.CreatedAtUtc,
                    QuickStartStartedAtUtc = user.CreatedAtUtc,
                    LastModifiedAtUtc = clock.GetUtcNow().UtcDateTime
                });
            }
        }
        context.FinancialTips.AddRange(
            new FinancialTip
            {
                Id = 4101,
                Category = "budgeting",
                Title = "Old retained title",
                Content = "Old retained content",
                IsShown = true,
                ShownDate = new DateOnly(2026, 9, 30)
            },
            new FinancialTip { Id = 4102, Category = "saving", Title = "Removed unapproved title", Content = "Removed content" });
        await context.SaveChangesAsync();
        return new(incomes, accounts, loanIds);
    }

    private sealed record OrdinaryIncomeRow(Guid Id, Guid User, Guid? Owner, Guid? Account, string Name, decimal Amount,
        decimal? Gross, decimal? Tax, Currency Currency, Frequency Frequency, int Every, int? Day,
        DateOnly? Start, DateOnly? End, bool Active, DateTime Created, DateTime? Modified);
    private static OrdinaryIncomeRow OrdinaryIncome(IncomeSource row) => new(row.Id, row.UserId, row.OwnerId,
        row.CreditAccountId, row.Name, row.Amount, row.GrossAmount, row.TaxWithheldAmount, row.Currency,
        row.Frequency, row.EveryNMonths, row.ExpectedDayOfMonth, row.StartDate, row.EndDate, row.IsActive,
        row.CreatedAtUtc, row.LastModifiedAtUtc);
    private static async Task<OrdinaryIncomeRow[]> ReadOrdinaryIncomeRowsAsync(KanakkupillaDbContext context)
        => (await context.IncomeSources.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync()).Select(OrdinaryIncome).ToArray();
    private sealed record OrdinaryProgressRow(Guid User, int Schema, SetupState State, SetupStepFlags Completed,
        SetupStepFlags Skipped, SetupState QuickState, QuickStartStepFlags QuickCompleted, QuickStartMethod Method,
        Guid Income, Guid Account, Guid Expense, Guid Loan, Guid Subscription, Guid Goal, DateTime? Started,
        DateTime? CompletedAt, DateTime? QuickStarted, DateTime? QuickCompletedAt, DateTime Modified);
    private static OrdinaryProgressRow OrdinaryProgress(SetupProgress row) => new(row.UserId, row.SchemaVersion,
        row.State, row.CompletedSteps, row.SkippedSteps, row.QuickStartState, row.QuickStartCompletedSteps,
        row.QuickStartMethod, row.IncomeSourceId, row.AccountId, row.RecurringExpenseId, row.LoanEmiId,
        row.SubscriptionId, row.GoalId, row.StartedAtUtc, row.CompletedAtUtc, row.QuickStartStartedAtUtc,
        row.QuickStartCompletedAtUtc, row.LastModifiedAtUtc);
    private static async Task<OrdinaryProgressRow[]> ReadOrdinaryProgressRowsAsync(KanakkupillaDbContext context)
        => (await context.SetupProgress.AsNoTracking().OrderBy(row => row.UserId).ToArrayAsync()).Select(OrdinaryProgress).ToArray();
    private sealed record OrdinaryTipRow(int Id, string Category, string Title, string Content, bool Shown, DateOnly? Date);
    private static OrdinaryTipRow OrdinaryTip(FinancialTip row) => new(row.Id, row.Category, row.Title, row.Content, row.IsShown, row.ShownDate);
    private static async Task<OrdinaryTipRow[]> ReadOrdinaryTipRowsAsync(KanakkupillaDbContext context)
        => (await context.FinancialTips.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync()).Select(OrdinaryTip).ToArray();
    private static async Task<string> ReadOrdinaryGoalRowsAsync(KanakkupillaDbContext context)
        => System.Text.Json.JsonSerializer.Serialize(await context.Goals.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.UserId,
            row.Name,
            row.TargetAmount,
            row.SavedAmount,
            row.ManualSavedAmount,
            row.Currency,
            row.StartDate,
            row.TargetDate,
            row.IconKey,
            row.IsCompleted,
            row.IsArchived,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc
        }).ToArrayAsync());

    private sealed class GatedOrdinaryIncomeRepository(IIncomeSourceRepository original, KanakkupillaDbContext context,
        TaskCompletionSource entered, TaskCompletionSource release) : IIncomeSourceRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task<IReadOnlyList<IncomeSource>>? OriginalReadTask { get; private set; }
        public Task<IReadOnlyList<IncomeSource>>? HeldReadTask { get; private set; }
        public IReadOnlyList<IncomeSource>? OriginalRows { get; private set; }
        public Guid ReadUser { get; private set; }
        public Task? WriteTask { get; private set; }
        public CancellationToken WriteToken { get; private set; }
        public OrdinaryIncomeRow? Submitted { get; private set; }
        public EntityState? PreviousRootStateAfterEntry { get; private set; }
        public Task<IReadOnlyList<IncomeSource>> GetByUserIdAsync(Guid id, CancellationToken ct = default)
        {
            ReadUser = id; OriginalReadTask = original.GetByUserIdAsync(id, ct); OriginalTasks.Add(OriginalReadTask);
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldReadTask = Forward(OriginalReadTask, published.Task); OriginalTasks.Add(HeldReadTask); published.SetResult(); return HeldReadTask;
        }
        private async Task<IReadOnlyList<IncomeSource>> Forward(Task<IReadOnlyList<IncomeSource>> actual, Task publication)
        { await publication; OriginalRows = await actual; entered.TrySetResult(); await release.Task; return OriginalRows; }
        public Task UpdateAsync(IncomeSource row, CancellationToken ct = default)
        {
            Submitted = OrdinaryIncome(row); WriteToken = ct;
            var previous = context.IncomeSources.Local.Single(item => item.Id == row.Id);
            WriteTask = original.UpdateAsync(row, ct); OriginalTasks.Add(WriteTask);
            PreviousRootStateAfterEntry = context.Entry(previous).State; return WriteTask;
        }
        public Task AddAsync(IncomeSource row, CancellationToken ct = default)
        { var task = original.AddAsync(row, ct); OriginalTasks.Add(task); return task; }
        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        { WriteToken = ct; WriteTask = original.DeleteAsync(id, ct); OriginalTasks.Add(WriteTask); return WriteTask; }
    }
    private sealed class GatedOrdinaryLoanRepository(ILoanEmiRepository original,
        TaskCompletionSource entered, TaskCompletionSource release) : ILoanEmiRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task<IReadOnlyList<LoanEmi>>? OriginalReadTask { get; private set; }
        public Task<IReadOnlyList<LoanEmi>>? HeldReadTask { get; private set; }
        public IReadOnlyList<LoanEmi>? OriginalRows { get; private set; }
        public Guid ReadUser { get; private set; }
        public Guid WrittenId { get; private set; }
        public Task? WriteTask { get; private set; }
        public CancellationToken WriteToken { get; private set; }
        public Task<IReadOnlyList<LoanEmi>> GetByUserIdAsync(Guid id, CancellationToken ct = default)
        {
            ReadUser = id; OriginalReadTask = original.GetByUserIdAsync(id, ct); OriginalTasks.Add(OriginalReadTask);
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldReadTask = Forward(OriginalReadTask, published.Task); OriginalTasks.Add(HeldReadTask);
            published.SetResult(); return HeldReadTask;
        }
        private async Task<IReadOnlyList<LoanEmi>> Forward(Task<IReadOnlyList<LoanEmi>> actual, Task publication)
        { await publication; OriginalRows = await actual; entered.TrySetResult(); await release.Task; return OriginalRows; }
        public Task AddAsync(LoanEmi item, CancellationToken ct = default)
        { var task = original.AddAsync(item, ct); OriginalTasks.Add(task); return task; }
        public Task UpdateAsync(LoanEmi item, CancellationToken ct = default)
        { WrittenId = item.Id; WriteToken = ct; WriteTask = original.UpdateAsync(item, ct); OriginalTasks.Add(WriteTask); return WriteTask; }
        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        { WrittenId = id; WriteToken = ct; WriteTask = original.DeleteAsync(id, ct); OriginalTasks.Add(WriteTask); return WriteTask; }
    }
    private sealed class GatedOrdinaryGoalRepository(IGoalRepository original,
        TaskCompletionSource entered, TaskCompletionSource release) : IGoalRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task<IReadOnlyList<Goal>>? FirstReadTask { get; private set; }
        public Task<IReadOnlyList<Goal>>? HeldReadTask { get; private set; }
        public IReadOnlyList<Goal>? OriginalRows { get; private set; }
        public Task<IReadOnlyList<Goal>> GetByUserIdAsync(Guid id, CancellationToken ct = default)
        {
            var actual = original.GetByUserIdAsync(id, ct); OriginalTasks.Add(actual);
            if (FirstReadTask is not null) return actual; // The later full-DTO mapping read is not the adoption gate.
            FirstReadTask = actual;
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldReadTask = Forward(actual, published.Task); OriginalTasks.Add(HeldReadTask); published.SetResult(); return HeldReadTask;
        }
        private async Task<IReadOnlyList<Goal>> Forward(Task<IReadOnlyList<Goal>> actual, Task publication)
        { await publication; OriginalRows = await actual; entered.TrySetResult(); await release.Task; return OriginalRows; }
        public Task<Goal?> GetByIdAsync(Guid id, CancellationToken ct = default)
        { var task = original.GetByIdAsync(id, ct); OriginalTasks.Add(task); return task; }
        public Task<IReadOnlyList<Goal>> GetVisibleByUserIdAsync(Guid id, CancellationToken ct = default)
        { var task = original.GetVisibleByUserIdAsync(id, ct); OriginalTasks.Add(task); return task; }
        public Task AddAsync(Goal row, CancellationToken ct = default)
        { var task = original.AddAsync(row, ct); OriginalTasks.Add(task); return task; }
        public Task UpdateAsync(Goal row, CancellationToken ct = default)
        { var task = original.UpdateAsync(row, ct); OriginalTasks.Add(task); return task; }
    }
    private sealed class RetainedOrdinaryProgressRepository(ISetupProgressRepository original) : ISetupProgressRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public List<Task<SetupProgress?>> LookupTasks { get; } = [];
        public Task? AddTask { get; private set; }
        public CancellationToken WriteToken { get; private set; }
        public OrdinaryProgressRow? Submitted { get; private set; }
        public Task<SetupProgress?> GetByUserIdAsync(Guid id, CancellationToken ct = default)
        { var task = original.GetByUserIdAsync(id, ct); LookupTasks.Add(task); OriginalTasks.Add(task); return task; }
        public Task AddAsync(SetupProgress row, CancellationToken ct = default)
        { Submitted = OrdinaryProgress(row); WriteToken = ct; AddTask = original.AddAsync(row, ct); OriginalTasks.Add(AddTask); return AddTask; }
        public Task UpdateAsync(SetupProgress row, CancellationToken ct = default)
        { var task = original.UpdateAsync(row, ct); OriginalTasks.Add(task); return task; }
    }
    private sealed class RetainedOrdinaryTipRepository(IFinancialTipRepository original,
        TaskCompletionSource? entered = null, TaskCompletionSource? release = null) : IFinancialTipRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task? SynchronizeTask { get; private set; }
        public Task<IReadOnlyList<FinancialTip>>? OriginalRandomTask { get; private set; }
        public Task<IReadOnlyList<FinancialTip>>? HeldRandomTask { get; private set; }
        public IReadOnlyList<FinancialTip>? OriginalRandomRows { get; private set; }
        public CancellationToken RandomToken { get; private set; }
        public Task? ResetTask { get; private set; }
        public Task? MarkTask { get; private set; }
        public CancellationToken ResetToken { get; private set; }
        public CancellationToken MarkToken { get; private set; }
        public int[]? MarkedIds { get; private set; }
        public DateOnly MarkedDate { get; private set; }
        public CancellationToken WriteToken { get; private set; }
        private Task Retain(Task task) { OriginalTasks.Add(task); return task; }
        private Task<T> Retain<T>(Task<T> task) { OriginalTasks.Add(task); return task; }
        public Task SynchronizeAsync(IEnumerable<FinancialTip> rows, CancellationToken ct = default)
        { WriteToken = ct; SynchronizeTask = original.SynchronizeAsync(rows, ct); OriginalTasks.Add(SynchronizeTask); return SynchronizeTask; }
        public Task<int> GetCountAsync(CancellationToken ct = default) => Retain(original.GetCountAsync(ct));
        public Task<IReadOnlyList<FinancialTip>> GetTodaysShownAsync(DateOnly date, CancellationToken ct = default)
            => Retain(original.GetTodaysShownAsync(date, ct));
        public Task<IReadOnlyList<FinancialTip>> GetRandomUnshownAsync(int count, CancellationToken ct = default)
        {
            RandomToken = ct; OriginalRandomTask = original.GetRandomUnshownAsync(count, ct);
            OriginalTasks.Add(OriginalRandomTask);
            if (entered is null) return OriginalRandomTask;
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldRandomTask = ForwardRandom(OriginalRandomTask, published.Task); OriginalTasks.Add(HeldRandomTask);
            published.SetResult(); return HeldRandomTask;
        }
        private async Task<IReadOnlyList<FinancialTip>> ForwardRandom(Task<IReadOnlyList<FinancialTip>> actual, Task publication)
        {
            await publication; OriginalRandomRows = await actual;
            entered!.TrySetResult(); await release!.Task; return OriginalRandomRows;
        }
        public Task<IReadOnlyList<FinancialTip>> GetRandomUnshownExcludingAsync(int count, IEnumerable<int> excluded,
            CancellationToken ct = default) => Retain(original.GetRandomUnshownExcludingAsync(count, excluded, ct));
        public Task MarkAsShownAsync(IEnumerable<int> ids, DateOnly date, CancellationToken ct = default)
        {
            WriteToken = MarkToken = ct; MarkedIds = ids.ToArray(); MarkedDate = date;
            MarkTask = original.MarkAsShownAsync(MarkedIds, date, ct); OriginalTasks.Add(MarkTask); return MarkTask;
        }
        public Task BulkInsertAsync(IEnumerable<FinancialTip> rows, CancellationToken ct = default) => Retain(original.BulkInsertAsync(rows, ct));
        public Task ResetAllShownAsync(CancellationToken ct = default)
        {
            WriteToken = ResetToken = ct; ResetTask = original.ResetAllShownAsync(ct);
            OriginalTasks.Add(ResetTask); return ResetTask;
        }
    }
    private sealed class RetainedOrdinaryManifestStream(Stream original,
        TaskCompletionSource entered, TaskCompletionSource release) : Stream
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task<int>? OriginalFirstReadTask { get; private set; }
        public Task<int>? HeldFirstReadTask { get; private set; }
        public CancellationToken FirstReadToken { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var actual = original.ReadAsync(buffer, ct).AsTask(); // Convert each original ValueTask exactly once.
            OriginalTasks.Add(actual);
            if (OriginalFirstReadTask is not null) return new ValueTask<int>(actual);
            OriginalFirstReadTask = actual; FirstReadToken = ct;
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldFirstReadTask = Forward(actual, published.Task); OriginalTasks.Add(HeldFirstReadTask);
            published.SetResult(); return new ValueTask<int>(HeldFirstReadTask);
        }
        private async Task<int> Forward(Task<int> actual, Task publication)
        { await publication; var read = await actual; entered.TrySetResult(); await release.Task; return read; }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
            => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override bool CanRead => original.CanRead;
        public override bool CanSeek => original.CanSeek;
        public override bool CanWrite => false;
        public override long Length => original.Length;
        public override long Position { get => original.Position; set => original.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => original.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => original.Seek(offset, origin);
        public override void Flush() => original.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask DisposeAsync() { await original.DisposeAsync(); GC.SuppressFinalize(this); }
        protected override void Dispose(bool disposing) { if (disposing) original.Dispose(); base.Dispose(disposing); }
    }


    [Theory]
    [InlineData("skip", RecurringPlanKind.LoanEmi, false, "retirement")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, false, "retirement")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, true, "retirement")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, true, "retirement")]
    [InlineData("skip", RecurringPlanKind.Subscription, false, "retirement")]
    [InlineData("undo", RecurringPlanKind.Subscription, false, "retirement")]
    [InlineData("skip", RecurringPlanKind.Subscription, true, "retirement")]
    [InlineData("undo", RecurringPlanKind.Subscription, true, "retirement")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, false, "replacement")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, false, "replacement")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, true, "replacement")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, true, "replacement")]
    [InlineData("skip", RecurringPlanKind.Subscription, false, "replacement")]
    [InlineData("undo", RecurringPlanKind.Subscription, false, "replacement")]
    [InlineData("skip", RecurringPlanKind.Subscription, true, "replacement")]
    [InlineData("undo", RecurringPlanKind.Subscription, true, "replacement")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, false, "presentation")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, false, "presentation")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, true, "presentation")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, true, "presentation")]
    [InlineData("skip", RecurringPlanKind.Subscription, false, "presentation")]
    [InlineData("undo", RecurringPlanKind.Subscription, false, "presentation")]
    [InlineData("skip", RecurringPlanKind.Subscription, true, "presentation")]
    [InlineData("undo", RecurringPlanKind.Subscription, true, "presentation")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, false, "valid")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, false, "valid")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, true, "valid")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, true, "valid")]
    [InlineData("skip", RecurringPlanKind.Subscription, false, "valid")]
    [InlineData("undo", RecurringPlanKind.Subscription, false, "valid")]
    [InlineData("skip", RecurringPlanKind.Subscription, true, "valid")]
    [InlineData("undo", RecurringPlanKind.Subscription, true, "valid")]
    public async Task Post_skip_alert_save_rechecks_the_original_loan_after_the_first_commit(
        string route, RecurringPlanKind kind, bool existingAlert, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var admitted = new RetainedPostskipAlertWork(work);
        var clock = new AccountMutationTimeProvider();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null, verification = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedRecurringSkipRepository? skips = null;
        GatedPostskipAlertRepository? alerts = null;
        RetainedAccountMutationCurrentUser? users = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var skipReadRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servicePublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, bodyTask = null, serviceTask = null;
        Task<Guid?>? selectionTask = null;
        Guid selectedUser = default, selectedSchedule = default;
        Exception? observationFailure = null;
        var expectedFailures = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        List<Exception> cleanupFailures = [];
        try
        {
            var seeds = await SeedRecurringSkipProfilesAsync(fixture.Context, clock, kind, route);
            if (!existingAlert)
            {
                var targets = seeds.Targets.Values.ToArray();
                var seededTargetAlerts = await fixture.Context.FinancialAlerts
                    .Where(row => row.RelatedEntityId.HasValue && targets.Contains(row.RelatedEntityId.Value))
                    .ToArrayAsync();
                Assert.Equal(2, seededTargetAlerts.Length);
                fixture.Context.FinancialAlerts.RemoveRange(seededTargetAlerts);
                await fixture.Context.SaveChangesAsync(); // Only synthetic seed setup, before the original request.
            }
            fixture.Context.ChangeTracker.Clear();
            var beforeSkips = await ReadRecurringSkipRowsAsync(fixture.Context);
            var beforeAccounts = await ReadAccountStateAsync(fixture.Context);
            var beforeSchedules = await ReadRecurringSkipScheduleControlsAsync(fixture.Context);
            var beforeUsers = await ReadPreferenceUserRowsAsync(fixture.Context);
            var beforeHistory = ReadOriginalMainHistory(fixture.Connection);
            skipReadRelease.TrySetResult(); // The first skip/history stage is real and never held by this case.
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    scopedContext = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    return scopedContext;
                })
                .AddScoped(services =>
                {
                    originalLoan = new DatabaseRequestConnection(
                        services.GetRequiredService<KanakkupillaDbContext>(), fixture.Requests, fixture.Baseline);
                    return originalLoan;
                })
                .AddScoped<IPhaseOnePlanService>(services =>
                {
                    var context = services.GetRequiredService<KanakkupillaDbContext>();
                    var loan = services.GetRequiredService<DatabaseRequestConnection>();
                    var time = services.GetRequiredService<TimeProvider>();
                    var phase = new PhaseOneRepository(context, time, loan);
                    users = new RetainedAccountMutationCurrentUser(
                        new CurrentUserProvider(new UserRepository(context, time, loan)), entered, release);
                    var accounts = new AccountRepository(context, time, loan);
                    var balance = new BalanceSheetRepository(context, loan);
                    var goals = new GoalRepository(context, time);
                    var contributions = new RecurringContributionRepository(context);
                    var unitOfWork = new EfUnitOfWork(context, loan);
                    alerts = new GatedPostskipAlertRepository(phase, entered, release);
                    var goalService = new GoalService(goals, new GoalRevisionRepository(context), contributions,
                        alerts, users, unitOfWork, time);
                    var balanceService = new BalanceSheetService(users, balance, accounts, phase, phase, phase, time);
                    skips = new GatedRecurringSkipRepository(new RecurringOccurrenceSkipRepository(context, loan),
                        new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), skipReadRelease);
                    var dashboard = new PhaseOneDashboardService(users, accounts, phase, phase, phase, phase,
                        phase, phase, phase, alerts, goals, balanceService, time, skips);
                    return new PhaseOnePlanService(dashboard, users, phase, phase, phase, phase, phase, phase,
                        phase, alerts, goalService, goals, accounts, time, new SubscriptionHistoryRepository(context),
                        unitOfWork, balance, contributions, skips, new SubscriptionRenewalRepository(context),
                        new LoanEmiServicingEventRepository(context));
                })
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, admitted, fixture.Requests);
            async Task InvokeOriginalServiceAsync(IPhaseOnePlanService service, CancellationToken ct)
            {
                selectionTask = users!.GetUserIdAsync(ct);
                selectedUser = await selectionTask
                    ?? throw new InvalidOperationException("The original post-skip profile was absent.");
                selectedSchedule = seeds.Targets[selectedUser];
                serviceTask = route == "skip"
                    ? service.SkipNextOccurrenceAsync(kind, selectedSchedule, "  Original skip reason  ", ct)
                    : service.UndoLatestSkippedOccurrenceAsync(kind, selectedSchedule, ct);
                servicePublished.TrySetResult(); // Actual nongeneric child belongs to the original caller.
                await serviceTask;
            }
            producer = runner.RunAsync<IPhaseOnePlanService>((service, ct) =>
            {
                bodyTask = InvokeOriginalServiceAsync(service, ct);
                bodyPublished.TrySetResult();
                return bodyTask;
            }, CancellationToken.None);
            var first = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(first, entered.Task))
            {
                await producer.WaitAsync(TimeSpan.FromSeconds(2));
                throw new InvalidOperationException("The original service did not reach its post-commit alert lookup.");
            }
            await Task.WhenAll(entered.Task, bodyPublished.Task, servicePublished.Task, admitted.Published.Task)
                .WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(originalLoan);
            Assert.NotNull(alerts);
            Assert.NotNull(skips);
            Assert.NotNull(admitted.OriginalEnvelope);
            Assert.Same(admitted.OriginalEnvelope, producer); // This runner actually returns the admitted envelope.
            Assert.NotSame(bodyTask, admitted.OriginalEnvelope);
            Assert.NotSame(serviceTask, bodyTask);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.False(producer.IsCompleted);
            Assert.False(bodyTask!.IsCompleted);
            Assert.False(serviceTask!.IsCompleted);
            Assert.True(skips!.OriginalWriteTask!.IsCompletedSuccessfully);
            Assert.Equal(route == "skip" ? "add" : "delete", skips.WriteKind);
            Assert.True(alerts!.OriginalLookupTask!.IsCompletedSuccessfully);
            Assert.Same(alerts.OriginalLookupRow, await alerts.OriginalLookupTask!);
            Assert.NotNull(alerts.HeldLookupTask);
            Assert.False(alerts.HeldLookupTask!.IsCompleted);
            Assert.Null(alerts.OriginalWriteTask);
            var type = kind == RecurringPlanKind.LoanEmi ? AlertType.EmiDue : AlertType.SubscriptionDue;
            if (existingAlert)
                Assert.Equal(Assert.Single(beforeAccounts.Alerts, row => row.UserId == selectedUser &&
                    row.RelatedEntityId == selectedSchedule && row.Type == type), alerts.OriginalLookupSnapshot);
            else Assert.Null(alerts.OriginalLookupRow); // Actual completed null result, never a substituted supplier.
            var committedSkips = await ReadRecurringSkipRowsAsync(fixture.Context);
            if (route == "skip")
            {
                var added = Assert.Single(committedSkips, row => !beforeSkips.Any(old => old.Id == row.Id));
                Assert.Equal(skips.SubmittedSkip, added);
                Assert.Equal(selectedUser, added.UserId);
                Assert.Equal(selectedSchedule, added.ScheduleId(kind));
                Assert.Equal(new DateOnly(2026, 10, 1), added.OccurrenceDate);
                Assert.Equal("Original skip reason", added.Reason);
                Assert.Equal(clock.GetUtcNow().UtcDateTime, added.SkippedAtUtc);
                Assert.Equal(beforeSkips, committedSkips.Where(row => row.Id != added.Id));
            }
            else
            {
                Assert.Equal(seeds.LatestSkips[selectedUser], skips.DeletedId);
                Assert.Equal(beforeSkips.Where(row => row.Id != skips.DeletedId), committedSkips);
            }
            Assert.Equal(beforeAccounts.Alerts, (await ReadAccountStateAsync(fixture.Context)).Alerts);
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            release.TrySetResult();
            async Task<Exception?> ObserveOriginalAsync(Task task)
            {
                var failure = await Record.ExceptionAsync(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
                if (failure is TimeoutException)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return failure;
            }
            var producerFailure = await ObserveOriginalAsync(producer);
            var bodyFailure = await ObserveOriginalAsync(bodyTask!);
            var serviceFailure = await ObserveOriginalAsync(serviceTask!);
            var envelopeFailure = await ObserveOriginalAsync(admitted.OriginalEnvelope!);
            await alerts.WritePublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(alerts.OriginalWriteTask);
            var writeFailure = await ObserveOriginalAsync(alerts.OriginalWriteTask!);
            Assert.Equal(existingAlert ? "update" : "add", alerts.WriteKind);
            Assert.NotNull(alerts.SubmittedBeforeWrite);
            var submitted = alerts.SubmittedBeforeWrite!;
            Assert.NotEqual(Guid.Empty, submitted.Id);
            Assert.Equal(selectedUser, submitted.UserId);
            Assert.Equal(selectedSchedule, submitted.RelatedEntityId);
            Assert.Equal(type, submitted.Type);
            Assert.Equal(AlertSeverity.Warning, submitted.Severity);
            Assert.Equal(new DateOnly(2026, 11, 1), submitted.DueDate);
            Assert.Equal(kind == RecurringPlanKind.LoanEmi ? "Target schedule EMI due" : "Target schedule renews soon", submitted.Title);
            Assert.Equal(kind == RecurringPlanKind.LoanEmi
                ? $"EMI {100m:N0} is due on {submitted.DueDate:dd MMM yyyy}."
                : $"membership subscription renewal is {25m:N0} on {submitted.DueDate:dd MMM yyyy}.", submitted.Message);
            Assert.False(submitted.Read);
            Assert.False(submitted.Dismissed);
            Assert.Equal(existingAlert ? alerts.OriginalLookupSnapshot!.Created : clock.GetUtcNow().UtcDateTime,
                submitted.Created);
            verification = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                .UseSqlite(fixture.Connection).Options); // Fresh non-saving view after the original service/scope settled.
            Assert.Equal(committedSkips, await ReadRecurringSkipRowsAsync(verification));
            var afterAccounts = await ReadAccountStateAsync(verification);
            if (change is "retirement" or "replacement")
            {
                var failure = Assert.IsType<InvalidOperationException>(writeFailure);
                Assert.Null(failure.InnerException);
                Assert.Same(failure, serviceFailure);
                Assert.Same(failure, bodyFailure);
                Assert.Same(failure, producerFailure);
                Assert.Same(failure, envelopeFailure);
                Assert.Equal(beforeAccounts.Alerts, afterAccounts.Alerts);
            }
            else
            {
                Assert.Null(writeFailure);
                Assert.Null(serviceFailure);
                Assert.Null(bodyFailure);
                Assert.Null(producerFailure);
                Assert.Null(envelopeFailure);
                Assert.Equal(submitted, Assert.Single(afterAccounts.Alerts, row => row.Id == submitted.Id));
                Assert.Equal(beforeAccounts.Alerts.Where(row => row.Id != submitted.Id),
                    afterAccounts.Alerts.Where(row => row.Id != submitted.Id));
                if (existingAlert) Assert.Equal(alerts.OriginalLookupSnapshot!.Id, submitted.Id);
            }
            Assert.Equal(beforeAccounts.Accounts, afterAccounts.Accounts);
            Assert.Equal(beforeAccounts.Transactions, afterAccounts.Transactions);
            Assert.Equal(beforeAccounts.Ledger, afterAccounts.Ledger);
            Assert.Equal(beforeUsers, await ReadPreferenceUserRowsAsync(verification));
            Assert.Equal(beforeSchedules, await ReadRecurringSkipScheduleControlsAsync(verification));
            Assert.Equal(beforeHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.True(skips.OriginalWriteTask!.IsCompletedSuccessfully); // Later alert refusal cannot roll back this commit.
            foreach (var expected in new[] { producerFailure, bodyFailure, serviceFailure, envelopeFailure, writeFailure })
                if (expected is not null) expectedFailures.Add(expected);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult();
            skipReadRelease.TrySetResult();
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && expectedFailures.Contains(failure)) return;
                if (!cleanupFailures.Any(existing => ReferenceEquals(existing, failure))) cleanupFailures.Add(failure);
            }
            IEnumerable<Task?> OriginalTasks()
            {
                yield return producer; yield return admitted.OriginalEnvelope;
                yield return bodyTask; yield return serviceTask; yield return selectionTask;
                if (users is not null) foreach (var task in users.OriginalTasks) yield return task;
                if (skips is not null)
                {
                    foreach (var task in skips.OriginalReadTasks) yield return task;
                    yield return skips.HeldReadTask; yield return skips.OriginalWriteTask;
                }
                if (alerts is not null)
                {
                    foreach (var task in alerts.OriginalTasks) yield return task;
                    yield return alerts.HeldLookupTask; yield return alerts.OriginalWriteTask;
                }
            }
            foreach (var task in OriginalTasks())
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            if (verification is not null)
                try { await verification.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original first-commit/post-skip alert observation and settlement failed.", cleanupFailures);
    }

    private static AccountAlertRow PostskipAlertRow(FinancialAlert row) => new(row.Id, row.UserId,
        row.AlertType, row.Severity, row.Title, row.Message, row.DueDate, row.RelatedEntityId,
        row.IsRead, row.IsDismissed, row.CreatedAtUtc);

    private sealed class GatedPostskipAlertRepository(
        IFinancialAlertRepository original, TaskCompletionSource entered, TaskCompletionSource release)
        : IFinancialAlertRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        public Task<FinancialAlert?>? OriginalLookupTask { get; private set; }
        public Task<FinancialAlert?>? HeldLookupTask { get; private set; }
        public FinancialAlert? OriginalLookupRow { get; private set; }
        public AccountAlertRow? OriginalLookupSnapshot { get; private set; }
        public Task? OriginalWriteTask { get; private set; }
        public AccountAlertRow? SubmittedBeforeWrite { get; private set; }
        public string? WriteKind { get; private set; }
        public TaskCompletionSource WritePublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task Retain(Task task) { OriginalTasks.Add(task); return task; }
        private Task<T> Retain<T>(Task<T> task) { OriginalTasks.Add(task); return task; }
        public Task<FinancialAlert?> GetByRelatedEntityAsync(Guid user, AlertType type, Guid related,
            CancellationToken ct = default)
        {
            if (OriginalLookupTask is not null) throw new InvalidOperationException("The original alert lookup entered twice.");
            OriginalLookupTask = original.GetByRelatedEntityAsync(user, type, related, ct);
            OriginalTasks.Add(OriginalLookupTask);
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldLookupTask = ForwardOriginalAsync(OriginalLookupTask, published.Task);
            published.SetResult();
            return HeldLookupTask;
        }
        private async Task<FinancialAlert?> ForwardOriginalAsync(Task<FinancialAlert?> actual, Task publication)
        {
            await publication;
            OriginalLookupRow = await actual;
            OriginalLookupSnapshot = OriginalLookupRow is null ? null : PostskipAlertRow(OriginalLookupRow);
            entered.TrySetResult(); // The actual result and both returned task fields precede gate publication.
            await release.Task;
            return OriginalLookupRow;
        }
        private Task Write(FinancialAlert item, CancellationToken ct, bool add)
        {
            if (OriginalWriteTask is not null) throw new InvalidOperationException("The original alert write entered twice.");
            SubmittedBeforeWrite = PostskipAlertRow(item);
            WriteKind = add ? "add" : "update";
            OriginalWriteTask = add ? original.AddAsync(item, ct) : original.UpdateAsync(item, ct);
            OriginalTasks.Add(OriginalWriteTask);
            WritePublished.TrySetResult();
            return OriginalWriteTask;
        }
        public Task AddAsync(FinancialAlert item, CancellationToken ct = default) => Write(item, ct, add: true);
        public Task UpdateAsync(FinancialAlert item, CancellationToken ct = default) => Write(item, ct, add: false);
        public Task<IReadOnlyList<FinancialAlert>> GetActiveByUserIdAsync(Guid user, CancellationToken ct = default)
            => Retain(original.GetActiveByUserIdAsync(user, ct));
        public Task UpsertAsync(FinancialAlert item, CancellationToken ct = default) => Retain(original.UpsertAsync(item, ct));
        public Task DismissAsync(Guid id, CancellationToken ct = default) => Retain(original.DismissAsync(id, ct));
        public Task DismissByRelatedEntityAsync(Guid user, AlertType type, Guid related, CancellationToken ct = default)
            => Retain(original.DismissByRelatedEntityAsync(user, type, related, ct));
    }

    private sealed class RetainedPostskipAlertWork(IAppWorkLifetime original) : IAppWorkLifetime
    {
        public Task? OriginalEnvelope { get; private set; }
        public TaskCompletionSource Published { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsClosing => original.IsClosing;
        public CancellationToken Stopping => original.Stopping;
        private Task Retain(Task envelope)
        {
            if (OriginalEnvelope is not null) throw new InvalidOperationException("The original alert work was admitted twice.");
            OriginalEnvelope = envelope;
            Published.TrySetResult();
            return envelope;
        }
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
            => Retain(original.RunAsync(operation, ct));
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            var envelope = original.RunAsync(operation, ct);
            Retain(envelope);
            return envelope;
        }
        public Task CloseAdmission() => original.CloseAdmission();
        public Task RequestStop() => original.RequestStop();
        public Task CloseAsync() => original.CloseAsync();
    }


    [Theory]
    [InlineData("skip", RecurringPlanKind.RecurringExpense, "retirement")]
    [InlineData("undo", RecurringPlanKind.RecurringExpense, "retirement")]
    [InlineData("skip", RecurringPlanKind.RecurringExpense, "replacement")]
    [InlineData("undo", RecurringPlanKind.RecurringExpense, "replacement")]
    [InlineData("skip", RecurringPlanKind.RecurringExpense, "presentation")]
    [InlineData("undo", RecurringPlanKind.RecurringExpense, "presentation")]
    [InlineData("skip", RecurringPlanKind.RecurringExpense, "valid")]
    [InlineData("undo", RecurringPlanKind.RecurringExpense, "valid")]
    [InlineData("skip", RecurringPlanKind.LoanEmi, "valid")]
    [InlineData("undo", RecurringPlanKind.LoanEmi, "valid")]
    [InlineData("skip", RecurringPlanKind.Subscription, "valid")]
    [InlineData("undo", RecurringPlanKind.Subscription, "valid")]
    [InlineData("no-history", RecurringPlanKind.RecurringExpense, "valid")]
    public async Task Recurring_skip_service_rechecks_the_same_loan_after_its_original_history_read(
        string route, RecurringPlanKind kind, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var clock = new AccountMutationTimeProvider();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedRecurringSkipRepository? skips = null;
        RetainedRecurringSkipAlerts? alerts = null;
        RetainedAccountMutationCurrentUser? users = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servicePublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, bodyTask = null, serviceTask = null;
        Task<Guid?>? selectionTask = null;
        Guid selectedUser = default, selectedSchedule = default;
        Exception? observationFailure = null;
        var expectedFailures = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        List<Exception> cleanupFailures = [];
        try
        {
            var seeds = await SeedRecurringSkipProfilesAsync(fixture.Context, clock, kind, route);
            fixture.Context.ChangeTracker.Clear();
            var before = await ReadRecurringSkipRowsAsync(fixture.Context);
            var originalSchedules = await ReadRecurringSkipScheduleControlsAsync(fixture.Context);
            var originalUsers = await ReadPreferenceUserRowsAsync(fixture.Context);
            var originalAccounts = await ReadAccountStateAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    scopedContext = context;
                    return context;
                })
                .AddScoped(services =>
                {
                    originalLoan = new DatabaseRequestConnection(
                        services.GetRequiredService<KanakkupillaDbContext>(), fixture.Requests, fixture.Baseline);
                    return originalLoan;
                })
                .AddScoped<IPhaseOnePlanService>(services =>
                {
                    var context = services.GetRequiredService<KanakkupillaDbContext>();
                    var loan = services.GetRequiredService<DatabaseRequestConnection>();
                    var time = services.GetRequiredService<TimeProvider>();
                    var phase = new PhaseOneRepository(context, time);
                    users = new RetainedAccountMutationCurrentUser(
                        new CurrentUserProvider(new UserRepository(context, time, loan)), entered, release);
                    var accounts = new AccountRepository(context, time, loan);
                    var balance = new BalanceSheetRepository(context, loan);
                    var goals = new GoalRepository(context, time);
                    var contributions = new RecurringContributionRepository(context);
                    var unitOfWork = new EfUnitOfWork(context, loan);
                    alerts = new RetainedRecurringSkipAlerts(phase);
                    var goalService = new GoalService(goals, new GoalRevisionRepository(context), contributions,
                        alerts, users, unitOfWork, time);
                    var balanceService = new BalanceSheetService(users, balance, accounts, phase, phase, phase, time);
                    skips = new GatedRecurringSkipRepository(
                        new RecurringOccurrenceSkipRepository(context, loan), entered, release);
                    var dashboard = new PhaseOneDashboardService(users, accounts, phase, phase, phase, phase,
                        phase, phase, phase, alerts, goals, balanceService, time, skips);
                    return new PhaseOnePlanService(dashboard, users, phase, phase, phase, phase, phase, phase,
                        phase, alerts, goalService, goals, accounts, time, new SubscriptionHistoryRepository(context),
                        unitOfWork, balance, contributions, skips, new SubscriptionRenewalRepository(context),
                        new LoanEmiServicingEventRepository(context));
                })
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            async Task InvokeOriginalServiceAsync(IPhaseOnePlanService service, CancellationToken ct)
            {
                selectionTask = users!.GetUserIdAsync(ct);
                selectedUser = await selectionTask
                    ?? throw new InvalidOperationException("The original recurring profile was absent.");
                selectedSchedule = seeds.Targets[selectedUser]; // Only the actual provider result selects the schedule.
                serviceTask = route == "skip"
                    ? service.SkipNextOccurrenceAsync(kind, selectedSchedule, "  Original skip reason  ", ct)
                    : service.UndoLatestSkippedOccurrenceAsync(kind, selectedSchedule, ct);
                servicePublished.TrySetResult(); // Retain the actual void child even if it finished synchronously.
                await serviceTask;
            }
            producer = runner.RunAsync<IPhaseOnePlanService>((service, ct) =>
            {
                bodyTask = InvokeOriginalServiceAsync(service, ct);
                bodyPublished.TrySetResult(); // The original body is distinct from the actual service child.
                return bodyTask;
            }, CancellationToken.None);
            var first = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(first, entered.Task))
            {
                await producer.WaitAsync(TimeSpan.FromSeconds(2));
                throw new InvalidOperationException("The actual skip service did not reach the held history read.");
            }
            await Task.WhenAll(entered.Task, bodyPublished.Task, servicePublished.Task)
                .WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(originalLoan);
            Assert.NotNull(skips);
            Assert.NotNull(users);
            Assert.NotNull(alerts);
            Assert.NotNull(selectionTask);
            Assert.NotNull(bodyTask);
            Assert.NotNull(serviceTask);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.False(producer.IsCompleted);
            Assert.False(bodyTask!.IsCompleted);
            Assert.False(serviceTask!.IsCompleted);
            Assert.NotNull(skips!.OriginalReadTask);
            Assert.NotNull(skips.HeldReadTask);
            Assert.Null(skips.OriginalWriteTask);
            Assert.Equal(before.Where(row => row.UserId == selectedUser).OrderBy(row => row.Id),
                skips.HeldOriginalRows!.Select(RecurringSkipRow.From).OrderBy(row => row.Id));
            Assert.Equal(selectedUser, await selectionTask!);
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            release.TrySetResult();
            async Task<Exception?> ObserveOriginalAsync(Task task)
            {
                var failure = await Record.ExceptionAsync(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
                if (failure is TimeoutException)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return failure; // A bounded observation never claims original task settlement.
            }
            var producerFailure = await ObserveOriginalAsync(producer);
            var bodyFailure = await ObserveOriginalAsync(bodyTask!);
            var serviceFailure = await ObserveOriginalAsync(serviceTask!);
            Exception? writeFailure = null;
            if (route != "no-history")
            {
                await skips.WritePublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.NotNull(skips.OriginalWriteTask);
                writeFailure = await ObserveOriginalAsync(skips.OriginalWriteTask!);
                Assert.Equal(route == "skip" ? "add" : "delete", skips.WriteKind);
                if (route == "skip")
                {
                    Assert.NotNull(skips.SubmittedSkip);
                    Assert.Equal(selectedUser, skips.SubmittedSkip!.UserId);
                    Assert.Equal(new DateOnly(2026, 10, 1), skips.SubmittedSkip.OccurrenceDate);
                    Assert.Equal("Original skip reason", skips.SubmittedSkip.Reason);
                    Assert.Equal(clock.GetUtcNow().UtcDateTime, skips.SubmittedSkip.SkippedAtUtc);
                    Assert.Equal(selectedSchedule, skips.SubmittedSkip.ScheduleId(kind));
                }
                else Assert.Equal(seeds.LatestSkips[selectedUser], skips.DeletedId);
            }
            var after = await ReadRecurringSkipRowsAsync(fixture.Context);
            if (change is "retirement" or "replacement")
            {
                var failure = Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Same(failure, bodyFailure);
                Assert.Same(failure, serviceFailure);
                Assert.Same(failure, writeFailure);
                Assert.Null(failure.InnerException); // Loan refusal is not relabeled as a duplicate DbUpdateException.
                Assert.Equal(before, after);
                Assert.Empty(alerts!.OriginalTasks); // The later alert stage never entered after the refused save.
            }
            else if (route == "no-history")
            {
                var failure = Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Equal("This schedule has no skipped occurrence to restore.", failure.Message);
                Assert.Same(failure, bodyFailure);
                Assert.Same(failure, serviceFailure);
                Assert.Null(skips.OriginalWriteTask);
                Assert.Equal(before, after);
                Assert.Empty(alerts!.OriginalTasks);
            }
            else
            {
                Assert.Null(producerFailure);
                Assert.Null(bodyFailure);
                Assert.Null(serviceFailure);
                Assert.Null(writeFailure);
                if (route == "skip")
                {
                    var added = Assert.Single(after, row => !before.Any(original => original.Id == row.Id));
                    Assert.Equal(skips.SubmittedSkip, added);
                    Assert.Equal(before, after.Where(row => row.Id != added.Id).ToArray());
                    Assert.Single(new[] { added.LoanEmiId, added.SubscriptionId, added.RecurringExpenseId,
                        added.RecurringInvestmentId, added.RecurringSavingId }, id => id.HasValue);
                }
                else Assert.Equal(before.Where(row => row.Id != seeds.LatestSkips[selectedUser]).ToArray(), after);
                // The original scoped producer has now settled and disposed its loan; persistence is the result.
            }
            Assert.Equal(originalUsers, await ReadPreferenceUserRowsAsync(fixture.Context));
            Assert.Equal(originalSchedules, await ReadRecurringSkipScheduleControlsAsync(fixture.Context));
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            var currentAccounts = await ReadAccountStateAsync(fixture.Context);
            Assert.Equal(originalAccounts.Accounts, currentAccounts.Accounts);
            Assert.Equal(originalAccounts.Transactions, currentAccounts.Transactions);
            Assert.Equal(originalAccounts.Ledger, currentAccounts.Ledger);
            if (kind == RecurringPlanKind.RecurringExpense || producerFailure is not null)
                Assert.Equal(originalAccounts.Alerts, currentAccounts.Alerts);
            else
            {
                var type = kind == RecurringPlanKind.LoanEmi ? AlertType.EmiDue : AlertType.SubscriptionDue;
                var prior = Assert.Single(originalAccounts.Alerts,
                    row => row.UserId == selectedUser && row.RelatedEntityId == selectedSchedule && row.Type == type);
                var due = new DateOnly(2026, 11, 1);
                var expected = prior with
                {
                    Severity = AlertSeverity.Warning,
                    Title = kind == RecurringPlanKind.LoanEmi ? "Target schedule EMI due" : "Target schedule renews soon",
                    Message = kind == RecurringPlanKind.LoanEmi
                        ? $"EMI {100m:N0} is due on {due:dd MMM yyyy}."
                        : $"membership subscription renewal is {25m:N0} on {due:dd MMM yyyy}.",
                    DueDate = due,
                    Read = false,
                    Dismissed = false
                };
                Assert.Equal(expected, Assert.Single(currentAccounts.Alerts, row => row.Id == prior.Id));
                Assert.Equal(originalAccounts.Alerts.Where(row => row.Id != prior.Id),
                    currentAccounts.Alerts.Where(row => row.Id != prior.Id));
                Assert.NotEmpty(alerts!.OriginalTasks); // The original later alert work follows the durable skip/delete.
                Assert.True(skips.OriginalWriteTask!.IsCompletedSuccessfully);
                Assert.All(alerts.OriginalTasks, task => Assert.True(task.IsCompletedSuccessfully));
            }
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            foreach (var expected in new[] { producerFailure, bodyFailure, serviceFailure, writeFailure })
                if (expected is not null) expectedFailures.Add(expected);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Release the real read forwarding gate before any original join.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && expectedFailures.Contains(failure)) return;
                if (!cleanupFailures.Any(existing => ReferenceEquals(existing, failure))) cleanupFailures.Add(failure);
            }
            IEnumerable<Task?> OriginalTasks()
            {
                yield return producer; yield return bodyTask; yield return serviceTask; yield return selectionTask;
                if (users is not null) foreach (var task in users.OriginalTasks) yield return task;
                if (skips is not null)
                {
                    foreach (var task in skips.OriginalReadTasks) yield return task;
                    yield return skips.HeldReadTask; yield return skips.OriginalWriteTask;
                }
                if (alerts is not null) foreach (var task in alerts.OriginalTasks) yield return task;
            }
            foreach (var task in OriginalTasks())
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original recurring skip observation and settlement failed.", cleanupFailures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recurring_skip_repository_preserves_duplicate_and_missing_delete_results(bool missingDelete)
    {
        var fixture = await Fixture.CreateAsync();
        var clock = new AccountMutationTimeProvider();
        Task? original = null;
        Exception? observationFailure = null;
        Exception? expectedFailure = null;
        List<Exception> cleanupFailures = [];
        try
        {
            await SeedRecurringSkipProfilesAsync(fixture.Context, clock, RecurringPlanKind.RecurringExpense, "skip");
            fixture.Context.ChangeTracker.Clear();
            var before = await ReadRecurringSkipRowsAsync(fixture.Context);
            var controls = await ReadRecurringSkipScheduleControlsAsync(fixture.Context);
            var users = await ReadPreferenceUserRowsAsync(fixture.Context);
            var accounts = await ReadAccountStateAsync(fixture.Context);
            await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
            var repository = new RecurringOccurrenceSkipRepository(fixture.Context, fixture.Loan);
            RecurringOccurrenceSkip? duplicate = null;
            if (missingDelete)
            {
                fixture.Loan.Dispose();
                original = repository.DeleteAsync(Guid.NewGuid()); // The actual null row branch has no save to admit.
            }
            else
            {
                var persisted = before[0];
                duplicate = new RecurringOccurrenceSkip
                {
                    Id = Guid.NewGuid(),
                    UserId = persisted.UserId,
                    RecurringExpenseId = persisted.RecurringExpenseId,
                    OccurrenceDate = persisted.OccurrenceDate,
                    Reason = "Duplicate original occurrence",
                    SkippedAtUtc = clock.GetUtcNow().UtcDateTime
                };
                original = repository.AddAsync(duplicate); // Genuine SQLite unique index, not an injected fake exception.
            }
            var failure = await Record.ExceptionAsync(() => original.WaitAsync(TimeSpan.FromSeconds(2)));
            if (failure is TimeoutException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            if (missingDelete) Assert.Null(failure);
            else
            {
                var translated = Assert.IsType<InvalidOperationException>(failure);
                Assert.Equal("That occurrence has already been skipped or the schedule changed. Refresh and try again.",
                    translated.Message);
                Assert.IsType<DbUpdateException>(translated.InnerException);
                Assert.Equal(EntityState.Detached, fixture.Context.Entry(duplicate!).State);
                expectedFailure = translated; // Preserve the same actual failed Task and exact original inner failure.
            }
            Assert.Equal(before, await ReadRecurringSkipRowsAsync(fixture.Context));
            Assert.Equal(controls, await ReadRecurringSkipScheduleControlsAsync(fixture.Context));
            Assert.Equal(users, await ReadPreferenceUserRowsAsync(fixture.Context));
            var afterAccounts = await ReadAccountStateAsync(fixture.Context);
            Assert.Equal(accounts.Accounts, afterAccounts.Accounts);
            Assert.Equal(accounts.Alerts, afterAccounts.Alerts);
            Assert.Equal(accounts.Transactions, afterAccounts.Transactions);
            Assert.Equal(accounts.Ledger, afterAccounts.Ledger);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            if (original is not null)
            {
                var failure = await Record.ExceptionAsync(() => original);
                if (failure is not null && !ReferenceEquals(failure, observationFailure) &&
                    (observationFailure is not null || !ReferenceEquals(failure, expectedFailure)))
                    cleanupFailures.Add(failure);
            }
            try { await fixture.DisposeAsync(); }
            catch (Exception failure)
            {
                if (!ReferenceEquals(failure, observationFailure) &&
                    !cleanupFailures.Any(existing => ReferenceEquals(existing, failure))) cleanupFailures.Add(failure);
            }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original skip repository observation and cleanup failed.", cleanupFailures);
    }

    private sealed record RecurringSkipSeeds(Dictionary<Guid, Guid> Targets, Dictionary<Guid, Guid> LatestSkips);

    private static async Task<RecurringSkipSeeds> SeedRecurringSkipProfilesAsync(
        KanakkupillaDbContext context, TimeProvider clock, RecurringPlanKind kind, string route)
    {
        Assert.Empty(await context.Users.AsNoTracking().ToListAsync());
        var profiles = new[] { Guid.NewGuid(), Guid.NewGuid() };
        context.Users.AddRange(profiles.Select((id, index) => new User
        {
            Id = id,
            DisplayName = "Original recurring profile " + index,
            HasCompletedSetup = true,
            PreferredCurrency = Currency.INR,
            CreatedAtUtc = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
            LastModifiedAtUtc = new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc)
        }));
        await context.SaveChangesAsync();
        var targets = new Dictionary<Guid, Guid>();
        var latest = new Dictionary<Guid, Guid>();
        foreach (var user in profiles)
        {
            var account = new Account
            {
                Id = Guid.NewGuid(),
                UserId = user,
                Name = "Unrelated recurring cash",
                AccountType = AccountType.Cash,
                Currency = Currency.INR,
                InitialBalance = 125m,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            };
            await new AccountRepository(context, clock).AddAsync(account); // Real opening transaction and ledger controls.
            foreach (var target in new[] { true, false })
            {
                var id = Guid.NewGuid();
                var name = target ? "Target schedule" : "Unrelated schedule";
                if (target) targets.Add(user, id);
                if (kind == RecurringPlanKind.RecurringExpense)
                    context.RecurringExpenses.Add(new RecurringExpense
                    {
                        Id = id,
                        UserId = user,
                        AccountId = account.Id,
                        Name = name,
                        Category = "household",
                        Amount = 50m,
                        StartDate = new DateOnly(2026, 10, 1),
                        DueDayOfMonth = 1,
                        CreatedAtUtc = clock.GetUtcNow().UtcDateTime
                    });
                else if (kind == RecurringPlanKind.LoanEmi)
                    context.LoanEmis.Add(new LoanEmi
                    {
                        Id = id,
                        UserId = user,
                        DebitAccountId = account.Id,
                        Name = name,
                        PrincipalAmount = 1200m,
                        OutstandingAmount = 1200m,
                        EmiAmount = 100m,
                        OriginalTenureMonths = 12,
                        RemainingMonths = 12,
                        StartDate = new DateOnly(2026, 10, 1),
                        CreatedAtUtc = clock.GetUtcNow().UtcDateTime
                    });
                else if (kind == RecurringPlanKind.Subscription)
                    context.Subscriptions.Add(new Subscription
                    {
                        Id = id,
                        UserId = user,
                        DebitAccountId = account.Id,
                        Name = name,
                        Category = "membership",
                        Amount = 25m,
                        StartDate = new DateOnly(2026, 10, 1),
                        NextBillingDate = new DateOnly(2026, 10, 1),
                        CreatedAtUtc = clock.GetUtcNow().UtcDateTime
                    });
                else throw new ArgumentOutOfRangeException(nameof(kind));
                if (!target || route == "undo")
                {
                    var dates = target ? new[] { new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1) }
                        : new[] { new DateOnly(2026, 10, 1) };
                    foreach (var date in dates)
                    {
                        var skip = new RecurringOccurrenceSkip
                        {
                            Id = Guid.NewGuid(),
                            UserId = user,
                            OccurrenceDate = date,
                            Reason = "Original retained reason",
                            SkippedAtUtc = new DateTime(2026, 9, date.Month == 11 ? 4 : 3, 8, 0, 0, DateTimeKind.Utc),
                            LoanEmiId = kind == RecurringPlanKind.LoanEmi ? id : null,
                            SubscriptionId = kind == RecurringPlanKind.Subscription ? id : null,
                            RecurringExpenseId = kind == RecurringPlanKind.RecurringExpense ? id : null
                        };
                        context.RecurringOccurrenceSkips.Add(skip);
                        if (target && date.Month == 11) latest.Add(user, skip.Id);
                    }
                }
                if (kind != RecurringPlanKind.RecurringExpense)
                    context.FinancialAlerts.Add(new FinancialAlert
                    {
                        Id = Guid.NewGuid(),
                        UserId = user,
                        RelatedEntityId = id,
                        AlertType = kind == RecurringPlanKind.LoanEmi ? AlertType.EmiDue : AlertType.SubscriptionDue,
                        Severity = AlertSeverity.Warning,
                        Title = "Original schedule alert",
                        Message = "Retained reminder",
                        DueDate = new DateOnly(2026, 10, 1),
                        IsRead = true,
                        IsDismissed = true,
                        CreatedAtUtc = new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc)
                    });
            }
            await context.SaveChangesAsync();
        }
        return new RecurringSkipSeeds(targets, latest);
    }

    private sealed record RecurringSkipRow(Guid Id, Guid UserId, DateOnly OccurrenceDate, string Reason,
        DateTime SkippedAtUtc, Guid? LoanEmiId, Guid? SubscriptionId, Guid? RecurringExpenseId,
        Guid? RecurringInvestmentId, Guid? RecurringSavingId)
    {
        public static RecurringSkipRow From(RecurringOccurrenceSkip row) => new(row.Id, row.UserId,
            row.OccurrenceDate, row.Reason, row.SkippedAtUtc, row.LoanEmiId, row.SubscriptionId,
            row.RecurringExpenseId, row.RecurringInvestmentId, row.RecurringSavingId);
        public Guid? ScheduleId(RecurringPlanKind kind) => kind switch
        {
            RecurringPlanKind.LoanEmi => LoanEmiId,
            RecurringPlanKind.Subscription => SubscriptionId,
            RecurringPlanKind.RecurringExpense => RecurringExpenseId,
            RecurringPlanKind.RecurringInvestment => RecurringInvestmentId,
            RecurringPlanKind.RecurringSaving => RecurringSavingId,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static async Task<RecurringSkipRow[]> ReadRecurringSkipRowsAsync(KanakkupillaDbContext context)
        => (await context.RecurringOccurrenceSkips.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync())
            .Select(RecurringSkipRow.From).ToArray();

    private static async Task<string> ReadRecurringSkipScheduleControlsAsync(KanakkupillaDbContext context)
    {
        var expenses = await context.RecurringExpenses.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.UserId,
            row.AccountId,
            row.Name,
            row.Category,
            row.Amount,
            row.Currency,
            row.Frequency,
            row.EveryNMonths,
            row.DueDayOfMonth,
            row.StartDate,
            row.EndDate,
            row.IsActive,
            row.IsArchived,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc
        }).ToArrayAsync();
        var loans = await context.LoanEmis.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.UserId,
            row.DebitAccountId,
            row.Name,
            row.PrincipalAmount,
            row.OutstandingAmount,
            row.EmiAmount,
            row.AnnualInterestRate,
            row.OriginalTenureMonths,
            row.RemainingMonths,
            row.DueDayOfMonth,
            row.Currency,
            row.StartDate,
            row.EndDate,
            row.ClosureDate,
            row.ClosureKind,
            row.ClosureReason,
            row.ClosedAtUtc,
            row.IsActive,
            row.IsArchived,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc
        }).ToArrayAsync();
        var subscriptions = await context.Subscriptions.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.UserId,
            row.DebitAccountId,
            row.Name,
            row.Category,
            row.Amount,
            row.Currency,
            row.BillingFrequency,
            row.EveryNMonths,
            row.NextBillingDate,
            row.StartDate,
            row.EndDate,
            row.TrialEndDate,
            row.IsEssential,
            row.IsAutoRenewing,
            row.CancellationEffectiveDate,
            row.CancellationReason,
            row.CancellationRequestedAtUtc,
            row.WasActiveBeforeCancellation,
            row.WasAutoRenewingBeforeCancellation,
            row.IsActive,
            row.IsArchived,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc
        }).ToArrayAsync();
        return System.Text.Json.JsonSerializer.Serialize(new { expenses, loans, subscriptions });
    }

    private sealed class GatedRecurringSkipRepository(
        IRecurringOccurrenceSkipRepository original, TaskCompletionSource entered, TaskCompletionSource release)
        : IRecurringOccurrenceSkipRepository
    {
        public List<Task> OriginalReadTasks { get; } = [];
        public Task<IReadOnlyList<RecurringOccurrenceSkip>>? OriginalReadTask { get; private set; }
        public Task<IReadOnlyList<RecurringOccurrenceSkip>>? HeldReadTask { get; private set; }
        public IReadOnlyList<RecurringOccurrenceSkip>? HeldOriginalRows { get; private set; }
        public Task? OriginalWriteTask { get; private set; }
        public string? WriteKind { get; private set; }
        public RecurringSkipRow? SubmittedSkip { get; private set; }
        public Guid? DeletedId { get; private set; }
        public TaskCompletionSource WritePublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<RecurringOccurrenceSkip>> GetByUserIdAsync(Guid user, CancellationToken ct = default)
        {
            var actual = original.GetByUserIdAsync(user, ct);
            OriginalReadTasks.Add(actual);
            if (OriginalReadTask is not null) return actual; // Later real alert history reads are not held again.
            OriginalReadTask = actual;
            var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldReadTask = ForwardAsync(actual, published.Task);
            published.SetResult();
            return HeldReadTask;
        }

        private async Task<IReadOnlyList<RecurringOccurrenceSkip>> ForwardAsync(
            Task<IReadOnlyList<RecurringOccurrenceSkip>> actual, Task published)
        {
            await published;
            HeldOriginalRows = await actual;
            entered.TrySetResult(); // Both the exact read and forwarding Task are already retained.
            await release.Task;
            return HeldOriginalRows;
        }

        public Task<bool> AnyForScheduleAsync(RecurringPlanKind kind, Guid schedule, CancellationToken ct = default)
        {
            var actual = original.AnyForScheduleAsync(kind, schedule, ct);
            OriginalReadTasks.Add(actual);
            return actual;
        }

        public Task AddAsync(RecurringOccurrenceSkip row, CancellationToken ct = default)
        {
            if (OriginalWriteTask is not null) throw new InvalidOperationException("The original skip write entered twice.");
            SubmittedSkip = RecurringSkipRow.From(row);
            WriteKind = "add";
            OriginalWriteTask = original.AddAsync(row, ct);
            WritePublished.TrySetResult();
            return OriginalWriteTask;
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        {
            if (OriginalWriteTask is not null) throw new InvalidOperationException("The original skip write entered twice.");
            DeletedId = id;
            WriteKind = "delete";
            OriginalWriteTask = original.DeleteAsync(id, ct);
            WritePublished.TrySetResult();
            return OriginalWriteTask;
        }
    }

    private sealed class RetainedRecurringSkipAlerts(IFinancialAlertRepository original) : IFinancialAlertRepository
    {
        public List<Task> OriginalTasks { get; } = [];
        private Task Retain(Task actual) { OriginalTasks.Add(actual); return actual; }
        private Task<T> Retain<T>(Task<T> actual) { OriginalTasks.Add(actual); return actual; }
        public Task<IReadOnlyList<FinancialAlert>> GetActiveByUserIdAsync(Guid user, CancellationToken ct = default)
            => Retain(original.GetActiveByUserIdAsync(user, ct));
        public Task<FinancialAlert?> GetByRelatedEntityAsync(Guid user, AlertType type, Guid related,
            CancellationToken ct = default) => Retain(original.GetByRelatedEntityAsync(user, type, related, ct));
        public Task AddAsync(FinancialAlert item, CancellationToken ct = default) => Retain(original.AddAsync(item, ct));
        public Task UpdateAsync(FinancialAlert item, CancellationToken ct = default) => Retain(original.UpdateAsync(item, ct));
        public Task UpsertAsync(FinancialAlert item, CancellationToken ct = default) => Retain(original.UpsertAsync(item, ct));
        public Task DismissAsync(Guid id, CancellationToken ct = default) => Retain(original.DismissAsync(id, ct));
        public Task DismissByRelatedEntityAsync(Guid user, AlertType type, Guid related, CancellationToken ct = default)
            => Retain(original.DismissByRelatedEntityAsync(user, type, related, ct));
    }


    [Theory]
    [InlineData("add", "retirement")]
    [InlineData("update", "retirement")]
    [InlineData("archive", "retirement")]
    [InlineData("delete-dependent", "retirement")]
    [InlineData("delete-empty", "retirement")]
    [InlineData("add", "replacement")]
    [InlineData("update", "replacement")]
    [InlineData("archive", "replacement")]
    [InlineData("delete-dependent", "replacement")]
    [InlineData("delete-empty", "replacement")]
    [InlineData("add", "presentation")]
    [InlineData("update", "presentation")]
    [InlineData("archive", "presentation")]
    [InlineData("delete-dependent", "presentation")]
    [InlineData("delete-empty", "presentation")]
    [InlineData("add", "valid")]
    [InlineData("update", "valid")]
    [InlineData("archive", "valid")]
    [InlineData("delete-dependent", "valid")]
    [InlineData("delete-empty", "valid")]
    public async Task Account_service_writes_recheck_the_original_loan_after_the_real_callee_read(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var clock = new AccountMutationTimeProvider();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedAccountMutationRepository? accounts = null;
        RetainedAccountMutationCurrentUser? users = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servicePublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, bodyTask = null, serviceTask = null, selectionTask = null, trackedRootTask = null;
        Task<Guid>? addTask = null;
        Task<AccountDeletionResult>? deleteTask = null;
        Guid selectedUser = default, selectedAccount = default;
        Account? trackedRoot = null;
        var originalRootDetached = false;
        var targets = new Dictionary<Guid, Guid>();
        Exception? observationFailure = null;
        var expectedFailures = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        List<Exception> cleanupFailures = [];
        try
        {
            Assert.Empty(await fixture.Context.Users.AsNoTracking().ToListAsync());
            var profileIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
            fixture.Context.Users.AddRange(profileIds.Select((id, index) => new User
            {
                Id = id,
                DisplayName = "Original account profile " + index,
                HasCompletedSetup = true,
                PreferredCurrency = Currency.INR,
                CreatedAtUtc = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
                LastModifiedAtUtc = new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc)
            }));
            await fixture.Context.SaveChangesAsync();
            var seed = new AccountRepository(fixture.Context, clock);
            foreach (var userId in profileIds)
            {
                var target = new Account
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Name = "Original target",
                    AccountType = AccountType.Cash,
                    Currency = Currency.INR,
                    InitialBalance = 100m,
                    IconKey = "cash",
                    MinimumBalanceThreshold = 2m,
                    MaximumBalanceThreshold = 250m,
                    SortOrder = 4,
                    CreatedAtUtc = new DateTime(2026, 9, 3, 8, 0, 0, DateTimeKind.Utc),
                    LastModifiedAtUtc = new DateTime(2026, 9, 4, 8, 0, 0, DateTimeKind.Utc)
                };
                targets.Add(userId, target.Id);
                await seed.AddAsync(target);
                var control = new Account
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Name = "Unrelated account",
                    AccountType = AccountType.CreditCard,
                    Currency = Currency.USD,
                    InitialBalance = -25m,
                    IconKey = "credit-card",
                    SortOrder = 7,
                    CreatedAtUtc = new DateTime(2026, 9, 5, 8, 0, 0, DateTimeKind.Utc)
                };
                await seed.AddAsync(control);
                foreach (var accountId in route == "delete-dependent"
                             ? new[] { target.Id, control.Id } : new[] { control.Id })
                {
                    var transaction = new Transaction
                    {
                        Id = Guid.NewGuid(),
                        AccountId = accountId,
                        Amount = 7m,
                        Currency = accountId == target.Id ? Currency.INR : Currency.USD,
                        TransactionType = TransactionType.Expense,
                        Category = "food",
                        Note = "Retained history",
                        TransactionDate = new DateOnly(2026, 9, 6),
                        CreatedAtUtc = new DateTime(2026, 9, 6, 8, 0, 0, DateTimeKind.Utc)
                    };
                    foreach (var entry in Kanakkupilla.Domain.Services.LedgerEntryFactory.Create(transaction))
                        transaction.LedgerEntries.Add(entry);
                    fixture.Context.Transactions.Add(transaction);
                }
                await fixture.Context.SaveChangesAsync();
            }
            fixture.Context.ChangeTracker.Clear();
            var before = await ReadAccountStateAsync(fixture.Context);
            var originalUsers = await ReadPreferenceUserRowsAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    scopedContext = context;
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped<IUserRepository>(services => new UserRepository(
                    services.GetRequiredService<KanakkupillaDbContext>(), services.GetRequiredService<TimeProvider>(),
                    services.GetRequiredService<DatabaseRequestConnection>()))
                .AddScoped<ICurrentUserProvider>(services =>
                {
                    users = new RetainedAccountMutationCurrentUser(
                        new CurrentUserProvider(services.GetRequiredService<IUserRepository>()), entered, release);
                    return users;
                })
                .AddScoped<IAccountRepository>(services =>
                {
                    accounts = new GatedAccountMutationRepository(new AccountRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(),
                        services.GetRequiredService<TimeProvider>(),
                        services.GetRequiredService<DatabaseRequestConnection>()), route, entered, release);
                    return accounts;
                })
                .AddScoped<IAccountService, AccountService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            async Task InvokeOriginalServiceAsync(IAccountService service, CancellationToken ct)
            {
                selectionTask = users!.GetUserIdAsync(ct);
                selectedUser = await (Task<Guid?>)selectionTask
                    ?? throw new InvalidOperationException("The original current profile was absent.");
                selectedAccount = targets[selectedUser]; // Choose only from the original provider's actual result.
                if (route == "update")
                {
                    var tracked = scopedContext!.Accounts.Include(row => row.Transactions)
                        .ThenInclude(row => row.LedgerEntries).SingleAsync(row => row.Id == selectedAccount, ct);
                    trackedRootTask = tracked;
                    trackedRoot = await tracked;
                }
                users.HoldServiceLookup = route == "add";
                switch (route)
                {
                    case "add":
                        addTask = service.AddAsync("  Fresh account  ", AccountType.Savings, 125m,
                            Currency.USD, "  bank  ", ct);
                        serviceTask = addTask;
                        break;
                    case "update":
                        serviceTask = service.UpdateAsync(selectedAccount, "  Revised account  ",
                            AccountType.Wallet, "  wallet  ", ct);
                        break;
                    case "archive":
                        serviceTask = service.ArchiveAsync(selectedAccount, ct);
                        break;
                    case "delete-dependent":
                    case "delete-empty":
                        deleteTask = service.DeleteAsync(selectedAccount, ct);
                        serviceTask = deleteTask;
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(route));
                }
                servicePublished.TrySetResult(); // Actual typed child assigned before publication, even if terminal.
                await serviceTask;
                if (trackedRoot is not null)
                    originalRootDetached = scopedContext!.Entry(trackedRoot).State == EntityState.Detached;
            }
            producer = runner.RunAsync<IAccountService>((service, ct) =>
            {
                bodyTask = InvokeOriginalServiceAsync(service, ct);
                bodyPublished.TrySetResult(); // The encompassing original body is distinct from its service child.
                return bodyTask;
            }, CancellationToken.None);
            var first = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(first, entered.Task))
            {
                await producer;
                throw new InvalidOperationException("The original account service did not reach the held callee.");
            }
            await Task.WhenAll(entered.Task, bodyPublished.Task, servicePublished.Task)
                .WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(originalLoan);
            Assert.NotNull(accounts);
            Assert.NotNull(users);
            Assert.NotNull(bodyTask);
            Assert.NotNull(serviceTask);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.False(producer.IsCompleted);
            Assert.False(bodyTask!.IsCompleted);
            Assert.False(serviceTask!.IsCompleted);
            Assert.Null(accounts!.OriginalWriteTask);
            if (route == "add")
            {
                Assert.Equal(selectedUser, users!.HeldOriginalUser);
                Assert.NotNull(users.OriginalHeldUserTask);
                Assert.NotNull(users.HeldUserTask);
            }
            else if (route is "update" or "archive")
            {
                Assert.NotNull(accounts.OriginalAccountTask);
                Assert.NotNull(accounts.HeldAccountTask);
                Assert.Equal(selectedAccount, accounts.OriginalAccount!.Id);
                Assert.Equal(selectedUser, accounts.OriginalAccount.UserId);
                if (route == "update") Assert.NotSame(trackedRoot, accounts.OriginalAccount);
            }
            else
            {
                Assert.NotNull(accounts.OriginalDependentTask);
                Assert.NotNull(accounts.HeldDependentTask);
                Assert.Equal(route == "delete-dependent", accounts.OriginalHasDependents);
            }
            var originalTarget = Assert.Single(before.Accounts, row => row.Id == selectedAccount);
            var originalOpening = Assert.Single(await ReadAccountMutationTransactionRowsAsync(fixture.Context),
                row => row.AccountId == selectedAccount && row.Opening);
            var beforeUnchangedFinancial = await ReadAccountMutationFinancialControlsAsync(
                fixture.Context, route == "add" ? Guid.Empty : selectedAccount);
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            release.TrySetResult();
            async Task<Exception?> ObserveOriginalAsync(Task task)
            {
                var failure = await Record.ExceptionAsync(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
                if (failure is TimeoutException)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return failure; // An observation deadline never means original settlement.
            }
            var producerFailure = await ObserveOriginalAsync(producer);
            var bodyFailure = await ObserveOriginalAsync(bodyTask!);
            var serviceFailure = await ObserveOriginalAsync(serviceTask!);
            await accounts.WritePublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(accounts.OriginalWriteTask);
            var writeFailure = await ObserveOriginalAsync(accounts.OriginalWriteTask!);
            Assert.Equal(route switch
            {
                "add" => "add",
                "delete-empty" => "delete",
                _ => "update"
            }, accounts.WriteKind);
            var after = await ReadAccountStateAsync(fixture.Context);
            if (change is "retirement" or "replacement")
            {
                Assert.IsType<InvalidOperationException>(writeFailure);
                Assert.Same(writeFailure, serviceFailure);
                Assert.Same(writeFailure, bodyFailure);
                Assert.Same(writeFailure, producerFailure);
                Assert.Equal(before.Accounts, after.Accounts);
                Assert.Equal(before.Transactions, after.Transactions);
                Assert.Equal(before.Ledger, after.Ledger);
            }
            else
            {
                Assert.Null(writeFailure);
                Assert.Null(serviceFailure);
                Assert.Null(bodyFailure);
                Assert.Null(producerFailure);
                Guid affected;
                if (route == "add")
                {
                    affected = await addTask!;
                    Assert.NotEqual(Guid.Empty, affected);
                    Assert.Equal(accounts.SubmittedBeforeWrite!.Id, affected);
                    var added = Assert.Single(after.Accounts, row => row.Id == affected);
                    Assert.Equal(accounts.SubmittedBeforeWrite, added);
                    Assert.Equal("Fresh account", added.Name);
                    Assert.Equal("bank", added.Icon);
                    Assert.Equal(selectedUser, added.UserId);
                    Assert.Equal(AccountType.Savings, added.Type);
                    Assert.Equal(Currency.USD, added.Currency);
                    Assert.Equal(125m, added.InitialBalance);
                    Assert.Equal(before.Accounts, after.Accounts.Where(row => row.Id != affected).ToArray());
                }
                else
                {
                    affected = selectedAccount;
                    Assert.Equal(before.Accounts.Where(row => row.Id != affected).ToArray(),
                        after.Accounts.Where(row => row.Id != affected).ToArray());
                    if (route == "delete-empty")
                    {
                        Assert.Equal(AccountDeletionResult.Deleted, await deleteTask!);
                        Assert.DoesNotContain(after.Accounts, row => row.Id == affected);
                        Assert.DoesNotContain(await ReadAccountMutationTransactionRowsAsync(fixture.Context),
                            row => row.AccountId == affected);
                        Assert.Empty(await fixture.Context.LedgerEntries.AsNoTracking()
                            .Where(row => row.AccountId == affected).ToArrayAsync());
                    }
                    else
                    {
                        var actual = Assert.Single(after.Accounts, row => row.Id == affected);
                        var expected = route == "update"
                            ? originalTarget with
                            {
                                Name = "Revised account",
                                Type = AccountType.Wallet,
                                Icon = "wallet",
                                Modified = clock.GetUtcNow().UtcDateTime
                            }
                            : originalTarget with { Archived = true, Modified = clock.GetUtcNow().UtcDateTime };
                        Assert.Equal(expected, actual); // All 14 original account fields, not tracked state.
                        if (route == "update") Assert.True(originalRootDetached);
                        if (route == "delete-dependent")
                            Assert.Equal(AccountDeletionResult.Archived, await deleteTask!);
                    }
                }
                if (route != "delete-empty")
                {
                    var opening = Assert.Single(await ReadAccountMutationTransactionRowsAsync(fixture.Context),
                        row => row.AccountId == affected && row.Opening);
                    if (route == "add")
                    {
                        var account = Assert.Single(after.Accounts, row => row.Id == affected);
                        Assert.Equal(account.Created, opening.Created);
                        Assert.Null(opening.Modified);
                        Assert.Equal(125m, opening.Amount);
                        Assert.Equal(Currency.USD, opening.Currency);
                        Assert.Equal(TransactionType.Income, opening.Type);
                        Assert.Equal(Kanakkupilla.Domain.Services.OpeningBalanceTransactionFactory.Category, opening.Category);
                        Assert.Equal(Kanakkupilla.Domain.Services.OpeningBalanceTransactionFactory.Note, opening.Note);
                    }
                    else Assert.Equal(originalOpening with { Modified = clock.GetUtcNow().UtcDateTime }, opening);
                    var entry = Assert.Single(await fixture.Context.LedgerEntries.AsNoTracking()
                        .Where(row => row.TransactionId == opening.Id).ToArrayAsync());
                    Assert.NotEqual(Guid.Empty, entry.Id);
                    Assert.Equal(affected, entry.AccountId);
                    Assert.Equal(opening.Amount, entry.Amount);
                    Assert.Equal(opening.Currency, entry.Currency);
                    Assert.Equal(LedgerDirection.Credit, entry.Direction);
                    Assert.Equal(opening.Created, entry.CreatedAtUtc);
                }
                Assert.Equal(beforeUnchangedFinancial,
                    await ReadAccountMutationFinancialControlsAsync(fixture.Context, affected));
            }
            Assert.Equal(before.Alerts, after.Alerts);
            Assert.Equal(originalUsers, await ReadPreferenceUserRowsAsync(fixture.Context));
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            foreach (var expected in new[] { producerFailure, bodyFailure, serviceFailure, writeFailure })
                if (expected is not null) expectedFailures.Add(expected);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Release every forwarding supplier before joining any original producer.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && expectedFailures.Contains(failure)) return;
                if (!cleanupFailures.Any(retained => ReferenceEquals(retained, failure))) cleanupFailures.Add(failure);
            }
            IEnumerable<Task?> OriginalTasks()
            {
                yield return producer; yield return bodyTask; yield return serviceTask;
                yield return selectionTask; yield return trackedRootTask;
                if (users is not null)
                {
                    foreach (var task in users.OriginalTasks) yield return task;
                    yield return users.HeldUserTask;
                }
                if (accounts is not null)
                {
                    yield return accounts.OriginalAccountTask; yield return accounts.HeldAccountTask;
                    yield return accounts.OriginalDependentTask; yield return accounts.HeldDependentTask;
                    yield return accounts.OriginalWriteTask;
                }
            }
            foreach (var task in OriginalTasks())
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original account observation and settlement failed.", cleanupFailures);
    }

    private sealed record AccountMutationTransactionRow(Guid Id, Guid AccountId, decimal Amount,
        Currency Currency, TransactionType Type, string Category, string? Note, DateOnly Date,
        DateTime Created, DateTime? Modified, Guid? Transfer, Guid? Recurring, bool Opening,
        Guid? Reversal, Guid? Supersedes, string? Correction, DateTime? CorrectionRecorded);

    private static async Task<AccountMutationTransactionRow[]> ReadAccountMutationTransactionRowsAsync(
        KanakkupillaDbContext context)
        => (await context.Transactions.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync())
            .Select(row => new AccountMutationTransactionRow(row.Id, row.AccountId, row.Amount, row.Currency,
                row.TransactionType, row.Category, row.Note, row.TransactionDate, row.CreatedAtUtc,
                row.LastModifiedAtUtc, row.TransferToAccountId, row.RecurringTransactionId, row.IsOpeningBalance,
                row.ReversalOfTransactionId, row.SupersedesTransactionId, row.CorrectionReason,
                row.CorrectionRecordedAtUtc)).ToArray();

    private static async Task<(string Transactions, string Ledger)> ReadAccountMutationFinancialControlsAsync(
        KanakkupillaDbContext context, Guid excludedOpeningAccount)
    {
        var transactions = (await ReadAccountMutationTransactionRowsAsync(context))
            .Where(row => !row.Opening || row.AccountId != excludedOpeningAccount).ToArray();
        var ledger = await context.LedgerEntries.AsNoTracking()
            .Where(row => !row.Transaction.IsOpeningBalance || row.AccountId != excludedOpeningAccount)
            .OrderBy(row => row.Id).Select(row => new
            {
                row.Id,
                row.TransactionId,
                row.AccountId,
                row.Direction,
                row.Amount,
                row.Currency,
                row.CreatedAtUtc
            }).ToArrayAsync();
        return (System.Text.Json.JsonSerializer.Serialize(transactions),
            System.Text.Json.JsonSerializer.Serialize(ledger));
    }

    private sealed class RetainedAccountMutationCurrentUser(
        ICurrentUserProvider original, TaskCompletionSource entered, TaskCompletionSource release) : ICurrentUserProvider
    {
        public bool HoldServiceLookup { get; set; }
        public List<Task> OriginalTasks { get; } = [];
        public Task<Guid?>? OriginalHeldUserTask { get; private set; }
        public Task<Guid?>? HeldUserTask { get; private set; }
        public Guid? HeldOriginalUser { get; private set; }

        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
        {
            var actual = original.GetUserIdAsync(ct);
            OriginalTasks.Add(actual); // The selection and service requests are both real original provider calls.
            if (!HoldServiceLookup) return actual;
            if (OriginalHeldUserTask is not null) throw new InvalidOperationException("The held profile was requested twice.");
            OriginalHeldUserTask = actual;
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldUserTask = ForwardAsync(actual, publication.Task);
            publication.SetResult();
            return HeldUserTask;
        }

        private async Task<Guid?> ForwardAsync(Task<Guid?> actual, Task publication)
        {
            await publication;
            HeldOriginalUser = await actual;
            entered.TrySetResult(); // Both original and forwarding task fields have been assigned.
            await release.Task;
            return HeldOriginalUser;
        }

        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
            => original.GetSnapshotAsync(ct);
        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
            => original.GetPreferredCurrencyAsync(ct);
    }

    private sealed class GatedAccountMutationRepository(
        IAccountRepository original, string route, TaskCompletionSource entered, TaskCompletionSource release)
        : IAccountRepository
    {
        public Task<Account?>? OriginalAccountTask { get; private set; }
        public Task<Account?>? HeldAccountTask { get; private set; }
        public Account? OriginalAccount { get; private set; }
        public Task<bool>? OriginalDependentTask { get; private set; }
        public Task<bool>? HeldDependentTask { get; private set; }
        public bool OriginalHasDependents { get; private set; }
        public Task? OriginalWriteTask { get; private set; }
        public TaskCompletionSource WritePublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? WriteKind { get; private set; }
        public AccountRow? SubmittedBeforeWrite { get; private set; }

        public Task<Account?> GetByIdAsync(Guid id, CancellationToken ct = default)
        {
            var actual = original.GetByIdAsync(id, ct);
            if (route is not ("update" or "archive")) return actual;
            if (OriginalAccountTask is not null) throw new InvalidOperationException("The held account was requested twice.");
            OriginalAccountTask = actual;
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldAccountTask = ForwardAccountAsync(actual, publication.Task);
            publication.SetResult();
            return HeldAccountTask;
        }

        private async Task<Account?> ForwardAccountAsync(Task<Account?> actual, Task publication)
        {
            await publication;
            OriginalAccount = await actual;
            entered.TrySetResult();
            await release.Task;
            return OriginalAccount; // Return the actual row/null, not a manufactured ownership result.
        }

        public Task<bool> HasDependentsAsync(Guid id, CancellationToken ct = default)
        {
            var actual = original.HasDependentsAsync(id, ct);
            if (OriginalDependentTask is not null) throw new InvalidOperationException("The dependent read was requested twice.");
            OriginalDependentTask = actual;
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldDependentTask = ForwardDependentAsync(actual, publication.Task);
            publication.SetResult();
            return HeldDependentTask;
        }

        private async Task<bool> ForwardDependentAsync(Task<bool> actual, Task publication)
        {
            await publication;
            OriginalHasDependents = await actual;
            entered.TrySetResult();
            await release.Task;
            return OriginalHasDependents; // The real database supplies both true and false branches.
        }

        public Task AddAsync(Account account, CancellationToken ct = default) => Write(account, ct, add: true);
        public Task UpdateAsync(Account account, CancellationToken ct = default) => Write(account, ct, add: false);
        private Task Write(Account account, CancellationToken ct, bool add)
        {
            SubmittedBeforeWrite = new AccountRow(account.Id, account.UserId, account.OwnerId, account.Name,
                account.AccountType, account.Currency, account.InitialBalance, account.IconKey,
                account.MinimumBalanceThreshold, account.MaximumBalanceThreshold, account.IsArchived,
                account.CreatedAtUtc, account.LastModifiedAtUtc, account.SortOrder);
            if (OriginalWriteTask is not null) throw new InvalidOperationException("The original account write was entered twice.");
            WriteKind = add ? "add" : "update";
            OriginalWriteTask = add ? original.AddAsync(account, ct) : original.UpdateAsync(account, ct);
            WritePublished.TrySetResult();
            return OriginalWriteTask; // Retain and forward the real repository Task, including its original fault.
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        {
            if (OriginalWriteTask is not null) throw new InvalidOperationException("The original account write was entered twice.");
            WriteKind = "delete";
            OriginalWriteTask = original.DeleteAsync(id, ct);
            WritePublished.TrySetResult();
            return OriginalWriteTask;
        }

        public Task<IReadOnlyList<Account>> GetByUserIdAsync(Guid id, CancellationToken ct = default)
            => original.GetByUserIdAsync(id, ct);
        public Task<IReadOnlyList<Account>> GetActiveByUserIdAsync(Guid id, CancellationToken ct = default)
            => original.GetActiveByUserIdAsync(id, ct);
        public Task<decimal> GetCurrentBalanceAsync(Guid id, CancellationToken ct = default)
            => original.GetCurrentBalanceAsync(id, ct);
        public Task<IReadOnlyDictionary<Guid, decimal>> GetCurrentBalancesAsync(
            IEnumerable<Guid> ids, CancellationToken ct = default) => original.GetCurrentBalancesAsync(ids, ct);
        public Task<decimal> GetTotalBalanceForUserAsync(Guid id, CancellationToken ct = default)
            => original.GetTotalBalanceForUserAsync(id, ct);
    }

    private sealed class AccountMutationTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);
    }

    [Theory]
    [InlineData("navigation", false, "retirement")]
    [InlineData("navigation", true, "retirement")]
    [InlineData("font", false, "retirement")]
    [InlineData("font", true, "retirement")]
    [InlineData("privacy", false, "retirement")]
    [InlineData("privacy", true, "retirement")]
    [InlineData("navigation", false, "presentation")]
    [InlineData("navigation", true, "presentation")]
    [InlineData("font", false, "presentation")]
    [InlineData("font", true, "presentation")]
    [InlineData("privacy", false, "presentation")]
    [InlineData("privacy", true, "presentation")]
    [InlineData("navigation", false, "valid")]
    [InlineData("navigation", true, "valid")]
    [InlineData("font", false, "valid")]
    [InlineData("font", true, "valid")]
    [InlineData("privacy", false, "valid")]
    [InlineData("privacy", true, "valid")]
    [InlineData("navigation", false, "replacement")]
    [InlineData("navigation", true, "replacement")]
    [InlineData("font", true, "no-op")]
    [InlineData("privacy", true, "no-op")]
    [InlineData("navigation", false, "cancellation")]
    [InlineData("navigation", true, "cancellation")]
    public async Task Preference_writes_recheck_the_same_loan_after_the_actual_row_or_null_lookup(
        string route, bool existing, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var callerCancellation = new CancellationTokenSource();
        var clock = new PreferenceRecordingTimeProvider();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedPreferenceUserRepository? gatedUsers = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servicePublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, serviceTask = null;
        CancellationToken operationToken = default;
        Exception? observationFailure = null;
        var expectedFailures = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        List<Exception> cleanupFailures = [];
        try
        {
            Assert.Empty(await fixture.Context.Users.AsNoTracking().ToListAsync());
            if (existing)
            {
                fixture.Context.Users.Add(new User
                {
                    Id = Guid.NewGuid(),
                    DisplayName = "Original preference profile",
                    PreferredCurrency = Currency.USD,
                    PreferredLanguage = "ta",
                    ThemePreference = ThemePreference.Dark,
                    HasCompletedSetup = true,
                    IsPinEnabled = true,
                    PinHash = "test-only-preserved-pin-hash",
                    FailedPinAttempts = 3,
                    LastFailedPinAttemptUtc = new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc),
                    PinLockedUntilUtc = new DateTime(2026, 6, 10, 9, 0, 0, DateTimeKind.Utc),
                    IsBiometricEnabled = true,
                    AreLocalNotificationsEnabled = true,
                    AreAmountsHidden = change == "no-op" && route == "privacy",
                    FontScale = change == "no-op" && route == "font" ? 1.3 : 1.0,
                    BottomNavigationLayout = "income|subscriptions|dashboard|emis",
                    CreatedAtUtc = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc),
                    LastModifiedAtUtc = new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc)
                });
                await fixture.Context.SaveChangesAsync();
            }
            var before = await ReadPreferenceUserRowsAsync(fixture.Context);
            var beforeControls = await ReadAccountStateAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    scopedContext = context;
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped<IUserRepository>(services =>
                {
                    var actual = new UserRepository(services.GetRequiredService<KanakkupillaDbContext>(),
                        services.GetRequiredService<TimeProvider>(), services.GetRequiredService<DatabaseRequestConnection>());
                    gatedUsers = new GatedPreferenceUserRepository(actual, entered, release);
                    return gatedUsers;
                })
                .AddScoped<INavigationPreferenceService, NavigationPreferenceService>()
                .AddScoped<IFontScalePreferenceService, FontScalePreferenceService>()
                .AddScoped<IPrivacyPresentationPreferenceService, PrivacyPresentationPreferenceService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            producer = route switch
            {
                "navigation" => runner.RunForCurrentLifecycleAsync<INavigationPreferenceService>((service, ct) =>
                {
                    operationToken = ct;
                    serviceTask = service.SaveLayoutAsync([" SUBSCRIPTIONS ", "dashboard", "income", "emis"], ct);
                    servicePublished.TrySetResult(); // Exact returned service body is assigned before publication.
                    return serviceTask;
                }, callerCancellation.Token),
                "font" => runner.RunForCurrentLifecycleAsync<IFontScalePreferenceService>((service, ct) =>
                {
                    operationToken = ct;
                    serviceTask = service.SetScaleAsync(1.26, ct);
                    servicePublished.TrySetResult();
                    return serviceTask;
                }, callerCancellation.Token),
                "privacy" => runner.RunForCurrentLifecycleAsync<IPrivacyPresentationPreferenceService>((service, ct) =>
                {
                    operationToken = ct;
                    serviceTask = service.SetAmountsHiddenAsync(true, ct);
                    servicePublished.TrySetResult();
                    return serviceTask;
                }, callerCancellation.Token),
                _ => throw new ArgumentOutOfRangeException(nameof(route))
            };
            var first = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(first, entered.Task))
            {
                await producer;
                throw new InvalidOperationException("The preference service did not reach its original user lookup.");
            }
            await Task.WhenAll(entered.Task, servicePublished.Task).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(originalLoan);
            Assert.NotNull(scopedContext);
            Assert.NotNull(serviceTask);
            Assert.NotNull(gatedUsers);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.True(gatedUsers!.OriginalGetReturned);
            Assert.NotNull(gatedUsers.OriginalGetTask);
            Assert.NotNull(gatedUsers.HeldGetTask);
            var actualLookup = await gatedUsers.OriginalGetTask!.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Same(actualLookup, gatedUsers.OriginalUser);
            if (existing) Assert.Equal(Assert.Single(before), PreferenceRow(actualLookup!));
            else Assert.Null(actualLookup); // Real initialized table lookup, not a fabricated null.
            Assert.False(producer.IsCompleted);
            Assert.False(serviceTask!.IsCompleted);
            Assert.Null(gatedUsers.OriginalWriteTask);
            if (change is "retirement" or "no-op") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            if (change == "cancellation") callerCancellation.Cancel();
            release.TrySetResult();
            async Task<Exception?> ObserveOriginalAsync(Task task)
            {
                var failure = await Record.ExceptionAsync(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
                if (failure is TimeoutException)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                return failure; // A deadline is an observation error, never original settlement.
            }
            var producerFailure = await ObserveOriginalAsync(producer);
            var serviceFailure = await ObserveOriginalAsync(serviceTask);
            var writeFailure = gatedUsers.OriginalWriteTask is null ? null
                : await ObserveOriginalAsync(gatedUsers.OriginalWriteTask);
            var after = await ReadPreferenceUserRowsAsync(fixture.Context);
            if (change == "no-op")
            {
                Assert.Null(producerFailure);
                Assert.Null(serviceFailure);
                Assert.Null(gatedUsers.OriginalWriteTask);
                Assert.Null(gatedUsers.SubmittedUser);
                Assert.Equal(before, after); // Retiring a loan must not turn a true no-op into a write.
            }
            else
            {
                await gatedUsers.WritePublished.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.NotNull(gatedUsers.OriginalWriteTask);
                Assert.Equal(existing ? "update" : "add", gatedUsers.WriteKind);
                Assert.Equal(operationToken, gatedUsers.WriteToken); // Actual linked operation token, not caller identity.
                Assert.NotNull(gatedUsers.SubmittedUser);
                if (change is "retirement" or "replacement")
                {
                    Assert.IsType<InvalidOperationException>(writeFailure);
                    Assert.Same(writeFailure, serviceFailure);
                    Assert.Same(serviceFailure, producerFailure);
                    Assert.Equal(before, after);
                }
                else if (change == "cancellation")
                {
                    var actualCancellation = Assert.IsAssignableFrom<OperationCanceledException>(writeFailure);
                    Assert.IsAssignableFrom<OperationCanceledException>(serviceFailure);
                    Assert.IsAssignableFrom<OperationCanceledException>(producerFailure);
                    Assert.True(gatedUsers.WriteToken.IsCancellationRequested);
                    Assert.Equal(gatedUsers.WriteToken, actualCancellation.CancellationToken);
                    Assert.Equal(before, after); // Successful Get was forwarded; real Add/Update observes cancellation.
                }
                else
                {
                    Assert.Null(writeFailure);
                    Assert.Null(serviceFailure);
                    Assert.Null(producerFailure);
                    var actual = Assert.Single(after);
                    var submitted = gatedUsers.RowBeforeWrite!;
                    Assert.NotEqual(Guid.Empty, actual.Id);
                    var expected = route switch
                    {
                        "navigation" => submitted with { Navigation = "subscriptions|dashboard|income|emis" },
                        "font" => submitted with { Font = 1.3 },
                        "privacy" => submitted with { Hidden = true },
                        _ => throw new ArgumentOutOfRangeException(nameof(route))
                    };
                    if (existing)
                    {
                        var original = Assert.Single(before);
                        expected = route switch
                        {
                            "navigation" => original with { Navigation = "subscriptions|dashboard|income|emis", Modified = clock.ReturnedTimes[^1].UtcDateTime },
                            "font" => original with { Font = 1.3, Modified = clock.ReturnedTimes[^1].UtcDateTime },
                            "privacy" => original with { Hidden = true, Modified = clock.ReturnedTimes[^1].UtcDateTime },
                            _ => throw new ArgumentOutOfRangeException(nameof(route))
                        };
                        Assert.True(gatedUsers.RowAfterWriteEntry!.Modified > submitted.Modified);
                    }
                    else
                    {
                        var defaults = new PreferenceUserRow(submitted.Id, "Local user", Currency.INR, "en",
                            ThemePreference.System, false, false, null, 0, null, null, false, false,
                            false, 1.0, string.Empty, clock.ReturnedTimes[0].UtcDateTime,
                            clock.ReturnedTimes[^1].UtcDateTime);
                        expected = route switch
                        {
                            "navigation" => defaults with { Navigation = "subscriptions|dashboard|income|emis" },
                            "font" => defaults with { Font = 1.3 },
                            "privacy" => defaults with { Hidden = true },
                            _ => throw new ArgumentOutOfRangeException(nameof(route))
                        };
                        Assert.Equal(expected, submitted);
                        Assert.Equal(submitted, gatedUsers.RowAfterWriteEntry); // Add does not rewrite service timestamps.
                        Assert.Equal(clock.ReturnedTimes[0].UtcDateTime, actual.Created);
                        Assert.Equal(clock.ReturnedTimes[^1].UtcDateTime, actual.Modified);
                        if (route == "navigation") Assert.True(actual.Modified > actual.Created);
                        else Assert.Equal(actual.Created, actual.Modified);
                    }
                    Assert.Equal(expected, actual); // All 18 scalar/security/preference fields are accounted for.
                }
            }
            var controls = await ReadAccountStateAsync(fixture.Context);
            Assert.Equal(beforeControls.Accounts, controls.Accounts);
            Assert.Equal(beforeControls.Alerts, controls.Alerts);
            Assert.Equal(beforeControls.Transactions, controls.Transactions);
            Assert.Equal(beforeControls.Ledger, controls.Ledger);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            foreach (var expected in new[] { producerFailure, serviceFailure, writeFailure })
                if (expected is not null) expectedFailures.Add(expected);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Release the actual lookup forwarding gate before every original task join.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && expectedFailures.Contains(failure)) return;
                if (!cleanupFailures.Any(retained => ReferenceEquals(retained, failure))) cleanupFailures.Add(failure);
            }
            foreach (var task in new[] { producer, serviceTask, gatedUsers?.OriginalGetTask,
                         gatedUsers?.HeldGetTask, gatedUsers?.OriginalWriteTask })
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { callerCancellation.Dispose(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original preference observation and settlement failed.", cleanupFailures);
    }

    private sealed record PreferenceUserRow(Guid Id, string Name, Currency Currency, string Language,
        ThemePreference Theme, bool Setup, bool PinEnabled, string? PinHash, int FailedPinAttempts,
        DateTime? LastFailedPin, DateTime? LockedUntil, bool Biometric, bool Notifications,
        bool Hidden, double Font, string Navigation, DateTime Created, DateTime? Modified);

    private static PreferenceUserRow PreferenceRow(User row) => new(row.Id, row.DisplayName,
        row.PreferredCurrency, row.PreferredLanguage, row.ThemePreference, row.HasCompletedSetup,
        row.IsPinEnabled, row.PinHash, row.FailedPinAttempts, row.LastFailedPinAttemptUtc,
        row.PinLockedUntilUtc, row.IsBiometricEnabled, row.AreLocalNotificationsEnabled,
        row.AreAmountsHidden, row.FontScale, row.BottomNavigationLayout, row.CreatedAtUtc, row.LastModifiedAtUtc);

    private static async Task<PreferenceUserRow[]> ReadPreferenceUserRowsAsync(KanakkupillaDbContext context)
        => (await context.Users.AsNoTracking().OrderBy(row => row.Id).ToListAsync()).Select(PreferenceRow).ToArray();

    private sealed class GatedPreferenceUserRepository(
        IUserRepository original, TaskCompletionSource entered, TaskCompletionSource release) : IUserRepository
    {
        public Task<User?>? OriginalGetTask { get; private set; }
        public Task<User?>? HeldGetTask { get; private set; }
        public User? OriginalUser { get; private set; }
        public bool OriginalGetReturned { get; private set; }
        public Task? OriginalWriteTask { get; private set; }
        public TaskCompletionSource WritePublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public User? SubmittedUser { get; private set; }
        public PreferenceUserRow? RowBeforeWrite { get; private set; }
        public PreferenceUserRow? RowAfterWriteEntry { get; private set; }
        public string? WriteKind { get; private set; }
        public CancellationToken WriteToken { get; private set; }

        public Task<User?> GetAsync(CancellationToken ct = default)
        {
            if (OriginalGetTask is not null) throw new InvalidOperationException("Original preference lookup was invoked twice.");
            OriginalGetTask = original.GetAsync(ct);
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldGetTask = ForwardOriginalAsync(OriginalGetTask, publication.Task);
            publication.SetResult(); // Both exact task fields are assigned before an entered observation.
            return HeldGetTask;
        }

        private async Task<User?> ForwardOriginalAsync(Task<User?> actual, Task publication)
        {
            await publication;
            OriginalUser = await actual;
            OriginalGetReturned = true; // A factual successful null return differs from no entry/fault.
            entered.TrySetResult();
            await release.Task;
            return OriginalUser; // Preserve real successful lookup even if the operation token was since canceled.
        }

        public Task AddAsync(User user, CancellationToken ct = default) => ForwardWrite(user, ct, add: true);
        public Task UpdateAsync(User user, CancellationToken ct = default) => ForwardWrite(user, ct, add: false);

        private Task ForwardWrite(User user, CancellationToken ct, bool add)
        {
            if (OriginalWriteTask is not null) throw new InvalidOperationException("Original preference write was invoked twice.");
            SubmittedUser = user;
            RowBeforeWrite = PreferenceRow(user);
            WriteKind = add ? "add" : "update";
            WriteToken = ct;
            var actual = add ? original.AddAsync(user, ct) : original.UpdateAsync(user, ct);
            OriginalWriteTask = actual;
            RowAfterWriteEntry = PreferenceRow(user);
            WritePublished.TrySetResult(); // Exact real Add/Update Task is retained first; it may already be terminal.
            return actual;
        }
    }

    private sealed class PreferenceRecordingTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<DateTimeOffset> _times = [];
        public DateTimeOffset[] ReturnedTimes { get { lock (_sync) return _times.ToArray(); } }
        public override DateTimeOffset GetUtcNow()
        {
            lock (_sync)
            {
                var actual = new DateTimeOffset(2026, 9, 12, 8, 0, 0, TimeSpan.Zero).AddSeconds(_times.Count);
                _times.Add(actual);
                return actual;
            }
        }
    }

    [Theory]
    [InlineData("create-asset", "retirement")]
    [InlineData("update-asset", "retirement")]
    [InlineData("archive-asset", "retirement")]
    [InlineData("valuation", "retirement")]
    [InlineData("create-liability", "retirement")]
    [InlineData("update-liability", "retirement")]
    [InlineData("archive-liability", "retirement")]
    [InlineData("create-asset", "replacement")]
    [InlineData("update-asset", "replacement")]
    [InlineData("archive-asset", "replacement")]
    [InlineData("valuation", "replacement")]
    [InlineData("create-liability", "replacement")]
    [InlineData("update-liability", "replacement")]
    [InlineData("archive-liability", "replacement")]
    [InlineData("create-asset", "presentation")]
    [InlineData("update-asset", "presentation")]
    [InlineData("archive-asset", "presentation")]
    [InlineData("valuation", "presentation")]
    [InlineData("create-liability", "presentation")]
    [InlineData("update-liability", "presentation")]
    [InlineData("archive-liability", "presentation")]
    [InlineData("create-asset", "valid")]
    [InlineData("update-asset", "valid")]
    [InlineData("archive-asset", "valid")]
    [InlineData("valuation", "valid")]
    [InlineData("create-liability", "valid")]
    [InlineData("update-liability", "valid")]
    [InlineData("archive-liability", "valid")]
    public async Task Balance_sheet_mutations_recheck_the_same_loan_after_the_original_user_await(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedAccountCurrentUserProvider? gatedUser = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var childPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, body = null, child = null;
        Task<Guid>? guidChild = null;
        Guid? selectedUser = null, returnedId = null;
        Exception? observationFailure = null, producerFailure = null;
        List<Exception> cleanupFailures = [];
        try
        {
            Assert.Empty(await fixture.Context.Users.AsNoTracking().ToListAsync());
            var first = new User { Id = Guid.NewGuid(), DisplayName = "First balance profile", HasCompletedSetup = true };
            var second = new User { Id = Guid.NewGuid(), DisplayName = "Second balance profile", HasCompletedSetup = true };
            var created = new DateTime(2026, 7, 10, 8, 0, 0, DateTimeKind.Utc);
            var date = new DateOnly(2026, 7, 10);
            var assets = new Dictionary<Guid, Guid>();
            var liabilities = new Dictionary<Guid, Guid>();
            fixture.Context.Users.AddRange(first, second);
            foreach (var seedUser in new[] { first, second })
            {
                var asset = Asset.Create(seedUser.Id, "Original asset", AssetCategory.Other, "Original notes", created);
                var liability = Liability.Create(seedUser.Id, "Original liability", LiabilityCategory.PersonalLoan,
                    500m, Currency.INR, 5m, null, null, "Original debt notes", created);
                assets.Add(seedUser.Id, asset.Id);
                liabilities.Add(seedUser.Id, liability.Id);
                fixture.Context.Assets.Add(asset);
                fixture.Context.AssetOwnerships.Add(AssetOwnership.Create(asset.Id, null, 100m, created));
                fixture.Context.AssetValuationSnapshots.Add(AssetValuationSnapshot.Create(asset.Id,
                    1_000m, Currency.INR, date, AssetValuationMethod.ManualEstimate,
                    "Original estimate", ValuationConfidence.Medium, "Original valuation notes", null, created));
                fixture.Context.Liabilities.Add(liability);
            }
            await fixture.Context.SaveChangesAsync();
            var before = await ReadBalanceRowsAsync(fixture.Context);
            var beforeUsers = await ReadBalanceUserRowsAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(TimeProvider.System)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    scopedContext = context; // Original scope owns this context; fixture owns connection.
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped<ICurrentUserProvider>(services =>
                {
                    var actual = new CurrentUserProvider(new UserRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(), TimeProvider.System));
                    var gate = new GatedAccountCurrentUserProvider(actual, "balance", entered, release);
                    gatedUser = gate;
                    return gate;
                })
                .AddScoped<IBalanceSheetRepository, BalanceSheetRepository>()
                .AddScoped<IAccountRepository, AccountRepository>()
                .AddScoped<PhaseOneRepository>()
                .AddScoped<ILoanEmiRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IExchangeRateRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IHouseholdMemberRepository>(services => services.GetRequiredService<PhaseOneRepository>())
                .AddScoped<IBalanceSheetService, BalanceSheetService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            producer = runner.RunAsync<IBalanceSheetService>((service, ct) =>
            {
                body = InvokeOriginalBalanceMutationAsync(service, ct);
                bodyPublished.TrySetResult(); // Original returned body retained before readiness observation.
                return body;
            }, CancellationToken.None);

            async Task InvokeOriginalBalanceMutationAsync(IBalanceSheetService service, CancellationToken ct)
            {
                selectedUser = await gatedUser!.CaptureOriginalSelectionAsync(ct);
                var userId = selectedUser ?? throw new InvalidOperationException("Actual profile lookup returned no user.");
                var assetId = assets[userId];
                var liabilityId = liabilities[userId];
                var valuation = new AssetValuationInputDto(2_500m, Currency.INR, date,
                    AssetValuationMethod.MarketComparison, "Current estimate", ValuationConfidence.High, "Current notes");
                var debt = new SaveLiabilityDto(" Updated liability ", LiabilityCategory.PersonalLoan,
                    750m, Currency.INR, 6m, assetId, Notes: "Updated debt notes");
                switch (route)
                {
                    case "create-asset":
                        guidChild = service.CreateAssetAsync(new CreateAssetDto(" Created asset ",
                            AssetCategory.Investment, "Created notes", [new AssetOwnershipInputDto(null, 100m)], valuation), ct);
                        child = guidChild;
                        break;
                    case "update-asset":
                        child = service.UpdateAssetAsync(assetId, new UpdateAssetDto(" Updated asset ",
                            AssetCategory.Investment, "Updated notes", [new AssetOwnershipInputDto(null, 100m)]), ct);
                        break;
                    case "archive-asset": child = service.ArchiveAssetAsync(assetId, ct); break;
                    case "valuation": guidChild = service.RecordValuationAsync(assetId, valuation, ct: ct); child = guidChild; break;
                    case "create-liability": guidChild = service.CreateLiabilityAsync(debt, ct); child = guidChild; break;
                    case "update-liability": child = service.UpdateLiabilityAsync(liabilityId, debt, ct); break;
                    case "archive-liability": child = service.ArchiveLiabilityAsync(liabilityId, ct); break;
                    default: throw new ArgumentOutOfRangeException(nameof(route));
                }
                childPublished.TrySetResult(); // The exact Task<Guid>/Task<void> is assigned first.
                if (guidChild is not null) returnedId = await guidChild;
                else await child!;
            }

            var firstSettlement = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(firstSettlement, entered.Task))
            {
                await producer;
                throw new InvalidOperationException("Actual balance service did not reach the original user await.");
            }
            await Task.WhenAll(entered.Task, bodyPublished.Task, childPublished.Task).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(originalLoan);
            Assert.NotNull(scopedContext);
            Assert.NotNull(body);
            Assert.NotNull(child);
            Assert.False(producer.IsCompleted);
            Assert.False(child!.IsCompleted);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            var user = selectedUser.GetValueOrDefault();
            Assert.Contains(user, new[] { first.Id, second.Id });
            Assert.Equal(selectedUser, gatedUser!.GatedUserId);
            var originalLookup = Assert.Single(gatedUser.OriginalLookupTasks); // Same original provider task, not a synthetic selected user.
            Assert.Equal(selectedUser, await (Task<Guid?>)originalLookup);
            Assert.NotNull(gatedUser.HeldTask);
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            release.TrySetResult();
            producerFailure = await Record.ExceptionAsync(() => producer.WaitAsync(TimeSpan.FromSeconds(2)));
            if (producerFailure is TimeoutException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(producerFailure).Throw(); // Observation only; finally still joins original tasks.
            var after = await ReadBalanceRowsAsync(fixture.Context);
            if (change is "retirement" or "replacement")
            {
                Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Null(returnedId);
                Assert.Equal(before.Assets, after.Assets);
                Assert.Equal(before.Owners, after.Owners);
                Assert.Equal(before.Values, after.Values);
                Assert.Equal(before.Liabilities, after.Liabilities);
            }
            else
            {
                Assert.Null(producerFailure);
                var other = user == first.Id ? second.Id : first.Id;
                Assert.Equal(before.Assets.Where(row => row.UserId == other), after.Assets.Where(row => row.UserId == other));
                Assert.Equal(before.Owners.Where(row => row.AssetId == assets[other]), after.Owners.Where(row => row.AssetId == assets[other]));
                Assert.Equal(before.Values.Where(row => row.AssetId == assets[other]), after.Values.Where(row => row.AssetId == assets[other]));
                Assert.Equal(before.Liabilities.Where(row => row.UserId == other), after.Liabilities.Where(row => row.UserId == other));
                AssertBalanceMutationPersisted(route, user, assets[user], liabilities[user], returnedId, before, after);
            }
            Assert.Equal(beforeUsers, await ReadBalanceUserRowsAsync(fixture.Context));
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Always unblock original supplier before original task joins.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && ReferenceEquals(failure, producerFailure)) return;
                if (!cleanupFailures.Any(retained => ReferenceEquals(retained, failure))) cleanupFailures.Add(failure);
            }
            foreach (var task in new[] { producer, body, child, gatedUser?.HeldTask }
                         .Concat(gatedUser?.OriginalLookupTasks ?? Array.Empty<Task>()))
                if (task is not null && joined.Add(task)) Retain(await Record.ExceptionAsync(() => task));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original balance observation and settlement failed.", cleanupFailures);
    }

    private sealed record BalanceAssetRow(Guid Id, Guid UserId, string Name, AssetCategory Category,
        string? Notes, bool Archived, DateTime Created, DateTime? Modified);
    private sealed record BalanceOwnerRow(Guid Id, Guid AssetId, Guid? Member, decimal Share, DateTime Created);
    private sealed record BalanceValueRow(Guid Id, Guid AssetId, decimal Amount, Currency Currency, DateOnly Date,
        AssetValuationMethod Method, string Source, ValuationConfidence Confidence, string? Notes,
        Guid? Supersedes, DateTime Created);
    private sealed record BalanceLiabilityRow(Guid Id, Guid UserId, Guid? Asset, Guid? Emi, string Name,
        LiabilityCategory Category, decimal Amount, Currency Currency, decimal Interest, string? Notes,
        bool Archived, DateTime Created, DateTime? Modified);
    private sealed record BalanceRows(BalanceAssetRow[] Assets, BalanceOwnerRow[] Owners,
        BalanceValueRow[] Values, BalanceLiabilityRow[] Liabilities);

    private static async Task<BalanceRows> ReadBalanceRowsAsync(KanakkupillaDbContext context)
    {
        var assets = await context.Assets.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var owners = await context.AssetOwnerships.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var values = await context.AssetValuationSnapshots.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var liabilities = await context.Liabilities.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        return new BalanceRows(
            assets.Select(row => new BalanceAssetRow(row.Id, row.UserId, row.Name, row.Category, row.Notes,
                row.IsArchived, row.CreatedAtUtc, row.LastModifiedAtUtc)).ToArray(),
            owners.Select(row => new BalanceOwnerRow(row.Id, row.AssetId, row.HouseholdMemberId,
                row.SharePercentage, row.CreatedAtUtc)).ToArray(),
            values.Select(row => new BalanceValueRow(row.Id, row.AssetId, row.Amount, row.Currency, row.AsOfDate,
                row.Method, row.Source, row.Confidence, row.Notes, row.SupersedesSnapshotId, row.CreatedAtUtc)).ToArray(),
            liabilities.Select(row => new BalanceLiabilityRow(row.Id, row.UserId, row.SecuredAssetId, row.LoanEmiId,
                row.Name, row.Category, row.OutstandingAmount, row.Currency, row.AnnualInterestRate,
                row.Notes, row.IsArchived, row.CreatedAtUtc, row.LastModifiedAtUtc)).ToArray());
    }

    private static async Task<string> ReadBalanceUserRowsAsync(KanakkupillaDbContext context)
    {
        var users = await context.Users.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        return System.Text.Json.JsonSerializer.Serialize(users.Select(row => new
        {
            row.Id,
            row.DisplayName,
            row.PreferredCurrency,
            row.HasCompletedSetup,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc,
            row.PinHash,
            row.IsPinEnabled,
            row.IsBiometricEnabled
        }));
    }

    private static void AssertBalanceMutationPersisted(string route, Guid user, Guid asset, Guid liability,
        Guid? returned, BalanceRows before, BalanceRows after)
    {
        if (route is "create-asset" or "valuation" or "create-liability")
            Assert.True(returned.HasValue && returned.GetValueOrDefault() != Guid.Empty);
        else Assert.Null(returned);
        var selectedAsset = Assert.Single(after.Assets, row => row.Id == asset);
        var selectedLiability = Assert.Single(after.Liabilities, row => row.Id == liability);
        if (route == "create-asset")
        {
            var created = Assert.Single(after.Assets, row => row.Id == returned);
            Assert.Equal(user, created.UserId);
            Assert.Equal("Created asset", created.Name);
            Assert.Equal(AssetCategory.Investment, created.Category);
            Assert.Equal("Created notes", created.Notes);
            Assert.Equal(100m, Assert.Single(after.Owners, row => row.AssetId == returned).Share);
            Assert.Equal(2_500m, Assert.Single(after.Values, row => row.AssetId == returned).Amount);
            Assert.Equal(before.Assets, after.Assets.Where(row => row.Id != returned));
            Assert.Equal(before.Owners, after.Owners.Where(row => row.AssetId != returned));
            Assert.Equal(before.Values, after.Values.Where(row => row.AssetId != returned));
        }
        else if (route == "update-asset")
        {
            Assert.Equal("Updated asset", selectedAsset.Name);
            Assert.Equal(AssetCategory.Investment, selectedAsset.Category);
            Assert.Equal("Updated notes", selectedAsset.Notes);
            Assert.NotNull(selectedAsset.Modified);
            Assert.Equal(Assert.Single(before.Assets, row => row.Id == asset) with
            { Name = "Updated asset", Category = AssetCategory.Investment, Notes = "Updated notes", Modified = selectedAsset.Modified }, selectedAsset);
            Assert.Equal(100m, Assert.Single(after.Owners, row => row.AssetId == asset).Share);
            Assert.Equal(before.Assets.Where(row => row.Id != asset), after.Assets.Where(row => row.Id != asset));
        }
        else if (route == "archive-asset")
        {
            Assert.True(selectedAsset.Archived);
            Assert.NotNull(selectedAsset.Modified);
            Assert.Equal(Assert.Single(before.Assets, row => row.Id == asset) with
            { Archived = true, Modified = selectedAsset.Modified }, selectedAsset);
            Assert.Equal(before.Assets.Where(row => row.Id != asset), after.Assets.Where(row => row.Id != asset));
        }
        else if (route == "valuation")
        {
            var value = Assert.Single(after.Values, row => row.Id == returned);
            Assert.Equal(asset, value.AssetId);
            Assert.Equal(2_500m, value.Amount);
            Assert.Equal(AssetValuationMethod.MarketComparison, value.Method);
            Assert.Equal("Current estimate", value.Source);
            Assert.Null(value.Supersedes);
            Assert.Equal(before.Values, after.Values.Where(row => row.Id != returned));
        }
        else if (route == "create-liability")
        {
            var created = Assert.Single(after.Liabilities, row => row.Id == returned);
            Assert.Equal(user, created.UserId);
            Assert.Equal("Updated liability", created.Name);
            Assert.Equal(750m, created.Amount);
            Assert.Equal(6m, created.Interest);
            Assert.Equal(asset, created.Asset);
            Assert.Equal(before.Liabilities, after.Liabilities.Where(row => row.Id != returned));
        }
        else if (route == "update-liability")
        {
            Assert.Equal("Updated liability", selectedLiability.Name);
            Assert.Equal(750m, selectedLiability.Amount);
            Assert.Equal(6m, selectedLiability.Interest);
            Assert.Equal(asset, selectedLiability.Asset);
            Assert.NotNull(selectedLiability.Modified);
            Assert.Equal(Assert.Single(before.Liabilities, row => row.Id == liability) with
            { Name = "Updated liability", Amount = 750m, Interest = 6m, Asset = asset, Notes = "Updated debt notes", Modified = selectedLiability.Modified }, selectedLiability);
            Assert.Equal(before.Liabilities.Where(row => row.Id != liability), after.Liabilities.Where(row => row.Id != liability));
        }
        else if (route == "archive-liability")
        {
            Assert.True(selectedLiability.Archived);
            Assert.NotNull(selectedLiability.Modified);
            Assert.Equal(Assert.Single(before.Liabilities, row => row.Id == liability) with
            { Archived = true, Modified = selectedLiability.Modified }, selectedLiability);
            Assert.Equal(before.Liabilities.Where(row => row.Id != liability), after.Liabilities.Where(row => row.Id != liability));
        }
        else throw new ArgumentOutOfRangeException(nameof(route));
        if (route != "create-asset" && route != "update-asset") Assert.Equal(before.Owners, after.Owners);
        if (route != "create-asset" && route != "valuation") Assert.Equal(before.Values, after.Values);
        if (!route.EndsWith("liability", StringComparison.Ordinal)) Assert.Equal(before.Liabilities, after.Liabilities);
        if (route is "valuation" or "create-liability" or "update-liability" or "archive-liability")
            Assert.Equal(before.Assets, after.Assets);
    }

    [Theory]
    [InlineData("default", false)]
    [InlineData("default", true)]
    [InlineData("template", false)]
    [InlineData("template", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    [InlineData("reset-clear", false)]
    [InlineData("reset-clear", true)]
    public async Task Capture_mutations_recheck_the_same_loan_after_the_original_profile_read(
        string route, bool retire)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedAccountCurrentUserProvider? gatedUser = null;
        GatedCaptureResetUserRepository? gatedResetUser = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serviceTaskPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyTaskPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null, body = null, originalServiceTask = null;
        TransactionCaptureTemplateDto? returnedTemplate = null;
        Guid? selectedUser = null;
        Exception? producerFailure = null, observationFailure = null;
        List<Exception> failures = [];
        try
        {
            var (users, accounts, templates) = await SeedCaptureLoanRowsAsync(fixture.Context);
            var before = await ReadCaptureLoanRowsAsync(fixture.Context);
            var beforeByUser = new Dictionary<Guid, CaptureLoanRows>();
            foreach (var user in users) beforeByUser.Add(user.Id, await ReadCaptureLoanRowsAsync(fixture.Context, user.Id));
            var originalAccounts = await ReadAccountStateAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(TimeProvider.System)
                .AddScoped(_ =>
                {
                    scopedContext = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    return scopedContext;
                })
                .AddScoped(services =>
                {
                    originalLoan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    return originalLoan;
                })
                .AddScoped<ICurrentUserProvider>(services =>
                {
                    var actual = new CurrentUserProvider(new UserRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(), TimeProvider.System));
                    gatedUser = new GatedAccountCurrentUserProvider(actual, "capture", entered, release);
                    return gatedUser;
                })
                .AddScoped<IUserRepository>(services =>
                {
                    var actual = new UserRepository(services.GetRequiredService<KanakkupillaDbContext>(), TimeProvider.System);
                    gatedResetUser = new GatedCaptureResetUserRepository(actual, entered, release);
                    return gatedResetUser;
                })
                .AddScoped<IAccountRepository, AccountRepository>()
                .AddScoped<ITransactionCaptureRepository, TransactionCaptureRepository>()
                .AddScoped<ITransactionCaptureService, TransactionCaptureService>()
                .AddScoped<IUserPreferenceResetService, UserPreferenceResetService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            async Task InvokeCaptureAsync(ITransactionCaptureService service, CancellationToken ct)
            {
                // Reuse the actual selected provider result in the original service's held read.
                selectedUser = await gatedUser!.CaptureOriginalSelectionAsync(ct)
                    ?? throw new InvalidOperationException("The original capture profile was unavailable.");
                var account = accounts[selectedUser.Value];
                if (route == "template")
                {
                    var task = service.SaveTemplateAsync("  New capture  ", 350m,
                        TransactionType.Expense, account, "transport", ct: ct);
                    originalServiceTask = task;
                    serviceTaskPublished.TrySetResult(); // The exact returned child is retained before observation.
                    returnedTemplate = await task;
                }
                else
                {
                    originalServiceTask = route == "default"
                        ? service.RememberDefaultAsync(TransactionType.Expense, account, "transport", ct: ct)
                        : service.DeleteTemplateAsync(templates[selectedUser.Value], ct);
                    serviceTaskPublished.TrySetResult();
                    await originalServiceTask;
                }
            }
            if (route == "reset-clear")
            {
                // This is the real production ClearAsync caller, not a new capture-service API.
                producer = runner.RunForCurrentLifecycleAsync<IUserPreferenceResetService>((service, ct) =>
                {
                    originalServiceTask = service.ResetAsync(ct);
                    body = originalServiceTask;
                    serviceTaskPublished.TrySetResult();
                    bodyTaskPublished.TrySetResult(); // Both actual Reset references are assigned.
                    return body;
                }, CancellationToken.None);
            }
            else if (route == "delete")
                producer = runner.RunAsync<ITransactionCaptureService>((service, ct) =>
                {
                    var originalBody = InvokeCaptureAsync(service, ct);
                    body = originalBody;
                    bodyTaskPublished.TrySetResult(); // The outer returned body is distinct from nested read entry.
                    return originalBody;
                }, CancellationToken.None);
            else
                producer = runner.RunForCurrentLifecycleAsync<ITransactionCaptureService>((service, ct) =>
                {
                    var originalBody = InvokeCaptureAsync(service, ct);
                    body = originalBody;
                    bodyTaskPublished.TrySetResult(); // The outer returned body is distinct from nested read entry.
                    return originalBody;
                }, CancellationToken.None);
            var reached = await Task.WhenAny(entered.Task, producer).WaitAsync(TimeSpan.FromSeconds(2));
            if (!ReferenceEquals(reached, entered.Task))
            {
                await producer; // The actual early producer failure remains the observation primary.
                throw new InvalidOperationException("The original capture profile read was not reached.");
            }
            await entered.Task;
            // Reference publication is an observation, never original task settlement.
            await Task.WhenAll(serviceTaskPublished.Task, bodyTaskPublished.Task).WaitAsync(TimeSpan.FromSeconds(2));
            selectedUser = route == "reset-clear" ? gatedResetUser!.OriginalUser!.Id : gatedUser!.GatedUserId;
            Assert.Contains(selectedUser!.Value, users.Select(user => user.Id));
            Assert.False(producer.IsCompleted);
            Assert.NotNull(originalServiceTask);
            Assert.False(originalServiceTask!.IsCompleted);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            if (route == "reset-clear")
                Assert.Same(gatedResetUser!.OriginalUser, await gatedResetUser.OriginalGetTask!);
            else
                Assert.Equal(selectedUser, await (Task<Guid?>)Assert.Single(gatedUser!.OriginalLookupTasks));
            if (retire) originalLoan!.Dispose(); // Retire this loan; keep the actual borrowed connection open.
            release.TrySetResult();
            producerFailure = await Record.ExceptionAsync(() => producer);
            var after = await ReadCaptureLoanRowsAsync(fixture.Context);
            var currentAccounts = await ReadAccountStateAsync(fixture.Context);
            Assert.Equal(originalAccounts.Accounts, currentAccounts.Accounts);
            Assert.Equal(originalAccounts.Alerts, currentAccounts.Alerts);
            Assert.Equal(originalAccounts.Transactions, currentAccounts.Transactions);
            Assert.Equal(originalAccounts.Ledger, currentAccounts.Ledger);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            if (retire)
            {
                Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Equal(before, after); // Actual persisted rows, including the reset caller's user fields.
                Assert.Null(returnedTemplate);
            }
            else
            {
                Assert.Null(producerFailure);
                var selected = selectedUser.Value;
                var other = users.Single(user => user.Id != selected).Id;
                Assert.Equal(await ReadCaptureLoanRowsAsync(fixture.Context, other),
                    beforeByUser[other]);
                var defaults = await fixture.Context.TransactionCaptureDefaults.AsNoTracking()
                    .Where(row => row.UserId == selected).ToListAsync();
                var named = await fixture.Context.TransactionCaptureTemplates.AsNoTracking()
                    .Where(row => row.UserId == selected).ToListAsync();
                if (route == "default")
                {
                    Assert.Equal("transport", Assert.Single(defaults).Category);
                    Assert.Equal(accounts[selected], Assert.Single(defaults).AccountId);
                    Assert.Equal(templates[selected], Assert.Single(named).Id);
                }
                else if (route == "template")
                {
                    Assert.NotNull(returnedTemplate);
                    Assert.Equal("New capture", returnedTemplate!.Name);
                    Assert.Equal(350m, returnedTemplate.Amount);
                    Assert.Equal(accounts[selected], returnedTemplate.AccountId);
                    Assert.Equal("transport", returnedTemplate.Category);
                    Assert.Contains(named, row => row.Id == returnedTemplate.Id && row.Amount == 350m);
                    Assert.Equal(2, named.Count);
                    Assert.Equal("food", Assert.Single(defaults).Category);
                }
                else if (route == "delete")
                {
                    Assert.Empty(named);
                    Assert.Equal("food", Assert.Single(defaults).Category);
                }
                else
                {
                    Assert.Empty(defaults);
                    Assert.Empty(named);
                    var user = await fixture.Context.Users.AsNoTracking().SingleAsync(row => row.Id == selected);
                    Assert.Equal("en", user.PreferredLanguage);
                    Assert.Equal(ThemePreference.System, user.ThemePreference);
                    Assert.False(user.AreAmountsHidden);
                    Assert.False(user.AreLocalNotificationsEnabled);
                    Assert.Empty(user.BottomNavigationLayout);
                }
            }
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult(); // Release the original held read before any original producer joins.
            void Retain(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && ReferenceEquals(failure, producerFailure)) return;
                if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
            var tasks = new List<Task?> { producer, body, originalServiceTask, gatedUser?.HeldTask, gatedResetUser?.HeldTask };
            if (gatedUser is not null) tasks.AddRange(gatedUser.OriginalLookupTasks);
            if (gatedResetUser is not null) tasks.AddRange(gatedResetUser.OriginalTasks);
            foreach (var task in tasks.Where(task => task is not null).Distinct())
                Retain(await Record.ExceptionAsync(() => task!));
            Retain(await Record.ExceptionAsync(() => work.CloseAsync()));
            Retain(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { Retain(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { Retain(failure); }
        }
        if (observationFailure is not null) failures.Insert(0, observationFailure);
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original capture observation and ordered settlement failed.", failures);
    }

    private sealed record CaptureLoanRows(string Defaults, string Templates, string Users);

    private static async Task<CaptureLoanRows> ReadCaptureLoanRowsAsync(KanakkupillaDbContext context, Guid? userId = null)
    {
        var defaults = await context.TransactionCaptureDefaults.AsNoTracking()
            .Where(row => userId == null || row.UserId == userId).OrderBy(row => row.UserId).ThenBy(row => row.TransactionType)
            .Select(row => new { row.UserId, row.TransactionType, row.AccountId, row.Category, row.TransferToAccountId, row.UpdatedAtUtc }).ToArrayAsync();
        var templates = await context.TransactionCaptureTemplates.AsNoTracking()
            .Where(row => userId == null || row.UserId == userId).OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.UserId,
                row.Name,
                row.Amount,
                row.TransactionType,
                row.AccountId,
                row.Category,
                row.TransferToAccountId,
                row.CreatedAtUtc,
                row.LastModifiedAtUtc
            }).ToArrayAsync();
        var users = await context.Users.AsNoTracking().Where(row => userId == null || row.Id == userId).OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.DisplayName,
                row.PreferredCurrency,
                row.PreferredLanguage,
                row.ThemePreference,
                row.HasCompletedSetup,
                row.IsPinEnabled,
                row.PinHash,
                row.FailedPinAttempts,
                row.LastFailedPinAttemptUtc,
                row.PinLockedUntilUtc,
                row.IsBiometricEnabled,
                row.AreLocalNotificationsEnabled,
                row.AreAmountsHidden,
                row.FontScale,
                row.BottomNavigationLayout,
                row.CreatedAtUtc,
                row.LastModifiedAtUtc
            }).ToArrayAsync();
        return new(System.Text.Json.JsonSerializer.Serialize(defaults), System.Text.Json.JsonSerializer.Serialize(templates),
            System.Text.Json.JsonSerializer.Serialize(users));
    }

    private static async Task<(User[] Users, Dictionary<Guid, Guid> Accounts, Dictionary<Guid, Guid> Templates)>
        SeedCaptureLoanRowsAsync(KanakkupillaDbContext context)
    {
        Assert.Empty(await context.Users.AsNoTracking().ToListAsync());
        var users = new[]
        {
            new User { Id = Guid.NewGuid(), DisplayName = "First capture owner", HasCompletedSetup = true },
            new User { Id = Guid.NewGuid(), DisplayName = "Other capture owner", HasCompletedSetup = true }
        };
        foreach (var user in users)
        {
            user.PreferredLanguage = "ta";
            user.ThemePreference = ThemePreference.Dark;
            user.AreAmountsHidden = true;
            user.AreLocalNotificationsEnabled = true;
            user.BottomNavigationLayout = "original local layout";
        }
        context.Users.AddRange(users);
        await context.SaveChangesAsync();
        var accounts = new Dictionary<Guid, Guid>();
        var templates = new Dictionary<Guid, Guid>();
        var accountRepository = new AccountRepository(context, TimeProvider.System);
        foreach (var user in users)
        {
            var account = new Account
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                Name = "Capture account",
                AccountType = AccountType.Savings,
                Currency = Currency.INR,
                InitialBalance = 100m
            };
            await accountRepository.AddAsync(account); // Real canonical opening transaction and ledger.
            accounts.Add(user.Id, account.Id);
            context.TransactionCaptureDefaults.Add(new TransactionCaptureDefault
            {
                UserId = user.Id,
                TransactionType = TransactionType.Expense,
                AccountId = account.Id,
                Category = "food"
            });
            var template = new TransactionCaptureTemplate
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                Name = "Original template",
                Amount = 200m,
                TransactionType = TransactionType.Expense,
                AccountId = account.Id,
                Category = "food"
            };
            context.TransactionCaptureTemplates.Add(template);
            templates.Add(user.Id, template.Id);
        }
        await context.SaveChangesAsync();
        return (users, accounts, templates);
    }

    private sealed class GatedCaptureResetUserRepository(
        IUserRepository original, TaskCompletionSource entered, TaskCompletionSource release) : IUserRepository
    {
        public Task<User?>? OriginalGetTask { get; private set; }
        public Task<User?>? HeldTask { get; private set; }
        public User? OriginalUser { get; private set; }
        public List<Task> OriginalTasks { get; } = [];

        public Task<User?> GetAsync(CancellationToken ct = default)
        {
            if (OriginalGetTask is not null) throw new InvalidOperationException("The original reset profile was requested twice.");
            var task = original.GetAsync(ct);
            OriginalGetTask = task;
            OriginalTasks.Add(task);
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            HeldTask = HoldAsync(task, publication.Task, ct);
            publication.SetResult();
            return HeldTask;
        }

        private async Task<User?> HoldAsync(Task<User?> originalTask, Task publication, CancellationToken ct)
        {
            await publication;
            OriginalUser = await originalTask;
            entered.TrySetResult();
            await release.Task;
            ct.ThrowIfCancellationRequested();
            return OriginalUser;
        }

        public Task AddAsync(User user, CancellationToken ct = default)
        {
            var task = original.AddAsync(user, ct); OriginalTasks.Add(task); return task;
        }

        public Task UpdateAsync(User user, CancellationToken ct = default)
        {
            var task = original.UpdateAsync(user, ct); OriginalTasks.Add(task); return task;
        }
    }

    [Theory]
    [InlineData("thresholds", "permission")]
    [InlineData("restore", "permission")]
    [InlineData("reconcile", "permission")]
    [InlineData("thresholds", "retirement")]
    [InlineData("restore", "retirement")]
    [InlineData("reconcile", "retirement")]
    [InlineData("thresholds", "replacement")]
    [InlineData("restore", "replacement")]
    [InlineData("reconcile", "replacement")]
    [InlineData("thresholds", "valid")]
    [InlineData("restore", "valid")]
    [InlineData("reconcile", "valid")]
    [InlineData("thresholds", "presentation")]
    [InlineData("restore", "presentation")]
    [InlineData("reconcile", "presentation")]
    [InlineData("thresholds-followup", "permission")]
    [InlineData("restore-followup", "permission")]
    public async Task Account_mutations_recheck_the_same_loan_at_each_original_save(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedAccountCurrentUserProvider? gatedUser = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null;
        Exception? producerFailure = null;
        Exception? observationFailure = null;
        List<Exception> cleanupFailures = [];
        var expected = new IOException("The original account current-entry permission changed.");
        try
        {
            Assert.Empty(await fixture.Context.Users.AsNoTracking().ToListAsync());
            var firstUser = new User { Id = Guid.NewGuid(), DisplayName = "First account owner", HasCompletedSetup = true };
            var secondUser = new User { Id = Guid.NewGuid(), DisplayName = "Second account owner", HasCompletedSetup = true };
            fixture.Context.Users.AddRange(firstUser, secondUser);
            await fixture.Context.SaveChangesAsync();
            var primaryAccounts = new Dictionary<Guid, Guid>();
            var secondaryAccounts = new Dictionary<Guid, Guid>();
            var created = new DateTime(2026, 8, 3, 8, 15, 0, DateTimeKind.Utc);
            var accountRepository = new AccountRepository(fixture.Context, TimeProvider.System);
            foreach (var user in new[] { firstUser, secondUser })
            {
                var low = new Account
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Name = "Low balance",
                    AccountType = AccountType.Savings,
                    Currency = Currency.INR,
                    InitialBalance = 100m,
                    MinimumBalanceThreshold = 200m,
                    MaximumBalanceThreshold = 500m,
                    IsArchived = route.StartsWith("restore", StringComparison.Ordinal),
                    CreatedAtUtc = created
                };
                var high = new Account
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Name = "High balance",
                    AccountType = AccountType.Wallet,
                    Currency = Currency.INR,
                    InitialBalance = 600m,
                    MinimumBalanceThreshold = 0m,
                    MaximumBalanceThreshold = 500m,
                    CreatedAtUtc = created
                };
                // Use the original repository's canonical opening transaction and ledger producer.
                await accountRepository.AddAsync(low);
                await accountRepository.AddAsync(high);
                primaryAccounts.Add(user.Id, low.Id);
                secondaryAccounts.Add(user.Id, high.Id);
                fixture.Context.FinancialAlerts.AddRange(
                    AccountAlert(user.Id, low.Id, AlertType.LowBalance, AlertSeverity.Warning, created, false),
                    AccountAlert(user.Id, low.Id, AlertType.LowBalance, AlertSeverity.Warning, created.AddMinutes(1), true),
                    AccountAlert(user.Id, high.Id, AlertType.HighBalance, AlertSeverity.Info, created, true),
                    AccountAlert(user.Id, null, AlertType.LowBalance, AlertSeverity.Warning, created, false));
            }
            await fixture.Context.SaveChangesAsync();
            var before = await ReadAccountStateAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            Assert.Equal(4, before.Accounts.Length);
            Assert.Equal(8, before.Alerts.Length);
            Guid selectedUser = Guid.Empty;
            Guid selectedAccount = Guid.Empty;
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(TimeProvider.System)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    scopedContext = context;
                    return context; // Scope owns context; fixture retains its original connection.
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped<ICurrentUserProvider>(services =>
                {
                    var actual = new CurrentUserProvider(new UserRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(), TimeProvider.System));
                    var gate = new GatedAccountCurrentUserProvider(actual, route, entered, release);
                    gatedUser = gate;
                    return gate;
                })
                .AddScoped<AccountWorkspaceService>()
                .AddScoped<IAccountWorkspaceService>(services => services.GetRequiredService<AccountWorkspaceService>())
                .AddScoped<IAccountBalanceAlertService>(services => services.GetRequiredService<AccountWorkspaceService>())
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            producer = runner.RunAsync<AccountWorkspaceService>(async (service, ct) =>
            {
                // Select through the SAME scoped real provider before choosing an account argument.
                // The held service lookup forwards that exact original Task/result, without assuming row order.
                selectedUser = await gatedUser!.CaptureOriginalSelectionAsync(ct)
                    ?? throw new InvalidOperationException("The original account owner was absent.");
                selectedAccount = primaryAccounts[selectedUser];
                if (route.StartsWith("thresholds", StringComparison.Ordinal))
                    await service.SaveThresholdsAsync(selectedAccount, 300m, 900m, ct);
                else if (route.StartsWith("restore", StringComparison.Ordinal))
                    await service.RestoreArchivedAsync(selectedAccount, ct);
                else await service.ReconcileAsync(ct);
            }, CancellationToken.None);
            var firstSettlement = await Task.WhenAny(entered.Task, producer);
            if (!ReferenceEquals(firstSettlement, entered.Task))
            {
                await producer;
                throw new InvalidOperationException("The actual account operation did not reach its original user await.");
            }
            await entered.Task;
            Assert.False(producer.IsCompleted);
            Assert.NotNull(originalLoan);
            Assert.NotNull(scopedContext);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            Assert.Contains(selectedUser, new[] { firstUser.Id, secondUser.Id });
            Assert.Equal(selectedUser, gatedUser!.GatedUserId);
            var otherUser = selectedUser == firstUser.Id ? secondUser.Id : firstUser.Id;
            var followup = route.EndsWith("-followup", StringComparison.Ordinal);
            if (followup)
            {
                // The first original save is already committed; do not introduce a new transaction/rollback.
                var committed = await ReadAccountStateAsync(fixture.Context);
                AssertAccountFirstWrite(before.Accounts, committed.Accounts, selectedAccount, route);
                Assert.Equal(before.Alerts, committed.Alerts);
                Assert.Equal(before.Transactions, committed.Transactions);
                Assert.Equal(before.Ledger, committed.Ledger);
            }
            if (change == "permission") fixture.Admission.CurrentFailure = expected;
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            release.TrySetResult();
            producerFailure = await Record.ExceptionAsync(() => producer);
            var after = await ReadAccountStateAsync(fixture.Context);
            Assert.Equal(before.Transactions, after.Transactions);
            Assert.Equal(before.Ledger, after.Ledger);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            if (change is "permission" or "retirement" or "replacement")
            {
                if (change == "permission") Assert.Same(expected, producerFailure);
                else Assert.IsType<InvalidOperationException>(producerFailure);
                if (followup) AssertAccountFirstWrite(before.Accounts, after.Accounts, selectedAccount, route);
                else Assert.Equal(before.Accounts, after.Accounts);
                Assert.Equal(before.Alerts, after.Alerts);
            }
            else
            {
                Assert.Null(producerFailure);
                if (route == "reconcile") Assert.Equal(before.Accounts, after.Accounts);
                else AssertAccountFirstWrite(before.Accounts, after.Accounts, selectedAccount, route);
                Assert.Equal(before.Alerts.Where(row => row.UserId == otherUser),
                    after.Alerts.Where(row => row.UserId == otherUser));
                Assert.Equal(8, after.Alerts.Length);
                var selectedAlerts = after.Alerts.Where(row => row.UserId == selectedUser).ToArray();
                var lowAlerts = selectedAlerts.Where(row => row.RelatedEntityId == selectedAccount && row.Type == AlertType.LowBalance)
                    .OrderBy(row => row.Created).ToArray();
                Assert.Equal(2, lowAlerts.Length);
                Assert.Equal(AlertSeverity.Info, lowAlerts[0].Severity);
                Assert.True(lowAlerts[0].Dismissed);
                Assert.False(lowAlerts[0].Read);
                Assert.Equal(AlertSeverity.Warning, lowAlerts[1].Severity);
                Assert.True(lowAlerts[1].Dismissed); // Reconciliation preserves a current dismissed warning.
                var highAlert = Assert.Single(selectedAlerts, row => row.RelatedEntityId == secondaryAccounts[selectedUser]);
                Assert.Equal(AlertSeverity.Warning, highAlert.Severity);
                Assert.False(highAlert.Dismissed);
                Assert.False(highAlert.Read);
                var orphan = Assert.Single(selectedAlerts, row => row.RelatedEntityId is null);
                Assert.Equal(AlertSeverity.Info, orphan.Severity);
                Assert.True(orphan.Dismissed);
                Assert.False(orphan.Read);
            }
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult();
            void RetainDistinctFailure(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && ReferenceEquals(failure, producerFailure)) return;
                if (!cleanupFailures.Any(retained => ReferenceEquals(retained, failure))) cleanupFailures.Add(failure);
            }
            if (producer is not null) RetainDistinctFailure(await Record.ExceptionAsync(() => producer));
            if (gatedUser?.HeldTask is { } held) RetainDistinctFailure(await Record.ExceptionAsync(() => held));
            if (gatedUser is not null)
                foreach (var original in gatedUser.OriginalLookupTasks)
                    RetainDistinctFailure(await Record.ExceptionAsync(() => original));
            RetainDistinctFailure(await Record.ExceptionAsync(() => work.CloseAsync()));
            RetainDistinctFailure(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { RetainDistinctFailure(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { RetainDistinctFailure(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { RetainDistinctFailure(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original account observation and settlement failed.", cleanupFailures);
    }

    private static FinancialAlert AccountAlert(Guid user, Guid? account, AlertType type,
        AlertSeverity severity, DateTime created, bool dismissed) => new()
        {
            Id = Guid.NewGuid(),
            UserId = user,
            RelatedEntityId = account,
            AlertType = type,
            Severity = severity,
            Title = "Original local threshold",
            Message = "Original local balance observation",
            CreatedAtUtc = created,
            IsRead = true,
            IsDismissed = dismissed
        };

    private sealed record AccountRow(Guid Id, Guid UserId, Guid? OwnerId, string Name, AccountType Type,
        Currency Currency, decimal InitialBalance, string? Icon, decimal? Minimum, decimal? Maximum,
        bool Archived, DateTime Created, DateTime? Modified, int SortOrder);
    private sealed record AccountAlertRow(Guid Id, Guid UserId, AlertType Type, AlertSeverity Severity,
        string Title, string Message, DateOnly? DueDate, Guid? RelatedEntityId, bool Read, bool Dismissed, DateTime Created);
    private sealed record AccountState(AccountRow[] Accounts, AccountAlertRow[] Alerts, string Transactions, string Ledger);

    private static async Task<AccountState> ReadAccountStateAsync(KanakkupillaDbContext context)
    {
        var accounts = await context.Accounts.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var alerts = await context.FinancialAlerts.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
        var transactions = await context.Transactions.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.AccountId,
            row.Amount,
            row.Currency,
            row.TransactionType,
            row.Category,
            row.Note,
            row.TransactionDate,
            row.CreatedAtUtc,
            row.LastModifiedAtUtc,
            row.TransferToAccountId,
            row.RecurringTransactionId,
            row.IsOpeningBalance,
            row.ReversalOfTransactionId,
            row.SupersedesTransactionId,
            row.CorrectionReason,
            row.CorrectionRecordedAtUtc
        }).ToArrayAsync();
        var ledger = await context.LedgerEntries.AsNoTracking().OrderBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.TransactionId,
            row.AccountId,
            row.Direction,
            row.Amount,
            row.Currency,
            row.CreatedAtUtc
        }).ToArrayAsync();
        return new AccountState(
            accounts.Select(row => new AccountRow(row.Id, row.UserId, row.OwnerId, row.Name, row.AccountType,
                row.Currency, row.InitialBalance, row.IconKey, row.MinimumBalanceThreshold,
                row.MaximumBalanceThreshold, row.IsArchived, row.CreatedAtUtc, row.LastModifiedAtUtc, row.SortOrder)).ToArray(),
            alerts.Select(row => new AccountAlertRow(row.Id, row.UserId, row.AlertType, row.Severity, row.Title,
                row.Message, row.DueDate, row.RelatedEntityId, row.IsRead, row.IsDismissed, row.CreatedAtUtc)).ToArray(),
            System.Text.Json.JsonSerializer.Serialize(transactions), System.Text.Json.JsonSerializer.Serialize(ledger));
    }

    private static void AssertAccountFirstWrite(AccountRow[] before, AccountRow[] after, Guid accountId, string route)
    {
        var original = Assert.Single(before, row => row.Id == accountId);
        var actual = Assert.Single(after, row => row.Id == accountId);
        Assert.NotNull(actual.Modified);
        Assert.True(actual.Modified.GetValueOrDefault() >= original.Created);
        var expected = route.StartsWith("thresholds", StringComparison.Ordinal)
            ? original with { Minimum = 300m, Maximum = 900m, Modified = actual.Modified }
            : original with { Archived = false, Modified = actual.Modified };
        Assert.Equal(expected, actual);
        Assert.Equal(before.Where(row => row.Id != accountId), after.Where(row => row.Id != accountId));
    }

    private sealed class GatedAccountCurrentUserProvider(
        ICurrentUserProvider original, string route, TaskCompletionSource entered, TaskCompletionSource release) : ICurrentUserProvider
    {
        private readonly List<Task> _originalTasks = [];
        private Task<Guid?>? _selectedUserTask;
        private Task<CurrentUserSnapshot>? _selectedSnapshotTask;
        private bool _userTaskForwarded;
        private bool _snapshotTaskForwarded;
        private bool _held;
        public IReadOnlyList<Task> OriginalLookupTasks => _originalTasks;
        public Task? HeldTask { get; private set; }
        public Guid? GatedUserId { get; private set; }

        public async Task<Guid?> CaptureOriginalSelectionAsync(CancellationToken ct)
        {
            if (_selectedUserTask is not null || _selectedSnapshotTask is not null)
                throw new InvalidOperationException("The original account selection was captured twice.");
            if (route == "reconcile")
            {
                var task = original.GetSnapshotAsync(ct);
                _selectedSnapshotTask = task;
                _originalTasks.Add(task);
                return (await task).UserId;
            }
            var userTask = original.GetUserIdAsync(ct);
            _selectedUserTask = userTask;
            _originalTasks.Add(userTask);
            return await userTask;
        }

        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default)
        {
            Task<Guid?> task;
            if (!_userTaskForwarded && _selectedUserTask is not null)
            {
                _userTaskForwarded = true;
                task = _selectedUserTask;
            }
            else { task = original.GetUserIdAsync(ct); _originalTasks.Add(task); }
            return !route.EndsWith("-followup", StringComparison.Ordinal) && !_held
                ? HoldOriginal(task, id => id, ct) : task;
        }

        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        {
            Task<CurrentUserSnapshot> task;
            if (!_snapshotTaskForwarded && _selectedSnapshotTask is not null)
            {
                _snapshotTaskForwarded = true;
                task = _selectedSnapshotTask;
            }
            else { task = original.GetSnapshotAsync(ct); _originalTasks.Add(task); }
            return (route == "reconcile" || route.EndsWith("-followup", StringComparison.Ordinal)) && !_held
                ? HoldOriginal(task, snapshot => snapshot.UserId, ct) : task;
        }

        private Task<T> HoldOriginal<T>(Task<T> originalTask, Func<T, Guid?> selectUser, CancellationToken ct)
        {
            _held = true;
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var held = HoldOriginalAsync(originalTask, publication.Task, selectUser, ct);
            HeldTask = held;
            publication.SetResult();
            return held;
        }

        private async Task<T> HoldOriginalAsync<T>(Task<T> originalTask, Task publication,
            Func<T, Guid?> selectUser, CancellationToken ct)
        {
            await publication;
            var result = await originalTask;
            GatedUserId = selectUser(result);
            entered.TrySetResult();
            await release.Task;
            ct.ThrowIfCancellationRequested();
            return result;
        }

        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
        {
            var task = original.GetPreferredCurrencyAsync(ct);
            _originalTasks.Add(task);
            return task;
        }
    }

    [Theory]
    [InlineData("save", "permission")]
    [InlineData("reset", "permission")]
    [InlineData("reset-all", "permission")]
    [InlineData("save", "retirement")]
    [InlineData("reset", "retirement")]
    [InlineData("reset-all", "retirement")]
    [InlineData("save", "replacement")]
    [InlineData("reset", "replacement")]
    [InlineData("reset-all", "replacement")]
    [InlineData("save", "valid")]
    [InlineData("reset", "valid")]
    [InlineData("reset-all", "valid")]
    [InlineData("save", "presentation")]
    [InlineData("reset", "presentation")]
    [InlineData("reset-all", "presentation")]
    public async Task Category_mutations_recheck_the_same_loan_after_the_original_user_await(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        GatedCategoryCurrentUserProvider? gatedUser = null;
        var snapshotEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSnapshot = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? producer = null;
        Exception? producerFailure = null;
        Exception? observationFailure = null;
        List<Exception> cleanupFailures = [];
        var expected = new IOException("The original category current-entry permission changed.");
        try
        {
            // The actual fixture migrates without seeding a user; do not select an assumed profile.
            Assert.Empty(await fixture.Context.Users.AsNoTracking().ToListAsync());
            var firstUser = new User { Id = Guid.NewGuid(), DisplayName = "First ready profile", HasCompletedSetup = true };
            var secondUser = new User { Id = Guid.NewGuid(), DisplayName = "Second ready profile", HasCompletedSetup = true };
            fixture.Context.Users.AddRange(firstUser, secondUser);
            foreach (var user in new[] { firstUser, secondUser })
                foreach (var key in new[] { "food", "travel" })
                {
                    var update = CategoryUpdate(key);
                    var created = new DateTime(2026, 8, 3, 8, 15, 0, DateTimeKind.Utc);
                    fixture.Context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
                    {
                        Id = Guid.NewGuid(),
                        UserId = user.Id,
                        TransactionType = update.TransactionType,
                        CanonicalCategoryKey = key,
                        DisplayNameOverride = "Original " + key,
                        GroupKey = update.GroupKey,
                        IconKey = update.IconKey,
                        ColorHex = update.ColorHex,
                        IsVisible = update.IsVisible,
                        Nature = update.Nature,
                        SearchAliasesJson = "[]",
                        SortOrder = update.SortOrder,
                        CreatedAtUtc = created,
                        UpdatedAtUtc = created
                    });
                }
            await fixture.Context.SaveChangesAsync();
            var beforeRows = await ReadCategoryRowsAsync(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            Assert.Equal(4, beforeRows.Length);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(TimeProvider.System)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options); // Scope owns context; fixture owns connection.
                    scopedContext = context;
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped<ICurrentUserProvider>(services =>
                {
                    var actual = new CurrentUserProvider(new UserRepository(
                        services.GetRequiredService<KanakkupillaDbContext>(), TimeProvider.System));
                    var gate = new GatedCategoryCurrentUserProvider(actual, snapshotEntered, releaseSnapshot);
                    gatedUser = gate;
                    return gate;
                })
                .AddScoped<ICategoryPresentationService, CategoryPresentationService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            producer = runner.RunForCurrentLifecycleAsync<ICategoryPresentationService>((service, ct) => route switch
            {
                "save" => service.SaveAsync(CategoryUpdate("food") with { DisplayNameOverride = "Updated meals" }, ct),
                "reset" => service.ResetAsync(TransactionType.Expense, "food", ct),
                "reset-all" => service.ResetAllAsync(ct),
                _ => throw new ArgumentOutOfRangeException(nameof(route))
            }, CancellationToken.None);
            var firstSettlement = await Task.WhenAny(snapshotEntered.Task, producer);
            if (!ReferenceEquals(firstSettlement, snapshotEntered.Task))
            {
                await producer; // Preserve a pre-gate producer fault instead of waiting on an unreachable gate.
                throw new InvalidOperationException("The actual category operation did not reach its original user await.");
            }
            await snapshotEntered.Task;
            Assert.False(producer.IsCompleted);
            Assert.NotNull(originalLoan);
            Assert.NotNull(scopedContext);
            Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
            var snapshot = Assert.IsType<CurrentUserSnapshot>(gatedUser!.OriginalSnapshot);
            Assert.Same(snapshot, await gatedUser.OriginalSnapshotTask!);
            Assert.True(snapshot.HasCompletedSetup);
            Assert.True(snapshot.UserId.HasValue);
            var selectedUser = snapshot.UserId.GetValueOrDefault(); // The actual result chooses the fixture profile.
            Assert.Contains(selectedUser, new[] { firstUser.Id, secondUser.Id });
            var otherUser = selectedUser == firstUser.Id ? secondUser.Id : firstUser.Id;

            if (change == "permission") fixture.Admission.CurrentFailure = expected;
            if (change == "retirement") originalLoan!.Dispose();
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            releaseSnapshot.TrySetResult();
            producerFailure = await Record.ExceptionAsync(() => producer);
            var afterRows = await ReadCategoryRowsAsync(fixture.Context);
            if (change is "permission" or "retirement" or "replacement")
            {
                if (change == "permission") Assert.Same(expected, producerFailure);
                else Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Equal(beforeRows, afterRows); // Observe persistent main rows, not tracked entities.
            }
            else
            {
                Assert.Null(producerFailure);
                Assert.Equal(beforeRows.Where(row => row.UserId == otherUser), afterRows.Where(row => row.UserId == otherUser));
                var selectedRows = afterRows.Where(row => row.UserId == selectedUser).ToArray();
                if (route == "save")
                {
                    Assert.Equal(2, selectedRows.Length);
                    Assert.Equal("Updated meals", Assert.Single(selectedRows, row => row.Key == "food").DisplayName);
                    Assert.Equal(Assert.Single(beforeRows, row => row.UserId == selectedUser && row.Key == "travel"),
                        Assert.Single(selectedRows, row => row.Key == "travel"));
                }
                else if (route == "reset")
                {
                    Assert.Equal(Assert.Single(beforeRows, row => row.UserId == selectedUser && row.Key == "travel"),
                        Assert.Single(selectedRows));
                }
                else Assert.Empty(selectedRows);
            }
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            releaseSnapshot.TrySetResult(); // Release before joining the same held producer on every failure path.
            void RetainDistinctFailure(Exception? failure)
            {
                if (failure is null || ReferenceEquals(failure, observationFailure)) return;
                if (observationFailure is null && ReferenceEquals(failure, producerFailure)) return;
                if (!cleanupFailures.Any(retained => ReferenceEquals(retained, failure))) cleanupFailures.Add(failure);
            }
            if (producer is not null)
                RetainDistinctFailure(await Record.ExceptionAsync(() => producer));
            if (gatedUser?.SnapshotTask is { } snapshotProducer)
                RetainDistinctFailure(await Record.ExceptionAsync(() => snapshotProducer));
            if (gatedUser?.OriginalSnapshotTask is { } actualProviderProducer)
                RetainDistinctFailure(await Record.ExceptionAsync(() => actualProviderProducer));
            RetainDistinctFailure(await Record.ExceptionAsync(() => work.CloseAsync()));
            RetainDistinctFailure(await Record.ExceptionAsync(() => work.RequestStop()));
            try { work.Dispose(); } catch (Exception failure) { RetainDistinctFailure(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { RetainDistinctFailure(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { RetainDistinctFailure(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original category observation and settlement failed.", cleanupFailures);
    }

    private static CategoryPresentationUpdateDto CategoryUpdate(string key)
    {
        var theme = CategoryThemeConfig.GetTheme(key);
        return new CategoryPresentationUpdateDto(TransactionType.Expense, key, null,
            CategoryPresentationPolicy.GetDefaultGroupKey(TransactionType.Expense, key),
            theme.IconKey, theme.GradientStart, true, SpendingNature.Unspecified, [], 0);
    }

    private sealed record CategoryRow(
        Guid Id, Guid UserId, TransactionType TransactionType, string Key, string? DisplayName,
        string Group, string Icon, string Color, bool Visible, SpendingNature Nature,
        string Aliases, int SortOrder, DateTime Created, DateTime Updated);

    private static async Task<CategoryRow[]> ReadCategoryRowsAsync(KanakkupillaDbContext context)
    {
        var rows = await context.CategoryPresentationPreferences.AsNoTracking()
            .OrderBy(row => row.UserId).ThenBy(row => row.CanonicalCategoryKey).ToListAsync();
        return rows.Select(row => new CategoryRow(row.Id, row.UserId, row.TransactionType,
            row.CanonicalCategoryKey, row.DisplayNameOverride, row.GroupKey, row.IconKey,
            row.ColorHex, row.IsVisible, row.Nature, row.SearchAliasesJson, row.SortOrder,
            row.CreatedAtUtc, row.UpdatedAtUtc)).ToArray();
    }

    private sealed class GatedCategoryCurrentUserProvider(
        ICurrentUserProvider original, TaskCompletionSource entered, TaskCompletionSource release) : ICurrentUserProvider
    {
        public Task<CurrentUserSnapshot>? OriginalSnapshotTask { get; private set; }
        public Task<CurrentUserSnapshot>? SnapshotTask { get; private set; }
        public CurrentUserSnapshot? OriginalSnapshot { get; private set; }

        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        {
            if (OriginalSnapshotTask is not null) throw new InvalidOperationException("The original snapshot was requested twice.");
            var originalTask = original.GetSnapshotAsync(ct);
            OriginalSnapshotTask = originalTask;
            var publication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var held = HoldOriginalSnapshotAsync(originalTask, publication.Task, ct);
            SnapshotTask = held;
            publication.SetResult(); // Retain the exact gate producer before publishing its entered signal.
            return held;
        }

        private async Task<CurrentUserSnapshot> HoldOriginalSnapshotAsync(
            Task<CurrentUserSnapshot> originalTask, Task publication, CancellationToken ct)
        {
            await publication;
            var snapshot = await originalTask;
            OriginalSnapshot = snapshot;
            entered.TrySetResult();
            await release.Task;
            ct.ThrowIfCancellationRequested();
            return snapshot;
        }

        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default) => original.GetUserIdAsync(ct);
        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default) => original.GetPreferredCurrencyAsync(ct);
    }

    [Theory]
    [InlineData("ordinary-void", "permission")]
    [InlineData("ordinary-value", "permission")]
    [InlineData("current-void", "permission")]
    [InlineData("current-value", "permission")]
    [InlineData("ordinary-void", "retirement")]
    [InlineData("ordinary-value", "retirement")]
    [InlineData("current-void", "retirement")]
    [InlineData("current-value", "retirement")]
    [InlineData("ordinary-void", "valid")]
    [InlineData("ordinary-value", "valid")]
    [InlineData("current-void", "valid")]
    [InlineData("current-value", "valid")]
    [InlineData("ordinary-void", "presentation")]
    [InlineData("ordinary-value", "presentation")]
    [InlineData("current-void", "presentation")]
    [InlineData("current-value", "presentation")]
    public async Task Runner_rechecks_its_same_open_loan_before_resolving_the_target(string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        DatabaseRequestConnection? originalLoan = null;
        Task? producer = null;
        Exception? producerFailure = null;
        Exception? observationFailure = null;
        List<Exception> cleanupFailures = [];
        var resolutions = 0;
        var effects = 0;
        var finalSchemaRead = false;
        var resumedCurrentCheck = false;
        var expected = new IOException("The original current-entry permission changed.");
        try
        {
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            Assert.NotEmpty(originalHistory);
            // TEMP name precedence lets the REAL loan's existing history query arm a
            // later admission refusal without changing main history or counting checks.
            fixture.Connection.CreateFunction("original_runner_arm", () =>
            {
                if (!finalSchemaRead)
                {
                    finalSchemaRead = true;
                    if (change == "permission") fixture.Admission.CurrentFailure = expected;
                    if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
                }
                return 1;
            }, isDeterministic: false);
            using (var command = fixture.Connection.CreateCommand())
            {
                command.CommandText = "CREATE TEMP VIEW __EFMigrationsHistory AS "
                    + "SELECT MigrationId, ProductVersion FROM main.__EFMigrationsHistory "
                    + "WHERE original_runner_arm() = 1;";
                command.ExecuteNonQuery();
            }
            fixture.Admission.OnCurrentCheck = () =>
            {
                if (!finalSchemaRead) return;
                resumedCurrentCheck = true;
                if (change == "retirement") originalLoan!.Dispose();
            };
            provider = new ServiceCollection()
                .AddScoped(_ => new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                    .UseSqlite(fixture.Connection).Options)) // Scope owns its context; fixture owns the borrowed connection.
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                        fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                .AddScoped(_ => { resolutions++; return new Probe(); })
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            Task Perform(Probe _, CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                effects++;
                return Task.CompletedTask;
            }
            Task<int> PerformWithValue(Probe _, CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                effects++;
                return Task.FromResult(42);
            }
            producer = route switch
            {
                "ordinary-void" => runner.RunAsync<Probe>(Perform, CancellationToken.None),
                "ordinary-value" => runner.RunAsync<Probe, int>(PerformWithValue, CancellationToken.None),
                "current-void" => runner.RunForCurrentLifecycleAsync<Probe>(Perform, CancellationToken.None),
                "current-value" => runner.RunForCurrentLifecycleAsync<Probe, int>(PerformWithValue, CancellationToken.None),
                _ => throw new ArgumentOutOfRangeException(nameof(route))
            };
            producerFailure = await Record.ExceptionAsync(() => producer);
            Assert.True(finalSchemaRead); // Original OpenAndVerify reached its actual current-schema query.
            Assert.True(resumedCurrentCheck); // The caller then reverified this SAME scoped owner.
            if (change is "permission" or "retirement")
            {
                if (change == "permission") Assert.Same(expected, producerFailure);
                else Assert.IsType<InvalidOperationException>(producerFailure);
                Assert.Equal(0, resolutions);
                Assert.Equal(0, effects);
            }
            else
            {
                Assert.Null(producerFailure);
                Assert.Equal(1, resolutions);
                Assert.Equal(1, effects);
                if (producer is Task<int> valueProducer) Assert.Equal(42, await valueProducer);
                if (change == "presentation") Assert.Equal(1, fixture.Coordinator.Generation);
            }
            Assert.NotNull(originalLoan);
            Assert.Same(fixture.Connection, fixture.Context.Database.GetDbConnection());
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            Assert.Equal(0, fixture.Replacements.Generation); // Native permission/retirement never recaptures a tuple.
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            // Join the exact public/owned producer even when an assertion or observation fails.
            // No timeout wrapper, observer, fixture disposal or work drain substitutes for it.
            if (producer is not null)
            {
                var settledFailure = await Record.ExceptionAsync(() => producer);
                if (settledFailure is not null && !ReferenceEquals(settledFailure, observationFailure)
                    && (observationFailure is not null || !ReferenceEquals(settledFailure, producerFailure)))
                    cleanupFailures.Add(settledFailure);
            }
            var drainFailure = await Record.ExceptionAsync(() => work.CloseAsync());
            if (drainFailure is not null) cleanupFailures.Add(drainFailure);
            var stopFailure = await Record.ExceptionAsync(() => work.RequestStop());
            if (stopFailure is not null) cleanupFailures.Add(stopFailure);
            try { work.Dispose(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original runner observation and settlement failed.", cleanupFailures);
    }

    private static (string MigrationId, string ProductVersion)[] ReadOriginalMainHistory(SqliteConnection connection)
    {
        var rows = new List<(string MigrationId, string ProductVersion)>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId, ProductVersion FROM main.__EFMigrationsHistory ORDER BY MigrationId;";
        using var reader = command.ExecuteReader();
        while (reader.Read()) rows.Add((reader.GetString(0), reader.GetString(1)));
        return rows.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacement_capture_precedes_original_work_admission_and_scope_resolution(bool returnsValue)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe();
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
            coordinator, new InterposingWork(replacements.InvalidateBeforeReplacement), requests);

        Task producer = returnsValue
            ? runner.RunAsync<Probe, int>((_, _) => Task.FromResult(42), CancellationToken.None)
            : runner.RunAsync<Probe>((_, _) => Task.CompletedTask, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => producer);
        Assert.Equal(0, resolutions);
    }

    [Fact]
    public async Task Secure_storage_prelude_carries_its_original_capture_across_replacement()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped(_ =>
        {
            resolutions++;
            return new Probe();
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
            coordinator, requests: requests);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunPreludeAsync(async ct =>
        {
            await Task.Yield(); // Retains the actual original async-flow capture.
            replacements.InvalidateBeforeReplacement();
            await runner.RunAsync<Probe>((_, _) => Task.CompletedTask, ct);
        }, CancellationToken.None));
        Assert.Equal(0, resolutions);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("prefix")]
    [InlineData("unknown")]
    public async Task Schema_is_read_on_the_actual_request_connection_and_must_be_current(string fault)
    {
        await using var fixture = await Fixture.CreateAsync();
        using (var command = fixture.Connection.CreateCommand())
        {
            command.CommandText = fault switch
            {
                "missing" => "DROP TABLE __EFMigrationsHistory;",
                "prefix" => "DELETE FROM __EFMigrationsHistory WHERE MigrationId = $id;",
                _ => "INSERT INTO __EFMigrationsHistory(MigrationId,ProductVersion) VALUES ('99999999999999_Future','99');"
            };
            if (fault == "prefix")
                command.Parameters.AddWithValue("$id", fixture.Context.GetService<IMigrationsAssembly>()
                    .Migrations.Keys.Order(StringComparer.Ordinal).Last());
            await command.ExecuteNonQueryAsync();
        }
        var request = fixture.Requests.CaptureRequest(fixture.Admission);
        var failure = await Record.ExceptionAsync(() => fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None));

        if (fault == "missing") Assert.IsType<SqliteException>(failure);
        else Assert.IsType<InvalidOperationException>(failure);
        // A failed verification cannot be repaired and retried on this original loan.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closed_reopened_or_scope_retired_loans_never_renew_the_verified_binding(bool retire)
    {
        await using var fixture = await Fixture.CreateAsync();
        var request = fixture.Requests.CaptureRequest(fixture.Admission);
        await fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None);
        var binding = fixture.Loan.VerifyActualRequestConnection(request);
        var originalConnection = fixture.Context.Database.GetDbConnection();

        if (retire) fixture.Loan.Dispose();
        else
        {
            await fixture.Connection.CloseAsync();
            await fixture.Connection.OpenAsync();
            Assert.Same(originalConnection, fixture.Context.Database.GetDbConnection());
        }
        Assert.Throws<InvalidOperationException>(binding.RevalidateAtEffect);
    }

    [Fact]
    public async Task Entered_atomic_work_survives_presentation_lock_but_not_database_replacement()
    {
        await using var fixture = await Fixture.CreateAsync();
        var request = fixture.Requests.CaptureRequest(fixture.Admission);
        await fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None);
        var binding = fixture.Loan.VerifyActualRequestConnection(request);

        fixture.Coordinator.InvalidateLifecycle();
        binding.RevalidateAtEffect(); // Original already-entered atomic work remains permitted.
        fixture.Replacements.InvalidateBeforeReplacement();
        Assert.Throws<InvalidOperationException>(binding.RevalidateAtEffect);
    }

    [Fact]
    public async Task Original_current_entry_failure_is_preserved_and_rejects_commit_on_the_same_transaction()
    {
        await using var fixture = await Fixture.CreateAsync();
        var request = fixture.Requests.CaptureRequest(fixture.Admission);
        await fixture.Loan.OpenAndVerifyAsync(request, CancellationToken.None);
        var expected = new IOException("Original fixture entry admission failed.");

        var failure = await Record.ExceptionAsync(() =>
            new EfUnitOfWork(fixture.Context, fixture.Loan).ExecuteAsync(async ct =>
            {
                fixture.Context.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "uncommitted" });
                await fixture.Context.SaveChangesAsync(ct);
                fixture.Admission.CurrentFailure = expected;
            }));

        Assert.Same(expected, failure);
        Assert.Null(fixture.Context.Database.CurrentTransaction);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
        fixture.Admission.CurrentFailure = null;
        Assert.Equal(0, await fixture.Context.Tags.CountAsync());
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
    }

    [Fact]
    public void A_different_selected_receiver_cannot_replace_the_original_request_instance()
    {
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission,
            new LocalDataOperationCoordinator(), new DatabaseReplacementGeneration());
        Assert.Throws<InvalidOperationException>(() => requests.CaptureRequest(new RecordingAdmission()));
        Assert.Equal(0, admission.CurrentChecks);
    }

    [Fact]
    public async Task Only_successful_original_startup_establishes_its_first_ready_loan_after_owned_migration()
    {
        await using var fixture = await Fixture.CreateAsync(migrate: false);
        var original = fixture.Requests.CaptureRequest(fixture.Admission);
        fixture.Loan.BeginOriginalStartup(original);
        var initializer = new DatabaseInitializationService(fixture.Context, new UnusedTips(), TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);

        await initializer.InitializeSchemaAsync();

        Assert.True(fixture.Replacements.Generation > 0);
        Assert.Throws<InvalidOperationException>(original.VerifyBeforeScopeResolution);
        fixture.Loan.RevalidateAtEffect(); // First-ready continuation uses the same original instance/lifecycle.
        await new EfUnitOfWork(fixture.Context, fixture.Loan).ExecuteAsync(async ct =>
        {
            fixture.Context.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "first-ready" });
            await fixture.Context.SaveChangesAsync(ct);
        });
        Assert.Equal(1, await fixture.Context.Tags.CountAsync());
        Assert.True(fixture.Baseline.Checks >= 4);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Loan.OpenOriginalReadyRequestAsync(original, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_or_lifecycle_changed_startup_cannot_create_a_ready_continuation(bool lifecycleChanged)
    {
        await using var fixture = await Fixture.CreateAsync(migrate: false);
        var original = fixture.Requests.CaptureRequest(fixture.Admission);
        fixture.Loan.BeginOriginalStartup(original);
        var expected = new IOException("Original baseline mutation check failed.");
        if (lifecycleChanged) fixture.Coordinator.InvalidateLifecycle();
        else fixture.Baseline.Failure = expected;
        var initializer = new DatabaseInitializationService(fixture.Context, new UnusedTips(), TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);

        var actual = await Record.ExceptionAsync(() => initializer.InitializeSchemaAsync());

        if (lifecycleChanged) Assert.IsType<OperationCanceledException>(actual);
        else Assert.Same(expected, actual);
        Assert.Equal(0, fixture.Replacements.Generation); // Refusal precedes mutation.
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Loan.OpenOriginalReadyRequestAsync(original, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_original_startup_attempt_cannot_retry_startup_or_enter_an_ordinary_loan(bool baselineFails)
    {
        await using var fixture = await Fixture.CreateAsync(migrate: false);
        var original = fixture.Requests.CaptureRequest(fixture.Admission);
        var expected = new IOException("Original startup baseline unavailable.");
        if (baselineFails) fixture.Baseline.Failure = expected;
        else fixture.Replacements.InvalidateBeforeReplacement();

        var actual = Record.Exception(() => fixture.Loan.BeginOriginalStartup(original));
        if (baselineFails) Assert.Same(expected, actual);
        else Assert.IsType<InvalidOperationException>(actual);
        Assert.Equal(baselineFails ? 1 : 0, fixture.Baseline.Checks);
        fixture.Baseline.Failure = null;
        var laterRequest = fixture.Requests.CaptureRequest(fixture.Admission);
        Assert.Throws<InvalidOperationException>(() => fixture.Loan.BeginOriginalStartup(laterRequest));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Loan.OpenOriginalReadyRequestAsync(laterRequest, CancellationToken.None));
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
        Assert.Equal(baselineFails ? 1 : 0, fixture.Baseline.Checks);
    }

    [Theory]
    [InlineData("replacement")]
    [InlineData("presentation")]
    [InlineData("unchanged")]
    public async Task Owned_erasure_rechecks_after_the_first_returned_delete_and_preserves_rollback_or_owned_success(
        string change)
    {
        var effects = new OwnedErasureCommandObserver();
        await using var fixture = await Fixture.CreateAsync(effectObservers: [effects]);
        var tagId = await SeedOwnedErasureRowsAsync(fixture.Context);
        var tipsBefore = await ReadOrdinaryTipRowsAsync(fixture.Context);
        var triggersBefore = await ReadOwnedErasureTriggersAsync(fixture.Connection);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var changed = false;
        effects.OnNonQueryReturned = command =>
        {
            if (changed || !command.Contains("DELETE FROM RecoveryDocuments;", StringComparison.Ordinal)) return;
            changed = true;
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            else if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
        };
        effects.Armed = true;
        var service = new BackupService(fixture.Context, TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);
        Exception? failure;
        try { failure = await Record.ExceptionAsync(() => service.DeleteLocalDataAsync()); }
        finally { effects.Armed = false; }

        Assert.True(changed);
        Assert.Equal(effects.NonQueryStarted, effects.NonQueryReturned);
        Assert.Equal(triggersBefore, await ReadOwnedErasureTriggersAsync(fixture.Connection));
        if (change == "replacement")
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Single(effects.NonQueryStarted);
            Assert.True(await fixture.Context.Tags.AsNoTracking().AnyAsync(row => row.Id == tagId));
            Assert.Equal(tipsBefore, await ReadOrdinaryTipRowsAsync(fixture.Context));
        }
        else
        {
            Assert.Null(failure);
            Assert.True(effects.NonQueryStarted.Count > 1);
            Assert.False(await fixture.Context.Tags.AsNoTracking().AnyAsync(row => row.Id == tagId));
            Assert.Equal(tipsBefore.Select(row => row with { Shown = false, Date = null }),
                await ReadOrdinaryTipRowsAsync(fixture.Context));
        }
    }

    [Fact]
    public async Task Owned_erasure_refuses_correction_delete_after_actual_existence_reader_return_and_rolls_back()
    {
        var effects = new OwnedErasureCommandObserver();
        await using var fixture = await Fixture.CreateAsync(effectObservers: [effects]);
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Owned erasure original", HasCompletedSetup = true };
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = "Original cash",
            AccountType = AccountType.Cash,
            Currency = Currency.INR,
            InitialBalance = 1000m,
            IconKey = "cash",
            CreatedAtUtc = DateTime.UtcNow
        };
        fixture.Context.Users.Add(user);
        fixture.Context.Accounts.Add(account);
        await fixture.Context.SaveChangesAsync();
        var original = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 300m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 10, 20),
            CreatedAtUtc = DateTime.UtcNow
        };
        foreach (var entry in Kanakkupilla.Domain.Services.LedgerEntryFactory.Create(original))
            original.LedgerEntries.Add(entry);
        fixture.Context.Transactions.Add(original);
        await fixture.Context.SaveChangesAsync();
        var corrections = new TransactionService(new TransactionRepository(fixture.Context, TimeProvider.System),
            new AccountRepository(fixture.Context, TimeProvider.System), new TagRepository(fixture.Context),
            new CurrentUserProvider(new UserRepository(fixture.Context, TimeProvider.System)),
            new EfUnitOfWork(fixture.Context), TimeProvider.System);
        await corrections.CorrectAsync(original.Id, account.Id, 275m, TransactionType.Expense, "food",
            original.TransactionDate, "Original receipt correction");
        fixture.Context.ChangeTracker.Clear();
        Assert.Equal(2, await fixture.Context.Transactions.AsNoTracking().CountAsync(row =>
            row.ReversalOfTransactionId == original.Id || row.SupersedesTransactionId == original.Id));
        var before = await ReadAccountStateAsync(fixture.Context);
        var triggersBefore = await ReadOwnedErasureTriggersAsync(fixture.Connection);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var returnedExistenceReader = false;
        var deletesAtReaderReturn = -1;
        effects.OnReaderReturned = command =>
        {
            if (returnedExistenceReader || !command.Contains("EXISTS", StringComparison.OrdinalIgnoreCase) ||
                !command.Contains("ReversalOfTransactionId", StringComparison.Ordinal)) return;
            // This is the real reader-return seam. AnyAsync still consumes and settles that same reader.
            returnedExistenceReader = true;
            deletesAtReaderReturn = effects.NonQueryStarted.Count;
            fixture.Replacements.InvalidateBeforeReplacement();
        };
        effects.Armed = true;
        var service = new BackupService(fixture.Context, TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);
        Exception? failure;
        try { failure = await Record.ExceptionAsync(() => service.DeleteLocalDataAsync()); }
        finally { effects.Armed = false; }

        Assert.True(returnedExistenceReader);
        Assert.True(deletesAtReaderReturn > 0);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(deletesAtReaderReturn, effects.NonQueryStarted.Count);
        Assert.Equal(effects.NonQueryStarted, effects.NonQueryReturned);
        Assert.DoesNotContain(effects.NonQueryStarted, command => command.Contains("DELETE FROM \"Transactions\"", StringComparison.Ordinal));
        var after = await ReadAccountStateAsync(fixture.Context);
        Assert.Equal(before.Accounts, after.Accounts);
        Assert.Equal(before.Alerts, after.Alerts);
        Assert.Equal(before.Transactions, after.Transactions);
        Assert.Equal(before.Ledger, after.Ledger);
        Assert.Equal(triggersBefore, await ReadOwnedErasureTriggersAsync(fixture.Connection));
    }

    [Theory]
    [InlineData("suspend")]
    [InlineData("restore")]
    public async Task Owned_erasure_trigger_iteration_rechecks_before_the_second_actual_ddl_and_rolls_back(string phase)
    {
        await using var fixture = await Fixture.CreateAsync();
        var tagId = await SeedOwnedErasureRowsAsync(fixture.Context);
        var triggersBefore = await ReadOwnedErasureTriggersAsync(fixture.Connection);
        Assert.True(triggersBefore.Length >= 2);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        fixture.Loan.BeginOwnedRecoveryMutation();
        await using var transaction = fixture.Connection.BeginTransaction();
        var entries = 0;
        Exception? refused = null;
        void VerifyBeforeDdl()
        {
            entries++;
            if (entries == 2) fixture.Replacements.InvalidateBeforeReplacement();
            try { fixture.Loan.VerifyOwnedRecoveryMutation(); }
            catch (Exception failure) { refused = failure; throw; }
        }
        Exception? failure;
        if (phase == "suspend")
        {
            failure = await Record.ExceptionAsync(() => DatabaseTriggerSnapshot.SuspendAsync(
                fixture.Connection, transaction, CancellationToken.None, VerifyBeforeDdl));
            Assert.Equal(triggersBefore.Skip(1), await ReadOwnedErasureTriggersAsync(fixture.Connection, transaction));
        }
        else
        {
            // Ordinary repair's omitted-verifier overload still executes the original real SQL path.
            var triggers = await DatabaseTriggerSnapshot.SuspendAsync(fixture.Connection, transaction, CancellationToken.None);
            Assert.Equal(triggersBefore, triggers);
            Assert.Empty(await ReadOwnedErasureTriggersAsync(fixture.Connection, transaction));
            failure = await Record.ExceptionAsync(() => DatabaseTriggerSnapshot.RestoreAsync(
                fixture.Connection, transaction, triggers, CancellationToken.None, VerifyBeforeDdl));
            Assert.Equal(triggersBefore.Take(1), await ReadOwnedErasureTriggersAsync(fixture.Connection, transaction));
        }
        Assert.Equal(2, entries); // The first ExecuteNonQueryAsync and its disposal returned before the next entry.
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Same(refused, failure);
        await transaction.RollbackAsync();
        Assert.Equal(triggersBefore, await ReadOwnedErasureTriggersAsync(fixture.Connection));
        Assert.True(await fixture.Context.Tags.AsNoTracking().AnyAsync(row => row.Id == tagId));
    }

    [Theory]
    [InlineData("replacement")]
    [InlineData("baseline-io")]
    public async Task Owned_erasure_rechecks_between_postcommit_cleanups_and_retains_committed_erasure_and_raw_first(
        string change)
    {
        var commits = new OwnedErasureCommitObserver();
        await using var fixture = await Fixture.CreateAsync(effectObservers: [commits]);
        var tagId = await SeedOwnedErasureRowsAsync(fixture.Context);
        var tipsBefore = await ReadOrdinaryTipRowsAsync(fixture.Context);
        var triggersBefore = await ReadOwnedErasureTriggersAsync(fixture.Connection);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var databasePath = fixture.Connection.DataSource;
        var parent = Path.GetDirectoryName(databasePath)!;
        var fileName = Path.GetFileName(databasePath);
        var managed = Path.Combine(parent, $".{fileName}.import-staged-owned-erasure.tmp");
        var stage = Path.Combine(parent, $".{fileName}{RecoveryStorageNames.RecoveryStagePrefix}owned-erasure.tmp");
        await File.WriteAllTextAsync(managed, "Synthetic owned fixture recovery copy");
        await File.WriteAllTextAsync(stage, "Synthetic owned fixture unreferenced stage");
        var rawFirst = new IOException("Original owned baseline refusal after managed-copy erasure");
        var refused = false;
        fixture.Baseline.OnCheck = () =>
        {
            if (refused || commits.Returned != 1 || File.Exists(managed)) return;
            refused = true;
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            else fixture.Baseline.Failure = rawFirst;
        };
        commits.Armed = true;
        var service = new BackupService(fixture.Context, TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);
        Exception? failure;
        try { failure = await Record.ExceptionAsync(() => service.DeleteLocalDataAsync()); }
        finally
        {
            commits.Armed = false;
            fixture.Baseline.OnCheck = null;
            fixture.Baseline.Failure = null;
        }

        Assert.True(refused);
        Assert.Equal(1, commits.Returned);
        if (change == "baseline-io") Assert.Same(rawFirst, failure);
        else Assert.IsType<InvalidOperationException>(failure);
        Assert.False(await fixture.Context.Tags.AsNoTracking().AnyAsync(row => row.Id == tagId));
        Assert.Equal(tipsBefore.Select(row => row with { Shown = false, Date = null }),
            await ReadOrdinaryTipRowsAsync(fixture.Context));
        Assert.Equal(triggersBefore, await ReadOwnedErasureTriggersAsync(fixture.Connection));
        Assert.False(File.Exists(managed));
        Assert.True(File.Exists(stage)); // Already-committed rows stay erased; the refused later cleanup remains debt.
    }

    private static async Task<Guid> SeedOwnedErasureRowsAsync(KanakkupillaDbContext context)
    {
        var tagId = Guid.NewGuid();
        context.Tags.Add(new Tag { Id = tagId, Name = "Original owned erasure tag" });
        context.FinancialTips.Add(new FinancialTip
        {
            Id = 741901,
            Category = "budgeting",
            Title = "Owned erasure original tip",
            Content = "Original local content",
            IsShown = true,
            ShownDate = new DateOnly(2026, 10, 20)
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "CREATE TRIGGER \"__owned_erasure_01\" AFTER DELETE ON Tags BEGIN SELECT 1; END; " +
                              "CREATE TRIGGER \"__owned_erasure_02\" AFTER DELETE ON Tags BEGIN SELECT 2; END;";
        await command.ExecuteNonQueryAsync();
        return tagId;
    }

    private static async Task<DatabaseTriggerSnapshot.Trigger[]> ReadOwnedErasureTriggersAsync(
        SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        var triggers = new List<DatabaseTriggerSnapshot.Trigger>();
        await using var command = new SqliteCommand(
            "SELECT name, sql FROM sqlite_master WHERE type = 'trigger' AND sql IS NOT NULL ORDER BY name;", connection, transaction);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) triggers.Add(new(reader.GetString(0), reader.GetString(1)));
        return triggers.ToArray();
    }

    private sealed class OwnedErasureCommandObserver : DbCommandInterceptor
    {
        public bool Armed { get; set; }
        public List<string> NonQueryStarted { get; } = [];
        public List<string> NonQueryReturned { get; } = [];
        public Action<string>? OnNonQueryReturned { get; set; }
        public Action<string>? OnReaderReturned { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Armed) NonQueryStarted.Add(command.CommandText);
            return new(result);
        }
        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, int result, CancellationToken ct = default)
        {
            if (Armed)
            {
                NonQueryReturned.Add(command.CommandText);
                OnNonQueryReturned?.Invoke(command.CommandText);
            }
            return new(result);
        }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken ct = default)
        {
            if (Armed) OnReaderReturned?.Invoke(command.CommandText);
            return new(result);
        }
    }

    private sealed class OwnedErasureCommitObserver : DbTransactionInterceptor
    {
        public bool Armed { get; set; }
        public int Returned { get; private set; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken ct = default)
        {
            if (Armed) Returned++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Owned_erasure_invalidates_old_ready_requests_even_when_the_same_connection_stays_open()
    {
        await using var fixture = await Fixture.CreateAsync();
        var original = fixture.Requests.CaptureRequest(fixture.Admission);
        await fixture.Loan.OpenAndVerifyAsync(original, CancellationToken.None);
        var service = new BackupService(fixture.Context, TimeProvider.System,
            replacements: fixture.Replacements, request: fixture.Loan);

        await service.DeleteLocalDataAsync();

        Assert.True(fixture.Replacements.Generation > 0);
        Assert.True(fixture.Baseline.Checks > 0);
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Queued_prelude_refuses_its_original_replacement_before_any_settings_effect(bool returnsValue)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
            coordinator, new InterposingWork(replacements.InvalidateBeforeReplacement), requests);
        var effects = 0;
        Task producer = returnsValue
            ? runner.RunPreludeAsync(_ => { effects++; return Task.FromResult(42); }, CancellationToken.None)
            : runner.RunPreludeAsync(_ => { effects++; return Task.CompletedTask; }, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => producer);
        Assert.Equal(0, effects);
    }

    [Fact]
    public async Task Owned_recovery_is_once_entered_and_cannot_accept_an_independent_later_replacement()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOwnedRecoveryMutation);

        fixture.Loan.BeginOwnedRecoveryMutation();
        fixture.Coordinator.InvalidateLifecycle(); // Entered settlement outlives presentation locking.
        fixture.Loan.VerifyOwnedRecoveryMutation();
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);

        fixture.Replacements.InvalidateBeforeReplacement();
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.BeginOwnedRecoveryMutation);
    }

    [Fact]
    public async Task Failed_owned_baseline_admission_spends_the_original_attempt_and_ordinary_loan()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var primary = new IOException("original baseline verification failure");
        fixture.Baseline.Failure = primary;
        Assert.Same(primary, Record.Exception(fixture.Loan.BeginOwnedRecoveryMutation));

        fixture.Baseline.Failure = null;
        Assert.Throws<InvalidOperationException>(fixture.Loan.BeginOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
        Assert.Equal(0, fixture.Replacements.Generation);
    }

    [Fact]
    public async Task Export_borrows_the_original_named_memory_connection_not_a_second_path_connection()
    {
        // A second disk connection at this name would have no migrated schema.
        // This proves the original source loan; the recording admission is not native authority.
        await using var fixture = await Fixture.CreateAsync(memory: true);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var originalHandle = fixture.Connection.Handle;
        await using var destination = new MemoryStream();
        var service = new BackupService(fixture.Context, TimeProvider.System, request: fixture.Loan);
        var metadata = await service.ExportAsync(destination, "synthetic-recovery-password");
        Assert.Equal(fixture.Context.GetService<IMigrationsAssembly>().Migrations.Keys.Order(StringComparer.Ordinal).Last(),
            metadata.DatabaseSchemaVersion);
        Assert.True(destination.Length > 0);
        Assert.Same(originalHandle, fixture.Connection.Handle);
        Assert.Equal(System.Data.ConnectionState.Open, fixture.Connection.State);
        fixture.Loan.RevalidateAtEffect();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Export_refuses_a_closed_or_replaced_original_loan_before_writing(bool replaced)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        if (replaced) fixture.Replacements.InvalidateBeforeReplacement();
        else await fixture.Connection.CloseAsync();
        await using var destination = new MemoryStream();
        var service = new BackupService(fixture.Context, TimeProvider.System, request: fixture.Loan);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExportAsync(destination, "synthetic-recovery-password"));
        Assert.Equal(0, destination.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_provider_gate_rechecks_the_original_request_before_a_later_native_removal(bool gateway)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var storage = new GatewayTestStorage();
        var work = new AppWorkLifetime();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.BeforeWrite = async () => { entered.TrySetResult(); await release.Task; };
        Task first;
        Func<Task> remove;
        Func<bool> isConfigurationLoaded;
        if (gateway)
        {
            var service = new OptionalGatewayConnectionService(storage, new GatewayTestClient(),
                TimeProvider.System, coordinator, work, requests);
            first = service.SaveConfigurationAsync(GatewayFixture.Address, GatewayFixture.Token, true);
            remove = () => service.ForgetAsync();
            isConfigurationLoaded = () => service.GetCachedStatus().IsConfigurationLoaded;
        }
        else
        {
            var service = new LiveExchangeRateService(storage, new UnusedRateClient(),
                TimeProvider.System, coordinator, work, requests);
            first = service.ReplaceApiKeyAsync("synthetic-provider-key");
            remove = () => service.ClearLocalConfigurationAsync();
            isConfigurationLoaded = () => service.GetCachedStatus().IsConfigurationLoaded;
        }
        Task? second = null;
        Exception? observationFailure = null;
        List<Exception> cleanupFailures = [];
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            second = remove(); // Captures now, then waits behind the same actual storage gate.
            replacements.InvalidateBeforeReplacement();
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult();
            var firstFailure = await Record.ExceptionAsync(() => first);
            if (firstFailure is not null) cleanupFailures.Add(firstFailure);
            if (second is not null)
            {
                var secondFailure = await Record.ExceptionAsync(() => second);
                if (secondFailure is not null) cleanupFailures.Add(secondFailure);
            }
            // Public bounded waits are not settlement evidence; join the actual original work owner.
            var closeFailure = await Record.ExceptionAsync(() => work.CloseAsync());
            if (closeFailure is not null) cleanupFailures.Add(closeFailure);
            var stopFailure = await Record.ExceptionAsync(() => work.RequestStop());
            if (stopFailure is not null) cleanupFailures.Add(stopFailure);
            try { work.Dispose(); }
            catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Original provider observation and settlement failed.", cleanupFailures);
        Assert.Equal(1, storage.Writes); // The already-entered write settles; it was not rolled back.
        Assert.Equal(0, storage.Removals);
        Assert.Single(storage.Values);
        Assert.False(isConfigurationLoaded()); // A settled write cannot advertise a stale original frame.
    }

    private sealed class UnusedRateClient : IExchangeRateApiClient
    {
        public Task<ExchangeRateApiResultDto> FetchLatestAsync(string apiKey, CancellationToken ct = default)
            => throw new NotSupportedException("These protected settings operations perform no HTTP.");
    }

    [Fact]
    public async Task Owned_replacement_cannot_recapture_a_counter_changed_during_its_original_admission_check()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var finalCheck = fixture.Admission.CurrentChecks + 2;
        fixture.Admission.OnCurrentCheck = () =>
        {
            if (fixture.Admission.CurrentChecks == finalCheck)
                fixture.Replacements.InvalidateBeforeReplacement();
        };

        Assert.Throws<InvalidOperationException>(fixture.Loan.BeginOwnedRecoveryMutation);
        Assert.Equal(1, fixture.Replacements.Generation); // Only the independent replacement entered.
        fixture.Admission.OnCurrentCheck = null;
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_preentry_request_rechecks_its_tuple_after_supplier_reentry(bool lifecycleChanged)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new RecordingAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var original = requests.CaptureRequest(admission);
        admission.OnCurrentCheck = lifecycleChanged
            ? coordinator.InvalidateLifecycle
            : replacements.InvalidateBeforeReplacement;

        var failure = Record.Exception(original.VerifyBeforeScopeResolution);

        if (lifecycleChanged) Assert.IsType<OperationCanceledException>(failure);
        else Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(1, admission.CurrentChecks);
        admission.OnCurrentCheck = null;
        Assert.NotNull(Record.Exception(original.VerifyBeforeScopeResolution)); // Never recapture the original.
    }

    [Theory]
    [InlineData("lifecycle")]
    [InlineData("replacement")]
    [InlineData("retirement")]
    [InlineData("close")]
    public async Task Entered_loan_rechecks_original_owner_after_supplier_reentry(string change)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        fixture.Admission.OnCurrentCheck = () =>
        {
            if (change == "lifecycle") fixture.Coordinator.InvalidateLifecycle();
            else if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            else if (change == "retirement") fixture.Loan.Dispose();
            else fixture.Connection.Close();
        };

        var failure = Record.Exception(fixture.Loan.RevalidateAtEffect);

        fixture.Admission.OnCurrentCheck = null;
        if (change == "lifecycle")
        {
            Assert.Null(failure); // Presentation locking does not revoke already-entered atomic work.
            fixture.Loan.RevalidateAtEffect();
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
            Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
        }
    }

    [Theory]
    [InlineData("current", "lifecycle")]
    [InlineData("current", "replacement")]
    [InlineData("current", "retirement")]
    [InlineData("baseline", "lifecycle")]
    [InlineData("baseline", "replacement")]
    [InlineData("baseline", "retirement")]
    public async Task Startup_first_ready_transition_refuses_reentry_in_its_original_boundary(string supplier, string change)
    {
        await using var fixture = await Fixture.CreateAsync();
        var original = fixture.Requests.CaptureRequest(fixture.Admission);
        fixture.Loan.BeginOriginalStartup(original);
        // The fixture already has current schema; no ordinary loan has yet been admitted.
        Action reenter = () =>
        {
            if (change == "lifecycle") fixture.Coordinator.InvalidateLifecycle();
            else if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            else fixture.Loan.Dispose();
        };
        if (supplier == "current") fixture.Admission.OnCurrentCheck = reenter;
        else fixture.Baseline.OnCheck = reenter;

        var failure = await Record.ExceptionAsync(() => fixture.Loan.CompleteOriginalStartupAsync(CancellationToken.None));

        if (change == "lifecycle") Assert.IsType<OperationCanceledException>(failure);
        else Assert.IsType<InvalidOperationException>(failure);
        fixture.Admission.OnCurrentCheck = null;
        fixture.Baseline.OnCheck = null;
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOriginalStartupMutation);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Loan.OpenOriginalReadyRequestAsync(original, CancellationToken.None));
    }

    [Theory]
    [InlineData(false, "current", "replacement")]
    [InlineData(false, "current", "retirement")]
    [InlineData(false, "baseline", "replacement")]
    [InlineData(false, "baseline", "retirement")]
    [InlineData(true, "current", "replacement")]
    [InlineData(true, "current", "retirement")]
    [InlineData(true, "baseline", "replacement")]
    [InlineData(true, "baseline", "retirement")]
    public async Task Owned_recovery_keeps_exact_generation_and_owner_after_supplier_reentry(
        bool entered, string supplier, string change)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        if (entered) fixture.Loan.BeginOwnedRecoveryMutation();
        var generation = fixture.Replacements.Generation;
        var reentered = false;
        Action reenter = () =>
        {
            if (reentered) return;
            reentered = true;
            if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
            else fixture.Loan.Dispose();
        };
        if (supplier == "current") fixture.Admission.OnCurrentCheck = reenter;
        else fixture.Baseline.OnCheck = reenter;

        var failure = Record.Exception(entered
            ? fixture.Loan.VerifyOwnedRecoveryMutation
            : fixture.Loan.BeginOwnedRecoveryMutation);

        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(reentered);
        Assert.Equal(generation + (change == "replacement" ? 1 : 0), fixture.Replacements.Generation);
        fixture.Admission.OnCurrentCheck = null;
        fixture.Baseline.OnCheck = null;
        Assert.Throws<InvalidOperationException>(fixture.Loan.VerifyOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.BeginOwnedRecoveryMutation);
        Assert.Throws<InvalidOperationException>(fixture.Loan.RevalidateAtEffect);
    }

    private sealed class RecordingBaseline : IOriginalBaselineCapture
    {
        public int Checks { get; private set; }
        public Exception? Failure { get; set; }
        public Action? OnCheck { get; set; }
        public void VerifyBeforeMigratoryOpen()
        {
            Checks++;
            OnCheck?.Invoke();
            if (Failure is not null) throw Failure;
        }
    }

    private sealed class UnusedTips : IDailyTipService
    {
        public Task<IReadOnlyList<Kanakkupilla.Application.DTOs.DailyTipDto>> GetTodaysTipsAsync(
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task SynchronizeApprovedContentAsync(Stream manifestStream, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class Probe;

    private sealed class RecordingAdmission : IProtectedDatabaseCurrentAccess, IOriginalLocalInstanceCapture
    {
        public LocalInstanceRole Role => LocalInstanceRole.Test;
        public int CurrentChecks { get; private set; }
        public Exception? CurrentFailure { get; set; }
        public Action? OnCurrentCheck { get; set; }
        public IOriginalColdStartupCapture CaptureOriginalColdStartup() => throw new NotSupportedException();
        public void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance)
        {
            Assert.Same(this, originalInstance);
            CurrentChecks++;
            OnCurrentCheck?.Invoke();
            if (CurrentFailure is not null) throw CurrentFailure;
        }
    }

    private sealed class Fixture(
        string directory, SqliteConnection connection, KanakkupillaDbContext context,
        LocalDataOperationCoordinator coordinator, DatabaseReplacementGeneration replacements,
        RecordingAdmission admission, ProtectedDatabaseRequestCapture requests,
        DatabaseRequestConnection loan, RecordingBaseline baseline) : IAsyncDisposable
    {
        public SqliteConnection Connection => connection;
        public KanakkupillaDbContext Context => context;
        public LocalDataOperationCoordinator Coordinator => coordinator;
        public DatabaseReplacementGeneration Replacements => replacements;
        public RecordingAdmission Admission => admission;
        public ProtectedDatabaseRequestCapture Requests => requests;
        public DatabaseRequestConnection Loan => loan;
        public RecordingBaseline Baseline => baseline;

        public static async Task<Fixture> CreateAsync(bool migrate = true, bool memory = false,
            string? password = null, bool fullAutoVacuum = false, bool openThroughContext = false,
            DbConnectionInterceptor? openingObserver = null, IInterceptor[]? effectObservers = null)
        {
            var directory = Path.Combine(Path.GetTempPath(), "kanakkupilla-original-request-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var connection = SqlCipherTestRuntime.CreateConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "kanakkupilla.db"),
                Pooling = false,
                Mode = memory ? SqliteOpenMode.Memory : SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Password = password ?? string.Empty
            }.ToString());
            KanakkupillaDbContext? context = null;
            try
            {
                await connection.OpenAsync();
                if (fullAutoVacuum)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = "PRAGMA auto_vacuum = FULL;";
                    await command.ExecuteNonQueryAsync();
                }
                // Replacement fixtures must let EF own the physical open/close interval.
                // Ordinary external-loan fixtures, especially named memory, stay unchanged.
                if (openThroughContext) await connection.CloseAsync();
                var options = new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(connection);
                if (openingObserver is not null) options.AddInterceptors(openingObserver);
                if (effectObservers is not null) options.AddInterceptors(effectObservers);
                context = new KanakkupillaDbContext(options.Options);
                if (migrate) await context.Database.MigrateAsync();
                var coordinator = new LocalDataOperationCoordinator();
                var replacements = new DatabaseReplacementGeneration();
                var admission = new RecordingAdmission();
                var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
                var baseline = new RecordingBaseline();
                return new Fixture(directory, connection, context, coordinator, replacements, admission, requests,
                    new DatabaseRequestConnection(context, requests, baseline), baseline);
            }
            catch (Exception primary)
            {
                var failures = new List<Exception> { primary };
                if (context is not null)
                    try { await context.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
                try { await connection.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
                try { Directory.Delete(directory, recursive: true); } catch (Exception failure) { failures.Add(failure); }
                if (failures.Count > 1) throw new AggregateException("Fixture setup and cleanup failed.", failures);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();
                throw; // Original setup is always rethrown.
            }
        }

        public async ValueTask DisposeAsync()
        {
            var failures = new List<Exception>();
            try { loan.Dispose(); } catch (Exception failure) { failures.Add(failure); }
            try { await context.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
            try { await connection.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
            try { Directory.Delete(directory, recursive: true); } catch (Exception failure) { failures.Add(failure); }
            if (failures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException("Fixture cleanup failed.", failures);
        }
    }

    private sealed class InterposingWork(Action beforeInvocation) : IAppWorkLifetime
    {
        public bool IsClosing => false;
        public CancellationToken Stopping => CancellationToken.None;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task CloseAdmission() => Task.CompletedTask;
        public Task RequestStop() => Task.CompletedTask;
        public Task CloseAsync() => Task.CompletedTask;
    }
}
