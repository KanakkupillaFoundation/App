namespace Kanakkupilla.Application.Services;

/// <summary>A declared desktop instance could not be bound without risking another profile.</summary>
public sealed class DesktopProfileConfigurationException : InvalidOperationException
{
    public DesktopProfileConfigurationException(string message) : base(message) { }
    public DesktopProfileConfigurationException(string message, Exception innerException)
        : base(message, innerException) { }
}
