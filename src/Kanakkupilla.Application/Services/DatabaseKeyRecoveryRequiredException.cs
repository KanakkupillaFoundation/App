namespace Kanakkupilla.Application.Services;

/// <summary>Existing protected local data must not receive a replacement encryption key.</summary>
public sealed class DatabaseKeyRecoveryRequiredException : InvalidOperationException
{
    public DatabaseKeyRecoveryRequiredException(string message) : base(message)
    {
    }

    public DatabaseKeyRecoveryRequiredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
