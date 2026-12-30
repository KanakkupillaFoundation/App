using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Kanakkupilla's desktop storage names for a host-selected instance.
/// This mapping performs no I/O and does not establish filesystem or lease admission.
/// The host captures it once and binds it to Framework's accepted instance/entry capture.
/// </summary>
public sealed class DesktopStorageNames
{
    public const string DevelopmentHomeEnvironmentVariable = "KANAKKUPILLA_DEVELOPMENT_HOME";

    private DesktopStorageNames(
        string directory,
        string macKeychainService,
        string windowsEntropyName,
        string? legacyStoragePath,
        LocalInstanceRole expectedRole)
    {
        DataDirectory = directory;
        DatabasePath = Path.Combine(directory, "kanakkupilla.db");
        MacKeychainService = macKeychainService;
        WindowsProtectedStoragePath = Path.Combine(directory, "secure-storage.v1.json");
        WindowsEntropyName = windowsEntropyName;
        LegacyStoragePath = legacyStoragePath;
        ExpectedRole = expectedRole;
    }

    public string DataDirectory { get; }
    public string DatabasePath { get; }
    public string MacKeychainService { get; }
    public string WindowsProtectedStoragePath { get; }
    public string WindowsEntropyName { get; }
    public string? LegacyStoragePath { get; }
    public LocalInstanceRole ExpectedRole { get; }

    public static DesktopStorageNames Installed(string localApplicationData)
    {
        var directory = Path.Combine(RequireAbsoluteHome(localApplicationData), "Kanakkupilla");
        return new DesktopStorageNames(
            directory,
            "com.kanakkupilla.desktop",
            "Kanakkupilla desktop secure storage v1",
            Path.Combine(directory, "secure-storage.json"), LocalInstanceRole.Installed);
    }

    public static DesktopStorageNames DeclaredDevelopment(
        string? developmentHome,
        string localApplicationData)
    {
        // Never fall back to the installed profile when a development launch is unconfigured.
        var home = RequireAbsoluteHome(developmentHome);
        var installedHome = Installed(localApplicationData).DataDirectory;
        if (IsSameOrDescendant(home, installedHome) || IsSameOrDescendant(installedHome, home))
            throw new DesktopProfileConfigurationException(
                "The development data home must be separate from the installed app's data.");

        // This is a stable product key name, not proof that an entry/instance is trusted.
        // Physical aliases and ancestry must be refused by the original Framework admission.
        var identityPath = OperatingSystem.IsWindows() ? home.ToUpperInvariant() : home;
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identityPath)))
            .ToLowerInvariant();
        return new DesktopStorageNames(
            home,
            "com.kanakkupilla.desktop.development." + identity,
            "Kanakkupilla development secure storage v1|" + identity,
            legacyStoragePath: null, expectedRole: LocalInstanceRole.Development);
    }

    private static string RequireAbsoluteHome(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || !Path.IsPathFullyQualified(value))
            throw new DesktopProfileConfigurationException(
                "Supply an explicit absolute data home for this desktop instance.");

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new DesktopProfileConfigurationException(
                "The desktop data home is invalid.", ex);
        }
    }

    private static bool IsSameOrDescendant(string candidate, string parent)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(candidate, parent, comparison)
            || candidate.StartsWith(Path.EndsInDirectorySeparator(parent)
                ? parent : parent + Path.DirectorySeparatorChar, comparison);
    }
}
