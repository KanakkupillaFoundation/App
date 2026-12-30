namespace Kanakkupilla.Application.Services;

/// <summary>The original mobile host does not match the compiled product identity.</summary>
public sealed class MobileProfileConfigurationException : InvalidOperationException
{
    public MobileProfileConfigurationException(string message) : base(message) { }
}
