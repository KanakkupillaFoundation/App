using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Retains the original selected host and its separately admitted native frame.</summary>
/// <remarks>
/// Implementing this port supplies no admission. The original host must retain its actual
/// cold/all-writer/old-generation scope and current data-entry checks through all dependent work.
/// There is no path-to-binding factory or default backend.
/// </remarks>
public interface IProtectedDatabaseProfileAdmission
    : ILocalInstanceSelection, IProfileLeaseAdmissionBinding, IProtectedDatabaseCurrentAccess
{
    /// <summary>Captures the configured inert provider once in the SAME original cold frame.</summary>
    /// <remarks>
    /// The constructor is bound to the original host's captured names/context, not a selector.
    /// Invoke it synchronously on the original calling thread at most once, within this capture
    /// call. Do not dispatch or retain its constructor for later use. Retain the provider before
    /// any query or external callback. Partial construction/capture, original tasks and ordered failures
    /// remain this owner's custody even when capture throws. Do not dispose or substitute it
    /// through the helper. A returned provider or matching reference supplies no native authority.
    /// </remarks>
    ISecureStorageService CaptureOriginalProtectedStorage(
        IOriginalLocalInstanceCapture originalInstance,
        IOriginalColdStartupCapture originalCold,
        Func<ISecureStorageService> createInertOriginalProvider);

    /// <summary>Rechecks the SAME provider and its baseline at an original protected-effect boundary.</summary>
    /// <remarks>
    /// Require the actual original dynamic native/cold frame to remain held through all effects.
    /// Verify current provider/key references and binding, and recheck lifecycle/replacement/
    /// retirement state after external callbacks. Previous checks or reference equality cannot
    /// renew a frame. The original provider must also deny stale entry within its multi-step
    /// upgrade/key operations. Missing native scope or selected-database key usability refuses.
    /// </remarks>
    void VerifyOriginalProtectedStorage(
        IOriginalLocalInstanceCapture originalInstance,
        IOriginalColdStartupCapture originalCold,
        IOriginalBaselineCapture originalBaseline,
        ISecureStorageService originalStorage);
}
