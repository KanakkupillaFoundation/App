using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Startup;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Dependency-free scoped correspondence and failure receipts, not an admission engine.</summary>
public sealed class OriginalDatabaseOperationScope : IOriginalDatabaseOperationScope
{
    private IOriginalLocalDataOperation? _operation;
    private OriginalDatabaseScopeDisposalReceipt? _disposalReceipt;
    private int _bindingClaimed, _bound;
    private Exception? _bodyFailure;
    private long _sequence;
    private readonly UnsafeFailureReceipt _open = new("Open");
    private readonly UnsafeFailureReceipt _handle = new("HandleRead");
    private readonly UnsafeFailureReceipt _borrower = new("BorrowerReturn");
    private readonly UnsafeFailureReceipt _dispose = new("ScopeDispose");

    public OriginalDatabaseOperationScope()
        => ActualUnsafeFailures = Array.AsReadOnly(new[] { _open, _handle, _borrower, _dispose });

    public Exception? ActualBodyFailure => _bodyFailure;
    public long? ActualBodyFailureOrder { get; private set; }
    public IReadOnlyList<UnsafeFailureReceipt> ActualUnsafeFailures { get; }
    internal bool HasBoundOriginalOperation => Volatile.Read(ref _bound) == 1;

    public void BindOriginalOperationOnce(IOriginalLocalDataOperation sameIssuedOperation,
        OriginalDatabaseScopeDisposalReceipt sameDisposalReceipt)
    {
        ArgumentNullException.ThrowIfNull(sameIssuedOperation);
        ArgumentNullException.ThrowIfNull(sameDisposalReceipt);
        if (!sameDisposalReceipt.ScopeCreateReturned || sameDisposalReceipt.ActualScopeProvider is null)
            throw new InvalidOperationException("The actual original scope creation was not received.");
        if (Interlocked.CompareExchange(ref _bindingClaimed, 1, 0) != 0)
            throw new InvalidOperationException("The original DI scope operation was already bound.");
        _disposalReceipt = sameDisposalReceipt;
        _operation = sameIssuedOperation;
        Volatile.Write(ref _bound, 1);
    }

    internal void RequireOriginalBinding(ILocalDataOperationCoordinator coordinator,
        IServiceProvider actualScopeProvider)
    {
        if (coordinator is IOriginalLocalDataOperationCoordinator original
            && original.HasOriginalOperationSource
            && (!HasBoundOriginalOperation || _operation is null || _disposalReceipt is null
                || !ReferenceEquals(_disposalReceipt.ActualScopeProvider, actualScopeProvider)))
            throw new InvalidOperationException("Bind the same original DI scope operation before resolving database owners.");
        // Configuration/binding correspondence only. Existing native/SQL policies remain mandatory.
    }

    internal void RequireSameOwnerReceiver(OriginalDatabaseOperationScope? contextReceiver)
    {
        if (!ReferenceEquals(this, contextReceiver))
            throw new InvalidOperationException("The database borrower and EF owner have different original scope receivers.");
    }

    public void RecordOriginalBodyFailure(Exception actualFailure)
    {
        ArgumentNullException.ThrowIfNull(actualFailure);
        if (Interlocked.CompareExchange(ref _bodyFailure, actualFailure, null) is null)
            ActualBodyFailureOrder = Interlocked.Increment(ref _sequence);
        if (_disposalReceipt is { } receipt)
        {
            receipt.BodyFailure ??= actualFailure;
            receipt.RawFirst ??= actualFailure;
        }
        // A domain, cancellation or admission failure is not automatically unsafe.
    }

    internal void ReportOriginalOperationFailure(OriginalSqlOperationOutcome actualOperation)
    {
        var actualFailure = actualOperation.OriginalFailure
            ?? throw new InvalidOperationException("The original SQL failure was not received.");
        var receipt = actualOperation.Kind switch
        {
            OriginalSqlOperationKind.Open => _open,
            OriginalSqlOperationKind.HandleRead => _handle,
            OriginalSqlOperationKind.BorrowerReturn => _borrower,
            _ => throw new InvalidOperationException("This is not a selected original unsafe phase.")
        };
        ReportUnsafe(receipt, actualFailure, actualOperation);
    }

    public void ReportOriginalScopeDisposeFailure(Exception actualFailure)
    {
        ArgumentNullException.ThrowIfNull(actualFailure);
        if (_disposalReceipt is { } receipt)
            receipt.DisposeFailure ??= actualFailure;
        // The actual caller reports its failed DisposeAsync call. This is not a
        // retrospectively entered SQL outcome or a successful physical-close claim.
        ReportUnsafe(_dispose, actualFailure, null);
    }

    private void ReportUnsafe(UnsafeFailureReceipt receipt, Exception actualFailure,
        OriginalSqlOperationOutcome? actualOperation)
    {
        receipt.Receive(actualFailure, actualOperation, Interlocked.Increment(ref _sequence));
        if (_disposalReceipt is { } disposal)
            disposal.RawFirst ??= actualFailure;
        var operation = Volatile.Read(ref _operation);
        if (operation is null) return; // Legacy unbound path acquires no new authority.
        try { operation.HoldOriginalFailure(actualFailure); }
        catch (Exception actualReportFailure)
        {
            receipt.ReceiveReportFailure(actualReportFailure, Interlocked.Increment(ref _sequence));
            if (_disposalReceipt is { } disposalReceipt)
                disposalReceipt.ReportFailure ??= actualReportFailure;
            // Keep the original SQL/cleanup failure to rethrow. The exact selected
            // ticket/common receiver retains its own raw reporting failure as well.
        }
    }

    /// <summary>Observed errors only, in source order; no success or native-return inference.</summary>
    public sealed class UnsafeFailureReceipt(string phase)
    {
        public string Phase { get; } = phase;
        public Exception? OriginalFailure { get; private set; }
        public OriginalSqlOperationOutcome? ActualOperation { get; private set; }
        public long? OriginalFailureOrder { get; private set; }
        public Exception? ReportFailure { get; private set; }
        public long? ReportFailureOrder { get; private set; }

        internal void Receive(Exception actualFailure, OriginalSqlOperationOutcome? actualOperation, long order)
        {
            if (OriginalFailure is not null) return;
            OriginalFailure = actualFailure;
            ActualOperation = actualOperation;
            OriginalFailureOrder = order;
        }

        internal void ReceiveReportFailure(Exception actualFailure, long order)
        {
            if (ReportFailure is not null) return;
            ReportFailure = actualFailure;
            ReportFailureOrder = order;
        }
    }
}
