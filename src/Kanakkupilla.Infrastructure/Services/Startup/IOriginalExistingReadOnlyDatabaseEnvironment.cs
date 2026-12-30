using Innvt.Framework.Abstractions.Lifecycle;
using Microsoft.Data.Sqlite;

namespace Kanakkupilla.Infrastructure.Services.Startup;

/// <summary>Actual product/native operands, never a path or identity based grant.</summary>
/// <remarks>
/// The original host must supply this owner from its real selected SQLCipher image,
/// SQLite/VFS/WAL/SHM, complete writer/provider/recovery and calling-context scopes.
/// This source cut has no fallback implementation. A normal callback return alone
/// does not settle any native factory or hidden resource.
/// </remarks>
public interface IOriginalExistingReadOnlyDatabaseEnvironment
{
    object OriginalOwnerFrame { get; }
    string OriginalDatabasePath { get; }
    void RequireOriginalCallingContext();
    void RequireOriginalSqlUse(OriginalReadOnlyDatabaseOwner sameActualProducer,
        SqliteConnection? actualConnection, SQLitePCL.sqlite3? actualHandle);
    void RequireOriginalSqlReturn(OriginalReadOnlyDatabaseOwner sameActualProducer,
        SqliteConnection? actualConnection, SQLitePCL.sqlite3? actualHandle);
    void CheckOriginalPrivateOutputPolicy();
    void CheckOriginalProviderRecovery(IOriginalBaselineReferenceCensus sameCompleteCensus,
        OriginalBaselineExistingKeySelection? sameExistingSelection);
    void CheckOriginalProviderOperands(object sameOwner, object sameInstance, ulong sameVersion,
        object sameProviderOwner, object sameProvider);
}

/// <summary>Factual original call progress; never native admission or a no-close/no-use loan.</summary>
public enum OriginalSqlOperationKind
{
    ConnectionConstruction, Open, HandleRead, TransactionConstruction,
    CommandConstruction, ReaderConstruction, ResourceDispose, BorrowerReturn
}

/// <summary>Retained by the real producer before its original call, read-only to consumers.</summary>
/// <remarks>A returned Task/resource or close is only that observed outcome. Unknown
/// factories, physical/native destruction, provider use and surrounding policy remain separate.</remarks>
public sealed class OriginalSqlOperationOutcome
{
    public object OriginalProducer { get; }
    public OriginalSqlOperationKind Kind { get; }
    public object? ActualReceiver { get; }
    public bool Entered { get; private set; }
    public bool ReturnReceived { get; private set; }
    public bool Returned { get; private set; }
    public Task? OriginalTask { get; private set; }
    public object? ActualReturnedResource { get; private set; }
    public Exception? OriginalFailure { get; private set; }
    public bool FailureAfterReturnedCall => OriginalFailure is not null && Returned;

    internal OriginalSqlOperationOutcome(object actualProducer, OriginalSqlOperationKind kind,
        object? actualReceiver)
    { OriginalProducer = actualProducer; Kind = kind; ActualReceiver = actualReceiver; }
    internal void Enter() => Entered = true;
    internal void ReceiveTask(Task? actualTask)
    { OriginalTask = actualTask; ReturnReceived = true; }
    internal void ReceiveReturn(object? actualResource)
    { ActualReturnedResource = actualResource; ReturnReceived = true; Returned = true; }
    internal void ReceiveFailure(Exception actualOriginalFailure) => OriginalFailure ??= actualOriginalFailure;
}
