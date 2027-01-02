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
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtBackupDestinationSettingsView>(
            static (control, e) => control.SetCurrentValue(InnvtBackupDestinationSettingsView.IsSolidProperty, e.GetNewValue<bool>()));
        IsSolidEffectiveProperty.Changed.AddClassHandler<InnvtBackupMigrationSheet>(
            static (control, e) => control.SetCurrentValue(InnvtBackupMigrationSheet.IsSolidProperty, e.GetNewValue<bool>()));
    }

    public static bool GetIsSolidEffective(AvaloniaObject element)
        => element.GetValue(IsSolidEffectiveProperty);

    public static void SetIsSolidEffective(AvaloniaObject element, bool value)
        => element.SetValue(IsSolidEffectiveProperty, value);
}
