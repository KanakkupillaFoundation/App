using SharedPresentationVisit = Innvt.Framework.Core.Lifetime.PresentationVisit;
using SharedPresentationVisitSnapshot = Innvt.Framework.Core.Lifetime.PresentationVisitSnapshot;

namespace Kanakkupilla.UI.Services;

/// <summary>Owns cancellable presentation reads and publication for one visible visit.</summary>
public sealed class PresentationVisit : IDisposable
{
    private readonly SharedPresentationVisit _visit = new();

    public long Version => _visit.Version;
    public CancellationToken Token => _visit.Token;

    public void Enter() => _visit.Enter();

    public void Leave() => _visit.Leave();

    public PresentationVisitSnapshot Capture()
    {
        var snapshot = _visit.Capture();
        return new(snapshot.Version, snapshot.Token);
    }

    public bool IsCurrent(PresentationVisitSnapshot snapshot)
        => _visit.IsCurrent(new SharedPresentationVisitSnapshot(snapshot.Version, snapshot.Token));

    public void Dispose() => _visit.Dispose();
}

/// <summary>Immutable ownership captured before awaiting a read or requested write.</summary>
public readonly record struct PresentationVisitSnapshot(long Version, CancellationToken Token);
