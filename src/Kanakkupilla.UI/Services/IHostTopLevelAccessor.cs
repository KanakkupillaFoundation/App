using Avalonia.Controls;

namespace Kanakkupilla.UI.Services;

/// <summary>Resolves the currently attached app root on the UI thread.</summary>
public interface IHostTopLevelAccessor
{
    TopLevel? Current { get; }
    event EventHandler? Changed;

    /// <summary>
    /// Attaches an actual visual root. Disposing an older lease cannot detach its replacement.
    /// </summary>
    IHostTopLevelLease Attach(Control root);

    /// <summary>
    /// Transfers the exact attachment to a fixed owner publisher before host-change
    /// observers run. A failed observer must leave the caller owning that lease.
    /// </summary>
    IHostTopLevelLease Attach(Control root, Action<IHostTopLevelLease> retainOwnership);
}

/// <summary>Owns one attachment, including queued work for that root.</summary>
public interface IHostTopLevelLease : IDisposable
{
    bool IsCurrent { get; }
}
