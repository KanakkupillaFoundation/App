using Kanakkupilla.Application.Interfaces.Platform;
using LocalAuthentication;

namespace Kanakkupilla.Platform.iOS.Services;

public sealed class IosBiometricUnlockService : IBiometricUnlockService
{
    public bool IsAvailable
    {
        get
        {
            using var context = new LAContext();
            var available = context.CanEvaluatePolicy(
                LAPolicy.DeviceOwnerAuthenticationWithBiometrics,
                out var error);
            error?.Dispose();
            return available;
        }
    }

    public async Task<bool> AuthenticateAsync(CancellationToken ct = default)
    {
        using var context = new LAContext
        {
            LocalizedCancelTitle = "Cancel",
            LocalizedFallbackTitle = "Use PIN",
        };

        if (!context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out var error))
        {
            error?.Dispose();
            return false;
        }
        error?.Dispose();

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = ct.Register(() =>
        {
            context.Invalidate();
            completion.TrySetCanceled(ct);
        });

        context.EvaluatePolicy(
            LAPolicy.DeviceOwnerAuthenticationWithBiometrics,
            "Unlock your local Kanakkupilla financial data.",
            (succeeded, _) => completion.TrySetResult(succeeded));

        try
        {
            return await completion.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
