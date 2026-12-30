using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Actual provider-owned serialization and physical exclusion; no native admission.</summary>
/// <remarks>The provider retains this IDisposable semaphore for its full retained lifetime.
/// No AvailableWaitHandle is used. Do not dispose it while any original frame/provider
/// operation borrows it. The common Frame owns its own physical acquire/return protocol;
/// its direct native bridge calls never reenter the raw provider under this same gate.</remarks>
internal sealed class OriginalMacKeychainProviderGate(object actualProvider)
{
    private readonly object _provider = actualProvider ?? throw new ArgumentNullException(nameof(actualProvider));
    private readonly object _ordinaryCalls = new();
    private readonly SemaphoreSlim _physical = new(1, 1);
    private Borrow? _borrow;

    public T RunSynchronousCall<T>(object sameProvider, Func<T> actualNativeBody)
    {
        ArgumentNullException.ThrowIfNull(actualNativeBody);
        RequireProvider(sameProvider);
        // Preserve ordinary raw-call serialization. Only a common-held physical
        // interval refuses; never synchronously wait/reenter that maintenance gate.
        lock (_ordinaryCalls)
        {
            if (!_physical.Wait(0))
                throw new ProtectedStorageUnavailableException(
                    "Protected storage is held by its original maintenance operation.",
                    new InvalidOperationException("The same physical provider gate is already held."));
            Exception? first = null;
            try { return actualNativeBody(); }
            catch (Exception actual) { first = actual; throw; }
            finally
            {
                try { _physical.Release(); }
                catch (Exception cleanup) when (first is not null)
                { throw new AggregateException("Provider call and physical gate return failed.", first, cleanup); }
            }
        }
    }

    public Borrow CaptureOriginalBorrowOnce(object sameProvider)
    {
        RequireProvider(sameProvider);
        lock (_ordinaryCalls)
        {
            if (_borrow is not null) throw new InvalidOperationException("The original provider gate was already borrowed.");
            _borrow = new Borrow(this);
            return _borrow;
        }
    }

    private void RequireProvider(object sameProvider)
    {
        if (!ReferenceEquals(sameProvider, _provider))
            throw new InvalidOperationException("The original provider identity changed.");
    }

    internal sealed class Borrow(OriginalMacKeychainProviderGate owner)
    {
        public object OriginalProvider { get { RequireOriginalProvider(owner._provider); return owner._provider; } }
        public object OriginalGateOwner { get { RequireOriginalProvider(owner._provider); return owner; } }
        public object OriginalGateLoan { get { RequireOriginalProvider(owner._provider); return this; } }
        public SemaphoreSlim OriginalGate { get { RequireOriginalProvider(owner._provider); return owner._physical; } }
        public void RequireOriginalProvider(object sameProvider)
        {
            owner.RequireProvider(sameProvider);
            if (!ReferenceEquals(owner._borrow, this))
                throw new InvalidOperationException("The same actual provider gate borrow is required.");
        }
    }
}

/// <summary>Implemented only by the actual original provider; capture acquires no native use.</summary>
internal interface IOriginalDarwinProviderGateSource
{
    OriginalMacKeychainProviderGate.Borrow CaptureOriginalProviderGateOnce();
}
