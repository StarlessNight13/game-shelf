using GameShelf.App.Presentation;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>Pure timing envelope for both Aurora variants (nominal values at speed 1).</summary>
public readonly record struct AuroraPhases(
    TimeSpan Ignition,
    TimeSpan TransitionDelay,
    TimeSpan Transition,
    TimeSpan EmergenceDelay,
    TimeSpan Emergence,
    TimeSpan PreviewHold,
    TimeSpan CompletionFade)
{
    public TimeSpan PreviewTotal => Max(TransitionDelay + Transition, EmergenceDelay + Emergence) + PreviewHold + CompletionFade;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;
}

public static class AuroraLaunchMath
{
    public const double IgnitionSeconds = 0.30;
    public const double LiquidMorphSeconds = 0.70;
    public const double DissolveSeconds = 0.50;
    public const double EmergenceSeconds = 0.65;
    public const double PreviewHoldSeconds = 0.75;
    public const double CompletionFadeSeconds = 0.50;
    public const double LiquidTransitionDelaySeconds = 0.14;
    public const double DissolveTransitionDelaySeconds = 0.06;
    public const double LiquidEmergenceDelaySeconds = 0.30;
    public const double DissolveEmergenceDelaySeconds = 0.14;
    /// <summary>Upper bound for waiting for the launched game window before clearing ambient light.</summary>
    public static readonly TimeSpan MaximumWindowWait = TimeSpan.FromSeconds(60);
    /// <summary>Preview deadline headroom beyond the nominal sequence so the fade can finish.</summary>
    public static readonly TimeSpan PreviewDeadlineMargin = TimeSpan.FromSeconds(0.8);

    public static AuroraPhases Phases(DockLaunchAnimationSpec spec, DockLaunchAnimationKind kind)
    {
        var speed = DockLaunchAnimationSpec.ClampSpeed(spec.Speed);
        TimeSpan Scale(double seconds) => TimeSpan.FromSeconds(seconds / speed);
        var liquid = kind == DockLaunchAnimationKind.AuroraLiquidMorph;
        return new AuroraPhases(
            Scale(IgnitionSeconds),
            Scale(liquid ? LiquidTransitionDelaySeconds : DissolveTransitionDelaySeconds),
            Scale(liquid ? LiquidMorphSeconds : DissolveSeconds),
            Scale(liquid ? LiquidEmergenceDelaySeconds : DissolveEmergenceDelaySeconds),
            Scale(EmergenceSeconds),
            Scale(PreviewHoldSeconds),
            Scale(CompletionFadeSeconds));
    }

    public static TimeSpan PreviewDuration(DockLaunchAnimationSpec spec, DockLaunchAnimationKind kind) =>
        Phases(spec, kind).PreviewTotal + TimeSpan.FromSeconds(PreviewDeadlineMargin.TotalSeconds / DockLaunchAnimationSpec.ClampSpeed(spec.Speed));

    public static TimeSpan LiveDeadline(DockLaunchAnimationSpec spec, DockLaunchAnimationKind kind) =>
        MaximumWindowWait + Phases(spec, kind).CompletionFade;

    /// <summary>Liquid Morph falls back to Dissolve only when the host reports full GPU rendering is unavailable.</summary>
    public static DockLaunchAnimationKind EffectiveKind(DockLaunchAnimationKind kind, bool liquidMorphAvailable) =>
        kind == DockLaunchAnimationKind.AuroraLiquidMorph && !liquidMorphAvailable
            ? DockLaunchAnimationKind.AuroraDissolve : kind;

    /// <summary>True when the host should report full WPF hardware acceleration for Liquid Morph.</summary>
    public static bool SupportsLiquidMorphTier(int renderCapabilityTier) => renderCapabilityTier >= 2;
}

/// <summary>Pure ignition physics values shared by the two Aurora sessions and tests.</summary>
public static class AuroraIgnition
{
    public static DockSpringSettings SpringSettings { get; } = new()
    {
        Mass = 0.1,
        Stiffness = 300,
        Damping = 6,
        PositionTolerance = 0.002,
        VelocityTolerance = 0.02,
        MaximumElapsed = TimeSpan.FromMilliseconds(100),
        MaximumSubstep = TimeSpan.FromSeconds(1.0 / 240)
    };

    public static double LiftDip(double baseSize, double intensity) =>
        Math.Min(9, DockLaunchAnimationBounds.NormalizeBaseSize(baseSize) * 0.16
            * DockLaunchAnimationBounds.NormalizedIntensity(intensity));

    public static double InitialVelocity(double liftDip) => -Math.Max(0, liftDip) * 135;

    public static double CompressExcess(double intensity) =>
        Math.Min(0.14, 0.11 * DockLaunchAnimationBounds.NormalizedIntensity(intensity));

    public static (int Frames, double PeakLift, double SettleSeconds) Simulate(int maxFrames = 120)
    {
        var lift = LiftDip(40, 1);
        var spring = new DockSpring(0, SpringSettings, InitialVelocity(lift));
        var peak = 0.0;
        var frames = 0;
        const double dt = 1.0 / 60;
        while (spring.Step(TimeSpan.FromSeconds(dt)) && frames < maxFrames)
        {
            peak = Math.Min(peak, spring.Position);
            frames++;
        }
        peak = Math.Min(peak, spring.Position);
        return (frames, peak, frames * dt);
    }
}

/// <summary>Pure piecewise placement for the Aurora overhead band in physical pixels.</summary>
public enum AuroraGlowEdge { Bottom, Top, Left, Right }

public readonly record struct AuroraOverlayRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0 || !double.IsFinite(Left) || !double.IsFinite(Top)
        || !double.IsFinite(Width) || !double.IsFinite(Height);
}

public readonly record struct AuroraOverlayPlacement(AuroraOverlayRect Rect, AuroraGlowEdge Edge, double OriginFraction, double DpiScale = 1.0)
{
    /// <summary>Sanitized DPI scale of the target monitor; physical <see cref="Rect"/> divided by this yields WPF DIP bounds.</summary>
    public double EffectiveDpiScale => double.IsFinite(DpiScale) && DpiScale > 0 ? DpiScale : 1.0;
}

public static class AuroraGlowPlacement
{
    /// <summary>
    /// Places the bounded glow band adjacent to the taskbar edge inferred from the monitor
    /// work-area inset. Handles negative monitor origins, mixed DPI and auto-hide fallback.
    /// </summary>
    public static AuroraOverlayPlacement Calculate(
        double boundsLeft, double boundsTop, double boundsRight, double boundsBottom,
        double workLeft, double workTop, double workRight, double workBottom,
        double dpiScale, double glowHeightDip, double horizontalPosition)
    {
        var scale = double.IsFinite(dpiScale) && dpiScale > 0 ? dpiScale : 1;
        var dip = double.IsFinite(glowHeightDip)
            ? Math.Clamp(glowHeightDip, UserSettings.MinimumDockAuroraGlowHeight, UserSettings.MaximumDockAuroraGlowHeight)
            : UserSettings.DefaultDockAuroraGlowHeight;
        var glow = dip * scale;
        var fraction = double.IsFinite(horizontalPosition) ? Math.Clamp(horizontalPosition, 0, 1) : 0.5;
        var workW = Math.Max(1, workRight - workLeft);
        var workH = Math.Max(1, workBottom - workTop);

        // Work area is smaller than the monitor on the taskbar side. Auto-hide (no inset)
        // falls back to the bottom edge, matching the Dock's placement convention.
        if (workBottom < boundsBottom - 0.5)
            return new(new(workLeft, Math.Max(workTop, workBottom - glow), workW, Math.Min(glow, workH)), AuroraGlowEdge.Bottom, fraction, scale);
        if (workTop > boundsTop + 0.5)
            return new(new(workLeft, workTop, workW, Math.Min(glow, workH)), AuroraGlowEdge.Top, fraction, scale);
        if (workLeft > boundsLeft + 0.5)
            return new(new(workLeft, workTop, Math.Min(glow, workW), workH), AuroraGlowEdge.Left, 0.5, scale);
        if (workRight < boundsRight - 0.5)
            return new(new(Math.Max(workLeft, workRight - glow), workTop, Math.Min(glow, workW), workH), AuroraGlowEdge.Right, 0.5, scale);
        return new(new(workLeft, Math.Max(workTop, workBottom - glow), workW, Math.Min(glow, workH)), AuroraGlowEdge.Bottom, fraction, scale);
    }
}

/// <summary>Pure RGB/HSL palette resolution used by the WPF ambient renderer and tests.</summary>
public static class AuroraPaletteResolver
{
    public static IReadOnlyList<DockLaunchRgba> Resolve(
        DockLaunchAnimationSpec spec,
        DockLaunchRgba? gameTint = null,
        DockLaunchRgba? systemAccent = null)
    {
        spec = DockLaunchAnimationSpec.Normalize(spec);
        return spec.AuroraColorMode switch
        {
            DockAuroraColorMode.GameIconColors => HueVariants(gameTint ?? RgbDefault[0]),
            DockAuroraColorMode.SystemAccent => HueVariants(systemAccent ?? RgbDefault[2]),
            DockAuroraColorMode.CustomColors => [spec.AuroraCustomColor1, spec.AuroraCustomColor2, spec.AuroraCustomColor3],
            _ => RgbDefault
        };
    }

    public static readonly IReadOnlyList<DockLaunchRgba> RgbDefault =
    [
        DockLaunchRgba.FromOpaque(0xFF, 0x3B, 0x5C),
        DockLaunchRgba.FromOpaque(0xFF, 0x8A, 0x3D),
        DockLaunchRgba.FromOpaque(0x3D, 0xE0, 0x8A),
        DockLaunchRgba.FromOpaque(0x3D, 0x8B, 0xFF),
        DockLaunchRgba.FromOpaque(0x8B, 0x5C, 0xFF)
    ];

    /// <summary>Turns a source color into vivid, soft-friendly overlapping variants.</summary>
    public static IReadOnlyList<DockLaunchRgba> HueVariants(DockLaunchRgba source)
    {
        var (h, s, l) = ToHsl(source);
        s = Math.Clamp(Math.Max(s, 0.62), 0.55, 0.9);
        l = Math.Clamp(l, 0.5, 0.6);
        return
        [
            FromHsl(h, s, l),
            FromHsl((h + 38) % 360, s, l),
            FromHsl((h + 322) % 360, s, l),
            FromHsl((h + 160) % 360, s * 0.92, l + 0.04)
        ];
    }

    private static (double H, double S, double L) ToHsl(DockLaunchRgba color)
    {
        var r = color.Red / 255.0;
        var g = color.Green / 255.0;
        var b = color.Blue / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-6) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h * 60, s, l);
    }

    private static DockLaunchRgba FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = l - c / 2;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        return DockLaunchRgba.FromOpaque(
            (byte)Math.Clamp((int)Math.Round((r + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((g + m) * 255), 0, 255),
            (byte)Math.Clamp((int)Math.Round((b + m) * 255), 0, 255));
    }
}

/// <summary>Pure bounded deformation targets for Liquid Morph; Dissolve never uses them.</summary>
public static class AuroraMorphMath
{
    /// <summary>0 at minimum Morph Intensity, 1 at maximum; every amplitude grows monotonically.</summary>
    public static double DeformationScale(double intensity) =>
        Math.Clamp(((double.IsFinite(intensity) ? intensity : 1) - UserSettings.MinimumDockAuroraMorphIntensity)
            / (UserSettings.MaximumDockAuroraMorphIntensity - UserSettings.MinimumDockAuroraMorphIntensity), 0, 1);

    /// <summary>Scale-X target at the end of the melt: 1.08–1.24 for intensity 0.5–1.5.</summary>
    public static double MeltScaleX(double intensity) => 1.08 + 0.16 * DeformationScale(intensity);

    /// <summary>Scale-Y target at the end of the melt: 0.30–0.56 (higher intensity melts flatter).</summary>
    public static double MeltScaleY(double intensity) => 0.56 - 0.26 * DeformationScale(intensity);

    /// <summary>Sub-degree-to-8-degree skew, subtle enough to avoid exaggerated distortion.</summary>
    public static double MeltSkewDegrees(double intensity) => 6.0 * DeformationScale(intensity);

    /// <summary>Downward travel in logical pixels toward the taskbar edge.</summary>
    public static double MeltTranslateDip(double dockHeightDip, double intensity)
    {
        var height = double.IsFinite(dockHeightDip) && dockHeightDip > 0 ? dockHeightDip : 160;
        return Math.Min(28, height * (0.07 + 0.08 * DeformationScale(intensity)));
    }

    public static double DissolveTranslateDip(double dockHeightDip)
    {
        var height = double.IsFinite(dockHeightDip) && dockHeightDip > 0 ? dockHeightDip : 160;
        return Math.Min(22, height * 0.12);
    }

    /// <summary>Deterministic horizontal/vertical layout for soft liquid blobs merging toward the taskbar.</summary>
    public static IReadOnlyList<(double CenterXFraction, double WidthFraction, double HeightFraction, double DelayFraction)> LiquidBlobs(int count)
    {
        var n = Math.Clamp(count, 3, 9);
        var blobs = new (double, double, double, double)[n];
        for (var i = 0; i < n; i++)
        {
            var t = n == 1 ? 0.5 : i / (double)(n - 1);
            blobs[i] = (
                0.12 + 0.76 * t,
                0.30 + 0.12 * Math.Sin(i * 1.7 + 0.5),
                0.42 + 0.10 * Math.Cos(i * 1.3),
                0.08 + 0.22 * t);
        }
        return blobs;
    }
}
