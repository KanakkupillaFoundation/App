using System.Data.Common;
using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Actual original returned bootstrap branch, never authority by enum alone.</summary>
public enum OriginalDatabaseBootstrapReturnKind { OrdinaryCurrent = 1, MigratedCurrent = 2 }

/// <summary>Outer key construction selection; unrelated to native internal C2 mode.</summary>
public enum OriginalCapturedDatabaseKeyMode { ExistingEncrypted = 1, ExistingUnkeyed = 2 }

/// <summary>The original owner's genuinely captured existing-profile aliases.</summary>
/// <remarks>
/// A Desktop adapter must borrow these from its SAME retained Session/capture Task.
/// This port starts no capture, key access, provider construction, migration or final.
/// There is no default implementation. The native/SQL owner remains to be supplied.
/// </remarks>
public interface IOriginalCapturedDatabaseStartup
{
    /// <summary>SAME actual pre-DI product coordinator; identity alone grants no common-held loan.</summary>
    ILocalDataOperationCoordinator OriginalDataOperations { get; }
    IOriginalLocalInstanceCapture OriginalInstance { get; }
    IOriginalColdStartupCapture OriginalCold { get; }
    Task<IOriginalBaselineCapture> OriginalCaptureTask { get; }
    IOriginalBaselineCapture HistoricalCapture { get; }
    ISecureStorageService OriginalStorage { get; }
    IOriginalProtectedConfigurationWork OriginalConfigurationWork { get; }
    IProcessProfileLease OriginalLease { get; }
    IProtectedDatabaseCurrentAccess OriginalCurrentAccess { get; }
    IOriginalContinuingDatabaseAuthority OriginalAuthority { get; }
    object OriginalContinuationOperation { get; }
    Task OriginalContinuationFullTask { get; }
    OriginalDatabaseBootstrapReturnKind BootstrapReturnKind { get; }
    OriginalCapturedDatabaseKeyMode KeyMode { get; }
    string? ActualExistingReadOnlyOwnerKey { get; }
}

/// <summary>Original phase/resource authority over the actual continuing SQL owner.</summary>
/// <remarks>
/// Implement only in the real original native/SQL owner. Every call checks the actual
/// current instance/version, selected returned ordinary or migration bootstrap, same
/// request, SQL scope/connection/resources and continuing participant/recovery receipts.
/// A normal return, matching object, enum, pending Task or boolean is no authority.
/// Ended cold readers must never be reverified or revived here. Migration must have
/// independently returned before a MigratedCurrent result is supplied; this port does
/// not execute it or create its full Task. Final return and all-writer/native duties
/// remain outside this consumer. No permissive fallback implementation is provided.
/// </remarks>
public interface IOriginalContinuingDatabaseAuthority
{
    void RequireOriginalCapturedRegistration(
        ILocalDataOperationCoordinator sameOriginalDataOperations,
        IOriginalLocalInstanceCapture sameInstance, IOriginalColdStartupCapture sameCold,
        Task<IOriginalBaselineCapture> sameCaptureTask, IOriginalBaselineCapture sameHistoricalCapture,
        ISecureStorageService sameStorage, IProcessProfileLease sameLease,
        object sameContinuationOperation, Task sameContinuationFullTask,
        OriginalDatabaseBootstrapReturnKind actualReturnedBootstrap,
        OriginalCapturedDatabaseKeyMode actualKeyMode, string? actualExistingReadOnlyOwnerKey);

    void RequireOriginalStartupSql(IOriginalRequestCapture sameRequest,
        object sameSqlOwner, DbConnection sameConnection);
    /// <summary>Checks genuine selected SQL/open authority before Open and actual loan authority afterward.</summary>
    /// <remarks>The pre-open call is not an open-loan receipt. Both uses require the
    /// actual returned bootstrap/current request/resource phase; neither is a default approval.</remarks>
    void RequireOriginalReadySql(IOriginalRequestCapture sameRequest,
        object sameSqlOwner, DbConnection sameConnection);
    void RequireOriginalRecoveryPreparation(IOriginalRequestCapture sameRequest,
        object sameSqlOwner, DbConnection sameConnection);
    void RequireOriginalEnteredRecovery(IOriginalRequestCapture sameRequest,
        long actualEnteredReplacementGeneration, object sameSqlOwner, DbConnection sameConnection);
}
