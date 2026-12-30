namespace Kanakkupilla.UI.Services;

/// <summary>
/// Reports the first non-sensitive, interactive destination to the native host.
/// Platform implementations must be idempotent because views may reload.
/// </summary>
public interface IAppReadinessReporter
{
    void Mark(string milestone);
    void ReportFailure(string operation, Exception exception);
    void ReportReady(string destination);
}

public sealed class NullAppReadinessReporter : IAppReadinessReporter
{
    public void Mark(string milestone)
    {
    }

    public void ReportFailure(string operation, Exception exception)
    {
    }

    public void ReportReady(string destination)
    {
    }
}
