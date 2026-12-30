using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

public sealed class UnavailableBiometricUnlockService : IBiometricUnlockService
{
    public bool IsAvailable => false;

    public Task<bool> AuthenticateAsync(CancellationToken ct = default)
        => Task.FromResult(false);
}
