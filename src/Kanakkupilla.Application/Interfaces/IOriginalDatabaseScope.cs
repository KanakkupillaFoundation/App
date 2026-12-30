using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>Uses one original application's scope for startup or an ordinary ready request.</summary>
/// <remarks>
/// Startup may establish its first ready loan only after its own successful initialization.
/// This is an app-owned adapter port, not native admission or authority for other direct SQL.
/// </remarks>
public interface IOriginalDatabaseScope
{
    void BeginOriginalStartup(IOriginalRequestCapture originalRequest);
    Task OpenOriginalReadyRequestAsync(IOriginalRequestCapture originalRequest, CancellationToken ct);
    IDisposable CarryOriginalPrelude(IOriginalRequestCapture originalRequest);
}
