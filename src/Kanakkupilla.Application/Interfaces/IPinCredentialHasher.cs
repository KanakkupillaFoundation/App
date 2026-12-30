namespace Kanakkupilla.Application.Interfaces;

public interface IPinCredentialHasher
{
    Task<string> HashAsync(string pin, CancellationToken ct = default);
    Task<PinCredentialVerification> VerifyAsync(string pin, string encodedCredential, CancellationToken ct = default);
}

public readonly record struct PinCredentialVerification(bool Succeeded, bool NeedsUpgrade);
