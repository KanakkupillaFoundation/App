using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Features.Onboarding;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Coordinates persistent version-gated "What's New" announcements and Settings-triggered
/// Terms &amp; Privacy inspection across routes without interrupting PIN lock or setup flows.
/// </summary>
public interface IAppOverlayCoordinator
{
    bool IsWhatsNewVisible { get; }
    bool IsTermsVisible { get; }
    string CurrentAppVersion { get; }
    string CurrentTermsVersion { get; }
    bool IsPendingUpdateAck { get; }

    event EventHandler? StateChanged;

    void QueueWhatsNewForVersion();

    bool TryPresentQueuedWhatsNew();

    void ShowWhatsNew();

    void DismissWhatsNew();

    void ShowTerms();

    void DismissTerms();
}

public sealed class AppOverlayCoordinator : IAppOverlayCoordinator
{
    private readonly IOnboardingExperienceService? _onboardingExperience;
    private bool _hasQueuedWhatsNew;
    private bool _markSeenOnDismiss;

    public AppOverlayCoordinator(IOnboardingExperienceService? onboardingExperience = null)
    {
        _onboardingExperience = onboardingExperience;
    }

    public bool IsWhatsNewVisible { get; private set; }
    public bool IsTermsVisible { get; private set; }
    public string CurrentAppVersion => _onboardingExperience?.CurrentAppVersion ?? "0.2.2";
    public string CurrentTermsVersion => _onboardingExperience?.CurrentTermsVersion ?? "2026-12-30";
    public bool IsPendingUpdateAck => _markSeenOnDismiss;

    public event EventHandler? StateChanged;

    public void QueueWhatsNewForVersion()
    {
        _hasQueuedWhatsNew = true;
    }

    public bool TryPresentQueuedWhatsNew()
    {
        if (!_hasQueuedWhatsNew)
            return false;

        _hasQueuedWhatsNew = false;
        _markSeenOnDismiss = true;
        IsWhatsNewVisible = true;
        IsTermsVisible = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ShowWhatsNew()
    {
        IsWhatsNewVisible = true;
        IsTermsVisible = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DismissWhatsNew()
    {
        var shouldMarkSeen = _markSeenOnDismiss;
        _markSeenOnDismiss = false;
        _hasQueuedWhatsNew = false;
        IsWhatsNewVisible = false;

        if (shouldMarkSeen)
            _onboardingExperience?.MarkWhatsNewSeen();

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ShowTerms()
    {
        IsTermsVisible = true;
        IsWhatsNewVisible = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DismissTerms()
    {
        IsTermsVisible = false;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
