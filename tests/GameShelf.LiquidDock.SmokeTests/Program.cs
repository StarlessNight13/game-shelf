using GameShelf.App.Presentation.LiquidDock;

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
    var idle = LiquidDockLayout.ComputeAccordion(16, -1, 1, edge, responsive);
    foreach (var focus in new[] { 0, 7, 15 })
    {
        var accordionRow = LiquidDockLayout.ComputeAccordion(16, focus, 1, edge, responsive);
        Require(Near(accordionRow.Slots.Sum(slot => slot.Width), idle.Slots.Sum(slot => slot.Width)),
            "Hover must redistribute the existing width without pushing the row out of view.");
        Require(accordionRow.Slots[focus].Width > idle.Slots[focus].Width * 2
            && accordionRow.Slots[focus < 8 ? 15 : 0].Width < idle.Slots[0].Width,
            "The hovered cover must grow while the opposite side shrinks, including end covers.");
    }
    var circles = LiquidDockLayout.ComputeAccordion(16, -1, 0, edge, responsive);
    var referenceCircles = LiquidDockLayout.ComputeAccordion(16, -1, 0, edge, metrics);
    Require(Near(circles.Slots[0].Width, referenceCircles.Slots[0].Width),
        "Screen-relative Bleed sizing must preserve Circle spacing.");
}
var clickableEdge = LiquidDockGeometry.BuildShape(responsive, 1, 1, 800, new LiquidDockWaveField(1));
Require(clickableEdge.TopPoints.All(point => point.Y <= responsive.StageHeight - 50),
    "Edge-connected cover ends must retain useful clickable height.");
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
Require(Near(LiquidDockGeometry.PeakHeight(0, metrics), 19) && Near(LiquidDockGeometry.PeakHeight(1, metrics), 21)
    && Near(LiquidDockGeometry.Sigma(0, metrics), 104) && Near(LiquidDockGeometry.Sigma(1, metrics), 108)
    && Near(LiquidDockGeometry.EdgeHeight(0, metrics), 80) && Near(LiquidDockGeometry.EdgeHeight(1, metrics), 78),
    "Reference peak, sigma and edge height must blend 19/21, 104/108 and 80/78 by cover mode.");
Require(LiquidDockPhysics.WaveNodeCount == 128 && LiquidDockPhysics.WaveSubsteps == 2
    && LiquidDockPhysics.AttractK == 148 && LiquidDockPhysics.TensionK == 520 && LiquidDockPhysics.DampingK == 18.5
    && LiquidDockGeometry.TopPointCount == 128 && LiquidDockGeometry.BottomPointCount == 40,
    "The numeric port must retain the 128-node, 2-substep, 148/520/18.5 constants and 128/40 morph sampling.");

var restWave = new LiquidDockWaveField();
var floatingShape = LiquidDockGeometry.BuildShape(metrics, 0, 0, 296, restWave);
Require(floatingShape.TopPoints.Count == 128 && floatingShape.BottomPoints.Count == 40,
    "Shapes must expose matched 128 top and 40 bottom samples.");
Require(Near(floatingShape.FloatingHalfWidth, 320) && Near(floatingShape.DropHalfWidth, 444)
    && Near(floatingShape.ActiveHalfWidth, 320) && Near(floatingShape.DockBottomY, 254)
    && Near(floatingShape.FloatingShapeTopY, 180) && Near(floatingShape.FloatingShapeBottomY, 254),
    "Floating geometry must use 74 height, 26 clearance and the mode-dependent side padding.");
Require(Near(floatingShape.TopPoints[0].X, 200) && Near(floatingShape.TopPoints[0].Y, 217)
    && Near(floatingShape.TopPoints[64].Y, 180) && Near(floatingShape.TopPoints[127].X, 840)
    && Near(floatingShape.BottomPoints[0].X, 840) && Near(floatingShape.BottomPoints[20].Y, 254)
    && Near(floatingShape.BottomPoints[39].X, 200),
    "Floating top/bottom samples must form the wave-adapted rounded-cap dock.");
Require(floatingShape.TopPoints.All(IsFinitePoint) && floatingShape.BottomPoints.All(IsFinitePoint),
    "Floating shape points must be finite.");

var edgeShape = LiquidDockGeometry.BuildShape(metrics, 1, 1, 296, restWave);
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

var midShape = LiquidDockGeometry.BuildShape(metrics, 1, 0.5, 296, restWave);
Require(Near(midShape.TopPoints[0].X, 147) && Near(midShape.TopPoints[0].Y, 248.5)
    && Near(midShape.TopPoints[127].X, 893) && Near(midShape.BottomPoints[0].X, 893),
    "Top and bottom morph samples must interpolate continuously between anchors.");
Throws<ArgumentException>(() => LiquidDockGeometry.BuildShape(metrics, 1, 1, 296, new LiquidDockWaveField(2)),
    "Mismatched wave scale must be rejected by geometry.");

var restLayout = LiquidDockLayout.ComputeStable(8, LiquidDockCoverStyle.LiquidBleed, LiquidDockAnchor.EdgeConnected, metrics);
Require(restLayout.Slots.Count == 8 && Near(restLayout.TotalWidth, 592)
    && Near(restLayout.Left, 224) && Near(restLayout.Slots[0].CenterX, 261)
    && Near(restLayout.Slots[3].CenterX, 483),
    "Stable accordion layout must center eight 74-DIP bleed columns on the reference stage.");
var accordion = LiquidDockLayout.ComputeAccordion(8, 3, 1, 1, metrics);
Require(Near(accordion.TotalWidth, 595.5) && Near(accordion.Slots[3].Width, 88)
    && Near(accordion.Slots[2].Width, 75) && Near(accordion.Slots[0].Width, 71.5),
    "Accordion targets must match the reference 88/75/71.5 bleed widths.");
for (var i = 1; i < accordion.Slots.Count; i++)
    Require(Near(accordion.Slots[i].Bounds.Left, accordion.Slots[i - 1].Bounds.Right),
        "Accordion target slots must stay contiguous without gaps or overlap.");
Require(Near(LiquidDockLayout.ColumnWidth(0, -1, 1, 0, metrics), 80)
    && Near(LiquidDockLayout.ColumnWidth(0, -1, 1, 1, metrics), 74)
    && Near(LiquidDockLayout.ColumnWidth(0, -1, 0, 0, metrics), 70)
    && Near(LiquidDockLayout.ColumnWidth(0, -1, 0, 1, metrics), 68),
    "Rest column widths must follow the reference mode/anchor blends.");
var wideRest = LiquidDockLayout.ComputeStable(8, LiquidDockCoverStyle.LiquidBleed, LiquidDockAnchor.EdgeConnected,
    LiquidDockMetrics.ForIconSize(80));
Require(Near(wideRest.TotalWidth, 1184) && Near(wideRest.Slots[0].Width, 148),
    "Accordion widths must scale with the configured icon size.");
Throws<ArgumentOutOfRangeException>(() => LiquidDockLayout.ComputeAccordion(3, 3, 1, 1, metrics),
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
    && double.IsFinite(item.MedallionX) && double.IsFinite(item.MedallionY)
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

// An open Liquid Bleed cover owns its full expanded width for hover and click.
foreach (var anchor in new[] { LiquidDockAnchor.EdgeConnected, LiquidDockAnchor.Floating })
foreach (var count in new[] { 1, 2, 3, 8, 16, 40 })
{
    var coverMetrics = responsive with { BleedColumnWidth = 1588.0 / count };
    var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
    LiquidDockRect Cover(int index) => LiquidDockLayout.ComputeAccordion(count, index, 1, edge, coverMetrics).Slots[index].Bounds;
    bool Covers(int index, double x) => index >= 0
        && (index == 0 || x >= Cover(index).Left - 1e-6) && (index == count - 1 || x <= Cover(index).Right + 1e-6);

    var sweep = new LiquidDockSimulation(count, coverMetrics, LiquidDockCoverStyle.LiquidBleed, anchor);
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
    var raised = new LiquidDockSimulation(count, coverMetrics, LiquidDockCoverStyle.LiquidBleed, anchor);
    raised.SetFocus(count / 2);
    while (raised.Step(TimeSpan.FromMilliseconds(16))) { }
    var raisedCover = Cover(count / 2);
    var raisedTop = raised.Snapshot().Shape.TopPoints
        .Where(point => point.X >= raisedCover.Left && point.X <= raisedCover.Right).MinBy(point => point.Y);
    Require(raised.PointerTargetAt(raisedTop.X, raisedTop.Y + 1) == count / 2
        && raised.HitTest(raisedTop.X, raisedTop.Y + 1) == count / 2,
        "An open cover must keep hover and click up to its raised top.");
    Require(new LiquidDockSimulation(count, coverMetrics, LiquidDockCoverStyle.LiquidBleed, anchor)
        .PointerTargetAt(800, 125) == -1, "The raised reach must not open a resting dock from above.");
    for (var x = 10; x <= 1590; x += 7)
    {
        var entry = new LiquidDockSimulation(count, coverMetrics, LiquidDockCoverStyle.LiquidBleed, anchor);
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
var wavedMorph = LiquidDockGeometry.BuildShape(metrics, 1, 0.5, 296, rippleWave);
var stillMorph = LiquidDockGeometry.BuildShape(metrics, 1, 0.5, 296, new LiquidDockWaveField());
Require(wavedMorph.TopPoints.All(IsFinitePoint) && wavedMorph.BottomPoints.All(IsFinitePoint)
    && Math.Abs(wavedMorph.TopPoints[64].Y - stillMorph.TopPoints[64].Y) > 1e-6,
    "Wave motion must affect the morph top samples while staying finite.");

var scaledEdge = LiquidDockGeometry.BuildShape(metrics, 1, 1, 296, new LiquidDockWaveField());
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
var largeStable = LiquidDockLayout.ComputeStable(100, LiquidDockCoverStyle.LiquidBleed,
    LiquidDockAnchor.EdgeConnected, metrics);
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
        && double.IsFinite(item.MedallionY) && double.IsFinite(item.TitleY))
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
        && double.IsFinite(item.CenterX) && double.IsFinite(item.MedallionY))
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

Console.WriteLine($"Liquid Dock smoke checks passed: {checks} assertions.");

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

static bool IsFinitePoint(LiquidDockPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

static bool IsFiniteRect(LiquidDockRect rect) =>
    double.IsFinite(rect.Left) && double.IsFinite(rect.Top)
    && double.IsFinite(rect.Right) && double.IsFinite(rect.Bottom);
