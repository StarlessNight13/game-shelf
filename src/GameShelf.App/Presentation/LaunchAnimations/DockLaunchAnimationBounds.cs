using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>
/// Pure, WPF-free envelope math shared by the host and tests. All amplitudes are expressed in
/// base-icon DIPs (before Dock magnification) and capped absolutely, so at the 2.25x hover peak
/// a capped 10 DIP lift displays as 22.5 DIP — inside the ~34 DIP reserved headroom above a
/// peak-sized face — for every icon size (32–64 DIP), speed (0.5–2.0) and intensity (0.5–1.5).
/// The engine-owned content transform uses a bottom-center origin, so scaling/lifting only ever
/// extends upward: nothing extends below the stage baseline. Overlay geometry is sized to fit
/// inside the stage (at most 2 base DIP beyond any edge after stroke), so at peak magnification
/// nothing exceeds the Connected style's 8 DIP bottom padding or the reserved headroom.
/// Effects never change layout size or move neighbours.
/// </summary>
public static class DockLaunchAnimationBounds
{
    public const double MinimumBaseSize = 32;
    public const double MaximumBaseSize = 64;
    public const double DefaultBaseSize = 40;
    public const double PeakMagnification = 2.25;
    /// <summary>Reserved space above a peak-magnified face (title zone offset).</summary>
    public const double HeadroomDip = 34;
    /// <summary>Absolute cap for upward lift in base DIPs, whatever the size/intensity.</summary>
    public const double MaximumLiftDip = 10;
    public const double MaximumScaleExcess = 0.18;
    public const double MaximumRippleRadiusDip = 56;
    public const double MaximumParticleTravelDip = 20;
    /// <summary>Connected-style bottom padding beyond the face bottom, in displayed DIPs.</summary>
    public const double ConnectedBottomPaddingDip = 8;
    /// <summary>Maximum overlay extent beyond any stage edge, in base DIPs.</summary>
    public const double MaximumExtentBeyondStageDip = 2;

    /// <summary>Loading-dependent animations stop at this scaled, bounded timeout.</summary>
    public static readonly TimeSpan MaximumLoadingTimeout = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan MinimumLoadingTimeout = TimeSpan.FromSeconds(6);
    /// <summary>Nominal bounded duration of a replayed preview.</summary>
    public static readonly TimeSpan NominalPreviewDuration = TimeSpan.FromSeconds(2.8);

    public static double NormalizeBaseSize(double baseSize) => double.IsFinite(baseSize) && baseSize > 0
        ? Math.Clamp(baseSize, MinimumBaseSize, MaximumBaseSize) : DefaultBaseSize;

    /// <summary>Upward travel in base DIPs; capped at <see cref="MaximumLiftDip"/>.</summary>
    public static double LiftDip(double baseSize, double intensity) =>
        Math.Min(MaximumLiftDip, NormalizeBaseSize(baseSize) * 0.16 * NormalizedIntensity(intensity));

    /// <summary>On-screen lift at peak magnification; must stay below <see cref="HeadroomDip"/>.</summary>
    public static double MagnifiedLiftDip(double baseSize, double intensity) =>
        LiftDip(baseSize, intensity) * PeakMagnification;

    public static bool FitsHeadroom(double baseSize, double intensity) =>
        MagnifiedLiftDip(baseSize, intensity) < HeadroomDip;

    /// <summary>Scale amount above 1.0 (e.g. Pulse 0.10 at intensity 1), absolutely capped.</summary>
    public static double ScaleExcess(double nominalExcess, double intensity) =>
        Math.Clamp(nominalExcess * NormalizedIntensity(intensity), 0, MaximumScaleExcess);

    /// <summary>Displays a base-DIP extent at peak magnification.</summary>
    public static double MagnifiedDip(double baseExtentDip) => baseExtentDip * PeakMagnification;

    /// <summary>
    /// True when extents beyond the stage (in base DIPs) stay inside the window envelope at peak
    /// magnification: top within the 34 DIP headroom, bottom within the 8 DIP Connected padding,
    /// sides within <see cref="MaximumExtentBeyondStageDip"/>. Negative extents (inside) pass.
    /// </summary>
    public static bool WithinWindowEnvelope(double topBeyondDip, double bottomBeyondDip, double sideBeyondDip) =>
        MagnifiedDip(topBeyondDip) <= HeadroomDip
        && MagnifiedDip(bottomBeyondDip) <= ConnectedBottomPaddingDip
        && sideBeyondDip <= MaximumExtentBeyondStageDip;

    /// <summary>
    /// Upward extent of engine-scaled/lifted content at peak magnification (bottom-center origin):
    /// scale grows the face upward by scaleExcess*base and lift raises it further.
    /// </summary>
    public static double ContentTopExtentMagnifiedDip(double baseSize, double scaleExcess, double liftDip) =>
        MagnifiedDip(scaleExcess * NormalizeBaseSize(baseSize) + liftDip);

    /// <summary>
    /// Ripple ring diameter in the BEHIND layer: base+2, so with the 2 DIP stroke the outer halo
    /// extends exactly 2 base DIP beyond the icon on every side (4.5 displayed DIP at peak).
    /// The ring expands from ~0.55 of this diameter to full; intensity affects opacity only.
    /// </summary>
    public static double RippleDiameterDip(double baseSize, double intensity) =>
        NormalizeBaseSize(baseSize) + 2;

    public static double RippleRadiusDip(double baseSize, double intensity) =>
        RippleDiameterDip(baseSize, intensity) / 2;

    /// <summary>Particle travel from the bottom-center start; also capped so particles stay on-stage horizontally.</summary>
    public static double ParticleTravelDip(double baseSize, double intensity)
    {
        var size = NormalizeBaseSize(baseSize);
        return Math.Min(MaximumParticleTravelDip,
            Math.Min(size * 0.35 * NormalizedIntensity(intensity), Math.Max(0, size / 2 - 6)));
    }

    /// <summary>Glow ellipse width, inside the stage; height is <see cref="GlowHeightDip"/>.</summary>
    public static double GlowWidthDip(double baseSize, double intensity)
    {
        var size = NormalizeBaseSize(baseSize);
        return Math.Min(size - 2, size * (0.45 + 0.35 * NormalizedIntensity(intensity)));
    }

    public static double GlowHeightDip(double glowWidthDip) => glowWidthDip * 0.35;

    public static double GlowRadiusDip(double baseSize, double intensity) =>
        GlowWidthDip(baseSize, intensity) / 2;

    /// <summary>Spotlight ring diameter in the BEHIND layer: base+2 (2 DIP stroke => 2 base DIP halo).</summary>
    public static double SpotlightRingDiameterDip(double baseSize, double intensity) =>
        NormalizeBaseSize(baseSize) + 2;

    /// <summary>Progress-orbit ring diameter in the BEHIND layer: base+2 (1.5 DIP stroke => 1.75 base DIP outer halo).</summary>
    public static double OrbitDiameterDip(double baseSize, double intensity) =>
        NormalizeBaseSize(baseSize) + 2;

    /// <summary>Glow bottom extent below the stage baseline in the BEHIND layer (2 base DIP = 4.5 displayed).</summary>
    public const double GlowBottomBeyondStageDip = 2;

    /// <summary>
    /// Per-side extent beyond the stage for a centered circle of the given path diameter and
    /// stroke, in base DIPs: (diameter + stroke)/2 − base/2. Negative means fully inside.
    /// </summary>
    public static double CenteredExtentBeyondStageDip(double baseSize, double pathDiameterDip, double strokeDip) =>
        (pathDiameterDip + strokeDip) / 2 - NormalizeBaseSize(baseSize) / 2;

    /// <summary>Ghost silhouette size, centered inside the stage before its trail offset.</summary>
    public static double GhostSizeDip(double baseSize) => NormalizeBaseSize(baseSize) * 0.82;

    /// <summary>Downward start offset of ghost <paramref name="index"/> (0-based), trailing the jump.</summary>
    public static double GhostStartOffsetDip(double liftDip, int index) =>
        liftDip * (0.15 + 0.15 * Math.Clamp(index, 0, 2));

    /// <summary>Upward end offset of every ghost.</summary>
    public static double GhostEndOffsetDip(double liftDip) => -liftDip * 0.4;

    /// <summary>Extent beyond the stage of the clipped shimmer sweep: the clip container forbids escape.</summary>
    public const double ShimmerExtentBeyondStageDip = 0;

    /// <summary>
    /// Layers each kind draws into: Ripple/LiftAndGlow/Spotlight/GhostTrail are behind-only;
    /// ProgressOrbit draws its ring behind and its orbiting dot in front; the rest are front-only.
    /// </summary>
    public static IReadOnlySet<DockLaunchOverlayLayer> LayersForKind(DockLaunchAnimationKind kind) => kind switch
    {
        DockLaunchAnimationKind.Ripple or DockLaunchAnimationKind.LiftAndGlow
            or DockLaunchAnimationKind.Spotlight or DockLaunchAnimationKind.GhostTrail
            => new HashSet<DockLaunchOverlayLayer> { DockLaunchOverlayLayer.Behind },
        DockLaunchAnimationKind.ProgressOrbit
            => new HashSet<DockLaunchOverlayLayer> { DockLaunchOverlayLayer.Behind, DockLaunchOverlayLayer.Front },
        DockLaunchAnimationKind.AuroraLiquidMorph or DockLaunchAnimationKind.AuroraDissolve
            => new HashSet<DockLaunchOverlayLayer>(),
        _ => new HashSet<DockLaunchOverlayLayer> { DockLaunchOverlayLayer.Front },
    };

    public static double NormalizedIntensity(double intensity) => double.IsFinite(intensity)
        ? Math.Clamp(intensity, UserSettings.MinimumDockLaunchAnimationIntensity, UserSettings.MaximumDockLaunchAnimationIntensity)
        : UserSettings.DefaultDockLaunchAnimationIntensity;

    /// <summary>Bounded loading timeout: 12 s at speed 1, never below 6 s or above 12 s.</summary>
    public static TimeSpan LoadingTimeout(DockLaunchAnimationSpec spec) =>
        TimeSpan.FromSeconds(Math.Clamp(MaximumLoadingTimeout.TotalSeconds / spec.EffectiveSpeedScale,
            MinimumLoadingTimeout.TotalSeconds, MaximumLoadingTimeout.TotalSeconds));

    /// <summary>
    /// Pure preview duration: Aurora follows its complete sequence; other kinds keep the
    /// bounded ~2.8 s nominal (1.4–3.0 s after speed scaling).
    /// </summary>
    public static TimeSpan PreviewDuration(DockLaunchAnimationSpec spec)
    {
        if (spec.IsAurora)
        {
            var aura = AuroraLaunchMath.PreviewDuration(spec, spec.Kind).TotalSeconds;
            return TimeSpan.FromSeconds(Math.Clamp(aura, 1.4, 6.0));
        }
        return TimeSpan.FromSeconds(Math.Clamp(NominalPreviewDuration.TotalSeconds / spec.EffectiveSpeedScale, 1.4, 3.0));
    }

    /// <summary>Simulates the movement spring used by spring animations; returns settle frames at 60 fps and peak overshoot ratio.</summary>
    public static (int Frames, double PeakOvershootRatio) SimulateSpringSettle(
        DockSpringSettings? settings = null, int maximumFrames = 600)
    {
        var spring = new DockSpring(0, settings);
        spring.Retarget(1);
        var peak = 0.0;
        var frame = 0;
        while (spring.Step(TimeSpan.FromSeconds(1.0 / 60)) && frame < maximumFrames)
        {
            peak = Math.Max(peak, spring.Position);
            frame++;
        }
        return (frame, peak - 1);
    }

    /// <summary>True for every state after Launching that ends loading.</summary>
    public static bool IsTerminal(CaseLaunchState state) =>
        state is CaseLaunchState.Requested or CaseLaunchState.Failed or CaseLaunchState.Demo
            or CaseLaunchState.Cancelled or CaseLaunchState.Suppressed;

    /// <summary>
    /// Loading-dependent animations stop immediately on any terminal state; finite ones may
    /// settle to their natural end. Every animation stops immediately on <see cref="CaseLaunchState.None"/>.
    /// </summary>
    public static bool ShouldStopImmediately(DockLaunchAnimationKind kind, CaseLaunchState state)
    {
        if (state == CaseLaunchState.None) return true;
        if (kind is DockLaunchAnimationKind.AuroraLiquidMorph or DockLaunchAnimationKind.AuroraDissolve)
        {
            // Aurora stays in ambient flow after Windows accepts the launch; the host's
            // window watcher requests a completion fade when the game window appears.
            return state is CaseLaunchState.Failed or CaseLaunchState.Cancelled
                or CaseLaunchState.Suppressed or CaseLaunchState.Demo;
        }
        return IsTerminal(state) && DockLaunchAnimationCatalog.Get(kind).LoadingDependent;
    }
}

/// <summary>Which overlay layer(s) an animation draws into (see <see cref="DockLaunchAnimationBounds.LayersForKind"/>).</summary>
public enum DockLaunchOverlayLayer
{
    /// <summary>Behind the icon content (LaunchBackOverlay): halos, glow, ghost silhouettes.</summary>
    Behind,
    /// <summary>In front of the icon content (LaunchOverlay): shimmer, particles, orbiting dot.</summary>
    Front
}

/// <summary>
/// Pure spotlight ref-counting used by the host (and testable without WPF): the first active
/// Spotlight key dims the scene; overlapping keys keep it dimmed (first key stays highlighted);
/// removing the highlighted key switches the highlight or restores exactly when the last ends.
/// </summary>
public sealed class DockLaunchSpotlightTracker
{
    private readonly List<string> _keys = [];

    /// <summary>A dim/restore instruction for the scene callback; Changed=false means no callback.</summary>
    public readonly record struct Transition(string? Key, bool Dimmed, bool Changed);

    public string? CurrentKey => _keys.Count > 0 ? _keys[0] : null;
    public int Count => _keys.Count;
    public bool IsDimmed => _keys.Count > 0;

    public Transition Add(string key)
    {
        if (_keys.Contains(key)) return new Transition(CurrentKey, IsDimmed, false);
        var wasEmpty = _keys.Count == 0;
        _keys.Add(key);
        return wasEmpty
            ? new Transition(key, true, true)
            : new Transition(CurrentKey, true, false);
    }

    public Transition Remove(string key)
    {
        if (!_keys.Contains(key)) return new Transition(CurrentKey, IsDimmed, false);
        var wasCurrent = CurrentKey == key;
        _keys.Remove(key);
        return _keys.Count == 0
            ? new Transition(null, false, true)
            : new Transition(CurrentKey, true, wasCurrent);
    }

    /// <summary>Restores exactly once if anything is dimmed (CancelAll path).</summary>
    public Transition Clear()
    {
        if (_keys.Count == 0) return new Transition(null, false, false);
        _keys.Clear();
        return new Transition(null, false, true);
    }
}
