namespace Kanakkupilla.Application.Interfaces;

/// <summary>One actual DI scope's explicit original-operation and failure correspondence.</summary>
/// <remarks>
/// Resolve and bind before any database owner or service. This records no admission,
/// SQL permission, success, physical return or task-retirement certificate.
/// </remarks>
public interface IOriginalDatabaseOperationScope
{
    void BindOriginalOperationOnce(IOriginalLocalDataOperation sameIssuedOperation,
        OriginalDatabaseScopeDisposalReceipt sameDisposalReceipt);

    /// <summary>Retain the original body failure before cleanup; this does not hold managed business failure.</summary>
    void RecordOriginalBodyFailure(Exception actualFailure);

    /// <summary>Report failure of the actual DI disposal call, before Work or step diagnostics.</summary>
    void ReportOriginalScopeDisposeFailure(Exception actualFailure);
}
