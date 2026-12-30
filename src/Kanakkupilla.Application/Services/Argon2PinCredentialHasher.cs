using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Contracts.Crypto;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Application.Services;

public sealed class Argon2PinCredentialHasher : IPinCredentialHasher
{
    private const string Algorithm = "argon2id";
    private const int Version = 19;
    private const int MemorySizeKiB = 19 * 1024;
    private const int Iterations = 2;
    private const int Parallelism = 1;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly IPqcCryptoProvider _pqcCrypto;

    public Argon2PinCredentialHasher()
        : this(new BouncyCastlePqcCryptoProvider(preferNativeNet10: true))
    {
    }

    public Argon2PinCredentialHasher(IPqcCryptoProvider pqcCrypto)
    {
        ArgumentNullException.ThrowIfNull(pqcCrypto);
        _pqcCrypto = pqcCrypto;
    }

    /// <summary>Checks the stored format only; this does not authenticate a PIN.</summary>
    public static bool IsSupportedCredentialRepresentation(string? encodedCredential)
    {
        if (string.IsNullOrWhiteSpace(encodedCredential))
            return false;

        return encodedCredential.StartsWith($"{Algorithm}$", StringComparison.Ordinal)
            ? TryParse(encodedCredential, out _)
            : TryParseLegacyHash(encodedCredential, out _);
    }

    public async Task<string> HashAsync(string pin, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pin);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = await DeriveAsync(pin, salt, MemorySizeKiB, Iterations, Parallelism, ct);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Algorithm}$v={Version}$m={MemorySizeKiB},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    public async Task<PinCredentialVerification> VerifyAsync(
        string pin,
        string encodedCredential,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pin) || string.IsNullOrWhiteSpace(encodedCredential))
            return default;

        if (!encodedCredential.StartsWith($"{Algorithm}$", StringComparison.Ordinal))
            return VerifyLegacySha256(pin, encodedCredential);

        if (!TryParse(encodedCredential, out var parameters))
            return default;

        var actual = await DeriveAsync(
            pin,
            parameters.Salt,
            parameters.MemorySizeKiB,
            parameters.Iterations,
            parameters.Parallelism,
            ct);
        var succeeded = CryptographicOperations.FixedTimeEquals(actual, parameters.Hash);
        var needsUpgrade = succeeded &&
            (parameters.MemorySizeKiB < MemorySizeKiB ||
             parameters.Iterations < Iterations ||
             parameters.Parallelism < Parallelism);

        return new PinCredentialVerification(succeeded, needsUpgrade);
    }

    private async Task<byte[]> DeriveAsync(
        string pin,
        byte[] salt,
        int memorySizeKiB,
        int iterations,
        int parallelism,
        CancellationToken ct)
    {
        var pinBytes = Encoding.UTF8.GetBytes(pin);
        try
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var result = _pqcCrypto.DeriveKeyArgon2id(
                    pinBytes,
                    salt,
                    memorySizeKiB,
                    iterations,
                    parallelism,
                    HashSize);
                if (ct.IsCancellationRequested)
                {
                    CryptographicOperations.ZeroMemory(result);
                    ct.ThrowIfCancellationRequested();
                }

                return result;
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }

    private static PinCredentialVerification VerifyLegacySha256(string pin, string encodedCredential)
    {
        if (!TryParseLegacyHash(encodedCredential, out var expected))
            return default;

        var pinBytes = Encoding.UTF8.GetBytes(pin);
        try
        {
            var actual = SHA256.HashData(pinBytes);
            var succeeded = CryptographicOperations.FixedTimeEquals(expected, actual);
            return new PinCredentialVerification(succeeded, NeedsUpgrade: succeeded);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pinBytes);
        }
    }

    private static bool TryParseLegacyHash(string encodedCredential, out byte[] hash)
    {
        hash = Array.Empty<byte>();
        try
        {
            hash = Convert.FromHexString(encodedCredential);
            return hash.Length == HashSize;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryParse(string encodedCredential, out Argon2Parameters parameters)
    {
        parameters = default;
        var parts = encodedCredential.Split('$', StringSplitOptions.None);
        if (parts.Length != 5 ||
            parts[0] != Algorithm ||
            parts[1] != $"v={Version}" ||
            !TryParseWorkFactors(parts[2], out var memorySizeKiB, out var iterations, out var parallelism))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[3]);
            var hash = Convert.FromBase64String(parts[4]);
            if (salt.Length < SaltSize || hash.Length != HashSize)
                return false;

            parameters = new Argon2Parameters(memorySizeKiB, iterations, parallelism, salt, hash);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryParseWorkFactors(
        string encoded,
        out int memorySizeKiB,
        out int iterations,
        out int parallelism)
    {
        memorySizeKiB = 0;
        iterations = 0;
        parallelism = 0;

        var values = encoded.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 3 ||
            !TryParseValue(values[0], "m", out memorySizeKiB) ||
            !TryParseValue(values[1], "t", out iterations) ||
            !TryParseValue(values[2], "p", out parallelism))
        {
            return false;
        }

        return memorySizeKiB is >= 7 * 1024 and <= 64 * 1024 &&
               iterations is >= 1 and <= 10 &&
               parallelism is >= 1 and <= 4;
    }

    private static bool TryParseValue(string encoded, string name, out int value)
    {
        value = 0;
        var prefix = $"{name}=";
        return encoded.StartsWith(prefix, StringComparison.Ordinal) &&
               int.TryParse(encoded.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private readonly record struct Argon2Parameters(
        int MemorySizeKiB,
        int Iterations,
        int Parallelism,
        byte[] Salt,
        byte[] Hash);
}
