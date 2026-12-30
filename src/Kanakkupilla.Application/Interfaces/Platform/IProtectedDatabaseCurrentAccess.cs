using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Rechecks the SAME original database binding at an ordinary effect boundary.</summary>
/// <remarks>
/// The original owner retains its actual profile, provider, namespace and current-access
/// resources through dependent work. Implementing or calling this port supplies no admission,
/// selection, lease acquisition, cold baseline, provider construction or disposal ownership.
/// </remarks>
public interface IProtectedDatabaseCurrentAccess
{
    void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance);
}
