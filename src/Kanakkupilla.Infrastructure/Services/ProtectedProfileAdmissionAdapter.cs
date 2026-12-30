using System.Runtime.ExceptionServices;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Forwards Kanakkupilla's <see cref="IProtectedDatabaseProfileAdmission"/> contract onto
/// Framework's compiled <see cref="ProtectedProfileAdmission{TProtectedProvider}"/> and native
/// backends while preserving single-shot instance, lease, cold-baseline, provider, and
/// retirement invariants.
/// </summary>
public sealed class ProtectedProfileAdmissionAdapter
    : IProtectedDatabaseProfileAdmission, IProfileLeaseFrameUseBinding, IDisposable
{
    public const string DatabaseLockLeaf = "kanakkupilla.db.profile.lock";

    public static readonly IReadOnlyList<string> DatabaseDataLeaves =
    [
        "kanakkupilla.db",
        "kanakkupilla.db-wal",
        "kanakkupilla.db-shm"
    ];

    private readonly ProtectedProfileAdmission<ISecureStorageService> _inner;
    private readonly object _gate = new();

    private AdapterInstanceCapture? _capturedInstance;
    private AdapterColdStartupCapture? _capturedCold;
    private AdapterBaselineCapture? _capturedBaseline;

    private bool _providerCaptureClaimed;
    private bool _providerCaptureFailed;
    private bool _providerBindingInProgress;
    private bool _providerBoundToInner;
    private ISecureStorageService? _pendingInertStorage;
    private Exception? _firstProviderFailure;

    public ProtectedProfileAdmissionAdapter(ProtectedProfileAdmission<ISecureStorageService> inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public CanonicalLocalInstanceRoleBinding RoleBinding => _inner.RoleBinding;

    public IOriginalLocalInstanceCapture CaptureSelectedInstance()
    {
        var innerInstance = _inner.CaptureSelectedInstance()
            ?? throw new InvalidOperationException("The selected local instance is unavailable.");
        var wrapped = new AdapterInstanceCapture(this, innerInstance);
        lock (_gate)
        {
            _capturedInstance = wrapped;
        }
        return wrapped;
    }

    public IOriginalProfileLeaseFrameUse BeginOriginalLeaseUse(object originalLeaseFrame, object originalLeaseGate)
    {
        var innerFrameUse = _inner.BeginOriginalLeaseUse(originalLeaseFrame, originalLeaseGate);
        return new AdapterLeaseFrameUse(this, innerFrameUse);
    }

    public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string absolutePersistentLockPath)
        => _inner.AcquireAdmittedOwner(absolutePersistentLockPath);

    public ISecureStorageService CaptureOriginalProtectedStorage(
        IOriginalLocalInstanceCapture originalInstance,
        IOriginalColdStartupCapture originalCold,
        Func<ISecureStorageService> createInertOriginalProvider)
    {
        ArgumentNullException.ThrowIfNull(originalInstance);
        ArgumentNullException.ThrowIfNull(originalCold);
        ArgumentNullException.ThrowIfNull(createInertOriginalProvider);

        AdapterInstanceCapture adapterInstance;
        lock (_gate)
        {
            if (originalInstance is not AdapterInstanceCapture typedInstance ||
                !ReferenceEquals(_capturedInstance, typedInstance))
            {
                throw new InvalidOperationException("The supplied local instance capture does not belong to this admission.");
            }

            if (originalCold is not AdapterColdStartupCapture typedCold ||
                !ReferenceEquals(_capturedCold, typedCold))
            {
                throw new InvalidOperationException("Cold startup capture does not belong to this admission.");
            }

            if (_providerCaptureClaimed || _providerCaptureFailed)
            {
                if (_firstProviderFailure is not null)
                    ExceptionDispatchInfo.Capture(_firstProviderFailure).Throw();
                throw new InvalidOperationException("Protected storage capture may only be invoked once.");
            }

            _providerCaptureClaimed = true;
            adapterInstance = typedInstance;
        }

        try
        {
            _inner.VerifyCurrentProfileAccess(adapterInstance.Inner);

            var inert = createInertOriginalProvider()
                ?? throw new InvalidOperationException("The protected storage factory returned null.");

            _inner.VerifyCurrentProfileAccess(adapterInstance.Inner);

            lock (_gate)
            {
                _pendingInertStorage = inert;
            }

            return inert;
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _providerCaptureFailed = true;
                _firstProviderFailure ??= ex;
            }
            throw;
        }
    }

    public void VerifyOriginalProtectedStorage(
        IOriginalLocalInstanceCapture originalInstance,
        IOriginalColdStartupCapture originalCold,
        IOriginalBaselineCapture originalBaseline,
        ISecureStorageService originalStorage)
    {
        ArgumentNullException.ThrowIfNull(originalInstance);
        ArgumentNullException.ThrowIfNull(originalCold);
        ArgumentNullException.ThrowIfNull(originalBaseline);
        ArgumentNullException.ThrowIfNull(originalStorage);

        AdapterInstanceCapture adapterInstance;
        AdapterColdStartupCapture adapterCold;
        AdapterBaselineCapture adapterBaseline;
        ISecureStorageService pending;
        bool shouldBindToInner;

        lock (_gate)
        {
            if (originalInstance is not AdapterInstanceCapture typedInstance ||
                !ReferenceEquals(_capturedInstance, typedInstance))
            {
                throw new InvalidOperationException("The supplied local instance capture does not belong to this admission.");
            }

            if (originalCold is not AdapterColdStartupCapture typedCold ||
                !ReferenceEquals(_capturedCold, typedCold))
            {
                throw new InvalidOperationException("Cold startup capture does not belong to this admission.");
            }

            if (originalBaseline is not AdapterBaselineCapture typedBaseline ||
                !ReferenceEquals(_capturedBaseline, typedBaseline))
            {
                throw new InvalidOperationException("Baseline capture does not belong to this active admission.");
            }

            if (_providerCaptureFailed || _firstProviderFailure is not null)
            {
                if (_firstProviderFailure is not null)
                    ExceptionDispatchInfo.Capture(_firstProviderFailure).Throw();
                throw new InvalidOperationException("Protected storage capture failed.");
            }

            if (_pendingInertStorage is null || !ReferenceEquals(_pendingInertStorage, originalStorage))
            {
                throw new InvalidOperationException("Protected storage reference does not match the captured original provider.");
            }

            if (_providerBindingInProgress)
            {
                throw new InvalidOperationException("Protected storage binding is already in progress.");
            }

            adapterInstance = typedInstance;
            adapterCold = typedCold;
            adapterBaseline = typedBaseline;
            pending = _pendingInertStorage;
            shouldBindToInner = !_providerBoundToInner;
            if (shouldBindToInner)
                _providerBindingInProgress = true;
        }

        if (shouldBindToInner)
        {
            try
            {
                var bound = _inner.CaptureOriginalProtectedProvider(
                    adapterInstance.Inner,
                    adapterCold.Inner,
                    () => pending);
                if (!ReferenceEquals(bound, originalStorage))
                {
                    throw new InvalidOperationException("Protected provider binding returned a mismatched reference.");
                }

                lock (_gate)
                {
                    _providerBoundToInner = true;
                    _providerBindingInProgress = false;
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _providerCaptureFailed = true;
                    _firstProviderFailure ??= ex;
                    _providerBindingInProgress = false;
                }
                throw;
            }
        }

        _inner.VerifyOriginalProtectedProvider(
            adapterInstance.Inner,
            adapterCold.Inner,
            adapterBaseline.Inner,
            originalStorage);
    }

    public void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance)
    {
        ArgumentNullException.ThrowIfNull(originalInstance);

        AdapterInstanceCapture adapterInstance;
        lock (_gate)
        {
            if (originalInstance is not AdapterInstanceCapture typedInstance ||
                !ReferenceEquals(_capturedInstance, typedInstance))
            {
                throw new InvalidOperationException("The supplied local instance capture does not belong to this admission.");
            }

            adapterInstance = typedInstance;
        }

        _inner.VerifyCurrentProfileAccess(adapterInstance.Inner);
    }

    public void Dispose() => _inner.Dispose();

    private void RecordColdCapture(AdapterColdStartupCapture cold)
    {
        lock (_gate)
        {
            _capturedCold = cold;
        }
    }

    private void RecordBaselineCapture(AdapterBaselineCapture baseline)
    {
        lock (_gate)
        {
            _capturedBaseline = baseline;
        }
    }

    private sealed class AdapterInstanceCapture(
        ProtectedProfileAdmissionAdapter owner,
        IOriginalLocalInstanceCapture inner) : IOriginalLocalInstanceCapture
    {
        internal IOriginalLocalInstanceCapture Inner { get; } = inner;

        public LocalInstanceRole Role => Inner.Role;

        public IOriginalColdStartupCapture CaptureOriginalColdStartup()
        {
            var innerCold = Inner.CaptureOriginalColdStartup()
                ?? throw new InvalidOperationException("The original cold startup owner is unavailable.");
            var wrapped = new AdapterColdStartupCapture(owner, innerCold);
            owner.RecordColdCapture(wrapped);
            return wrapped;
        }
    }

    private sealed class AdapterColdStartupCapture(
        ProtectedProfileAdmissionAdapter owner,
        IOriginalColdStartupCapture inner) : IOriginalColdStartupCapture
    {
        internal IOriginalColdStartupCapture Inner { get; } = inner;

        public StartupDisposition ObserveStartupDisposition() => Inner.ObserveStartupDisposition();

        public Task<IOriginalBaselineCapture> CaptureColdExistingBaselineAsync()
        {
            var innerTask = Inner.CaptureColdExistingBaselineAsync()
                ?? throw new InvalidOperationException("The original baseline producer is unavailable.");
            if (innerTask.IsCompletedSuccessfully)
            {
                var wrapped = new AdapterBaselineCapture(innerTask.GetAwaiter().GetResult());
                owner.RecordBaselineCapture(wrapped);
                return Task.FromResult<IOriginalBaselineCapture>(wrapped);
            }

            return AwaitBaselineAsync(innerTask);
        }

        private async Task<IOriginalBaselineCapture> AwaitBaselineAsync(Task<IOriginalBaselineCapture> innerTask)
        {
            var innerBaseline = await innerTask.ConfigureAwait(false)
                ?? throw new InvalidOperationException("The original baseline is unavailable.");
            var wrapped = new AdapterBaselineCapture(innerBaseline);
            owner.RecordBaselineCapture(wrapped);
            return wrapped;
        }
    }

    private sealed class AdapterBaselineCapture(IOriginalBaselineCapture inner) : IOriginalBaselineCapture
    {
        internal IOriginalBaselineCapture Inner { get; } = inner;

        public void VerifyBeforeMigratoryOpen() => Inner.VerifyBeforeMigratoryOpen();
    }

    private sealed class AdapterLeaseFrameUse(
        ProtectedProfileAdmissionAdapter owner,
        IOriginalProfileLeaseFrameUse inner) : IOriginalProfileLeaseFrameUse
    {
        public void HoldOriginalFailure(Exception actualError)
            => inner.HoldOriginalFailure(actualError);

        public void CompleteOriginalRelease(
            Action verifyOriginalLeaseProducer,
            Action notifyOriginalLeaseWaiters,
            Action publishOriginalLeaseCompletion)
        {
            inner.CompleteOriginalRelease(
                verifyOriginalLeaseProducer,
                notifyOriginalLeaseWaiters,
                publishOriginalLeaseCompletion);

            // Retire the native backend only AFTER CompleteOriginalRelease returns so
            // DarwinFrameLifetime.PublishCompletionUnderGate has decremented _active to 0.
            owner.Dispose();
        }
    }
}
