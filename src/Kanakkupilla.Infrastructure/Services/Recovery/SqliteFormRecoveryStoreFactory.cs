using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Core.Persistence;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.Recovery;

/// <summary>Memory reservations followed by the existing original scoped data operation.</summary>
/// <remarks>Requires the genuine configured original request and its continuously held host
/// frame. The missing production host supplier is not manufactured by this adapter.</remarks>
public sealed class SqliteFormRecoveryStoreFactory(
    ScopedDataOperationRunner runner, ProtectedDatabaseRequestCapture requests) : IFormRecoveryStoreFactory
{
    public string CreateRecordIdentity() => Guid.NewGuid().ToString("N");

    public IConditionalDocumentStore<FormRecoveryPayload<TInput>> Create<TInput>(
        FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
    {
        ArgumentNullException.ThrowIfNull(codec);
        ValidateSlot(slot);
        if (codec.Kind != slot.Kind || !string.Equals(codec.Context, slot.Context, StringComparison.Ordinal) || codec.FormatVersion != 1)
            throw new ArgumentException("The recovery codec does not match the original editor slot.", nameof(codec));
        var generation = runner.Generation;
        var original = requests.CaptureForInvocation(generation); // Memory only, before any queue.
        return new OwnedConditionalDocumentStore<FormRecoveryPayload<TInput>>(
            new Binding<TInput>(slot, codec, runner, requests, original, generation));
    }

    private static void ValidateSlot(FormRecoverySlot slot)
    {
        bool valid = slot.Kind == FormRecoveryKind.Finance
            ? slot.Context is FeatureIds.Income or FeatureIds.Emis or FeatureIds.Subscriptions or
                FeatureIds.RecurringExpenses or FeatureIds.RecurringInvestments or FeatureIds.RecurringSavings or FeatureIds.AccountFunding
            : (slot.Kind is FormRecoveryKind.Account or FormRecoveryKind.Budget or FormRecoveryKind.Goal or
                FormRecoveryKind.Transaction or FormRecoveryKind.Fx or FormRecoveryKind.Gateway) && slot.Context == "";
        if (!valid) throw new ArgumentException("The recovery slot is not a configured editor slot.", nameof(slot));
    }

    private sealed class Binding<TInput>(FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec,
        ScopedDataOperationRunner runner, ProtectedDatabaseRequestCapture requests,
        IOriginalRequestCapture original, long generation)
        : IOriginalConditionalDocumentBinding<FormRecoveryPayload<TInput>> where TInput : class
    {
        public object OriginalGeneration => original;

        public DocumentRefusal? RefuseBeforeProducer(object originalGeneration,
            IObservedDocumentState<FormRecoveryPayload<TInput>>? expected)
        {
            if (!ReferenceEquals(originalGeneration, original) || runner.Generation != generation)
                return DocumentRefusal.OwnerClosed;
            if (expected is not null && (expected is not Observation observed || !ReferenceEquals(observed.Owner, this)))
                return DocumentRefusal.BindingUnavailable;
            return null; // Actual original profile/request/connection admission is rechecked by the runner.
        }

        public FormRecoveryPayload<TInput> CaptureImmutablePayload(FormRecoveryPayload<TInput> borrowedPayload)
        {
            var bytes = Encode(borrowedPayload);
            var copy = codec.Decode(bytes);
            if (!bytes.AsSpan().SequenceEqual(Encode(copy)))
                throw new ArgumentException("The complete recovery payload did not round-trip exactly.", nameof(borrowedPayload));
            return copy;
        }

        public IOriginalDocumentProducer<DocumentReadOutcome<FormRecoveryPayload<TInput>>> ReserveOriginalRead(object originalGeneration)
        {
            RequireGeneration(originalGeneration);
            return Producer<DocumentReadOutcome<FormRecoveryPayload<TInput>>>.Create(runner, requests, original, generation,
                (store, recorder, ct) =>
                {
                    try
                    {
                        var result = store.Read(slot, recorder, ct);
                        var observed = Observe(result.Record!);
                        store.RevalidateOriginal(); // Recheck after the pure product codec callback.
                        return new(DocumentReadDisposition.Observed, observed, null);
                    }
                    catch (SqliteFormRecoveryDocumentStore.RecoveryRowException error)
                    { return new(DocumentReadDisposition.Refused, null, error.Refusal); }
                    catch (Exception error) when (IsMalformedPayload(error))
                    { return new(DocumentReadDisposition.Refused, null, DocumentRefusal.Malformed); }
                });
        }

        public IOriginalDocumentProducer<DocumentChangeOutcome<FormRecoveryPayload<TInput>>> ReserveOriginalChange(
            object originalGeneration, DocumentChangeRequest<FormRecoveryPayload<TInput>> immutableRequest)
        {
            RequireGeneration(originalGeneration);
            if (immutableRequest.Expected is not Observation expected || !ReferenceEquals(expected.Owner, this))
                throw new ArgumentException("The recovery observation was not issued by this original store.", nameof(immutableRequest));
            var retire = immutableRequest.Kind == DocumentChangeKind.Retire;
            if (!retire && !SqliteFormRecoveryDocumentStore.IsIdentity(immutableRequest.RecordIdentity!))
                throw new ArgumentException("The recovery record identity is not a fresh UUID candidate.", nameof(immutableRequest));
            var encoded = retire ? null : Encode(immutableRequest.ImmutablePayload!); // Complete copy before producer entry.
            return Producer<DocumentChangeOutcome<FormRecoveryPayload<TInput>>>.Create(runner, requests, original, generation,
                (store, recorder, ct) =>
                {
                    try
                    {
                        var result = store.Change(slot, expected.Raw, immutableRequest.RecordIdentity, encoded,
                            retire, recorder, ct);
                        if (result.Refusal is { } refusal)
                            return new(DocumentChangeDisposition.Refused, expected, null, refusal);
                        if (result.Change is DocumentChangeDisposition.Changed or DocumentChangeDisposition.Uncertain)
                            return new(result.Change.Value, expected, null, null);
                        var published = new Observation(this, result.Record!, retire ? null : immutableRequest.ImmutablePayload);
                        return new(result.Change!.Value, expected, published, null);
                    }
                    catch (SqliteFormRecoveryDocumentStore.RecoveryRowException error)
                    { return new(DocumentChangeDisposition.Refused, expected, null, error.Refusal); }
                });
        }

        private void RequireGeneration(object actual)
        {
            if (!ReferenceEquals(actual, original)) throw new InvalidOperationException("The original recovery generation changed.");
        }

        private byte[] Encode(FormRecoveryPayload<TInput> payload)
        {
            ArgumentNullException.ThrowIfNull(payload);
            var encoded = codec.Encode(payload) ?? throw new ArgumentException("The complete recovery envelope is missing.");
            if (encoded.Length is <= 0 or > FormRecoveryLimits.MaximumEnvelopeBytes)
                throw new ArgumentException("The complete recovery envelope exceeds the supported bound.");
            return encoded.ToArray();
        }

        private Observation Observe(SqliteFormRecoveryDocumentStore.Row raw)
        {
            if (raw.State != VersionedDocumentState.Active) return new(this, raw, null);
            var payload = codec.Decode(raw.Payload!);
            if (!raw.Payload!.AsSpan().SequenceEqual(Encode(payload)))
                throw new SqliteFormRecoveryDocumentStore.RecoveryRowException(DocumentRefusal.Malformed);
            return new(this, raw, payload);
        }

        private static bool IsMalformedPayload(Exception error)
            => error is System.Text.Json.JsonException or ArgumentException or FormatException or OverflowException;

        private sealed class Observation : IObservedDocumentState<FormRecoveryPayload<TInput>>
        {
            internal Observation(Binding<TInput> owner, SqliteFormRecoveryDocumentStore.Row raw,
                FormRecoveryPayload<TInput>? payload)
            {
                Owner = owner; Raw = raw;
                Record = new(raw.State, raw.Identity, raw.Revision, payload);
            }
            internal Binding<TInput> Owner { get; }
            internal SqliteFormRecoveryDocumentStore.Row Raw { get; } // Complete private byte comparison evidence.
            public object OriginalIssuer => Owner;
            public object OriginalGeneration => Owner.OriginalGeneration;
            public DocumentRecord<FormRecoveryPayload<TInput>> Record { get; }
        }
    }

    private sealed class Producer<TResult> : IOriginalDocumentProducer<TResult> where TResult : class
    {
        private readonly object gate = new();
        private readonly ScopedDataOperationRunner runner;
        private readonly ProtectedDatabaseRequestCapture requests;
        private readonly IOriginalRequestCapture original;
        private readonly long generation;
        private readonly Func<SqliteFormRecoveryDocumentStore, IDocumentOperationRecorder<TResult>, CancellationToken, TResult> execute;
        private Task<TResult>? fullTask;
        private Task<DocumentCloseDisposition>? closeTask;
        private Exception? firstBodyFailure;
        private bool bodyReturned;

        private Producer(ScopedDataOperationRunner runner, ProtectedDatabaseRequestCapture requests,
            IOriginalRequestCapture original, long generation,
            Func<SqliteFormRecoveryDocumentStore, IDocumentOperationRecorder<TResult>, CancellationToken, TResult> execute)
        { this.runner = runner; this.requests = requests; this.original = original; this.generation = generation; this.execute = execute; }

        internal static Producer<TResult> Create(ScopedDataOperationRunner runner, ProtectedDatabaseRequestCapture requests,
            IOriginalRequestCapture original, long generation,
            Func<SqliteFormRecoveryDocumentStore, IDocumentOperationRecorder<TResult>, CancellationToken, TResult> execute)
            => new(runner, requests, original, generation, execute);

        public Task<TResult> StartAsync(IDocumentOperationRecorder<TResult> recorder, CancellationToken admissionCancellation)
        {
            lock (gate) return fullTask ??= ExecuteAsync(recorder, admissionCancellation);
        }

        private async Task<TResult> ExecuteAsync(IDocumentOperationRecorder<TResult> recorder, CancellationToken ct)
        {
            recorder.RetainOriginalReceiver(this);
            recorder.RetainOriginalReceiver(runner);
            recorder.RetainOriginalReceiver(original);
            try
            {
                Task<TResult> actual;
                using (requests.CarryOriginal(original))
                    actual = runner.RunForCurrentLifecycleAsync<SqliteFormRecoveryDocumentStore, TResult>((store, token) =>
                    {
                        recorder.RetainOriginalReceiver(store);
                        try
                        {
                            var outcome = execute(store, recorder, token);
                            recorder.RetainKnownOutcome(outcome); // Before the runner's fallible DI/gate retirement.
                            bodyReturned = true;
                            return Task.FromResult(outcome);
                        }
                        catch (Exception error)
                        {
                            firstBodyFailure = error;
                            recorder.RecordFailure(DocumentFailureKind.Producer, null, store, error);
                            throw;
                        }
                    }, ct, generation);
                recorder.RetainOriginalReceiver(actual);
                return await actual.ConfigureAwait(false); // Includes actual scope and original gate closure.
            }
            catch (Exception error)
            {
                if (!ReferenceEquals(error, firstBodyFailure))
                    recorder.RecordFailure(bodyReturned || firstBodyFailure is not null
                        ? DocumentFailureKind.Cleanup : DocumentFailureKind.Producer, null, this, error);
                throw;
            }
        }

        public Task<DocumentCloseDisposition> CloseOnceAsync()
        {
            lock (gate) return closeTask ??= JoinOriginalAsync();
        }

        private async Task<DocumentCloseDisposition> JoinOriginalAsync()
        {
            var actual = fullTask;
            if (actual is null) return DocumentCloseDisposition.Unknown;
            try
            {
                await actual.ConfigureAwait(false);
                return DocumentCloseDisposition.OriginalManagedSequenceReturned;
            }
            catch
            {
                // A fault cannot prove which outer closures returned. Preserve the original
                // operation/error graph; no replay, replacement scope or synthetic close ACK.
                return DocumentCloseDisposition.Unknown;
            }
        }
    }
}
