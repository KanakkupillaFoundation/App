using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Startup;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Consumed original root retaining common construction, raw outcomes and actual SQL owner.</summary>
internal sealed class OriginalDarwinExistingStartup
{
    private readonly OriginalSynchronousLoopProducer _loop;
    private readonly IOriginalDarwinExistingStartupSource? _source;
    private DesktopStorageNames? _storageNames;
    private ILocalDataOperationCoordinator? _originalDataOperations;
    private ISecureStorageService? _originalStorage;
    private OriginalMacKeychainProviderGate.Borrow? _providerGateBorrow;
    private IOriginalExistingReadOnlyDatabaseEnvironment? _environment;
    private DarwinColdProfileConstructionOptions? _options;
    private CooperatingProfileWriterRegistry? _writers;
    private OriginalReadOnlyDatabaseOwner? _sql;
    private SqlCipherRuntime.OriginalDarwinImageBorrow? _imageBorrow;
    private DarwinExistingDatabasePolicy? _policy;
    private DarwinColdProfileConstruction? _construction;
    private OriginalDarwinContinuingDataOperations? _continuingOperations;
    private OriginalDarwinDevelopmentProfileOwner? _developmentOwner;
    private Task<IOriginalBaselineCapture>? _captureTask;
    private IOriginalBaselineCapture? _capture;
    private object? _provider;
    private IProcessProfileLease? _lease;
    private IOriginalCapturedDatabaseStartup? _startup;
    private IOriginalDarwinConfigurationWorkInputs? _configurationInputs;
    private OriginalDarwinProtectedConfigurationWork? _configurationWork;
    private Task? _returnTask, _lifecycleTask;
    private Exception? _first;
    private readonly List<Exception> _later = [];
    private bool _registrationClaimed, _finalClaimed;

    public OriginalDarwinExistingStartup(OriginalSynchronousLoopProducer actualLoop,
        IOriginalDarwinExistingStartupSource? actualSource)
    { _loop = actualLoop ?? throw new ArgumentNullException(nameof(actualLoop)); _source = actualSource; }

    public Task ActualReturnedLifecycleTask => _lifecycleTask?.IsCompletedSuccessfully == true
        && _returnTask?.IsCompletedSuccessfully == true && _first is null ? _lifecycleTask
        : throw new InvalidOperationException("The actual common return/lifecycle outcome is not successful.");
    public bool HasCapturedGraph => _startup is not null;
    public bool HasEnteredCommonConstruction => _construction is not null;
    public string? OriginalDatabasePath => _sql?.OriginalDatabasePath;

    public async Task<IProcessProfileLease> RegisterOnceAsync(IServiceCollection services,
        DesktopStorageNames actualStorageNames,
        Action<IProcessProfileLease> retainBorrowedLease, Action verifyContinuingStartup)
    {
        if (_registrationClaimed) throw new InvalidOperationException("Original native startup is already entered.");
        _registrationClaimed = true;
        _storageNames = actualStorageNames; // Retain the actual host input before source callbacks.
        try
        {
            // The consumed ordinary Main has no such producer today. Refuse BEFORE protected/native effects.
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
            var developmentSource = storageNames.ExpectedRole == LocalInstanceRole.Development
                ? source as IOriginalDarwinDevelopmentProfileStartupSource : null;
            OriginalDarwinDevelopmentProfileOwner? owner = null;
            if (developmentSource is null)
            {
                // Existing Installed/legacy source semantics are preserved verbatim.
                _originalDataOperations = source.OriginalDataOperations;
                CheckOriginalRegistration();
                if (_originalDataOperations is null)
                    throw new InvalidOperationException("The actual pre-DI data coordinator is missing.");
            }
            if (!OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException("The original Darwin provider requires macOS.");
            var actualHostDatabasePath = DatabasePathProvider.GetDatabasePath(storageNames);
            var actualExpectedHostRole = storageNames.ExpectedRole;
            var originalStorage = DesktopSecureStorageFactory.CreateForDiscovery(storageNames);
            _originalStorage = originalStorage; // Inert actual provider BEFORE options/factory callbacks.
            CheckOriginalRegistration();
            var gateSource = originalStorage as IOriginalDarwinProviderGateSource
                ?? throw new InvalidOperationException("The actual provider physical gate source is missing.");
            _providerGateBorrow = gateSource.CaptureOriginalProviderGateOnce();
            CheckOriginalRegistration();
            _providerGateBorrow.RequireOriginalProvider(originalStorage);
            CheckOriginalRegistration();
            if (developmentSource is not null)
            {
                owner = new OriginalDarwinDevelopmentProfileOwner(this, _loop, storageNames,
                    originalStorage, _providerGateBorrow);
                _developmentOwner = owner; // Root before initialization or source callbacks.
                owner.InitializeOnce(this);
                _originalDataOperations = owner.OriginalDataOperations;
                _writers = owner.BorrowOriginalWritersForConstruction(this);
                CheckOriginalRegistration();
                developmentSource.BindOriginalDevelopmentOwnerOnce(owner);
                CheckOriginalRegistration();
            }
            _environment = source.OriginalSqlEnvironment;
            CheckOriginalRegistration();
            if (_environment is null) throw new InvalidOperationException("The actual SQLCipher/VFS/native context owner is missing.");
            var selection = source.OriginalExistingKeySelection;
            CheckOriginalRegistration();
            var mode = source.OriginalMode;
            CheckOriginalRegistration();
            if (mode is not (DarwinColdProfileConstructionMode.ContinuingExistingEncryptedKey
                or DarwinColdProfileConstructionMode.ContinuingExistingUnkeyedStore)
                || (mode == DarwinColdProfileConstructionMode.ContinuingExistingEncryptedKey) != (selection is not null))
                throw new InvalidOperationException("Select a genuine existing encrypted or existing unkeyed profile.");
            CheckOriginalRegistration();
            if (owner is null)
            {
                _writers = source.OriginalCompleteWriterRegistry;
                CheckOriginalRegistration();
            }
            if (_writers is null) throw new InvalidOperationException("The actual complete writer registry is missing.");
            _sql = new OriginalReadOnlyDatabaseOwner(_environment, selection?.MaximumKeyBytes ?? 1);
            CheckOriginalRegistration();
            if (!StringComparer.Ordinal.Equals(_sql.OriginalDatabasePath, Path.GetFullPath(actualHostDatabasePath))
                || actualExpectedHostRole is not (LocalInstanceRole.Installed or LocalInstanceRole.Development))
                throw new InvalidOperationException("The actual native selection differs from this host's configured profile.");
            _policy = new DarwinExistingDatabasePolicy(_sql, _environment, selection,
                mode == DarwinColdProfileConstructionMode.ContinuingExistingEncryptedKey);
            CheckOriginalRegistration();
            _imageBorrow = SqlCipherRuntime.CreateOriginalDarwinImageBorrow(); // Receive before loader/location effects.
            _imageBorrow.CaptureOnce(_environment.RequireOriginalCallingContext, CheckOriginalRegistration);
            CheckOriginalRegistration();
            _configurationInputs = source.OriginalConfigurationWorkInputs;
            CheckOriginalRegistration();
            if (_configurationInputs is null) throw new InvalidOperationException("The genuine continuing provider work inputs are missing.");
            _options = owner is null
                ? source.CaptureOriginalOptionsOnce(_loop, storageNames, _originalDataOperations!,
                    originalStorage, _providerGateBorrow, _imageBorrow, _configurationInputs)
                : developmentSource!.CaptureOriginalDevelopmentOptionsOnce(_loop, storageNames, owner,
                    originalStorage, _providerGateBorrow, _imageBorrow, _configurationInputs);
            CheckOriginalRegistration();
            _imageBorrow.RequireOriginalImageSelection(CheckOriginalRegistration);
            CheckOriginalRegistration();
            if (_options is null) throw new InvalidOperationException("Actual original cold options were not received.");
            CheckOriginalRegistration();
            var member = source.OriginalCurrentDataMember;
            CheckOriginalRegistration();
            var attempts = source.MaximumOriginalSqlCheckAttempts;
            CheckOriginalRegistration();
            _construction = DarwinColdProfileConstruction.CreateContinuingExistingProfile(
                _options, _policy, _policy, _writers, member, attempts);
            CheckOriginalRegistration();
            // Root the inert exact-source bridge before configuring the real parent loan.
            if (_originalDataOperations is not LocalDataOperationCoordinator actualCoordinator)
                throw new InvalidOperationException("The original data coordinator cannot accept issued operations.");
            _continuingOperations = new OriginalDarwinContinuingDataOperations(_construction, actualCoordinator);
            if (owner is null) _continuingOperations.ConfigureBeforeConstructOnce(AppWorkLifetime.DefaultCapacity);
            else owner.ConfigureOriginalSourceOnce(this, _construction, _continuingOperations,
                AppWorkLifetime.DefaultCapacity);
            CheckOriginalRegistration();
            // SAME returned Session is rooted BEFORE ConstructOnce, source getters or capture.
            _policy.BindOriginalConstructionOnce(_construction);
            CheckOriginalRegistration();
            _construction.ConstructOnce();
            CheckOriginalRegistration();
            _captureTask = _construction.CaptureOnceAsync();
            if (_captureTask is null) throw new InvalidOperationException("The common capture producer was not received.");
            _capture = await _captureTask;
            // Continuation must be genuinely valid here; an await/context is never native admission.
            CheckOriginalRegistration();
            _construction.BorrowOriginalCompletedContinuingCapture(_captureTask,
                out var actualProvider, out var actualLease, out var actualCapture, out var actualDisposition);
            _provider = actualProvider; _lease = actualLease;
            CheckOriginalRegistration();
            if (!ReferenceEquals(actualCapture, _capture)) throw new InvalidOperationException("The common capture result changed.");
            if (!ReferenceEquals(_provider, _originalStorage))
                throw new InvalidOperationException("The common factory did not return the SAME host-created protected provider.");
            if (owner is not null && actualDisposition != StartupDisposition.CurrentSchemaNoMigration)
                throw new InvalidOperationException("This first Development owner requires genuine existing ordinary-current bootstrap.");
            var actualBinding = _construction.OriginalContinuingCompoundProviderBinding;
            CheckOriginalRegistration();
            _configurationWork = new OriginalDarwinProtectedConfigurationWork(_construction, actualBinding,
                originalStorage, storageNames, _configurationInputs); // Inert; retained before source checks.
            CheckOriginalRegistration();
            // Original source performs either real ordinary bootstrap return or genuine migration.
            // No default Complete/enum/identity receipt is substituted here.
            _startup = source.CompleteOriginalBootstrapAndBorrowOnce(_construction, _captureTask,
                _provider, _lease, _capture, actualDisposition, _sql.ActualExistingPassphrase, _configurationWork);
            CheckOriginalRegistration();
            if (_startup is null || !ReferenceEquals(_startup.OriginalDataOperations, _originalDataOperations)
                || !ReferenceEquals(_startup.OriginalConfigurationWork, _configurationWork)
                || !ReferenceEquals(_startup.OriginalStorage, _provider)
                || !ReferenceEquals(_startup.OriginalLease, _lease)
                || !ReferenceEquals(_startup.OriginalCaptureTask, _captureTask)
                || !ReferenceEquals(_startup.HistoricalCapture, _capture)
                || _startup.OriginalInstance.Role != actualExpectedHostRole
                || !_sql.OriginalReadUseReturned)
                throw new InvalidOperationException("The real returned bootstrap/SQL/captured aliases are unavailable.");
            CheckOriginalRegistration();
            verifyContinuingStartup();
            CheckOriginalRegistration();
            // The genuine original bootstrap/current and readonly SQL return above
            // precede opening. An enum or these aliases alone never opens the loan.
            if (owner is null) _continuingOperations.OpenOnce(_captureTask);
            else owner.OpenOriginalSourceOnce(this, _captureTask);
            CheckOriginalRegistration();
            var borrowed = services.AddCapturedContinuingLocalDatabase(_sql.OriginalDatabasePath,
                _startup, _originalDataOperations, verifyContinuingStartup);
            CheckOriginalRegistration();
            retainBorrowedLease(borrowed); // App borrows; it must never independently Dispose the common lease.
            CheckOriginalRegistration();
            verifyContinuingStartup();
            return borrowed;
        }
        catch (Exception actual) { Remember(actual); throw; } // Root retains common/task/SQL/partial graph; never normalizes to absence.
    }

    public void ReturnAfterOriginalLoopOnce()
    {
        if (_finalClaimed) throw new InvalidOperationException("The original common final is already claimed.");
        _finalClaimed = true;
        if (_construction is null)
        {
            if (_source is not null || _environment is not null || _writers is not null || _sql is not null)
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
            if (_returnTask is null) throw new InvalidOperationException("The actual common return producer is missing.");
            _lifecycleTask = _construction.OriginalLifecycleFullTask; // Receive BOTH actual tasks before either join.
            if (_lifecycleTask is null) throw new InvalidOperationException("The original lifecycle producer is missing.");
            _returnTask.GetAwaiter().GetResult(); // Outside actual loop; source must provide genuine valid final context.
            _lifecycleTask.GetAwaiter().GetResult();
            source.RequireOriginalFinalReturnContext(_loop, _construction);
            if (_first is not null) throw new AggregateException("Original startup failed; retained owners remain held.", new[] { _first! }.Concat(_later));
            _developmentOwner?.CompleteOriginalOwnerReturnOnce(this, _construction, _returnTask, _lifecycleTask);
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    private void RequireLoop(IOriginalDarwinExistingStartupSource source)
    {
        if (!_loop.RunIsActive || _loop.LoopCallStopped || _loop.FullTask.IsCompleted)
            throw new InvalidOperationException("The SAME original loop operation/full task is not continuing.");
        source.RequireOriginalConstructionCurrent(_loop);
        if (!_loop.RunIsActive || _loop.LoopCallStopped || _loop.FullTask.IsCompleted)
            throw new InvalidOperationException("The original loop ended during a source callback.");
    }
    private void Remember(Exception actual)
    { if (_first is null) _first = actual; else if (!ReferenceEquals(actual, _first) && !_later.Any(e => ReferenceEquals(e, actual))) _later.Add(actual); }
}
