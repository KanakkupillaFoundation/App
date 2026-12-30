using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Fixed product names bound to one captured mobile host identifier. This is a
/// naming check, not native container, signing, provider or filesystem admission.
/// </summary>
public sealed class MobileStorageNames
{
    public const string InstalledIdentifier = "com.kanakkupilla.kanakkupilla";
    public const string DevelopmentIdentifier = "com.kanakkupilla.kanakkupilla.development";

    private MobileStorageNames(string hostIdentifier)
    {
        HostIdentifier = hostIdentifier;
        ExpectedRole = hostIdentifier == InstalledIdentifier
            ? LocalInstanceRole.Installed : LocalInstanceRole.Development;
    }

    public string HostIdentifier { get; }
    public LocalInstanceRole ExpectedRole { get; }
    public string IosKeychainServiceName => HostIdentifier;

    /// <summary>
    /// The declaration comes from the original compiled platform, never from
    /// an intent, configuration string or the native identifier being checked.
    /// </summary>
    public static MobileStorageNames Bind(string declaredIdentifier, string? originalHostIdentifier)
    {
        if (declaredIdentifier is not (InstalledIdentifier or DevelopmentIdentifier)
            || !string.Equals(declaredIdentifier, originalHostIdentifier, StringComparison.Ordinal))
            throw new MobileProfileConfigurationException(
                "This application build does not match its mobile storage profile. Reinstall the matching build without resetting existing data.");

        return new MobileStorageNames(declaredIdentifier);
    }
}
