using System.Runtime.ExceptionServices;
using System.Text;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;
using Innvt.Framework.Profile.Desktop.Storage;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using ISecureStorageService = Kanakkupilla.Application.Interfaces.Platform.ISecureStorageService;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>Actual configuration child producers on the SAME received continuing facade.</summary>
internal sealed class OriginalDarwinProtectedConfigurationWork(
    DarwinColdProfileConstruction construction, IOriginalContinuingCompoundProviderBinding binding,
    ISecureStorageService rawProvider, DesktopStorageNames hostNames,
    IOriginalDarwinConfigurationWorkInputs inputs) : IOriginalProtectedConfigurationWork
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly object _sync = new();
    private readonly List<Work> _held = [];
    public ISecureStorageService OriginalStorage => rawProvider;

    public void RequireOriginalRegistration(ISecureStorageService sameOriginalStorage)
    {
        if (!ReferenceEquals(rawProvider, sameOriginalStorage))
            throw new InvalidOperationException("The original protected provider changed.");
        inputs.RequireOriginalConfigurationBinding(construction, binding, rawProvider, hostNames);
    }

    public async Task<string?> ReadAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, CancellationToken ct = default)
        => (await RunAsync(actualWork, actualCaller, sameRequest, verifyCurrent, exactAccount,
            OriginalConfigurationCall.Read, null, ct).ConfigureAwait(false)).Value;

    public async Task WriteAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, string value, CancellationToken ct = default)
        => _ = await RunAsync(actualWork, actualCaller, sameRequest, verifyCurrent, exactAccount,
            OriginalConfigurationCall.Write, value ?? throw new ArgumentNullException(nameof(value)), ct).ConfigureAwait(false);

    public async Task<bool> RemoveAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, CancellationToken ct = default)
        => (await RunAsync(actualWork, actualCaller, sameRequest, verifyCurrent, exactAccount,
            OriginalConfigurationCall.Remove, null, ct).ConfigureAwait(false)).Removed;

    private Task<Result> RunAsync(IAppWorkLifetime work, object caller, IOriginalRequestCapture request,
        Action verifyCurrent, string account, OriginalConfigurationCall call, string? value, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(work); ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(verifyCurrent);
        if (account is not ("optional_gateway_configuration_v1" or "exchange_rate_api_configuration_v1"))
            throw new InvalidOperationException("This port owns only the two actual optional configuration accounts.");
        // This is the real independent parent task C; the existing service worker awaits it.
        // Existing RunAsync eager-prelude semantics are unchanged. Only our P/B bodies use latches.
        var actual = new Work(caller, request, verifyCurrent, account, call, value);
        lock (_sync) _held.Add(actual); // Retain BEFORE the actual parent's producer is invoked.
        try
        {
            actual.Parent = work.RunAsync(async token =>
            {
                await actual.ParentEntry.Task.ConfigureAwait(false);
                return await RunOwnedAsync(actual, work, caller, request, account, call, value, token).ConfigureAwait(false);
            }, ct);
            actual.ParentEntry.TrySetResult(); // The exact full C is retained before any P/B preparation.
            return actual.Parent;
        }
        catch (Exception failure)
        {
            actual.Remember(failure); actual.ParentEntry.TrySetCanceled();
            throw;
        }
    }

    private async Task<Result> RunOwnedAsync(Work actual, IAppWorkLifetime work, object caller, IOriginalRequestCapture request,
        string account, OriginalConfigurationCall call, string? value, CancellationToken ct)
    {
        try
        {
            actual.Check(); RequireOriginalRegistration(rawProvider); actual.Check();
            actual.Preparation = work.RunAsync(async token =>
            {
                await actual.PreparationEntry.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); actual.Check();
                actual.Child!.PrepareOriginalChildGraphOnce(); actual.Check();
            }, ct); // Retain actual P, including its real linked-token cleanup, before inspection.
            actual.Worker = work.RunAsync(async token =>
            {
                await actual.WorkerEntry.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); actual.Check();
                return await ExecuteAsync(actual, work, token).ConfigureAwait(false);
            }, ct); // Retain actual B before request construction/attachment/entry.
            if (actual.Preparation.IsCompleted || actual.Worker.IsCompleted)
                throw new InvalidOperationException("An actual preparation or scoped worker did not remain pending.");
            actual.Selection = inputs.CaptureOriginalConfigurationSelection(actual.Caller, request, actual,
                actual.Parent!, actual.Preparation, actual.Worker, actual.Call, actual.Account, actual.Value);
            actual.Check(); RequireOriginalRegistration(rawProvider); actual.Check();
            var selected = actual.Selection ?? throw new InvalidOperationException("Actual provider operation selection is missing.");
            if (selected.OriginalInputOwner is null || selected.MaximumValueBytes is < 1 or > 65536)
                throw new InvalidOperationException("Original bounded provider operands are unavailable.");
            // Only Read selects the source-owned conditional decode tail. Delete still requires presence.
            // A selection boolean or KnownNoEffectRefusal never proves an optional read was absent.
            if (call == OriginalConfigurationCall.Remove && !selected.OriginalExpectedPresent)
                throw new NotSupportedException("The current continuing provider cannot complete an absent delete here.");
            var creating = call == OriginalConfigurationCall.Write && !selected.OriginalExpectedPresent;
            if (creating ? (selected.OriginalCreationAccess is null) == (selected.OriginalCreationPolicyFacts is null)
                : selected.OriginalCreationAccess is not null || selected.OriginalCreationPolicyFacts is not null)
                throw new InvalidOperationException("Only the genuine explicit-create branch receives creation policy.");
            actual.ValueBytes = value is null ? [] : Utf8.GetBytes(value);
            if (actual.ValueBytes.Length > selected.MaximumValueBytes)
                throw new InvalidOperationException("The actual configuration exceeds its original bound.");
            var readConsumer = call == OriginalConfigurationCall.Read;
            var providerOwner = inputs.OriginalProtectedProviderOwner;
            actual.ProviderOwner = providerOwner;
            actual.Check();
            var recoveryOwner = inputs.OriginalContinuingRecoveryOwner;
            actual.RecoveryOwner = recoveryOwner;
            actual.Check();
            ArgumentNullException.ThrowIfNull(providerOwner); ArgumentNullException.ThrowIfNull(recoveryOwner);
            var target = new OriginalContinuingTargetRequest(actual, Utf8.GetBytes(hostNames.MacKeychainService), Utf8.GetBytes(account), 1024);
            var intentKind = call == OriginalConfigurationCall.Read ? OriginalCompoundIntentKind.PreserveCapturedFeatures
                : call == OriginalConfigurationCall.Remove ? OriginalCompoundIntentKind.IntentionalDelete
                : creating ? OriginalCompoundIntentKind.ExplicitFirstUse : OriginalCompoundIntentKind.ChangeConfigurationForward;
            var intent = readConsumer
                ? OriginalContinuingCompoundIntent.CreateOptionalProviderReadThenDomainDecode(caller, actual, intentKind,
                    0, [], new OriginalCompoundParticipant(providerOwner, rawProvider),
                    new OriginalCompoundParticipant(caller, actual), target)
                : new OriginalContinuingCompoundIntent(caller, actual, intentKind, 0, 1, 1, 1, [],
                    new[] { new OriginalCompoundParticipant(providerOwner, rawProvider) }, new[] { target },
                    new[] { new OriginalContinuingLeg(0, OriginalCompoundLegKind.Provider, 0, 0, -1) });
            actual.Request = new OriginalContinuingChildRequest(caller, request, actual, actual.Preparation,
                intent, recoveryOwner, OriginalContinuingRecoveryRetention.SourceOwnedCurrentPrefix,
                1, readConsumer ? 1 : 0, 0, readConsumer ? 1 : 0);
            actual.Check(); RequireOriginalRegistration(rawProvider); actual.Check();
            var disposition = binding.TryReserveOriginalChild(actual.Request, out var received);
            actual.Child = received; // Receive every actual handle BEFORE any opaque check or validation.
            actual.Compound = received as IOriginalContinuingCompoundProviderOperation;
            actual.OptionalRead = readConsumer ? received as IOriginalContinuingOptionalReadThenDecodeOperation : null;
            actual.Check();
            if (disposition != OriginalCompoundReservationDisposition.AdmittedMemoryOnly
                || received is null || actual.Compound is null || readConsumer && actual.OptionalRead is null)
                throw new InvalidOperationException("The actual continuing child was not admitted; no raw fallback is permitted.");
            actual.PreparationEntry.TrySetResult();
            await actual.Preparation.ConfigureAwait(false);
            actual.Check();
            received.CompleteOriginalPreparationReturnOnce(); actual.Check();
            received.AttachOriginalFullTask(actual, actual.Worker); actual.Check();
            actual.WorkerEntry.TrySetResult();
            var result = await actual.Worker.ConfigureAwait(false);
            actual.Check();
            received.EndOriginalChildUseOnce(); // Independent C, after actual P/B, never inside attached B.
            actual.EndReturned = true;
            actual.Check();
            lock (_sync) _held.Remove(actual);
            return result;
        }
        catch (Exception first)
        {
            actual.Remember(first);
            // Gates release only the real failed producers; they are never supplied as full tasks.
            actual.PreparationEntry.TrySetException(first); actual.WorkerEntry.TrySetException(first);
            actual.DomainEntry.TrySetException(first);
            if (actual.Preparation is { } p) try { await p.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            if (actual.Worker is { } b) try { await b.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            if (actual.Domain is { } d) try { await d.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            // Observe failed handoff signals too, even if admission refused before a real body awaited them.
            try { await actual.PreparationEntry.Task.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            try { await actual.WorkerEntry.Task.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            try { await actual.DomainEntry.Task.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            ExceptionDispatchInfo.Capture(actual.First!).Throw();
            throw;
        }
        finally
        {
            if (actual.ValueBytes is { } bytes) Array.Clear(bytes);
            // Failure/partial receipts, actual tasks and any failed read return remain rooted in _held.
            // A local End or outer C completion never certifies global provider/native settlement.
        }
    }

    private async Task<Result> ExecuteAsync(Work actual, IAppWorkLifetime work, CancellationToken ct)
    {
        var selected = actual.Selection!; var child = actual.Compound!;
        actual.Check(); child.BeginOriginalLeg(0); actual.Check();
        var token = child.ReadOriginalTargetToken(0); actual.Token = token; actual.Check();
        var kind = actual.Call == OriginalConfigurationCall.Read ? OriginalProviderEpochKind.ReadExisting
            : actual.Call == OriginalConfigurationCall.Remove ? OriginalProviderEpochKind.DeleteCapturedExisting
            : selected.OriginalExpectedPresent ? OriginalProviderEpochKind.ReplaceCapturedExisting : OriginalProviderEpochKind.CreateAbsentExplicit;
        actual.EpochRequest = new OriginalContinuingProviderEpochRequest(kind, 0, token, token.SourceStateRevision,
            selected.OriginalInputOwner, selected.MaximumValueBytes, actual.ValueBytes!,
            selected.OriginalCreationAccess, selected.OriginalCreationPolicyFacts);
        actual.Observation = child.ExecuteOriginalProviderEpoch(0, 0, actual.EpochRequest);
        actual.Check();
        var observed = actual.Observation;
        if (observed.FirstFailure is not null) ExceptionDispatchInfo.Capture(observed.FirstFailure).Throw();
        if (observed.LaterFailure is not null) ExceptionDispatchInfo.Capture(observed.LaterFailure).Throw();
        if (!ReferenceEquals(observed.OriginalOwnerFrame, actual.ProviderOwner)
            || !ReferenceEquals(observed.OriginalOperation, actual) || !ReferenceEquals(observed.ActualTask, actual.Worker)
            || observed.OriginalReceiver is null || !ReferenceEquals(observed.ActualResult, observed.OriginalReceiver)
            || observed.Unknown || !observed.SourceCompleted || !observed.CFClosed
            || !observed.NativeEntered || !observed.NativeReturned || !observed.GateAcquired || !observed.GateWaitReturned
            || !observed.GateReleaseReturned || !observed.NativeStatusReceived
            || observed.Disposition != OriginalCompoundDisposition.KnownOrderedReturn)
            throw new InvalidOperationException("The exact native provider outcome does not corroborate the original selection.");
        if (actual.Call != OriginalConfigurationCall.Read)
        {
            if (observed.NativeStatus != 0)
                throw new InvalidOperationException("The exact native provider outcome does not corroborate the original selection.");
            return new Result(null, actual.Call == OriginalConfigurationCall.Remove);
        }
        var optionalRead = actual.OptionalRead
            ?? throw new InvalidOperationException("The original optional read operation is unavailable.");
        actual.OptionalReadReceipt = optionalRead.ReadOriginalOptionalReadReceipt(0);
        actual.Check(); // Retain the exact source-owned branch receipt BEFORE opaque currentness checks.
        var receipt = actual.OptionalReadReceipt
            ?? throw new InvalidOperationException("The source-owned optional read receipt is unavailable.");
        optionalRead.CheckOriginalOptionalReadReceiptCurrent(receipt);
        actual.Check(); // The source receipt check can invoke original resource/sensitive-reader callbacks.
        actual.OptionalReadToken = receipt.SourceTargetToken;
        var presence = receipt.Presence;
        var tail = receipt.DomainTailState;
        if (actual.OptionalReadToken.OriginalTargetGenerationId != token.OriginalTargetGenerationId
            || actual.OptionalReadToken.SourceStateRevision <= actual.EpochRequest.ExpectedStateRevision
            || observed.EpochIndex != 0 || observed.TargetIndex != 0
            || observed.Version != actual.EpochRequest.ExpectedStateRevision)
            throw new InvalidOperationException("The optional read receipt does not belong to this exact current target revision.");
        if (presence == OriginalOptionalProviderReadPresence.ObservedAbsent)
        {
            if (selected.OriginalExpectedPresent || tail != OriginalOptionalDomainTailState.NotEnteredBecauseObservedAbsent
                || observed.NativeStatus != -25300 || observed.ReadbackReceived)
                throw new InvalidOperationException("The source-owned absent read does not corroborate the original selection.");
            // The source sealed this declared tail without entering a Domain call or creating its Task.
            return new Result(null, false);
        }
        if (presence != OriginalOptionalProviderReadPresence.Present || tail != OriginalOptionalDomainTailState.Required
            || !selected.OriginalExpectedPresent || observed.NativeStatus != 0 || !observed.ReadbackReceived)
            throw new InvalidOperationException("The source-owned present read does not corroborate the original selection.");
        try
        {
            actual.Domain = work.RunAsync(async token =>
            {
                await actual.DomainEntry.Task.ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); actual.Check();
                return CopyRead(actual);
            }, ct); // Actual D, including AppWork linked-CTS cleanup; retained before attachment.
            if (actual.Domain.IsCompleted)
                throw new InvalidOperationException("The actual domain/read worker did not remain pending.");
            child.BeginOriginalLeg(1); actual.Check();
            child.ReceiveOriginalParticipantReceipt(1, actual, actual.Domain); actual.Check();
            actual.Consumer = child.AttachOriginalScopedConsumerOnce(0, 0, actual.Caller, actual,
                actual, actual.Domain); actual.Check();
            actual.DomainEntry.TrySetResult();
            var result = await actual.Domain.ConfigureAwait(false);
            actual.DomainResult = result; // Receive the actual D result BEFORE the next opaque check.
            actual.Check();
            // D is terminal with read-use/CTS cleanup; encompassing attached B is STILL pending.
            // This is the actual entered Domain participant, using the SAME compound operation.
            child.ReceiveOriginalParticipantOutcome(1, new OriginalCompoundLegObservation(actual.Caller, actual,
                actual, actual.Domain, result, null, null, OriginalCompoundDisposition.KnownOrderedReturn,
                true, true, true, true, true, false));
            actual.Check();
            return result;
        }
        catch (Exception first)
        {
            actual.Remember(first); actual.DomainEntry.TrySetException(first);
            if (actual.Domain is { } d) try { await d.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            try { await actual.DomainEntry.Task.ConfigureAwait(false); } catch (Exception later) { actual.Remember(later); }
            ExceptionDispatchInfo.Capture(actual.First!).Throw();
            throw;
        }
    }

    private static Result CopyRead(Work actual)
    {
        byte[]? copy = null; Exception? first = null;
        try
        {
            actual.ReadUse = actual.Compound!.BorrowOriginalEpochReadUseOnce(0, actual.Consumer!);
            actual.Check(); // The received raw reader is already inside its original return owner.
            var reader = actual.ReadUse ?? throw new InvalidOperationException("The actual read-use was not received.");
            var count = reader.ReceivedByteCount; actual.Check();
            if (count < 0 || count > actual.Selection!.MaximumValueBytes) throw new InvalidOperationException("The actual read exceeds its bound.");
            copy = new byte[count];
            if (reader.CopyOriginalReceivedBytes(copy) != count) throw new InvalidOperationException("The actual protected read copy was incomplete.");
            actual.Check();
            return new Result(Utf8.GetString(copy), false);
        }
        catch (Exception failure) { first = failure; actual.Remember(failure); throw; }
        finally
        {
            if (copy is not null) Array.Clear(copy);
            if (actual.ReadUse is { } reader)
            {
                try { reader.ReturnOriginalReadUseOnce(); }
                catch (Exception later)
                {
                    actual.Remember(later);
                    if (first is null) throw;
                }
            }
        }
    }

    private sealed record Result(string? Value, bool Removed);
    private sealed class Work(object caller, IOriginalRequestCapture request, Action verifyCurrent,
        string account, OriginalConfigurationCall call, string? value)
    {
        internal readonly object Caller = caller;
        internal readonly OriginalConfigurationCall Call = call;
        internal readonly string Account = account;
        internal readonly string? Value = value;
        internal readonly TaskCompletionSource ParentEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<Result>? Parent;
        internal readonly TaskCompletionSource PreparationEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource WorkerEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task? Preparation;
        internal Task<Result>? Worker;
        internal readonly TaskCompletionSource DomainEntry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<Result>? Domain;
        internal Result? DomainResult;
        internal OriginalDarwinConfigurationSelection? Selection;
        internal object? ProviderOwner, RecoveryOwner;
        internal byte[]? ValueBytes;
        internal OriginalContinuingChildRequest? Request;
        internal IOriginalContinuingProviderChild? Child;
        internal IOriginalContinuingCompoundProviderOperation? Compound;
        internal IOriginalContinuingOptionalReadThenDecodeOperation? OptionalRead;
        internal OriginalContinuingOptionalReadReceipt? OptionalReadReceipt;
        internal OriginalContinuingTargetToken? OptionalReadToken;
        internal OriginalContinuingTargetToken? Token;
        internal OriginalContinuingProviderEpochRequest? EpochRequest;
        internal OriginalProviderEpochObservation Observation;
        internal IOriginalContinuingProviderConsumer? Consumer;
        internal IOriginalProtectedProviderReadUse? ReadUse;
        internal bool EndReturned;
        internal Exception? First;
        internal readonly List<Exception> Later = [];
        internal void Check() { request.VerifyBeforeScopeResolution(); verifyCurrent(); }
        internal void Remember(Exception failure)
        { if (First is null) First = failure; else if (!ReferenceEquals(First, failure) && !Later.Any(e => ReferenceEquals(e, failure))) Later.Add(failure); }
    }
}
