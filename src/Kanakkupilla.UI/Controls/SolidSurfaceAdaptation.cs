using Avalonia;
using Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Modules.Calendar;
using Innvt.Framework.Modules.Chat;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Propagates TopLevel reduced-transparency or high-contrast solid surface policy to shared glass
/// controls and unified frameless windows regardless of StyleKeyOverride on GlassSurface or UserControl subclasses.
/// </summary>
public sealed class SolidSurfaceAdaptation : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsSolidEffectiveProperty =
        AvaloniaProperty.RegisterAttached<SolidSurfaceAdaptation, AvaloniaObject, bool>(
            "IsSolidEffective",
            defaultValue: false,
            inherits: true);

    public static readonly AttachedProperty<bool> IsReducedMotionEffectiveProperty =
        AvaloniaProperty.RegisterAttached<SolidSurfaceAdaptation, AvaloniaObject, bool>(
            "IsReducedMotionEffective",
            defaultValue: false,
            inherits: true);

    static SolidSurfaceAdaptation()
    {
        IsSolidEffectiveProperty.Changed.AddClassHandler<Window>(
            static (window, e) =>
            {
                if (InnvtWindowChrome.GetEnableUnifiedChrome(window))
                    InnvtWindowChrome.ApplyForMaterial(window, e.GetNewValue<bool>());
            });
        IsSolidEffectiveProperty.Changed.AddClassHandler<GlassSurface>(
            static (control, e) => control.SetCurrentValue(GlassSurface.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtSpatialShell>(
            static (control, e) => control.SetCurrentValue(InnvtSpatialShell.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<AdaptiveShell>(
            static (control, e) => control.SetCurrentValue(AdaptiveShell.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<FormRecoveryBanner>(
            static (control, e) => control.SetCurrentValue(FormRecoveryBanner.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<CalendarView>(
            static (control, e) => control.SetCurrentValue(CalendarView.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<ChatView>(
            static (control, e) => control.SetCurrentValue(ChatView.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtStartupRecoveryHost>(
            static (control, e) => control.SetCurrentValue(InnvtStartupRecoveryHost.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtOnboardingFlowHost>(
            static (control, e) => control.SetCurrentValue(InnvtOnboardingFlowHost.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtWhatsNewDialog>(
            static (control, e) => control.SetCurrentValue(InnvtWhatsNewDialog.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtBackupDestinationSettingsView>(
            static (control, e) => control.SetCurrentValue(InnvtBackupDestinationSettingsView.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtBackupMigrationSheet>(
            static (control, e) => control.SetCurrentValue(InnvtBackupMigrationSheet.IsSolidProperty, e.GetNewValue<bool>()));

        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtStartupRecoveryHost>(
            static (control, e) => control.SetCurrentValue(InnvtStartupRecoveryHost.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtOnboardingFlowHost>(
            static (control, e) => control.SetCurrentValue(InnvtOnboardingFlowHost.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtVisualWelcomeStep>(
            static (control, e) => control.SetCurrentValue(InnvtVisualWelcomeStep.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtWhatsNewDialog>(
            static (control, e) => control.SetCurrentValue(InnvtWhatsNewDialog.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtWhatsNewView>(
            static (control, e) => control.SetCurrentValue(InnvtWhatsNewView.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtBackupPreferenceStep>(
            static (control, e) => control.SetCurrentValue(InnvtBackupPreferenceStep.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtExpandableAgreementCard>(
            static (control, e) => control.SetCurrentValue(InnvtExpandableAgreementCard.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtBackupDestinationSettingsView>(
            static (control, e) => control.SetCurrentValue(InnvtBackupDestinationSettingsView.IsReducedMotionProperty, e.GetNewValue<bool>()));
        IsReducedMotionEffectiveProperty.Changed.AddClassHandler<InnvtBackupMigrationSheet>(
            static (control, e) => control.SetCurrentValue(InnvtBackupMigrationSheet.IsReducedMotionProperty, e.GetNewValue<bool>()));
    }

    public static bool GetIsSolidEffective(AvaloniaObject element)
        => element.GetValue(IsSolidEffectiveProperty);

    public static void SetIsSolidEffective(AvaloniaObject element, bool value)
        => element.SetValue(IsSolidEffectiveProperty, value);

    public static bool GetIsReducedMotionEffective(AvaloniaObject element)
        => element.GetValue(IsReducedMotionEffectiveProperty);

    public static void SetIsReducedMotionEffective(AvaloniaObject element, bool value)
        => element.SetValue(IsReducedMotionEffectiveProperty, value);
}
