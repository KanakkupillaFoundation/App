using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Thin source bridge to the same construction's real issued operations.</summary>
/// <remarks>
/// Configuration is not native admission. The common owner checks its real capture,
/// parent, lease and current source. Original SQL/native owners must still report
/// unsafe or unknown outcomes through the same issued ticket before diagnostics.
/// </remarks>
internal sealed class OriginalDarwinContinuingDataOperations(
    DarwinColdProfileConstruction construction,
    LocalDataOperationCoordinator coordinator) : IOriginalLocalDataOperationSource
{
    private int _configureClaimed, _configured, _openClaimed, _opened;
    private Task<IOriginalBaselineCapture>? _captureTask;
    private Task? _actualCloseTask;

    public object OriginalCoordinator => coordinator;

    public void ConfigureBeforeConstructOnce(int maximumPendingOperations,
        OriginalDarwinDevelopmentProfileOwner? sameDevelopmentOwner = null)
    {
        if (Interlocked.Exchange(ref _configureClaimed, 1) != 0)
            throw new InvalidOperationException("The original queued source configuration was already claimed.");
        // A Development owner already closed legacy publication on this coordinator.
        sameDevelopmentOwner?.RequireOriginalSourceConfiguration(this, coordinator);
        construction.ConfigureOriginalContinuingOperationsBeforeConstruct(coordinator, maximumPendingOperations);
        if (sameDevelopmentOwner is null) coordinator.BindOriginalOperationSourceOnce(this);
        Volatile.Write(ref _configured, 1);
    }

    public void OpenOnce(Task<IOriginalBaselineCapture> sameOriginalCaptureTask)
    {
        if (Volatile.Read(ref _configured) != 1 || Interlocked.Exchange(ref _openClaimed, 1) != 0)
            throw new InvalidOperationException("The original queued source cannot be opened now.");
        _captureTask = sameOriginalCaptureTask;
        ArgumentNullException.ThrowIfNull(sameOriginalCaptureTask);
        construction.OpenOriginalContinuingOperationsOnce(coordinator,
            _captureTask ?? throw new InvalidOperationException("The original capture Task was not received."));
        Volatile.Write(ref _opened, 1);
    }

    public bool TryReserveOriginalOperation(object sameOriginalCoordinator, object exactOriginalOperation,
        out IOriginalLocalDataOperation? issued)
    {
        issued = null;
        RequireCoordinator(sameOriginalCoordinator);
        ArgumentNullException.ThrowIfNull(exactOriginalOperation);
        // Allocate the portable receiver before common reservation can return a ticket.
        var receiver = new IssuedOperation(this);
        if (!construction.TryReserveOriginalContinuingOperation(coordinator, exactOriginalOperation,
                out receiver.CommonTicket)) return false;
        if (receiver.CommonTicket is null)
            throw new InvalidOperationException("The common owner returned no issued operation.");
        issued = receiver;
        return true;
    }

    public ValueTask<IAsyncDisposable> EnterOriginalOperationScopeAsync(object sameOriginalCoordinator,
        IOriginalLocalDataOperation sameIssuedOperation, CancellationToken ct = default)
    {
        RequireCoordinator(sameOriginalCoordinator);
        if (sameIssuedOperation is not IssuedOperation issued || !ReferenceEquals(issued.Source, this))
            throw new InvalidOperationException("The operation belongs to a different original source.");
        return issued.RequireTicket().EnterAsync(ct);
    }

    public Task CloseOriginalOperationAdmissionOnceAsync(object sameOriginalCoordinator)
    {
        RequireCoordinator(sameOriginalCoordinator);
        // Always enter the real common method: even a repeated close must check
        // original ancestry. A cached local Task must not bypass self-drain refusal.
        _actualCloseTask = construction.CloseOriginalContinuingOperationsOnceAsync();
        return _actualCloseTask;
    }

    private void RequireCoordinator(object sameOriginalCoordinator)
    {
        if (!ReferenceEquals(sameOriginalCoordinator, coordinator) || Volatile.Read(ref _opened) != 1)
            throw new InvalidOperationException("The original queued source is not open for this coordinator.");
    }

    private sealed class IssuedOperation(OriginalDarwinContinuingDataOperations source)
        : IOriginalLocalDataOperation
    {
        internal readonly OriginalDarwinContinuingDataOperations Source = source;
        internal OriginalContinuingProfileOperation? CommonTicket;
        private OperationAdmission.NoEntryProof? _actualNoEntryProof;
        private int _abortClaimed;
        private bool? _actualAbortResult;
        private Exception? _actualAbortFailure;
        private Exception? _actualHoldInput;
        private Exception? _actualHoldFailure;

        internal OriginalContinuingProfileOperation RequireTicket()
            => CommonTicket ?? throw new InvalidOperationException("The actual common ticket was not received.");

        public object OriginalOperation => RequireTicket().OriginalOperation;
        public Task? ActualBusinessTask => RequireTicket().ActualBusinessTask;

        public TTask? InvokeOnce<TTask>(Func<TTask?> originalProducer, out Exception? bindingFailure)
            where TTask : Task
        {
            ArgumentNullException.ThrowIfNull(originalProducer);
            if (!ReferenceEquals(originalProducer, OriginalOperation))
                throw new InvalidOperationException("Invoke must use the exact enrolled original producer.");
            return RequireTicket().InvokeOnce(originalProducer, out bindingFailure);
        }

        public void ReceiveOriginalInvokeReturn(Task? sameBusinessTask, Exception? sameBindingFailure)
            => RequireTicket().ReceiveOriginalInvokeReturn(sameBusinessTask, sameBindingFailure);

        public bool TryAbortBeforeInvoke(out object? actualCommonNoEntryProof)
        {
            try
            {
                if (Interlocked.CompareExchange(ref _abortClaimed, 1, 0) != 0)
                    throw new InvalidOperationException("The original abort attempt was already claimed.");
                _actualAbortResult = RequireTicket().TryAbortBeforeInvoke(out _actualNoEntryProof);
                actualCommonNoEntryProof = _actualNoEntryProof;
                return _actualAbortResult.Value;
            }
            catch (Exception actual)
            {
                // Preserve a pre-common wrapper failure as well as the common
                // owner's separately retained in-common failure before handback.
                _actualAbortFailure ??= actual;
                throw;
            }
        }

        public void HoldOriginalFailure(Exception actualError)
        {
            _actualHoldInput ??= actualError; // Raw input before even ticket validation.
            try { RequireTicket().HoldOriginalFailure(actualError); }
            catch (Exception actual)
            {
                _actualHoldFailure ??= actual;
                throw;
            }
        }
    }
}
