using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>Carry the existing original request without constructing a database owner.</summary>
public interface IOriginalDatabasePrelude
{
    IDisposable CarryOriginalPrelude(IOriginalRequestCapture originalRequest);
}
