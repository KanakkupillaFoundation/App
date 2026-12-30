namespace Kanakkupilla.Application.Interfaces.Platform;

public interface IBiometricUnlockService
{
    bool IsAvailable { get; }
    Task<bool> AuthenticateAsync(CancellationToken ct = default);
}
