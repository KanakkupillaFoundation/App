namespace Kanakkupilla.Application.Interfaces;

/// <summary>Plain observations retained by the genuine outer producer before scope creation.</summary>
/// <remarks>
/// The exact enrolled producer captures this object even if no scoped reporter returns.
/// Store the actual DisposeAsync ValueTask before awaiting it once. Copies are observation
/// aliases only: never AsTask, await again, or infer native-safe cleanup/retirement from flags.
/// </remarks>
public sealed class OriginalDatabaseScopeDisposalReceipt
{
    public IServiceProvider? ActualScopeProvider;
    public bool ScopeCreateEntered;
    public bool ScopeCreateReturned;
    public bool DisposeEntered;
    public ValueTask? ActualDisposeValueTask;
    public bool DisposeValueTaskReturned;
    public bool ManagedAwaitReturned;
    public Exception? RawFirst;
    public Exception? ScopeCreateFailure;
    public Exception? BodyFailure;
    public Exception? DisposeFailure;
    public Exception? ReportFailure;
}
