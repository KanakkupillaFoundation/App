using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Core.Recovery;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Ai;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Services.Recovery;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>Owns the profile before any protected storage or database startup work.</summary>
public static class ProtectedLocalDatabaseRegistration
{
    public enum HostKind { Unspecified = 0, Desktop, Mobile }

    /// <summary>Descriptive naming compatibility only; supplies no native admission.</summary>
    public readonly record struct HostRoleExpectation(LocalInstanceRole Role, HostKind Kind);

    /// <summary>Checks the validated host naming role before configuration.</summary>
    public static IOriginalLocalInstanceCapture CaptureOriginalHostInstance(
        IProtectedDatabaseProfileAdmission originalAdmission, HostRoleExpectation expectedHostRole,
        Action verifyContinuingStartup)
    {
        ArgumentNullException.ThrowIfNull(originalAdmission);
        ArgumentNullException.ThrowIfNull(verifyContinuingStartup);
        RequireHostRoleExpectation(expectedHostRole);
        verifyContinuingStartup();
        var instance = originalAdmission.CaptureSelectedInstance()
            ?? throw new InvalidOperationException("The original local instance is unavailable.");
        verifyContinuingStartup();
        VerifyOriginalInstanceRole(instance, expectedHostRole, verifyContinuingStartup);
        return instance;
    }

    /// <summary>Retains the host's original admitted frame and awaits its complete cold baseline.</summary>
    public static async Task<IProcessProfileLease> AddProtectedLocalDatabaseAsync(
        this IServiceCollection services,
        string databasePath,
        Func<ISecureStorageService> createInertOriginalProvider,
        Action<ISecureStorageService> completeOriginalStorageUpgrade,
        Action<IProcessProfileLease> retainOwnership,
        IProtectedDatabaseProfileAdmission originalAdmission,
        Action verifyContinuingStartup,
        IOriginalLocalInstanceCapture? originalInstance = null,
        HostRoleExpectation? expectedHostRole = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(createInertOriginalProvider);
        ArgumentNullException.ThrowIfNull(completeOriginalStorageUpgrade);
        ArgumentNullException.ThrowIfNull(retainOwnership);
        ArgumentNullException.ThrowIfNull(originalAdmission);
        ArgumentNullException.ThrowIfNull(verifyContinuingStartup);
        if ((originalInstance is null) != (expectedHostRole is null))
            throw new ArgumentException("A host capture and its expected role must be supplied together.");
        if (expectedHostRole is { } expected) RequireHostRoleExpectation(expected);
        verifyContinuingStartup();
        var instance = originalInstance ?? originalAdmission.CaptureSelectedInstance()
            ?? throw new InvalidOperationException("The original local instance is unavailable.");
        verifyContinuingStartup();
        // The SAME supplied capture is rechecked; the host selection is never repeated.
        VerifyOriginalInstanceRole(instance, expectedHostRole, verifyContinuingStartup);
        var lease = DatabaseProfileLease.Acquire(originalAdmission, databasePath);
        RetainOriginalLease(lease, retainOwnership);
        verifyContinuingStartup();

        // The same original frame must retain its task, partial outcomes and owners on failure.
        // Await that producer, never a timeout proxy or a second DB-only backup.
        var cold = instance.CaptureOriginalColdStartup()
            ?? throw new InvalidOperationException("The original cold startup owner is unavailable.");
        verifyContinuingStartup();

        // This gate proves only constructor correspondence, never native admission.
        // The actual cold frame owns the provider even if its capture callback later throws.
        var constructorGate = new object();
        var originalCaptureThread = Environment.CurrentManagedThreadId;
        var captureOpen = true;
        var constructorEntered = false;
        ISecureStorageService? constructedStorage = null;
        ISecureStorageService ConstructOriginalProvider()
        {
            if (Environment.CurrentManagedThreadId != originalCaptureThread)
                throw new InvalidOperationException("The original provider constructor requires its original calling thread.");
            lock (constructorGate)
            {
                if (!captureOpen || constructorEntered)
                    throw new InvalidOperationException("The original provider constructor cannot be repeated.");
                constructorEntered = true;
            }
            verifyContinuingStartup();
            var original = createInertOriginalProvider()
                ?? throw new InvalidOperationException("The original protected provider is unavailable.");
            lock (constructorGate) constructedStorage = original;
            return original;
        }
        ISecureStorageService storage;
        try
        {
            storage = originalAdmission.CaptureOriginalProtectedStorage(instance, cold, ConstructOriginalProvider);
        }
        finally { lock (constructorGate) captureOpen = false; }
        verifyContinuingStartup();
        lock (constructorGate)
        {
            if (storage is null || !ReferenceEquals(storage, constructedStorage))
                throw new InvalidOperationException("The captured provider differs from the original configured constructor.");
        }
        // The common producer exposes its descriptive disposition only after this SAME
        // nonmigrating baseline has settled; an early observation cannot replace capture.
        var originalBaselineTask = cold.CaptureColdExistingBaselineAsync()
            ?? throw new InvalidOperationException("The original baseline producer is unavailable.");
        var baseline = await originalBaselineTask.ConfigureAwait(false)
            ?? throw new InvalidOperationException("The original baseline is unavailable.");
        // The exact producer has settled; only now may closing refuse later protected work.
        verifyContinuingStartup();
        var disposition = cold.ObserveStartupDisposition();
        verifyContinuingStartup();
        if (disposition is not (StartupDisposition.NoPriorDataVerified
            or StartupDisposition.CurrentSchemaNoMigration or StartupDisposition.UpgradeRequiresVerifiedBaseline))
            throw new ProcessProfileLeaseUnavailableException(ProcessProfileLeaseUnavailableReason.LockingUnverified);
        void VerifyOriginalStorageBoundary()
        {
            verifyContinuingStartup();
            baseline.VerifyBeforeMigratoryOpen();
            verifyContinuingStartup();
            originalAdmission.VerifyCurrentDatabaseAccess(instance);
            verifyContinuingStartup();
            originalAdmission.VerifyOriginalProtectedStorage(instance, cold, baseline, storage);
            verifyContinuingStartup(); // Any original callback may reenter close.
        }
        // The genuine dynamic frame stays held, including inside upgrade/key operations.
        // These entry checks cannot supply that native barrier or selected-key usability.
        VerifyOriginalStorageBoundary();
        completeOriginalStorageUpgrade(storage);
        VerifyOriginalStorageBoundary();
        var key = EncryptionKeyProvider.GetOrCreate(
            storage, databasePath, new ProtectedDatabaseKeyCreationGuard());
        VerifyOriginalStorageBoundary();
        services.AddSingleton<ISecureStorageService>(storage);
        services.AddInfrastructure(databasePath, key);
        services.AddSingleton<IProcessProfileLease>(lease);
        // Externally owned original receivers/tasks are borrowed; provider disposal cannot retire them.
        services.AddSingleton<IOriginalColdStartupCapture>(cold);
        services.AddSingleton<Task<IOriginalBaselineCapture>>(originalBaselineTask);
        services.AddSingleton<IOriginalBaselineCapture>(baseline);
        services.AddSingleton<IOriginalLocalInstanceCapture>(instance);
        services.AddSingleton<IProtectedDatabaseProfileAdmission>(originalAdmission);
        services.AddSingleton<IProtectedDatabaseCurrentAccess>(originalAdmission);
        if (originalAdmission is ProtectedProfileAdmissionAdapter profileAdapter)
        {
            KanakkupillaUnifiedAiHost.RegisterUnifiedAiServices(
                services,
                KanakkupillaUnifiedAiHost.CreateFailClosedDefault(
                    cloudCredentialProvider: new KanakkupillaCloudAiCredentialProvider(storage, static () => false),
                    roleBinding: profileAdapter.RoleBinding));
        }
        services.AddSingleton<ProtectedDatabaseRequestCapture>();
        services.AddSingleton<IRequestCapturePort>(sp => sp.GetRequiredService<ProtectedDatabaseRequestCapture>());
        services.AddSingleton<IOriginalDatabasePrelude>(sp => sp.GetRequiredService<ProtectedDatabaseRequestCapture>());
        services.AddScoped<DatabaseRequestConnection>();
        services.AddSingleton<IFormRecoveryStoreFactory, SqliteFormRecoveryStoreFactory>();
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Transaction,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Account,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Budget,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Goal,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Finance,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Fx,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Gateway,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddScoped<SqliteFormRecoveryDocumentStore>();
        services.AddScoped<IActualRequestConnectionOwner>(sp => sp.GetRequiredService<DatabaseRequestConnection>());
        services.AddScoped<IOriginalDatabaseScope>(sp => sp.GetRequiredService<DatabaseRequestConnection>());
        return lease;
    }

    /// <summary>Registers only genuine already-returned existing-profile aliases.</summary>
    /// <remarks>
    /// The original Desktop caller must first perform its real Session borrow and
    /// selected bootstrap return. This helper is platform-neutral and performs no
    /// Acquire, provider construction, upgrade, GetOrCreate or baseline verification.
    /// Its returned lease is BORROWED: no disposal ownership transfers to App/DI.
    /// The selected Desktop root calls this entry only with its actual completed common capture and returned bootstrap.
    /// </remarks>
    public static IProcessProfileLease AddCapturedContinuingLocalDatabase(
        this IServiceCollection services, string databasePath,
        IOriginalCapturedDatabaseStartup original, ILocalDataOperationCoordinator sameOriginalDataOperations,
        Action verifyContinuingStartup)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(sameOriginalDataOperations);
        ArgumentNullException.ThrowIfNull(verifyContinuingStartup);
        verifyContinuingStartup();
        if (services.Any(s => s.ServiceType == typeof(ISecureStorageService)
            || s.ServiceType == typeof(IProcessProfileLease)
            || s.ServiceType == typeof(IOriginalContinuingDatabaseAuthority)
            || s.ServiceType == typeof(IOriginalProtectedConfigurationWork)
            || s.ServiceType == typeof(ILocalDataOperationCoordinator)))
            throw new InvalidOperationException("Protected captured registration was already selected.");
        var originalDataOperations = original.OriginalDataOperations;
        verifyContinuingStartup();
        if (!ReferenceEquals(originalDataOperations, sameOriginalDataOperations))
            throw new InvalidOperationException("The captured data coordinator differs from the original pre-DI producer.");
        var instance = original.OriginalInstance;
        var cold = original.OriginalCold;
        var captureTask = original.OriginalCaptureTask;
        var historical = original.HistoricalCapture;
        var storage = original.OriginalStorage;
        var providerWork = original.OriginalConfigurationWork;
        var lease = original.OriginalLease;
        var current = original.OriginalCurrentAccess;
        var authority = original.OriginalAuthority;
        var operation = original.OriginalContinuationOperation;
        var fullTask = original.OriginalContinuationFullTask;
        var bootstrap = original.BootstrapReturnKind;
        var keyMode = original.KeyMode;
        var key = original.ActualExistingReadOnlyOwnerKey;
        ArgumentNullException.ThrowIfNull(originalDataOperations);
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(cold);
        ArgumentNullException.ThrowIfNull(captureTask);
        ArgumentNullException.ThrowIfNull(historical);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(providerWork);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(fullTask);
        if (!captureTask.IsCompletedSuccessfully
            || !ReferenceEquals(captureTask.GetAwaiter().GetResult(), historical)
            || fullTask.IsCompleted || ReferenceEquals(fullTask, captureTask)
            || bootstrap is not (OriginalDatabaseBootstrapReturnKind.OrdinaryCurrent
                or OriginalDatabaseBootstrapReturnKind.MigratedCurrent)
            || (keyMode == OriginalCapturedDatabaseKeyMode.ExistingEncrypted
                ? string.IsNullOrEmpty(key)
                : keyMode != OriginalCapturedDatabaseKeyMode.ExistingUnkeyed || key is not null))
            throw new InvalidOperationException("The original returned existing-profile inputs are unavailable.");
        // Historical identity checks above are not continuing authority. The real
        // source owner checks returned phase/resource/key correspondence here.
        authority.RequireOriginalCapturedRegistration(sameOriginalDataOperations, instance, cold, captureTask, historical,
            storage, lease, operation, fullTask, bootstrap, keyMode, key);
        verifyContinuingStartup();
        current.VerifyCurrentDatabaseAccess(instance);
        verifyContinuingStartup();
        authority.RequireOriginalCapturedRegistration(sameOriginalDataOperations, instance, cold, captureTask, historical,
            storage, lease, operation, fullTask, bootstrap, keyMode, key);
        verifyContinuingStartup();
        if (fullTask.IsCompleted)
            throw new InvalidOperationException("The original continuing body ended before captured registration.");
        providerWork.RequireOriginalRegistration(storage);
        verifyContinuingStartup();
        var providerWorkStorage = providerWork.OriginalStorage;
        verifyContinuingStartup(); // Consume this opaque getter before any DI effect.
        if (!ReferenceEquals(providerWorkStorage, storage))
            throw new InvalidOperationException("The actual continuing work/provider pair differs from capture.");
        services.AddSingleton<IOriginalProtectedConfigurationWork>(providerWork);
        services.AddSingleton<ISecureStorageService>(storage);
        services.AddInfrastructure(databasePath, key, existingDatabaseOnly: true,
            originalDataOperations: originalDataOperations);
        services.AddSingleton<IProcessProfileLease>(lease);
        services.AddSingleton<IOriginalColdStartupCapture>(cold);
        services.AddSingleton<Task<IOriginalBaselineCapture>>(captureTask);
        services.AddSingleton<IOriginalBaselineCapture>(historical); // Historical data only in this branch.
        services.AddSingleton<IOriginalLocalInstanceCapture>(instance);
        services.AddSingleton<IProtectedDatabaseCurrentAccess>(current);
        services.AddSingleton<IOriginalContinuingDatabaseAuthority>(authority);
        services.AddSingleton<ProtectedDatabaseRequestCapture>();
        services.AddSingleton<IRequestCapturePort>(sp => sp.GetRequiredService<ProtectedDatabaseRequestCapture>());
        services.AddSingleton<IOriginalDatabasePrelude>(sp => sp.GetRequiredService<ProtectedDatabaseRequestCapture>());
        services.AddScoped<DatabaseRequestConnection>();
        services.AddSingleton<IFormRecoveryStoreFactory, SqliteFormRecoveryStoreFactory>();
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Transaction,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Account,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Budget,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Goal,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Finance,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Fx,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddKeyedSingleton<FormRecoveryRetentionScope>(FormRecoveryKind.Gateway,
            (sp, _) => new FormRecoveryRetentionScope(3, 1, sp.GetRequiredService<IFormRecoveryStoreFactory>()));
        services.AddScoped<SqliteFormRecoveryDocumentStore>();
        services.AddScoped<IActualRequestConnectionOwner>(sp => sp.GetRequiredService<DatabaseRequestConnection>());
        services.AddScoped<IOriginalDatabaseScope>(sp => sp.GetRequiredService<DatabaseRequestConnection>());
        return lease;
    }

    private static void RequireHostRoleExpectation(HostRoleExpectation expectation)
    {
        if (expectation.Kind is not (HostKind.Desktop or HostKind.Mobile)
            || expectation.Role is not (LocalInstanceRole.Installed or LocalInstanceRole.Development))
            throw new ArgumentOutOfRangeException(nameof(expectation));
    }

    private static void VerifyOriginalInstanceRole(IOriginalLocalInstanceCapture instance,
        HostRoleExpectation? expectedHostRole, Action verifyContinuingStartup)
    {
        verifyContinuingStartup();
        var role = instance.Role;
        verifyContinuingStartup();
        if (role is not (LocalInstanceRole.Installed or LocalInstanceRole.Development
            or LocalInstanceRole.Test or LocalInstanceRole.Audit))
            throw new InvalidOperationException("The original local instance is not selected.");
        if (expectedHostRole is { } expected && role != expected.Role)
        {
            if (expected.Kind == HostKind.Desktop)
                throw new DesktopProfileConfigurationException(
                    "The original local instance does not match this desktop build's storage profile.");
            throw new MobileProfileConfigurationException(
                "The original local instance does not match this mobile build's storage profile.");
        }
    }

    /// <summary>Preserves existing explicit-provider consumers; omitted providers refuse without leaf effects.</summary>
    /// <remarks>This historical entry does not supply cold baseline or native/request admission.</remarks>
    public static IProcessProfileLease AddProtectedLocalDatabase(
        this IServiceCollection services,
        string databasePath,
        Func<ISecureStorageService> createSecureStorage,
        Action<IProcessProfileLease> retainOwnership,
        IProcessProfileLeaseProvider? leaseProvider = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(createSecureStorage);
        ArgumentNullException.ThrowIfNull(retainOwnership);
        var lease = DatabaseProfileLease.Acquire(
            leaseProvider ?? new ProcessProfileLeaseProvider(), databasePath);
        RetainOriginalLease(lease, retainOwnership);
        RegisterProtectedStorage(services, databasePath, createSecureStorage, lease);
        return lease;
    }

    private static void RetainOriginalLease(
        IProcessProfileLease lease, Action<IProcessProfileLease> retainOwnership)
    {
        // The fixed root callback publishes custody before any baseline/storage/key work.
        try { retainOwnership(lease); }
        catch (Exception transferFailure)
        {
            try { lease.Dispose(); }
            catch (Exception retirementFailure)
            {
                var failure = new AggregateException(
                    "Profile ownership transfer and retirement failed.",
                    transferFailure, retirementFailure);
                failure.Data["Kanakkupilla.UnretiredProfileLease"] = lease;
                throw failure;
            }
            throw;
        }
    }

    /// <summary>
    /// Verifies that an existing SQLCipher database on disk can be opened cleanly using the supplied passphrase.
    /// Does not mutate database schema or rows and returns <c>false</c> when missing or invalid.
    /// </summary>
    public static bool VerifyDatabaseOpensWithKey(string databasePath, string encryptionKey)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || string.IsNullOrEmpty(encryptionKey))
            return false;

        var fullPath = Path.GetFullPath(databasePath);
        if (!File.Exists(fullPath))
            return false;

        SqlCipherRuntime.EnsureInitialized();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            Password = encryptionKey,
        };

        try
        {
            using var connection = new SqliteConnection(builder.ToString());
            connection.Open();
            using var pragmaCommand = connection.CreateCommand();
            pragmaCommand.CommandText = "PRAGMA cipher_version;";
            var version = pragmaCommand.ExecuteScalar() as string;
            if (string.IsNullOrWhiteSpace(version))
                return false;

            using var schemaCommand = connection.CreateCommand();
            schemaCommand.CommandText = "SELECT count(*) FROM sqlite_master;";
            _ = schemaCommand.ExecuteScalar();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    private static void RegisterProtectedStorage(
        IServiceCollection services, string databasePath,
        Func<ISecureStorageService> createSecureStorage, IProcessProfileLease lease)
    {
        var storage = createSecureStorage()
            ?? throw new InvalidOperationException("Protected storage could not be initialized.");
        var key = EncryptionKeyProvider.GetOrCreate(
            storage, databasePath, new ProtectedDatabaseKeyCreationGuard());
        services.AddSingleton<ISecureStorageService>(storage);
        services.AddInfrastructure(databasePath, key);
        services.AddSingleton<IProcessProfileLease>(lease); // Borrowed explicit root-owned instance.
    }
}
