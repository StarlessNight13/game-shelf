using GameShelf.App.Presentation;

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
