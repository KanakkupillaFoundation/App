using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Runs each complete coordinated scope away from the presentation caller.</summary>
public sealed class ScopedDataOperationRunner(
    IServiceScopeFactory scopeFactory,
    ILocalDataOperationCoordinator coordinator,
    IAppWorkLifetime? work = null,
    ProtectedDatabaseRequestCapture? requests = null)
{
    private readonly IAppWorkLifetime _work = work ?? new AppWorkLifetime();
    private readonly ProtectedDatabaseRequestCapture? _requests = requests;

    public Task RunPreludeAsync(Func<CancellationToken, Task> operation, CancellationToken ct)
    {
        var generation = coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        return _work.RunAsync(async token =>
        {
            EnsureCurrentLifecycle(generation, token);
            request?.VerifyBeforeScopeResolution();
            using var prelude = request is null ? null : _requests!.CarryOriginal(request);
            await operation(token).ConfigureAwait(false);
        }, ct);
    }

    public Task<T> RunPreludeAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        var generation = coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        return _work.RunAsync(async token =>
        {
            EnsureCurrentLifecycle(generation, token);
            request?.VerifyBeforeScopeResolution();
            using var prelude = request is null ? null : _requests!.CarryOriginal(request);
            return await operation(token).ConfigureAwait(false);
        }, ct);
    }

    internal void VerifyOriginalPrelude(long generation, CancellationToken ct)
    {
        EnsureCurrentLifecycle(generation, ct);
        _requests?.CaptureForInvocation(generation).VerifyBeforeScopeResolution();
    }

    /// <summary>Captures the same lifecycle authority used by this runner's gate.</summary>
    public long Generation => coordinator.Generation;

    /// <summary>
    /// Rejects a queued current-profile mutation if lock or owned-data replacement
    /// invalidated its caller before the operation acquired the gate.
    /// A mutation that already entered its scope retains its atomic write lifetime.
    /// A caller with an earlier secure-storage phase passes its original generation.
    /// </summary>
    public Task RunForCurrentLifecycleAsync<TService>(
        Func<TService, CancellationToken, Task> operation,
        CancellationToken ct,
        long? expectedGeneration = null) where TService : notnull
    {
        var generation = expectedGeneration ?? coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        if (coordinator is IOriginalLocalDataOperationCoordinator original &&
            original.HasOriginalOperationSource)
        {
            IOriginalLocalDataOperation? issued = null;
            var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
            Func<Task> producer = () =>
                _work.RunAsync(token => RunForCurrentLifecycleCoreAsync<TService>(operation, token, generation, request, original, issued, scopeDisposalReceipt), ct);
            if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                throw new InvalidOperationException("The original local-data operation could not be admitted.");
            // Do not replace a returned business Task with an observer, wait or wrapper.
            // A synchronous producer-prefix failure propagates with common custody held.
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
            return main!;
        }
        return _work.RunAsync(token => RunForCurrentLifecycleCoreAsync<TService>(operation, token, generation, request), ct);
    }

    private async Task RunForCurrentLifecycleCoreAsync<TService>(
        Func<TService, CancellationToken, Task> operation,
        CancellationToken ct,
        long generation,
        IOriginalRequestCapture? request,
        IOriginalLocalDataOperationCoordinator? original = null,
        IOriginalLocalDataOperation? issued = null,
        OriginalDatabaseScopeDisposalReceipt? scopeDisposalReceipt = null) where TService : notnull
    {
        await using var lease = original is null
            ? await coordinator.EnterAsync(ct).ConfigureAwait(false)
            : await original.EnterAsync(issued!, ct).ConfigureAwait(false);
        await Task.Run(async () =>
        {
            EnsureCurrentLifecycle(generation, ct);
            request?.VerifyBeforeScopeResolution();
            var originalScopeReceipt = original is null ? null : scopeDisposalReceipt
                ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
            if (originalScopeReceipt is not null)
                originalScopeReceipt.ScopeCreateEntered = true;
            AsyncServiceScope scope;
            try
            {
                scope = scopeFactory.CreateAsyncScope();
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
                {
                    var connection = scope.ServiceProvider.GetRequiredService<DatabaseRequestConnection>();
                    await connection.OpenAndVerifyAsync(request, ct).ConfigureAwait(false);
                    connection.VerifyActualRequestConnection(request);
                }
                var service = scope.ServiceProvider.GetRequiredService<TService>();
                await operation(service, ct).ConfigureAwait(false);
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
        }, ct).ConfigureAwait(false);
    }

    public Task RunAsync<TService>(
        Func<TService, CancellationToken, Task> operation,
        CancellationToken ct) where TService : notnull
    {
        var generation = coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        if (coordinator is IOriginalLocalDataOperationCoordinator original &&
            original.HasOriginalOperationSource)
        {
            IOriginalLocalDataOperation? issued = null;
            var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
            Func<Task> producer = () =>
                _work.RunAsync(token => RunCoreAsync<TService>(operation, token, generation, request, original, issued, scopeDisposalReceipt), ct);
            if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                throw new InvalidOperationException("The original local-data operation could not be admitted.");
            // Do not replace a returned business Task with an observer, wait or wrapper.
            // A synchronous producer-prefix failure propagates with common custody held.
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
            return main!;
        }
        return _work.RunAsync(token => RunCoreAsync<TService>(operation, token, generation, request), ct);
    }

    private async Task RunCoreAsync<TService>(
        Func<TService, CancellationToken, Task> operation,
        CancellationToken ct,
        long generation,
        IOriginalRequestCapture? request,
        IOriginalLocalDataOperationCoordinator? original = null,
        IOriginalLocalDataOperation? issued = null,
        OriginalDatabaseScopeDisposalReceipt? scopeDisposalReceipt = null) where TService : notnull
    {
        await using var lease = original is null
            ? await coordinator.EnterAsync(ct).ConfigureAwait(false)
            : await original.EnterAsync(issued!, ct).ConfigureAwait(false);
        // A free gate and SQLite's async APIs can both complete synchronously.
        // ConfigureAwait(false) alone therefore does not move work off the UI thread.
        await Task.Run(async () =>
        {
            EnsureCurrentLifecycle(generation, ct);
            request?.VerifyBeforeScopeResolution();
            var originalScopeReceipt = original is null ? null : scopeDisposalReceipt
                ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
            if (originalScopeReceipt is not null)
                originalScopeReceipt.ScopeCreateEntered = true;
            AsyncServiceScope scope;
            try
            {
                scope = scopeFactory.CreateAsyncScope();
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
                {
                    var connection = scope.ServiceProvider.GetRequiredService<DatabaseRequestConnection>();
                    await connection.OpenAndVerifyAsync(request, ct).ConfigureAwait(false);
                    connection.VerifyActualRequestConnection(request);
                }
                var service = scope.ServiceProvider.GetRequiredService<TService>();
                await operation(service, ct).ConfigureAwait(false);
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
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Qualifies queued current-profile exports and recovery before scope resolution,
    /// retaining the caller's generation across any preceding secure-storage phase.
    /// </summary>
    public Task<TResult> RunForCurrentLifecycleAsync<TService, TResult>(
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken ct,
        long? expectedGeneration = null) where TService : notnull
    {
        var generation = expectedGeneration ?? coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        if (coordinator is IOriginalLocalDataOperationCoordinator original &&
            original.HasOriginalOperationSource)
        {
            IOriginalLocalDataOperation? issued = null;
            var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
            Func<Task<TResult>> producer = () =>
                _work.RunAsync(token => RunForCurrentLifecycleCoreAsync<TService, TResult>(operation, token, generation, request, original, issued, scopeDisposalReceipt), ct);
            if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                throw new InvalidOperationException("The original local-data operation could not be admitted.");
            // Do not replace a returned business Task with an observer, wait or wrapper.
            // A synchronous producer-prefix failure propagates with common custody held.
            Task<TResult>? main;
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
        return _work.RunAsync(token => RunForCurrentLifecycleCoreAsync<TService, TResult>(operation, token, generation, request), ct);
    }

    private async Task<TResult> RunForCurrentLifecycleCoreAsync<TService, TResult>(
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken ct,
        long generation,
        IOriginalRequestCapture? request,
        IOriginalLocalDataOperationCoordinator? original = null,
        IOriginalLocalDataOperation? issued = null,
        OriginalDatabaseScopeDisposalReceipt? scopeDisposalReceipt = null) where TService : notnull
    {
        await using var lease = original is null
            ? await coordinator.EnterAsync(ct).ConfigureAwait(false)
            : await original.EnterAsync(issued!, ct).ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            EnsureCurrentLifecycle(generation, ct);
            request?.VerifyBeforeScopeResolution();
            var originalScopeReceipt = original is null ? null : scopeDisposalReceipt
                ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
            if (originalScopeReceipt is not null)
                originalScopeReceipt.ScopeCreateEntered = true;
            AsyncServiceScope scope;
            try
            {
                scope = scopeFactory.CreateAsyncScope();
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
                {
                    var connection = scope.ServiceProvider.GetRequiredService<DatabaseRequestConnection>();
                    await connection.OpenAndVerifyAsync(request, ct).ConfigureAwait(false);
                    connection.VerifyActualRequestConnection(request);
                }
                var service = scope.ServiceProvider.GetRequiredService<TService>();
                return await operation(service, ct).ConfigureAwait(false);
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
        }, ct).ConfigureAwait(false);
    }

    public Task<TResult> RunAsync<TService, TResult>(
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken ct) where TService : notnull
    {
        var generation = coordinator.Generation;
        var request = _requests?.CaptureForInvocation(generation);
        if (coordinator is IOriginalLocalDataOperationCoordinator original &&
            original.HasOriginalOperationSource)
        {
            IOriginalLocalDataOperation? issued = null;
            var scopeDisposalReceipt = new OriginalDatabaseScopeDisposalReceipt();
            Func<Task<TResult>> producer = () =>
                _work.RunAsync(token => RunCoreAsync<TService, TResult>(operation, token, generation, request, original, issued, scopeDisposalReceipt), ct);
            if (!original.TryReserveOriginalOperation(producer, out issued) || issued is null)
                throw new InvalidOperationException("The original local-data operation could not be admitted.");
            // Do not replace a returned business Task with an observer, wait or wrapper.
            // A synchronous producer-prefix failure propagates with common custody held.
            Task<TResult>? main;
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
        return _work.RunAsync(token => RunCoreAsync<TService, TResult>(operation, token, generation, request), ct);
    }

    private async Task<TResult> RunCoreAsync<TService, TResult>(
        Func<TService, CancellationToken, Task<TResult>> operation,
        CancellationToken ct,
        long generation,
        IOriginalRequestCapture? request,
        IOriginalLocalDataOperationCoordinator? original = null,
        IOriginalLocalDataOperation? issued = null,
        OriginalDatabaseScopeDisposalReceipt? scopeDisposalReceipt = null) where TService : notnull
    {
        await using var lease = original is null
            ? await coordinator.EnterAsync(ct).ConfigureAwait(false)
            : await original.EnterAsync(issued!, ct).ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            EnsureCurrentLifecycle(generation, ct);
            request?.VerifyBeforeScopeResolution();
            var originalScopeReceipt = original is null ? null : scopeDisposalReceipt
                ?? throw new InvalidOperationException("The original database scope disposal receipt is missing.");
            if (originalScopeReceipt is not null)
                originalScopeReceipt.ScopeCreateEntered = true;
            AsyncServiceScope scope;
            try
            {
                scope = scopeFactory.CreateAsyncScope();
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
                {
                    var connection = scope.ServiceProvider.GetRequiredService<DatabaseRequestConnection>();
                    await connection.OpenAndVerifyAsync(request, ct).ConfigureAwait(false);
                    connection.VerifyActualRequestConnection(request);
                }
                var service = scope.ServiceProvider.GetRequiredService<TService>();
                return await operation(service, ct).ConfigureAwait(false);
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
        }, ct).ConfigureAwait(false);
    }

    private void EnsureCurrentLifecycle(long generation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (generation != coordinator.Generation)
            throw new OperationCanceledException(
                "The local data lifecycle changed before this operation began. Reopen the screen and try again.", ct);
    }
}
