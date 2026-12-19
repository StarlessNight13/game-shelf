using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Launching;
using GameShelf.Core.Settings;

// Pure Dock geometry/motion checks. Source-linked into this net10.0 project so they run
// without WPF, a window or a desktop session.
var checks = 0;
var metrics = DockMetrics.Default;

Require(metrics.BaseSize == 40 && metrics.Gap == 12 && metrics.Influence == 110 && metrics.Nudge == 40,
    "Dock defaults must be 40 DIP icons, 12 gap, 110 influence and 40 nudge.");
Require(metrics.MaximumScale == 2.25 && metrics.Pitch == 52, "Dock peak must be 2.25x with a 52 DIP pitch.");
Require(DockLayout.RestWidth(0, metrics) == 0, "An empty Dock must have no rest width.");
Require(DockLayout.RestWidth(3, metrics) == 3 * 40 + 2 * 12, "Rest width must include gaps but not outer margins.");

var scaled = DockMetrics.ForIconSize(48);
Require(scaled.BaseSize == 48 && Near(scaled.Gap, 14.4) && Near(scaled.Influence, 132) && Near(scaled.Nudge, 48),
    "Spacing, influence and nudge must scale with the icon size.");
Require(scaled.MaximumScale == 2.25, "Peak magnification must not scale with the icon size.");

Throws<ArgumentOutOfRangeException>(() => DockMetrics.ForIconSize(double.NaN), "NaN icon size must be rejected.");
Throws<ArgumentOutOfRangeException>(() => DockMetrics.ForIconSize(0), "Zero icon size must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { Gap = -1 }).Validate(), "Negative gap must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { Influence = 0 }).Validate(), "Zero influence must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { MaximumScale = 0.5 }).Validate(), "Peak below 1x must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { Nudge = double.PositiveInfinity }).Validate(), "Infinite nudge must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { BaseSize = double.MaxValue, Gap = double.MaxValue }).Validate(),
    "Finite dimensions whose combined pitch overflows must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { BaseSize = double.MaxValue, MaximumScale = 2 }).Validate(),
    "Finite dimensions whose maximum face size overflows must be rejected.");
Throws<ArgumentOutOfRangeException>(() => DockMetrics.ForIconSize(double.MaxValue),
    "Finite icon sizes whose derived metrics overflow must be rejected.");

var centers = DockLayout.StableCenters(4, metrics);
Require(centers.Length == 4 && Near(centers[0], 20) && Near(centers[1], 72) && Near(centers[3], 176),
    "Stable centers must start at half an icon and advance by the pitch.");
Throws<ArgumentOutOfRangeException>(() => DockLayout.StableCenters(-1, metrics), "Negative counts must be rejected.");

// Rest state: 1x, stable centers, untouched gaps.
foreach (var pointer in new[] { -10_000.0, DockLayout.RestWidth(5, metrics) + 10_000 })
{
    var rest = DockLayout.Compute(5, metrics, pointer, 120);
    Require(rest.Faces.Count == 5, "Rest layout must keep every entry.");
    for (var i = 0; i < rest.Faces.Count; i++)
    {
        var face = rest.Faces[i];
        Require(face.Index == i && Near(face.Scale, 1) && Near(face.Size, 40), "Rest faces must stay 1x and ordered.");
        Require(Near(face.CenterX, face.RestCenterX) && Near(face.BottomY, 120), "Rest faces must sit on the baseline.");
        if (i > 0) Require(Near(face.Left - rest.Faces[i - 1].Right, 12), "Rest gaps must equal the configured gap.");
    }
}

// Peak under the pointer, graded and symmetric neighbours, outward displacement.
var symmetric = DockLayout.Compute(7, metrics, DockLayout.StableCenters(7, metrics)[3], 100);
var centerFace = symmetric.Faces[3];
Require(Near(centerFace.Scale, 2.25) && Near(centerFace.Size, 90), "The pointer icon must reach exactly 2.25x.");
Require(Near(centerFace.CenterX, centerFace.RestCenterX), "The pointer icon must not drift off its stable center.");
for (var step = 1; step <= 3; step++)
{
    var left = symmetric.Faces[3 - step];
    var right = symmetric.Faces[3 + step];
    Require(Near(left.Scale, right.Scale), $"Neighbour scales at step {step} must mirror.");
    Require(Near(left.CenterX - left.RestCenterX, -(right.CenterX - right.RestCenterX)),
        $"Neighbour displacement at step {step} must mirror.");
    Require(right.CenterX - right.RestCenterX > 0 && left.CenterX - left.RestCenterX < 0,
        $"Neighbours at step {step} must move away from the pointer.");
    var distance = Math.Abs(right.RestCenterX - centerFace.RestCenterX);
    if (distance < metrics.Influence)
        Require(right.Scale > 1 && right.Scale < 2.25, $"Neighbours at step {step} must be graded between 1x and 2.25x.");
    else
        Require(right.Scale == 1, $"Entries beyond influence at step {step} must stay at 1x.");
    if (step > 1)
    {
        Require(right.Scale < symmetric.Faces[3 + step - 1].Scale, $"Neighbour scale must fall with distance at step {step}.");
    }
}

Require(Near(DockLayout.ScaleAt(0, metrics), 2.25) && Near(DockLayout.ScaleAt(110, metrics), 1)
    && Near(DockLayout.ScaleAt(220, metrics), 1), "Scale must be 2.25x at the pointer and 1x at or beyond influence.");
Require(Near(DockLayout.DisplacementAt(0, metrics), 0) && Near(DockLayout.DisplacementAt(110, metrics), 0)
    && Near(DockLayout.DisplacementAt(220, metrics), 0), "Displacement must vanish under the pointer and at the influence boundary.");
Require(DockLayout.DisplacementAt(-55, metrics) > 39 && DockLayout.DisplacementAt(55, metrics) < -39,
    "An icon past the pointer must be nudged outward, away from it, approaching the nudge at half influence.");
Require(Math.Abs(DockLayout.DisplacementAt(1e-9, metrics)) < 1e-6
    && Math.Abs(DockLayout.DisplacementAt(-1e-9, metrics)) < 1e-6,
    "Displacement must be continuous as the pointer crosses a center.");
Require(Near(DockLayout.ScaleAt(109.999, metrics), 1, 1e-4) && Near(DockLayout.ScaleAt(110.001, metrics), 1, 1e-9),
    "Scale must be continuous at the influence boundary.");

// Sweep every layout: ordered, non-obscuring, bounded and finite.
for (var count = 1; count <= 12; count++)
{
    var width = DockLayout.RestWidth(count, metrics);
    for (var pointer = -220.0; pointer <= width + 220; pointer += 0.37)
    {
        var layout = DockLayout.Compute(count, metrics, pointer, 200);
        Require(layout.Faces.Count == count, "Every entry must produce a face.");
        for (var i = 0; i < count; i++)
        {
            var face = layout.Faces[i];
            Require(face.Index == i && double.IsFinite(face.CenterX) && double.IsFinite(face.Size),
                "Faces must stay finite and index-ordered.");
            Require(face.Scale >= 1 - 1e-12 && face.Scale <= 2.25 + 1e-12, "Scales must stay within 1x..2.25x.");
            if (i > 0)
                Require(face.Left >= layout.Faces[i - 1].Right - 1e-9,
                    $"Faces must not overlap or reorder (count {count}, pointer {pointer:0.###}, index {i}).");
        }
    }
}

// The reserved envelope must cover sweeps, including a bounded spring overshoot.
foreach (var overshoot in new[] { 0.0, 0.15 })
{
    foreach (var count in new[] { 1, 2, 5, 12 })
    {
        var envelope = DockLayout.ComputeEnvelope(count, metrics, 140, overshoot);
        var swept = metrics with
        {
            MaximumScale = 1 + (metrics.MaximumScale - 1) * (1 + overshoot),
            Nudge = metrics.Nudge * (1 + overshoot)
        };
        Require(envelope.Bottom == 140 && envelope.Top <= 140 - 40, "Envelope must sit on the baseline and cover a rest icon.");
        for (var pointer = -300.0; pointer <= DockLayout.RestWidth(count, metrics) + 300; pointer += 3.1)
        {
            var layout = DockLayout.Compute(count, swept, pointer, 140);
            foreach (var face in layout.Faces)
                Require(envelope.Contains(face),
                    $"Envelope must cover every face (count {count}, overshoot {overshoot}, pointer {pointer:0.#}).");
        }
    }
}

// Large libraries use the bounded cached probe; its envelope must still cover the full sweep.
foreach (var count in new[] { 25, 40, 80, 120 })
{
    foreach (var overshoot in new[] { 0.1, 0.35 })
    {
        var width = DockLayout.RestWidth(count, metrics);
        var first = DockLayout.ComputeEnvelope(count, metrics, 140, overshoot);
        var cached = DockLayout.ComputeEnvelope(count, metrics, 140, overshoot);
        Require(first == cached, "Repeated envelope requests must return the cached result.");
        var swept = metrics with
        {
            MaximumScale = 1 + (metrics.MaximumScale - 1) * (1 + overshoot),
            Nudge = metrics.Nudge * (1 + overshoot)
        };
        for (var pointer = -260.0; pointer <= width + 260; pointer += 4.3)
        {
            var layout = DockLayout.Compute(count, swept, pointer, 140);
            Require(first.Contains(layout.Faces[0]) && first.Contains(layout.Faces[^1]),
                $"Probe envelope must cover the ends (count {count}, overshoot {overshoot}, pointer {pointer:0.#}).");
        }
    }
}

// Spring: retarget preserves velocity, settles exactly, and long stalls are clamped.
var spring = new DockSpring(0);
Require(spring.IsSettled && spring.Position == 0 && spring.Target == 0, "A new spring must rest at its initial value.");
Require(spring.Retarget(100) && !spring.IsSettled, "Retargeting must activate the spring.");
Require(spring.Step(TimeSpan.FromMilliseconds(16)) && spring.Position > 0 && spring.Velocity > 0,
    "The spring must move toward its target.");
var movingPosition = spring.Position;
var movingVelocity = spring.Velocity;
Require(spring.Retarget(-50), "A reversal must change the target.");
Require(spring.Position == movingPosition && spring.Velocity == movingVelocity,
    "Retargeting must preserve position and velocity for a smooth reversal.");
Require(!spring.Retarget(-50), "Retargeting to the same value must report no change.");

var settling = new DockSpring();
settling.Retarget(100);
var frames = 0;
while (settling.Step(TimeSpan.FromMilliseconds(16)))
    if (++frames > 2000) throw new Exception("FAILED: spring did not settle.");
Require(settling.IsSettled && settling.Position == 100 && settling.Velocity == 0,
    "Settling must snap exactly to the target with zero velocity.");
Require(!settling.Step(TimeSpan.FromMilliseconds(16)), "A settled spring must not request more frames.");

var stalled = new DockSpring();
stalled.Retarget(100);
stalled.Step(TimeSpan.FromSeconds(5));
var clamped = new DockSpring();
clamped.Retarget(100);
clamped.Step(TimeSpan.FromMilliseconds(100));
Require(double.IsFinite(stalled.Position) && double.IsFinite(stalled.Velocity)
    && stalled.Position >= 0 && stalled.Position <= 100, "A long stall must stay finite and bounded.");
Require(Near(stalled.Position, clamped.Position, 1e-9), "A stall must advance no further than the clamped elapsed time.");

var single = new DockSpring();
single.Retarget(80);
single.Step(TimeSpan.FromMilliseconds(100));
var split = new DockSpring();
split.Retarget(80);
for (var i = 0; i < 10; i++) split.Step(TimeSpan.FromMilliseconds(10));
Require(Near(single.Position, split.Position, 1e-6), "Bounded substeps must not depend on the caller's frame split.");

Throws<ArgumentOutOfRangeException>(() => spring.Retarget(double.NaN), "A NaN target must be rejected.");
Throws<ArgumentOutOfRangeException>(() => spring.Retarget(double.PositiveInfinity), "An infinite target must be rejected.");
Throws<ArgumentOutOfRangeException>(() => spring.Step(TimeSpan.FromMilliseconds(-1)), "Negative elapsed time must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpring(double.NaN), "A NaN initial position must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { Mass = 0 }.Validate(), "Zero mass must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { Stiffness = double.NaN }.Validate(), "NaN stiffness must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { Damping = -1 }.Validate(), "Negative damping must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { PositionTolerance = 0 }.Validate(), "Zero tolerance must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { MaximumElapsed = TimeSpan.Zero }.Validate(), "Zero maximum elapsed must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new DockSpringSettings { MaximumSubstep = TimeSpan.FromSeconds(1) }.Validate(),
    "A substep longer than the maximum elapsed time must be rejected.");

// Motion aggregate: retarget from layout results, settle, suspend and reset.
var motion = new DockMotion();
var restLayout = DockLayout.Compute(5, metrics, -10_000, 90);
motion.Retarget(restLayout.Faces);
Require(motion.Count == 5 && motion.IsSettled, "A rest layout must start settled.");
foreach (var state in motion.Snapshot())
    Require(Near(state.Scale, 1) && Near(state.CenterX, state.RestCenterX), "Rest snapshots must be at 1x and stable centers.");

var hovered = DockLayout.Compute(5, metrics, DockLayout.StableCenters(5, metrics)[2], 90);
motion.Retarget(hovered.Faces);
Require(!motion.IsSettled, "A hovered layout must animate.");
Require(motion.Step(TimeSpan.FromMilliseconds(16)), "Motion must request frames while unsettled.");
frames = 0;
while (motion.Step(TimeSpan.FromMilliseconds(16)))
    if (++frames > 2000) throw new Exception("FAILED: Dock motion did not settle.");
Require(motion.IsSettled, "Dock motion must settle.");
foreach (var state in motion.Snapshot())
{
    var target = hovered.Faces[state.Index];
    Require(Near(state.Scale, target.Scale, 1e-12) && Near(state.CenterX, target.CenterX, 1e-9),
        "Settled motion must reach the layout targets.");
}

motion.Retarget(DockLayout.Compute(3, metrics, 0, 90).Faces);
Require(motion.Count == 3, "Removed entries must leave the motion set.");
motion.Retarget(DockLayout.Compute(2, metrics, 0, 90).Faces);
Require(motion.Count == 2, "A smaller layout must drop stale entries.");

var suspendedTarget = DockLayout.Compute(2, metrics, DockLayout.StableCenters(2, metrics)[0], 90);
motion.Suspend();
Require(motion.IsSettled && !motion.Step(TimeSpan.FromSeconds(1)), "A suspended motion must not request frames.");
var frozen = motion.Snapshot();
motion.Retarget(suspendedTarget.Faces);
Require(!motion.Step(TimeSpan.FromSeconds(1)), "Retargeting while suspended must not animate.");
Require(motion.Snapshot()[0].Scale == frozen[0].Scale, "Suspension must hold the last presentation.");
motion.Resume();
Require(motion.Step(TimeSpan.FromMilliseconds(16)), "Resuming with a different target must animate again.");

Throws<ArgumentException>(() => motion.Retarget([hovered.Faces[0], hovered.Faces[0]]), "Duplicate face indices must be rejected.");
Throws<ArgumentOutOfRangeException>(() => motion.Retarget([hovered.Faces[0] with { Scale = double.NaN }]),
    "A non-finite face must be rejected.");
Throws<ArgumentOutOfRangeException>(() => motion.Step(TimeSpan.FromMilliseconds(-1)), "Negative motion elapsed time must be rejected.");

motion.Reset();
Require(motion.Count == 0 && motion.IsSettled && motion.Snapshot().Count == 0, "Reset must drop all motion state.");

// Launch animations: metadata completeness/order, spec normalization, envelope bounds, timeouts.
DockLaunchAnimationCatalog.ValidateComplete();
checks++;
var expectedMeta = new[]
{
    ("Spring Bounce", false, false, true, true, false, false),
    ("Pulse", false, false, true, true, false, false),
    ("Ripple", true, false, true, true, false, false),
    ("Lift & Glow", true, false, true, true, false, false),
    ("Energy Charge", true, true, true, true, false, false),
    ("Ignition", true, false, true, true, false, false),
    ("Spotlight", true, false, true, true, false, false),
    ("Ghost Trail", true, false, true, true, false, false),
    ("Elastic Pop", false, false, true, true, false, false),
    ("Progress Orbit", true, true, true, true, false, false),
    ("Shimmer", true, false, true, true, false, false),
    ("None", false, false, false, false, false, false),
    ("Aurora — Liquid Morph", false, true, true, false, true, true),
    ("Aurora — Dissolve", false, true, true, false, true, false)
};
Require(DockLaunchAnimationCatalog.All.Count == 14, "Catalog must cover all 14 kinds.");
for (var i = 0; i < expectedMeta.Length; i++)
{
    var meta = DockLaunchAnimationCatalog.All[i];
    var kind = Enum.GetValues<DockLaunchAnimationKind>()[i];
    Require(meta.Kind == kind && meta.DisplayName == expectedMeta[i].Item1
        && meta.SupportsColor == expectedMeta[i].Item2 && meta.LoadingDependent == expectedMeta[i].Item3
        && meta.SupportsSpeed == expectedMeta[i].Item4 && meta.SupportsIntensity == expectedMeta[i].Item5
        && meta.SupportsAuroraLighting == expectedMeta[i].Item6 && meta.SupportsMorphIntensity == expectedMeta[i].Item7
        && !string.IsNullOrWhiteSpace(meta.Description),
        $"Catalog entry {i} must be {kind} '{expectedMeta[i].Item1}' with correct flags.");
}
Require(DockLaunchAnimationCatalog.Get(DockLaunchAnimationKind.None).DisplayName == "None", "None must be registered.");

foreach (var (speed, intensity) in new[] { (0.5, 0.5), (2.0, 1.5), (1.0, 1.0) })
{
    var spec = DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec { Speed = speed, Intensity = intensity });
    Require(spec.Speed == speed && spec.Intensity == intensity, "In-range spec values must survive normalization.");
}
var normalizedSpec = DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec
    { Kind = (DockLaunchAnimationKind)99, Speed = 99, Intensity = -3, ColorHex = "red" });
Require(normalizedSpec.Kind == DockLaunchAnimationKind.SpringBounce && normalizedSpec.Speed == 2.0 && normalizedSpec.Intensity == 0.5
    && normalizedSpec.ColorHex == UserSettings.DefaultDockLaunchAnimationColor,
    "Normalization must clamp speed/intensity and replace bad kind/color with defaults.");
var nanSpec = DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec { Speed = double.NaN, Intensity = double.PositiveInfinity });
Require(nanSpec.Speed == 1.0 && nanSpec.Intensity == 1.0, "Non-finite spec values must normalize to defaults.");
Require((int)DockLaunchAnimationKind.SpringBounce == 0 && (int)DockLaunchAnimationKind.None == 11
    && (int)DockLaunchAnimationKind.AuroraLiquidMorph == 12 && (int)DockLaunchAnimationKind.AuroraDissolve == 13
    && Enum.GetValues<DockLaunchAnimationKind>().Length == 14, "Launch animation enum values must stay stable 0..13.");
foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
{
    var fromSettings = DockLaunchAnimationSpec.From(new UserSettings
    {
        DockLaunchAnimation = kind, DockLaunchAnimationSpeed = 1.25, DockLaunchAnimationIntensity = 1.25,
        DockLaunchAnimationColor = "#aabbcc",
        DockAuroraColorMode = DockAuroraColorMode.SystemAccent, DockAuroraBrightness = 1.15,
        DockAuroraGlowHeight = 92, DockAuroraColorMovement = DockAuroraColorMovement.Breathing,
        DockAuroraCustomColor1 = "#112233", DockAuroraCustomColor2 = "#445566", DockAuroraCustomColor3 = "#778899",
        DockAuroraMorphIntensity = 1.3
    });
    Require(fromSettings.Kind == kind && fromSettings.Speed == 1.25 && fromSettings.Intensity == 1.25
        && fromSettings.ColorHex == "#AABBCC" && fromSettings.Color == new DockLaunchRgba(255, 170, 187, 204)
        && fromSettings.AuroraColorMode == DockAuroraColorMode.SystemAccent
        && fromSettings.AuroraBrightness == 1.15 && fromSettings.AuroraGlowHeight == 92
        && fromSettings.AuroraColorMovement == DockAuroraColorMovement.Breathing
        && fromSettings.AuroraCustomColor1Hex == "#112233" && fromSettings.AuroraCustomColor2Hex == "#445566"
        && fromSettings.AuroraCustomColor3Hex == "#778899" && fromSettings.AuroraMorphIntensity == 1.3,
        $"Spec.From must round-trip {kind} settings including shared Aurora fields.");
}
var normalizedAuroraSpec = DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec
{
    Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
    AuroraColorMode = (DockAuroraColorMode)99,
    AuroraColorMovement = (DockAuroraColorMovement)99,
    AuroraBrightness = 99, AuroraGlowHeight = -5, AuroraMorphIntensity = double.NaN,
    AuroraCustomColor1Hex = "bad", AuroraCustomColor2Hex = null!, AuroraCustomColor3Hex = "#aabbcc"
});
Require(normalizedAuroraSpec.AuroraColorMode == DockAuroraColorMode.Rgb
    && normalizedAuroraSpec.AuroraColorMovement == DockAuroraColorMovement.Flowing
    && normalizedAuroraSpec.AuroraBrightness == UserSettings.MaximumDockAuroraBrightness
    && normalizedAuroraSpec.AuroraGlowHeight == UserSettings.MinimumDockAuroraGlowHeight
    && normalizedAuroraSpec.AuroraMorphIntensity == UserSettings.DefaultDockAuroraMorphIntensity
    && normalizedAuroraSpec.AuroraCustomColor1Hex == UserSettings.DefaultDockAuroraCustomColor1
    && normalizedAuroraSpec.AuroraCustomColor2Hex == UserSettings.DefaultDockAuroraCustomColor2
    && normalizedAuroraSpec.AuroraCustomColor3Hex == "#AABBCC"
    && normalizedAuroraSpec.IsAurora && !normalizedAuroraSpec.IsNone,
    $"Aurora spec normalization must clamp ranges and replace invalid enums/colors (got {normalizedAuroraSpec.AuroraColorMode}/{normalizedAuroraSpec.AuroraColorMovement}/{normalizedAuroraSpec.AuroraBrightness}/{normalizedAuroraSpec.AuroraGlowHeight}/{normalizedAuroraSpec.AuroraMorphIntensity}/{normalizedAuroraSpec.AuroraCustomColor1Hex}/{normalizedAuroraSpec.AuroraCustomColor2Hex}/{normalizedAuroraSpec.AuroraCustomColor3Hex}).");
Require(DockLaunchAnimationSpec.Default.IsAurora == false
    && !DockLaunchAnimationCatalog.Get(DockLaunchAnimationKind.AuroraLiquidMorph).SupportsColor
    && DockLaunchAnimationCatalog.Get(DockLaunchAnimationKind.AuroraDissolve).SupportsAuroraLighting,
    "Aurora metadata must use shared Aurora controls rather than the generic effect color.");
Require(DockLaunchAnimationSpec.Normalize(new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.None }).IsNone,
    "None spec must report IsNone (strict no-op).");

foreach (var baseSize in new[] { 32.0, 40.0, 64.0 })
{
    foreach (var intensity in new[] { 0.5, 1.0, 1.5 })
    {
        Require(DockLaunchAnimationBounds.FitsHeadroom(baseSize, intensity),
            $"Lift {baseSize}/{intensity} must stay in the 34 DIP headroom at 2.25x.");
        Require(DockLaunchAnimationBounds.LiftDip(baseSize, intensity) <= DockLaunchAnimationBounds.MaximumLiftDip,
            "Lift must be absolutely capped at 10 base DIP.");
        Require(DockLaunchAnimationBounds.MagnifiedLiftDip(baseSize, intensity) <= 22.5 + 1e-9,
            "Magnified lift must never exceed 22.5 DIP.");
        Require(DockLaunchAnimationBounds.ScaleExcess(0.10, intensity) <= DockLaunchAnimationBounds.MaximumScaleExcess
            && DockLaunchAnimationBounds.RippleRadiusDip(baseSize, intensity) <= DockLaunchAnimationBounds.MaximumRippleRadiusDip
            && DockLaunchAnimationBounds.ParticleTravelDip(baseSize, intensity) <= DockLaunchAnimationBounds.MaximumParticleTravelDip,
            "Effect amplitudes must stay capped at max intensity.");
    }
}
Require(DockLaunchAnimationBounds.NormalizeBaseSize(double.NaN) == 40 && DockLaunchAnimationBounds.NormalizeBaseSize(10) == 32
    && DockLaunchAnimationBounds.NormalizeBaseSize(500) == 64, "Base sizes must normalize into 32..64 with a 40 fallback.");

Require(DockLaunchAnimationBounds.LoadingTimeout(new DockLaunchAnimationSpec { Speed = 0.5 }) == TimeSpan.FromSeconds(12)
    && DockLaunchAnimationBounds.LoadingTimeout(new DockLaunchAnimationSpec { Speed = 1 }) == TimeSpan.FromSeconds(12)
    && DockLaunchAnimationBounds.LoadingTimeout(new DockLaunchAnimationSpec { Speed = 2 }) == TimeSpan.FromSeconds(6),
    "Loading timeout must be bounded 6..12 s, scaled by speed.");
// Finite nominal durations must fit the Dock's 2.4 s terminal-feedback clear even at speed 0.5
// (the WPF definitions now cap every finite kind at 1.20 s nominal; loading/preview unchanged).
Require(new DockLaunchAnimationSpec { Speed = 0.5 }.Duration(TimeSpan.FromSeconds(1.2)) == TimeSpan.FromSeconds(2.4),
    "A 1.20 s nominal finite animation must finish within 2.4 s at minimum speed.");
var preview = DockLaunchAnimationBounds.PreviewDuration(new DockLaunchAnimationSpec { Speed = 1 });
Require(preview >= TimeSpan.FromSeconds(2.5) && preview <= TimeSpan.FromSeconds(3),
    "Preview duration at speed 1 must be ~2.5-3 s.");
Require(DockLaunchAnimationBounds.PreviewDuration(new DockLaunchAnimationSpec { Speed = 2 })
        < DockLaunchAnimationBounds.PreviewDuration(new DockLaunchAnimationSpec { Speed = 0.5 }),
    "Faster speed must shorten the preview.");

var (springFrames, springOvershoot) = DockLaunchAnimationBounds.SimulateSpringSettle();
Require(springFrames > 0 && springFrames < 600, "Spring simulation must settle within bounded frames.");
Require(double.IsFinite(springOvershoot) && springOvershoot < 0.5, "Spring overshoot must be bounded.");
var (popFrames, popOvershoot) = DockLaunchAnimationBounds.SimulateSpringSettle(new DockSpringSettings { Stiffness = 180, Damping = 4 });
Require(popFrames > 0 && popFrames < 600 && popOvershoot > 0.05 && popOvershoot < 0.6,
    "Elastic-style spring must overshoot observably but boundedly and settle.");

foreach (var terminal in new[] { CaseLaunchState.Requested, CaseLaunchState.Failed, CaseLaunchState.Demo, CaseLaunchState.Cancelled, CaseLaunchState.Suppressed })
{
    Require(DockLaunchAnimationBounds.IsTerminal(terminal), $"{terminal} must be terminal.");
    Require(DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.EnergyCharge, terminal)
        && DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.ProgressOrbit, terminal),
        "Loading-dependent kinds must stop immediately on terminal states.");
    Require(!DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.SpringBounce, terminal),
        "Finite kinds may settle on terminal states.");
}
Require(!DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.AuroraLiquidMorph, CaseLaunchState.Requested)
    && !DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.AuroraDissolve, CaseLaunchState.Requested),
    "Aurora must keep flowing after Windows accepts the launch until the game window is visible.");
foreach (var stop in new[] { CaseLaunchState.Failed, CaseLaunchState.Cancelled, CaseLaunchState.Demo, CaseLaunchState.Suppressed })
    Require(DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.AuroraLiquidMorph, stop)
        && DockLaunchAnimationBounds.ShouldStopImmediately(DockLaunchAnimationKind.AuroraDissolve, stop),
        $"Aurora must stop immediately on {stop}.");
foreach (var kind in new[] { DockLaunchAnimationKind.AuroraLiquidMorph, DockLaunchAnimationKind.AuroraDissolve })
    Require(DockLaunchAnimationBounds.LayersForKind(kind).Count == 0,
        "Aurora must not add per-icon overlay children; its transition is scene-level.");
Require(!DockLaunchAnimationBounds.IsTerminal(CaseLaunchState.Launching) && !DockLaunchAnimationBounds.IsTerminal(CaseLaunchState.None),
    "Launching/None must not be terminal.");
foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
    Require(DockLaunchAnimationBounds.ShouldStopImmediately(kind, CaseLaunchState.None),
        $"None state must stop {kind} immediately.");

// Window-envelope sweep at peak magnification: top 34 DIP headroom, Connected bottom <= 8 DIP,
// sides <= 2 base DIP beyond the stage, for every size/intensity. Content scaling uses a
// bottom-center origin, so scaled content can only extend upward, never below the baseline.
foreach (var baseSize in new[] { 32.0, 40.0, 64.0 })
{
    foreach (var intensity in new[] { 0.5, 1.0, 1.5 })
    {
        var label = $"base {baseSize}, intensity {intensity}";
        // Behind-layer halos: path diameter base+2; per-side extent incl. stroke must be <= 2 base DIP.
        foreach (var (haloName, extent) in new[]
        {
            ("Ripple", DockLaunchAnimationBounds.CenteredExtentBeyondStageDip(baseSize,
                DockLaunchAnimationBounds.RippleDiameterDip(baseSize, intensity), 2)),
            ("Spotlight", DockLaunchAnimationBounds.CenteredExtentBeyondStageDip(baseSize,
                DockLaunchAnimationBounds.SpotlightRingDiameterDip(baseSize, intensity), 2)),
            ("ProgressOrbit", DockLaunchAnimationBounds.CenteredExtentBeyondStageDip(baseSize,
                DockLaunchAnimationBounds.OrbitDiameterDip(baseSize, intensity), 1.5))
        })
        {
            Require(extent <= DockLaunchAnimationBounds.MaximumExtentBeyondStageDip,
                $"{haloName} behind-layer halo incl. stroke must extend <= 2 base DIP ({label}).");
            Require(DockLaunchAnimationBounds.WithinWindowEnvelope(extent, extent, extent),
                $"{haloName} behind-layer halo must fit the peak-magnification window envelope ({label}).");
        }
        Require(DockLaunchAnimationBounds.GlowWidthDip(baseSize, intensity) <= baseSize
            && DockLaunchAnimationBounds.GlowHeightDip(DockLaunchAnimationBounds.GlowWidthDip(baseSize, intensity)) <= baseSize,
            $"Glow must fit inside the stage horizontally ({label}).");
        Require(DockLaunchAnimationBounds.WithinWindowEnvelope(
                -1, DockLaunchAnimationBounds.GlowBottomBeyondStageDip, -1),
            $"Glow bottom peek (2 base DIP) must fit the 8 DIP Connected padding at peak ({label}).");
        Require(DockLaunchAnimationBounds.WithinWindowEnvelope(0, 0, DockLaunchAnimationBounds.ShimmerExtentBeyondStageDip),
            $"Clipped shimmer must never escape the stage ({label}).");

        var travel = DockLaunchAnimationBounds.ParticleTravelDip(baseSize, intensity);
        Require(baseSize / 2 - 2 - travel >= 0 && baseSize / 2 - 2 + travel + 4 <= baseSize,
            $"Ignition particles must stay on-stage horizontally ({label}).");
        Require(travel <= baseSize, $"Ignition particles must stay on-stage vertically ({label}).");

        var lift = DockLaunchAnimationBounds.LiftDip(baseSize, intensity);
        var contentCases = new[]
        {
            ("Pulse", DockLaunchAnimationBounds.ScaleExcess(0.10, intensity), 0.0),
            ("LiftAndGlow", DockLaunchAnimationBounds.ScaleExcess(0.04, intensity), lift * 0.6),
            ("Ignition", DockLaunchAnimationBounds.ScaleExcess(0.10, intensity), 0.0),
            ("Spotlight", DockLaunchAnimationBounds.ScaleExcess(0.06, intensity), 0.0),
            ("SpringBounce", 0.0, lift),
            ("GhostTrail", 0.0, lift)
        };
        foreach (var (name, excess, caseLift) in contentCases)
            Require(DockLaunchAnimationBounds.ContentTopExtentMagnifiedDip(baseSize, excess, caseLift)
                    <= DockLaunchAnimationBounds.HeadroomDip,
                $"{name} content top must stay within the 34 DIP headroom ({label}).");
        var elasticPeakExcess = DockLaunchAnimationBounds.ScaleExcess(0.18, intensity) * popOvershoot;
        Require(DockLaunchAnimationBounds.ContentTopExtentMagnifiedDip(baseSize, elasticPeakExcess, 0)
                <= DockLaunchAnimationBounds.HeadroomDip,
            $"ElasticPop overshoot must stay within the headroom ({label}).");

        var ghostSize = DockLaunchAnimationBounds.GhostSizeDip(baseSize);
        var ghostInset = (baseSize - ghostSize) / 2;
        var ghostBottomBeyond = DockLaunchAnimationBounds.GhostStartOffsetDip(lift, 2) - ghostInset;
        var ghostTopBeyond = DockLaunchAnimationBounds.LiftDip(baseSize, intensity) * 0.4 - ghostInset;
        Require(DockLaunchAnimationBounds.WithinWindowEnvelope(ghostTopBeyond, ghostBottomBeyond, ghostSize / 2 - baseSize / 2),
            $"Ghost trail extents must fit the window envelope ({label}).");
        Require(DockLaunchAnimationBounds.WithinWindowEnvelope(0, ghostBottomBeyond, 0),
            $"Ghost bottom must stay within the 8 DIP Connected padding at peak ({label}).");
    }
}

// Layer assignment (pure mirror of the WPF definitions' behind/front choices; the WPF layering
// itself is Windows-only): Ripple/LiftAndGlow/Spotlight/GhostTrail behind-only, ProgressOrbit
// ring behind + dot front, everything else front-only.
foreach (var kind in new[]
{
    DockLaunchAnimationKind.Ripple, DockLaunchAnimationKind.LiftAndGlow,
    DockLaunchAnimationKind.Spotlight, DockLaunchAnimationKind.GhostTrail
})
    Require(DockLaunchAnimationBounds.LayersForKind(kind).SetEquals([DockLaunchOverlayLayer.Behind]),
        $"{kind} must draw only in the behind layer.");
Require(DockLaunchAnimationBounds.LayersForKind(DockLaunchAnimationKind.ProgressOrbit)
        .SetEquals([DockLaunchOverlayLayer.Behind, DockLaunchOverlayLayer.Front]),
    "ProgressOrbit must draw its ring behind and its orbiting dot in front.");
foreach (var kind in new[]
{
    DockLaunchAnimationKind.SpringBounce, DockLaunchAnimationKind.Pulse, DockLaunchAnimationKind.EnergyCharge,
    DockLaunchAnimationKind.Ignition, DockLaunchAnimationKind.ElasticPop, DockLaunchAnimationKind.Shimmer,
    DockLaunchAnimationKind.None
})
    Require(DockLaunchAnimationBounds.LayersForKind(kind).SetEquals([DockLaunchOverlayLayer.Front]),
        $"{kind} must draw only in the front layer (or not at all).");

// Spotlight tracker: ref-counted dimming, overlap, exact restore (pure; host bookkeeping without WPF).
var tracker = new DockLaunchSpotlightTracker();
Require(!tracker.IsDimmed && tracker.CurrentKey is null && tracker.Count == 0, "Tracker must start at rest.");
var firstDim = tracker.Add("game-a");
Require(firstDim is { Changed: true, Dimmed: true, Key: "game-a" } && tracker.IsDimmed, "First spotlight must dim for its key.");
var overlap = tracker.Add("game-b");
Require(!overlap.Changed && tracker.Count == 2 && tracker.CurrentKey == "game-a",
    "An overlapping spotlight must not re-dim or switch the highlight.");
Require(tracker.Add("game-a") is { Changed: false } && tracker.Count == 2, "Duplicate adds must be ignored.");
var removeB = tracker.Remove("game-b");
Require(!removeB.Changed && tracker.IsDimmed && tracker.CurrentKey == "game-a",
    "Removing a non-highlighted spotlight must keep the scene dimmed.");
Require(tracker.Remove("game-b") is { Changed: false } && tracker.Count == 1, "Removing an absent key must be a no-op.");
var restore = tracker.Remove("game-a");
Require(restore is { Changed: true, Dimmed: false, Key: null } && !tracker.IsDimmed,
    "Removing the last spotlight must restore exactly once.");
Require(tracker.Clear() is { Changed: false }, "Clear at rest must not emit a restore.");
tracker.Add("game-a");
tracker.Add("game-b");
var switched = tracker.Remove("game-a");
Require(switched is { Changed: true, Dimmed: true, Key: "game-b" } && tracker.CurrentKey == "game-b",
    "Removing the highlighted key must switch the highlight to the next key.");
var cleared = tracker.Clear();
Require(cleared is { Changed: true, Dimmed: false, Key: null } && tracker.Count == 0 && !tracker.IsDimmed,
    "Clear (CancelAll path) must restore exactly once and empty the tracker.");
Require(tracker.Clear() is { Changed: false }, "A second Clear must be a no-op.");

// Shared Aurora timing, ignition physics, palette, placement, Liquid Morph math and fallback.
var auroraSpec = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph, Speed = 1 };
var liquidPhases = AuroraLaunchMath.Phases(auroraSpec, DockLaunchAnimationKind.AuroraLiquidMorph);
Require(liquidPhases.Ignition >= TimeSpan.FromMilliseconds(250) && liquidPhases.Ignition <= TimeSpan.FromMilliseconds(350),
    "Aurora ignition nominal duration must be 250-350 ms.");
Require(liquidPhases.Transition >= TimeSpan.FromMilliseconds(500) && liquidPhases.Transition <= TimeSpan.FromMilliseconds(900),
    "Liquid Morph transition nominal duration must be 500-900 ms.");
Require(liquidPhases.Emergence >= TimeSpan.FromMilliseconds(500) && liquidPhases.Emergence <= TimeSpan.FromMilliseconds(800),
    "Aurora emergence nominal duration must be 500-800 ms.");
Require(liquidPhases.CompletionFade >= TimeSpan.FromMilliseconds(400) && liquidPhases.CompletionFade <= TimeSpan.FromMilliseconds(600),
    "Aurora completion fade nominal duration must be 400-600 ms.");
Require(liquidPhases.EmergenceDelay < liquidPhases.TransitionDelay + liquidPhases.Transition,
    "Aurora emergence must overlap the dock transition instead of sequencing after it.");
var dissolvePhases = AuroraLaunchMath.Phases(auroraSpec with { Kind = DockLaunchAnimationKind.AuroraDissolve }, DockLaunchAnimationKind.AuroraDissolve);
Require(dissolvePhases.Transition >= TimeSpan.FromMilliseconds(400) && dissolvePhases.Transition <= TimeSpan.FromMilliseconds(600),
    "Dissolve transition nominal duration must be 400-600 ms.");
Require(dissolvePhases.EmergenceDelay < dissolvePhases.TransitionDelay + dissolvePhases.Transition,
    "Dissolve aurora emergence must overlap the downward fade.");
Require(liquidPhases.Transition > dissolvePhases.Transition,
    "Liquid Morph must be a distinct, longer morph than the lightweight Dissolve.");
var fastAurora = AuroraLaunchMath.Phases(auroraSpec with { Speed = 2 }, DockLaunchAnimationKind.AuroraLiquidMorph);
var slowAurora = AuroraLaunchMath.Phases(auroraSpec with { Speed = 0.5 }, DockLaunchAnimationKind.AuroraLiquidMorph);
Require(fastAurora.Transition < liquidPhases.Transition && slowAurora.Transition > liquidPhases.Transition,
    "Aurora animation speed must scale phase durations.");
var auroraPreview = DockLaunchAnimationBounds.PreviewDuration(auroraSpec);
Require(auroraPreview > liquidPhases.PreviewTotal && auroraPreview <= TimeSpan.FromSeconds(6),
    "Aurora preview deadline must cover ignition, transition, emergence, hold and fade.");
Require(DockLaunchAnimationBounds.PreviewDuration(auroraSpec with { Speed = 2 }) < auroraPreview,
    "Faster Aurora preview must finish sooner.");
Require(AuroraLaunchMath.LiveDeadline(auroraSpec, DockLaunchAnimationKind.AuroraLiquidMorph) > AuroraLaunchMath.MaximumWindowWait,
    "Live Aurora deadline must cover the bounded game-window wait plus completion fade.");

var (ignitionFrames, ignitionPeak, ignitionSettle) = AuroraIgnition.Simulate();
Require(ignitionFrames > 0 && ignitionPeak < -3 && ignitionPeak > -12,
    "Shared Aurora ignition spring must jump upward once within the bounded headroom.");
Require(ignitionSettle > 0.15 && ignitionSettle <= 0.35,
    "Aurora ignition spring must settle within the 250-350 ms ignition phase.");
Require(AuroraIgnition.CompressExcess(1.5) > AuroraIgnition.CompressExcess(0.5)
    && AuroraIgnition.LiftDip(64, 1) <= 9,
    "Ignition compression/lift must respect intensity and absolute bounds.");
Throws<ArgumentOutOfRangeException>(() => new DockSpring(0, AuroraIgnition.SpringSettings, double.NaN),
    "Non-finite spring initial velocity must be rejected.");

var rgbPalette = AuroraPaletteResolver.Resolve(new DockLaunchAnimationSpec { AuroraColorMode = DockAuroraColorMode.Rgb });
Require(rgbPalette.Count == 5 && rgbPalette.Select(color => color.ToHex()).Distinct().Count() == 5,
    "RGB mode must provide five soft overlapping RGB-family colors.");
var iconPalette = AuroraPaletteResolver.Resolve(
    new DockLaunchAnimationSpec { AuroraColorMode = DockAuroraColorMode.GameIconColors },
    new DockLaunchRgba(255, 0x38, 0x4F, 0x63));
Require(iconPalette.Count == 4 && iconPalette.All(color => color.Alpha == 255)
    && iconPalette.Select(color => color.ToHex()).Distinct().Count() == 4,
    "Game Icon Colors mode must derive vivid hue variants from the selected game tint.");
var accentPalette = AuroraPaletteResolver.Resolve(
    new DockLaunchAnimationSpec { AuroraColorMode = DockAuroraColorMode.SystemAccent },
    systemAccent: new DockLaunchRgba(255, 0x10, 0x80, 0xE0));
Require(accentPalette.Count == 4 && accentPalette.Any(color => color.ToHex() == "#1080E0"
        || color.ToHex() != iconPalette[0].ToHex()),
    "System Accent mode must derive variants from the supplied system accent.");
var customSpec = new DockLaunchAnimationSpec
{
    AuroraColorMode = DockAuroraColorMode.CustomColors,
    AuroraCustomColor1Hex = "#112233", AuroraCustomColor2Hex = "#445566", AuroraCustomColor3Hex = "#778899"
};
var customPalette = AuroraPaletteResolver.Resolve(customSpec);
Require(customPalette.Count == 3 && customPalette[0].ToHex() == "#112233"
    && customPalette[1].ToHex() == "#445566" && customPalette[2].ToHex() == "#778899",
    "Custom Colors mode must use the three persisted colors.");
Require(AuroraPaletteResolver.Resolve(new DockLaunchAnimationSpec
        { AuroraColorMode = DockAuroraColorMode.CustomColors, AuroraCustomColor1Hex = "bad" }).Count == 3,
    "Invalid stored custom colors must normalize to the safe palette.");

var bottomPlacement = AuroraGlowPlacement.Calculate(
    0, 0, 1920, 1080, 0, 0, 1920, 1040, 1.5, 80, 0.25);
Require(bottomPlacement.Edge == AuroraGlowEdge.Bottom
    && Near(bottomPlacement.Rect.Left, 0) && Near(bottomPlacement.Rect.Width, 1920)
    && Near(bottomPlacement.Rect.Height, 120) && Near(bottomPlacement.Rect.Bottom, 1040)
    && Near(bottomPlacement.OriginFraction, 0.25) && Near(bottomPlacement.DpiScale, 1.5)
    && Near(bottomPlacement.EffectiveDpiScale, 1.5),
    "Bottom-taskbar placement must sit above the work-area edge with DPI-scaled glow height and carry the target-monitor DPI scale.");
var negativePlacement = AuroraGlowPlacement.Calculate(
    -1920, -100, 0, 980, -1920, -100, 0, 940, 1.0, 80, 0.5);
Require(negativePlacement.Edge == AuroraGlowEdge.Bottom && Near(negativePlacement.Rect.Left, -1920)
    && Near(negativePlacement.Rect.Bottom, 940),
    "Negative monitor origins must place the ambient band on the correct monitor.");
var topPlacement = AuroraGlowPlacement.Calculate(0, 0, 1920, 1080, 0, 40, 1920, 1080, 1.0, 80, 0.5);
Require(topPlacement.Edge == AuroraGlowEdge.Top && Near(topPlacement.Rect.Top, 40) && Near(topPlacement.Rect.Height, 80),
    "Top-taskbar placement must stay adjacent to the taskbar edge.");
var leftPlacement = AuroraGlowPlacement.Calculate(0, 0, 1920, 1080, 60, 0, 1920, 1080, 1.0, 80, 0.5);
Require(leftPlacement.Edge == AuroraGlowEdge.Left && Near(leftPlacement.Rect.Width, 80) && Near(leftPlacement.Rect.Left, 60),
    "Left-taskbar placement must use a side band in the work area.");
var rightPlacement = AuroraGlowPlacement.Calculate(0, 0, 1920, 1080, 0, 0, 1860, 1080, 1.0, 80, 0.5);
Require(rightPlacement.Edge == AuroraGlowEdge.Right && Near(rightPlacement.Rect.Right, 1860) && Near(rightPlacement.Rect.Width, 80),
    "Right-taskbar placement must sit adjacent to the right taskbar.");
var autoHidePlacement = AuroraGlowPlacement.Calculate(0, 0, 1920, 1080, 0, 0, 1920, 1080, 1.0, 80, 0.5);
Require(autoHidePlacement.Edge == AuroraGlowEdge.Bottom && Near(autoHidePlacement.Rect.Bottom, 1080),
    "Auto-hide/no-inset work areas must fall back to the bottom edge.");

Require(AuroraMorphMath.MeltScaleX(1.5) > AuroraMorphMath.MeltScaleX(0.5)
    && AuroraMorphMath.MeltScaleY(1.5) < AuroraMorphMath.MeltScaleY(0.5)
    && Math.Abs(AuroraMorphMath.MeltSkewDegrees(1.5)) > Math.Abs(AuroraMorphMath.MeltSkewDegrees(0.5))
    && AuroraMorphMath.MeltTranslateDip(160, 1.5) > AuroraMorphMath.MeltTranslateDip(160, 0.5),
    "Morph intensity must increase deformation within bounded targets.");
foreach (var intensity in new[] { 0.5, 1.0, 1.5 })
{
    Require(AuroraMorphMath.MeltScaleX(intensity) is >= 1.08 and <= 1.24
        && AuroraMorphMath.MeltScaleY(intensity) is >= 0.30 and <= 0.56
        && Math.Abs(AuroraMorphMath.MeltSkewDegrees(intensity)) <= 8
        && AuroraMorphMath.MeltTranslateDip(160, intensity) <= 28
        && AuroraMorphMath.DissolveTranslateDip(160) <= 22,
        $"Morph/Dissolve deformation must stay subtle at intensity {intensity}.");
}
foreach (var count in new[] { 1, 4, 6, 20 })
{
    var blobs = AuroraMorphMath.LiquidBlobs(count);
    Require(blobs.Count == Math.Clamp(count, 3, 9)
        && blobs.All(blob => blob.CenterXFraction is >= 0 and <= 1 && blob.DelayFraction is >= 0 and <= 1),
        "Liquid blob layout must be deterministic and bounded.");
}
Require(AuroraLaunchMath.EffectiveKind(DockLaunchAnimationKind.AuroraLiquidMorph, true) == DockLaunchAnimationKind.AuroraLiquidMorph
    && AuroraLaunchMath.EffectiveKind(DockLaunchAnimationKind.AuroraLiquidMorph, false) == DockLaunchAnimationKind.AuroraDissolve
    && AuroraLaunchMath.EffectiveKind(DockLaunchAnimationKind.AuroraDissolve, true) == DockLaunchAnimationKind.AuroraDissolve,
    "Liquid Morph may fall back to Dissolve only when GPU rendering is unavailable.");
Require(AuroraLaunchMath.SupportsLiquidMorphTier(2) && !AuroraLaunchMath.SupportsLiquidMorphTier(1)
    && !AuroraLaunchMath.SupportsLiquidMorphTier(0),
    "Only full WPF hardware acceleration should claim reliable Liquid Morph rendering.");

Require(GameWindowDetection.IsCandidate(true, false, false, "UnityWndClass")
    && !GameWindowDetection.IsCandidate(false, false, false, "UnityWndClass")
    && !GameWindowDetection.IsCandidate(true, false, true, "UnityWndClass")
    && !GameWindowDetection.IsCandidate(true, true, false, "UnityWndClass")
    && !GameWindowDetection.IsCandidate(true, false, false, "Shell_TrayWnd")
    && !GameWindowDetection.IsCandidate(true, false, false, "GameShelfAurora"),
    "Only fullscreen application windows can end Aurora early.");
var baselineFingerprint = new GameWindowFingerprint(4242, 0, 0, 1920, 1080);
Require(!GameWindowDetection.IsNewFromBaseline(baselineFingerprint, baselineFingerprint)
    && GameWindowDetection.IsNewFromBaseline(null, baselineFingerprint)
    && GameWindowDetection.IsNewFromBaseline(baselineFingerprint, baselineFingerprint with { ProcessId = 7777 })
    && GameWindowDetection.IsNewFromBaseline(baselineFingerprint, baselineFingerprint with { Left = 1920 })
    && GameWindowDetection.IsNewFromBaseline(baselineFingerprint, baselineFingerprint with { Width = 1280 }),
    "A baseline handle counts as new when its process or rounded bounds differ (HWND reuse), and identical otherwise.");

Console.WriteLine($"Dock smoke checks passed: {checks} assertions.");

void Require(bool condition, string message)
{
    checks++;
    if (!condition) throw new Exception($"FAILED: {message}");
}

static void Throws<T>(Action action, string message) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }
    catch (Exception exception)
    {
        throw new Exception($"FAILED: {message} (threw {exception.GetType().Name} instead of {typeof(T).Name}).");
    }

    throw new Exception($"FAILED: {message} (no exception).");
}

static bool Near(double actual, double expected, double tolerance = 1e-9) =>
    Math.Abs(actual - expected) <= tolerance;
