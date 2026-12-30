using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure.Data;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>Preserves encrypted recovery material when its device key is unavailable.</summary>
public sealed class ProtectedDatabaseKeyCreationGuard : IDatabaseKeyCreationGuard
{
    public void RequireNoProtectedRecoveryData(string databasePath)
        => DatabaseFileRecovery.RequireNoProtectedRecoveryData(databasePath);
}
