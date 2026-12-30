using System.Buffers.Binary;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Contracts.Crypto;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Creates portable encrypted backups and restores them through a validated staging database.
/// </summary>
public sealed class BackupService : IBackupService
{
    private const int LegacyFormatVersion = 1;
    private const int CurrentFormatVersion = 2;
    private const int MinimumRecoveryPasswordLength = 12;
    private const int ChunkSize = 64 * 1024;
    private const int TagSize = 16;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int NoncePrefixSize = 8;
    private const int HeaderChecksumSizeV1 = 32;
    private const int HeaderChecksumSizeV2 = 64;
    private const int MaxHeaderSizeV1 = 4096;
    private const int MaxHeaderSizeV2 = 32768;
    private const int KdfMemorySizeKiB = 19 * 1024;
    private const int KdfIterations = 2;
    private const int KdfParallelism = 1;
    private const int PqcMasterIkmSize = 64;
    private const byte KdfAlgorithmArgon2Id = 1;
    private const byte KdfVersion = 19;
    private const byte PqcSchemeHybridKemMlDsa87 = 1;
    private const int RetainedSafetyBackupCount = 3;
    private const long StorageSafetyMargin = 8 * 1024 * 1024;
    private static readonly byte[] MagicV1 = "KNKPBAK1"u8.ToArray();
    private static readonly byte[] MagicV2 = "KNKPBAK2"u8.ToArray();
    private static readonly byte[] PqcBackupContext = "kanakkupilla-backup-v1"u8.ToArray();
    private static readonly byte[] KemSeedHkdfInfo = "kanakkupilla-backup-v1\0ml-kem-1024-seed"u8.ToArray();
    private static readonly byte[] DsaSeedHkdfInfo = "kanakkupilla-backup-v1\0ml-dsa-87-seed"u8.ToArray();

    private readonly KanakkupillaDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, long> _getAvailableBytes;
    private readonly ILocalDataOperationCoordinator? _coordinator;
    private readonly IStatementImportPreviewLifetime? _previews;
    private readonly DatabaseReplacementGeneration? _replacements;
    private readonly DatabaseRequestConnection? _request;
    private readonly IPqcCryptoProvider _pqcCrypto;

    public BackupService(KanakkupillaDbContext db, TimeProvider timeProvider,
        ILocalDataOperationCoordinator? coordinator = null,
        IStatementImportPreviewLifetime? previews = null,
        DatabaseReplacementGeneration? replacements = null,
        DatabaseRequestConnection? request = null,
        IPqcCryptoProvider? pqcCrypto = null)
        : this(db, timeProvider, GetAvailableBytes, coordinator, previews, replacements, request, pqcCrypto)
    {
    }

    internal BackupService(
        KanakkupillaDbContext db,
        TimeProvider timeProvider,
        Func<string, long> getAvailableBytes,
        ILocalDataOperationCoordinator? coordinator = null,
        IStatementImportPreviewLifetime? previews = null,
        DatabaseReplacementGeneration? replacements = null,
        DatabaseRequestConnection? request = null,
        IPqcCryptoProvider? pqcCrypto = null)
    {
        _db = db;
        _timeProvider = timeProvider;
        _getAvailableBytes = getAvailableBytes;
        _coordinator = coordinator;
        _previews = previews;
        _replacements = replacements;
        _request = request;
        _pqcCrypto = pqcCrypto ?? new BouncyCastlePqcCryptoProvider(preferNativeNet10: true);
    }

    public async Task<BackupMetadata> ExportAsync(
        Stream destination,
        string recoveryPassword,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
            throw new ArgumentException("The backup destination must be writable.", nameof(destination));

        ValidateNewRecoveryPassword(recoveryPassword);
        EnsureRelationalDatabase();

        _request?.RevalidateAtEffect();
        var dbPath = GetDatabasePath();
        var estimatedSize = await GetDatabaseSizeAsync(ct);
        EnsureAvailableStorage(dbPath, checked(estimatedSize + StorageSafetyMargin));

        var portablePath = CreateTemporaryPath(dbPath, "export");
        var databaseKey = RandomNumberGenerator.GetBytes(KeySize);
        var payloadKey = RandomNumberGenerator.GetBytes(KeySize);
        var keyMaterial = new byte[KeySize * 2];
        var pqcKeys = PqcKeyBundle.Empty;
        try
        {
            await CreatePortableDatabaseAsync(portablePath, databaseKey, ct);
            var databaseSize = new FileInfo(portablePath).Length;
            var payloadChecksum = await ComputeSha512Async(portablePath, ct);
            var schemaVersion = await GetCurrentSchemaVersionAsync(ct);
            var metadata = new BackupMetadata(
                CurrentFormatVersion,
                _timeProvider.GetUtcNow(),
                AppVersionReader.Get(),
                schemaVersion,
                databaseSize);

            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var payloadNoncePrefix = RandomNumberGenerator.GetBytes(NoncePrefixSize);
            pqcKeys = await DeriveBackupPqcKeysAsync(
                recoveryPassword,
                salt,
                KdfMemorySizeKiB,
                KdfIterations,
                KdfParallelism,
                ct);

            var chunkCount = GetChunkCount(databaseSize);
            var headerCore = CreateHeaderCoreV2(
                metadata,
                chunkCount,
                salt,
                payloadNoncePrefix,
                payloadChecksum,
                pqcKeys.DsaPublicKey);
            var headerDigest = _pqcCrypto.HashSha512(headerCore);

            databaseKey.CopyTo(keyMaterial, 0);
            payloadKey.CopyTo(keyMaterial, KeySize);
            var wrappedEnvelope = _pqcCrypto.SealHybridEnvelope(
                pqcKeys.KemPublicKey,
                keyMaterial,
                headerDigest);
            var transcriptDigest = ComputeSignatureTranscriptDigest(headerCore, wrappedEnvelope);
            var signature = _pqcCrypto.Sign(
                InnvtPqcSignatureAlgorithm.MlDsa87,
                pqcKeys.DsaPrivateKey,
                transcriptDigest,
                PqcBackupContext);

            await WriteHeaderV2Async(destination, headerCore, wrappedEnvelope, signature, ct);
            await WriteEncryptedPayloadAsync(
                portablePath,
                destination,
                payloadKey,
                payloadNoncePrefix,
                headerDigest,
                chunkCount,
                ct);
            await destination.FlushAsync(ct);

            return metadata;
        }
        catch (IOException ex) when (IsStorageCapacityError(ex))
        {
            throw new BackupException(
                BackupFailureReason.InsufficientStorage,
                "There is not enough storage to create the backup.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(databaseKey);
            CryptographicOperations.ZeroMemory(payloadKey);
            CryptographicOperations.ZeroMemory(keyMaterial);
            pqcKeys.Zeroize();
            TryDeleteTemporaryDatabase(portablePath);
        }
    }

    public async Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("The backup source must be readable.", nameof(source));

        var header = await ReadHeaderAsync(source, ct);
        return header.Metadata;
    }

    public async Task<BackupMetadata> ImportAsync(
        Stream source,
        string recoveryPassword,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("The backup source must be readable.", nameof(source));
        if (string.IsNullOrEmpty(recoveryPassword))
            throw new BackupException(
                BackupFailureReason.AuthenticationFailed,
                "Enter the recovery password for this backup.");

        EnsureRelationalDatabase();
        var header = await ReadHeaderAsync(source, ct);
        var dbPath = GetDatabasePath();
        var requiredStorage = checked(
            (header.Metadata.DatabaseSize * 3) +
            await GetDatabaseSizeAsync(ct) +
            StorageSafetyMargin);
        EnsureAvailableStorage(dbPath, requiredStorage);

        var portablePath = CreateTemporaryPath(dbPath, "import-portable");
        var stagedPath = CreateTemporaryPath(dbPath, "import-staged");
        var databaseKey = new byte[KeySize];
        var payloadKey = new byte[KeySize];
        var keyEncryptionKey = Array.Empty<byte>();
        var pqcKeys = PqcKeyBundle.Empty;

        try
        {
            byte[] associatedDataPrefix;
            bool isV2;
            if (header.Metadata.FormatVersion == CurrentFormatVersion)
            {
                isV2 = true;
                pqcKeys = await DeriveBackupPqcKeysAsync(
                    recoveryPassword,
                    header.Salt,
                    header.KdfMemorySizeKiB,
                    header.KdfIterations,
                    header.KdfParallelism,
                    ct);
                if (header.DsaPublicKey is null ||
                    !CryptographicOperations.FixedTimeEquals(pqcKeys.DsaPublicKey, header.DsaPublicKey))
                {
                    throw new BackupException(
                        BackupFailureReason.AuthenticationFailed,
                        "The recovery password is incorrect or the backup header was altered.");
                }

                var headerDigest = _pqcCrypto.HashSha512(header.Core);
                if (!_pqcCrypto.TryOpenHybridEnvelope(
                        pqcKeys.KemPrivateKey,
                        header.WrappedKeys,
                        headerDigest,
                        out var unwrapped) ||
                    unwrapped.Length != KeySize * 2)
                {
                    if (unwrapped is not null)
                        CryptographicOperations.ZeroMemory(unwrapped);

                    throw new BackupException(
                        BackupFailureReason.AuthenticationFailed,
                        "The recovery password is incorrect or the backup header was altered.");
                }

                try
                {
                    unwrapped.AsSpan(0, KeySize).CopyTo(databaseKey);
                    unwrapped.AsSpan(KeySize, KeySize).CopyTo(payloadKey);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(unwrapped);
                }

                associatedDataPrefix = headerDigest;
            }
            else
            {
                isV2 = false;
                keyEncryptionKey = await DeriveV1KeyAsync(
                    recoveryPassword,
                    header.Salt,
                    header.KdfMemorySizeKiB,
                    header.KdfIterations,
                    header.KdfParallelism,
                    ct);
                UnwrapKeysV1(header, keyEncryptionKey, databaseKey, payloadKey);
                associatedDataPrefix = SHA256.HashData(header.Core);
            }

            await DecryptPayloadAsync(source, portablePath, header, payloadKey, associatedDataPrefix, ct);
            await ValidatePayloadChecksumAsync(portablePath, header.PayloadChecksum, isV2, ct);
            await ValidatePortableDatabaseAsync(portablePath, databaseKey, ct);
            await CreateStagedDatabaseAsync(portablePath, databaseKey, stagedPath, ct);
            await MigrateAndValidateStagedDatabaseAsync(stagedPath, ct);

            ct.ThrowIfCancellationRequested();
            await ReplaceActiveDatabaseAsync(stagedPath);
            InvalidateReplacedData();
            return header.Metadata;
        }
        catch (IOException ex) when (IsStorageCapacityError(ex))
        {
            throw new BackupException(
                BackupFailureReason.InsufficientStorage,
                "There is not enough storage to validate and restore this backup.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(databaseKey);
            CryptographicOperations.ZeroMemory(payloadKey);
            CryptographicOperations.ZeroMemory(keyEncryptionKey);
            pqcKeys.Zeroize();
            TryDeleteTemporaryDatabase(portablePath);
            TryDeleteTemporaryDatabase(stagedPath);
        }
    }

    public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _request?.RevalidateAtEffect();
        var dbPath = GetDatabasePath();
        var info = new FileInfo(dbPath);
        var size = info.Exists ? info.Length : 0L;

        var walInfo = new FileInfo(dbPath + "-wal");
        if (walInfo.Exists)
            size += walInfo.Length;

        return Task.FromResult(size);
    }

    public async Task DeleteLocalDataAsync(CancellationToken ct = default)
    {
        if (_db.Database.IsRelational() && _db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Local erasure requires its own transaction.");
        BeginOwnedRecoveryMutation();
        _db.ChangeTracker.Clear();

        if (!_db.Database.IsRelational())
        {
            await DeleteLocalDataWithTrackedEntitiesAsync(ct);
            InvalidateReplacedData();
            _request?.CompleteOwnedRecoveryMutation();
            return;
        }

        DatabaseFileRecovery.RequireNoUncommittedBoundary(GetDatabasePath());
        _request?.VerifyOwnedRecoveryMutation();
        IDbContextTransaction transaction = await _db.Database.BeginTransactionAsync(ct);
        List<Exception> failures = [];
        var committed = false;
        try
        {
            _request?.VerifyOwnedRecoveryMutation();
            var connection = (SqliteConnection)_db.Database.GetDbConnection();
            var sqliteTransaction = (SqliteTransaction)transaction.GetDbTransaction();
            Action? verifyBeforeEffect = _request is null ? null : _request.VerifyOwnedRecoveryMutation;
            _request?.VerifyOwnedRecoveryMutation();
            var guards = await DatabaseTriggerSnapshot.SuspendAsync(connection, sqliteTransaction, ct, verifyBeforeEffect);
            _request?.VerifyOwnedRecoveryMutation();
            // SQL-owned drafts and payload-free identity history share this actual erasure.
            await _db.Database.ExecuteSqlRawAsync("DELETE FROM RecoveryDocuments; DELETE FROM RecoveryDocumentIdentities;", ct);
            await DeleteOwnedQueryAsync(_db.StatementReviewDecisions, ct);
            await DeleteOwnedQueryAsync(_db.StatementImportRows, ct);
            await DeleteOwnedQueryAsync(_db.StatementImports, ct);
            await DeleteOwnedQueryAsync(_db.TransactionTags, ct);
            await DeleteOwnedQueryAsync(_db.LedgerEntries, ct);
            await DeleteOwnedQueryAsync(_db.AuditLogEntries, ct);
            await DeleteOwnedQueryAsync(_db.FinancialAlerts, ct);
            await DeleteOwnedQueryAsync(_db.WhatIfScenarios, ct);
            await DeleteOwnedQueryAsync(_db.RecurringOccurrenceSkips, ct);
            await DeleteOwnedQueryAsync(_db.LoanEmiServicingEvents, ct);
            await DeleteOwnedQueryAsync(_db.SubscriptionRenewals, ct);
            await DeleteOwnedQueryAsync(_db.RecurringContributions, ct);
            await DeleteOwnedQueryAsync(_db.SubscriptionLifecycleEvents, ct);
            await DeleteOwnedQueryAsync(_db.SubscriptionPriceChanges, ct);
            await DeleteOwnedQueryAsync(_db.TransactionSplits, ct);
            await DeleteTransactionCorrectionLeavesAsync(ct);
            await DeleteOwnedQueryAsync(_db.Transactions, ct);
            await DeleteOwnedQueryAsync(_db.RecurringTransactions, ct);
            await DeleteOwnedQueryAsync(_db.BudgetRevisions, ct);
            await DeleteOwnedQueryAsync(_db.Budgets, ct);
            await DeleteOwnedQueryAsync(_db.GoalRevisions, ct);
            await DeleteOwnedQueryAsync(_db.Goals, ct);
            await DeleteOwnedQueryAsync(_db.IncomeSources, ct);
            await DeleteOwnedQueryAsync(_db.AssetOwnerships, ct);
            await DeleteOwnedQueryAsync(_db.AssetValuationSnapshots, ct);
            await DeleteOwnedQueryAsync(_db.Liabilities, ct);
            await DeleteOwnedQueryAsync(_db.Assets, ct);
            await DeleteOwnedQueryAsync(_db.LoanEmis, ct);
            await DeleteOwnedQueryAsync(_db.Subscriptions, ct);
            await DeleteOwnedQueryAsync(_db.RecurringExpenses, ct);
            await DeleteOwnedQueryAsync(_db.MerchantAliases, ct);
            await DeleteOwnedQueryAsync(_db.CategoryPresentationPreferences, ct);
            await DeleteOwnedQueryAsync(_db.Accounts, ct);
            await DeleteOwnedQueryAsync(_db.Tags, ct);
            await DeleteOwnedQueryAsync(_db.HouseholdMembers, ct);
            await DeleteOwnedQueryAsync(_db.ExchangeRates, ct);
            await DeleteOwnedQueryAsync(_db.RecurringInvestments, ct);
            await DeleteOwnedQueryAsync(_db.RecurringSavings, ct);
            await DeleteOwnedQueryAsync(_db.SetupProgress, ct);
            await DeleteOwnedQueryAsync(_db.Users, ct);
            _request?.VerifyOwnedRecoveryMutation();
            await _db.FinancialTips.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(tip => tip.IsShown, false)
                    .SetProperty(tip => tip.ShownDate, (DateOnly?)null),
                ct);

            _request?.VerifyOwnedRecoveryMutation();
            await DatabaseTriggerSnapshot.RestoreAsync(connection, sqliteTransaction, guards, ct, verifyBeforeEffect);
            _request?.VerifyOwnedRecoveryMutation();
            await transaction.CommitAsync(ct);
            committed = true;
        }
        catch (Exception failure)
        {
            failures.Add(failure);
            try { await transaction.RollbackAsync(CancellationToken.None); }
            catch (Exception rollbackFailure) { failures.Add(rollbackFailure); }
            try { _db.ChangeTracker.Clear(); }
            catch (Exception trackerFailure) { failures.Add(trackerFailure); }
        }
        finally
        {
            if (committed)
            {
                try { _db.ChangeTracker.Clear(); }
                catch (Exception trackerFailure) { failures.Add(trackerFailure); }
            }
            try { await transaction.DisposeAsync(); }
            catch (Exception disposalFailure) { failures.Add(disposalFailure); }
        }
        if (committed)
        {
            try { InvalidateReplacedData(); }
            catch (Exception invalidationFailure) { failures.Add(invalidationFailure); }
        }
        ThrowRetainedFailures(failures, "Local erasure and transaction cleanup produced multiple failures.");
        _request?.VerifyOwnedRecoveryMutation();
        ManagedRecoveryBackupStore.Erase(GetDatabasePath());
        _request?.VerifyOwnedRecoveryMutation();
        try { DatabaseFileRecovery.CleanupUnreferencedStages(GetDatabasePath()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BackupException(BackupFailureReason.LocalCleanupFailed,
                "Active data was erased, but some managed recovery stages remain. Retry local-data deletion to finish cleanup.", ex);
        }
        _request?.CompleteOwnedRecoveryMutation();
    }

    private void BeginOwnedRecoveryMutation()
    {
        if (_request is not null)
            _request.BeginOwnedRecoveryMutation();
        else
            _replacements?.InvalidateBeforeReplacement();
    }

    private static void ThrowRetainedFailures(List<Exception> failures, string message)
    {
        if (failures.Count == 1)
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException(message, failures);
    }

    private void InvalidateReplacedData()
    {
        _coordinator?.InvalidateLifecycle();
        _previews?.Invalidate();
    }

    private Task<int> DeleteOwnedQueryAsync<TEntity>(IQueryable<TEntity> source, CancellationToken ct)
        where TEntity : class
    {
        _request?.VerifyOwnedRecoveryMutation();
        return source.ExecuteDeleteAsync(ct);
    }

    private async Task DeleteTransactionCorrectionLeavesAsync(CancellationToken ct)
    {
        while (await _db.Transactions.AsNoTracking().AnyAsync(
                   transaction =>
                       transaction.ReversalOfTransactionId.HasValue ||
                       transaction.SupersedesTransactionId.HasValue,
                   ct))
        {
            var deleted = await DeleteOwnedQueryAsync(_db.Transactions
                .Where(transaction =>
                    (transaction.ReversalOfTransactionId.HasValue ||
                     transaction.SupersedesTransactionId.HasValue) &&
                    transaction.ReversalTransaction == null &&
                    transaction.ReplacementTransaction == null), ct);
            if (deleted == 0)
            {
                throw new BackupException(
                    BackupFailureReason.CorruptData,
                    "Transaction correction history contains a cycle and cannot be erased safely.");
            }
        }
    }

    private async Task DeleteLocalDataWithTrackedEntitiesAsync(CancellationToken ct)
    {
        _db.StatementReviewDecisions.RemoveRange(await _db.StatementReviewDecisions.ToListAsync(ct));
        _db.StatementImportRows.RemoveRange(await _db.StatementImportRows.ToListAsync(ct));
        _db.StatementImports.RemoveRange(await _db.StatementImports.ToListAsync(ct));
        _db.TransactionTags.RemoveRange(await _db.TransactionTags.ToListAsync(ct));
        _db.LedgerEntries.RemoveRange(await _db.LedgerEntries.ToListAsync(ct));
        _db.AuditLogEntries.RemoveRange(await _db.AuditLogEntries.ToListAsync(ct));
        _db.FinancialAlerts.RemoveRange(await _db.FinancialAlerts.ToListAsync(ct));
        _db.WhatIfScenarios.RemoveRange(await _db.WhatIfScenarios.ToListAsync(ct));
        _db.RecurringOccurrenceSkips.RemoveRange(await _db.RecurringOccurrenceSkips.ToListAsync(ct));
        _db.LoanEmiServicingEvents.RemoveRange(await _db.LoanEmiServicingEvents.ToListAsync(ct));
        _db.SubscriptionRenewals.RemoveRange(await _db.SubscriptionRenewals.ToListAsync(ct));
        _db.RecurringContributions.RemoveRange(await _db.RecurringContributions.ToListAsync(ct));
        _db.SubscriptionLifecycleEvents.RemoveRange(await _db.SubscriptionLifecycleEvents.ToListAsync(ct));
        _db.SubscriptionPriceChanges.RemoveRange(await _db.SubscriptionPriceChanges.ToListAsync(ct));
        _db.TransactionSplits.RemoveRange(await _db.TransactionSplits.ToListAsync(ct));
        _db.Transactions.RemoveRange(await _db.Transactions.ToListAsync(ct));
        _db.TransactionCaptureDefaults.RemoveRange(await _db.TransactionCaptureDefaults.ToListAsync(ct));
        _db.TransactionCaptureTemplates.RemoveRange(await _db.TransactionCaptureTemplates.ToListAsync(ct));
        _db.RecurringTransactions.RemoveRange(await _db.RecurringTransactions.ToListAsync(ct));
        _db.BudgetRevisions.RemoveRange(await _db.BudgetRevisions.ToListAsync(ct));
        _db.Budgets.RemoveRange(await _db.Budgets.ToListAsync(ct));
        _db.GoalRevisions.RemoveRange(await _db.GoalRevisions.ToListAsync(ct));
        _db.Goals.RemoveRange(await _db.Goals.ToListAsync(ct));
        _db.IncomeSources.RemoveRange(await _db.IncomeSources.ToListAsync(ct));
        _db.AssetOwnerships.RemoveRange(await _db.AssetOwnerships.ToListAsync(ct));
        _db.AssetValuationSnapshots.RemoveRange(await _db.AssetValuationSnapshots.ToListAsync(ct));
        _db.Liabilities.RemoveRange(await _db.Liabilities.ToListAsync(ct));
        _db.Assets.RemoveRange(await _db.Assets.ToListAsync(ct));
        _db.LoanEmis.RemoveRange(await _db.LoanEmis.ToListAsync(ct));
        _db.Subscriptions.RemoveRange(await _db.Subscriptions.ToListAsync(ct));
        _db.RecurringExpenses.RemoveRange(await _db.RecurringExpenses.ToListAsync(ct));
        _db.MerchantAliases.RemoveRange(await _db.MerchantAliases.ToListAsync(ct));
        _db.CategoryPresentationPreferences.RemoveRange(
            await _db.CategoryPresentationPreferences.ToListAsync(ct));
        _db.Accounts.RemoveRange(await _db.Accounts.ToListAsync(ct));
        _db.Tags.RemoveRange(await _db.Tags.ToListAsync(ct));
        _db.HouseholdMembers.RemoveRange(await _db.HouseholdMembers.ToListAsync(ct));
        _db.ExchangeRates.RemoveRange(await _db.ExchangeRates.ToListAsync(ct));
        _db.RecurringInvestments.RemoveRange(await _db.RecurringInvestments.ToListAsync(ct));
        _db.RecurringSavings.RemoveRange(await _db.RecurringSavings.ToListAsync(ct));
        _db.SetupProgress.RemoveRange(await _db.SetupProgress.ToListAsync(ct));
        _db.Users.RemoveRange(await _db.Users.ToListAsync(ct));

        foreach (var tip in await _db.FinancialTips.ToListAsync(ct))
        {
            tip.IsShown = false;
            tip.ShownDate = null;
        }

        _request?.VerifyOwnedRecoveryMutation();
        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();
    }

    private async Task CreatePortableDatabaseAsync(
        string portablePath,
        byte[] databaseKey,
        CancellationToken ct)
    {
        SqlCipherRuntime.EnsureInitialized();
        _request?.RevalidateAtEffect();
        // The live source is the SAME scope's loan; only the portable destination is new.
        var sourceConnection = (SqliteConnection)_db.Database.GetDbConnection();
        var openedHere = sourceConnection.State != System.Data.ConnectionState.Open;
        List<Exception> failures = [];
        try
        {
            if (openedHere)
                await _db.Database.OpenConnectionAsync(ct);
            await ExportAttachedDatabaseAsync(sourceConnection,
                GetConnectionStringBuilder(portablePath, databaseKey), originalContext: true, ct);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (openedHere)
            {
                try { await _db.Database.CloseConnectionAsync(); }
                catch (Exception failure) { failures.Add(failure); }
            }
        }
        ThrowRetainedFailures(failures, "The backup snapshot and its owned cleanup produced multiple failures.");
    }

    private async Task ValidatePortableDatabaseAsync(
        string portablePath,
        byte[] databaseKey,
        CancellationToken ct)
    {
        SqlCipherRuntime.EnsureInitialized();
        var builder = GetConnectionStringBuilder(portablePath, databaseKey);
        try
        {
            await using var connection = new SqliteConnection(builder.ToString());
            await connection.OpenAsync(ct);
            await ValidateSqliteConnectionAsync(connection, ct);
            await RejectUnknownSchemaAsync(connection, ct);
        }
        catch (BackupException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            throw new BackupException(
                BackupFailureReason.CorruptData,
                "The backup database could not be opened or validated.",
                ex);
        }
    }

    private async Task CreateStagedDatabaseAsync(
        string portablePath,
        byte[] databaseKey,
        string stagedPath,
        CancellationToken ct)
    {
        SqlCipherRuntime.EnsureInitialized();
        var sourceConnection = new SqliteConnection(GetConnectionStringBuilder(portablePath, databaseKey).ToString());
        List<Exception> failures = [];
        try
        {
            await sourceConnection.OpenAsync(ct);
            await ExportAttachedDatabaseAsync(sourceConnection,
                GetConnectionStringBuilder(stagedPath), originalContext: false, ct);
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            try { await sourceConnection.DisposeAsync(); }
            catch (Exception failure) { failures.Add(failure); }
        }
        ThrowRetainedFailures(failures, "The restore conversion and its owned cleanup produced multiple failures.");
    }

    // SQLCipher's page-backup API cannot convert plaintext/encrypted databases.
    // ATTACH + sqlcipher_export preserves the actual open source, including named memory.
    // This helper owns only its attachment/transaction/destination, never the source loan.
    private async Task ExportAttachedDatabaseAsync(SqliteConnection source,
        SqliteConnectionStringBuilder destination, bool originalContext, CancellationToken ct)
    {
        const string alias = "kp_backup_copy";
        var handle = source.Handle ?? throw new InvalidOperationException("The backup source is unavailable.");
        SqliteTransaction? transaction = null;
        IDbContextTransaction? contextTransaction = null;
        SqliteConnection? validation = null;
        var attached = false;
        var committed = false;
        List<Exception> failures = [];

        void RequireSameSource(bool verifyRequest)
        {
            if (source.State != System.Data.ConnectionState.Open || !ReferenceEquals(source.Handle, handle)
                || originalContext && !ReferenceEquals(_db.Database.GetDbConnection(), source))
                throw new InvalidOperationException("The original backup source loan changed.");
            if (verifyRequest) _request?.RevalidateAtEffect();
            if (source.State != System.Data.ConnectionState.Open || !ReferenceEquals(source.Handle, handle))
                throw new InvalidOperationException("The original backup source loan retired during verification.");
        }

        async Task<object?> ExecuteAsync(string sql, CancellationToken token, bool recordsAttachment = false,
            params (string Name, object Value)[] parameters)
        {
            SqliteCommand? command = null;
            object? value = null;
            var first = failures.Count;
            try
            {
                command = source.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = sql;
                foreach (var parameter in parameters)
                    command.Parameters.AddWithValue(parameter.Name, parameter.Value);
                value = await command.ExecuteScalarAsync(token);
                if (recordsAttachment) attached = true; // Actual return BEFORE command disposal.
            }
            catch (Exception failure) { failures.Add(failure); }
            finally
            {
                if (command is not null)
                {
                    try { await command.DisposeAsync(); }
                    catch (Exception failure) { failures.Add(failure); }
                }
            }
            // Retain body FIRST before command disposal, then enter outer rollback/cleanup.
            if (failures.Count != first) ExceptionDispatchInfo.Capture(failures[first]).Throw();
            return value;
        }

        try
        {
            RequireSameSource(verifyRequest: true);
            if (originalContext && _db.Database.CurrentTransaction is not null
                || SQLitePCL.raw.sqlite3_get_autocommit(handle) == 0)
                throw new InvalidOperationException("Backup conversion requires its own transaction.");
            if (Convert.ToInt64(await ExecuteAsync(
                    "SELECT count(*) FROM pragma_database_list WHERE name = $alias;", ct, false,
                    ("$alias", alias))) != 0)
                throw new InvalidOperationException("The backup attachment name is already in use.");

            var autoVacuum = Convert.ToInt32(await ExecuteAsync("PRAGMA main.auto_vacuum;", ct));
            if (autoVacuum is < 0 or > 2) throw new InvalidOperationException("Unsupported backup auto-vacuum setting.");
            RequireSameSource(verifyRequest: true);
            DeleteDatabaseFiles(destination.DataSource);
            var sourceOptions = new SqliteConnectionStringBuilder(source.ConnectionString);
            // ATTACH inherits SQLITE_OPEN_MEMORY. An explicit file URI clears that flag;
            // plain disk connections without URI processing keep their ordinary absolute path.
            var target = sourceOptions.Mode == SqliteOpenMode.Memory
                || sourceOptions.DataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                ? new Uri(Path.GetFullPath(destination.DataSource)).AbsoluteUri + "?mode=rwc&cache=private"
                : Path.GetFullPath(destination.DataSource);
            RequireSameSource(verifyRequest: true);
            await ExecuteAsync("ATTACH DATABASE $path AS kp_backup_copy KEY $key;", ct, true,
                ("$path", target), ("$key", destination.Password));
            RequireSameSource(verifyRequest: true);
            await ExecuteAsync($"PRAGMA {alias}.auto_vacuum = {autoVacuum.ToString(System.Globalization.CultureInfo.InvariantCulture)};", ct);
            if (originalContext)
            {
                contextTransaction = await _db.Database.BeginTransactionAsync(ct);
                transaction = (SqliteTransaction)contextTransaction.GetDbTransaction();
            }
            else transaction = source.BeginTransaction();
            var userVersion = Convert.ToInt32(await ExecuteAsync("PRAGMA main.user_version;", ct));
            RequireSameSource(verifyRequest: true);
            await ExecuteAsync("SELECT sqlcipher_export($alias, 'main');", ct, false, ("$alias", alias));
            await ExecuteAsync($"PRAGMA {alias}.user_version = {userVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)};", ct);
            RequireSameSource(verifyRequest: true);
            if (contextTransaction is not null) await contextTransaction.CommitAsync(ct);
            else await transaction.CommitAsync(ct);
            committed = true;
        }
        catch (Exception failure)
        {
            if (!failures.Any(item => ReferenceEquals(item, failure))) failures.Add(failure);
            if (!committed && transaction is not null)
            {
                try
                {
                    if (contextTransaction is not null) await contextTransaction.RollbackAsync(CancellationToken.None);
                    else await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception cleanup) { failures.Add(cleanup); }
            }
        }
        finally
        {
            try
            {
                if (contextTransaction is not null) await contextTransaction.DisposeAsync();
                else if (transaction is not null) await transaction.DisposeAsync();
            }
            catch (Exception cleanup) { failures.Add(cleanup); }
            transaction = null;
            if (attached)
            {
                try
                {
                    // Return only our attachment on the SAME handle, even after request denial.
                    RequireSameSource(verifyRequest: false);
                    await ExecuteAsync("DETACH DATABASE kp_backup_copy;", CancellationToken.None);
                }
                catch (Exception cleanup)
                {
                    if (!failures.Any(item => ReferenceEquals(item, cleanup))) failures.Add(cleanup);
                }
            }
        }
        if (failures.Count == 0)
        {
            try
            {
                RequireSameSource(verifyRequest: true);
                validation = new SqliteConnection(destination.ToString());
                await validation.OpenAsync(ct);
                await ValidateSqliteConnectionAsync(validation, ct);
                RequireSameSource(verifyRequest: true);
            }
            catch (Exception failure) { failures.Add(failure); }
            finally
            {
                if (validation is not null)
                {
                    try { await validation.DisposeAsync(); }
                    catch (Exception cleanup) { failures.Add(cleanup); }
                }
            }
        }
        ThrowRetainedFailures(failures, "Database conversion and its owned cleanup produced multiple failures.");
    }

    private async Task MigrateAndValidateStagedDatabaseAsync(string stagedPath, CancellationToken ct)
    {
        SqlCipherRuntime.EnsureInitialized();
        var builder = GetConnectionStringBuilder(stagedPath);
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseApplicationModel()
            .UseSqlite(builder.ToString())
            .Options;

        try
        {
            await using var stagedDb = new KanakkupillaDbContext(options);
            await RejectUnknownSchemaAsync((SqliteConnection)stagedDb.Database.GetDbConnection(), ct);
            await stagedDb.Database.MigrateAsync(ct);
            await LocalDataRepresentationReconciler.ReconcileAsync(stagedDb, ct);
            await DatabaseInvariantValidator.ValidateAsync(stagedDb, ct);
            await SqliteWalCheckpoint.RequireCompleteAsync(stagedDb.Database.GetDbConnection(), ct);
            await stagedDb.Database.CloseConnectionAsync();

            await using var validationConnection = new SqliteConnection(builder.ToString());
            await validationConnection.OpenAsync(ct);
            await ValidateSqliteConnectionAsync(validationConnection, ct);
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            throw new BackupException(
                BackupFailureReason.IncompatibleSchema,
                "The backup schema or data is incompatible with this app version.",
                ex);
        }
    }

    private async Task ReplaceActiveDatabaseAsync(string stagedPath)
    {
        var dbPath = GetDatabasePath();
        BeginOwnedRecoveryMutation();
        await SqliteWalCheckpoint.RequireCompleteAsync(_db.Database.GetDbConnection(), CancellationToken.None);
        _db.ChangeTracker.Clear();
        await _db.Database.CloseConnectionAsync();
        SqliteConnection.ClearAllPools();

        var safetyPath = CreateSafetyBackupPath(dbPath);
        _request?.VerifyOwnedRecoveryMutation();
        var recovery = DatabaseFileRecovery.Begin(dbPath, safetyPath);

        try
        {
            _request?.VerifyOwnedRecoveryMutation();
            recovery.PromoteCandidate(stagedPath);
            _request?.VerifyOwnedRecoveryMutation();
            await _db.Database.OpenConnectionAsync(CancellationToken.None);
            _request?.VerifyOwnedRecoveryMutation();
            await ValidateSqliteConnectionAsync((SqliteConnection)_db.Database.GetDbConnection(), CancellationToken.None);
            _request?.VerifyOwnedRecoveryMutation();
            await DatabaseInvariantValidator.ValidateAsync(_db, CancellationToken.None);
            _request?.VerifyOwnedRecoveryMutation();
            await SqliteWalCheckpoint.RequireCompleteAsync(_db.Database.GetDbConnection(), CancellationToken.None);
            await _db.Database.CloseConnectionAsync();
            SqliteConnection.ClearAllPools();
            _request?.VerifyOwnedRecoveryMutation();
            DatabaseFileRecovery.FlushActiveDatabase(dbPath);
            recovery.Complete();
            recovery.PruneCompletedOriginals(RetainedSafetyBackupCount);
            _db.ChangeTracker.Clear();
            _request?.CompleteOwnedRecoveryMutation();
        }
        catch (Exception restoreException)
        {
            try
            {
                await _db.Database.CloseConnectionAsync();
                SqliteConnection.ClearAllPools();
                _request?.VerifyOwnedRecoveryMutation();
                recovery.RestoreOriginal();
                _request?.VerifyOwnedRecoveryMutation();
                await _db.Database.OpenConnectionAsync(CancellationToken.None);
                _request?.VerifyOwnedRecoveryMutation();
                await ValidateSqliteConnectionAsync((SqliteConnection)_db.Database.GetDbConnection(), CancellationToken.None);
                _request?.VerifyOwnedRecoveryMutation();
                await SqliteWalCheckpoint.RequireCompleteAsync(_db.Database.GetDbConnection(), CancellationToken.None);
                await _db.Database.CloseConnectionAsync();
                SqliteConnection.ClearAllPools();
                _request?.VerifyOwnedRecoveryMutation();
                DatabaseFileRecovery.FlushActiveDatabase(dbPath);
                recovery.Complete();
                recovery.PruneCompletedOriginals(RetainedSafetyBackupCount);
                _db.ChangeTracker.Clear();
                _request?.CompleteOwnedRecoveryMutation();
            }
            catch (Exception recoveryException)
            {
                throw new BackupException(
                    BackupFailureReason.CorruptData,
                    "Restore failed and automatic recovery could not finish. "
                    + "Keep the local recovery files and retry startup with the existing key and a valid original backup.",
                    new AggregateException(restoreException, recoveryException));
            }
            throw new BackupException(
                BackupFailureReason.CorruptData,
                "Restore failed; the original local database was recovered from its safety backup.",
                restoreException);
        }
    }

    private async Task RejectUnknownSchemaAsync(SqliteConnection connection, CancellationToken ct)
    {
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(ct);

        try
        {
            var applied = await ReadAppliedMigrationsAsync(connection, ct);
            if (applied.Count == 0)
            {
                throw new BackupException(
                    BackupFailureReason.IncompatibleSchema,
                    "The backup has no migration history and cannot be restored safely.");
            }

            ct.ThrowIfCancellationRequested();
            try
            {
                DatabaseMigrationHistory.RequireCompatible(
                    _db.Database.GetMigrations(), applied, hasApplicationTables: true, requireHistory: true);
            }
            catch (InvalidOperationException ex)
            {
                throw new BackupException(
                    BackupFailureReason.IncompatibleSchema,
                    ex.Message,
                    ex);
            }
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private static async Task<HashSet<string>> ReadAppliedMigrationsAsync(
        SqliteConnection connection,
        CancellationToken ct)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";
            var result = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var migrationId = reader.GetString(0);
                try
                {
                    DatabaseMigrationHistory.AddAppliedMigration(result, migrationId);
                }
                catch (InvalidOperationException policyFailure)
                {
                    throw new BackupException(
                        BackupFailureReason.IncompatibleSchema,
                        policyFailure.Message,
                        policyFailure);
                }
            }
            return result;
        }
        catch (SqliteException ex) when (
            ex.SqliteErrorCode == 1 &&
            ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }
    }

    private static async Task ValidateSqliteConnectionAsync(
        SqliteConnection connection,
        CancellationToken ct)
    {
        await using (var integrityCommand = connection.CreateCommand())
        {
            integrityCommand.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(
                await integrityCommand.ExecuteScalarAsync(ct),
                System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new BackupException(
                    BackupFailureReason.CorruptData,
                    "The backup database failed SQLite integrity validation.");
            }
        }

        await using var foreignKeyCommand = connection.CreateCommand();
        foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await foreignKeyCommand.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            throw new BackupException(
                BackupFailureReason.CorruptData,
                "The backup database contains invalid relationships.");
        }
    }

    private static byte[] CreateHeaderCoreV2(
        BackupMetadata metadata,
        int chunkCount,
        byte[] salt,
        byte[] payloadNoncePrefix,
        byte[] payloadChecksum,
        byte[] dsaPublicKey)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)metadata.FormatVersion);
        writer.Write(metadata.CreatedAtUtc.ToUnixTimeSeconds());
        WriteBoundedString(writer, metadata.AppVersion, 128);
        WriteBoundedString(writer, metadata.DatabaseSchemaVersion, 256);
        writer.Write(metadata.DatabaseSize);
        writer.Write(ChunkSize);
        writer.Write(chunkCount);
        writer.Write(KdfAlgorithmArgon2Id);
        writer.Write(KdfVersion);
        writer.Write(KdfMemorySizeKiB);
        writer.Write(KdfIterations);
        writer.Write(KdfParallelism);
        writer.Write(salt);
        writer.Write(payloadNoncePrefix);
        writer.Write(payloadChecksum);
        writer.Write(PqcSchemeHybridKemMlDsa87);
        writer.Write(dsaPublicKey.Length);
        writer.Write(dsaPublicKey);
        writer.Flush();
        return stream.ToArray();
    }

    private async Task WriteHeaderV2Async(
        Stream destination,
        byte[] headerCore,
        byte[] wrappedEnvelope,
        byte[] signature,
        CancellationToken ct)
    {
        using var bodyStream = new MemoryStream();
        using (var writer = new BinaryWriter(bodyStream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(headerCore.Length);
            writer.Write(headerCore);
            writer.Write(wrappedEnvelope.Length);
            writer.Write(wrappedEnvelope);
            writer.Write(signature.Length);
            writer.Write(signature);
            writer.Flush();
        }

        var body = bodyStream.ToArray();
        var checksum = _pqcCrypto.HashSha512(body);
        await destination.WriteAsync(MagicV2, ct);
        await destination.WriteAsync(BitConverter.GetBytes(body.Length), ct);
        await destination.WriteAsync(body, ct);
        await destination.WriteAsync(checksum, ct);
    }

    private async Task<ParsedHeader> ReadHeaderAsync(Stream source, CancellationToken ct)
    {
        try
        {
            var magic = new byte[MagicV2.Length];
            await source.ReadExactlyAsync(magic, ct);
            if (CryptographicOperations.FixedTimeEquals(magic, MagicV2))
                return await ReadHeaderV2Async(source, ct);

            if (CryptographicOperations.FixedTimeEquals(magic, MagicV1))
                return await ReadHeaderV1Async(source, ct);

            throw InvalidFormat("This is not a Kanakkupilla backup file.");
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException)
        {
            throw new BackupException(
                BackupFailureReason.InvalidFormat,
                "The backup file is truncated or unreadable.",
                ex);
        }
    }

    private async Task<ParsedHeader> ReadHeaderV2Async(Stream source, CancellationToken ct)
    {
        var lengthBytes = new byte[sizeof(int)];
        await source.ReadExactlyAsync(lengthBytes, ct);
        var bodyLength = BitConverter.ToInt32(lengthBytes);
        if (bodyLength is < 128 or > MaxHeaderSizeV2)
            throw InvalidFormat("The backup header length is invalid.");

        var body = new byte[bodyLength];
        var expectedChecksum = new byte[HeaderChecksumSizeV2];
        await source.ReadExactlyAsync(body, ct);
        await source.ReadExactlyAsync(expectedChecksum, ct);
        var actualChecksum = _pqcCrypto.HashSha512(body);
        if (!CryptographicOperations.FixedTimeEquals(expectedChecksum, actualChecksum))
            throw InvalidFormat("The backup header is damaged.");

        using var bodyStream = new MemoryStream(body, writable: false);
        using var bodyReader = new BinaryReader(bodyStream, Encoding.UTF8, leaveOpen: true);

        var coreLength = bodyReader.ReadInt32();
        if (coreLength is < 64 or > MaxHeaderSizeV2 ||
            bodyStream.Position + coreLength > bodyStream.Length)
            throw InvalidFormat("The backup header structure is invalid.");

        var core = bodyReader.ReadBytes(coreLength);

        var envelopeLength = bodyReader.ReadInt32();
        if (envelopeLength < InnvtPqcConstants.HybridEnvelopeHeaderBytes ||
            envelopeLength > MaxHeaderSizeV2 ||
            bodyStream.Position + envelopeLength > bodyStream.Length)
            throw InvalidFormat("The backup PQC key envelope length is invalid.");

        var wrappedEnvelope = bodyReader.ReadBytes(envelopeLength);

        var signatureLength = bodyReader.ReadInt32();
        if (signatureLength != InnvtPqcConstants.MlDsa87SignatureBytes ||
            bodyStream.Position + signatureLength != bodyStream.Length)
            throw InvalidFormat("The backup signature structure is invalid.");

        var signature = bodyReader.ReadBytes(signatureLength);
        return ParseHeaderCoreV2(core, wrappedEnvelope, signature);
    }

    private static async Task<ParsedHeader> ReadHeaderV1Async(Stream source, CancellationToken ct)
    {
        var lengthBytes = new byte[sizeof(int)];
        await source.ReadExactlyAsync(lengthBytes, ct);
        var bodyLength = BitConverter.ToInt32(lengthBytes);
        if (bodyLength is < 128 or > MaxHeaderSizeV1)
            throw InvalidFormat("The backup header length is invalid.");

        var body = new byte[bodyLength];
        var expectedChecksum = new byte[HeaderChecksumSizeV1];
        await source.ReadExactlyAsync(body, ct);
        await source.ReadExactlyAsync(expectedChecksum, ct);
        var actualChecksum = SHA256.HashData(body);
        if (!CryptographicOperations.FixedTimeEquals(expectedChecksum, actualChecksum))
            throw InvalidFormat("The backup header is damaged.");

        using var bodyStream = new MemoryStream(body, writable: false);
        using var bodyReader = new BinaryReader(bodyStream, Encoding.UTF8, leaveOpen: true);
        var coreLength = bodyReader.ReadInt32();
        if (coreLength is < 64 or > MaxHeaderSizeV1 ||
            coreLength + sizeof(int) + (KeySize * 2) + TagSize != bodyLength)
        {
            throw InvalidFormat("The backup header structure is invalid.");
        }

        var core = bodyReader.ReadBytes(coreLength);
        var wrappedKeys = bodyReader.ReadBytes(KeySize * 2);
        var wrappingTag = bodyReader.ReadBytes(TagSize);
        return ParseHeaderCoreV1(core, wrappedKeys, wrappingTag);
    }

    private ParsedHeader ParseHeaderCoreV2(
        byte[] core,
        byte[] wrappedEnvelope,
        byte[] signature)
    {
        try
        {
            using var stream = new MemoryStream(core, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            var formatVersion = reader.ReadUInt16();
            if (formatVersion != CurrentFormatVersion)
            {
                throw new BackupException(
                    BackupFailureReason.UnsupportedVersion,
                    $"Backup format version {formatVersion} is not supported by this app.");
            }

            var createdAtUtc = DateTimeOffset.FromUnixTimeSeconds(reader.ReadInt64());
            var appVersion = ReadBoundedString(reader, 128);
            var schemaVersion = ReadBoundedString(reader, 256);
            var databaseSize = reader.ReadInt64();
            var chunkSize = reader.ReadInt32();
            var chunkCount = reader.ReadInt32();
            var kdfAlgorithm = reader.ReadByte();
            var kdfVersion = reader.ReadByte();
            var memorySizeKiB = reader.ReadInt32();
            var iterations = reader.ReadInt32();
            var parallelism = reader.ReadInt32();
            var salt = reader.ReadBytes(SaltSize);
            var payloadNoncePrefix = reader.ReadBytes(NoncePrefixSize);
            var payloadChecksum = reader.ReadBytes(HeaderChecksumSizeV2);
            var pqcScheme = reader.ReadByte();
            var dsaPublicKeyLength = reader.ReadInt32();
            var dsaPublicKey = dsaPublicKeyLength == InnvtPqcConstants.MlDsa87PublicKeyBytes
                ? reader.ReadBytes(dsaPublicKeyLength)
                : [];

            if (stream.Position != stream.Length ||
                databaseSize < 512 ||
                chunkSize != ChunkSize ||
                chunkCount != GetChunkCount(databaseSize) ||
                kdfAlgorithm != KdfAlgorithmArgon2Id ||
                kdfVersion != KdfVersion ||
                memorySizeKiB is < 7 * 1024 or > 64 * 1024 ||
                iterations is < 1 or > 10 ||
                parallelism is < 1 or > 4 ||
                salt.Length != SaltSize ||
                payloadNoncePrefix.Length != NoncePrefixSize ||
                payloadChecksum.Length != HeaderChecksumSizeV2 ||
                pqcScheme != PqcSchemeHybridKemMlDsa87 ||
                dsaPublicKey.Length != InnvtPqcConstants.MlDsa87PublicKeyBytes)
            {
                throw InvalidFormat("The backup header contains invalid parameters.");
            }

            var transcriptDigest = ComputeSignatureTranscriptDigest(core, wrappedEnvelope);
            if (!_pqcCrypto.Verify(
                    InnvtPqcSignatureAlgorithm.MlDsa87,
                    dsaPublicKey,
                    transcriptDigest,
                    signature,
                    PqcBackupContext))
            {
                throw new BackupException(
                    BackupFailureReason.CorruptData,
                    "The post-quantum backup signature is invalid.");
            }

            var metadata = new BackupMetadata(
                formatVersion,
                createdAtUtc,
                appVersion,
                schemaVersion,
                databaseSize);
            return new ParsedHeader(
                metadata,
                core,
                wrappedEnvelope,
                WrappingTag: null,
                WrappingNonce: null,
                DsaPublicKey: dsaPublicKey,
                salt,
                payloadNoncePrefix,
                payloadChecksum,
                memorySizeKiB,
                iterations,
                parallelism,
                chunkCount);
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is EndOfStreamException or ArgumentOutOfRangeException or DecoderFallbackException)
        {
            throw new BackupException(
                BackupFailureReason.InvalidFormat,
                "The backup header could not be parsed.",
                ex);
        }
    }

    private static ParsedHeader ParseHeaderCoreV1(
        byte[] core,
        byte[] wrappedKeys,
        byte[] wrappingTag)
    {
        try
        {
            using var stream = new MemoryStream(core, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            var formatVersion = reader.ReadUInt16();
            if (formatVersion != LegacyFormatVersion)
            {
                throw new BackupException(
                    BackupFailureReason.UnsupportedVersion,
                    $"Backup format version {formatVersion} is not supported by this app.");
            }

            var createdAtUtc = DateTimeOffset.FromUnixTimeSeconds(reader.ReadInt64());
            var appVersion = ReadBoundedString(reader, 128);
            var schemaVersion = ReadBoundedString(reader, 256);
            var databaseSize = reader.ReadInt64();
            var chunkSize = reader.ReadInt32();
            var chunkCount = reader.ReadInt32();
            var kdfAlgorithm = reader.ReadByte();
            var kdfVersion = reader.ReadByte();
            var memorySizeKiB = reader.ReadInt32();
            var iterations = reader.ReadInt32();
            var parallelism = reader.ReadInt32();
            var salt = reader.ReadBytes(SaltSize);
            var wrappingNonce = reader.ReadBytes(NonceSize);
            var payloadNoncePrefix = reader.ReadBytes(NoncePrefixSize);
            var payloadChecksum = reader.ReadBytes(HeaderChecksumSizeV1);

            if (stream.Position != stream.Length ||
                databaseSize < 512 ||
                chunkSize != ChunkSize ||
                chunkCount != GetChunkCount(databaseSize) ||
                kdfAlgorithm != KdfAlgorithmArgon2Id ||
                kdfVersion != KdfVersion ||
                memorySizeKiB is < 7 * 1024 or > 64 * 1024 ||
                iterations is < 1 or > 10 ||
                parallelism is < 1 or > 4 ||
                salt.Length != SaltSize ||
                wrappingNonce.Length != NonceSize ||
                payloadNoncePrefix.Length != NoncePrefixSize ||
                payloadChecksum.Length != HeaderChecksumSizeV1)
            {
                throw InvalidFormat("The backup header contains invalid parameters.");
            }

            var metadata = new BackupMetadata(
                formatVersion,
                createdAtUtc,
                appVersion,
                schemaVersion,
                databaseSize);
            return new ParsedHeader(
                metadata,
                core,
                wrappedKeys,
                wrappingTag,
                wrappingNonce,
                DsaPublicKey: null,
                salt,
                payloadNoncePrefix,
                payloadChecksum,
                memorySizeKiB,
                iterations,
                parallelism,
                chunkCount);
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex) when (
            ex is EndOfStreamException or ArgumentOutOfRangeException or DecoderFallbackException)
        {
            throw new BackupException(
                BackupFailureReason.InvalidFormat,
                "The backup header could not be parsed.",
                ex);
        }
    }

    private static void UnwrapKeysV1(
        ParsedHeader header,
        byte[] keyEncryptionKey,
        byte[] databaseKey,
        byte[] payloadKey)
    {
        if (header.WrappingNonce is null || header.WrappingTag is null)
            throw InvalidFormat("The legacy backup header is incomplete.");

        var keyMaterial = new byte[KeySize * 2];
        try
        {
            using var aes = new AesGcm(keyEncryptionKey, TagSize);
            aes.Decrypt(
                header.WrappingNonce,
                header.WrappedKeys,
                header.WrappingTag,
                keyMaterial,
                header.Core);
            keyMaterial.AsSpan(0, KeySize).CopyTo(databaseKey);
            keyMaterial.AsSpan(KeySize, KeySize).CopyTo(payloadKey);
        }
        catch (CryptographicException ex)
        {
            throw new BackupException(
                BackupFailureReason.AuthenticationFailed,
                "The recovery password is incorrect or the backup header was altered.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyMaterial);
        }
    }

    private static async Task WriteEncryptedPayloadAsync(
        string sourcePath,
        Stream destination,
        byte[] payloadKey,
        byte[] noncePrefix,
        byte[] associatedDataPrefix,
        int chunkCount,
        CancellationToken ct)
    {
        var plaintext = new byte[ChunkSize];
        var ciphertext = new byte[ChunkSize];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(payloadKey, TagSize);
        await using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            ChunkSize,
            useAsync: true);

        try
        {
            for (var index = 0; index < chunkCount; index++)
            {
                var expectedLength = GetChunkLength(source.Length, index);
                await source.ReadExactlyAsync(plaintext.AsMemory(0, expectedLength), ct);
                var nonce = CreateChunkNonce(noncePrefix, index);
                var associatedData = CreateChunkAssociatedData(associatedDataPrefix, index, expectedLength);
                aes.Encrypt(
                    nonce,
                    plaintext.AsSpan(0, expectedLength),
                    ciphertext.AsSpan(0, expectedLength),
                    tag,
                    associatedData);
                await destination.WriteAsync(ciphertext.AsMemory(0, expectedLength), ct);
                await destination.WriteAsync(tag, ct);
            }

        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static async Task DecryptPayloadAsync(
        Stream source,
        string destinationPath,
        ParsedHeader header,
        byte[] payloadKey,
        byte[] associatedDataPrefix,
        CancellationToken ct)
    {
        var ciphertext = new byte[ChunkSize];
        var plaintext = new byte[ChunkSize];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(payloadKey, TagSize);
        try
        {
            await using var destination = new FileStream(
                destinationPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                ChunkSize,
                useAsync: true);

            for (var index = 0; index < header.ChunkCount; index++)
            {
                var expectedLength = GetChunkLength(header.Metadata.DatabaseSize, index);
                await source.ReadExactlyAsync(ciphertext.AsMemory(0, expectedLength), ct);
                await source.ReadExactlyAsync(tag, ct);
                var nonce = CreateChunkNonce(header.PayloadNoncePrefix, index);
                var associatedData = CreateChunkAssociatedData(
                    associatedDataPrefix,
                    index,
                    expectedLength);
                try
                {
                    aes.Decrypt(
                        nonce,
                        ciphertext.AsSpan(0, expectedLength),
                        tag,
                        plaintext.AsSpan(0, expectedLength),
                        associatedData);
                }
                catch (CryptographicException ex)
                {
                    throw new BackupException(
                        BackupFailureReason.CorruptData,
                        "The backup payload was altered or damaged.",
                        ex);
                }

                await destination.WriteAsync(plaintext.AsMemory(0, expectedLength), ct);
            }

            var trailingByte = new byte[1];
            if (await source.ReadAsync(trailingByte, ct) != 0)
                throw InvalidFormat("The backup contains unexpected trailing data.");

            await destination.FlushAsync(ct);
        }
        catch (EndOfStreamException ex)
        {
            throw new BackupException(
                BackupFailureReason.CorruptData,
                "The backup payload is truncated.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static async Task ValidatePayloadChecksumAsync(
        string path,
        byte[] expectedChecksum,
        bool isV2,
        CancellationToken ct)
    {
        var actualChecksum = isV2
            ? await ComputeSha512Async(path, ct)
            : await ComputeSha256Async(path, ct);
        if (!CryptographicOperations.FixedTimeEquals(expectedChecksum, actualChecksum))
        {
            throw new BackupException(
                BackupFailureReason.CorruptData,
                "The restored database checksum does not match the backup header.");
        }
    }

    private Task<PqcKeyBundle> DeriveBackupPqcKeysAsync(
        string password,
        byte[] salt,
        int memorySizeKiB,
        int iterations,
        int parallelism,
        CancellationToken ct)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        return Task.Run(() =>
        {
            var masterIkm = Array.Empty<byte>();
            var prk = new byte[64];
            var kemSeed = new byte[InnvtPqcConstants.MlKem1024SeedBytes];
            var dsaSeed = new byte[InnvtPqcConstants.MlDsa87SeedBytes];
            try
            {
                ct.ThrowIfCancellationRequested();
                masterIkm = _pqcCrypto.DeriveKeyArgon2id(
                    passwordBytes,
                    salt,
                    memorySizeKiB,
                    iterations,
                    parallelism,
                    PqcMasterIkmSize);
                HKDF.Extract(HashAlgorithmName.SHA512, masterIkm, salt, prk);
                HKDF.Expand(HashAlgorithmName.SHA512, prk, kemSeed, KemSeedHkdfInfo);
                HKDF.Expand(HashAlgorithmName.SHA512, prk, dsaSeed, DsaSeedHkdfInfo);
                ct.ThrowIfCancellationRequested();

                var (kemPub, kemPriv) = _pqcCrypto.ImportMlKem1024FromSeed(kemSeed);
                var (dsaPub, dsaPriv) = _pqcCrypto.ImportMlDsa87FromSeed(dsaSeed);
                return new PqcKeyBundle(kemPub, kemPriv, dsaPub, dsaPriv);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passwordBytes);
                CryptographicOperations.ZeroMemory(masterIkm);
                CryptographicOperations.ZeroMemory(prk);
                CryptographicOperations.ZeroMemory(kemSeed);
                CryptographicOperations.ZeroMemory(dsaSeed);
            }
        }, ct);
    }

    private Task<byte[]> DeriveV1KeyAsync(
        string password,
        byte[] salt,
        int memorySizeKiB,
        int iterations,
        int parallelism,
        CancellationToken ct)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        return Task.Run(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                var result = _pqcCrypto.DeriveKeyArgon2id(
                    passwordBytes,
                    salt,
                    memorySizeKiB,
                    iterations,
                    parallelism,
                    KeySize);
                if (ct.IsCancellationRequested)
                {
                    CryptographicOperations.ZeroMemory(result);
                    ct.ThrowIfCancellationRequested();
                }

                return result;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passwordBytes);
            }
        }, ct);
    }

    private static byte[] ComputeSignatureTranscriptDigest(byte[] headerCore, byte[] wrappedEnvelope)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        hasher.AppendData(headerCore);
        hasher.AppendData(wrappedEnvelope);
        return hasher.GetHashAndReset();
    }

    private static byte[] CreateChunkNonce(byte[] prefix, int index)
    {
        var nonce = new byte[NonceSize];
        prefix.CopyTo(nonce, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(
            nonce.AsSpan(NoncePrefixSize),
            index);
        return nonce;
    }

    private static byte[] CreateChunkAssociatedData(
        byte[] headerCoreHash,
        int index,
        int chunkLength)
    {
        var associatedData = new byte[headerCoreHash.Length + (sizeof(int) * 2)];
        headerCoreHash.CopyTo(associatedData, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(
            associatedData.AsSpan(headerCoreHash.Length),
            index);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(
            associatedData.AsSpan(headerCoreHash.Length + sizeof(int)),
            chunkLength);
        return associatedData;
    }

    private static int GetChunkCount(long databaseSize)
    {
        if (databaseSize <= 0 || databaseSize > (long)ChunkSize * int.MaxValue)
            throw InvalidFormat("The backup database size is outside the supported range.");

        return checked((int)((databaseSize + ChunkSize - 1) / ChunkSize));
    }

    private static int GetChunkLength(long databaseSize, int index)
    {
        var remaining = databaseSize - ((long)index * ChunkSize);
        return checked((int)Math.Min(ChunkSize, remaining));
    }

    private static void WriteBoundedString(BinaryWriter writer, string value, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > maxBytes)
            throw new InvalidOperationException("Backup metadata is too long.");

        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadBoundedString(BinaryReader reader, int maxBytes)
    {
        var length = reader.ReadUInt16();
        if (length == 0 || length > maxBytes)
            throw InvalidFormat("The backup contains invalid text metadata.");

        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException();
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            .GetString(bytes);
    }

    private static async Task<byte[]> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            ChunkSize,
            useAsync: true);
        return await SHA256.HashDataAsync(stream, ct);
    }

    private static async Task<byte[]> ComputeSha512Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            ChunkSize,
            useAsync: true);
        return await SHA512.HashDataAsync(stream, ct);
    }

    private SqliteConnectionStringBuilder GetConnectionStringBuilder(
        string dataSource,
        byte[]? databaseKey = null)
    {
        var connectionString = _db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");
        var builder = new SqliteConnectionStringBuilder(connectionString)
        {
            DataSource = dataSource,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        if (databaseKey is not null)
            builder.Password = Convert.ToHexString(databaseKey);
        return builder;
    }

    private string GetDatabasePath()
    {
        var connectionString = _db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");
        var builder = new SqliteConnectionStringBuilder(connectionString);
        return Path.GetFullPath(builder.DataSource);
    }

    private async Task<string> GetCurrentSchemaVersionAsync(CancellationToken ct)
    {
        _request?.RevalidateAtEffect();
        var migrations = (await _db.Database.GetAppliedMigrationsAsync(ct))
            .Order(StringComparer.Ordinal)
            .ToArray();
        return migrations.Length == 0 ? "unversioned" : migrations[^1];
    }

    private void EnsureRelationalDatabase()
    {
        if (!_db.Database.IsRelational())
        {
            throw new NotSupportedException(
                "Portable backup and restore requires the production SQLite database.");
        }
    }

    private void EnsureAvailableStorage(string path, long requiredBytes)
    {
        if (_getAvailableBytes(path) < requiredBytes)
        {
            throw new BackupException(
                BackupFailureReason.InsufficientStorage,
                $"At least {FormatBytes(requiredBytes)} of free local storage is required.");
        }
    }

    private static long GetAvailableBytes(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path));
        return string.IsNullOrEmpty(root)
            ? long.MaxValue
            : new DriveInfo(root).AvailableFreeSpace;
    }

    private static bool IsStorageCapacityError(IOException exception)
    {
        const int errorNoSpaceOnUnix = 0x1C;
        const int errorDiskFull = 0x70;
        const int errorHandleDiskFull = 0x27;
        var errorCode = exception.HResult & 0xFFFF;
        return errorCode is errorNoSpaceOnUnix or errorDiskFull or errorHandleDiskFull;
    }

    private static void ValidateNewRecoveryPassword(string recoveryPassword)
    {
        if (string.IsNullOrWhiteSpace(recoveryPassword) ||
            recoveryPassword.Length < MinimumRecoveryPasswordLength)
        {
            throw new ArgumentException(
                $"The recovery password must contain at least {MinimumRecoveryPasswordLength} characters.",
                nameof(recoveryPassword));
        }
    }

    private string CreateSafetyBackupPath(string dbPath)
    {
        var directory = Path.Combine(Path.GetDirectoryName(dbPath)!, RecoveryStorageNames.SafetyBackupDirectory);
        var timestamp = _timeProvider.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff");
        return Path.Combine(
            directory,
            $"{RecoveryStorageNames.PreRestoreFilePrefix}{timestamp}-{Guid.NewGuid():N}.db");
    }

    private static string CreateTemporaryPath(string dbPath, string purpose)
        => Path.Combine(
            Path.GetDirectoryName(dbPath)!,
            $".{Path.GetFileName(dbPath)}.{purpose}-{Guid.NewGuid():N}.tmp");

    private static BackupException InvalidFormat(string message)
        => new(BackupFailureReason.InvalidFormat, message);

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var size = (double)Math.Max(0, bytes);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.##} {units[unit]}";
    }

    private static void TryDeleteTemporaryDatabase(string path)
    {
        try { DeleteDatabaseFiles(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The temporary database is encrypted; cleanup cannot mask the original
            // operation failure or prevent key zeroing. A later erase can retry cleanup.
        }
    }

    private static void DeleteDatabaseFiles(string path)
    {
        DeleteIfExists(path);
        DeleteIfExists(path + "-wal");
        DeleteIfExists(path + "-shm");
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private sealed record PqcKeyBundle(
        byte[] KemPublicKey,
        byte[] KemPrivateKey,
        byte[] DsaPublicKey,
        byte[] DsaPrivateKey)
    {
        public static readonly PqcKeyBundle Empty = new([], [], [], []);

        public void Zeroize()
        {
            CryptographicOperations.ZeroMemory(KemPublicKey);
            CryptographicOperations.ZeroMemory(KemPrivateKey);
            CryptographicOperations.ZeroMemory(DsaPublicKey);
            CryptographicOperations.ZeroMemory(DsaPrivateKey);
        }
    }

    private sealed record ParsedHeader(
        BackupMetadata Metadata,
        byte[] Core,
        byte[] WrappedKeys,
        byte[]? WrappingTag,
        byte[]? WrappingNonce,
        byte[]? DsaPublicKey,
        byte[] Salt,
        byte[] PayloadNoncePrefix,
        byte[] PayloadChecksum,
        int KdfMemorySizeKiB,
        int KdfIterations,
        int KdfParallelism,
        int ChunkCount);
}
