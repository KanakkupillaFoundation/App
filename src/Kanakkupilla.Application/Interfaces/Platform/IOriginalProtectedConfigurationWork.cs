using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>App-owned work at the two optional protected-configuration storage boundaries.</summary>
/// <remarks>
/// OriginalStorage remains the actual captured provider, not this continuing work adapter.
/// The actual App work owner retains preparation, scoped full worker and independent End.
/// No task, request, identity or normal callback return supplies native/access/recovery policy.
/// A captured native registration requires its genuine adapter; it never falls back to raw storage.
/// </remarks>
public interface IOriginalProtectedConfigurationWork
{
    ISecureStorageService OriginalStorage { get; }
    void RequireOriginalRegistration(ISecureStorageService sameOriginalStorage);
    Task<string?> ReadAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, CancellationToken ct = default);
    Task WriteAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, string value, CancellationToken ct = default);
    Task<bool> RemoveAsync(IAppWorkLifetime actualWork, object actualCaller,
        IOriginalRequestCapture sameRequest, Action verifyCurrent, string exactAccount, CancellationToken ct = default);
}
