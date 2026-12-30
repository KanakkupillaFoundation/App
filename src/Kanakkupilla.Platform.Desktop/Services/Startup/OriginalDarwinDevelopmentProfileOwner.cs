using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Platform.Desktop.Services.MacOS;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Exclusive managed inputs for one existing Development profile, not native authority.</summary>
/// <remarks>
/// No pre-cold product mutation callback is admitted. The new coordinator is bound closed
/// before it is published to source callbacks. This establishes only this owner's empty
/// cold DB-writer roster; it is not a census of all processes, native resources or providers.
/// Real common capture/readonly/bootstrap and SQLCipher initialization remain required.
/// </remarks>
internal sealed class OriginalDarwinDevelopmentProfileOwner : IOriginalLocalDataOperationSource
{
    // One unentered capacity slot is settled by the common registry's real unused-slot path.
    // It is never populated with Main, an observer, a completed Task or a fake writer.
    public const int MaximumColdWriterSlots = 1;
    public const int MaximumColdErrors = 16;
    private readonly OriginalDarwinExistingStartup _root;
    private readonly OriginalSynchronousLoopProducer _loop;
    private readonly Task<int> _loopFullTask;
    private readonly DesktopStorageNames _names;
    private readonly ISecureStorageService _provider;
    private readonly OriginalMacKeychainProviderGate.Borrow _providerGate;
    private LocalDataOperationCoordinator? _coordinator;
    private SemaphoreSlim? _profileWriterGate;
    private CooperatingProfileWriterRegistry? _writers;
    private DarwinColdProfileConstruction? _construction;
    private OriginalDarwinContinuingDataOperations? _source;
    private Task<IOriginalBaselineCapture>? _captureTask;
    private Task? _actualCloseTask, _firstActualCloseTask, _actualReturnTask, _actualLifecycleTask;
    private readonly object _failureGate = new(), _closeResultGate = new();
    private Exception? _first, _overflow;
    private readonly Exception?[] _later = new Exception?[MaximumColdErrors];
    private int _laterCount;
    private int _initializeClaimed, _initialized, _configureClaimed, _configurationReturned;
    private int _openClaimed, _openReturned, _returnClaimed, _writerGateDisposeEntered;

    internal OriginalDarwinDevelopmentProfileOwner(OriginalDarwinExistingStartup actualRoot,
        OriginalSynchronousLoopProducer actualLoop, DesktopStorageNames sameNames,
        ISecureStorageService sameRawProvider, OriginalMacKeychainProviderGate.Borrow sameProviderGate)
    {
        _root = actualRoot; _loop = actualLoop; _names = sameNames;
        _provider = sameRawProvider; _providerGate = sameProviderGate;
        _loopFullTask = actualLoop.FullTask; // Exact original, not a startup/proxy Task.
    }

    internal void InitializeOnce(OriginalDarwinExistingStartup sameRoot)
    {
        try
        {
            RequireRoot(sameRoot);
            if (Interlocked.Exchange(ref _initializeClaimed, 1) != 0)
                throw new InvalidOperationException("The Development input owner was already initialized.");
            RequireRawManagedInputs();
            _coordinator = new LocalDataOperationCoordinator();
            // The source identity getter below is inert. Legacy ct-only entry now refuses,
            // and issued entry remains closed until the actual common source is opened.
            _coordinator.BindOriginalOperationSourceOnce(this);
            _profileWriterGate = new SemaphoreSlim(1, 1);
            if (ReferenceEquals(_profileWriterGate, _providerGate.OriginalGate))
                throw new InvalidOperationException("Provider and profile-writer gates must differ.");
            _writers = new CooperatingProfileWriterRegistry(_profileWriterGate,
                MaximumColdWriterSlots, MaximumColdErrors);
            Volatile.Write(ref _initialized, 1);
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    public OriginalSynchronousLoopProducer OriginalLoop => _loop;
    public Task<int> OriginalLoopFullTask => _loopFullTask;
    public DesktopStorageNames Names => _names;
    public ISecureStorageService OriginalProvider => _provider;
    public OriginalMacKeychainProviderGate.Borrow OriginalProviderGateBorrow => _providerGate;
    public LocalDataOperationCoordinator OriginalDataOperations
        => Volatile.Read(ref _initialized) == 1 && _coordinator is { } coordinator
            ? coordinator : throw new InvalidOperationException("The original coordinator is not published.");
    object IOriginalLocalDataOperationSource.OriginalCoordinator
        => _coordinator ?? throw new InvalidOperationException("The original coordinator was not received.");

    /// <summary>Managed liveness/alias checks only; not native, SQL, privacy or current-access permission.</summary>
    public void RequireOriginalManagedInputs()
    {
        if (Volatile.Read(ref _initialized) != 1)
            throw new InvalidOperationException("The Development inputs are not initialized.");
        RequireRawManagedInputs();
    }

    // Only this actual retained startup root can borrow the registry. It is not exposed
    // to source callbacks, so this selected branch has no pre-cold writer entry surface.
    internal CooperatingProfileWriterRegistry BorrowOriginalWritersForConstruction(
        OriginalDarwinExistingStartup sameRoot)
    {
        RequireRoot(sameRoot); RequireOriginalManagedInputs();
        return _writers ?? throw new InvalidOperationException("The original writer registry was not received.");
    }

    internal void ConfigureOriginalSourceOnce(OriginalDarwinExistingStartup sameRoot,
        DarwinColdProfileConstruction sameConstruction, OriginalDarwinContinuingDataOperations actualSource,
        int maximumPendingOperations)
    {
        try
        {
            RequireRoot(sameRoot); RequireOriginalManagedInputs();
            if (Interlocked.Exchange(ref _configureClaimed, 1) != 0)
                throw new InvalidOperationException("The original continuing source was already selected.");
            _construction = sameConstruction; _source = actualSource; // Retain before configuration call.
            ArgumentNullException.ThrowIfNull(sameConstruction);
            ArgumentNullException.ThrowIfNull(actualSource);
            actualSource.ConfigureBeforeConstructOnce(maximumPendingOperations, this);
            Volatile.Write(ref _configurationReturned, 1);
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    internal void RequireOriginalSourceConfiguration(OriginalDarwinContinuingDataOperations sameSource,
        LocalDataOperationCoordinator sameCoordinator)
    {
        RequireOriginalManagedInputs();
        if (Volatile.Read(ref _configureClaimed) != 1 || Volatile.Read(ref _configurationReturned) != 0
            || !ReferenceEquals(_source, sameSource) || !ReferenceEquals(_coordinator, sameCoordinator))
            throw new InvalidOperationException("The actual original source/coordinator configuration differs.");
    }

    internal void OpenOriginalSourceOnce(OriginalDarwinExistingStartup sameRoot,
        Task<IOriginalBaselineCapture> sameCaptureTask)
    {
        try
        {
            RequireRoot(sameRoot); RequireOriginalManagedInputs();
            if (Volatile.Read(ref _configurationReturned) != 1 || Interlocked.Exchange(ref _openClaimed, 1) != 0)
                throw new InvalidOperationException("The original source cannot be opened now.");
            _captureTask = sameCaptureTask; // Exact original producer before actual common open.
            ArgumentNullException.ThrowIfNull(sameCaptureTask);
            (_source ?? throw new InvalidOperationException("The configured source is missing."))
                .OpenOnce(_captureTask ?? throw new InvalidOperationException("The actual capture Task was not retained."));
            Volatile.Write(ref _openReturned, 1);
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    bool IOriginalLocalDataOperationSource.TryReserveOriginalOperation(object sameCoordinator,
        object exactOperation, out IOriginalLocalDataOperation? issued)
        => RequireOpenSource(sameCoordinator).TryReserveOriginalOperation(sameCoordinator, exactOperation, out issued);

    ValueTask<IAsyncDisposable> IOriginalLocalDataOperationSource.EnterOriginalOperationScopeAsync(
        object sameCoordinator, IOriginalLocalDataOperation issued, CancellationToken ct)
        => RequireOpenSource(sameCoordinator).EnterOriginalOperationScopeAsync(sameCoordinator, issued, ct);

    Task IOriginalLocalDataOperationSource.CloseOriginalOperationAdmissionOnceAsync(object sameCoordinator)
    {
        try
        {
            // Reenter the real common method on EVERY close, preserving ancestry checks.
            var actual = RequireOpenSource(sameCoordinator).CloseOriginalOperationAdmissionOnceAsync(sameCoordinator);
            bool invalid;
            lock (_closeResultGate)
            {
                _actualCloseTask = actual; // Raw actual handback before classification.
                var first = _firstActualCloseTask;
                if (first is null && actual is not null) _firstActualCloseTask = actual;
                invalid = actual is null || first is not null && !ReferenceEquals(first, actual);
            }
            if (invalid)
                throw new InvalidOperationException("The actual common drain Task changed or was not received.");
            return actual!; // Same actual non-null handback; invalid/null branch threw above.
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    /// <summary>Called only by the original root after its actual common/final-context joins.</summary>
    /// <remarks>Task state alone supplies no physical settlement; the caller is the existing
    /// original ReturnAfterOriginalLoopOnce boundary after common Return/lifecycle and its
    /// genuine final-context check. Failure leaves this owner and its borrowed inputs retained.</remarks>
    internal void CompleteOriginalOwnerReturnOnce(OriginalDarwinExistingStartup sameRoot,
        DarwinColdProfileConstruction sameConstruction, Task actualReturnTask, Task actualLifecycleTask)
    {
        try
        {
            RequireRoot(sameRoot);
            _actualReturnTask = actualReturnTask; _actualLifecycleTask = actualLifecycleTask;
            if (Interlocked.Exchange(ref _returnClaimed, 1) != 0 || HasOriginalFailure
                || !ReferenceEquals(_construction, sameConstruction) || Volatile.Read(ref _openReturned) != 1
                || _loop.RunIsActive || !_loop.RunBodyStopped || !_loopFullTask.IsCompletedSuccessfully
                || _actualCloseTask?.IsCompletedSuccessfully != true
                || !ReferenceEquals(_firstActualCloseTask, _actualCloseTask)
                || _captureTask?.IsCompletedSuccessfully != true
                || _actualReturnTask?.IsCompletedSuccessfully != true || _actualLifecycleTask?.IsCompletedSuccessfully != true
                || !ReferenceEquals(_actualLifecycleTask, sameConstruction.OriginalLifecycleFullTask))
                throw new InvalidOperationException("The original Development owner return remains held.");
            if (Interlocked.Exchange(ref _writerGateDisposeEntered, 1) != 0)
                throw new InvalidOperationException("The original writer gate return was already attempted.");
            (_profileWriterGate ?? throw new InvalidOperationException("The actual writer gate is missing.")).Dispose();
            // Raw provider/physical provider gate are borrowed and never disposed here.
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    private OriginalDarwinContinuingDataOperations RequireOpenSource(object sameCoordinator)
    {
        if (!ReferenceEquals(sameCoordinator, _coordinator) || Volatile.Read(ref _openReturned) != 1)
            throw new InvalidOperationException("The exact original Development coordinator is still closed.");
        return _source ?? throw new InvalidOperationException("The original common source is missing.");
    }

    private void RequireRawManagedInputs()
    {
        if (_names is null || _names.ExpectedRole != LocalInstanceRole.Development || _names.LegacyStoragePath is not null
            || _provider is not MacOsKeychainSecureStorageService || _providerGate is null
            || !_loop.RunIsActive || _loop.LoopCallStopped || _loopFullTask.IsCompleted
            || !ReferenceEquals(_loop.FullTask, _loopFullTask))
            throw new InvalidOperationException("The original existing Development managed inputs differ.");
        _providerGate.RequireOriginalProvider(_provider); // Identity only; acquires no native use.
    }
    private void RequireRoot(OriginalDarwinExistingStartup sameRoot)
    {
        if (_root is null || !ReferenceEquals(sameRoot, _root))
            throw new InvalidOperationException("The original startup owner differs.");
    }
    private bool HasOriginalFailure { get { lock (_failureGate) return _first is not null || _overflow is not null; } }
    private void Remember(Exception actual)
    {
        // Fixed storage: failure retention never allocates a diagnostic list or replaces raw E.
        lock (_failureGate)
        {
            if (_first is null) { _first = actual; return; }
            if (ReferenceEquals(actual, _first)) return;
            for (var i = 0; i < _laterCount; i++)
                if (ReferenceEquals(actual, _later[i])) return;
            if (_laterCount < _later.Length) _later[_laterCount++] = actual;
            else _overflow ??= actual;
        }
    }
}
