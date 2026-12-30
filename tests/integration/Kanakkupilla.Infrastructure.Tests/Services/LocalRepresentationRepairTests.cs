using System.Data;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LocalRepresentationRepairTests
{
    [Fact]
    public async Task HistoricMigrationIds_RoundTripThroughCurrentProviderAndRemainIdempotent()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = CreateContext(connection);
        await db.Database.MigrateAsync("20260521143648_InitialPhaseOneLocalCore");
        var owner = Guid.NewGuid();
        var account = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users (Id, DisplayName, PreferredCurrency, PreferredLanguage, ThemePreference,
                HasCompletedSetup, IsPinEnabled, IsBiometricEnabled, FontScale, CreatedAtUtc)
            VALUES ({owner.ToString("D").ToLowerInvariant()}, 'Local', 'INR', 'en', 'System', 0, 0, 0, 1, '2026-05-01 00:00:00');
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Accounts (Id, UserId, Name, AccountType, Currency, InitialBalance, IsArchived, CreatedAtUtc, SortOrder)
            VALUES ({account.ToString("N")}, {owner.ToString("D").ToLowerInvariant()}, 'Savings', 'Savings', 'INR', '100.0', 0, '2026-05-01 00:00:00', 0);
            """);
        await db.Database.MigrateAsync();
        var before = await ReadIdentifiersAsync(connection);
        Assert.Contains(before, value => value.Length == 32 || value != value.ToUpperInvariant());

        await LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None);
        await LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None);

        Assert.Equal(owner, (await db.Users.SingleAsync(user => user.Id == owner)).Id);
        Assert.Equal(account, (await db.Accounts.SingleAsync(item => item.Id == account)).Id);
        var transaction = Assert.Single(await db.Transactions.ToListAsync());
        Assert.NotNull(await db.Transactions.SingleOrDefaultAsync(item => item.Id == transaction.Id));
        var posting = Assert.Single(await db.LedgerEntries.ToListAsync());
        Assert.NotNull(await db.LedgerEntries.SingleOrDefaultAsync(item => item.Id == posting.Id));
        Assert.All(await ReadIdentifiersAsync(connection), value => Assert.Equal(Guid.Parse(value).ToString("D").ToUpperInvariant(), value));
    }

    [Fact]
    public async Task DerivedUnicodeKeys_AreRebuiltWithoutChangingOriginalTextOrGuards()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = CreateContext(connection);
        await db.Database.MigrateAsync();
        var owner = new User { Id = Guid.NewGuid(), DisplayName = "Local" };
        db.Users.Add(owner);
        db.MerchantAliases.AddRange(
            Alias(owner.Id, "കാമ", "കമ"), Alias(owner.Id, "കമ", "OTHER"));
        await db.SaveChangesAsync();
        const string guardSql = "CREATE TRIGGER TRG_Test_NoUserRename BEFORE UPDATE OF DisplayName ON Users BEGIN SELECT RAISE(ABORT, 'retained guard'); END";
        await db.Database.ExecuteSqlRawAsync(guardSql);
        await LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None);
        var aliases = await db.MerchantAliases.OrderBy(alias => alias.AliasText).ToListAsync();
        Assert.Contains(aliases, alias => alias.AliasText == "കാമ" && alias.NormalizedAlias == "കാമ");
        Assert.Contains(aliases, alias => alias.AliasText == "കമ" && alias.NormalizedAlias == "കമ");
        await DatabaseInvariantValidator.ValidateAsync(db, CancellationToken.None);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE name = 'TRG_Test_NoUserRename';";
        Assert.Equal(guardSql, await command.ExecuteScalarAsync());
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync("UPDATE Users SET DisplayName = 'changed';"));
    }

    [Fact]
    public async Task TrueAliasCollision_RollsBackEverythingAndNeverChoosesAnOwnerRow()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = CreateContext(connection);
        await db.Database.MigrateAsync();
        var owner = new User { Id = Guid.NewGuid(), DisplayName = "Local" };
        db.Users.Add(owner);
        db.MerchantAliases.AddRange(Alias(owner.Id, "Fresh-market", "LEGACY ONE"), Alias(owner.Id, "fresh market", "LEGACY TWO"));
        await db.SaveChangesAsync();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));
        Assert.Contains("Canonical alias collision", exception.Message);
        Assert.Equal(["LEGACY ONE", "LEGACY TWO"], await db.MerchantAliases.OrderBy(alias => alias.NormalizedAlias).Select(alias => alias.NormalizedAlias).ToArrayAsync());
        Assert.Equal(2, await db.MerchantAliases.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_notification_failure_returns_the_owned_connection_and_retains_first(bool failClose)
    {
        SqlCipherTestRuntime.EnsureInitialized();
        await using var connection = new RepairConnection("Data Source=:memory:");
        await using var db = CreateContext(connection);
        var first = new InvalidOperationException("original open notification");
        var closeFailure = new IOException("original close notification");
        StateChangeEventHandler handler = (_, args) =>
        {
            if (args.CurrentState == ConnectionState.Open) throw first;
            if (failClose && args.CurrentState == ConnectionState.Closed) throw closeFailure;
        };
        connection.StateChange += handler;
        try
        {
            var error = await Record.ExceptionAsync(() =>
                LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));
            if (failClose)
            {
                var combined = Assert.IsType<AggregateException>(error);
                Assert.Equal(2, combined.InnerExceptions.Count);
                Assert.Same(first, combined.InnerExceptions[0]);
                Assert.Same(closeFailure, combined.InnerExceptions[1]);
            }
            else Assert.Same(first, error);
            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.Equal(new[] { "close" }, connection.Calls);
            Assert.Empty(connection.RemovalSawNoTransaction);
        }
        finally { connection.StateChange -= handler; }
    }

    [Theory]
    [InlineData("guid", false)]
    [InlineData("alias", false)]
    [InlineData("guid", true)]
    [InlineData("alias", true)]
    public async Task Partial_function_registration_returns_attempts_without_closing_a_caller_open_connection(
        string failedFunction, bool callerOpen)
    {
        SqlCipherTestRuntime.EnsureInitialized();
        await using var connection = new RepairConnection("Data Source=:memory:");
        if (callerOpen) await connection.OpenAsync();
        await using var db = CreateContext(connection);
        var first = new InvalidOperationException("original partial registration");
        connection.FailRegistration = failedFunction == "guid" ? RepairConnection.GuidName : RepairConnection.AliasName;
        connection.RegistrationFailure = first;
        connection.Calls.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));

        Assert.Same(first, error);
        var expected = failedFunction == "guid"
            ? new List<string> { "+guid", "-guid" }
            : new List<string> { "+guid", "+alias", "-guid", "-alias" };
        if (!callerOpen) expected.Add("close");
        Assert.Equal(expected, connection.Calls);
        Assert.Equal(callerOpen ? ConnectionState.Open : ConnectionState.Closed, connection.State);
        Assert.Equal(failedFunction == "guid" ? 1 : 2, connection.RemovalSawNoTransaction.Count);
        Assert.All(connection.RemovalSawNoTransaction, value => Assert.True(value));
        if (!callerOpen) await connection.OpenAsync();
        await RequireRepairFunctionsAbsentAsync(connection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repair_body_failure_retires_transaction_then_attempts_each_cleanup_in_order(bool callerOpen)
    {
        SqlCipherTestRuntime.EnsureInitialized();
        await using var connection = new RepairConnection("Data Source=:memory:");
        if (callerOpen) await connection.OpenAsync();
        await using var db = CreateContext(connection);
        var guidFailure = new IOException("original guid removal");
        var aliasFailure = new IOException("original alias removal");
        var closeFailure = new IOException("original close notification");
        connection.RemovalFailures.Add(RepairConnection.GuidName, guidFailure);
        connection.RemovalFailures.Add(RepairConnection.AliasName, aliasFailure);
        StateChangeEventHandler handler = (_, args) =>
        {
            if (args.CurrentState == ConnectionState.Closed) throw closeFailure;
        };
        connection.StateChange += handler;
        try
        {
            // The real empty database fails the original required-column validation inside its transaction.
            var combined = await Assert.ThrowsAsync<AggregateException>(() =>
                LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));
            Assert.Equal(callerOpen ? 3 : 4, combined.InnerExceptions.Count);
            var body = Assert.IsType<InvalidOperationException>(combined.InnerExceptions[0]);
            Assert.Contains("Required identifier column", body.Message);
            Assert.Same(guidFailure, combined.InnerExceptions[1]);
            Assert.Same(aliasFailure, combined.InnerExceptions[2]);
            if (!callerOpen) Assert.Same(closeFailure, combined.InnerExceptions[3]);
            var expected = new List<string> { "+guid", "+alias", "-guid", "-alias" };
            if (!callerOpen) expected.Add("close");
            Assert.Equal(expected, connection.Calls);
            Assert.Equal(2, connection.RemovalSawNoTransaction.Count);
            Assert.All(connection.RemovalSawNoTransaction, value => Assert.True(value));
            Assert.Equal(callerOpen ? ConnectionState.Open : ConnectionState.Closed, connection.State);
        }
        finally { connection.StateChange -= handler; }
    }

    [Fact]
    public async Task Closed_entry_success_returns_the_same_connection_and_keeps_repair_idempotent()
    {
        SqlCipherTestRuntime.EnsureInitialized();
        var directory = Path.Combine(Path.GetTempPath(), "kp-representation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var settings = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "repair.db"),
                Pooling = false,
            };
            await using var connection = new RepairConnection(settings.ToString());
            await connection.OpenAsync();
            await using var db = CreateContext(connection);
            await db.Database.MigrateAsync();
            var owner = new User { Id = Guid.NewGuid(), DisplayName = "Original owner" };
            var alias = Alias(owner.Id, "കാമ", "LEGACY KEY");
            db.Users.Add(owner);
            db.MerchantAliases.Add(alias);
            await db.SaveChangesAsync();
            await connection.CloseAsync();
            connection.Calls.Clear();

            await LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None);
            await LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None);

            Assert.Same(connection, db.Database.GetDbConnection());
            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.Equal(2, connection.Calls.Count(call => call == "close"));
            Assert.Equal(4, connection.RemovalSawNoTransaction.Count);
            Assert.All(connection.RemovalSawNoTransaction, value => Assert.True(value));
            await connection.OpenAsync();
            var retained = await db.MerchantAliases.AsNoTracking().SingleAsync(item => item.Id == alias.Id);
            Assert.Equal("കാമ", retained.AliasText);
            Assert.Equal("കാമ", retained.NormalizedAlias);
            Assert.Equal("Original owner", (await db.Users.AsNoTracking().SingleAsync(item => item.Id == owner.Id)).DisplayName);
            await RequireRepairFunctionsAbsentAsync(connection);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Caller_transaction_is_refused_without_taking_connection_or_function_ownership()
    {
        SqlCipherTestRuntime.EnsureInitialized();
        await using var connection = new RepairConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = CreateContext(connection);
        await using var transaction = await db.Database.BeginTransactionAsync();
        connection.Calls.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalDataRepresentationReconciler.ReconcileAsync(db, CancellationToken.None));

        Assert.Contains("requires its own transaction", error.Message);
        Assert.Same(transaction, db.Database.CurrentTransaction);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Empty(connection.Calls);
        Assert.Empty(connection.RemovalSawNoTransaction);
    }

    private static async Task RequireRepairFunctionsAbsentAsync(SqliteConnection connection)
    {
        foreach (var name in new[] { RepairConnection.GuidName, RepairConnection.AliasName })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {name}($value);";
            command.Parameters.AddWithValue("$value", name == RepairConnection.GuidName
                ? "F869C692-7F07-49AE-A2BC-137C3B666832" : "Coffee");
            await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteScalarAsync());
        }
    }

    private sealed class RepairConnection(string connectionString) : SqliteConnection(connectionString)
    {
        public const string GuidName = "kanakkupilla_canonical_guid";
        public const string AliasName = "kanakkupilla_canonical_alias";
        public List<string> Calls { get; } = [];
        public List<bool> RemovalSawNoTransaction { get; } = [];
        public string? FailRegistration { get; set; }
        public Exception? RegistrationFailure { get; set; }
        public Dictionary<string, Exception> RemovalFailures { get; } = new(StringComparer.Ordinal);

        public override void CreateFunction<T1, TResult>(string name, Func<T1, TResult>? function,
            bool isDeterministic = false)
        {
            if (name != GuidName && name != AliasName)
            {
                base.CreateFunction(name, function, isDeterministic);
                return;
            }
            var removal = function is null;
            Calls.Add((removal ? "-" : "+") + (name == GuidName ? "guid" : "alias"));
            if (removal) RemovalSawNoTransaction.Add(Transaction is null);
            // Enter the real provider first: injected failure can follow an actual partial registration/removal.
            base.CreateFunction(name, function, isDeterministic);
            if (!removal && name == FailRegistration) throw RegistrationFailure!;
            if (removal && RemovalFailures.TryGetValue(name, out var failure)) throw failure;
        }

        public override void Close()
        {
            Calls.Add("close");
            base.Close();
        }
    }

    private static MerchantAlias Alias(Guid owner, string text, string key) => new()
    {
        Id = Guid.NewGuid(),
        UserId = owner,
        TransactionType = TransactionType.Expense,
        AliasText = text,
        NormalizedAlias = key,
        Category = "groceries",
        Labels = string.Empty,
        CreatedAtUtc = DateTime.UtcNow,
        UpdatedAtUtc = DateTime.UtcNow,
    };

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(connection).Options);

    private static async Task<List<string>> ReadIdentifiersAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM Users UNION ALL SELECT Id FROM Accounts UNION ALL SELECT Id FROM Transactions UNION ALL SELECT Id FROM LedgerEntries;";
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) result.Add(reader.GetString(0));
        return result;
    }
}
