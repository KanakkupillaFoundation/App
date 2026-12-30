using System.Text.Json;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Recovery;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    [Theory]
    [InlineData(FormRecoveryKind.Account, "")]
    [InlineData(FormRecoveryKind.Budget, "")]
    [InlineData(FormRecoveryKind.Goal, "")]
    [InlineData(FormRecoveryKind.Transaction, "")]
    [InlineData(FormRecoveryKind.Fx, "")]
    [InlineData(FormRecoveryKind.Gateway, "")]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.Income)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.Emis)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.Subscriptions)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.RecurringExpenses)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.RecurringInvestments)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.RecurringSavings)]
    [InlineData(FormRecoveryKind.Finance, FeatureIds.AccountFunding)]
    public async Task Recovery_real_request_store_accepts_exactly_configured_slots_and_full_raw_bytes(FormRecoveryKind kind, string context)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(kind, context);
        var codec = new RecoveryCodec(slot);
        var store = harness.Factory.Create(slot, codec);
        Assert.Equal(0, harness.Resolutions); // Factory/reservation is memory-only.
        var read = store.ReserveRead();
        Assert.Equal(0, harness.Resolutions);
        var first = await read.StartAsync();
        Assert.Equal(DocumentReadDisposition.Observed, first.Disposition);
        Assert.Equal(VersionedDocumentState.Absent, first.Observation!.Record.State);
        var payload = RecoveryPayload(" \tinvalid 1.. + opaque λ\r\n", 47.25m);
        var identity = harness.Factory.CreateRecordIdentity();
        var operation = store.ReserveReplace(first.Observation, identity, payload);
        var actual = operation.StartAsync();
        Assert.Same(actual, operation.StartAsync());
        var changed = await actual;
        Assert.Equal(DocumentChangeDisposition.ReplacedVerified, changed.Disposition);
        Assert.Equal(codec.Encode(payload), codec.Encode(changed.PublishedAndVerified!.Record.ImmutablePayload!));
        Assert.Equal(DocumentCloseDisposition.OriginalManagedSequenceReturned, operation.Evidence.CloseDisposition);
        Assert.True(fixture.Admission.CurrentChecks > 0); // Managed fixture admission only, never native evidence.
        Assert.Equal(codec.Encode(payload), RecoveryStoredPayload(fixture.Connection, slot));
    }

    [Fact]
    public async Task Recovery_stale_full_observation_never_overwrites_newer_bytes_with_equal_identity_and_revision()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(FormRecoveryKind.Account);
        var codec = new RecoveryCodec(slot);
        var store = harness.Factory.Create(slot, codec);
        var absent = (await store.ReserveRead().StartAsync()).Observation!;
        var kept = await store.ReserveReplace(absent, harness.Factory.CreateRecordIdentity(), RecoveryPayload("old", 1m)).StartAsync();
        var expected = kept.PublishedAndVerified!;
        var newer = codec.Encode(RecoveryPayload("  changed through another connection seam  ", 999m));
        await using (var other = SqlCipherTestRuntime.CreateConnection(fixture.Connection.ConnectionString))
        {
            await other.OpenAsync();
            using var command = other.CreateCommand();
            command.CommandText = "UPDATE RecoveryDocuments SET Payload=$payload WHERE Kind='Account' AND Context='';";
            command.Parameters.AddWithValue("$payload", newer);
            Assert.Equal(1, command.ExecuteNonQuery()); // Deliberately preserves identity/revision: complete payload must compare.
        }
        var stale = await store.ReserveReplace(expected, expected.Record.RecordIdentity!, RecoveryPayload("must not publish", 2m)).StartAsync();
        Assert.Equal(DocumentChangeDisposition.Changed, stale.Disposition);
        Assert.Null(stale.PublishedAndVerified);
        Assert.Equal(newer, RecoveryStoredPayload(fixture.Connection, slot));
    }

    [Fact]
    public async Task Recovery_discard_keeps_payload_free_tombstone_and_used_identity_history_across_later_activation()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(FormRecoveryKind.Goal);
        var store = harness.Factory.Create(slot, new RecoveryCodec(slot));
        var absent = (await store.ReserveRead().StartAsync()).Observation!;
        var firstIdentity = harness.Factory.CreateRecordIdentity();
        var kept = await store.ReserveReplace(absent, firstIdentity, RecoveryPayload("first private raw", 1m)).StartAsync();
        var retired = await store.ReserveRetire(kept.PublishedAndVerified!).StartAsync();
        Assert.Equal(DocumentChangeDisposition.RetiredVerified, retired.Disposition);
        Assert.Equal(VersionedDocumentState.Retired, retired.PublishedAndVerified!.Record.State);
        Assert.Null(retired.PublishedAndVerified.Record.ImmutablePayload);
        Assert.Null(RecoveryStoredPayload(fixture.Connection, slot));
        var secondIdentity = harness.Factory.CreateRecordIdentity();
        var second = await store.ReserveReplace(retired.PublishedAndVerified, secondIdentity, RecoveryPayload("second", 2m)).StartAsync();
        var secondRetired = await store.ReserveRetire(second.PublishedAndVerified!).StartAsync();
        var reused = await store.ReserveReplace(secondRetired.PublishedAndVerified!, firstIdentity, RecoveryPayload("forbidden reuse", 3m)).StartAsync();
        Assert.Equal(DocumentChangeDisposition.Refused, reused.Disposition);
        Assert.Null(reused.PublishedAndVerified);
        Assert.Equal(2L, RecoveryScalar(fixture.Connection, "SELECT COUNT(*) FROM RecoveryDocumentIdentities;"));
        Assert.Null(RecoveryStoredPayload(fixture.Connection, slot));
        // This asserts logical payload removal only; SQLite pages/WAL and earlier backups are not a forensic erase promise.
    }

    [Fact]
    public async Task Recovery_reservation_keeps_original_request_across_queued_replacement_and_never_resolves_a_new_scope()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(FormRecoveryKind.Budget);
        var store = harness.Factory.Create(slot, new RecoveryCodec(slot));
        var gate = await fixture.Coordinator.EnterAsync(CancellationToken.None);
        var operation = store.ReserveRead();
        Task<DocumentReadOutcome<FormRecoveryPayload<RecoveryInput>>>? original = null;
        Exception? assertion = null;
        try
        {
            original = operation.StartAsync();
            Assert.False(original.IsCompleted); Assert.Equal(0, harness.Resolutions);
            fixture.Replacements.InvalidateBeforeReplacement();
        }
        catch (Exception error) { assertion = error; }
        finally { await gate.DisposeAsync(); }
        Assert.NotNull(original);
        var failure = await Assert.ThrowsAsync<DocumentOperationFailureException>(() => original!);
        Assert.Same(operation.Evidence, failure.Evidence);
        if (assertion is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(assertion).Throw();
        Assert.Equal(0, harness.Resolutions);
        Assert.Same(original, operation.StartAsync());
        Assert.Equal(DocumentCloseDisposition.Unknown, operation.Evidence.CloseDisposition);
        Assert.Equal(0L, RecoveryScalar(fixture.Connection, "SELECT COUNT(*) FROM RecoveryDocuments;"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recovery_missing_technical_schema_is_failure_not_absence_or_implicit_creation(bool ensureCreatedOnly)
    {
        await using var fixture = await Fixture.CreateAsync(migrate: !ensureCreatedOnly);
        if (ensureCreatedOnly) await fixture.Context.Database.EnsureCreatedAsync();
        else
        {
            using var command = fixture.Connection.CreateCommand();
            command.CommandText = "DROP TABLE RecoveryDocuments; DROP TABLE RecoveryDocumentIdentities;";
            command.ExecuteNonQuery();
        }
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(FormRecoveryKind.Fx);
        var operation = harness.Factory.Create(slot, new RecoveryCodec(slot)).ReserveRead();
        var original = operation.StartAsync();
        var failure = await Assert.ThrowsAsync<DocumentOperationFailureException>(() => original);
        Assert.Same(operation.Evidence, failure.Evidence);
        Assert.Null(operation.ActualOutcome);
        Assert.NotNull(operation.Evidence.FirstFailure);
        Assert.Equal(0L, RecoveryScalar(fixture.Connection,
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('RecoveryDocuments','RecoveryDocumentIdentities');"));
    }

    [Fact]
    public async Task Recovery_postcommit_mismatch_retains_known_publication_but_never_returns_verified_checkpoint()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        var slot = new FormRecoverySlot(FormRecoveryKind.Account);
        var codec = new RecoveryCodec(slot);
        var store = harness.Factory.Create(slot, codec);
        var absent = (await store.ReserveRead().StartAsync()).Observation!;
        var foreignBytes = codec.Encode(RecoveryPayload("different writer after commit", 62m));
        var changed = false;
        fixture.Admission.OnCurrentCheck = () =>
        {
            if (changed) return;
            try { if (harness.CurrentContext?.Database.CurrentTransaction is not null) return; }
            catch (ObjectDisposedException) { return; } // A preceding scope is already fully closed.
            if (RecoveryScalar(fixture.Connection, "SELECT COUNT(*) FROM RecoveryDocuments;") != 1) return;
            using var command = fixture.Connection.CreateCommand();
            command.CommandText = "UPDATE RecoveryDocuments SET Payload=$payload WHERE Kind='Account' AND Context='';";
            command.Parameters.AddWithValue("$payload", foreignBytes);
            Assert.Equal(1, command.ExecuteNonQuery()); changed = true;
        };
        var operation = store.ReserveReplace(absent, harness.Factory.CreateRecordIdentity(), RecoveryPayload("original publication", 7m));
        try
        {
            var outcome = await operation.StartAsync();
            Assert.True(changed);
            Assert.Equal(DocumentChangeDisposition.Uncertain, outcome.Disposition);
            Assert.Null(outcome.PublishedAndVerified);
            Assert.True(Assert.Single(operation.Evidence.Phases, phase => phase.Phase == DocumentPhase.Publication).KnownEffect);
            Assert.Equal(foreignBytes, RecoveryStoredPayload(fixture.Connection, slot));
        }
        finally { fixture.Admission.OnCurrentCheck = null; }
    }

    [Fact]
    public async Task Recovery_account_editor_keeps_and_explicitly_resumes_raw_input_then_discards_without_saving_account()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var harness = new RecoveryHarness(fixture);
        using var uiWork = new AppWorkLifetime();
        var unlocked = new Kanakkupilla.UI.Services.AppLockState(TimeProvider.System);
        unlocked.Configure(false); // Explicit synthetic unlocked UI state; no native admission evidence.
        var slot = new FormRecoverySlot(FormRecoveryKind.Account);
        var accountsBefore = RecoveryScalar(fixture.Connection, "SELECT COUNT(*) FROM Accounts;");
        // Domain/navigation endpoints are deliberately absent: these draft commands
        // must use the real recovery factory, never enter account Save or navigation.
        var first = new Kanakkupilla.UI.ViewModels.AddEditAccountViewModel(null!, null!, uiWork, harness.Factory, unlocked)
        { Name = " \t ", InitialBalance = 17.25m, InitialBalanceText = " \tinvalid 1.. ,\r\n" };
        first.SelectedAccountTypeChoice = null;
        var raw = first.CaptureRawRecoveryInput();
        try
        {
            var draft = first.DraftRecovery; // The production VM supplies its actual source-generated Account codec.
            await draft.ReadCommand.ExecuteAsync(null);
            Assert.Null(draft.FirstFailure);
            await draft.KeepCommand.ExecuteAsync(null);
            Assert.Null(draft.FirstFailure);
            Assert.Equal(raw, draft.ObservedPayload!.ImmutableRawInput);
            var keptBytes = Assert.IsType<byte[]>(RecoveryStoredPayload(fixture.Connection, slot));
            using var identityCommand = fixture.Connection.CreateCommand();
            identityCommand.CommandText = "SELECT RecordIdentity FROM RecoveryDocuments WHERE Kind='Account' AND Context='';";
            var identity = Assert.IsType<string>(identityCommand.ExecuteScalar());
            var keptRevision = RecoveryScalar(fixture.Connection,
                "SELECT Revision FROM RecoveryDocuments WHERE Kind='Account' AND Context='';");
            Assert.Null(first.LastOriginalMutation);
            Assert.Null(first.LastOriginalAction);
            await first.OnNavigatedFromAsync();
            Assert.Null(first.CurrentRawRecovery);

            var next = new Kanakkupilla.UI.ViewModels.AddEditAccountViewModel(null!, null!, uiWork, harness.Factory, unlocked);
            var reopened = next.DraftRecovery;
            await reopened.ReadCommand.ExecuteAsync(null);
            Assert.Null(reopened.FirstFailure);
            Assert.True(reopened.CanResume);
            Assert.Equal(string.Empty, next.Name); // Read observes; it cannot automatically project or replay.
            Assert.Equal("0", next.InitialBalanceText);
            Assert.Equal(0m, next.InitialBalance);
            Assert.Equal(raw, reopened.ObservedPayload!.ImmutableRawInput);
            reopened.ResumeCommand.Execute(null);
            Assert.Null(reopened.FirstFailure);
            Assert.Equal(raw, next.CaptureRawRecoveryInput()); // Includes invalid whitespace and independent cached decimal.
            Assert.Equal(keptBytes, RecoveryStoredPayload(fixture.Connection, slot));
            Assert.Null(next.LastOriginalMutation);
            Assert.Null(next.LastOriginalAction);
            Assert.Null(next.LastOriginalDomainTask);

            await reopened.ReadCommand.ExecuteAsync(null); // A new current observation precedes Discard after Resume.
            await reopened.DiscardCommand.ExecuteAsync(null);
            Assert.Null(reopened.FirstFailure);
            Assert.False(reopened.CanResume);
            Assert.Null(reopened.ObservedPayload);
            Assert.Null(RecoveryStoredPayload(fixture.Connection, slot));
            Assert.Equal(identity, identityCommand.ExecuteScalar());
            Assert.Equal(keptRevision + 1, RecoveryScalar(fixture.Connection,
                "SELECT Revision FROM RecoveryDocuments WHERE Kind='Account' AND Context='';"));
            Assert.Equal(1L, RecoveryScalar(fixture.Connection,
                "SELECT COUNT(*) FROM RecoveryDocuments WHERE Kind='Account' AND Context='' AND State=2 AND Payload IS NULL;"));
            Assert.Equal(1L, RecoveryScalar(fixture.Connection,
                "SELECT COUNT(*) FROM RecoveryDocumentIdentities WHERE Kind='Account' AND Context='';"));
            Assert.Equal(raw, next.CaptureRawRecoveryInput()); // Discard does not alter the open financial form.
            Assert.Equal(accountsBefore, RecoveryScalar(fixture.Connection, "SELECT COUNT(*) FROM Accounts;"));
            Assert.Null(next.LastOriginalMutation);
            Assert.Null(next.LastOriginalAction);
            Assert.Null(next.LastOriginalDomainTask);
            await next.OnNavigatedFromAsync();
        }
        finally
        {
            await uiWork.CloseAsync();
            await uiWork.RequestStop();
        }
    }

    private sealed record RecoveryInput(string Text, decimal IndependentCachedValue);
    private static FormRecoveryPayload<RecoveryInput> RecoveryPayload(string text, decimal cache)
        => new(new(text, cache), 7, 3, [new(new("original submitted \t text", 5m), 4, 2, FormSubmissionDescription.FailedUnknown)]);

    private sealed class RecoveryCodec(FormRecoverySlot slot) : IFormRecoveryPayloadCodec<RecoveryInput>
    {
        public FormRecoveryKind Kind => slot.Kind;
        public string Context => slot.Context;
        public int FormatVersion => 1;
        public byte[] Encode(FormRecoveryPayload<RecoveryInput> payload) => JsonSerializer.SerializeToUtf8Bytes(payload);
        public FormRecoveryPayload<RecoveryInput> Decode(ReadOnlySpan<byte> bytes)
            => JsonSerializer.Deserialize<FormRecoveryPayload<RecoveryInput>>(bytes) ?? throw new JsonException();
    }

    private sealed class RecoveryHarness : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        private readonly AppWorkLifetime work = new();
        internal int Resolutions { get; private set; }
        internal KanakkupillaDbContext? CurrentContext { get; private set; }
        internal SqliteFormRecoveryStoreFactory Factory { get; }
        internal RecoveryHarness(Fixture fixture)
        {
            provider = new ServiceCollection()
                .AddScoped(_ =>
                {
                    Resolutions++;
                    var actual = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).Options);
                    CurrentContext = actual;
                    return actual;
                })
                .AddScoped(services => new DatabaseRequestConnection(services.GetRequiredService<KanakkupillaDbContext>(),
                    fixture.Requests, fixture.Baseline))
                .AddScoped<SqliteFormRecoveryDocumentStore>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            Factory = new(runner, fixture.Requests);
        }
        public async ValueTask DisposeAsync()
        {
            var errors = new List<Exception>();
            try { await work.CloseAsync(); } catch (Exception error) { errors.Add(error); }
            try { await provider.DisposeAsync(); } catch (Exception error) { errors.Add(error); }
            if (errors.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
            if (errors.Count > 1) throw new AggregateException(errors);
        }
    }

    private static byte[]? RecoveryStoredPayload(SqliteConnection connection, FormRecoverySlot slot)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Payload FROM RecoveryDocuments WHERE Kind=$kind AND Context=$context;";
        command.Parameters.AddWithValue("$kind", slot.Kind.ToString()); command.Parameters.AddWithValue("$context", slot.Context);
        return command.ExecuteScalar() is byte[] bytes ? bytes : null;
    }
    private static long RecoveryScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand(); command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
