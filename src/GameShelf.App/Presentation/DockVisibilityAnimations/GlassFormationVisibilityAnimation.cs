using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.DockVisibilityAnimations;

/// <summary>
/// Glass Formation: the dock's actual material fades in first as a glass face, with an
/// optional lightweight specular sheen sweeping across the tray-only layer (rim/face
/// catch-light), before the crisp icons fade in through the formed surface. No tint,
/// material brush, blur or clip is changed, so Transparent/Solid/Mica/Acrylic choices and
/// Windows high contrast remain authoritative; the sheen is omitted in high contrast.
/// Pure function of normalized progress for exact reversal.
/// </summary>
public sealed class GlassFormationVisibilityAnimation : DockVisibilityAnimationDefinitionBase
{
    private const double SheenPeakOpacity = 0.55;

    public override DockVisibilityAnimationKind Kind => DockVisibilityAnimationKind.GlassFormation;
    public override string DisplayName => "Glass Formation";
    public override string Description => "The dock fades in as a glass-like surface.";
    public override TimeSpan NominalDuration => TimeSpan.FromMilliseconds(380);
    public override bool UsesTrayLayer => true;

    public override DockVisibilityFrame GetFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;
        if (p <= 0) return DockVisibilityFrame.Hidden;

        // Outer host opacity reaches full early so the tray layer can lead the reveal;
        // icons stay invisible through their own item frames until the material is formed.
        var outerOpacity = SmoothStep(Remap01(p, 0, 0.28));
        return new DockVisibilityFrame(p, Clamp01(outerOpacity), 1, 1, 0, 0, null);
    }

    public override DockVisibilityFrame GetItemFrame(double progress, int itemIndex, int itemCount,
        DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityFrame.Visible;
        if (p <= 0) return DockVisibilityFrame.Hidden;

        // Icons emerge only after the glass face is present (background-first), purely by
        // opacity so artwork and text never scale, blur or clip during the transition.
        var iconOpacity = SmoothStep(Remap01(p, 0.38, 0.90));
        return new DockVisibilityFrame(p, Clamp01(iconOpacity), 1, 1, 0, 0, null);
    }

    public override DockVisibilityTrayFrame GetTrayFrame(double progress, DockVisibilityAnimationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var p = Clamp01(progress);
        if (p >= 1) return DockVisibilityTrayFrame.Visible;
        if (p <= 0) return DockVisibilityTrayFrame.Hidden;

        var materialOpacity = SmoothStep(Remap01(p, 0, 0.38));
        var transform = new DockVisibilityFrame(p, Clamp01(materialOpacity), 1, 1, 0, 0, null);

        // One brief specular pass over the face/rim as the material sets. High contrast
        // skips the decorative highlight so the real system material stays untouched.
        var sheenOpacity = 0d;
        var sheenOffset = 0.5;
        if (!context.HighContrast)
        {
            var rise = SmoothStep(Remap01(p, 0.08, 0.28));
            var fall = 1 - SmoothStep(Remap01(p, 0.28, 0.78));
            var intensity = Math.Clamp(context.Intensity, 0.5, 1.5);
            sheenOpacity = Clamp01(SheenPeakOpacity * intensity * rise * fall);
            sheenOffset = Lerp(0.16, 0.84, SmoothStep(Remap01(p, 0.08, 0.78)));
        }

        // No SoftBlurRadius: the selected Transparent/Solid/Mica/Acrylic material and its
        // high-contrast override remain exactly as rendered, with only opacity + sheen.
        return new DockVisibilityTrayFrame(transform, SoftBlurRadius: 0,
            SheenOpacity: sheenOpacity, SheenOffset: sheenOffset);
    }
}
