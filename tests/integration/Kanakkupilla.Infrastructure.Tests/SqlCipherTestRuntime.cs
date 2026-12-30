using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;

namespace Kanakkupilla.Infrastructure.Tests;

/// <summary>
/// Explicit provider setup for real SQLite fixtures; InMemory and fake-service
/// tests never enter this path. Configuration alone does not load native code.
/// </summary>
internal static class SqlCipherTestRuntime
{
    internal static void Configure() => SqlCipherRuntime.Configure(SqlCipherProviderMode.Dynamic);

    internal static void EnsureInitialized()
    {
        Configure();
        SqlCipherRuntime.EnsureInitialized();
    }

    internal static SqliteConnection CreateConnection(string connectionString)
    {
        EnsureInitialized();
        return new SqliteConnection(connectionString);
    }
}
