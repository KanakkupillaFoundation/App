using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Avalonia.Presentation;

namespace Kanakkupilla.UI.Services;

public readonly record struct PresentationPreferenceFlags(bool SystemReduceMotion, bool HighContrast);

/// <summary>Projects cached optional system observations without granting action authority.</summary>
public sealed class PresentationPreferencesPresenter
    : SystemPresentationPreferencesPresenter<PresentationPreferenceFlags>
{
    public PresentationPreferencesPresenter(ISystemPresentationPreferencesSource source)
        : base(source, new(true, false), ownsSource: true)
    {
        Initialize();
    }

    protected override bool DeduplicateUnchangedSourceNotifications => true;

    protected override PresentationPreferenceFlags ProjectPresentation(
        SystemPresentationPreferencesSnapshot system, bool onUi)
        => new(system.ReducedMotion != false, system.HighContrast == true);
}
