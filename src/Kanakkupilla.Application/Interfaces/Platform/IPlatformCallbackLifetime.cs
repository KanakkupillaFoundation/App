namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>
/// An original product-owned native callback participant. The application retains
/// and enrolls this exact owner before initialization, then closes its effects on
/// the UI thread before draining original work and disposing the service graph.
/// This interface supplies no native root, baseline, or exclusion authority.
/// </summary>
public interface IPlatformCallbackLifetime
{
    void InitializeNativeCallbacks();
    void RetireNativeCallbacks();
}
