using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Platform;

/// <summary>Linked into each mobile executable with its explicit build declaration.</summary>
internal static class CompiledMobileStorageIdentity
{
#if KANAKKUPILLA_MOBILE_DEVELOPMENT && KANAKKUPILLA_MOBILE_INSTALLED
#error A mobile build must declare exactly one storage identity.
#elif KANAKKUPILLA_MOBILE_DEVELOPMENT
    private const string ExpectedIdentifier = MobileStorageNames.DevelopmentIdentifier;
#elif KANAKKUPILLA_MOBILE_INSTALLED
    private const string ExpectedIdentifier = MobileStorageNames.InstalledIdentifier;
#else
#error A mobile build must explicitly declare its supported storage identity.
#endif

    public static MobileStorageNames Bind(string? originalHostIdentifier)
        => MobileStorageNames.Bind(ExpectedIdentifier, originalHostIdentifier);
}
