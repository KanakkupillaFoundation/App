using System.Data;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Startup;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Verifies one ordinary request on its actual scope's original open SQLite loan.</summary>
/// <remarks>
/// Startup has a separate once-only original owner before the first ready loan. It retains
/// the same baseline and selected frame, not a refreshed global profile after a wait.
/// This borrower never renews a failed/closed/replaced ordinary loan or owns its disposal.
/// Wider direct SQL, native admission and recovery ownership remain separate obligations.
/// </remarks>
public sealed class DatabaseRequestConnection(
    KanakkupillaDbContext context,
    ProtectedDatabaseRequestCapture requests,
    IOriginalBaselineCapture? originalBaseline = null,
    IOriginalContinuingDatabaseAuthority? continuingAuthority = null,
    OriginalDatabaseOperationScope? originalOperationScope = null)
    : IOriginalDatabaseScope, IActualRequestConnectionOwner, IVerifiedRequestBinding, IDisposable
{
    private SqliteConnection? _connection;
    private SQLitePCL.sqlite3? _handle;
    public OriginalSqlOperationOutcome? ActualOpenOperation { get; private set; }
    public OriginalSqlOperationOutcome? ActualHandleOperation { get; private set; }
    public OriginalSqlOperationOutcome? ActualRevalidationHandleOperation { get; private set; }
    public OriginalSqlOperationOutcome? ActualBorrowerReturn { get; private set; }
    /// <summary>Typed received alias only; not a no-close/no-use or native observation loan.</summary>
    public SQLitePCL.sqlite3? ActualReceivedHandle => _handle;
    private ProtectedDatabaseRequestCapture.Request? _request;
    private ProtectedDatabaseRequestCapture.Request? _startupRequest;
    private bool _startupCompleted;
    private int _startupAttempted;
    private bool _attempted;
    private int _ownedRecoveryAttempted;
    private long? _ownedRecoveryGeneration;
    private volatile bool _invalidated;
    private volatile bool _retired;

    internal bool HasOriginalContinuingStartup => continuingAuthority is not null;

    public void BeginOriginalStartup(IOriginalRequestCapture originalRequest)
    {
        if (_retired || _attempted || Interlocked.CompareExchange(ref _startupAttempted, 1, 0) != 0)
            throw new InvalidOperationException("The original startup scope cannot be entered again.");
        try
        {
            originalOperationScope?.RequireSameOwnerReceiver(context.OriginalOperationScope);
            var request = requests.RequireOriginal(originalRequest);
            request.VerifyBeforeScopeResolution();
            if (continuingAuthority is null && originalBaseline is null)
                throw new InvalidOperationException("The original startup baseline is unavailable.");
            _startupRequest = request;
            VerifyOriginalStartupMutation();
        }
        catch
        {
            _invalidated = true; // A caught prework/baseline failure cannot admit a later request.
            throw;
        }
    }

    internal void VerifyOriginalStartupMutation() => VerifyOriginalStartupBoundary();

    private long VerifyOriginalStartupBoundary()
    {
        var request = _startupRequest;
        try
        {
            RequireOriginalStartupOwner(request);
            var generation = request!.VerifyOwnedStartup();
            RequireOriginalStartupOwner(request);
            if (continuingAuthority is not null)
                continuingAuthority.RequireOriginalStartupSql(request, this, context.Database.GetDbConnection());
            else
                originalBaseline!.VerifyBeforeMigratoryOpen();
            request.VerifyOwnedStartupTuple(generation);
            RequireOriginalStartupOwner(request);
            return generation;
        }
        catch
        {
            _invalidated = true;
            throw;
        }
    }

    private void RequireOriginalStartupOwner(ProtectedDatabaseRequestCapture.Request? request)
    {
        if (_retired || _invalidated || _startupCompleted || _attempted || request is null
            || !ReferenceEquals(request, _startupRequest)
            || (continuingAuthority is null && originalBaseline is null))
            throw new InvalidOperationException("The original startup scope is unavailable.");
    }

    internal void RefuseOriginalStartup() => _invalidated = true;

    internal async Task CompleteOriginalStartupAsync(CancellationToken ct)
    {
        var generation = VerifyOriginalStartupBoundary();
        // Only this original startup owner, after its own successful initialization and
        // before any loan existed, may carry that verified generation into the FIRST ready loan.
        var original = _startupRequest!;
        var ready = requests.ContinueOriginalStartup(original, generation);
        RequireOriginalStartupOwner(original);
        _startupCompleted = true;
        await OpenLoanOnceAsync(ready, ct).ConfigureAwait(false);
    }

    public Task OpenOriginalReadyRequestAsync(IOriginalRequestCapture originalRequest, CancellationToken ct)
        => OpenAndVerifyAsync(originalRequest, ct);

    internal Task OpenAndVerifyAsync(IOriginalRequestCapture originalRequest, CancellationToken ct)
    {
        if (_startupRequest is not null)
            throw new InvalidOperationException("An ordinary request cannot relabel the original startup scope.");
        return OpenLoanOnceAsync(requests.RequireOriginal(originalRequest), ct);
    }

    public IDisposable CarryOriginalPrelude(IOriginalRequestCapture originalRequest)
        => requests.CarryOriginal(originalRequest);

    private async Task OpenLoanOnceAsync(ProtectedDatabaseRequestCapture.Request request, CancellationToken ct)
    {
        if (_retired || _attempted || _invalidated)
            throw new InvalidOperationException("The original request loan cannot be admitted again.");
        _attempted = true; // A failed verification/open is spent too.
        try
        {
            originalOperationScope?.RequireSameOwnerReceiver(context.OriginalOperationScope);
            request.VerifyBeforeScopeResolution();
            if (_retired || _invalidated)
                throw new InvalidOperationException("The original request scope retired during admission.");
            if (context.Database.GetDbConnection() is not SqliteConnection connection)
                throw new InvalidOperationException("The original request requires its SQLite connection.");
            if (continuingAuthority is not null)
            {
                var selectedState = connection.State;
                var selectedConnectionString = connection.ConnectionString;
                // The real source checks the selected ready-request SQL/open authority
                // BEFORE physical Open, then checks the actual open loan again below.
                continuingAuthority.RequireOriginalReadySql(request, this, connection);
                request.VerifyBeforeScopeResolution();
                if (_retired || _invalidated
                    || !ReferenceEquals(context.Database.GetDbConnection(), connection)
                    || connection.State != selectedState
                    || !string.Equals(connection.ConnectionString, selectedConnectionString, StringComparison.Ordinal))
                    throw new InvalidOperationException("The selected original SQLite scope changed before opening.");
            }
            // A known canceled caller before Open is not an entered native failure.
            if (originalOperationScope?.HasBoundOriginalOperation == true)
                ct.ThrowIfCancellationRequested();
            // EF's explicit open keeps this same loan across automatic command/transaction closes.
            var actualOpen = new OriginalSqlOperationOutcome(this, OriginalSqlOperationKind.Open, connection);
            ActualOpenOperation = actualOpen; // Actual receiver before EF factory entry or suspension.
            actualOpen.Enter();
            try
            {
                var originalOpenTask = context.Database.OpenConnectionAsync(ct);
                actualOpen.ReceiveTask(originalOpenTask); // SAME returned Task before its await/outcome checks.
                await originalOpenTask.ConfigureAwait(false);
                actualOpen.ReceiveReturn(connection);
            }
            catch (Exception failure)
            {
                actualOpen.ReceiveFailure(failure);
                _invalidated = true;
                originalOperationScope?.ReportOriginalOperationFailure(actualOpen);
                throw;
            }
            if (_retired || _invalidated)
                throw new InvalidOperationException("The original request scope retired while opening.");
            _connection = connection;
            var actualHandle = new OriginalSqlOperationOutcome(this, OriginalSqlOperationKind.HandleRead, connection);
            ActualHandleOperation = actualHandle;
            actualHandle.Enter();
            try
            {
                _handle = connection.Handle;
                actualHandle.ReceiveReturn(_handle);
                if (originalOperationScope?.HasBoundOriginalOperation == true && _handle is null)
                    throw new InvalidOperationException("The original SQLite loan is unavailable.");
            }
            catch (Exception failure)
            {
                actualHandle.ReceiveFailure(failure);
                _invalidated = true;
                originalOperationScope?.ReportOriginalOperationFailure(actualHandle);
                throw;
            }
            if (_handle is null) throw new InvalidOperationException("The original SQLite loan is unavailable.");
            _request = request;
            connection.StateChange += OnStateChange;
            VerifyActualRequestConnection(request);
        }
        catch
        {
            _invalidated = true;
            throw;
        }
    }

    public IVerifiedRequestBinding VerifyActualRequestConnection(IOriginalRequestCapture originalRequest)
    {
        if (!ReferenceEquals(_request, requests.RequireOriginal(originalRequest)))
            throw new InvalidOperationException("The loan belongs to a different original request.");
        RevalidateAtEffect();
        return this;
    }

    public void RevalidateAtEffect()
    {
        if (_startupRequest is not null && !_startupCompleted)
        {
            VerifyOriginalStartupMutation(); // Explicit original pre-ready initializer scope.
            return;
        }
        try
        {
            var connection = _connection;
            var request = _request;
            RequireOriginalReadyLoan(connection, request);
            // Presentation invalidation does not abort entered atomic work; replacement does.
            request!.VerifyOriginalDatabase();
            RequireOriginalReadyLoan(connection, request); // The external check can retire/close this loan.
            if (continuingAuthority is not null)
            {
                continuingAuthority.RequireOriginalReadySql(request, this, connection!);
                request.VerifyOriginalDatabase();
                RequireOriginalReadyLoan(connection, request);
            }
            RequireCurrentSchema(connection!);
            RequireOriginalReadyLoan(connection, request);
        }
        catch
        {
            _invalidated = true; // A subsequently repaired admission cannot revive this loan.
            throw;
        }
    }

    private void RequireOriginalReadyLoan(
        SqliteConnection? connection, ProtectedDatabaseRequestCapture.Request? request)
    {
        if (_retired || _invalidated || connection is null || request is null
            || !ReferenceEquals(connection, _connection) || !ReferenceEquals(request, _request)
            || connection.State != ConnectionState.Open
            || !ReferenceEquals(context.Database.GetDbConnection(), connection)
            || !ReferenceEquals(ReadOriginalRevalidationHandle(connection), _handle))
            throw new InvalidOperationException("The original SQLite loan has retired or changed.");
    }

    private SQLitePCL.sqlite3? ReadOriginalRevalidationHandle(SqliteConnection connection)
    {
        if (originalOperationScope?.HasBoundOriginalOperation != true)
            return connection.Handle; // Original unbound getter behavior, without new phase work.
        var actual = new OriginalSqlOperationOutcome(this, OriginalSqlOperationKind.HandleRead, connection);
        ActualRevalidationHandleOperation = actual; // Last actual getter receiver before entry; initial receipt remains separate.
        actual.Enter();
        try
        {
            var handle = connection.Handle;
            actual.ReceiveReturn(handle);
            if (handle is null) throw new InvalidOperationException("The original SQLite handle is unavailable.");
            return handle;
        }
        catch (Exception failure)
        {
            actual.ReceiveFailure(failure);
            _invalidated = true; // Before any reporting callback can reenter this failed loan.
            originalOperationScope?.ReportOriginalOperationFailure(actual);
            throw;
        }
    }

    internal void BeginOwnedRecoveryMutation()
    {
        if (Interlocked.CompareExchange(ref _ownedRecoveryAttempted, 1, 0) != 0)
            throw new InvalidOperationException("The original recovery attempt cannot be entered again.");
        // Failed admission is spent too.
        try
        {
            RevalidateAtEffect();
            if ((_startupRequest is not null && !_startupCompleted) || _request is null
                || (continuingAuthority is null && originalBaseline is null))
                throw new InvalidOperationException("The original ready recovery owner is unavailable.");
            var request = _request;
            var connection = _connection;
            if (continuingAuthority is not null)
                continuingAuthority.RequireOriginalRecoveryPreparation(request, this, connection!);
            else
                originalBaseline!.VerifyBeforeMigratoryOpen();
            RevalidateAtEffect(); // Recheck the SAME ordinary loan after the external baseline.
            RequireOriginalReadyLoan(connection, request);
            // No external callback separates the last original-owner check from this exact-counter CAS.
            _ownedRecoveryGeneration = request.EnterVerifiedOwnedReplacement();
            _invalidated = true; // Never renew the ordinary loan after its owned replacement.
        }
        catch
        {
            _ownedRecoveryGeneration = null;
            _invalidated = true;
            throw;
        }
    }

    internal void VerifyOwnedRecoveryMutation()
    {
        var request = _request;
        if (_ownedRecoveryGeneration is not { } generation)
            throw new InvalidOperationException("The original entered recovery owner is unavailable.");
        // Only this entered generation survives its own close/replacement, never a later replacement.
        try
        {
            RequireOriginalEnteredRecoveryOwner(request, generation);
            request!.VerifyOwnedReplacement(generation);
            RequireOriginalEnteredRecoveryOwner(request, generation);
            if (continuingAuthority is not null)
                continuingAuthority.RequireOriginalEnteredRecovery(request, generation, this,
                    context.Database.GetDbConnection());
            else
                originalBaseline!.VerifyBeforeMigratoryOpen();
            request.VerifyOwnedReplacementTuple(generation);
            RequireOriginalEnteredRecoveryOwner(request, generation);
        }
        catch
        {
            _ownedRecoveryGeneration = null; // A failed original binding cannot be revived for later effects.
            throw;
        }
    }

    private void RequireOriginalEnteredRecoveryOwner(
        ProtectedDatabaseRequestCapture.Request? request, long generation)
    {
        if (_retired || request is null
            || (continuingAuthority is null && originalBaseline is null)
            || !ReferenceEquals(request, _request) || _ownedRecoveryGeneration != generation)
            throw new InvalidOperationException("The original entered recovery owner is unavailable.");
    }

    internal void CompleteOwnedRecoveryMutation()
    {
        VerifyOwnedRecoveryMutation();
        _ownedRecoveryGeneration = null;
    }

    private void RequireCurrentSchema(SqliteConnection connection)
    {
        var known = context.GetService<IMigrationsAssembly>().Migrations.Keys
            .Order(StringComparer.Ordinal).ToArray();
        var applied = new HashSet<string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        if (transaction is not null)
        {
            if (!ReferenceEquals(transaction.Connection, connection))
                throw new InvalidOperationException("The original transaction loan changed.");
            command.Transaction = (SqliteTransaction)transaction;
        }
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            DatabaseMigrationHistory.AddAppliedMigration(applied, reader.GetString(0));
        }
        DatabaseMigrationHistory.RequireCompatible(known, applied, hasApplicationTables: true, requireHistory: true);
        if (!applied.SetEquals(known))
            throw new InvalidOperationException("The original request requires the current database schema.");
    }

    private void OnStateChange(object? sender, StateChangeEventArgs args)
    {
        if (args.CurrentState != ConnectionState.Open)
            _invalidated = true;
    }

    public void Dispose()
    {
        if (ActualBorrowerReturn is { } priorReturn)
        {
            if (priorReturn.OriginalFailure is { } originalFailure)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(originalFailure).Throw();
            return; // SAME settled borrower return; no subscription retry or physical-close claim.
        }
        var actualReturn = new OriginalSqlOperationOutcome(this, OriginalSqlOperationKind.BorrowerReturn, this);
        ActualBorrowerReturn = actualReturn;
        _retired = true;
        actualReturn.Enter();
        try
        {
            if (_connection is not null)
                _connection.StateChange -= OnStateChange;
            actualReturn.ReceiveReturn(this);
        }
        catch (Exception failure)
        {
            actualReturn.ReceiveFailure(failure);
            originalOperationScope?.ReportOriginalOperationFailure(actualReturn);
            throw;
        }
        // Only borrower/subscription return: EF/scope owns physical connection disposal, not this outcome.
    }
}
