using System.Data;
using Innvt.Framework.Abstractions.Persistence;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kanakkupilla.Infrastructure.Services.Recovery;

/// <summary>SQL-owned recovery rows on the same admitted scope's original SQLite loan.</summary>
/// <remarks>The original host must genuinely retain its outer cold/all-writer/old-generation
/// frame through this complete callback, as required by IProtectedDatabaseProfileAdmission.
/// Revalidation consumes that original supplier; interface dispatch and the App queue alone
/// prove no such exclusion. This class supplies no native frame or production readiness.</remarks>
public sealed class SqliteFormRecoveryDocumentStore(
    KanakkupillaDbContext context, DatabaseRequestConnection request)
{
    internal sealed record Row(VersionedDocumentState State, string? Identity, long? Revision,
        int FormatVersion, byte[]? Payload)
    {
        internal static Row Absent { get; } = new(VersionedDocumentState.Absent, null, null, 1, null);
        internal bool Same(Row other) => State == other.State && Identity == other.Identity &&
            Revision == other.Revision && FormatVersion == other.FormatVersion &&
            (Payload is null ? other.Payload is null : other.Payload is not null && Payload.AsSpan().SequenceEqual(other.Payload));
    }

    internal enum Plan { None, Replace, Retire, AlreadyRetired }
    internal sealed record Result(Row? Record, DocumentRefusal? Refusal = null,
        DocumentChangeDisposition? Change = null, Plan Provisional = Plan.None);

    internal Result Read<TResult>(FormRecoverySlot slot, IDocumentOperationRecorder<TResult> recorder,
        CancellationToken ct) where TResult : class
        => InTransaction(slot, recorder, ct, (connection, transaction) =>
            new Result(ReadRow(slot, connection, transaction, recorder, ct)));

    internal Result Change<TResult>(FormRecoverySlot slot, Row expected, string? identity,
        byte[]? payload, bool retire, IDocumentOperationRecorder<TResult> recorder,
        CancellationToken ct) where TResult : class
    {
        Row? provisional = null;
        var result = InTransaction(slot, recorder, ct, (connection, transaction) =>
        {
            var current = ReadRow(slot, connection, transaction, recorder, ct);
            recorder.Enter(DocumentPhase.Compare, current);
            if (!current.Same(expected))
            {
                recorder.Returned(DocumentPhase.Compare, current);
                return new Result(null, Change: DocumentChangeDisposition.Changed);
            }
            recorder.Returned(DocumentPhase.Compare, current);
            if (retire && current.State == VersionedDocumentState.Absent)
                return new Result(null, DocumentRefusal.Malformed);
            if (retire && current.State == VersionedDocumentState.Retired)
            {
                provisional = current;
                return new Result(current, Provisional: Plan.AlreadyRetired);
            }
            if (current.Revision == long.MaxValue)
                return new Result(null, DocumentRefusal.RevisionExhausted);
            if (!retire && current.State == VersionedDocumentState.Active && identity != current.Identity)
                return new Result(null, DocumentRefusal.Malformed);
            if (!retire && current.State != VersionedDocumentState.Active)
            {
                if (IdentityExists(slot, identity!, connection, transaction, recorder, ct))
                    return new Result(null, DocumentRefusal.Malformed); // Collision/reuse is never retried.
                Execute(slot, connection, transaction, recorder, DocumentPhase.Write, ct,
                    "INSERT INTO RecoveryDocumentIdentities (Kind, Context, RecordIdentity) VALUES ($kind,$context,$identity);",
                    ("$identity", identity));
            }
            provisional = new(retire ? VersionedDocumentState.Retired : VersionedDocumentState.Active,
                retire ? current.Identity : identity, checked((current.Revision ?? 0) + 1), 1,
                retire ? null : payload);
            var changed = current.State == VersionedDocumentState.Absent
                ? Execute(slot, connection, transaction, recorder, DocumentPhase.Write, ct,
                    "INSERT INTO RecoveryDocuments (Kind,Context,FormatVersion,RecordIdentity,Revision,State,Payload) " +
                    "VALUES ($kind,$context,1,$identity,$revision,$state,$payload);",
                    ("$identity", provisional.Identity), ("$revision", provisional.Revision),
                    ("$state", (long)provisional.State), ("$payload", provisional.Payload))
                : Execute(slot, connection, transaction, recorder, DocumentPhase.Write, ct,
                    "UPDATE RecoveryDocuments SET RecordIdentity=$identity,Revision=$revision,State=$state,Payload=$payload " +
                    "WHERE Kind=$kind AND Context=$context AND FormatVersion=$oldFormat AND " +
                    "RecordIdentity=$oldIdentity AND Revision=$oldRevision AND State=$oldState AND Payload IS $oldPayload;",
                    ("$identity", provisional.Identity), ("$revision", provisional.Revision),
                    ("$state", (long)provisional.State), ("$payload", provisional.Payload),
                    ("$oldFormat", current.FormatVersion), ("$oldIdentity", current.Identity),
                    ("$oldRevision", current.Revision), ("$oldState", (long)current.State), ("$oldPayload", current.Payload));
            if (changed != 1) throw new InvalidOperationException("The original recovery conditional write did not match exactly one row.");
            var readback = ReadRow(slot, connection, transaction, recorder, ct, DocumentPhase.Readback);
            if (!provisional.Same(readback))
                throw new InvalidOperationException("The provisional recovery publication did not read back exactly.");
            return new Result(provisional, Provisional: retire ? Plan.Retire : Plan.Replace);
        });
        if (provisional is null) return result;
        // Commit ended SQLite writer exclusion. The original App queue/request remain held,
        // but another SQLite connection may now write; this check cannot claim uninterrupted exclusion.
        request.RevalidateAtEffect();
        var connection = RequireConnection();
        try
        {
            var observed = ReadRow(slot, connection, null, recorder, ct, DocumentPhase.Readback);
            request.RevalidateAtEffect();
            return provisional.Same(observed) ? result with
            {
                Change = result.Provisional switch
                {
                    Plan.Replace => DocumentChangeDisposition.ReplacedVerified,
                    Plan.Retire => DocumentChangeDisposition.RetiredVerified,
                    _ => DocumentChangeDisposition.AlreadyRetiredVerified
                }
            } : new Result(null, Change: DocumentChangeDisposition.Uncertain);
        }
        catch (RecoveryRowException)
        {
            return new Result(null, Change: DocumentChangeDisposition.Uncertain);
        }
    }

    private Result InTransaction<TResult>(FormRecoverySlot slot, IDocumentOperationRecorder<TResult> recorder,
        CancellationToken ct, Func<SqliteConnection, SqliteTransaction, Result> body) where TResult : class
    {
        recorder.RetainOriginalReceiver(this);
        recorder.RetainOriginalReceiver(context);
        recorder.RetainOriginalReceiver(request);
        request.RevalidateAtEffect();
        if (context.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Recovery publication requires its own original transaction.");
        var connection = RequireConnection();
        recorder.RetainOriginalReceiver(connection); // Borrowed; its actual DI scope owns its close.
        SqliteTransaction? transaction = null;
        IDbContextTransaction? attachment = null;
        var failures = new List<Exception>();
        Result? result = null;
        bool committed = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            // Explicit nondeferred SERIALIZABLE begins the writer interval before the first read.
            transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: false);
            recorder.RetainOriginalReceiver(transaction);
            attachment = context.Database.UseTransaction(transaction)
                ?? throw new InvalidOperationException("The original SQLite transaction was not attached.");
            recorder.RetainOriginalReceiver(attachment); // External transaction: wrapper does not own it.
            request.RevalidateAtEffect();
            result = body(connection, transaction);
            recorder.RetainOriginalReceiver(result);
            request.RevalidateAtEffect();
            ct.ThrowIfCancellationRequested();
            recorder.Enter(DocumentPhase.Publication, transaction);
            attachment.Commit();
            committed = true;
            recorder.Returned(DocumentPhase.Publication, transaction, knownEffect: result.Provisional is Plan.Replace or Plan.Retire);
        }
        catch (Exception error)
        {
            failures.Add(error);
            if (error is not RecoveryRowException)
                recorder.RecordFailure(DocumentFailureKind.Producer, null, transaction ?? (object)this, error);
        }
        finally
        {
            if (!committed && transaction is not null)
                Cleanup(() => transaction.Rollback(), transaction, recorder, failures);
            if (attachment is not null)
                Cleanup(attachment.Dispose, attachment, recorder, failures);
            if (transaction is not null)
                Cleanup(transaction.Dispose, transaction, recorder, failures);
        }
        ThrowFailures(failures);
        return result!;
    }

    internal void RevalidateOriginal() => request.RevalidateAtEffect();

    private SqliteConnection RequireConnection()
        => context.Database.GetDbConnection() is SqliteConnection { State: ConnectionState.Open } connection
            ? connection : throw new InvalidOperationException("The original admitted SQLite loan is unavailable.");

    private Row ReadRow<TResult>(FormRecoverySlot slot, SqliteConnection connection,
        SqliteTransaction? transaction, IDocumentOperationRecorder<TResult> recorder, CancellationToken ct,
        DocumentPhase phase = DocumentPhase.Read) where TResult : class
    {
        var row = Command(slot, connection, transaction, recorder, phase, ct,
            "SELECT typeof(Kind),length(Kind),Kind,typeof(Context),length(Context),Context," +
            "typeof(FormatVersion),FormatVersion,typeof(RecordIdentity),length(RecordIdentity),RecordIdentity," +
            "typeof(Revision),Revision,typeof(State),State,typeof(Payload),length(Payload),Payload " +
            "FROM RecoveryDocuments WHERE Kind=$kind AND Context=$context;",
            command =>
            {
                var reader = command.ExecuteReader();
                recorder.RetainOriginalReceiver(reader);
                return WithResource(reader, recorder, actualReader =>
                {
                    if (!actualReader.Read()) return Row.Absent;
                    if (actualReader.GetString(0) != "text" || actualReader.GetValue(1) is not long kindLength || kindLength != slot.Kind.ToString().Length ||
                        actualReader.GetString(3) != "text" || actualReader.GetValue(4) is not long contextLength || contextLength != slot.Context.Length ||
                        !string.Equals(actualReader.GetString(2), slot.Kind.ToString(), StringComparison.Ordinal) ||
                        !string.Equals(actualReader.GetString(5), slot.Context, StringComparison.Ordinal))
                        throw new RecoveryRowException(DocumentRefusal.Malformed);
                    if (actualReader.GetString(6) != "integer" || actualReader.GetValue(7) is not long format || format != 1)
                        throw new RecoveryRowException(DocumentRefusal.UnsupportedSchema);
                    if (actualReader.GetString(8) != "text" || actualReader.GetValue(9) is not long identityLength || identityLength != 32 ||
                        actualReader.GetValue(10) is not string identity || !IsIdentity(identity) ||
                        actualReader.GetString(11) != "integer" || actualReader.GetValue(12) is not long revision || revision <= 0 ||
                        actualReader.GetString(13) != "integer" || actualReader.GetValue(14) is not long state || state is not (1 or 2))
                        throw new RecoveryRowException(DocumentRefusal.Malformed);
                    byte[]? payload = null;
                    if (state == 1)
                    {
                        // SQLite supplies type/byte length first; never materialize a foreign or over-bound value.
                        if (actualReader.GetString(15) != "blob" || actualReader.GetValue(16) is not long length ||
                            length <= 0 || length > FormRecoveryLimits.MaximumEnvelopeBytes)
                            throw new RecoveryRowException(DocumentRefusal.Malformed);
                        payload = actualReader.GetFieldValue<byte[]>(17);
                        if (payload.LongLength != length) throw new RecoveryRowException(DocumentRefusal.Malformed);
                    }
                    else if (actualReader.GetString(15) != "null" || !actualReader.IsDBNull(16) || !actualReader.IsDBNull(17))
                        throw new RecoveryRowException(DocumentRefusal.Malformed);
                    if (actualReader.Read()) throw new RecoveryRowException(DocumentRefusal.Malformed);
                    return new Row((VersionedDocumentState)state, identity, revision, 1, payload);
                });
            });
        if (row.State != VersionedDocumentState.Absent &&
            !IdentityExists(slot, row.Identity!, connection, transaction, recorder, ct))
            throw new RecoveryRowException(DocumentRefusal.Malformed);
        return row;
    }

    private bool IdentityExists<TResult>(FormRecoverySlot slot, string identity, SqliteConnection connection,
        SqliteTransaction? transaction, IDocumentOperationRecorder<TResult> recorder, CancellationToken ct) where TResult : class
        => Command(slot, connection, transaction, recorder, DocumentPhase.Compare, ct,
            "SELECT EXISTS(SELECT 1 FROM RecoveryDocumentIdentities WHERE Kind=$kind AND Context=$context AND RecordIdentity=$identity);",
            command => command.ExecuteScalar() is long found && found == 1, ("$identity", identity));

    private int Execute<TResult>(FormRecoverySlot slot, SqliteConnection connection,
        SqliteTransaction transaction, IDocumentOperationRecorder<TResult> recorder, DocumentPhase phase,
        CancellationToken ct, string sql, params (string Name, object? Value)[] parameters) where TResult : class
        => Command(slot, connection, transaction, recorder, phase, ct, sql,
            command => command.ExecuteNonQuery(), parameters);

    private TValue Command<TResult, TValue>(FormRecoverySlot slot, SqliteConnection connection,
        SqliteTransaction? transaction, IDocumentOperationRecorder<TResult> recorder, DocumentPhase phase,
        CancellationToken ct, string sql, Func<SqliteCommand, TValue> body,
        params (string Name, object? Value)[] parameters) where TResult : class
    {
        ct.ThrowIfCancellationRequested();
        request.RevalidateAtEffect();
        var command = connection.CreateCommand();
        recorder.RetainOriginalReceiver(command); // Before any configuration or callback allocation.
        return WithResource(command, recorder, actual =>
        {
            actual.Transaction = transaction;
            actual.CommandText = sql;
            actual.Parameters.AddWithValue("$kind", slot.Kind.ToString());
            actual.Parameters.AddWithValue("$context", slot.Context);
            foreach (var (name, parameterValue) in parameters) actual.Parameters.AddWithValue(name, parameterValue ?? DBNull.Value);
            recorder.Enter(phase, actual);
            var value = body(actual);
            recorder.Returned(phase, actual, knownEffect: phase == DocumentPhase.Write);
            return value;
        });
    }

    private static TValue WithResource<TResult, TResource, TValue>(TResource resource,
        IDocumentOperationRecorder<TResult> recorder, Func<TResource, TValue> body)
        where TResult : class where TResource : IDisposable
    {
        recorder.RetainOriginalReceiver(resource);
        var failures = new List<Exception>();
        TValue? result = default;
        try { result = body(resource); }
        catch (Exception error)
        {
            failures.Add(error);
            // Malformed persisted data is an explicit refusal, not a repaired/absent row.
            if (error is not RecoveryRowException)
                recorder.RecordFailure(DocumentFailureKind.Producer, null, resource, error);
        }
        finally { Cleanup(resource.Dispose, resource, recorder, failures); }
        ThrowFailures(failures);
        return result!;
    }

    private static void Cleanup<TResult>(Action close, object receiver,
        IDocumentOperationRecorder<TResult> recorder, List<Exception> failures) where TResult : class
    {
        try { close(); }
        catch (Exception error)
        {
            failures.Add(error);
            recorder.RecordFailure(DocumentFailureKind.Cleanup, null, receiver, error);
        }
    }

    private static void ThrowFailures(List<Exception> failures)
    {
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Recovery operation and cleanup failures.", failures);
    }

    internal static bool IsIdentity(string value)
        => Guid.TryParseExact(value, "N", out var parsed) && parsed.ToString("N") == value;

    internal sealed class RecoveryRowException(DocumentRefusal refusal) : Exception("The stored recovery document was refused.")
    {
        internal DocumentRefusal Refusal { get; } = refusal;
    }
}
