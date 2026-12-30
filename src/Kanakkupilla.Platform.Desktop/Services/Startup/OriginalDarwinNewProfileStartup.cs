using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>
/// Consumed original root for verified first-use/new-profile construction, exclusive DB creation,
/// key-retention on partial DB/schema failure, and continuing startup handoff.
/// </summary>
internal sealed class OriginalDarwinNewProfileStartup
{
    private readonly OriginalSynchronousLoopProducer _loop;
    private readonly IOriginalDarwinNewProfileStartupSource? _source;
    private DesktopStorageNames? _storageNames;
    private string? _databasePath;
    private ILocalDataOperationCoordinator? _originalDataOperations;
    private ISecureStorageService? _originalStorage;
    private OriginalMacKeychainProviderGate.Borrow? _providerGateBorrow;
    private DarwinColdProfileConstructionOptions? _options;
    private CooperatingProfileWriterRegistry? _writers;
    private IDarwinColdProfileDomainPolicy? _domainPolicy;
    private IOriginalBaselineDiscoveryConsistencyScope? _noPriorScope;
    private DarwinOwnedNewProfilePlan? _plan;
    private IOriginalNewProfileSqlInputs? _newSqlInputs;
    private IOriginalNewProfileSqlScope? _newSqlScope;
    private OriginalBaselineStorageMember? _currentDataMember;
    private SqlCipherRuntime.OriginalDarwinImageBorrow? _imageBorrow;
    private DarwinColdProfileConstruction? _construction;
    private OriginalDarwinContinuingDataOperations? _continuingOperations;
    private Task<IOriginalBaselineCapture>? _captureTask;
    private IOriginalBaselineCapture? _capture;
    private object? _provider;
    private IProcessProfileLease? _lease;
    private IOriginalDarwinConfigurationWorkInputs? _configurationInputs;
    private OriginalDarwinProtectedConfigurationWork? _configurationWork;
    private IOriginalContinuingCompoundProviderOperation? _initializationChild;
    private object? _firstSqlFrame;
    private Task? _initializationTask;
    private object? _initializedCurrent;
    private IOriginalCapturedDatabaseStartup? _startup;
    private Task? _returnTask, _lifecycleTask;
    private Exception? _first;
    private readonly List<Exception> _later = [];
    private bool _registrationClaimed, _finalClaimed;

    public OriginalDarwinNewProfileStartup(
        OriginalSynchronousLoopProducer actualLoop,
        IOriginalDarwinNewProfileStartupSource? actualNewProfileSource)
    {
        _loop = actualLoop ?? throw new ArgumentNullException(nameof(actualLoop));
        _source = actualNewProfileSource;
    }

    public Task ActualReturnedLifecycleTask => _lifecycleTask?.IsCompletedSuccessfully == true
        && _returnTask?.IsCompletedSuccessfully == true && _first is null ? _lifecycleTask
        : throw new InvalidOperationException("The actual common return/lifecycle outcome is not successful.");

    public bool HasCapturedGraph => _startup is not null;
    public bool HasEnteredCommonConstruction => _construction is not null;
    public string? OriginalDatabasePath => _databasePath;

    public async Task<IProcessProfileLease> RegisterOnceAsync(
        IServiceCollection services,
        DesktopStorageNames actualStorageNames,
        Action<IProcessProfileLease> retainBorrowedLease,
        Action verifyContinuingStartup)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(actualStorageNames);
        ArgumentNullException.ThrowIfNull(retainBorrowedLease);
        ArgumentNullException.ThrowIfNull(verifyContinuingStartup);
        if (_registrationClaimed)
            throw new InvalidOperationException("Original native new-profile startup is already entered.");
        _registrationClaimed = true;
        _storageNames = actualStorageNames; // Retain the actual host input before source callbacks.
        try
        {
            // Refuse BEFORE any directory creation, key generation, or SQL open when no real supplier is bound.
            var source = _source ?? throw new ProcessProfileLeaseUnavailableException(
                ProcessProfileLeaseUnavailableReason.LockingUnverified);

            void CheckOriginalRegistration()
            {
                verifyContinuingStartup();
                RequireLoop(source);
                verifyContinuingStartup(); // Loop liveness alone does not consume App close/currentness.
            }

            CheckOriginalRegistration();
            var storageNames = _storageNames
                ?? throw new ArgumentNullException(nameof(actualStorageNames));
            if (!OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException("The original Darwin new-profile provider requires macOS.");

            var actualExpectedHostRole = storageNames.ExpectedRole;
            if (actualExpectedHostRole is not (LocalInstanceRole.Installed or LocalInstanceRole.Development))
                throw new DesktopProfileConfigurationException(
                    "The original Darwin new-profile startup requires an Installed or Development host role.");
            var sourceExpectedRole = source.OriginalExpectedHostRole;
            CheckOriginalRegistration();
            if (sourceExpectedRole != actualExpectedHostRole)
                throw new DesktopProfileConfigurationException(
                    "The original new-profile source host role differs from this desktop build's storage profile.");

            var actualHostDatabasePath = Path.GetFullPath(DatabasePathProvider.GetDatabasePath(storageNames));
            _databasePath = actualHostDatabasePath;

            _originalDataOperations = source.OriginalDataOperations;
            CheckOriginalRegistration();
            if (_originalDataOperations is not LocalDataOperationCoordinator actualCoordinator)
                throw new InvalidOperationException(
                    "The original data coordinator is missing or cannot accept issued operations.");

            var originalStorage = DesktopSecureStorageFactory.CreateForDiscovery(storageNames);
            _originalStorage = originalStorage; // Inert actual provider BEFORE options/factory callbacks.
            CheckOriginalRegistration();
            var gateSource = originalStorage as IOriginalDarwinProviderGateSource
                ?? throw new InvalidOperationException("The actual provider physical gate source is missing.");
            _providerGateBorrow = gateSource.CaptureOriginalProviderGateOnce();
            CheckOriginalRegistration();
            _providerGateBorrow.RequireOriginalProvider(originalStorage);
            CheckOriginalRegistration();

            _writers = source.OriginalCompleteWriterRegistry;
            CheckOriginalRegistration();
            if (_writers is null)
                throw new InvalidOperationException("The actual complete writer registry is missing.");

            _domainPolicy = source.OriginalDomainPolicy;
            CheckOriginalRegistration();
            if (_domainPolicy is null)
                throw new InvalidOperationException("The actual new-profile domain policy is missing.");

            _noPriorScope = source.OriginalNoPriorDataScope;
            CheckOriginalRegistration();
            if (_noPriorScope is null)
                throw new InvalidOperationException("The actual no-prior-data consistency scope is missing.");

            _plan = source.OriginalNewProfilePlan;
            CheckOriginalRegistration();
            if (_plan is null)
                throw new InvalidOperationException("The actual owned new-profile plan is missing.");
            if (_plan.OutputPolicy != DarwinDirectoryProvisioningSelection.OutputDirectoryPolicy.ExplicitAbsentPrivateDirectory)
                throw new InvalidOperationException(
                    "The owned new-profile plan must select ExplicitAbsentPrivateDirectory output policy.");

            _currentDataMember = source.OriginalCurrentDataMember;
            CheckOriginalRegistration();
            if (_currentDataMember is null
                || _currentDataMember.Kind != OriginalBaselineMemberKind.CurrentData
                || _currentDataMember.AbsencePolicy != OriginalBaselineAbsencePolicy.PreserveConfirmedAbsent
                || !StringComparer.Ordinal.Equals(_currentDataMember.SingleLeaf, Path.GetFileName(actualHostDatabasePath)))
                throw new InvalidOperationException(
                    "The selected current-data member must require PreserveConfirmedAbsent for this host's database file.");

            _newSqlInputs = source.OriginalNewSqlInputs;
            CheckOriginalRegistration();
            if (_newSqlInputs is null)
                throw new InvalidOperationException("The actual new-profile SQL inputs are missing.");
            _newSqlScope = _newSqlInputs.OriginalNewSqlScope;
            CheckOriginalRegistration();
            if (_newSqlScope is null)
                throw new InvalidOperationException("The actual new-profile SQL scope is missing.");
            if (_newSqlInputs.OriginalInitializationOperation is null)
                throw new InvalidOperationException("The actual new-profile initialization operation is missing.");
            var declaredInitializationTask = _newSqlInputs.OriginalInitializationFullTask;
            if (declaredInitializationTask is null || declaredInitializationTask.IsCompleted)
                throw new InvalidOperationException("The actual new-profile initialization Task must remain pending.");

            _imageBorrow = SqlCipherRuntime.CreateOriginalDarwinImageBorrow(); // Receive before loader/location effects.
            _imageBorrow.CaptureOnce(() => source.RequireOriginalConstructionCurrent(_loop), CheckOriginalRegistration);
            CheckOriginalRegistration();

            _configurationInputs = source.OriginalConfigurationWorkInputs;
            CheckOriginalRegistration();
            if (_configurationInputs is null)
                throw new InvalidOperationException("The genuine continuing provider work inputs are missing.");

            _options = source.CaptureOriginalNewProfileOptionsOnce(_loop, storageNames, _originalDataOperations,
                originalStorage, _providerGateBorrow, _imageBorrow, _configurationInputs);
            CheckOriginalRegistration();
            _imageBorrow.RequireOriginalImageSelection(CheckOriginalRegistration);
            CheckOriginalRegistration();
            if (_options is null)
                throw new InvalidOperationException("Actual original verified-new options were not received.");

            // CreateOwnedVerifiedNewProfile enforces CompatibilityMode == 3 and rejects migration handoff
            // or upstream DirectoryPreparationSelection / OriginalPreparationCut selections.
            _construction = DarwinColdProfileConstruction.CreateOwnedVerifiedNewProfile(
                _options, _noPriorScope, _domainPolicy, _writers, _plan, _newSqlInputs);
            CheckOriginalRegistration();

            // Root the inert exact-source bridge before configuring the real parent loan.
            _continuingOperations = new OriginalDarwinContinuingDataOperations(_construction, actualCoordinator);
            _continuingOperations.ConfigureBeforeConstructOnce(AppWorkLifetime.DefaultCapacity);
            CheckOriginalRegistration();

            _construction.ConstructOnce();
            CheckOriginalRegistration();

            _captureTask = _construction.CaptureOnceAsync();
            if (_captureTask is null)
                throw new InvalidOperationException("The common capture producer was not received.");
            _capture = await _captureTask;
            // Continuation must be genuinely valid here; an await/context is never native admission.
            CheckOriginalRegistration();

            _construction.BorrowOriginalCompletedVerifiedNewProfileCapture(_captureTask,
                out var actualProvider, out var actualLease, out var actualCapture, out var actualDisposition);
            _provider = actualProvider;
            _lease = actualLease;
            CheckOriginalRegistration();
            if (!ReferenceEquals(actualCapture, _capture))
                throw new InvalidOperationException("The common verified-new capture result changed.");
            if (!ReferenceEquals(_provider, _originalStorage))
                throw new InvalidOperationException("The common factory did not return the SAME host-created protected provider.");
            if (actualDisposition != StartupDisposition.NoPriorDataVerified)
                throw new InvalidOperationException("Verified-new profile startup requires NoPriorDataVerified disposition.");

            var actualBinding = _construction.OriginalContinuingCompoundProviderBinding;
            CheckOriginalRegistration();
            _configurationWork = new OriginalDarwinProtectedConfigurationWork(_construction, actualBinding,
                originalStorage, storageNames, _configurationInputs); // Inert; retained before source checks.
            CheckOriginalRegistration();

            // 1. Create the new encryption key via the admitted compound provider child.
            // If this succeeds and DB creation or schema initialization later fails, NEVER delete,
            // replace, reset, or retry the created key, and never publish readiness.
            var keyCreation = await source.CreateOriginalNewProfileKeyOnceAsync(
                _construction, actualBinding, _newSqlInputs);
            _initializationChild = keyCreation.SameInitializationChild;
            CheckOriginalRegistration();
            if (_initializationChild is null || keyCreation.KeyProviderLegOrdinal < 0)
                throw new InvalidOperationException("The original new-profile key creation child/leg is unavailable.");

            // 2. Receive the created key token and create the exclusive absent database file on disk.
            _construction.CreateOriginalNewProfileDatabaseOnce(_initializationChild, keyCreation.KeyProviderLegOrdinal);
            CheckOriginalRegistration();

            // 3. Enforce pre-open SQL boundary before opening SQLite.
            _construction.CheckOriginalNewProfileSqlBoundary(null, OriginalNewProfileSqlBoundary.BeforeOriginalSqlOpen);
            CheckOriginalRegistration();

            // 4. Open SQLite on the newly created database (no RWCreate fallback).
            _firstSqlFrame = await source.OpenOriginalNewProfileSqlOnceAsync(
                _construction, _newSqlInputs, _initializationChild);
            CheckOriginalRegistration();
            if (_firstSqlFrame is null)
                throw new InvalidOperationException("The original new-profile SQL frame was not received.");

            // 5. Verify opened main filename and read-write access before first schema mutation.
            _construction.CheckOriginalNewProfileSqlBoundary(
                _firstSqlFrame, OriginalNewProfileSqlBoundary.BeforeFirstSchemaMutation);
            CheckOriginalRegistration();

            // 6. Initialize schema inside the opened SQL frame (progress calls allowed only beyond the 6 mandatory boundaries).
            var construction = _construction;
            var firstSqlFrame = _firstSqlFrame;
            var progressQuotaRemaining = Math.Max(0, _plan.MaximumSqlBoundaryAttempts - 6);
            await source.InitializeOriginalNewProfileSchemaOnceAsync(
                construction, _newSqlInputs, _initializationChild, firstSqlFrame,
                () =>
                {
                    verifyContinuingStartup();
                    if (!_loop.RunIsActive || _loop.LoopCallStopped || _loop.FullTask.IsCompleted)
                        throw new InvalidOperationException("The SAME original loop operation/full task ended during schema progress.");
                    if (Interlocked.Decrement(ref progressQuotaRemaining) < 0)
                        throw new InvalidOperationException(
                            "SchemaProgress exceeded MaximumSqlBoundaryAttempts reserved beyond the 6 mandatory boundaries.");
                    construction.CheckOriginalNewProfileSqlBoundary(
                        firstSqlFrame, OriginalNewProfileSqlBoundary.SchemaProgress);
                    verifyContinuingStartup();
                });
            CheckOriginalRegistration();

            // 7. Validate the initialized schema and capture OriginalInitializedCurrent before closing SQL/child.
            _construction.CheckOriginalNewProfileSqlBoundary(
                _firstSqlFrame, OriginalNewProfileSqlBoundary.ValidateInitializedSchema);
            CheckOriginalRegistration();

            // 8. Close initialization SQL resources, end the child, and join the initialization Task.
            await source.CompleteOriginalNewProfileSqlAndEndChildOnceAsync(
                _construction, _newSqlInputs, _initializationChild, _firstSqlFrame);
            CheckOriginalRegistration();
            if (!ReferenceEquals(_newSqlScope, _newSqlInputs.OriginalNewSqlScope))
                throw new InvalidOperationException("The original new-profile SQL scope changed.");
            _initializationTask = _newSqlInputs.OriginalInitializationFullTask;
            if (_initializationTask is null || !ReferenceEquals(_initializationTask, declaredInitializationTask))
                throw new InvalidOperationException("The original new-profile initialization Task changed or is missing.");
            await _initializationTask;
            CheckOriginalRegistration();

            // 9. Observe independent SQL/child returns and borrow the initialized current owner.
            _construction.CompleteOriginalNewProfileInitializationOnce(_initializationTask);
            CheckOriginalRegistration();
            _initializedCurrent = _construction.BorrowOriginalInitializedCurrent(_initializationTask);
            CheckOriginalRegistration();

            // 10. Complete host bootstrap and register DI WITHOUT acquiring a second blocking gate.
            _startup = source.CompleteOriginalNewProfileBootstrapAndBorrowOnce(_construction, _captureTask,
                _provider, _lease, _capture, _initializedCurrent, _configurationWork);
            CheckOriginalRegistration();
            if (_startup is null || !ReferenceEquals(_startup.OriginalDataOperations, _originalDataOperations)
                || !ReferenceEquals(_startup.OriginalConfigurationWork, _configurationWork)
                || !ReferenceEquals(_startup.OriginalStorage, _provider)
                || !ReferenceEquals(_startup.OriginalLease, _lease)
                || !ReferenceEquals(_startup.OriginalCaptureTask, _captureTask)
                || !ReferenceEquals(_startup.HistoricalCapture, _capture)
                || _startup.OriginalInstance.Role != actualExpectedHostRole)
                throw new InvalidOperationException("The real returned new-profile bootstrap/captured aliases are unavailable.");
            CheckOriginalRegistration();
            verifyContinuingStartup();
            CheckOriginalRegistration();

            _continuingOperations.OpenOnce(_captureTask);
            CheckOriginalRegistration();
            var borrowed = services.AddCapturedContinuingLocalDatabase(actualHostDatabasePath,
                _startup, _originalDataOperations, verifyContinuingStartup);
            CheckOriginalRegistration();
            retainBorrowedLease(borrowed); // App borrows; it must never independently Dispose the common lease.
            CheckOriginalRegistration();
            verifyContinuingStartup();
            return borrowed;
        }
        catch (Exception actual)
        {
            // Retain original failure, created-key/partial resources, and Tasks; never delete/retry key or normalize to absence.
            Remember(actual);
            throw;
        }
    }

    public void ReturnAfterOriginalLoopOnce()
    {
        if (_finalClaimed)
            throw new InvalidOperationException("The original common final is already claimed.");
        _finalClaimed = true;
        if (_construction is null)
        {
            if (_source is not null || _domainPolicy is not null || _noPriorScope is not null
                || _writers is not null || _newSqlInputs is not null || _newSqlScope is not null
                || _plan is not null || _currentDataMember is not null)
                throw new InvalidOperationException("The original partial input/constructor graph remains held.");
            return; // Actual absent graph only; not a native settlement receipt.
        }
        var source = _source ?? throw new InvalidOperationException("The real final/context owner is unavailable.");
        if (_loop.IsHeld || !_loop.RunBodyStopped || !_loop.FullTask.IsCompletedSuccessfully)
            throw new InvalidOperationException("The original loop/closed children have not returned successfully.");
        try
        {
            source.RequireOriginalFinalReturnContext(_loop, _construction);
            _returnTask = _construction.ReturnOnceAsync();
            if (_returnTask is null)
                throw new InvalidOperationException("The actual common return producer is missing.");
            _lifecycleTask = _construction.OriginalLifecycleFullTask; // Receive BOTH actual tasks before either join.
            if (_lifecycleTask is null)
                throw new InvalidOperationException("The original lifecycle producer is missing.");
            _returnTask.GetAwaiter().GetResult(); // Outside actual loop; source must provide genuine valid final context.
            _lifecycleTask.GetAwaiter().GetResult();
            source.RequireOriginalFinalReturnContext(_loop, _construction);
            if (_first is not null)
                throw new AggregateException("Original new-profile startup failed; retained owners remain held.",
                    new Exception[] { _first }.Concat(_later));
        }
        catch (Exception actual)
        {
            Remember(actual);
            throw;
        }
    }

    private void RequireLoop(IOriginalDarwinNewProfileStartupSource source)
    {
        if (!_loop.RunIsActive || _loop.LoopCallStopped || _loop.FullTask.IsCompleted)
            throw new InvalidOperationException("The SAME original loop operation/full task is not continuing.");
        source.RequireOriginalConstructionCurrent(_loop);
        if (!_loop.RunIsActive || _loop.LoopCallStopped || _loop.FullTask.IsCompleted)
            throw new InvalidOperationException("The original loop ended during a source callback.");
    }

    private void Remember(Exception actual)
    {
        if (_first is null)
            _first = actual;
        else if (!ReferenceEquals(actual, _first) && !_later.Any(e => ReferenceEquals(e, actual)))
            _later.Add(actual);
    }
}
