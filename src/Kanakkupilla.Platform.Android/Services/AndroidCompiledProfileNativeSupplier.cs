using System.Diagnostics.CodeAnalysis;
using Innvt.Framework.Core.Lifetime;
using Innvt.Framework.Platform.Android.Storage;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Host adapter around <see cref="AndroidProfileNativeSupplier"/> for resolving packaged
/// `libinnvt_android_profile_io.so` and creating a retained ABI 1 native image handle.
/// Does not supply cold baseline, Keystore, or SQLCipher profile admission.
/// </summary>
internal static class AndroidCompiledProfileNativeSupplier
{
    public static bool TryResolvePackagedImage(
        global::Android.Content.Context context,
        [NotNullWhen(true)] out string? exactLibraryPath,
        out string? errorMessage)
    {
        return AndroidProfileNativeSupplier.TryResolvePackagedLibraryPath(
            context,
            out exactLibraryPath,
            out errorMessage);
    }

    public static AndroidProfileNativeImageHandle CreateRetainedImageHandle(
        string exactAbsoluteLibraryPath,
        OperationLocalExceptionKeeper keeper)
    {
        return AndroidProfileNativeSupplier.CreateImageHandle(exactAbsoluteLibraryPath, keeper);
    }
}
