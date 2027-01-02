using Avalonia.Platform;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Services;

public sealed record AppStartupResult(
    ThemePreference ThemePreference,
    string LanguageCode,
    double FontScale,
    SecuritySettingsDto SecuritySettings,
    bool AreAmountsHidden = false,
    bool NeedsSetup = false);

public interface IAppStartupCoordinator
{
    Task<AppStartupResult> InitializeAsync(CancellationToken ct = default);
    Task RunDeferredWorkAsync(CancellationToken ct = default);
}

public interface IStartupAssetProvider
{
    Stream OpenFinancialLiteracyManifest();
}

public sealed class AvaloniaStartupAssetProvider : IStartupAssetProvider
{
    public Stream OpenFinancialLiteracyManifest() => AssetLoader.Open(
        new Uri("avares://Kanakkupilla.UI/Assets/Data/financial-literacy.en-IN.json"));
}

public sealed class AppStartupCoordinator : IAppStartupCoordinator
{
    // Existing databases are copied, migrated, integrity-checked, and domain-validated.
    // Keep startup bounded while allowing that safety path to finish on slower devices.
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(90);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IStartupAssetProvider _assets;
    private readonly IAppReadinessReporter _readinessReporter;
    private readonly ILogger<AppStartupCoordinator> _logger;
    private readonly ILocalDataOperationCoordinator _dataOperations;
    private readonly IAppWorkLifetime? _work;
    private readonly IRequestCapturePort? _requests;
    private readonly IOriginalLocalInstanceCapture? _originalInstance;

    public AppStartupCoordinator(
        IServiceScopeFactory scopeFactory,
        IStartupAssetProvider assets,
        IAppReadinessReporter readinessReporter,
        ILogger<AppStartupCoordinator> logger,
        ILocalDataOperationCoordinator dataOperations,
        IAppWorkLifetime? work = null,
        IRequestCapturePort? requests = null,
        IOriginalLocalInstanceCapture? originalInstance = null)
    {
        _scopeFactory = scopeFactory;
        _assets = assets;
        _readinessReporter = readinessReporter;
        _logger = logger;
        _dataOperations = dataOperations;
        _work = work;
        if ((requests is null) != (originalInstance is null))
            throw new ArgumentException("The original request and instance must be supplied together.");
        _requests = requests;
        _originalInstance = originalInstance;
    }

    public Task<AppStartupResult> InitializeAsync(CancellationToken ct = default)
    {
        var generation = _dataOperations.Generation;
        var request = _requests?.CaptureRequest(_originalInstance!);
        if (_dataOperations is IOriginalLocalDataOperationCoordinator original &&
            original.HasOriginalOperationSource)
        {
            IOriginalLocalDataOperation? issued = null;
            var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
            Func<Task<AppStartupResult>> producer = () => _work is null
                ? InitializeCoreAsync(ct, generation, request, original, issued, scopeDisposalReceipt)
                : _work.RunAsync(token => InitializeCoreAsync(token, generation, request, original, issued, scopeDisposalReceipt), ct);
            if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                throw new InvalidOperationException("The original startup operation could not be admitted.");
            // Receive the real Invoke handback before its hot scope can publish a lease.
            // A producer-prefix throw remains the common owner's held no-Task failure.
            Task<AppStartupResult>? main;
            Exception? bindingFailure;
            try
            {
                main = issued.InvokeOnce(producer, out bindingFailure);
            }
            catch
            {
                try
                {
                    var aborted = issued.TryAbortBeforeInvoke(out var actualNoEntryProof);
                    if (aborted && actualNoEntryProof is null)
                        issued.HoldOriginalFailure(new InvalidOperationException(
                            "The original abort returned no actual no-entry proof."));
                }
                catch
                {
                    // The exact Desktop/common receiver retains the raw abort failure.
                    // Preserve the original Invoke exception; never manufacture a Main.
                }
                throw;
            }
            issued.ReceiveOriginalInvokeReturn(main, bindingFailure);
            return main!;
        }
        return _work is null
            ? InitializeCoreAsync(ct, generation, request)
            : _work.RunAsync(token => InitializeCoreAsync(token, generation, request), ct);
    }

    private async Task<AppStartupResult> InitializeCoreAsync(
        CancellationToken ct, long generation, IOriginalRequestCapture? request,
        IOriginalLocalDataOperationCoordinator? original = null,
        IOriginalLocalDataOperation? issued = null,
        OriginalDatabaseScopeDisposalReceipt? scopeDisposalReceipt = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StartupTimeout);

        try
        {
            return await Task.Run(async () =>
            {
                await using var operation = original is null
                    ? await _dataOperations.EnterAsync(timeout.Token)
                    : await original.EnterAsync(issued!, timeout.Token);
                EnsureCurrentLifecycle(generation, timeout.Token);
                request?.VerifyBeforeScopeResolution();
                var originalScopeReceipt = original is null ? null : scopeDisposalReceipt
                    ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
                if (originalScopeReceipt is not null)
                    originalScopeReceipt.ScopeCreateEntered = true;
                AsyncServiceScope scope;
                try
                {
                    scope = _scopeFactory.CreateAsyncScope();
                }
                catch (Exception actualScopeCreateFailure)
                {
                    if (originalScopeReceipt is not null)
                    {
                        originalScopeReceipt.RawFirst ??= actualScopeCreateFailure;
                        originalScopeReceipt.ScopeCreateFailure ??= actualScopeCreateFailure;
                    }
                    throw;
                }
                if (originalScopeReceipt is not null)
                    originalScopeReceipt.ScopeCreateReturned = true;
                IOriginalDatabaseOperationScope? databaseOperationScope = null;
                var databaseOperationBound = false;
                Exception? originalScopeBodyFailure = null;
                try
                {
                    if (originalScopeReceipt is not null)
                    {
                        // Retain provider correspondence before resolving any SQL/native owner.
                        originalScopeReceipt.ActualScopeProvider = scope.ServiceProvider;
                        databaseOperationScope = scope.ServiceProvider
                            .GetRequiredService<IOriginalDatabaseOperationScope>();
                        databaseOperationScope.BindOriginalOperationOnce(issued!, originalScopeReceipt);
                        databaseOperationBound = true;
                    }
                    if (request is not null)
                        scope.ServiceProvider.GetRequiredService<IOriginalDatabaseScope>().BeginOriginalStartup(request);
                    var dbInit = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
                    await dbInit.InitializeSchemaAsync(timeout.Token);
                    _readinessReporter.Mark("database-ready");

                    var backupMigration = scope.ServiceProvider.GetService<IBackupDestinationMigrationService>();
                    if (backupMigration is not null)
                    {
                        try
                        {
                            var cleaned = await backupMigration.RecoverInterruptedMigrationAsync(timeout.Token);
                            if (cleaned > 0)
                                _logger.LogInformation("Recovered interrupted backup migration and cleaned {Count} staging item(s).", cleaned);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                        {
                            _logger.LogWarning(ex, "Interrupted backup migration recovery deferred; will retry on next launch.");
                        }
                    }

                    var setup = scope.ServiceProvider.GetRequiredService<IPhaseOneSetupService>();
                    var preferences = await setup.GetStartupPreferencesAsync(timeout.Token);
                    var setupStatus = await setup.GetStatusAsync(timeout.Token);
                    var fontScalePreferences = scope.ServiceProvider.GetRequiredService<IFontScalePreferenceService>();
                    var fontScale = await fontScalePreferences.GetScaleAsync(timeout.Token);
                    var privacyPreferences = scope.ServiceProvider
                        .GetRequiredService<IPrivacyPresentationPreferenceService>();
                    var areAmountsHidden = await privacyPreferences.GetAmountsHiddenAsync(timeout.Token);
                    _readinessReporter.Mark("settings-ready");

                    return new AppStartupResult(
                        preferences.ThemePreference,
                        preferences.LanguageCode,
                        fontScale,
                        preferences.SecuritySettings,
                        areAmountsHidden,
                        setupStatus.NeedsSetup);
                }
                catch (Exception actualBodyFailure)
                {
                    originalScopeBodyFailure = actualBodyFailure;
                    if (originalScopeReceipt is not null)
                    {
                        originalScopeReceipt.RawFirst ??= actualBodyFailure;
                        originalScopeReceipt.BodyFailure ??= actualBodyFailure;
                    }
                    databaseOperationScope?.RecordOriginalBodyFailure(actualBodyFailure);
                    throw;
                }
                finally
                {
                    if (originalScopeReceipt is null)
                    {
                        // Preserve the original unbound cleanup-over-body exception behavior.
                        await scope.DisposeAsync();
                    }
                    else
                    {
                        originalScopeReceipt.DisposeEntered = true;
                        try
                        {
                            // Receive the actual DI scope ValueTask and await it exactly once.
                            var actualScopeDisposal = scope.DisposeAsync();
                            originalScopeReceipt.ActualDisposeValueTask = actualScopeDisposal;
                            originalScopeReceipt.DisposeValueTaskReturned = true;
                            await actualScopeDisposal;
                            originalScopeReceipt.ManagedAwaitReturned = true;
                        }
                        catch (Exception actualScopeDisposeFailure)
                        {
                            OriginalDatabaseScopeDisposalFailure.Report(
                                originalScopeReceipt, issued!,
                                databaseOperationBound ? databaseOperationScope : null,
                                actualScopeDisposeFailure);
                            // Bound body FIRST is preserved; actual cleanup/report errors remain
                            // in the same packet/common owner before any AppWork/deferred log.
                            if (originalScopeBodyFailure is null)
                                throw;
                        }
                    }
                }
            }, timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Local database startup did not complete within {StartupTimeout.TotalSeconds:0} seconds.");
        }
    }

    public Task RunDeferredWorkAsync(CancellationToken ct = default)
    {
        var generation = _dataOperations.Generation;
        var request = _requests?.CaptureRequest(_originalInstance!);
        return _work is null
            ? RunDeferredWorkCoreAsync(ct, generation, request)
            : _work.RunAsync(token => RunDeferredWorkCoreAsync(token, generation, request), ct);
    }

    private async Task RunDeferredWorkCoreAsync(
        CancellationToken ct, long generation, IOriginalRequestCapture? request)
    {
        using (var contentManifest = CopyFinancialLiteracyManifest())
        {
            async Task SynchronizeAsync(
                IOriginalLocalDataOperationCoordinator? operationCoordinator,
                IOriginalLocalDataOperation? operationTicket,
                OriginalDatabaseScopeDisposalReceipt? operationDisposalReceipt,
                CancellationToken token)
            {
                if (contentManifest is null)
                    return;

                await using var operation = operationCoordinator is null
                    ? await _dataOperations.EnterAsync(token)
                    : await operationCoordinator.EnterAsync(operationTicket!, token);
                EnsureCurrentLifecycle(generation, token);
                request?.VerifyBeforeScopeResolution();
                var originalScopeReceipt = operationCoordinator is null ? null : operationDisposalReceipt
                    ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
                if (originalScopeReceipt is not null)
                    originalScopeReceipt.ScopeCreateEntered = true;
                AsyncServiceScope scope;
                try
                {
                    scope = _scopeFactory.CreateAsyncScope();
                }
                catch (Exception actualScopeCreateFailure)
                {
                    if (originalScopeReceipt is not null)
                    {
                        originalScopeReceipt.RawFirst ??= actualScopeCreateFailure;
                        originalScopeReceipt.ScopeCreateFailure ??= actualScopeCreateFailure;
                    }
                    throw;
                }
                if (originalScopeReceipt is not null)
                    originalScopeReceipt.ScopeCreateReturned = true;
                IOriginalDatabaseOperationScope? databaseOperationScope = null;
                var databaseOperationBound = false;
                Exception? originalScopeBodyFailure = null;
                try
                {
                    if (originalScopeReceipt is not null)
                    {
                        // Retain provider correspondence before resolving any SQL/native owner.
                        originalScopeReceipt.ActualScopeProvider = scope.ServiceProvider;
                        databaseOperationScope = scope.ServiceProvider
                            .GetRequiredService<IOriginalDatabaseOperationScope>();
                        databaseOperationScope.BindOriginalOperationOnce(operationTicket!, originalScopeReceipt);
                        databaseOperationBound = true;
                    }
                    if (request is not null)
                        await scope.ServiceProvider.GetRequiredService<IOriginalDatabaseScope>()
                            .OpenOriginalReadyRequestAsync(request, token);
                    var dbInit = scope.ServiceProvider.GetRequiredService<IDatabaseInitializationService>();
                    await dbInit.SynchronizeReferenceDataAsync(contentManifest, token);
                }
                catch (Exception actualBodyFailure)
                {
                    originalScopeBodyFailure = actualBodyFailure;
                    if (originalScopeReceipt is not null)
                    {
                        originalScopeReceipt.RawFirst ??= actualBodyFailure;
                        originalScopeReceipt.BodyFailure ??= actualBodyFailure;
                    }
                    databaseOperationScope?.RecordOriginalBodyFailure(actualBodyFailure);
                    throw;
                }
                finally
                {
                    if (originalScopeReceipt is null)
                    {
                        // Preserve the original unbound cleanup-over-body exception behavior.
                        await scope.DisposeAsync();
                    }
                    else
                    {
                        originalScopeReceipt.DisposeEntered = true;
                        try
                        {
                            // Receive the actual DI scope ValueTask and await it exactly once.
                            var actualScopeDisposal = scope.DisposeAsync();
                            originalScopeReceipt.ActualDisposeValueTask = actualScopeDisposal;
                            originalScopeReceipt.DisposeValueTaskReturned = true;
                            await actualScopeDisposal;
                            originalScopeReceipt.ManagedAwaitReturned = true;
                        }
                        catch (Exception actualScopeDisposeFailure)
                        {
                            OriginalDatabaseScopeDisposalFailure.Report(
                                originalScopeReceipt, operationTicket!,
                                databaseOperationBound ? databaseOperationScope : null,
                                actualScopeDisposeFailure);
                            // Bound body FIRST is preserved; actual cleanup/report errors remain
                            // in the same packet/common owner before any AppWork/deferred log.
                            if (originalScopeBodyFailure is null)
                                throw;
                        }
                    }
                }
            }

            if (_dataOperations is IOriginalLocalDataOperationCoordinator original &&
                original.HasOriginalOperationSource)
            {
                IOriginalLocalDataOperation? issued = null;
                var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
                // This real step Task includes its Task.Run, scope and catch/log tail.
                // The encompassing deferred AppWork Task keeps the manifest and later step.
                Func<Task> producer = () => RunDeferredStepAsync(
                    "Financial-literacy synchronization",
                    token => SynchronizeAsync(original, issued, scopeDisposalReceipt, token), ct);
                if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                    throw new InvalidOperationException("The original literacy operation could not be admitted.");
                Task? main;
                Exception? bindingFailure;
                try
                {
                    main = issued.InvokeOnce(producer, out bindingFailure);
                }
                catch
                {
                    try
                    {
                        var aborted = issued.TryAbortBeforeInvoke(out var actualNoEntryProof);
                        if (aborted && actualNoEntryProof is null)
                            issued.HoldOriginalFailure(new InvalidOperationException(
                                "The original abort returned no actual no-entry proof."));
                    }
                    catch
                    {
                        // The exact Desktop/common receiver retains the raw abort failure.
                        // Preserve the original Invoke exception; never manufacture a Main.
                    }
                    throw;
                }
                issued.ReceiveOriginalInvokeReturn(main, bindingFailure);
                await main!;
            }
            else
            {
                await RunDeferredStepAsync(
                    "Financial-literacy synchronization",
                    token => SynchronizeAsync(null, null, null, token), ct);
            }
        }

        await RunDeferredStepAsync(
            "Local notification reconciliation",
            async token =>
            {
                // Notifications acquire their own coordinated data scope; do not nest its gate.
                EnsureCurrentLifecycle(generation, token);
                request?.VerifyBeforeScopeResolution();
                await using var scope = _scopeFactory.CreateAsyncScope();
                // The original notification service enters its own gate. Carry this invocation
                // into that existing runner instead of nesting a gate or refreshing its capture.
                using var prelude = request is null ? null : scope.ServiceProvider
                    .GetRequiredService<IOriginalDatabasePrelude>().CarryOriginalPrelude(request);
                var notifications = scope.ServiceProvider.GetService<ILocalNotificationCoordinator>();
                if (notifications is not null)
                    await notifications.RefreshAsync(token);
            },
            ct);
    }

    private void EnsureCurrentLifecycle(long generation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (generation != _dataOperations.Generation)
            throw new OperationCanceledException(
                "The local data lifecycle changed before startup work began. Retry startup.", ct);
    }

    private MemoryStream? CopyFinancialLiteracyManifest()
    {
        MemoryStream? copy = null;
        try
        {
            using var assetStream = _assets.OpenFinancialLiteracyManifest();
            copy = new MemoryStream();
            assetStream.CopyTo(copy);
            copy.Position = 0;
            return copy;
        }
        catch (Exception ex)
        {
            copy?.Dispose();
            _logger.LogWarning(
                ex,
                "Financial-literacy manifest could not be opened; synchronization will retry next launch");
            return null;
        }
    }

    private async Task RunDeferredStepAsync(
        string operation,
        Func<CancellationToken, Task> step,
        CancellationToken ct)
    {
        try
        {
            await Task.Run(() => step(ct), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // App shutdown or an explicit caller cancellation is expected.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Operation} failed; it will retry next launch", operation);
        }
    }
}
