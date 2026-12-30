using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Captures the original profile and lifecycle before the existing work queue or prelude.</summary>
public sealed class ProtectedDatabaseRequestCapture(
    IOriginalLocalInstanceCapture originalInstance,
    IProtectedDatabaseCurrentAccess admission,
    ILocalDataOperationCoordinator coordinator,
    DatabaseReplacementGeneration replacements) : IRequestCapturePort, IOriginalDatabasePrelude
{
    private readonly IProtectedDatabaseCurrentAccess _admission = admission ?? throw new ArgumentNullException(nameof(admission));
    private readonly ILocalDataOperationCoordinator _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    private readonly DatabaseReplacementGeneration _replacements = replacements ?? throw new ArgumentNullException(nameof(replacements));
    private readonly AsyncLocal<Request?> _prelude = new();

    public IOriginalLocalInstanceCapture OriginalInstance { get; } =
        originalInstance ?? throw new ArgumentNullException(nameof(originalInstance));

    public IOriginalRequestCapture CaptureRequest(IOriginalLocalInstanceCapture originalInstance)
    {
        ArgumentNullException.ThrowIfNull(originalInstance);
        if (!ReferenceEquals(originalInstance, OriginalInstance)
            || originalInstance.Role is not (LocalInstanceRole.Installed or LocalInstanceRole.Development
                or LocalInstanceRole.Test or LocalInstanceRole.Audit))
            throw new InvalidOperationException("The original local instance is not selected.");
        return new Request(this, _coordinator.Generation, _replacements.Generation);
    }

    internal IOriginalRequestCapture CaptureForInvocation(long generation)
    {
        var carried = _prelude.Value;
        if (carried is not null)
        {
            if (generation != carried.LifecycleGeneration)
                throw new OperationCanceledException("The original prelude lifecycle changed.");
            return carried;
        }
        return new Request(this, generation, _replacements.Generation);
    }

    public IDisposable CarryOriginalPrelude(IOriginalRequestCapture originalRequest)
        => CarryOriginal(originalRequest);

    internal IDisposable CarryOriginal(IOriginalRequestCapture originalRequest)
    {
        var actual = RequireOriginal(originalRequest);
        var previous = _prelude.Value;
        _prelude.Value = actual;
        return new PreludeBorrow(_prelude, previous);
    }

    internal Request RequireOriginal(IOriginalRequestCapture originalRequest)
        => originalRequest is Request actual && ReferenceEquals(actual.Owner, this)
            ? actual
            : throw new InvalidOperationException("The request belongs to a different original instance.");

    internal Request ContinueOriginalStartup(Request original, long verifiedGeneration)
    {
        RequireOriginal(original);
        original.VerifyOwnedStartupTuple(verifiedGeneration);
        return new Request(this, original.LifecycleGeneration, verifiedGeneration);
    }

    private void VerifyLifecycle(long generation)
    {
        if (generation != _coordinator.Generation)
            throw new OperationCanceledException("The original local-data lifecycle changed before entry.");
    }

    private void RequireOriginalReplacement(long generation)
    {
        if (generation != _replacements.Generation)
            throw new InvalidOperationException("The original database binding was replaced.");
    }

    private void VerifyOriginalDatabase(long generation)
    {
        RequireOriginalReplacement(generation);
        _admission.VerifyCurrentDatabaseAccess(OriginalInstance);
        RequireOriginalReplacement(generation); // The original supplier may reenter app invalidation.
    }

    internal sealed class Request(
        ProtectedDatabaseRequestCapture owner,
        long lifecycleGeneration,
        long replacementGeneration) : IOriginalRequestCapture
    {
        internal ProtectedDatabaseRequestCapture Owner => owner;
        internal long LifecycleGeneration => lifecycleGeneration;

        public void VerifyBeforeScopeResolution()
        {
            owner.VerifyLifecycle(lifecycleGeneration);
            VerifyOriginalDatabase();
            owner.VerifyLifecycle(lifecycleGeneration);
        }

        internal long VerifyOwnedStartup()
        {
            owner.VerifyLifecycle(lifecycleGeneration);
            var generation = VerifyOwnedCurrentDatabase();
            VerifyOwnedStartupTuple(generation);
            return generation;
        }

        internal void VerifyOwnedStartupTuple(long generation)
        {
            owner.VerifyLifecycle(lifecycleGeneration);
            owner.RequireOriginalReplacement(generation);
        }

        internal long VerifyOwnedCurrentDatabase()
        {
            // Only the original startup owner may observe its own completed migration generation.
            var generation = owner._replacements.Generation;
            owner.VerifyOriginalDatabase(generation);
            return generation;
        }

        internal long EnterOwnedReplacement()
        {
            VerifyOriginalDatabase();
            return EnterVerifiedOwnedReplacement();
        }

        internal long EnterVerifiedOwnedReplacement()
            => owner._replacements.InvalidateAndCaptureReplacement(replacementGeneration);

        internal void VerifyOwnedReplacement(long enteredGeneration)
            => owner.VerifyOriginalDatabase(enteredGeneration);

        internal void VerifyOwnedReplacementTuple(long enteredGeneration)
            => owner.RequireOriginalReplacement(enteredGeneration);

        internal void VerifyOriginalDatabase()
        {
            owner.VerifyOriginalDatabase(replacementGeneration);
        }
    }

    private sealed class PreludeBorrow(AsyncLocal<Request?> carrier, Request? previous) : IDisposable
    {
        public void Dispose() => carrier.Value = previous;
    }
}
