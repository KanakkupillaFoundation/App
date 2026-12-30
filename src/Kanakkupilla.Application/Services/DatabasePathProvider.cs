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
    /// Returns the captured desktop database name without creating or opening any entry.
    /// The original host must admit the instance and its parent before directory creation.
    /// </summary>
    public static string GetDatabasePath(DesktopStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.DatabasePath;
    }

    /// <summary>
    /// Returns the default database path. Uses LocalApplicationData which maps to:
    /// - Android: app-internal files directory
    /// - iOS: Documents directory
    /// - macOS/Windows: standard app data location
    /// </summary>
    public static string GetDefaultDatabasePath()
    {
        return GetDatabasePathFromCapturedParent(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    /// <summary>
    /// Selects a name beneath the original host's captured application-data parent.
    /// This does not create, open or admit the parent or database.
    /// </summary>
    public static string GetDatabasePathFromCapturedParent(string? capturedParent)
    {
        if (string.IsNullOrWhiteSpace(capturedParent) || !Path.IsPathFullyQualified(capturedParent))
            throw new ArgumentException("An absolute captured application-data parent is required.", nameof(capturedParent));

        return Path.Combine(capturedParent, AppFolderName, DatabaseFileName);
    }
}
