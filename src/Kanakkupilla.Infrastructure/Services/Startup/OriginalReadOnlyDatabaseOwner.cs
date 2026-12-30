using System.Data;
using System.Text;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Services.Startup;

/// <summary>One actual existing SQLite connection and read transaction, with retained partials.</summary>
/// <remarks>No key creation, migration, repair, async open, reconnect or disposal grant.</remarks>
public sealed class OriginalReadOnlyDatabaseOwner
{
    private readonly IOriginalExistingReadOnlyDatabaseEnvironment _environment;
    private readonly string _path;
    private readonly int _maximumKeyBytes;
    private Action? _sourceUse, _sourceReturn;
    private SqliteConnection? _connection;
    private SQLitePCL.sqlite3? _handle;
    private SqliteTransaction? _transaction;
    private KanakkupillaDbContext? _metadata;
    private readonly List<SqliteCommand> _commands = [];
    private readonly List<SqliteDataReader> _readers = [];
    private readonly HashSet<object> _returnClaims = new(ReferenceEqualityComparer.Instance);
    private readonly List<Exception> _failures = [];
    private readonly List<OriginalSqlOperationOutcome> _actualOperations = [];
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<OriginalSqlOperationOutcome> _actualOperationView;
    private byte[]? _keyBytes;
    private string? _key;
    private bool _bound, _prepareClaimed, _prepared, _returnClaimed, _returned, _borrowing;
    private bool _openFactoryEntered, _openFactoryReturned, _transactionFactoryEntered, _transactionFactoryReturned;
    private bool _commandFactoryEntered, _commandFactoryReturned, _readerFactoryEntered, _readerFactoryReturned;
    private Task? _failedReturnTask;
    private Exception? _first;

    public OriginalReadOnlyDatabaseOwner(IOriginalExistingReadOnlyDatabaseEnvironment actualEnvironment,
        int maximumKeyBytes)
    {
        _actualOperationView = _actualOperations.AsReadOnly();
        _environment = actualEnvironment ?? throw new ArgumentNullException(nameof(actualEnvironment));
        _path = actualEnvironment.OriginalDatabasePath;
        if (string.IsNullOrWhiteSpace(_path) || !Path.IsPathFullyQualified(_path)
            || !StringComparer.Ordinal.Equals(Path.GetFullPath(_path), _path))
            throw new InvalidOperationException("The original absolute existing database path is unavailable.");
        if (maximumKeyBytes is < 1 or > 1048576) throw new ArgumentOutOfRangeException(nameof(maximumKeyBytes));
        _maximumKeyBytes = maximumKeyBytes;
    }

    public string OriginalDatabasePath => _path;
    /// <summary>Actual call history, including returned Dispose and unknown factory prefixes; no live-loan grant.</summary>
    public IReadOnlyList<OriginalSqlOperationOutcome> ActualOperationOutcomes => _actualOperationView;
    public SQLitePCL.sqlite3? ActualReceivedHandle => _handle;
    public string? ActualExistingPassphrase => _prepared ? _key
        : throw new InvalidOperationException("The actual existing store was not prepared.");
    public bool OriginalReadUseReturned => _returned && _first is null;

    public void BindOriginalSourceChecksOnce(Action sameSourceUse, Action sameSourceReturn)
    {
        if (_bound || _prepareClaimed) throw new InvalidOperationException("SQL source checks are already bound.");
        _sourceUse = sameSourceUse ?? throw new ArgumentNullException(nameof(sameSourceUse));
        _sourceReturn = sameSourceReturn ?? throw new ArgumentNullException(nameof(sameSourceReturn));
        _bound = true;
    }

    public void PrepareKeyedOnce(IOriginalExistingProviderKeyReadUse sameOriginalKeyUse)
    {
        ArgumentNullException.ThrowIfNull(sameOriginalKeyUse);
        ClaimPreparation();
        try
        {
            CheckUse();
            _keyBytes = new byte[_maximumKeyBytes];
            var count = sameOriginalKeyUse.CopyOriginalKeyBytesOnce(_keyBytes, 0);
            CheckUse();
            if (count < 1 || count > _keyBytes.Length) throw new InvalidOperationException("The existing key is absent or out of bounds.");
            _key = new UTF8Encoding(false, true).GetString(_keyBytes, 0, count);
            if (_key.Length == 0 || _key.IndexOf('\0') >= 0)
                throw new InvalidOperationException("The exact existing passphrase is invalid.");
            OpenOnce();
        }
        catch (Exception actual) { Remember(actual); throw; }
    }

    public void PrepareUnkeyedOnce()
    {
        ClaimPreparation();
        try { CheckUse(); OpenOnce(); }
        catch (Exception actual) { Remember(actual); throw; }
    }

    private void ClaimPreparation()
    {
        if (!_bound || _prepareClaimed || _returnClaimed) throw new InvalidOperationException("The original store preparation is spent.");
        _prepareClaimed = true;
        _environment.RequireOriginalCallingContext();
    }

    private void OpenOnce()
    {
        var builder = new SqliteConnectionStringBuilder
        { DataSource = _path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false };
        if (_key is not null) builder.Password = _key;
        CheckUse();
        SqlCipherRuntime.EnsureInitialized();
        CheckUse();
        _connection = InvokeOriginalFactory(OriginalSqlOperationKind.ConnectionConstruction, null,
            () => new SqliteConnection(builder.ToString())); // The call record retains the raw resource before returning it.
        CheckUse();
        _openFactoryEntered = true;
        InvokeOriginalAction(OriginalSqlOperationKind.Open, _connection, _connection.Open);
        _openFactoryReturned = true;
        _handle = InvokeOriginalFactory(OriginalSqlOperationKind.HandleRead, _connection, () => _connection.Handle)
            ?? throw new InvalidOperationException("The actual readonly SQLite handle is unavailable.");
        CheckUse();
        _transactionFactoryEntered = true;
        _transaction = InvokeOriginalFactory(OriginalSqlOperationKind.TransactionConstruction, _connection,
            () => _connection.BeginTransaction(deferred: true)); // BEGIN, never default BEGIN IMMEDIATE.
        _transactionFactoryReturned = true;
        CheckUse();
        // Establish this SAME read snapshot before any discovery/capture. No replacement connection.
        Read("SELECT count(*) FROM sqlite_master", _ => { });
        _prepared = true;
        CheckUse();
    }

    public void InvokeOriginalSynchronousRead(Action sameCallback)
    {
        ArgumentNullException.ThrowIfNull(sameCallback);
        RequirePrepared();
        if (_borrowing) throw new InvalidOperationException("The original synchronous SQL callback cannot reenter.");
        _borrowing = true;
        try { CheckUse(); sameCallback(); CheckUse(); }
        catch (Exception actual) { Remember(actual); throw; }
        finally { _borrowing = false; }
    }

    public void CheckOriginalContinuingRead()
    {
        RequirePrepared();
        CheckUse();
    }

    public StartupDisposition ObserveOriginalNonMigratingSchema()
    {
        RequirePrepared();
        CheckUse();
        // Metadata only; never use this context to open/query/migrate the cold store.
        _metadata ??= new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseApplicationModel().UseSqlite(_connection!.ConnectionString).Options);
        var known = _metadata.GetService<IMigrationsAssembly>().Migrations.Keys.ToHashSet(StringComparer.Ordinal);
        CheckUse();
        var history = false;
        var applicationTables = false;
        Read("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='__EFMigrationsHistory'), "
            + "EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name!='__EFMigrationsHistory')",
            r => { history = r.GetBoolean(0); applicationTables = r.GetBoolean(1); });
        if (!history)
            throw new InvalidOperationException("The existing store has no migration history; it is not a new profile.");
        var applied = new HashSet<string>(StringComparer.Ordinal);
        Read("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId", r =>
        {
            var id = r.GetString(0);
            if (!known.Contains(id) || applied.Count >= known.Count)
                throw new InvalidOperationException("The existing store has unknown or excessive migration history.");
            DatabaseMigrationHistory.AddAppliedMigration(applied, id);
        });
        DatabaseMigrationHistory.RequireCompatible(known, applied, applicationTables, requireHistory: true);
        CheckUse();
        var current = applied.SetEquals(known);
        if (current)
            Read("SELECT IsPinEnabled, PinHash FROM Users", r =>
            {
                if (r.GetBoolean(0) && (r.IsDBNull(1)
                    || !Argon2PinCredentialHasher.IsSupportedCredentialRepresentation(r.GetString(1))))
                    throw new InvalidOperationException("The enabled PIN credential representation is not supported.");
            });
        CheckUse();
        return current ? StartupDisposition.CurrentSchemaNoMigration
            : StartupDisposition.UpgradeRequiresVerifiedBaseline;
    }

    public void CheckOriginalPrivateOutputAndMarker()
    {
        RequirePrepared();
        CheckUse();
        _environment.CheckOriginalPrivateOutputPolicy(); // Actual complete private/output/recovery owner is mandatory.
        CheckUse();
        var marker = DatabaseFileRecovery.InspectColdExistingMarker(_path);
        if (marker is not null && !marker.Completed)
            throw new InvalidOperationException("The retained existing recovery original requires its real recovery owner.");
        CheckUse(); // Null marker is never complete absence or recovery proof.
    }

    public void CheckOriginalProviderRecovery(IOriginalBaselineReferenceCensus sameCensus,
        OriginalBaselineExistingKeySelection? sameSelection, bool validateCurrentPin)
    {
        ArgumentNullException.ThrowIfNull(sameCensus);
        RequirePrepared();
        CheckUse();
        sameCensus.CheckOriginalContinuingCensus();
        CheckUse();
        _environment.CheckOriginalProviderRecovery(sameCensus, sameSelection);
        CheckUse();
        if (validateCurrentPin)
            Read("SELECT IsPinEnabled, PinHash FROM Users", r =>
            {
                if (r.GetBoolean(0) && (r.IsDBNull(1)
                    || !Argon2PinCredentialHasher.IsSupportedCredentialRepresentation(r.GetString(1))))
                    throw new InvalidOperationException("The enabled PIN credential representation is not supported.");
            }); // Format/recoverability policy, never authentication or complete census by familiar key names.
        sameCensus.CheckOriginalContinuingCensus();
        CheckUse();
    }

    public void CheckOriginalKeyDelivery(IOriginalBaselineReferenceCensus census,
        OriginalBaselineExistingKeySelection sameSelection)
    {
        if (!_prepareClaimed || _prepared || _keyBytes is null || _key is not null || _openFactoryEntered)
            throw new InvalidOperationException("The genuine one-shot key destination phase is unavailable.");
        CheckUse();
        census.CheckOriginalContinuingCensus();
        _environment.CheckOriginalProviderRecovery(census, sameSelection);
        census.CheckOriginalContinuingCensus();
        CheckUse();
    }

    public void CheckOriginalProviderOperands(object owner, object instance, ulong version, object providerOwner, object provider)
    {
        CheckUse();
        _environment.CheckOriginalProviderOperands(owner, instance, version, providerOwner, provider);
        CheckUse();
    }

    private void Read(string sql, Action<SqliteDataReader> consume)
    {
        CheckUse();
        _commandFactoryEntered = true; _commandFactoryReturned = false;
        var command = InvokeOriginalFactory(OriginalSqlOperationKind.CommandConstruction, _connection,
            () => _connection!.CreateCommand());
        _commands.Add(command); _commandFactoryReturned = true;
        command.Transaction = _transaction;
        command.CommandText = sql;
        CheckUse();
        _readerFactoryEntered = true; _readerFactoryReturned = false;
        var reader = InvokeOriginalFactory(OriginalSqlOperationKind.ReaderConstruction, command, () => command.ExecuteReader());
        _readers.Add(reader); _readerFactoryReturned = true;
        CheckUse();
        while (reader.Read()) { CheckUse(); consume(reader); CheckUse(); }
        CheckUse();
        // Readers are kept until the actual read-use return; no using-hidden partials.
    }

    public void ReturnOriginalReadUseOnce()
    {
        if (_returnClaimed) throw new InvalidOperationException("The original SQL return is already claimed.");
        _returnClaimed = true;
        ReturnKnownResources();
        if (_first is not null) throw new AggregateException("The original readonly SQL graph remains held.", _failures);
        _returned = true;
    }

    public Task ReturnKnownFailedPartialsOnceAsync(Exception actualOriginalFirst)
    {
        ArgumentNullException.ThrowIfNull(actualOriginalFirst);
        if (_failedReturnTask is not null) return _failedReturnTask;
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _failedReturnTask = signal.Task; // Receive the actual cleanup outcome owner before any cleanup callback.
        Remember(actualOriginalFirst);
        try
        {
            if (_returnClaimed) throw new InvalidOperationException("The original SQL return was already entered.");
            _returnClaimed = true;
            ReturnKnownResources();
            // Existing FIRST is retained as failure; known Dispose returns do not settle hidden factories/native debt.
            signal.SetException(new AggregateException("Known SQL partials returned; the original failed graph remains held.", _failures));
        }
        catch (Exception later) { Remember(later); signal.TrySetException(new AggregateException(_failures)); }
        return _failedReturnTask;
    }

    private void ReturnKnownResources()
    {
        RequireOriginalContext();
        _sourceReturn!();
        _environment.RequireOriginalSqlReturn(this, _connection, _handle);
        if (_borrowing) throw new InvalidOperationException("An original synchronous read is still entered.");
        foreach (var reader in _readers.AsEnumerable().Reverse()) ReturnKnown(reader, reader.Dispose);
        foreach (var command in _commands.AsEnumerable().Reverse()) ReturnKnown(command, command.Dispose);
        if (_transaction is { } transaction) ReturnKnown(transaction, transaction.Dispose);
        if (_connection is { } connection) ReturnKnown(connection, connection.Dispose);
        if (_metadata is { } metadata) ReturnKnown(metadata, metadata.Dispose);
        if (_keyBytes is not null) Array.Clear(_keyBytes); // No claim to erase immutable strings or native copies.
        _environment.RequireOriginalSqlReturn(this, _connection, _handle);
        _sourceReturn!();
        RequireOriginalContext();
        if (_openFactoryEntered && !_openFactoryReturned || _transactionFactoryEntered && !_transactionFactoryReturned
            || _commandFactoryEntered && !_commandFactoryReturned || _readerFactoryEntered && !_readerFactoryReturned)
            Remember(new InvalidOperationException("An entered lower SQL factory did not return its complete resource graph."));
    }

    private void ReturnKnown(object actual, Action close)
    {
        if (!_returnClaims.Add(actual)) return;
        var actualReturn = RetainOriginalOperation(OriginalSqlOperationKind.ResourceDispose, actual);
        try
        {
            RequireOriginalContext();
            _environment.RequireOriginalSqlReturn(this, _connection, _handle);
            actualReturn.Enter();
            close();
            actualReturn.ReceiveReturn(actual); // BEFORE the post-close context check or another resource.
            RequireOriginalContext();
        }
        catch (Exception later) { actualReturn.ReceiveFailure(later); Remember(later); }
    }

    private OriginalSqlOperationOutcome RetainOriginalOperation(OriginalSqlOperationKind kind, object? receiver)
    {
        var actual = new OriginalSqlOperationOutcome(this, kind, receiver);
        _actualOperations.Add(actual); // Actual receiver before factory or return entry.
        return actual;
    }
    private T InvokeOriginalFactory<T>(OriginalSqlOperationKind kind, object? receiver, Func<T> originalFactory)
    {
        var actual = RetainOriginalOperation(kind, receiver);
        actual.Enter();
        try
        {
            var resource = originalFactory();
            actual.ReceiveReturn(resource);
            return resource;
        }
        catch (Exception failure) { actual.ReceiveFailure(failure); throw; }
    }
    private void InvokeOriginalAction(OriginalSqlOperationKind kind, object receiver, Action originalCall)
    {
        var actual = RetainOriginalOperation(kind, receiver);
        actual.Enter();
        try { originalCall(); actual.ReceiveReturn(receiver); }
        catch (Exception failure) { actual.ReceiveFailure(failure); throw; }
    }

    private void RequirePrepared()
    {
        if (!_prepared || _returnClaimed || _first is not null)
            throw _first ?? new InvalidOperationException("The same readonly store is not continuing.");
    }
    private void RequireOriginalContext()
    {
        _environment.RequireOriginalCallingContext();
    }
    private void CheckUse()
    {
        RequireOriginalContext();
        if (!_bound || _returnClaimed || _first is not null) throw _first ?? new InvalidOperationException("The original SQL owner is unavailable.");
        _sourceUse!();
        if (_returnClaimed || _first is not null) throw _first ?? new InvalidOperationException("The original SQL owner retired during source checking.");
        _environment.RequireOriginalSqlUse(this, _connection, _handle);
        RequireOriginalContext();
        if (_returnClaimed || _first is not null) throw _first ?? new InvalidOperationException("The original SQL owner retired during a callback.");
    }
    private void Remember(Exception actual)
    {
        _first ??= actual;
        if (!_failures.Any(e => ReferenceEquals(e, actual))) _failures.Add(actual);
    }
}
