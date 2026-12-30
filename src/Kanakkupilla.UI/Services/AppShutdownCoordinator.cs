using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Desktop product order, invoked on UI. Its retained task is deliberately outside
/// the lifetime it drains. OS process termination offers no asynchronous guarantee.
/// </summary>
public sealed class AppShutdownCoordinator(
    IAppWorkLifetime work,
    IReadOnlyList<Action> retireUi,
    Func<Task> retireNavigation,
    Func<Task> disposeProvider,
    Action? releaseProfileLease = null)
{
    private TaskCompletionSource? _completion;
    private TaskCompletionSource? _childrenDrain;
    private Task? _providerDisposal;
    private Task? _childrenDrainBody;
    private Task? _providerTailBody;
    private Task? _compatibilityCloseBody;
    private IOriginalLocalDataOperationCoordinator? _originalDataOperations;
    private Task? _originalDataOperationDrain;
    private object? _originalDesktopProviderOwner;
    private readonly List<Exception> _childrenRetirementFailures = [];
    public bool IsQuiescent { get; private set; }
    // SAME complete managed close, including provider disposal and profile-release return.
    // Work quiescence alone precedes these tails and is not successful retirement.
    public Task? ActualRetirementTask => _completion?.Task;
    public Task? OriginalChildrenDrainBodyTask => _childrenDrainBody;
    public Task? OriginalProviderTailBodyTask => _providerTailBody;

    /// <summary>Defers this real Desktop graph's provider tail until its original loop returns.</summary>
    public void SelectOriginalDesktopProviderOwner(object actualOriginalDesktopOwner)
    {
        ArgumentNullException.ThrowIfNull(actualOriginalDesktopOwner);
        if (_originalDesktopProviderOwner is not null || _childrenDrain is not null || _completion is not null)
            throw new InvalidOperationException("The original Desktop provider owner cannot be selected now.");
        _originalDesktopProviderOwner = actualOriginalDesktopOwner;
    }

    /// <summary>Select the actual bound coordinator before any child retirement.</summary>
    public void SelectOriginalDataOperationOwner(IOriginalLocalDataOperationCoordinator actualCoordinator)
    {
        ArgumentNullException.ThrowIfNull(actualCoordinator);
        if (_originalDataOperations is not null || _childrenDrain is not null || _completion is not null)
            throw new InvalidOperationException("The original data-operation owner cannot be selected now.");
        _originalDataOperations = actualCoordinator;
        if (!actualCoordinator.HasOriginalOperationSource)
            throw new InvalidOperationException("The selected data coordinator has no original source.");
    }

    /// <summary>Retires UI/admission and joins actual work, excluding common final and DI.</summary>
    /// <remarks>
    /// Receive this SAME Task independently while the real loop is alive. A fault is
    /// not a successful child-drain receipt even when IsQuiescent is true. Failure and
    /// partial custody stay retained; no CompletedTask substitutes for failed drain.
    /// </remarks>
    public Task DrainOriginalChildrenAsync()
    {
        if (_childrenDrain is not null) return _childrenDrain.Task;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _childrenDrain = completion;
        _childrenDrainBody = DrainOriginalChildrenCoreAsync(completion);
        return completion.Task;
    }

    /// <summary>Actual outside-loop caller only, after its genuine common final/context outcome.</summary>
    /// <remarks>Task/identity checks are correspondence; the original root supplies native authority.</remarks>
    public Task CompleteOriginalDesktopProviderTailAsync(object sameOriginalDesktopOwner, Task actualReturnedCommonLifecycle)
    {
        if (!ReferenceEquals(sameOriginalDesktopOwner, _originalDesktopProviderOwner)
            || _childrenDrain is null || !_childrenDrain.Task.IsCompletedSuccessfully
            || _childrenDrainBody is null || !_childrenDrainBody.IsCompletedSuccessfully || !IsQuiescent
            || !actualReturnedCommonLifecycle.IsCompletedSuccessfully)
            throw new InvalidOperationException("The actual closed children/common return are unavailable.");
        if (_completion is not null) return _completion.Task;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _completion = completion;
        _providerTailBody = CompleteProviderTailAsync(completion, releaseLease: false);
        return completion.Task;
    }

    public Task CloseAsync()
    {
        if (_completion is not null) return _completion.Task;
        if (_originalDesktopProviderOwner is not null)
            throw new InvalidOperationException("The selected original Desktop owner must finish outside its actual loop.");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _completion = completion; // Reserve app close ownership before any reentrant callback.
        _compatibilityCloseBody = CloseCoreAsync(completion);
        return completion.Task;
    }

    private async Task DrainOriginalChildrenCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            var failures = _childrenRetirementFailures;
            var drain = work.CloseAdmission(); // Denial first, with no cancellation callbacks yet.
            if (_originalDataOperations is not null)
            {
                try
                {
                    // This independent caller cuts while the actual loop is alive.
                    // Receive the real common Task before any cancellation callbacks.
                    _originalDataOperationDrain = _originalDataOperations.CloseOriginalOperationAdmissionOnceAsync();
                }
                catch (Exception failure) { failures.Add(failure); }
            }
            foreach (var retire in retireUi)
            {
                try { retire(); }
                catch (Exception failure) { failures.Add(failure); }
            }
            Task? departure = null;
            try { departure = retireNavigation(); }
            catch (Exception failure) { failures.Add(failure); }
            try { await work.RequestStop(); }
            catch (Exception failure) { failures.Add(failure); }
            if (departure is not null)
            {
                try { await departure; }
                catch (Exception failure) { failures.Add(failure); }
            }
            // Refusal, timeout or cancellation of a caller is never producer quiescence.
            await drain;
            if (_originalDataOperations is not null)
            {
                if (_originalDataOperationDrain is null)
                    throw new AggregateException("Original data admission cutoff did not return its drain.", failures);
                try { await _originalDataOperationDrain; }
                catch (Exception failure)
                {
                    failures.Add(failure);
                    throw new AggregateException("Original data-operation retirement failed.", failures);
                }
            }
            IsQuiescent = true;
            if (failures.Count != 0)
                throw new AggregateException("Application child retirement failed.", failures);
            completion.TrySetResult();
        }
        catch (Exception failure) { completion.TrySetException(failure); }
    }

    private async Task CloseCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            try { await DrainOriginalChildrenAsync(); }
            catch (Exception) when (IsQuiescent)
            {
                // Compatibility: original UI/navigation/RequestStop failures still
                // attempt DI after actual work drain, but never release the lease.
                // Their ordered raw failures remain in _childrenRetirementFailures.
            }
            if (_childrenDrainBody is not null) await _childrenDrainBody;
            _providerTailBody = CompleteProviderTailAsync(completion);
            await _providerTailBody;
        }
        catch (Exception failure) { completion.TrySetException(failure); }
    }

    private async Task CompleteProviderTailAsync(TaskCompletionSource completion, bool releaseLease = true)
    {
        try
        {
            var failures = new List<Exception>(_childrenRetirementFailures);
            // DI may resume later siblings off UI and stop at the first disposal error.
            // Every UI-only retirement above was attempted on UI before this tail.
            try
            {
                _providerDisposal = disposeProvider();
                await _providerDisposal;
            }
            catch (Exception failure) { failures.Add(failure); }
            // Any failed resource retirement keeps the lease rather than admitting
            // another profile owner while custody remains uncertain.
            if (failures.Count == 0 && releaseLease)
            {
                try { releaseProfileLease?.Invoke(); }
                catch (Exception failure) { failures.Add(failure); }
            }
            if (failures.Count != 0) throw new AggregateException("Application retirement failed.", failures);
            completion.TrySetResult();
        }
        catch (Exception failure) { completion.TrySetException(failure); }
    }
}
