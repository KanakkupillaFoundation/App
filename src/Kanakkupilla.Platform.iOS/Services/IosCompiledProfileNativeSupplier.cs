using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Platform.iOS.Storage;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Host adapter around <see cref="IosProfileNativeSupplier"/> for verifying ABI 1 native
/// contract metadata (<c>libinnvt_profile_ios.a</c>) and validating staged static archive paths.
/// Wraps ABI 1 metadata and contract verification only and does not supply a SQLCipher key,
/// iOS Keychain provider gate, or full cold <see cref="IProtectedDatabaseProfileAdmission"/>.
/// </summary>
internal static class IosCompiledProfileNativeSupplier
{
    /// <summary>
    /// Verifies the compiled ABI 1 iOS profile native metadata and wire result struct layout
    /// without invoking any <c>__Internal</c> P/Invoke entry points.
    /// </summary>
    public static bool TryProbeCompiledContract(
        out uint abiVersion,
        out int exportCount,
        out int wireResultBytes,
        out string? errorMessage)
    {
        abiVersion = IosProfileNativeSupplier.ExpectedAbiVersion;
        exportCount = IosProfileNativeSupplier.ExpectedExports.Count;
        wireResultBytes = Marshal.SizeOf<IosProfileNativeResult>();

        if (abiVersion != 1)
        {
            errorMessage = $"Unexpected iOS profile native ABI version {abiVersion} (expected 1).";
            return false;
        }

        if (exportCount != IosProfileNativeSupplier.ExpectedExportCount)
        {
            errorMessage = $"Unexpected iOS profile native export count {exportCount} (expected {IosProfileNativeSupplier.ExpectedExportCount}).";
            return false;
        }

        if (wireResultBytes != IosProfileNativeSupplier.ExpectedWireResultBytes)
        {
            errorMessage = $"Unexpected iOS profile native wire result size {wireResultBytes} bytes (expected {IosProfileNativeSupplier.ExpectedWireResultBytes}).";
            return false;
        }

        errorMessage = null;
        return true;
    }

    /// <summary>
    /// Validates a staged <c>libinnvt_profile_ios.a</c> filesystem archive path via
    /// <see cref="IosProfileNativeSupplier.TryValidateStagedLibraryPath"/>.
    /// </summary>
    public static bool TryValidateStagedArchive(
        string candidateLibraryPath,
        [NotNullWhen(true)] out string? exactLibraryPath,
        out string? errorMessage)
    {
        return IosProfileNativeSupplier.TryValidateStagedLibraryPath(
            candidateLibraryPath,
            out exactLibraryPath,
            out errorMessage);
    }
}
