using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Tuning for one Dock hover animation. The defaults are the reference Liquid Swell motion, so
/// <see cref="Default"/> reproduces it exactly. Multipliers apply to the reference spring and wave
/// constants; lengths are reference DIPs. Every style ends with the same accordion widths.
/// </summary>
public sealed record LiquidDockHoverStyle
{
    /// <summary>Highest swell, in reference DIPs, that an Edge-Connected dock shows without crowding the stage top.</summary>
    private const double MaximumEdgeSwell = 130;

    public static LiquidDockHoverStyle Default { get; } = new();

    public DockHoverAnimationKind Kind { get; private init; }

    /// <summary>Time multiplier for hover motion.</summary>
    public double Speed { get; private init; } = 1;
    public double PeakScale { get; private init; } = 1;
    public double SigmaScale { get; private init; } = 1;

    /// <summary>How far the swell may pass its resting height while settling (1 = not at all).</summary>
    public double Overshoot { get; private init; } = 1;
    public double WidthStiffness { get; private init; } = 1;
    public double WidthDamping { get; private init; } = 1;
    public double FadeStiffness { get; private init; } = 1;
    public double FadeDamping { get; private init; } = 1;
    public double WaveAttract { get; private init; } = 1;
    public double WaveDamping { get; private init; } = 1;

    /// <summary>Height of the ripple sent out when a new cover is reached, in reference DIPs.</summary>
    public double RippleAmplitude { get; private init; }

    /// <summary>Opacity of the light band that crosses a newly reached cover.</summary>
    public double SweepOpacity { get; private init; }

    /// <summary>Extra darkening of the other covers while one is open.</summary>
    public double ExtraDim { get; private init; }

    /// <summary>Covers take their final width at once.</summary>
    public bool IsInstant => Kind == DockHoverAnimationKind.None;

    public static bool SupportsSpeed(DockHoverAnimationKind kind) => kind != DockHoverAnimationKind.None;

    public static bool SupportsIntensity(DockHoverAnimationKind kind) =>
        kind is not (DockHoverAnimationKind.None or DockHoverAnimationKind.Accordion);

    public static LiquidDockHoverStyle From(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Create(settings.DockHoverAnimation, settings.DockHoverAnimationSpeedPercent,
            settings.DockHoverAnimationIntensityPercent);
    }

    public static LiquidDockHoverStyle Create(DockHoverAnimationKind kind, double speedPercent = 100, double intensityPercent = 100)
    {
        if (!Enum.IsDefined(kind)) kind = DockHoverAnimationKind.LiquidSwell;
        var speed = SupportsSpeed(kind) ? Fraction(speedPercent,
            UserSettings.MinimumDockHoverAnimationSpeedPercent, UserSettings.MaximumDockHoverAnimationSpeedPercent) : 1;
        var intensity = SupportsIntensity(kind) ? Fraction(intensityPercent,
            UserSettings.MinimumDockHoverAnimationIntensityPercent, UserSettings.MaximumDockHoverAnimationIntensityPercent) : 1;
        var style = new LiquidDockHoverStyle { Kind = kind, Speed = speed, PeakScale = intensity };
        return kind switch
        {
            DockHoverAnimationKind.Tidal => style with
            {
                PeakScale = 0.6 * intensity, SigmaScale = 2.3,
                WidthStiffness = 0.5, WidthDamping = 0.75, FadeStiffness = 0.6, FadeDamping = 0.8,
                WaveAttract = 0.35, WaveDamping = 0.7
            },
            DockHoverAnimationKind.Ripple => style with { PeakScale = 0.4 * intensity, RippleAmplitude = 18 * intensity },
            // Slightly over critical damping, so the discrete spring never passes its target.
            DockHoverAnimationKind.Accordion => style with { PeakScale = 0, WidthStiffness = 1.5, WidthDamping = 1.6 },
            DockHoverAnimationKind.Jelly => style with
            {
                PeakScale = 0.85 * intensity, Overshoot = 1.4, WidthDamping = 1 - 0.45 * intensity,
                WaveAttract = 1.25, WaveDamping = 1 - 0.42 * intensity
            },
            DockHoverAnimationKind.SpotlightSweep => style with
            {
                PeakScale = 0.4 * intensity, SweepOpacity = Math.Min(0.6, 0.4 * intensity), ExtraDim = 0.28 * intensity
            },
            DockHoverAnimationKind.None => style with { PeakScale = 0 },
            _ => style
        };
    }

    /// <summary>
    /// Resting swell height in stage DIPs. The reference height is never reduced for the default style;
    /// stronger ones stop where the floating lower crest would leave the stage.
    /// </summary>
    public double PeakHeight(LiquidDockMetrics metrics, double edgeT)
    {
        var reference = LiquidDockGeometry.PeakHeight(metrics);
        if (this == Default) return reference;
        var floatingLimit = (LiquidDockGeometry.FloatingClearanceFor(metrics) - 2 * metrics.Scale)
            / LiquidDockGeometry.FloatingBleedBottomWaveFraction;
        var limit = LiquidDockPhysics.Lerp(floatingLimit, MaximumEdgeSwell * metrics.Scale, LiquidDockPhysics.Clamp01(edgeT));
        return Math.Min(reference * PeakScale, limit / Overshoot);
    }

    private static double Fraction(double percent, double minimum, double maximum) =>
        double.IsFinite(percent) ? Math.Clamp(percent, minimum, maximum) / 100 : 1;
}

/// <summary>
/// Ripples sent out from newly reached covers. The coupled wave field damps too strongly for a crest
/// to travel, so these are evaluated directly and added to its samples.
/// </summary>
internal sealed class LiquidDockHoverRipples
{
    public const double DurationSeconds = 0.95;
    private const double MinimumIntervalSeconds = 0.16;
    private const double TravelPerSecond = 520;
    private const double CrestSpacing = 120;
    private const double PacketWidth = 78;

    private readonly List<(double Center, double Age)> _active = [];

    public bool IsActive => _active.Count > 0;

    /// <summary>Starts a ripple unless one began moments ago, so sweeping across covers cannot pile them up.</summary>
    public void Start(double center)
    {
        if (double.IsFinite(center) && _active.All(ripple => ripple.Age >= MinimumIntervalSeconds)) _active.Add((center, 0));
    }

    public void Clear() => _active.Clear();

    public void Advance(double seconds)
    {
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var age = _active[i].Age + seconds;
            if (age >= DurationSeconds) _active.RemoveAt(i);
            else _active[i] = (_active[i].Center, age);
        }
    }

    /// <summary>Height at <paramref name="x"/>, never beyond <paramref name="amplitude"/> either way.</summary>
    public double Evaluate(double x, double amplitude, double scale)
    {
        var sum = 0.0;
        foreach (var (center, age) in _active)
        {
            var progress = age / DurationSeconds;
            var fade = Math.Min(1, age / 0.08) * Math.Pow(1 - progress, 1.4);
            var offset = Math.Abs(x - center) / scale - TravelPerSecond * age;
            sum += fade * Math.Cos(offset * 2 * Math.PI / CrestSpacing) * Math.Exp(-(offset * offset) / (2 * PacketWidth * PacketWidth));
        }
        return amplitude * Math.Clamp(sum, -1, 1);
    }
}
