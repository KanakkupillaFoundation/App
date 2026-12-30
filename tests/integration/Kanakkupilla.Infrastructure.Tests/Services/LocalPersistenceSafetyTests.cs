using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LocalPersistenceSafetyTests : IAsyncLifetime
{
    private const string RecoveryPassword = "local test recovery password";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "kanakkupilla-persistence-safety-" + Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task BusyWalCheckpoint_RefusesMainFileSnapshotUntilReaderFinishes()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_directory, "checkpoint.db"),
            Pooling = false,
            DefaultTimeout = 1,
        }.ToString();
        await using var writer = SqlCipherTestRuntime.CreateConnection(connectionString);
        await using var reader = SqlCipherTestRuntime.CreateConnection(connectionString);
        await writer.OpenAsync();
        await ExecuteAsync(writer, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE Evidence(Value INTEGER); INSERT INTO Evidence VALUES(1);");
        await reader.OpenAsync();
        using var reading = reader.BeginTransaction(deferred: true);
        await using (var select = new SqliteCommand("SELECT COUNT(*) FROM Evidence;", reader, reading))
            Assert.Equal(1L, await select.ExecuteScalarAsync());
        await ExecuteAsync(writer, "INSERT INTO Evidence VALUES(2);");

        await Assert.ThrowsAsync<InvalidOperationException>(() => SqliteWalCheckpoint.RequireCompleteAsync(writer, CancellationToken.None));
        await using (var select = new SqliteCommand("SELECT COUNT(*) FROM Evidence;", reader, reading))
            Assert.Equal(1L, await select.ExecuteScalarAsync());
        reading.Rollback();
        await SqliteWalCheckpoint.RequireCompleteAsync(writer, CancellationToken.None);
        await using var count = new SqliteCommand("SELECT COUNT(*) FROM Evidence;", writer);
        Assert.Equal(2L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task EnabledPinWithoutCredential_RejectsRestoreAndPreservesActiveProfile()
    {
        await using var db = CreateContext("pin.db");
        await db.Database.MigrateAsync();
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Broken backup profile", IsPinEnabled = true, PinHash = null };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var backupService = new BackupService(db, TimeProvider.System);
        await using var backup = new MemoryStream();
        await backupService.ExportAsync(backup, RecoveryPassword);
        user.IsPinEnabled = false;
        user.DisplayName = "Retain this active profile";
        await db.SaveChangesAsync();
        backup.Position = 0;

        var failure = await Assert.ThrowsAsync<BackupException>(() => backupService.ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
        db.ChangeTracker.Clear();
        var retained = await db.Users.SingleAsync();
        Assert.Equal("Retain this active profile", retained.DisplayName);
        Assert.False(retained.IsPinEnabled);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("unknown-version")]
    [InlineData("factor-range")]
    public async Task UnsupportedEnabledPin_RejectsRestoreAndPreservesUsableActiveSecurity(string shape)
    {
        await using var db = CreateContext("unsupported-pin.db");
        await db.Database.MigrateAsync();
        var salt = Convert.ToBase64String(new byte[16]);
        var hash = Convert.ToBase64String(new byte[32]);
        var unsupportedCredential = shape switch
        {
            "malformed" => "not-a-credential",
            "unknown-version" => $"argon2id$v=20$m=19456,t=2,p=1${salt}${hash}",
            "factor-range" => $"argon2id$v=19$m=65537,t=2,p=1${salt}${hash}",
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Unsupported backup profile",
            IsPinEnabled = true,
            PinHash = unsupportedCredential,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var service = new BackupService(db, TimeProvider.System);
        await using var backup = new MemoryStream();
        await service.ExportAsync(backup, RecoveryPassword);

        var hasher = new Argon2PinCredentialHasher();
        user.DisplayName = "Retain this usable active profile";
        user.PinHash = await hasher.HashAsync("8642");
        user.IsBiometricEnabled = true;
        user.FailedPinAttempts = 2;
        user.LastFailedPinAttemptUtc = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        user.PinLockedUntilUtc = user.LastFailedPinAttemptUtc.Value.AddMinutes(1);
        await db.SaveChangesAsync();
        var expected = (user.Id, user.DisplayName, user.PinHash, user.IsPinEnabled,
            user.IsBiometricEnabled, user.FailedPinAttempts, user.LastFailedPinAttemptUtc, user.PinLockedUntilUtc);
        backup.Position = 0;

        var failure = await Assert.ThrowsAsync<BackupException>(() => service.ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
        db.ChangeTracker.Clear();
        var retained = await db.Users.SingleAsync();
        Assert.Equal(expected, (retained.Id, retained.DisplayName, retained.PinHash, retained.IsPinEnabled,
            retained.IsBiometricEnabled, retained.FailedPinAttempts, retained.LastFailedPinAttemptUtc, retained.PinLockedUntilUtc));
        Assert.True((await hasher.VerifyAsync("8642", retained.PinHash!)).Succeeded);
        Assert.False((await hasher.VerifyAsync("4826", retained.PinHash!)).Succeeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupportedHistoricalPin_RestoresExactOriginalHashAndSecurityWithoutUpgrading(bool legacy)
    {
        await using var db = CreateContext("supported-pin.db");
        await db.Database.MigrateAsync();
        var hasher = new Argon2PinCredentialHasher();
        var historicalHash = legacy
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("4826")))
            : await hasher.HashAsync("4826");
        var lastFailure = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Historical protected profile",
            IsPinEnabled = true,
            PinHash = historicalHash,
            IsBiometricEnabled = true,
            FailedPinAttempts = 3,
            LastFailedPinAttemptUtc = lastFailure,
            PinLockedUntilUtc = lastFailure.AddMinutes(2),
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var expected = (user.Id, user.DisplayName, user.IsPinEnabled, user.IsBiometricEnabled,
            user.FailedPinAttempts, user.LastFailedPinAttemptUtc, user.PinLockedUntilUtc);
        var service = new BackupService(db, TimeProvider.System);
        await using var backup = new MemoryStream();
        await service.ExportAsync(backup, RecoveryPassword);
        user.DisplayName = "Later profile";
        user.PinHash = await hasher.HashAsync("8642");
        user.IsBiometricEnabled = false;
        user.FailedPinAttempts = 0;
        user.LastFailedPinAttemptUtc = user.PinLockedUntilUtc = null;
        await db.SaveChangesAsync();
        backup.Position = 0;

        await service.ImportAsync(backup, RecoveryPassword);

        db.ChangeTracker.Clear();
        var restored = await db.Users.SingleAsync();
        Assert.Equal(expected, (restored.Id, restored.DisplayName, restored.IsPinEnabled, restored.IsBiometricEnabled,
            restored.FailedPinAttempts, restored.LastFailedPinAttemptUtc, restored.PinLockedUntilUtc));
        Assert.Equal(historicalHash, restored.PinHash);
        var originalPin = await hasher.VerifyAsync("4826", restored.PinHash!);
        Assert.True(originalPin.Succeeded);
        Assert.Equal(legacy, originalPin.NeedsUpgrade);
        Assert.False((await hasher.VerifyAsync("8642", restored.PinHash!)).Succeeded);
        Assert.False((await hasher.VerifyAsync(RecoveryPassword, restored.PinHash!)).Succeeded);
        Assert.Equal(historicalHash, (await db.Users.AsNoTracking().SingleAsync()).PinHash);
    }

    [Fact]
    public async Task DisabledPinCredential_IsNotInterpretedOrRewrittenByInvariantValidation()
    {
        await using var db = CreateContext("disabled-pin.db");
        await db.Database.MigrateAsync();
        var user = new User { Id = Guid.NewGuid(), IsPinEnabled = false, PinHash = "unrecognized-but-disabled" };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        await DatabaseInvariantValidator.ValidateAsync(db, CancellationToken.None);

        db.ChangeTracker.Clear();
        var retained = await db.Users.SingleAsync();
        Assert.False(retained.IsPinEnabled);
        Assert.Equal("unrecognized-but-disabled", retained.PinHash);
    }

    [Fact]
    public async Task HistoricalBackup_RepairsGuidRepresentationsBeforeReplacingActiveDatabase()
    {
        var ownerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        await using var historic = CreateContext("historic.db");
        await historic.Database.MigrateAsync("20260521143648_InitialPhaseOneLocalCore");
        await historic.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users(Id,DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,IsBiometricEnabled,FontScale,CreatedAtUtc)
            VALUES({ownerId.ToString("D").ToLowerInvariant()},'Historic profile','INR','en','System',0,0,0,1,'2026-05-01 00:00:00');
            INSERT INTO Accounts(Id,UserId,Name,AccountType,Currency,InitialBalance,IsArchived,CreatedAtUtc,SortOrder)
            VALUES({accountId.ToString("N")},{ownerId.ToString("D").ToLowerInvariant()},'Historic account','Savings','INR','100.0',0,'2026-05-01 00:00:00',0);
            """);
        await using var backup = new MemoryStream();
        await new BackupService(historic, TimeProvider.System).ExportAsync(backup, RecoveryPassword);
        await using var active = CreateContext("active.db");
        await active.Database.MigrateAsync();
        active.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Replace this profile" });
        await active.SaveChangesAsync();
        backup.Position = 0;

        await new BackupService(active, TimeProvider.System).ImportAsync(backup, RecoveryPassword);

        active.ChangeTracker.Clear();
        Assert.Equal("Historic profile", (await active.Users.SingleAsync(user => user.Id == ownerId)).DisplayName);
        Assert.Equal("Historic account", (await active.Accounts.SingleAsync(account => account.Id == accountId)).Name);
        Assert.Equal(100m, await new AccountRepository(active, TimeProvider.System).GetCurrentBalanceAsync(accountId));
        await DatabaseInvariantValidator.ValidateAsync(active, CancellationToken.None);
    }

    [Fact]
    public async Task SavingSourceDependency_ArchivesAccountAndRetainsPlanLink()
    {
        await using var db = CreateContext("saving.db");
        await db.Database.MigrateAsync();
        var owner = new User { Id = Guid.NewGuid(), DisplayName = "Local" };
        var account = new Account { Id = Guid.NewGuid(), UserId = owner.Id, Name = "Source", Currency = Currency.INR };
        db.Users.Add(owner);
        db.Accounts.Add(account);
        var saving = new RecurringSaving
        {
            Id = Guid.NewGuid(),
            UserId = owner.Id,
            SourceAccountId = account.Id,
            Name = "Reserve",
            Amount = 100m,
            Currency = Currency.INR,
        };
        db.RecurringSavings.Add(saving);
        await db.SaveChangesAsync();
        var repository = new AccountRepository(db, TimeProvider.System);
        var service = new AccountService(repository, new CurrentUserProvider(new UserRepository(db, TimeProvider.System)));

        Assert.Equal(AccountDeletionResult.Archived, await service.DeleteAsync(account.Id));

        db.ChangeTracker.Clear();
        Assert.True((await db.Accounts.SingleAsync()).IsArchived);
        Assert.Equal(account.Id, (await db.RecurringSavings.SingleAsync()).SourceAccountId);
    }

    [Fact]
    public async Task RepresentationWriteFailure_RollsBackEarlierChangesAndExactGuardDefinitions()
    {
        await using var db = CreateContext("repair-rollback.db");
        await db.Database.MigrateAsync();
        var owner = new User { Id = Guid.NewGuid(), DisplayName = "Retained" };
        db.Users.Add(owner);
        await db.SaveChangesAsync();
        var legacyOwner = owner.Id.ToString("D").ToLowerInvariant();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Users SET Id = {legacyOwner};");
        await db.Database.ExecuteSqlRawAsync("""
            DROP TABLE Tags;
            CREATE TABLE Tags(Id TEXT PRIMARY KEY CHECK(length(Id)=32), Name TEXT NOT NULL, ColorHex TEXT, CreatedAtUtc TEXT NOT NULL);
            CREATE TRIGGER TRG_Test_Retained BEFORE UPDATE OF DisplayName ON Users BEGIN SELECT RAISE(ABORT, 'retained guard'); END;
            """);
        var legacyTag = Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Tags(Id,Name,CreatedAtUtc) VALUES({legacyTag},'retained','2026-09-01 00:00:00');");
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        var guards = await ReadGuardsAsync(connection);

        await Assert.ThrowsAsync<SqliteException>(() => LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));

        await using (var command = new SqliteCommand("SELECT Id FROM Users;", connection))
            Assert.Equal(legacyOwner, await command.ExecuteScalarAsync());
        await using (var command = new SqliteCommand("SELECT Id FROM Tags;", connection))
            Assert.Equal(legacyTag, await command.ExecuteScalarAsync());
        Assert.Equal(guards.ToArray(), (await ReadGuardsAsync(connection)).ToArray());
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("UPDATE Users SET DisplayName='forbidden';"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidOrCollidingIdentifiers_FailBeforeChangingAnyData(bool collision)
    {
        await using var db = CreateContext("repair-preflight.db");
        await db.Database.MigrateAsync();
        var owner = new User { Id = Guid.NewGuid(), DisplayName = "Retained" };
        db.Users.Add(owner);
        await db.SaveChangesAsync();
        if (collision)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Users(Id,DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,IsBiometricEnabled,
                    FontScale,CreatedAtUtc,AreAmountsHidden,AreLocalNotificationsEnabled,FailedPinAttempts,BottomNavigationLayout)
                SELECT {owner.Id.ToString("N")},DisplayName,PreferredCurrency,PreferredLanguage,ThemePreference,HasCompletedSetup,IsPinEnabled,IsBiometricEnabled,
                    FontScale,CreatedAtUtc,AreAmountsHidden,AreLocalNotificationsEnabled,FailedPinAttempts,BottomNavigationLayout FROM Users;
                """);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO Tags(Id,Name,CreatedAtUtc) VALUES('malformed-id','retained','2026-09-01 00:00:00');");
        }
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        var guards = await ReadGuardsAsync(connection);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));

        Assert.Contains(collision ? "Canonical identifier collision" : "Malformed identifier", failure.Message);
        Assert.Equal(guards.ToArray(), (await ReadGuardsAsync(connection)).ToArray());
        await using var count = new SqliteCommand("SELECT COUNT(*) FROM Users;", connection);
        Assert.Equal(collision ? 2L : 1L, await count.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("AccountType", "999")]
    [InlineData("AccountType", "0")]
    [InlineData("AccountType", "savings")]
    [InlineData("AccountType", "")]
    [InlineData("Currency", "999")]
    [InlineData("Currency", "0")]
    [InlineData("Currency", "inr")]
    [InlineData("TransactionType", "999")]
    [InlineData("TransactionType", "0")]
    [InlineData("TransactionType", "expense")]
    [InlineData("TransactionType", "")]
    [InlineData("PreferredCurrency", "999")]
    [InlineData("ThemePreference", "999")]
    [InlineData("CompletedSteps", "256")]
    [InlineData("CompletedSteps", "-1")]
    [InlineData("CompletedSteps", "1.5")]
    [InlineData("SkippedSteps", "512")]
    [InlineData("QuickStartCompletedSteps", "16")]
    public async Task UnsupportedPersistedEnum_RejectsEncryptedRestoreAndRetainsActiveProfile(
        string field, string representation)
    {
        await using var source = CreateContext("enum-source.db");
        var (sourceUser, sourceAccount) = await SeedAdmissionProfileAsync(source, protectedActive: false);
        source.SetupProgress.Add(new SetupProgress { UserId = sourceUser.Id });
        await source.SaveChangesAsync();
        await DatabaseInvariantValidator.ValidateAsync(source, CancellationToken.None);
        if (field == "TransactionType")
        {
            // No posting is supplied: decoded numeric/case aliases used to evade the canonical SQL branches.
            await source.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Transactions(Id,AccountId,Amount,Currency,TransactionType,Category,TransactionDate,CreatedAtUtc,IsOpeningBalance)
                VALUES({Guid.NewGuid()},{sourceAccount.Id},'1.0','INR',{representation},'food','2026-09-01','2026-09-01 00:00:00',0);
                """);
        }
        else
        {
            var update = field switch
            {
                "AccountType" => "UPDATE Accounts SET AccountType = {0};",
                "Currency" => "UPDATE Accounts SET Currency = {0};",
                "PreferredCurrency" => "UPDATE Users SET PreferredCurrency = {0};",
                "ThemePreference" => "UPDATE Users SET ThemePreference = {0};",
                "CompletedSteps" => "UPDATE SetupProgress SET CompletedSteps = {0};",
                "SkippedSteps" => "UPDATE SetupProgress SET SkippedSteps = {0};",
                "QuickStartCompletedSteps" => "UPDATE SetupProgress SET QuickStartCompletedSteps = {0};",
                _ => throw new ArgumentOutOfRangeException(nameof(field)),
            };
            await source.Database.ExecuteSqlRawAsync(update, representation);
        }
        await using var backup = new MemoryStream();
        await new BackupService(source, TimeProvider.System).ExportAsync(backup, RecoveryPassword);
        await using var active = CreateContext("enum-active.db");
        var (activeUser, activeAccount) = await SeedAdmissionProfileAsync(active, protectedActive: true);
        var expected = SecurityState(activeUser);
        var expectedAccount = (activeAccount.Id, activeAccount.UserId, activeAccount.Name,
            activeAccount.Currency, activeAccount.InitialBalance);
        backup.Position = 0;

        var failure = await Assert.ThrowsAsync<BackupException>(() =>
            new BackupService(active, TimeProvider.System).ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
        active.ChangeTracker.Clear();
        var retained = await active.Users.SingleAsync();
        Assert.Equal(expected, SecurityState(retained));
        var retainedAccount = await active.Accounts.SingleAsync();
        Assert.Equal(expectedAccount, (retainedAccount.Id, retainedAccount.UserId, retainedAccount.Name,
            retainedAccount.Currency, retainedAccount.InitialBalance));
        Assert.True((await new Argon2PinCredentialHasher().VerifyAsync("8642", retained.PinHash!)).Succeeded);
        Assert.Empty(await active.Transactions.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalEnumsNullableClosureAndSupportedFlagCombinations_RestoreUnchanged(bool allFlags)
    {
        await using var source = CreateContext("supported-enums-source.db");
        var (owner, account) = await SeedAdmissionProfileAsync(source, protectedActive: false);
        var progress = new SetupProgress
        {
            UserId = owner.Id,
            CompletedSteps = allFlags ? SetupStepFlags.All : SetupStepFlags.Profile | SetupStepFlags.Account,
            SkippedSteps = allFlags ? SetupStepFlags.None : SetupStepFlags.HealthPreview,
            QuickStartCompletedSteps = allFlags ? QuickStartStepFlags.All : QuickStartStepFlags.BaseCurrency | QuickStartStepFlags.AppLock,
            QuickStartMethod = QuickStartMethod.ExistingLocalData,
        };
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = owner.Id,
            Name = "Open loan",
            PrincipalAmount = 1000m,
            OutstandingAmount = 1000m,
            EmiAmount = 100m,
            OriginalTenureMonths = 10,
            RemainingMonths = 10,
            DueDayOfMonth = 1,
            Currency = Currency.INR,
            StartDate = new DateOnly(2026, 9, 1),
        };
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 1m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 9, 1),
        };
        source.SetupProgress.Add(progress);
        source.LoanEmis.Add(loan);
        source.Transactions.Add(transaction);
        source.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            AccountId = account.Id,
            Amount = transaction.Amount,
            Currency = Currency.INR,
            Direction = LedgerDirection.Debit,
        });
        await source.SaveChangesAsync();
        await DatabaseInvariantValidator.ValidateAsync(source, CancellationToken.None);
        await using var backup = new MemoryStream();
        await new BackupService(source, TimeProvider.System).ExportAsync(backup, RecoveryPassword);
        await using var active = CreateContext("supported-enums-active.db");
        await SeedAdmissionProfileAsync(active, protectedActive: true);
        backup.Position = 0;

        await new BackupService(active, TimeProvider.System).ImportAsync(backup, RecoveryPassword);

        active.ChangeTracker.Clear();
        Assert.Equal(owner.Id, (await active.Users.SingleAsync()).Id);
        var restoredProgress = await active.SetupProgress.SingleAsync();
        Assert.Equal(progress.CompletedSteps, restoredProgress.CompletedSteps);
        Assert.Equal(progress.SkippedSteps, restoredProgress.SkippedSteps);
        Assert.Equal(progress.QuickStartCompletedSteps, restoredProgress.QuickStartCompletedSteps);
        Assert.Equal(progress.QuickStartMethod, restoredProgress.QuickStartMethod);
        Assert.Null((await active.LoanEmis.SingleAsync()).ClosureKind);
        var restoredTransaction = await active.Transactions.SingleAsync();
        Assert.Equal(transaction.Id, restoredTransaction.Id);
        Assert.Equal(TransactionType.Expense, restoredTransaction.TransactionType);
        Assert.Equal(LedgerDirection.Debit, (await active.LedgerEntries.SingleAsync()).Direction);
        await DatabaseInvariantValidator.ValidateAsync(active, CancellationToken.None);
    }

    [Theory]
    [InlineData("50.00001", "49.99999")]
    [InlineData("33.33335", "66.66665")]
    public async Task ExcessOwnershipPrecision_RejectsEncryptedRestoreAndRetainsActiveSecurity(
        string firstText, string secondText)
    {
        var firstShare = decimal.Parse(firstText, System.Globalization.CultureInfo.InvariantCulture);
        var secondShare = decimal.Parse(secondText, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(100m, firstShare + secondShare);
        await using var source = CreateContext("invalid-ownership-source.db");
        var (owner, _) = await SeedAdmissionProfileAsync(source, protectedActive: false);
        var (first, second) = await SeedOwnershipAsync(source, owner.Id, 50m, 50m);
        await DatabaseInvariantValidator.ValidateAsync(source, CancellationToken.None);
        await source.Database.ExecuteSqlInterpolatedAsync($"UPDATE AssetOwnerships SET SharePercentage = {firstShare} WHERE Id = {first.Id};");
        await source.Database.ExecuteSqlInterpolatedAsync($"UPDATE AssetOwnerships SET SharePercentage = {secondShare} WHERE Id = {second.Id};");
        await using var backup = new MemoryStream();
        await new BackupService(source, TimeProvider.System).ExportAsync(backup, RecoveryPassword);
        await using var active = CreateContext("invalid-ownership-active.db");
        var (activeUser, activeAccount) = await SeedAdmissionProfileAsync(active, protectedActive: true);
        var expected = SecurityState(activeUser);
        var expectedAccount = (activeAccount.Id, activeAccount.UserId, activeAccount.Name,
            activeAccount.Currency, activeAccount.InitialBalance);
        backup.Position = 0;

        var failure = await Assert.ThrowsAsync<BackupException>(() =>
            new BackupService(active, TimeProvider.System).ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
        active.ChangeTracker.Clear();
        var retained = await active.Users.SingleAsync();
        Assert.Equal(expected, SecurityState(retained));
        var retainedAccount = await active.Accounts.SingleAsync();
        Assert.Equal(expectedAccount, (retainedAccount.Id, retainedAccount.UserId, retainedAccount.Name,
            retainedAccount.Currency, retainedAccount.InitialBalance));
        Assert.True((await new Argon2PinCredentialHasher().VerifyAsync("8642", retained.PinHash!)).Succeeded);
        Assert.Empty(await active.Assets.ToListAsync());
        Assert.Empty(await active.AssetOwnerships.ToListAsync());
    }

    [Theory]
    [InlineData("33.3333", "66.6667")]
    [InlineData("33.333300", "66.666700")]
    public async Task RepresentableOwnershipIncludingTrailingZeros_RestoresOriginalValues(
        string firstText, string secondText)
    {
        var firstShare = decimal.Parse(firstText, System.Globalization.CultureInfo.InvariantCulture);
        var secondShare = decimal.Parse(secondText, System.Globalization.CultureInfo.InvariantCulture);
        await using var source = CreateContext("valid-ownership-source.db");
        var (owner, _) = await SeedAdmissionProfileAsync(source, protectedActive: false);
        var (first, second) = await SeedOwnershipAsync(source, owner.Id, firstShare, secondShare);
        await DatabaseInvariantValidator.ValidateAsync(source, CancellationToken.None);
        await using var backup = new MemoryStream();
        await new BackupService(source, TimeProvider.System).ExportAsync(backup, RecoveryPassword);
        await using var active = CreateContext("valid-ownership-active.db");
        await SeedAdmissionProfileAsync(active, protectedActive: true);
        backup.Position = 0;

        await new BackupService(active, TimeProvider.System).ImportAsync(backup, RecoveryPassword);

        active.ChangeTracker.Clear();
        Assert.Equal(owner.Id, (await active.Users.SingleAsync()).Id);
        Assert.Equal(firstShare, (await active.AssetOwnerships.SingleAsync(row => row.Id == first.Id)).SharePercentage);
        Assert.Equal(secondShare, (await active.AssetOwnerships.SingleAsync(row => row.Id == second.Id)).SharePercentage);
        Assert.Equal(100m, (await active.AssetOwnerships.ToListAsync()).Sum(row => row.SharePercentage));
        await DatabaseInvariantValidator.ValidateAsync(active, CancellationToken.None);
    }

    private static async Task<(User User, Account Account)> SeedAdmissionProfileAsync(
        KanakkupillaDbContext db, bool protectedActive)
    {
        await db.Database.MigrateAsync();
        var failedAt = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = protectedActive ? "Retain active profile" : "Backup profile",
            IsPinEnabled = protectedActive,
            IsBiometricEnabled = protectedActive,
            PinHash = protectedActive ? await new Argon2PinCredentialHasher().HashAsync("8642") : null,
            FailedPinAttempts = protectedActive ? 2 : 0,
            LastFailedPinAttemptUtc = protectedActive ? failedAt : null,
            PinLockedUntilUtc = protectedActive ? failedAt.AddMinutes(1) : null,
        };
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = "Retained account",
            AccountType = AccountType.Savings,
            Currency = Currency.INR,
        };
        db.Users.Add(user);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return (user, account);
    }

    private static async Task<(AssetOwnership First, AssetOwnership Second)> SeedOwnershipAsync(
        KanakkupillaDbContext db, Guid userId, decimal firstShare, decimal secondShare)
    {
        var member = new HouseholdMember { Id = Guid.NewGuid(), UserId = userId, Name = "Other owner" };
        var asset = Asset.Create(userId, "Retained asset", AssetCategory.Other, null, DateTime.UtcNow);
        var first = AssetOwnership.Create(asset.Id, null, firstShare, DateTime.UtcNow);
        var second = AssetOwnership.Create(asset.Id, member.Id, secondShare, DateTime.UtcNow);
        db.HouseholdMembers.Add(member);
        db.Assets.Add(asset);
        db.AssetOwnerships.AddRange(first, second);
        await db.SaveChangesAsync();
        return (first, second);
    }

    private static (Guid, string, string?, bool, bool, int, DateTime?, DateTime?) SecurityState(User user)
        => (user.Id, user.DisplayName, user.PinHash, user.IsPinEnabled, user.IsBiometricEnabled,
            user.FailedPinAttempts, user.LastFailedPinAttemptUtc, user.PinLockedUntilUtc);

    private KanakkupillaDbContext CreateContext(string fileName)
    {
        SqlCipherTestRuntime.EnsureInitialized();
        return new(new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_directory, fileName),
            Password = "test-device-key",
            Pooling = false,
        }.ToString()).Options);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = new SqliteCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<(string Name, string Sql)>> ReadGuardsAsync(SqliteConnection connection)
    {
        await using var command = new SqliteCommand("SELECT name,sql FROM sqlite_master WHERE type='trigger' ORDER BY name;", connection);
        var result = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add((reader.GetString(0), reader.GetString(1)));
        return result;
    }
}
