using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using RequestText = Innvt.Framework.Abstractions.Security.SecureStorageRequestText;

namespace Kanakkupilla.Platform.Desktop.Services.Windows;

internal sealed class WindowsDpapiSecureStorageService : ISecureStorageService, IExistingSecureStorageDiscovery
{
    private const uint CryptProtectUiForbidden = 0x1;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly byte[] _entropy;
    private readonly string? _legacyStoragePath;

    public WindowsDpapiSecureStorageService()
        : this(DesktopStorageNames.Installed(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
    {
    }

    public WindowsDpapiSecureStorageService(DesktopStorageNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _path = names.WindowsProtectedStoragePath;
        _entropy = Encoding.UTF8.GetBytes(names.WindowsEntropyName);
        _legacyStoragePath = names.LegacyStoragePath;
    }

    public Task<SecureStorageDiscoveryResult> DiscoverExistingAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = RequestText.GetUtf8ByteCount(key);
        lock (_gate)
        {
            var hasLegacyValues = LegacySecureStorageMigration.HasExistingValues(_legacyStoragePath);
            var values = ReadAll();
            return Task.FromResult(values.TryGetValue(key, out var protectedValue)
                ? SecureStorageDiscoveryResult.Existing(Unprotect(protectedValue, strictEncoding: true))
                : hasLegacyValues ? SecureStorageDiscoveryResult.LegacyUpgradeRequired()
                : SecureStorageDiscoveryResult.Absent());
        }
    }

    public Task<string?> GetAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = RequestText.GetUtf8ByteCount(key);

        lock (_gate)
        {
            var values = ReadAll();
            return Task.FromResult(
                values.TryGetValue(key, out var protectedValue)
                    ? Unprotect(protectedValue)
                    : null);
        }
    }

    public Task SetAsync(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _ = RequestText.GetUtf8ByteCount(key);
        _ = RequestText.GetUtf8ByteCount(value);

        lock (_gate)
        {
            var values = ReadAll();
            values[key] = Protect(value);
            WriteAll(values);
        }

        return Task.CompletedTask;
    }

    public Task<bool> RemoveAsync(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = RequestText.GetUtf8ByteCount(key);

        lock (_gate)
        {
            var values = ReadAll();
            if (!values.Remove(key))
                return Task.FromResult(false);

            WriteAll(values);
            return Task.FromResult(true);
        }
    }

    private Dictionary<string, string> ReadAll()
    {
        try
        {
            // File.Exists also returns false on access failures; only real absence is empty.
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("Windows protected storage exceeds its discovery bound.");
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Windows secure storage is invalid.");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in document.RootElement.EnumerateObject())
                if (string.IsNullOrWhiteSpace(entry.Name) || entry.Value.ValueKind != JsonValueKind.String
                    || !values.TryAdd(entry.Name, entry.Value.GetString()!))
                    throw new InvalidDataException("Windows secure storage contains an invalid or duplicate entry.");
            return values;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw Unavailable("Protected storage could not be read. Existing files were retained.", ex);
        }
    }

    private void WriteAll(Dictionary<string, string> values)
    {
        var temporaryPath = $"{_path}.{Guid.NewGuid():N}.tmp";
        Exception? failure = null;
        try
        {
            // Only the admitted postbaseline mutation path may create the backing directory.
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(
                    values,
                    DesktopJsonContext.Default.DictionaryStringString));
            File.Move(temporaryPath, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var unavailable = Unavailable("Protected storage could not finish its update.", ex);
            failure = unavailable;
            throw unavailable;
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try { File.Delete(temporaryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (failure is null)
                    throw Unavailable("Protected storage could not finish update cleanup.", ex);
                failure.Data["ProtectedStorageTemporaryCleanupFailure"] = ex;
            }
        }
    }

    private string Protect(string value)
    {
        var inputBytes = RequestText.EncodeUtf8(value);
        var input = CreateBlob(inputBytes);
        var entropy = CreateBlob(_entropy);
        try
        {
            if (!CryptProtectData(
                    ref input,
                    null,
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out var output))
            {
                throw CreateCryptographicException("protect");
            }

            try
            {
                return Convert.ToBase64String(Copy(output));
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            Marshal.FreeHGlobal(entropy.Data);
        }
    }

    private string Unprotect(string protectedValue, bool strictEncoding = false)
    {
        byte[] protectedBytes;
        try
        {
            protectedBytes = Convert.FromBase64String(protectedValue);
        }
        catch (FormatException exception)
        {
            throw Unavailable("Protected storage contains invalid protected data.", exception);
        }

        var input = CreateBlob(protectedBytes);
        var entropy = CreateBlob(_entropy);
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    out var description,
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out var output))
            {
                throw CreateCryptographicException("unprotect");
            }

            try
            {
                try
                {
                    return (strictEncoding ? new UTF8Encoding(false, true) : Encoding.UTF8).GetString(Copy(output));
                }
                catch (DecoderFallbackException failure)
                {
                    throw Unavailable("Existing protected storage is corrupt.", failure);
                }
            }
            finally
            {
                LocalFree(description);
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            Marshal.FreeHGlobal(entropy.Data);
        }
    }

    private static DataBlob CreateBlob(byte[] value)
    {
        var data = Marshal.AllocHGlobal(value.Length);
        Marshal.Copy(value, 0, data, value.Length);
        return new DataBlob { Length = value.Length, Data = data };
    }

    private static byte[] Copy(DataBlob blob)
    {
        var bytes = new byte[blob.Length];
        Marshal.Copy(blob.Data, bytes, 0, bytes.Length);
        return bytes;
    }

    private static ProtectedStorageUnavailableException CreateCryptographicException(string operation)
    {
        var error = Marshal.GetLastWin32Error();
        return Unavailable(
            "Protected storage is unavailable. Reopen the app after restoring access to protected storage.",
            new CryptographicException(
                $"Windows DPAPI {operation} failed with error {error}: {new Win32Exception(error).Message}"));
    }

    private static ProtectedStorageUnavailableException Unavailable(string message, Exception cause)
        => new(message, cause);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? dataDescription,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStructure,
        uint flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        out IntPtr dataDescription,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStructure,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
