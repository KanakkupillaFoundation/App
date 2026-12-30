namespace Kanakkupilla.Application.Interfaces;

/// <summary>An explicit original-operation receiver issued by the selected common source.</summary>
/// <remarks>
/// This portable shape supplies no admission or native authority by itself. The Desktop
/// adapter retains the exact common ticket and delegates its actual task/error/proof
/// receivers without wrapping the business Task or synthesizing a completed outcome.
/// </remarks>
public interface IOriginalLocalDataOperation
{
    object OriginalOperation { get; }
    Task? ActualBusinessTask { get; }

    /// <summary>Invoke the genuine original producer once and return its exact Task.</summary>
    /// <remarks>
    /// A returned binding failure is separate from the Task's outcome. A synchronous
    /// throw or null after common entry remains held; neither may become a fake Task
    /// or a successful no-entry abort, including an AppWork cancellation-prefix race.
    /// </remarks>
    TTask? InvokeOnce<TTask>(Func<TTask?> originalProducer, out Exception? bindingFailure)
        where TTask : Task;

    /// <summary>Receive the actual completed Invoke handback, before awaiting its Main.</summary>
    void ReceiveOriginalInvokeReturn(Task? sameBusinessTask, Exception? sameBindingFailure);

    /// <summary>Retain only the exact common proof of a genuinely never-entered invocation.</summary>
    /// <remarks>The opaque receiver is not a Form, cleanup, business ACK or native-return certificate.</remarks>
    bool TryAbortBeforeInvoke(out object? actualCommonNoEntryProof);

    /// <summary>Report actual unsafe/unknown source, SQL, native or cleanup failure before diagnostics.</summary>
    void HoldOriginalFailure(Exception actualError);
}

/// <summary>The selected source bridge to the same original common queued owner.</summary>
/// <remarks>
/// The root installs the genuine implementation before graph sealing or legacy entry.
/// It must authenticate the same coordinator and its own actual issued ticket, not an
/// interface, matching name, token or boolean. No Desktop dependency crosses this port.
/// </remarks>
public interface IOriginalLocalDataOperationSource
{
    object OriginalCoordinator { get; }

    bool TryReserveOriginalOperation(object sameOriginalCoordinator, object exactOriginalOperation,
        out IOriginalLocalDataOperation? issued);

    /// <summary>Delegate the exact common scope; cancellation governs its wait only.</summary>
    ValueTask<IAsyncDisposable> EnterOriginalOperationScopeAsync(object sameOriginalCoordinator,
        IOriginalLocalDataOperation sameIssuedOperation, CancellationToken ct = default);

    /// <summary>Return the actual common cutoff/drain obligation to an independent outer caller.</summary>
    Task CloseOriginalOperationAdmissionOnceAsync(object sameOriginalCoordinator);
}

/// <summary>Optional explicit operation path; the ordinary unbound coordinator remains separate.</summary>
public interface IOriginalLocalDataOperationCoordinator : ILocalDataOperationCoordinator
{
    /// <summary>Configuration presence only; not an open/current/native eligibility result.</summary>
    bool HasOriginalOperationSource { get; }

    bool TryReserveOriginalOperation(object exactOriginalOperation, out IOriginalLocalDataOperation? issued);

    /// <summary>Use the same issued operation; nested services must not acquire another turn.</summary>
    ValueTask<IAsyncDisposable> EnterAsync(IOriginalLocalDataOperation sameIssuedOperation,
        CancellationToken ct = default);

    Task CloseOriginalOperationAdmissionOnceAsync();
}
