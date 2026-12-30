using System.Diagnostics.CodeAnalysis;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.Desktop.Storage.Darwin;

namespace Kanakkupilla.Platform.Desktop.Services.Startup;

/// <summary>
/// Host adapter around <see cref="DarwinProfileNativeSupplier"/> for staged ABI 1
/// `libinnvt_profile_darwin.dylib` verification and profile lease binding on macOS.
/// Does not supply a SQLCipher key, Keychain provider gate, or full
/// <see cref="IOriginalDarwinExistingStartupSource"/> / <see cref="IProtectedDatabaseProfileAdmission"/>.
/// </summary>
internal static class DarwinCompiledProfileNativeSupplier
{
    public static bool TryResolveStagedImage(
        string? stagedOrArtifactsRoot,
        [NotNullWhen(true)] out string? verifiedImagePath,
        [NotNullWhen(true)] out DarwinProfileNativeManifest? manifest,
        out string? errorMessage)
    {
        verifiedImagePath = null;
        manifest = null;

        if (!OperatingSystem.IsMacOS())
        {
            errorMessage = "Compiled Darwin profile native resolution requires macOS.";
            return false;
        }

        return DarwinProfileNativeSupplier.TryResolveVerifiedImagePath(
            stagedOrArtifactsRoot,
            out verifiedImagePath,
            out manifest,
            out errorMessage);
    }

    public static IProfileLeaseAdmissionBinding CreateLeaseBinding(DarwinProfileFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Compiled Darwin profile lease binding requires macOS.");

        return DarwinProfileNativeSupplier.CreateLeaseBinding(frame);
    }

    public static ProcessProfileLeaseProvider CreateLeaseProvider(DarwinProfileFrame frame)
    {
        return new ProcessProfileLeaseProvider(CreateLeaseBinding(frame));
    }
}
