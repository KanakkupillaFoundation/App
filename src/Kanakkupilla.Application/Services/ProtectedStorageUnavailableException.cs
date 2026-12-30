namespace Kanakkupilla.Application.Services;

/// <summary>A protected-storage operation could not finish; callers must not replace existing data or keys.</summary>
public sealed class ProtectedStorageUnavailableException : InvalidOperationException
{
    public ProtectedStorageUnavailableException(string message, Exception innerException)
        : base(message, innerException) { }
}
