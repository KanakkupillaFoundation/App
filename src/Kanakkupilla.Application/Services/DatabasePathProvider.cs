namespace Kanakkupilla.Application.Services;

/// <summary>
/// Provides the canonical database file path for the application.
/// Used during DI composition (before ServiceProvider is built) to configure
/// the EF Core connection string.
/// </summary>
public static class DatabasePathProvider
{
    private const string AppFolderName = "Kanakkupilla";
    private const string DatabaseFileName = "kanakkupilla.db";

    /// <summary>
    /// Returns the default database path. Uses LocalApplicationData which maps to:
    /// - Android: app-internal files directory
    /// - iOS: Library directory (excluded from iCloud backup by default)
    /// - macOS/Windows: standard app data location
    /// </summary>
    public static string GetDefaultDatabasePath()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppFolderName);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, DatabaseFileName);
    }
}
