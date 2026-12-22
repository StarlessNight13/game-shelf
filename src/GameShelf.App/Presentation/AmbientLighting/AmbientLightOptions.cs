using System.Windows;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.AmbientLighting;

/// <summary>
/// Visual tuning for the reusable Dynamic Ambient Lighting glow.
/// <see cref="Intensity"/> is normalized, <see cref="RadiusDip"/> is in
/// device-independent pixels and <see cref="TransitionDuration"/> is a time.
/// <see cref="FromSettings"/> maps saved Dynamic Ambient Lighting preferences;
/// enabled/disabled gating stays with the views.
/// </summary>
public sealed record AmbientLightOptions
{
    /// <summary>Lowest normalized glow intensity; the layer remains transparent.</summary>
    public const double MinimumIntensity = 0;

    /// <summary>Highest normalized glow intensity.</summary>
    public const double MaximumIntensity = 1;

    /// <summary>Default normalized glow intensity.</summary>
    public const double DefaultIntensity = 0.55;

    /// <summary>Smallest glow radius in DIPs.</summary>
    public const double MinimumRadiusDip = 0;

    /// <summary>Largest glow radius in DIPs; bounds gradient and geometry work.</summary>
    public const double MaximumRadiusDip = 2048;

    /// <summary>Default glow radius in DIPs (half of the gradient's extent).</summary>
    public const double DefaultRadiusDip = 170;

    /// <summary>Fastest transition in milliseconds; zero disables animation.</summary>
    public const double MinimumTransitionMilliseconds = 0;

    /// <summary>Slowest transition in milliseconds.</summary>
    public const double MaximumTransitionMilliseconds = 2000;

    /// <summary>Default transition between covers and on leave, in milliseconds.</summary>
    public const double DefaultTransitionMilliseconds = 220;

    /// <summary>Default settings for the component (220 ms, 170 DIP, 0.55 intensity).</summary>
    public static AmbientLightOptions Default { get; } = new();

    /// <summary>
    /// Maps Dynamic Ambient Lighting user settings to layer options. Glow
    /// intensity is 0.55 × intensity percent / 100 (0.1375–0.825 across the
    /// 25–150% setting range), radius is the saved DIP value and the transition
    /// duration is 220 ms × 100 / speed percent (50–200% gives 440–110 ms).
    /// Invalid or non-finite settings fall back to the shared defaults. Whether
    /// the feature is enabled is decided by the views, not by this mapping.
    /// </summary>
    public static AmbientLightOptions FromSettings(
        UserSettings settings,
        bool reducedMotion,
        bool highContrast)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var intensityPercent = double.IsFinite(settings.DynamicAmbientLightingIntensityPercent)
            ? Math.Clamp(
                settings.DynamicAmbientLightingIntensityPercent,
                UserSettings.MinimumDynamicAmbientLightingIntensityPercent,
                UserSettings.MaximumDynamicAmbientLightingIntensityPercent)
            : UserSettings.DefaultDynamicAmbientLightingIntensityPercent;
        var radiusDip = double.IsFinite(settings.DynamicAmbientLightingRadiusDip)
            ? Math.Clamp(
                settings.DynamicAmbientLightingRadiusDip,
                UserSettings.MinimumDynamicAmbientLightingRadiusDip,
                UserSettings.MaximumDynamicAmbientLightingRadiusDip)
            : UserSettings.DefaultDynamicAmbientLightingRadiusDip;
        var transitionSpeedPercent = double.IsFinite(settings.DynamicAmbientLightingTransitionSpeedPercent)
            ? Math.Clamp(
                settings.DynamicAmbientLightingTransitionSpeedPercent,
                UserSettings.MinimumDynamicAmbientLightingTransitionSpeedPercent,
                UserSettings.MaximumDynamicAmbientLightingTransitionSpeedPercent)
            : UserSettings.DefaultDynamicAmbientLightingTransitionSpeedPercent;

        return new AmbientLightOptions
        {
            Intensity = DefaultIntensity * intensityPercent / 100.0,
            RadiusDip = radiusDip,
            TransitionDuration = TimeSpan.FromMilliseconds(
                DefaultTransitionMilliseconds * 100.0 / transitionSpeedPercent),
            ReducedMotion = reducedMotion,
            HighContrast = highContrast
        }.Normalize();
    }

    /// <summary>Normalized glow opacity, clamped to 0..1.</summary>
    public double Intensity { get; init; } = DefaultIntensity;

    /// <summary>Glow radius in DIPs, clamped to 0..2048; the gradient diameter is twice this value.</summary>
    public double RadiusDip { get; init; } = DefaultRadiusDip;

    /// <summary>Duration of color cross-fades and leave fades, clamped to 0..2000 ms.</summary>
    public TimeSpan TransitionDuration { get; init; } = TimeSpan.FromMilliseconds(DefaultTransitionMilliseconds);

    /// <summary>When true, transitions snap immediately instead of animating.</summary>
    public bool ReducedMotion { get; init; }

    /// <summary>When true, the layer renders nothing (no glow) regardless of intensity.</summary>
    public bool HighContrast { get; init; }

    /// <summary>Returns a copy with non-finite values replaced and all ranges bounded.</summary>
    public AmbientLightOptions Normalize()
    {
        var intensity = double.IsFinite(Intensity)
            ? Math.Clamp(Intensity, MinimumIntensity, MaximumIntensity)
            : DefaultIntensity;
        var radius = double.IsFinite(RadiusDip)
            ? Math.Clamp(RadiusDip, MinimumRadiusDip, MaximumRadiusDip)
            : DefaultRadiusDip;
        var milliseconds = TransitionDuration.TotalMilliseconds;
        if (!double.IsFinite(milliseconds)) milliseconds = DefaultTransitionMilliseconds;
        milliseconds = Math.Clamp(milliseconds, MinimumTransitionMilliseconds, MaximumTransitionMilliseconds);
        return this with
        {
            Intensity = intensity,
            RadiusDip = radius,
            TransitionDuration = TimeSpan.FromMilliseconds(milliseconds)
        };
    }
}
