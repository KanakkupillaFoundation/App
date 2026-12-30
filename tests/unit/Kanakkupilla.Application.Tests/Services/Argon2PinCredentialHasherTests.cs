using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Contracts.Crypto;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class Argon2PinCredentialHasherTests
{
    private readonly Argon2PinCredentialHasher _hasher = new();

    [Fact]
    public async Task HashAsync_UsesVersionedArgon2idCredentialWithUniqueSalt()
    {
        var first = await _hasher.HashAsync("4826");
        var second = await _hasher.HashAsync("4826");

        Assert.StartsWith("argon2id$v=19$m=19456,t=2,p=1$", first);
        Assert.StartsWith("argon2id$v=19$m=19456,t=2,p=1$", second);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("4826", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task VerifyAsync_AcceptsCorrectPinAndRejectsIncorrectPin()
    {
        var credential = await _hasher.HashAsync("4826");

        var valid = await _hasher.VerifyAsync("4826", credential);
        var invalid = await _hasher.VerifyAsync("4827", credential);

        Assert.True(valid.Succeeded);
        Assert.False(valid.NeedsUpgrade);
        Assert.False(invalid.Succeeded);
    }

    [Fact]
    public async Task VerifyAsync_AcceptsLegacySha256AndRequestsUpgrade()
    {
        var legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("4826")));

        var result = await _hasher.VerifyAsync("4826", legacy);

        Assert.True(result.Succeeded);
        Assert.True(result.NeedsUpgrade);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-credential")]
    [InlineData("argon2id$v=19$m=999999,t=2,p=1$bad$bad")]
    [InlineData("argon2id$v=19$m=19456,t=2,p=1$AA==$AA==")]
    public async Task VerifyAsync_RejectsMalformedCredential(string credential)
    {
        var result = await _hasher.VerifyAsync("4826", credential);

        Assert.False(result.Succeeded);
    }

    [Theory]
    [MemberData(nameof(CredentialRepresentations))]
    public void SupportedRepresentation_UsesExistingCredentialGrammarWithoutVerifyingAPin(
        string? credential, bool supported)
    {
        Assert.Equal(supported, Argon2PinCredentialHasher.IsSupportedCredentialRepresentation(credential));
    }

    public static IEnumerable<object?[]> CredentialRepresentations()
    {
        yield return [null, false];
        yield return [string.Empty, false];
        yield return [" ", false];
        yield return ["not-a-credential", false];
        yield return [new string('A', 64), true];
        yield return [new string('a', 64), true];
        yield return [new string('A', 62), false];
        yield return [new string('G', 64), false];
        yield return [EncodedCredential(), true];
        yield return [EncodedCredential(memory: 7168, iterations: 1), true];
        yield return [EncodedCredential(memory: 65536, iterations: 10, parallelism: 4), true];
        yield return [EncodedCredential(memory: 7167), false];
        yield return [EncodedCredential(memory: 65537), false];
        yield return [EncodedCredential(iterations: 0), false];
        yield return [EncodedCredential(iterations: 11), false];
        yield return [EncodedCredential(parallelism: 0), false];
        yield return [EncodedCredential(parallelism: 5), false];
        yield return [EncodedCredential(version: 20), false];
        yield return [EncodedCredential(saltLength: 15), false];
        yield return [EncodedCredential(hashLength: 31), false];
        yield return [EncodedCredential(hashLength: 33), false];
        yield return [EncodedCredential().Replace("$AAAAAAAAAAAAAAAAAAAAAA==$", "$not-base64!$"), false];
        // Preserve the existing parser's accepted spelling rather than introduce a new canonical format.
        yield return [EncodedCredential().Replace("m=19456,t=2", "m=019456,,t=2"), true];
        yield return [EncodedCredential() + "$extra", false];
    }

    [Fact]
    public async Task VerifyAsync_MatchesExplicitPqcProviderRfc9106Argon2idDerivation()
    {
        var salt = "0123456789abcdef"u8.ToArray();
        var provider = new BouncyCastlePqcCryptoProvider(preferNativeNet10: true);
        var expectedDigest = provider.DeriveKeyArgon2id("4826"u8, salt, 19456, 2, 1, 32);
        var phc = FormattableString.Invariant(
            $"argon2id$v=19$m=19456,t=2,p=1${Convert.ToBase64String(salt)}${Convert.ToBase64String(expectedDigest)}");

        var hasher = new Argon2PinCredentialHasher(provider);
        var verified = await hasher.VerifyAsync("4826", phc);
        var rejected = await hasher.VerifyAsync("0000", phc);

        Assert.True(verified.Succeeded);
        Assert.False(verified.NeedsUpgrade);
        Assert.False(rejected.Succeeded);
    }

    private static string EncodedCredential(
        int memory = 19456, int iterations = 2, int parallelism = 1, int version = 19,
        int saltLength = 16, int hashLength = 32)
        => FormattableString.Invariant(
            $"argon2id$v={version}$m={memory},t={iterations},p={parallelism}${Convert.ToBase64String(new byte[saltLength])}${Convert.ToBase64String(new byte[hashLength])}");
}
