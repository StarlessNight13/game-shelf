using GameShelf.App.Presentation.LiquidDock;
using GameShelf.Core.Settings;

// Pure numeric Liquid Dock checks. Source-linked into this net10.0 project so the coupled
// wave field, geometry and stable layout/input targets run without WPF or a desktop session.
var checks = 0;

var metrics = LiquidDockMetrics.Default;
Require(metrics.IconSize == 40 && metrics.StageWidth == 1040 && metrics.StageHeight == 280
    && Near(metrics.Scale, 1) && Near(metrics.CenterX, 520),
    "Liquid Dock defaults must use the 1040x280 reference stage at a 40 DIP icon.");
// Responsive covers consume a fixed viewport budget while hover redistributes it.
var responsive = metrics with { StageWidth = 1600, BleedColumnWidth = 100, FloatingCornerRadius = 20 };
foreach (var edge in new[] { 0.0, 1.0 })
{
    var idle = LiquidDockLayout.ComputeAccordion(16, -1, edge, responsive);
    foreach (var focus in new[] { 0, 7, 15 })
    {
        var accordionRow = LiquidDockLayout.ComputeAccordion(16, focus, edge, responsive);
        Require(Near(accordionRow.Slots.Sum(slot => slot.Width), idle.Slots.Sum(slot => slot.Width)),
            "Hover must redistribute the existing width without pushing the row out of view.");
        Require(accordionRow.Slots[focus].Width > idle.Slots[focus].Width * 2
            && accordionRow.Slots[focus < 8 ? 15 : 0].Width < idle.Slots[0].Width,
            "The hovered cover must grow while the opposite side shrinks, including end covers.");
    }
}
var clickableEdge = LiquidDockGeometry.BuildShape(responsive, 1, 800, new LiquidDockWaveField(1));
Require(clickableEdge.TopPoints.All(point => point.Y <= responsive.StageHeight - 50),
    "Edge-connected cover ends must retain useful clickable height.");
CheckHoverStyles();
Throws<ArgumentOutOfRangeException>(() => (responsive with { FloatingCornerRadius = double.NaN }).Validate(),
    "Non-finite floating corner radius must be rejected.");

var scaledMetrics = LiquidDockMetrics.ForIconSize(60);
Require(Near(scaledMetrics.Scale, 1.5) && Near(scaledMetrics.StageWidth, 1560) && Near(scaledMetrics.StageHeight, 420),
    "ForIconSize must scale the reference stage uniformly with the icon size.");
Throws<ArgumentOutOfRangeException>(() => LiquidDockMetrics.ForIconSize(double.NaN), "NaN icon size must be rejected.");
Throws<ArgumentOutOfRangeException>(() => LiquidDockMetrics.ForIconSize(0), "Zero icon size must be rejected.");
Throws<ArgumentOutOfRangeException>(() => (metrics with { StageWidth = double.PositiveInfinity }).Validate(),
    "Infinite stage width must be rejected.");
Throws<ArgumentOutOfRangeException>(() => new LiquidDockWaveField(0), "Zero wave scale must be rejected.");

Require(LiquidDockGeometry.DropletProfile(0) == 1
    && Near(LiquidDockGeometry.DropletProfile(1), 0, 1e-12)
    && Near(LiquidDockGeometry.PinFactor(1), 0) && LiquidDockGeometry.PinFactor(0) == 1
    && LiquidDockGeometry.DropletProfile(double.NaN) == 0 && LiquidDockGeometry.PinFactor(double.NaN) == 0,
    "Droplet profile and edge pin masks must match the reference endpoints and handle non-finite inputs.");
Require(Near(LiquidDockGeometry.PeakHeight(metrics), 21)
    && Near(LiquidDockGeometry.Sigma(metrics), 108)
    && Near(LiquidDockGeometry.EdgeHeight(metrics), 78),
    "Liquid Bleed peak, sigma and edge height must match 21, 108 and 78.");
Require(LiquidDockPhysics.WaveNodeCount == 128 && LiquidDockPhysics.WaveSubsteps == 2
    && LiquidDockPhysics.AttractK == 148 && LiquidDockPhysics.TensionK == 520 && LiquidDockPhysics.DampingK == 18.5
    && LiquidDockGeometry.TopPointCount == 128 && LiquidDockGeometry.BottomPointCount == 40,
    "The numeric port must retain the 128-node, 2-substep, 148/520/18.5 constants and 128/40 morph sampling.");

var restWave = new LiquidDockWaveField();
var floatingShape = LiquidDockGeometry.BuildShape(metrics, 0, 296, restWave);
Require(floatingShape.TopPoints.Count == 128 && floatingShape.BottomPoints.Count == 40,
    "Shapes must expose matched 128 top and 40 bottom samples.");
Require(Near(floatingShape.FloatingHalfWidth, 302) && Near(floatingShape.DropHalfWidth, 444)
    && Near(floatingShape.ActiveHalfWidth, 302) && Near(floatingShape.DockBottomY, 254)
    && Near(floatingShape.FloatingShapeTopY, 180) && Near(floatingShape.FloatingShapeBottomY, 254),
    "Floating Liquid Bleed geometry must use 74 height, 26 clearance and 6-DIP side padding.");
Require(Near(floatingShape.TopPoints[0].X, 218) && Near(floatingShape.TopPoints[0].Y, 217)
    && Near(floatingShape.TopPoints[64].Y, 180) && Near(floatingShape.TopPoints[127].X, 822)
    && Near(floatingShape.BottomPoints[0].X, 822) && Near(floatingShape.BottomPoints[20].Y, 254)
    && Near(floatingShape.BottomPoints[39].X, 218),
    "Floating top/bottom samples must form the wave-adapted rounded-cap dock.");
Require(floatingShape.TopPoints.All(IsFinitePoint) && floatingShape.BottomPoints.All(IsFinitePoint),
    "Floating shape points must be finite.");

var edgeShape = LiquidDockGeometry.BuildShape(metrics, 1, 296, restWave);
Require(Near(edgeShape.FloatingHalfWidth, 302) && Near(edgeShape.ActiveHalfWidth, 444)
    && Near(edgeShape.DockBottomY, 280) && Near(edgeShape.EdgeHeight, 78),
    "Edge-connected geometry must add 148-DIP flanks and use 78 height for liquid bleed.");
Require(Near(edgeShape.TopPoints[0].X, 76) && Near(edgeShape.TopPoints[0].Y, 280)
    && Near(edgeShape.TopPoints[127].X, 964) && Near(edgeShape.TopPoints[127].Y, 280)
    && Near(edgeShape.BottomPoints[0].X, 964) && Near(edgeShape.BottomPoints[0].Y, 280)
    && Near(edgeShape.BottomPoints[39].X, 76) && Near(edgeShape.BottomPoints[39].Y, 280)
    && edgeShape.TopPoints[64].Y < 280 && edgeShape.TopPoints[64].Y > 150,
    "Edge shape endpoints must sit on the stage bottom with the droplet top profile.");
Require(edgeShape.TopPoints.All(IsFinitePoint) && edgeShape.BottomPoints.All(IsFinitePoint),
    "Edge shape points must be finite.");

var midShape = LiquidDockGeometry.BuildShape(metrics, 0.5, 296, restWave);
Require(Near(midShape.TopPoints[0].X, 147) && Near(midShape.TopPoints[0].Y, 248.5)
    && Near(midShape.TopPoints[127].X, 893) && Near(midShape.BottomPoints[0].X, 893),
    "Top and bottom morph samples must interpolate continuously between anchors.");
Throws<ArgumentException>(() => LiquidDockGeometry.BuildShape(metrics, 1, 296, new LiquidDockWaveField(2)),
    "Mismatched wave scale must be rejected by geometry.");

var restLayout = LiquidDockLayout.ComputeStable(8, LiquidDockAnchor.EdgeConnected, metrics);
Require(restLayout.Slots.Count == 8 && Near(restLayout.TotalWidth, 592)
    && Near(restLayout.Left, 224) && Near(restLayout.Slots[0].CenterX, 261)
    && Near(restLayout.Slots[3].CenterX, 483),
    "Stable accordion layout must center eight 74-DIP bleed columns on the reference stage.");
var accordion = LiquidDockLayout.ComputeAccordion(8, 3, 1, metrics);
Require(Near(accordion.TotalWidth, 595.5) && Near(accordion.Slots[3].Width, 88)
    && Near(accordion.Slots[2].Width, 75) && Near(accordion.Slots[0].Width, 71.5),
    "Accordion targets must match the reference 88/75/71.5 bleed widths.");
for (var i = 1; i < accordion.Slots.Count; i++)
    Require(Near(accordion.Slots[i].Bounds.Left, accordion.Slots[i - 1].Bounds.Right),
        "Accordion target slots must stay contiguous without gaps or overlap.");
Require(Near(LiquidDockLayout.ColumnWidth(0, -1, 0, metrics), 80)
    && Near(LiquidDockLayout.ColumnWidth(0, -1, 1, metrics), 74),
    "Rest column widths must follow the Liquid Bleed anchor blend.");
var wideRest = LiquidDockLayout.ComputeStable(8, LiquidDockAnchor.EdgeConnected,
    LiquidDockMetrics.ForIconSize(80));
Require(Near(wideRest.TotalWidth, 1184) && Near(wideRest.Slots[0].Width, 148),
    "Accordion widths must scale with the configured icon size.");
Throws<ArgumentOutOfRangeException>(() => LiquidDockLayout.ComputeAccordion(3, 3, 1, metrics),
    "Out-of-range primary index must be rejected.");

var sim = new LiquidDockSimulation(8);
Require(sim.IsSettled && !sim.Step(TimeSpan.FromMilliseconds(16)) && sim.Count == 8,
    "A new simulation must start settled at rest.");
Require(sim.HitTest(483, 270) == 3, "Click hit testing must find the stable item column.");
Require(sim.HitTest(483, 10) == -1 && sim.HitTest(-100, 270) == -1,
    "Hit testing must reject points above or outside the dock.");
sim.UpdatePointer(483, 270);
Require(sim.PointerActive && sim.PrimaryIndex == 3, "Pointer over item 3 must select item 3.");
for (var frame = 0; frame < 30; frame++)
{
    sim.Step(TimeSpan.FromMilliseconds(16));
    var active = sim.Snapshot();
    Require(sim.PointerTargetAt(483, 270) == 3 && active.PrimaryIndex == 3
        && Near(active.Items[3].TargetWidth, 88) && Near(active.Items[2].TargetWidth, 75)
        && Near(active.Items[0].TargetWidth, 71.5),
        "Pointer target and accordion targets must stay stable while springs animate.");
}
var settleFrames = 0;
while (sim.Step(TimeSpan.FromMilliseconds(16)))
    if (++settleFrames > 2500) throw new Exception("FAILED: hover simulation did not settle.");
Require(sim.IsSettled, "Hover simulation must settle.");
var hovered = sim.Snapshot();
Require(hovered.Items[3].Hover > 0.999 && hovered.Items[2].Hover < 0.001
    && Near(hovered.Items[3].Width, 88, 0.01) && hovered.Items[0].Width < 71.6,
    "Settled hover must park the primary at 88 DIP and its neighbours at target widths.");
Require(hovered.Items[3].LocalWaveHeight > 1 && hovered.Items[3].WaveRatio > 0
    && hovered.Items[3].WaveRatio <= 1.2 && hovered.Shape.TopPoints.All(IsFinitePoint),
    "Active hover must lift the wave locally and keep morph points finite.");
Require(hovered.Items.All(item => IsFiniteRect(item.Bounds) && IsFiniteRect(item.ClipBounds)
    && IsFiniteRect(item.TargetBounds) && IsFiniteRect(item.ImageBounds) && IsFiniteRect(item.ScrimBounds)
    && double.IsFinite(item.TitleX) && double.IsFinite(item.TitleY)),
    "Every item snapshot bound and visual scalar must be finite.");

sim.ClearPointer();
settleFrames = 0;
while (sim.Step(TimeSpan.FromMilliseconds(16)))
    if (++settleFrames > 2500) throw new Exception("FAILED: clear-pointer simulation did not settle.");
Require(sim.PrimaryIndex == -1 && sim.IsSettled && Near(sim.Snapshot().Items[3].Hover, 0, 1e-6),
    "Clearing the pointer must retract hover and settle.");

sim.FocusNext();
Require(sim.PrimaryIndex == 0 && sim.FocusedIndex == 0 && sim.ActivateFocused() == 0,
    "FocusNext from no focus must focus the first item without pointer input.");
sim.FocusNext();
sim.FocusNext();
Require(sim.FocusedIndex == 2 && sim.PrimaryIndex == 2 && sim.ActivateFocused() == 2,
    "FocusNext must advance the stable keyboard target.");
sim.FocusPrevious();
Require(sim.FocusedIndex == 1 && sim.PrimaryIndex == 1, "FocusPrevious must move back by one.");
sim.FocusPrevious();
sim.FocusPrevious();
Require(sim.FocusedIndex == 7 && sim.PrimaryIndex == 7, "FocusPrevious must wrap to the last item.");
sim.SetFocus(4);
Require(sim.FocusedIndex == 4 && sim.PrimaryIndex == 4 && sim.ActivateFocused() == 4,
    "SetFocus must select a stable keyboard item.");
sim.ClearFocus();
Require(sim.FocusedIndex == -1 && sim.PrimaryIndex == -1 && sim.ActivateFocused() == -1,
    "ClearFocus must remove keyboard activation target.");
Throws<ArgumentOutOfRangeException>(() => sim.SetFocus(8), "Out-of-range focus must be rejected.");
Throws<ArgumentOutOfRangeException>(() => sim.UpdatePointer(double.NaN, 10), "NaN pointer coordinates must be rejected.");
Throws<ArgumentOutOfRangeException>(() => sim.InjectLaunchRipple(8), "Out-of-range ripple index must be rejected.");

// A responsive dock reaches both stage sides, at rest and while an end cover is open.
foreach (var anchor in new[] { LiquidDockAnchor.EdgeConnected, LiquidDockAnchor.Floating })
foreach (var icon in new[] { 32.0, 40.0, 64.0 })
foreach (var count in new[] { 1, 8, 16 })
{
    var iconScale = icon / 40;
    var fullWidth = new LiquidDockMetrics
    {
        IconSize = icon, StageWidth = 1920, StageHeight = 280 * iconScale,
        BleedColumnWidth = (1920 - 12 * iconScale) / count, FloatingCornerRadius = 20
    };
    var flush = new LiquidDockSimulation(count, fullWidth, anchor);
    void RequireFlush()
    {
        var shape = flush.Snapshot().Shape;
        Require(Near(shape.TopPoints[0].X, 0, 0.1) && Near(shape.TopPoints[^1].X, 1920, 0.1)
            && Near(shape.ActiveBounds.Left, 0, 0.1) && Near(shape.ActiveBounds.Right, 1920, 0.1),
            $"{anchor} dock must touch both stage sides (icon {icon}, {count} covers).");
    }
    RequireFlush();
    flush.SetFocus(0);
    while (flush.Step(TimeSpan.FromMilliseconds(16))) { }
    RequireFlush();
}

// An open Liquid Bleed cover owns its full expanded width for hover and click.
foreach (var anchor in new[] { LiquidDockAnchor.EdgeConnected, LiquidDockAnchor.Floating })
foreach (var count in new[] { 1, 2, 3, 8, 16, 40 })
{
    var coverMetrics = responsive with { BleedColumnWidth = 1588.0 / count };
    var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
    LiquidDockRect Cover(int index) => LiquidDockLayout.ComputeAccordion(count, index, edge, coverMetrics).Slots[index].Bounds;
    bool Covers(int index, double x) => index >= 0
        && (index == 0 || x >= Cover(index).Left - 1e-6) && (index == count - 1 || x <= Cover(index).Right + 1e-6);

    var sweep = new LiquidDockSimulation(count, coverMetrics, anchor);
    foreach (var direction in new[] { 1, -1 })
    {
        var visited = new HashSet<int>();
        var previous = -1;
        for (var step = 0; step <= 1580; step++)
        {
            var x = direction > 0 ? 10 + step : 1590 - step;
            var clicked = sweep.HitTest(x, 250);
            sweep.UpdatePointer(x, 250);
            var current = sweep.PrimaryIndex;
            Require(clicked == current && Covers(current, x), "Hover and click must choose the cover drawn under the pointer.");
            Require(previous < 0 || current == previous || !Covers(previous, x) || x == Cover(previous).Right,
                "Hover must not leave a cover while the pointer is still on it.");
            visited.Add(current);
            previous = current;
        }
        Require(visited.Count == count, "Sweeping the dock must reach every cover in both directions.");
    }
    var raised = new LiquidDockSimulation(count, coverMetrics, anchor);
    raised.SetFocus(count / 2);
    while (raised.Step(TimeSpan.FromMilliseconds(16))) { }
    var raisedCover = Cover(count / 2);
    var raisedTop = raised.Snapshot().Shape.TopPoints
        .Where(point => point.X >= raisedCover.Left && point.X <= raisedCover.Right).MinBy(point => point.Y);
    Require(raised.PointerTargetAt(raisedTop.X, raisedTop.Y + 1) == count / 2
        && raised.HitTest(raisedTop.X, raisedTop.Y + 1) == count / 2,
        "An open cover must keep hover and click up to its raised top.");
    if (anchor == LiquidDockAnchor.Floating)
    {
        var raisedBottom = raised.Snapshot().Shape.BottomPoints
            .Where(point => point.X >= raisedCover.Left && point.X <= raisedCover.Right).MaxBy(point => point.Y);
        Require(raised.PointerTargetAt(raisedBottom.X, raisedBottom.Y - 1) == count / 2
            && raised.HitTest(raisedBottom.X, raisedBottom.Y - 1) == count / 2,
            "An open Floating Liquid Bleed cover must keep hover and click down to its lowered bottom.");
    }
    Require(new LiquidDockSimulation(count, coverMetrics, anchor)
        .PointerTargetAt(800, 125) == -1, "The raised reach must not open a resting dock from above.");
    for (var x = 10; x <= 1590; x += 7)
    {
        var entry = new LiquidDockSimulation(count, coverMetrics, anchor);
        entry.UpdatePointer(x, 250);
        var first = entry.PrimaryIndex;
        entry.UpdatePointer(x, 250);
        Require(Covers(first, x) && entry.PrimaryIndex == first,
            "Entering the dock must choose a cover that still contains the pointer after it expands.");
    }
}

var rippleSim = new LiquidDockSimulation(8);
var rippleRestShape = rippleSim.Snapshot().Shape;
rippleSim.InjectLaunchRipple(2);
Require(!rippleSim.IsSettled, "Launch ripple injection must wake a settled simulation.");
Require(Near(rippleSim.Snapshot().Shape.TopPoints[64].Y, rippleRestShape.TopPoints[64].Y),
    "Ripple velocity alone must not change geometry before it is stepped.");
Require(rippleSim.Step(TimeSpan.FromMilliseconds(16)), "Stepping the injected ripple must request frames.");
var rippleHeights = rippleSim.Wave.CopyHeights();
Require(rippleHeights.Any(height => Math.Abs(height) > 1e-6)
    && Math.Abs(rippleHeights[48]) > Math.Abs(rippleHeights[0]),
    "The launch ripple must add a localized velocity profile around its item center.");
var rippleFrames = 0;
while (rippleSim.Step(TimeSpan.FromMilliseconds(16)))
    if (++rippleFrames > 2500) throw new Exception("FAILED: launch ripple did not settle.");
Require(rippleSim.IsSettled && rippleSim.Wave.CopyHeights().All(height => height == 0),
    "An inactive launch ripple must damp to exact zero height.");

var rippleWave = new LiquidDockWaveField();
rippleWave.InjectRipple(520, 76, 964);
rippleWave.Step(0.016, 76, 964, false, 520, 21, 108);
var wavedMorph = LiquidDockGeometry.BuildShape(metrics, 0.5, 296, rippleWave);
var stillMorph = LiquidDockGeometry.BuildShape(metrics, 0.5, 296, new LiquidDockWaveField());
Require(wavedMorph.TopPoints.All(IsFinitePoint) && wavedMorph.BottomPoints.All(IsFinitePoint)
    && Math.Abs(wavedMorph.TopPoints[64].Y - stillMorph.TopPoints[64].Y) > 1e-6,
    "Wave motion must affect the morph top samples while staying finite.");

var scaledEdge = LiquidDockGeometry.BuildShape(metrics, 1, 296, new LiquidDockWaveField());
var bigMetrics = LiquidDockMetrics.ForIconSize(80);
var bigShape = new LiquidDockSimulation(8, bigMetrics).Snapshot().Shape;
Require(Near(bigShape.ActiveHalfWidth, scaledEdge.ActiveHalfWidth * 2)
    && Near(bigShape.TopPoints[0].X, scaledEdge.TopPoints[0].X * 2)
    && Near(bigShape.TopPoints[0].Y, scaledEdge.TopPoints[0].Y * 2)
    && Near(bigShape.TopPoints[127].X, scaledEdge.TopPoints[127].X * 2)
    && Near(bigShape.TopPoints[127].Y, scaledEdge.TopPoints[127].Y * 2),
    "Doubling the icon size must scale the stage and shape points uniformly.");

var emptySim = new LiquidDockSimulation(0);
Require(emptySim.IsSettled && !emptySim.Step(TimeSpan.FromMilliseconds(16))
    && emptySim.HitTest(520, 270) == -1 && emptySim.PointerTargetAt(520, 270) == -1
    && emptySim.Snapshot().Items.Count == 0 && emptySim.Snapshot().Shape.TopPoints.Count == 128,
    "An empty library must stay valid, finite and inert.");
Throws<ArgumentOutOfRangeException>(() => emptySim.InjectLaunchRipple(0), "Empty library cannot inject item ripple.");

var oneSim = new LiquidDockSimulation(1);
Require(oneSim.HitTest(520, 270) == 0 && oneSim.PointerTargetAt(520, 270) == 0,
    "A single-item library must hit-test its centered column.");
oneSim.FocusNext();
Require(oneSim.FocusedIndex == 0 && oneSim.PrimaryIndex == 0 && oneSim.ActivateFocused() == 0,
    "Single-item keyboard focus must remain usable.");

var largeSim = new LiquidDockSimulation(100);
var largeStable = LiquidDockLayout.ComputeStable(100, LiquidDockAnchor.EdgeConnected, metrics);
var largeTargetX = largeStable.Slots[50].CenterX;
Require(double.IsFinite(largeTargetX) && largeSim.HitTest(largeTargetX, 270) == 50,
    "A large library must hit-test its stable columns.");
largeSim.UpdatePointer(largeTargetX, 270);
Require(largeSim.PointerActive && largeSim.PrimaryIndex == 50,
    "A large library must select the requested pointer target.");
for (var frame = 0; frame < 20; frame++) largeSim.Step(TimeSpan.FromMilliseconds(16));
var largeSnapshot = largeSim.Snapshot();
Require(largeSnapshot.Items.Count == 100 && largeSnapshot.Items.All(item =>
        IsFiniteRect(item.Bounds) && IsFiniteRect(item.ImageBounds) && double.IsFinite(item.CenterX)
        && double.IsFinite(item.TitleY))
    && largeSnapshot.Shape.TopPoints.All(IsFinitePoint) && largeSnapshot.Shape.BottomPoints.All(IsFinitePoint),
    "Large-library snapshots must stay finite for every item and shape point.");

var boundedA = new LiquidDockSimulation(8);
var boundedB = new LiquidDockSimulation(8);
boundedA.UpdatePointer(483, 270);
boundedB.UpdatePointer(483, 270);
boundedA.Step(TimeSpan.FromSeconds(5));
boundedB.Step(TimeSpan.FromMilliseconds(32));
var boundedSnapshotA = boundedA.Snapshot();
var boundedSnapshotB = boundedB.Snapshot();
Require(Near(boundedSnapshotA.Items[3].CenterX, boundedSnapshotB.Items[3].CenterX, 1e-12)
    && Near(boundedSnapshotA.Items[3].Width, boundedSnapshotB.Items[3].Width, 1e-12)
    && Near(boundedA.Wave.GetHeight(64), boundedB.Wave.GetHeight(64), 1e-12),
    "A stalled delta must clamp to the same 32 ms step as the reference.");
Throws<ArgumentOutOfRangeException>(() => boundedA.Step(TimeSpan.FromMilliseconds(-1)),
    "Negative elapsed time must be rejected.");
Throws<ArgumentOutOfRangeException>(() => rippleWave.Step(double.NaN, 0, 1, false, 0, 1, 1),
    "Non-finite wave delta must be rejected.");
Throws<ArgumentOutOfRangeException>(() => rippleWave.InjectRipple(double.NaN, 0, 1),
    "Non-finite ripple center must be rejected.");

var stress = new LiquidDockSimulation(8, LiquidDockMetrics.ForIconSize(60));
for (var i = 0; i < 300; i++)
{
    stress.UpdatePointer(100 + (i % 8) * 100, 380);
    for (var frame = 0; frame < 5; frame++) stress.Step(TimeSpan.FromMilliseconds(32));
    stress.InjectLaunchRipple(i % 8);
}
for (var i = 0; i < 1000; i++) stress.Step(TimeSpan.FromMilliseconds(100));
var stressSnapshot = stress.Snapshot();
Require(stressSnapshot.Shape.TopPoints.All(IsFinitePoint) && stressSnapshot.Shape.BottomPoints.All(IsFinitePoint)
    && stressSnapshot.Items.All(item => IsFiniteRect(item.Bounds) && IsFiniteRect(item.ImageBounds)
        && double.IsFinite(item.CenterX))
    && stress.Wave.CopyHeights().All(height => double.IsFinite(height) && Math.Abs(height) <= stress.Wave.MaximumHeight)
    && stress.Wave.CopyVelocities().All(velocity => double.IsFinite(velocity)
        && Math.Abs(velocity) <= stress.Wave.MaximumVelocity),
    "Repeated bounded steps and launch ripples must remain finite and capped.");

var suspendSim = new LiquidDockSimulation(8);
suspendSim.UpdatePointer(483, 270);
suspendSim.Step(TimeSpan.FromMilliseconds(16));
suspendSim.Step(TimeSpan.FromMilliseconds(16));
Require(!suspendSim.IsSettled, "Hover simulation must be mid-animation before suspension.");
suspendSim.Suspend();
Require(suspendSim.IsSuspended && suspendSim.IsSettled, "Suspended simulation must report settled and suspended.");
var frozen = suspendSim.Snapshot();
Require(!suspendSim.Step(TimeSpan.FromSeconds(1)), "A suspended simulation must not request or apply frames.");
var stillFrozen = suspendSim.Snapshot();
Require(frozen.Items[3].CenterX == stillFrozen.Items[3].CenterX
    && frozen.Items[3].Width == stillFrozen.Items[3].Width
    && frozen.Shape.TopPoints[64].Y == stillFrozen.Shape.TopPoints[64].Y,
    "Suspension must hold the last presentation exactly.");
suspendSim.Resume();
Require(!suspendSim.IsSuspended && !suspendSim.IsSettled, "Resuming a mid-animation simulation must continue.");
var resumeFrames = 0;
while (suspendSim.Step(TimeSpan.FromMilliseconds(16)))
    if (++resumeFrames > 2500) throw new Exception("FAILED: resumed simulation did not settle.");
Require(suspendSim.IsSettled && Near(suspendSim.Snapshot().Items[3].Width, 88, 0.01),
    "Resumed simulation must reach its hover target and settle.");

suspendSim.Reset(3);
var resetSnapshot = suspendSim.Snapshot();
Require(suspendSim.Count == 3 && suspendSim.IsSettled && resetSnapshot.Items.Count == 3
    && resetSnapshot.PrimaryIndex == -1 && resetSnapshot.FocusedIndex == -1
    && resetSnapshot.PointerActive == false && resetSnapshot.Shape.TopPoints.All(IsFinitePoint),
    "Reset must restore a settled rest snapshot for the new count.");
Throws<ArgumentOutOfRangeException>(() => suspendSim.Reset(-1), "Negative item count must be rejected.");

// Idle wave deformation checks (subtle, finite, Edge-Connected pinned flanks/flush bottom,
// Floating endcap attenuation/flank breathing/bottom wave, hover attenuation, blend=0 identity).
var idleTop = new LiquidDockPoint[edgeShape.TopPoints.Count];
var idleBottom = new LiquidDockPoint[edgeShape.BottomPoints.Count];
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, idleTop, idleBottom,
    timeSeconds: 12.3, blend: 0, edgeMix: 1, scale: 1, stageHeight: metrics.StageHeight);
Require(idleTop.SequenceEqual(edgeShape.TopPoints) && idleBottom.SequenceEqual(edgeShape.BottomPoints),
    "Idle wave with blend=0 must be exact identity.");

foreach (var time in new[] { 0.0, 0.5, 3.7, 42.1, 1000.0, 100000.0 })
{
    LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, idleTop, idleBottom,
        time, blend: 1, edgeMix: 1, scale: 1, stageHeight: metrics.StageHeight);
    Require(idleTop.All(IsFinitePoint) && idleBottom.All(IsFinitePoint),
        $"Edge-Connected idle wave must remain finite at t={time}.");
    Require(Near(idleTop[0].Y, edgeShape.TopPoints[0].Y) && Near(idleTop[^1].Y, edgeShape.TopPoints[^1].Y)
        && idleBottom.All(point => Near(point.Y, metrics.StageHeight)),
        $"Edge-Connected idle wave must pin flanks and keep bottom flush at t={time}.");
    for (var i = 0; i < idleTop.Length; i++)
        Require(Math.Abs(idleTop[i].Y - edgeShape.TopPoints[i].Y) <= LiquidDockIdleWave.TopAmplitudeDip + 1e-9
            && idleTop[i].Y <= metrics.StageHeight + 1e-9,
            $"Edge-Connected idle wave top amplitude must remain subtle at t={time}, i={i}.");

    LiquidDockIdleWave.ApplyToContours(floatingShape.TopPoints, floatingShape.BottomPoints, idleTop, idleBottom,
        time, blend: 1, edgeMix: 0, scale: 1, stageHeight: metrics.StageHeight);
    Require(idleTop.All(IsFinitePoint) && idleBottom.All(IsFinitePoint),
        $"Floating idle wave must remain finite at t={time}.");
    Require(Near(idleTop[0].Y, floatingShape.TopPoints[0].Y, 1e-6)
        && Near(idleTop[^1].Y, floatingShape.TopPoints[^1].Y, 1e-6),
        $"Floating idle wave must attenuate vertical displacement at endcaps at t={time}.");
    for (var i = 0; i < idleTop.Length; i++)
        Require(Math.Abs(idleTop[i].Y - floatingShape.TopPoints[i].Y) <= LiquidDockIdleWave.TopAmplitudeDip + 1e-9
            && Math.Abs(idleTop[i].X - floatingShape.TopPoints[i].X) <= LiquidDockIdleWave.FlankBreathingDip + 1e-9,
            $"Floating idle wave top displacement must stay bounded at t={time}, i={i}.");
    for (var i = 0; i < idleBottom.Length; i++)
        Require(Math.Abs(idleBottom[i].Y - floatingShape.BottomPoints[i].Y) <= LiquidDockIdleWave.BottomAmplitudeDip + 1e-9
            && idleBottom[i].Y <= metrics.StageHeight + 1e-9,
            $"Floating idle wave bottom displacement must stay bounded at t={time}, i={i}.");
}

LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, idleTop, idleBottom,
    timeSeconds: 2.1, blend: 1, edgeMix: 1, scale: 1, stageHeight: metrics.StageHeight);
var sawEdgeMovement = idleTop.Zip(edgeShape.TopPoints, (a, b) => Math.Abs(a.Y - b.Y)).Max() > 0.1;
Require(sawEdgeMovement, "Edge-Connected idle wave must produce visible subtle crest movement.");

var firstCompactContour = new LiquidDockPoint[edgeShape.TopPoints.Count];
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, firstCompactContour, idleBottom,
    timeSeconds: 0, blend: 1, edgeMix: 1, scale: 0.75, stageHeight: metrics.StageHeight);
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, idleTop, idleBottom,
    timeSeconds: 2.1, blend: 1, edgeMix: 1, scale: 0.75, stageHeight: metrics.StageHeight);
Require(idleTop.Zip(firstCompactContour, (a, b) => Math.Abs(a.Y - b.Y)).Max() >= 4
    && idleBottom.All(point => Near(point.Y, metrics.StageHeight)),
    "Even a compact Edge-Connected Dock must visibly change crest height over time while its base stays flush.");
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, idleTop, idleBottom,
    timeSeconds: 2.1, blend: 1, edgeMix: 1, scale: 2, stageHeight: metrics.StageHeight);
Require(idleTop.Zip(edgeShape.TopPoints, (a, b) => Math.Abs(a.Y - b.Y)).Max() < 8,
    "Idle crest movement must fit the desktop host's region padding at large scales.");

LiquidDockIdleWave.ApplyToContours(floatingShape.TopPoints, floatingShape.BottomPoints, idleTop, idleBottom,
    timeSeconds: 2.1, blend: 1, edgeMix: 0, scale: 1, stageHeight: metrics.StageHeight);
var sawFloatingBottom = idleBottom.Zip(floatingShape.BottomPoints, (a, b) => Math.Abs(a.Y - b.Y)).Max() > 0.05;
var sawFloatingBreath = idleTop.Zip(floatingShape.TopPoints, (a, b) => Math.Abs(a.X - b.X)).Max() > 0.05;
Require(sawFloatingBottom && sawFloatingBreath,
    "Floating idle wave must gently animate bottom undulation and flank breathing.");

var hoverTopUnattenuated = new LiquidDockPoint[edgeShape.TopPoints.Count];
var hoverTopAttenuated = new LiquidDockPoint[edgeShape.TopPoints.Count];
var dummyBottom = new LiquidDockPoint[edgeShape.BottomPoints.Count];
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, hoverTopUnattenuated, dummyBottom,
    timeSeconds: 1.7, blend: 1, edgeMix: 1, scale: 1, stageHeight: metrics.StageHeight);
LiquidDockIdleWave.ApplyToContours(edgeShape.TopPoints, edgeShape.BottomPoints, hoverTopAttenuated, dummyBottom,
    timeSeconds: 1.7, blend: 1, edgeMix: 1, scale: 1, stageHeight: metrics.StageHeight,
    hoverAttenuationCenterX: metrics.CenterX, hoverStrength: 1.0);
var centerUnatten = Math.Abs(hoverTopUnattenuated[64].Y - edgeShape.TopPoints[64].Y);
var centerAtten = Math.Abs(hoverTopAttenuated[64].Y - edgeShape.TopPoints[64].Y);
Require(centerUnatten > 0.05 && Near(centerAtten / centerUnatten, LiquidDockIdleWave.HoverMinAttenuation, 0.05),
    $"Hover attenuation must damp idle motion near the hovered item (got ratio {(centerUnatten > 0 ? centerAtten / centerUnatten : 0):F3}).");

foreach (var (shape, edgeMix) in new[] { (edgeShape, 1.0), (floatingShape, 0.0) })
{
    foreach (var (kind, activeTime, restTime, amplitude) in new[]
    {
        (DockIdleAnimationKind.Ripples, 0.5, LiquidDockIdleRipple.BurstDurationSeconds, LiquidDockIdleWave.RippleAmplitudeDip),
        (DockIdleAnimationKind.BreathingTide, LiquidDockIdleTide.PeriodSeconds / 2, LiquidDockIdleTide.PeriodSeconds, LiquidDockIdleWave.TideAmplitudeDip)
    })
    {
        LiquidDockIdleWave.ApplyToContours(shape.TopPoints, shape.BottomPoints, idleTop, idleBottom,
            activeTime, 1, edgeMix, 2, metrics.StageHeight, kind: kind);
        var topDeltas = idleTop.Zip(shape.TopPoints, (moved, rest) => rest.Y - moved.Y).ToArray();
        Require(topDeltas.Max(Math.Abs) is > 1 and < 8 && topDeltas.All(delta => Math.Abs(delta) <= amplitude + 1e-9)
            && idleTop[0] == shape.TopPoints[0] && idleTop[^1] == shape.TopPoints[^1]
            && idleTop.Zip(shape.TopPoints).All(pair => pair.First.X == pair.Second.X)
            && idleBottom.SequenceEqual(shape.BottomPoints),
            $"{kind} must move only the interior top edge, inside host padding.");
        if (kind == DockIdleAnimationKind.BreathingTide)
            Require(topDeltas.Zip(topDeltas.Reverse()).All(pair => pair.First >= 0 && Near(pair.First, pair.Second, 1e-8)),
                "Breathing Tide must swell symmetrically.");

        LiquidDockIdleWave.ApplyToContours(shape.TopPoints, shape.BottomPoints, idleTop, idleBottom,
            restTime, 1, edgeMix, 2, metrics.StageHeight, kind: kind);
        Require(idleTop.SequenceEqual(shape.TopPoints) && idleBottom.SequenceEqual(shape.BottomPoints),
            $"{kind} must return exactly to rest.");
    }
}

// Redesigned Liquid Formation morph checks (Appear + distinct intentional Disappear).
var morphAppearTop = new LiquidDockPoint[edgeShape.TopPoints.Count];
var morphAppearBottom = new LiquidDockPoint[edgeShape.BottomPoints.Count];
var morphDisappearTop = new LiquidDockPoint[edgeShape.TopPoints.Count];
var morphDisappearBottom = new LiquidDockPoint[edgeShape.BottomPoints.Count];
foreach (var (shape, edgeMix, name) in new[] { (edgeShape, 1.0, "Edge-Connected"), (floatingShape, 0.0, "Floating") })
{
    LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphAppearTop, morphAppearBottom,
        shape.DockBottomY, metrics.StageHeight, edgeMix, 1, progress: 1, isDisappearing: false, intensity: 1);
    Require(morphAppearTop.SequenceEqual(shape.TopPoints) && morphAppearBottom.SequenceEqual(shape.BottomPoints),
        $"{name} Liquid Formation appear at p=1 must be exact rest identity.");
    LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphDisappearTop, morphDisappearBottom,
        shape.DockBottomY, metrics.StageHeight, edgeMix, 1, progress: 1, isDisappearing: true, intensity: 1);
    Require(morphDisappearTop.SequenceEqual(shape.TopPoints) && morphDisappearBottom.SequenceEqual(shape.BottomPoints),
        $"{name} Liquid Formation disappear at p=1 must be exact rest identity.");

    foreach (var p in new[] { 0.0, 0.1, 0.25, 0.5, 0.75, 0.9, 1.0 })
    {
        LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphAppearTop, morphAppearBottom,
            shape.DockBottomY, metrics.StageHeight, edgeMix, 1, p, isDisappearing: false, intensity: 1.2);
        LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphDisappearTop, morphDisappearBottom,
            shape.DockBottomY, metrics.StageHeight, edgeMix, 1, p, isDisappearing: true, intensity: 1.2);
        Require(morphAppearTop.All(IsFinitePoint) && morphAppearBottom.All(IsFinitePoint)
            && morphDisappearTop.All(IsFinitePoint) && morphDisappearBottom.All(IsFinitePoint),
            $"{name} Liquid Formation morph must remain finite at p={p}.");
        var appearBottomMax = morphAppearBottom.Max(pt => pt.Y);
        var disappearBottomMax = morphDisappearBottom.Max(pt => pt.Y);
        Require(morphAppearTop.All(pt => pt.Y <= appearBottomMax + 1e-9)
            && morphDisappearTop.All(pt => pt.Y <= disappearBottomMax + 1e-9),
            $"{name} Liquid Formation top must stay above bottom baseline at p={p}.");
        if (edgeMix >= 0.999)
            Require(morphAppearBottom.All(pt => Near(pt.Y, metrics.StageHeight))
                && morphDisappearBottom.All(pt => Near(pt.Y, metrics.StageHeight)),
                $"Edge-Connected Liquid Formation bottom must stay flush at p={p}.");
    }

    LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphAppearTop, morphAppearBottom,
        shape.DockBottomY, metrics.StageHeight, edgeMix, 1, progress: 0.5, isDisappearing: false, intensity: 1);
    LiquidDockFormationMorph.ApplyMorph(shape.TopPoints, shape.BottomPoints, morphDisappearTop, morphDisappearBottom,
        shape.DockBottomY, metrics.StageHeight, edgeMix, 1, progress: 0.5, isDisappearing: true, intensity: 1);
    var maxDiff = morphAppearTop.Zip(morphDisappearTop, (a, b) => Math.Abs(a.Y - b.Y) + Math.Abs(a.X - b.X)).Max();
    Require(maxDiff > 1.0, $"{name} Liquid Formation disappear must be intentionally distinct from reversed appear (maxDiff={maxDiff:F2}).");
}

// Bidirectional bulge checks: Floating Liquid Bleed bulges symmetrically up and down;
// off-center peaks stay aligned (not mirrored); Edge-Connected stays upward-only and flush.
foreach (var (caseName, caseMetrics, itemCount) in new[]
{
    ("default", metrics, 8),
    ("responsive", responsive with { StageWidth = 1040, BleedColumnWidth = 128.5, FloatingCornerRadius = 20 }, 8)
})
{
    var fbSim = new LiquidDockSimulation(itemCount, caseMetrics, LiquidDockAnchor.Floating);
    var fbRest = fbSim.Snapshot();
    var centerItem = itemCount / 2;
    fbSim.SetFocus(centerItem);
    while (fbSim.Step(TimeSpan.FromMilliseconds(16))) { }
    var fbHover = fbSim.Snapshot();
    var upBulge = fbHover.Shape.FloatingShapeTopY - fbHover.Shape.TopPoints.Min(p => p.Y);
    var downBulge = fbHover.Shape.BottomPoints.Max(p => p.Y) - fbHover.Shape.FloatingShapeBottomY;
    var maxBottomY = fbHover.Shape.BottomPoints.Max(p => p.Y);
    Require(upBulge > 5.0 && downBulge > 5.0 && Near(upBulge, downBulge, 0.5),
        $"{caseName} Floating Liquid Bleed center hover must bulge symmetrically up and down (up={upBulge:F2}, down={downBulge:F2}).");
    Require(maxBottomY < caseMetrics.StageHeight - 1.0,
        $"{caseName} Floating Liquid Bleed downward bulge must stay above the stage bottom (maxBottomY={maxBottomY:F2}, stage={caseMetrics.StageHeight:F2}).");
    var restMidY = (fbHover.Shape.FloatingShapeTopY + fbHover.Shape.FloatingShapeBottomY) * 0.5;
    var hoverItem = fbHover.Items[centerItem];
    var restItem = fbRest.Items[centerItem];
    Require(Near((hoverItem.ImageBounds.Top + hoverItem.ImageBounds.Bottom) * 0.5, restMidY, 0.5),
        $"{caseName} Floating Liquid Bleed artwork must stay vertically centered in the bidirectional bulge.");
    Require(hoverItem.ScrimBounds.Top > restItem.ScrimBounds.Top + 4.0
        && hoverItem.TitleY > restItem.TitleY + 4.0,
        $"{caseName} Floating Liquid Bleed scrim and title must shift downward with the bottom bulge.");

    foreach (var focusIndex in new[] { 0, 1, itemCount - 2, itemCount - 1 })
    {
        var offSim = new LiquidDockSimulation(itemCount, caseMetrics, LiquidDockAnchor.Floating);
        offSim.SetFocus(focusIndex);
        while (offSim.Step(TimeSpan.FromMilliseconds(16))) { }
        var offShape = offSim.Snapshot().Shape;
        var topPeak = offShape.TopPoints.MinBy(p => p.Y);
        var bottomPeak = offShape.BottomPoints.MaxBy(p => p.Y);
        Require(offShape.TopPoints.All(IsFinitePoint) && offShape.BottomPoints.All(IsFinitePoint),
            $"{caseName} Floating Liquid Bleed off-center hover ({focusIndex}) must remain finite.");
        Require(offShape.TopPoints[0].Y <= offShape.BottomPoints[^1].Y + 1e-9
            && offShape.TopPoints[^1].Y <= offShape.BottomPoints[0].Y + 1e-9,
            $"{caseName} Floating Liquid Bleed endcaps must not cross for item {focusIndex}.");
        var expectLeft = focusIndex < itemCount / 2;
        Require((expectLeft ? topPeak.X < caseMetrics.CenterX : topPeak.X > caseMetrics.CenterX)
            && (expectLeft ? bottomPeak.X < caseMetrics.CenterX : bottomPeak.X > caseMetrics.CenterX),
            $"{caseName} Floating Liquid Bleed bottom bulge peak ({bottomPeak.X:F1}) must align with top peak ({topPeak.X:F1}) for item {focusIndex}.");
        var peakTolerance = Math.Max(40.0 * caseMetrics.Scale, offSim.Snapshot().Items[focusIndex].Width * 0.6);
        Require(Math.Abs(bottomPeak.X - topPeak.X) <= peakTolerance,
            $"{caseName} Floating Liquid Bleed bottom peak ({bottomPeak.X:F1}) must not mirror top peak ({topPeak.X:F1}) for item {focusIndex}.");
    }

    var fbRipple = new LiquidDockSimulation(itemCount, caseMetrics, LiquidDockAnchor.Floating);
    var fbRippleRestTop = fbRipple.Snapshot().Shape.TopPoints.ToArray();
    var fbRippleRestBottom = fbRipple.Snapshot().Shape.BottomPoints.ToArray();
    fbRipple.InjectLaunchRipple(2);
    for (var step = 0; step < 3; step++) fbRipple.Step(TimeSpan.FromMilliseconds(16));
    var fbRippleShape = fbRipple.Snapshot().Shape;
    var rippleTopDelta = fbRippleShape.TopPoints.Zip(fbRippleRestTop, (a, b) => Math.Abs(a.Y - b.Y)).Max();
    var rippleBottomDelta = fbRippleShape.BottomPoints.Zip(fbRippleRestBottom, (a, b) => Math.Abs(a.Y - b.Y)).Max();
    var fbRippleMidY = (fbRippleShape.FloatingShapeTopY + fbRippleShape.FloatingShapeBottomY) * 0.5;
    Require(fbRippleShape.TopPoints.All(IsFinitePoint) && fbRippleShape.BottomPoints.All(IsFinitePoint)
        && rippleTopDelta > 0.1 && rippleBottomDelta > 0.1
        && fbRippleShape.TopPoints.All(p => p.Y <= fbRippleMidY + 1e-9)
        && fbRippleShape.BottomPoints.All(p => p.Y >= fbRippleMidY - 1e-9),
        $"{caseName} Floating Liquid Bleed ripple must deform both contours without crossing (top={rippleTopDelta:F2}, bottom={rippleBottomDelta:F2}).");
}

var edgeBleedSim = new LiquidDockSimulation(8, metrics, LiquidDockAnchor.EdgeConnected);
edgeBleedSim.SetFocus(4);
while (edgeBleedSim.Step(TimeSpan.FromMilliseconds(16))) { }
var edgeBleedShape = edgeBleedSim.Snapshot().Shape;
Require(edgeBleedShape.TopPoints.Min(p => p.Y) < metrics.StageHeight - LiquidDockGeometry.EdgeHeightBleed - 5.0
    && edgeBleedShape.BottomPoints.All(p => Near(p.Y, metrics.StageHeight)),
    "Edge-Connected + Liquid Bleed hover must bulge upward only with the bottom flush at StageHeight.");

// Scaled launch wave impulses: strength scaling, upward vs splash-rebound sign, clamping and zero no-op.
{
    var zeroField = new LiquidDockWaveField(1.0);
    zeroField.InjectLaunchImpulse(400, 0, 800, strength: 0.0, upwardBias: 1.0, widthScale: 1.0);
    Require(zeroField.IsSettled && Enumerable.Range(0, zeroField.NodeCount).All(i => zeroField.GetVelocity(i) == 0),
        "Zero-strength launch impulse must remain a no-op.");

    var weakField = new LiquidDockWaveField(1.0);
    var strongField = new LiquidDockWaveField(1.0);
    var splashField = new LiquidDockWaveField(1.0);
    weakField.InjectLaunchImpulse(400, 0, 800, strength: 0.5, upwardBias: 1.0, widthScale: 1.0);
    strongField.InjectLaunchImpulse(400, 0, 800, strength: 1.5, upwardBias: 1.0, widthScale: 1.0);
    splashField.InjectLaunchImpulse(400, 0, 800, strength: 1.2, upwardBias: -0.85, widthScale: 1.35);
    var mid = weakField.NodeCount / 2;
    Require(!weakField.IsSettled && !strongField.IsSettled && !splashField.IsSettled
        && weakField.GetVelocity(mid) > 0
        && strongField.GetVelocity(mid) > weakField.GetVelocity(mid) * 2.5
        && splashField.GetVelocity(mid) < 0,
        "Launch impulses must scale with strength and honor upward vs splash-rebound bias.");

    var extremeField = new LiquidDockWaveField(1.0);
    extremeField.InjectLaunchImpulse(400, 0, 800, strength: 100.0, upwardBias: 50.0, widthScale: 0.01);
    Require(Enumerable.Range(0, extremeField.NodeCount)
        .All(i => double.IsFinite(extremeField.GetVelocity(i)) && Math.Abs(extremeField.GetVelocity(i)) <= extremeField.MaximumVelocity),
        "Extreme launch impulses must remain finite and clamped to MaximumVelocity.");
    Throws<ArgumentOutOfRangeException>(() => extremeField.InjectLaunchImpulse(double.NaN, 0, 800, 1.0),
        "Non-finite impulse center must throw ArgumentOutOfRangeException.");

    var simImpulse = new LiquidDockSimulation(6, metrics, LiquidDockAnchor.EdgeConnected);
    simImpulse.InjectLaunchImpulse(2, strength: 1.15, upwardBias: 1.0, widthScale: 1.05);
    var simMoved = simImpulse.Step(TimeSpan.FromMilliseconds(16));
    var simSnap = simImpulse.Snapshot();
    Require(simMoved && simSnap.Shape.TopPoints.All(IsFinitePoint)
        && simSnap.Shape.TopPoints.Min(p => p.Y) < metrics.StageHeight - LiquidDockGeometry.EdgeHeightBleed - 0.1,
        "LiquidDockSimulation.InjectLaunchImpulse must drive a finite upward contour rise.");
}

Console.WriteLine($"Liquid Dock smoke checks passed: {checks} assertions.");

void Require(bool condition, string message)
{
    checks++;
    if (!condition) throw new Exception($"FAILED: {message}");
}

void CheckHoverStyles()
{
    var frame = TimeSpan.FromSeconds(1 / 60.0);
    LiquidDockSimulation Create(DockHoverAnimationKind kind, LiquidDockAnchor anchor, double speed = 100, double intensity = 100) =>
        new(16, responsive, anchor) { HoverStyle = LiquidDockHoverStyle.Create(kind, speed, intensity) };
    static int Settle(LiquidDockSimulation sim, TimeSpan frame, Action? each = null)
    {
        for (var i = 0; i < 1200; i++)
        {
            if (!sim.Step(frame)) { each?.Invoke(); return i; }
            each?.Invoke();
        }
        throw new Exception("FAILED: hover animation never settled.");
    }

    Require(LiquidDockHoverStyle.Create(DockHoverAnimationKind.LiquidSwell) == LiquidDockHoverStyle.Default
        && LiquidDockHoverStyle.From(new UserSettings()) == LiquidDockHoverStyle.Default
        && LiquidDockHoverStyle.Create((DockHoverAnimationKind)99) == LiquidDockHoverStyle.Default,
        "Default settings and unknown kinds must use the reference hover motion.");

    foreach (var anchor in Enum.GetValues<LiquidDockAnchor>())
    {
        var reference = Create(DockHoverAnimationKind.LiquidSwell, anchor);
        reference.SetFocus(7);
        Settle(reference, frame);
        var widths = reference.Snapshot().Items.Select(item => item.Width).ToArray();
        foreach (var kind in Enum.GetValues<DockHoverAnimationKind>())
        foreach (var speed in new[] { 50.0, 100, 200 })
        foreach (var intensity in new[] { 50.0, 100, 150 })
        {
            var name = $"{kind} {anchor} speed {speed} intensity {intensity}";
            var sim = Create(kind, anchor, speed, intensity);
            var lowest = double.MaxValue;
            // Sweep over covers quickly, then rest, as a pointer does.
            for (var i = 0; i < 90; i++)
            {
                sim.UpdatePointer(300 + i * 9, responsive.StageHeight - 60);
                sim.Step(frame);
                lowest = Math.Min(lowest, sim.Snapshot().Shape.TopPoints.Min(point => point.Y));
            }
            sim.SetFocus(7);
            Settle(sim, frame, () =>
            {
                var snap = sim.Snapshot();
                Require(snap.Shape.TopPoints.All(IsFinitePoint) && snap.Items.All(item => double.IsFinite(item.Width)
                    && item.SweepProgress is >= 0 and <= 1), $"{name} must stay finite.");
                lowest = Math.Min(lowest, snap.Shape.TopPoints.Min(point => point.Y));
            });
            Require(lowest > 20, $"{name} must stay clear of the stage top (y={lowest:F1}).");
            var settled = sim.Snapshot();
            Require(settled.Items.Zip(widths).All(pair => Math.Abs(pair.First.Width - pair.Second) < 0.05),
                $"{name} must end with the same cover widths as today.");
            Require(settled.Items.All(item => item.SweepProgress == 1 && item.SweepOpacity == 0), $"{name} must finish its light band.");
            var crest = settled.Shape.TopPoints.Min(point => point.Y);
            Require(settled.Shape.BottomPoints.Max(point => point.Y) < responsive.StageHeight - (anchor == LiquidDockAnchor.Floating ? 1 : -0.001),
                $"{name} must not cut the lower crest off.");
            sim.ClearFocus();
            Settle(sim, frame);
            var rest = sim.Snapshot();
            Require(rest.Items.All(item => item.Hover == 0 && item.ExtraDim == 0)
                && rest.Items.Select(item => item.Width).Distinct().Count(width => Math.Abs(width - 100) > 0.05) == 0,
                $"{name} must return to rest.");
            var flat = kind is DockHoverAnimationKind.Accordion or DockHoverAnimationKind.None;
            Require(flat == Math.Abs(crest - rest.Shape.TopPoints.Min(point => point.Y)) < 0.01,
                $"{name} must {(flat ? "keep the surface flat" : "raise the surface")}.");
        }

        double Overshoot(DockHoverAnimationKind kind, double intensity = 100)
        {
            var sim = Create(kind, anchor, intensity: intensity);
            var widest = 0.0;
            sim.SetFocus(7);
            Settle(sim, frame, () => widest = Math.Max(widest, sim.Snapshot().Items[7].Width));
            return widest - widths[7];
        }
        Require(Overshoot(DockHoverAnimationKind.Accordion) < 0.01, "Accordion must not pass its final width.");
        Require(Overshoot(DockHoverAnimationKind.Jelly) > 15
            && Overshoot(DockHoverAnimationKind.Jelly, 150) > Overshoot(DockHoverAnimationKind.Jelly, 50),
            "Jelly must visibly wobble, more so at higher intensity.");

        var instant = Create(DockHoverAnimationKind.None, anchor);
        instant.SetFocus(7);
        instant.Step(frame);
        Require(Math.Abs(instant.Snapshot().Items[7].Width - widths[7]) < 1e-6 && instant.Snapshot().Items[7].Hover == 1,
            "None must open the cover on the first frame.");

        int Frames(double speed) { var sim = Create(DockHoverAnimationKind.LiquidSwell, anchor, speed); sim.SetFocus(7); return Settle(sim, frame); }
        Require(Frames(200) < Frames(100) && Frames(100) < Frames(50), "Speed must shorten and lengthen the motion.");

        // A ripple reaches covers about 300 DIPs from the one it started on, then disappears.
        var ripple = Create(DockHoverAnimationKind.Ripple, anchor);
        var before = ripple.Snapshot().Shape.TopPoints[60].Y;
        var farthest = 0.0;
        ripple.SetFocus(4);
        Settle(ripple, frame, () => farthest = Math.Max(farthest, Math.Abs(ripple.Snapshot().Shape.TopPoints[60].Y - before)));
        Require(farthest > 1, $"Ripple must travel along the Dock ({farthest:F2}).");

        var sweep = Create(DockHoverAnimationKind.SpotlightSweep, anchor);
        sweep.SetFocus(3);
        for (var i = 0; i < 12; i++) sweep.Step(frame);
        var crossing = sweep.Snapshot();
        Require(crossing.Items[3] is { SweepProgress: > 0 and < 1, SweepOpacity: > 0 } && crossing.Items[9].ExtraDim > 0,
            "Spotlight Sweep must light the open cover and dim the others.");
        sweep.SetFocus(4);
        sweep.Step(frame);
        Require(sweep.Snapshot().Items[3].SweepProgress > crossing.Items[3].SweepProgress && sweep.Snapshot().Items[4].SweepProgress < 0.1,
            "Moving on must let the old band continue while a new one starts.");
        sweep.Suspend();
        Require(sweep.IsSettled && sweep.Snapshot().Items.All(item => item.SweepProgress == 1), "Suspending must end the light band.");

        // Launch surges keep their own timing and shape whatever the hover style.
        double[] Surge(DockHoverAnimationKind kind, double speed)
        {
            var sim = Create(kind, anchor, speed);
            sim.InjectLaunchImpulse(5, 1);
            for (var i = 0; i < 15; i++) sim.Step(frame);
            return sim.Wave.CopyHeights();
        }
        Require(Surge(DockHoverAnimationKind.LiquidSwell, 100).SequenceEqual(Surge(DockHoverAnimationKind.Jelly, 100)),
            "A launch surge must not change with the hover style.");
    }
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

static bool IsFinitePoint(LiquidDockPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

static bool IsFiniteRect(LiquidDockRect rect) =>
    double.IsFinite(rect.Left) && double.IsFinite(rect.Top)
    && double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom);
