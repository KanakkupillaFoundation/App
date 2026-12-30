namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Refuses a new device key while protected recovery data still belongs to the profile.</summary>
public interface IDatabaseKeyCreationGuard
{
    /// <summary>
    /// Checks the explicit database path without reading database or key contents.
    /// The caller must hold the profile's process ownership through startup.
    /// </summary>
    void RequireNoProtectedRecoveryData(string databasePath);
}
