using System.Runtime.ExceptionServices;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.UI.Services;
using PresentationVisit = Kanakkupilla.UI.Services.PresentationVisit;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Retains one Account visit's original Tasks and its actual retirement.</summary>
internal sealed class AccountVisitWork
{
    // Preserve the existing request/command policy; this is accounting, not a new work queue.
    private readonly OperationAdmission _admission = new(int.MaxValue);
    private readonly object _gate = new();
    private readonly List<OriginalOperation> _operations = new();
    private readonly List<Retirement> _retirements = new();
    private readonly List<Exception> _cleanupFailures = new();
    private readonly List<(Task Actual, OperationCanceledException Outcome)> _canceledOutcomes = new();
    private TaskCompletionSource<bool>? _departure;
    private Task? _drain;
    private bool _cleanupStarted;
    private bool _heldRetirement;

    internal PresentationVisit Visit { get; } = new();
    internal LiveExchangeRateVisitBinding? RateBinding { get; set; }
    internal bool IsClosing { get { lock (_gate) return _departure is not null; } }

    internal Task Run(Func<Task> producer)
    {
        OperationAdmission.Reservation reservation;
        OriginalOperation operation;
        lock (_gate)
        {
            if (_departure is not null)
                throw new InvalidOperationException("The original Account visit is closing.");
            if (!_admission.TryReserve(out var reserved))
            {
                var refusal = new InvalidOperationException("The original Account visit cannot admit another operation.");
                _cleanupFailures.Add(refusal);
                throw refusal;
            }
            reservation = reserved;
            operation = new OriginalOperation(reservation);
            _operations.Add(operation);
        }

        return InvokeProducer(operation, producer);
    }

    private Task InvokeProducer(OriginalOperation operation, Func<Task> producer)
    {
        var reservation = operation.Reservation;
        try
        {
            Task actual;
            try { actual = producer(); }
            catch (Exception first)
            {
                operation.ProducerFailure = first;
                try { reservation.AbandonBeforeTask(); }
                catch (Exception cleanup)
                {
                    operation.SetupFailures.Add(cleanup);
                    throw new AggregateException(first, cleanup);
                }
                throw;
            }

            if (actual is null)
            {
                var failure = new InvalidOperationException("The original Account producer returned no Task.");
                operation.SetupFailures.Add(failure);
                // A returned null is not a synchronous producer throw. Keep the reservation held.
                throw failure;
            }

            // Core removes its Task reference at terminal; retain ours before any Bind bookkeeping.
            lock (_gate) operation.Actual = actual;
            try { reservation.Bind(actual); }
            catch (Exception setup)
            {
                operation.SetupFailures.Add(setup);
                if (!actual.IsCompleted)
                {
                    try { reservation.Bind(actual); }
                    catch (Exception retry) { operation.SetupFailures.Add(retry); }
                }
            }
            return actual;
        }
        finally { operation.Returned.TrySetResult(true); }
    }

    internal Task PrepareDeparture()
    {
        lock (_gate)
        {
            if (_departure is not null) return _departure.Task;
            // Publish the real cached result BEFORE cancellation, detach or presentation callouts.
            _departure = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _drain = _admission.CloseAdmission();
            return _departure.Task;
        }
    }

    internal void RetainRetirement(Task actual)
    {
        ArgumentNullException.ThrowIfNull(actual);
        var retirement = new Retirement { Actual = actual, Started = true };
        retirement.Returned.TrySetResult(true);
        lock (_gate) _retirements.Add(retirement);
    }

    internal void RetainChild(AccountWorkspaceDetailViewModel child)
    {
        lock (_gate)
            if (!_retirements.Any(item => ReferenceEquals(item.Child, child)))
                _retirements.Add(new Retirement { Child = child, Start = child.ClearForDepartureAsync });
    }

    internal void RetireChild(AccountWorkspaceDetailViewModel child)
    {
        RetainChild(child);
        Retirement original;
        lock (_gate) original = _retirements.First(item => ReferenceEquals(item.Child, child));
        StartRetirement(original);
    }

    internal Task CompleteDeparture(Action clear)
    {
        var actual = PrepareDeparture();
        lock (_gate)
        {
            if (_cleanupStarted) return actual;
            _cleanupStarted = true;
        }
        Cleanup(clear);
        StartRetirements();
        // This coordinator is not an admitted member and never awaits its own drain.
        _ = SettleDepartureAsync();
        return actual;
    }

    internal void Cleanup(Action cleanup)
    {
        try { cleanup(); }
        catch (Exception failure) { RecordFailure(failure); }
    }

    private void RecordFailure(Exception failure)
    {
        lock (_gate)
            if (!_cleanupFailures.Any(prior => ReferenceEquals(prior, failure))) _cleanupFailures.Add(failure);
    }

    private void StartRetirements()
    {
        Retirement[] pending;
        lock (_gate) pending = _retirements.Where(item => !item.Started).ToArray();
        foreach (var item in pending) StartRetirement(item);
    }

    private void StartRetirement(Retirement item)
    {
        lock (_gate)
        {
            if (item.Started) return;
            item.Started = true;
        }
        try
        {
            var actual = item.Start!();
            lock (_gate)
            {
                item.Actual = actual;
                if (actual is null) _heldRetirement = true;
            }
            if (actual is null)
                RecordFailure(new InvalidOperationException("The original Account retirement returned no Task."));
        }
        catch (Exception failure) { RecordFailure(failure); }
        finally { item.Returned.TrySetResult(true); }
    }

    private async Task SettleDepartureAsync()
    {
        try
        {
            await _drain!;
            // A producer may have synchronously reentered departure before returning its Task.
            // Once the drain settles, all its child registrations have also returned.
            StartRetirements();
            OriginalOperation[] operations;
            Retirement[] retirements;
            lock (_gate) { operations = _operations.ToArray(); retirements = _retirements.ToArray(); }
            foreach (var operation in operations) await operation.Returned.Task;
            foreach (var retirement in retirements) await retirement.Returned.Task;
            // Original operation/body outcomes precede setup and later departure cleanup.
            // Core's settled drain cannot preserve these outcomes or choose their FIRST for us.
            var outcomes = new List<Exception>();
            var observed = new HashSet<Task>();
            var cancellations = new List<(Task Actual, OperationCanceledException Outcome)>();
            var hasBodyFault = false;
            async Task ObserveAsync(Task original)
            {
                if (!observed.Add(original)) return;
                try { await original; }
                catch (OperationCanceledException canceled) when (original.IsCanceled)
                {
                    cancellations.Add((original, canceled));
                    outcomes.Add(canceled);
                }
                catch (Exception failure)
                {
                    hasBodyFault = true;
                    if (original.Exception is { } faults) outcomes.AddRange(faults.InnerExceptions);
                    else outcomes.Add(failure);
                }
            }
            foreach (var operation in operations)
            {
                if (operation.ProducerFailure is { } first) { outcomes.Add(first); hasBodyFault = true; }
                if (operation.Actual is { } original) await ObserveAsync(original);
            }
            foreach (var retirement in retirements)
                if (retirement.Actual is { } original) await ObserveAsync(original);
            Exception[] failures;
            bool onlyCancellation;
            lock (_gate)
            {
                _canceledOutcomes.AddRange(cancellations);
                if (_heldRetirement) return;
                var setup = operations.SelectMany(item => item.SetupFailures).ToArray();
                var ordered = outcomes.Concat(setup).Concat(_cleanupFailures).ToArray();
                onlyCancellation = cancellations.Count != 0 && !hasBodyFault
                    && setup.Length == 0 && _cleanupFailures.Count == 0;
                failures = ordered;
                // Release successful records only. Genuine canceled/faulted originals and their
                // separate outcomes remain owned even when later cleanup makes departure fault.
                _operations.RemoveAll(item => item.Actual?.IsCompletedSuccessfully == true
                    && item.ProducerFailure is null && item.SetupFailures.Count == 0);
                _retirements.RemoveAll(item => item.Actual?.IsCompletedSuccessfully == true);
            }
            if (onlyCancellation) _departure!.TrySetCanceled(cancellations[0].Outcome.CancellationToken);
            else if (failures.Length == 1) _departure!.TrySetException(failures[0]);
            else if (failures.Length > 1)
                _departure!.TrySetException(new AggregateException("Original Account retirement failed.", failures));
            else _departure!.TrySetResult(true);
        }
        catch (Exception failure)
        {
            RecordFailure(failure);
            // An unexpected coordinator failure is not proof that every original join returned.
            // Keep the cached retirement held, with its original failure and resources retained.
        }
    }

    internal static void PresentHandledError(Exception first, Action present)
    {
        try { present(); }
        catch (Exception presentation) { throw new AggregateException(first, presentation); }
    }

    internal static void RethrowBodyAndCleanup(Exception? first, List<Exception> cleanup)
    {
        if (first is not null)
        {
            if (cleanup.Count != 0) throw new AggregateException(new[] { first }.Concat(cleanup));
            ExceptionDispatchInfo.Capture(first).Throw();
        }
        if (cleanup.Count == 1) ExceptionDispatchInfo.Capture(cleanup[0]).Throw();
        if (cleanup.Count > 1) throw new AggregateException(cleanup);
    }

    private sealed class OriginalOperation(OperationAdmission.Reservation reservation)
    {
        internal OperationAdmission.Reservation Reservation { get; } = reservation;
        internal Task? Actual;
        internal Exception? ProducerFailure;
        internal List<Exception> SetupFailures { get; } = new();
        internal TaskCompletionSource<bool> Returned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Retirement
    {
        internal AccountWorkspaceDetailViewModel? Child;
        internal Func<Task>? Start;
        internal Task? Actual;
        internal bool Started;
        internal TaskCompletionSource<bool> Returned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
