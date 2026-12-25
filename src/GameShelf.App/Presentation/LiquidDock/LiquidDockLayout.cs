namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>Reference anchor: floating rounded dock or bottom-attached droplet.</summary>
public enum LiquidDockAnchor
{
    Floating = 0,
    EdgeConnected = 1
}

/// <summary>One stable accordion column target in local stage space.</summary>
public readonly record struct LiquidDockAccordionSlot(
    int Index,
    double CenterX,
    double Width,
    LiquidDockRect Bounds);

/// <summary>Complete ordered target accordion layout for a primary index.</summary>
public sealed record LiquidDockAccordionLayout(
    IReadOnlyList<LiquidDockAccordionSlot> Slots,
    double Left,
    double Right)
{
    public int Count => Slots.Count;
    public double TotalWidth => Right - Left;
}

/// <summary>
/// Current per-item numeric presentation. <see cref="Bounds"/> and <see cref="ClipBounds"/>
/// follow the animated row/bleed clip; <see cref="ImageBounds"/> and label fields mirror the
/// reference renderer math; <see cref="TargetBounds"/> is the stable accordion target for the
/// current primary index.
/// </summary>
public sealed record LiquidDockItemSnapshot(
    int Index,
    double CenterX,
    double Width,
    double TargetCenterX,
    double TargetWidth,
    LiquidDockRect Bounds,
    LiquidDockRect ClipBounds,
    LiquidDockRect TargetBounds,
    LiquidDockRect ImageBounds,
    LiquidDockRect ScrimBounds,
    double Hover,
    double VeilOpacity,
    double ScrimOpacity,
    double TitleX,
    double TitleY,
    double TitleOpacity,
    double LocalWaveHeight,
    double WaveRatio)
{
    /// <summary>Position of the light band crossing this cover, 0..1; 1 when none is.</summary>
    public double SweepProgress { get; init; } = 1;
    public double SweepOpacity { get; init; }

    /// <summary>Darkening added to the idle veil while another cover is open.</summary>
    public double ExtraDim { get; init; }
}

/// <summary>Complete WPF-neutral numeric snapshot for renderer/integration consumption.</summary>
public sealed record LiquidDockSnapshot(
    int Count,
    LiquidDockMetrics Metrics,
    int PrimaryIndex,
    int FocusedIndex,
    bool PointerActive,
    double PointerX,
    double PointerY,
    bool IsSuspended,
    bool IsSettled,
    LiquidDockShapeSnapshot Shape,
    LiquidDockAccordionLayout StableLayout,
    LiquidDockAccordionLayout TargetLayout,
    IReadOnlyList<LiquidDockItemSnapshot> Items);

/// <summary>
/// Pure Liquid Bleed accordion and hit-testing math plus the stateful Liquid Dock simulation.
/// Selection uses the settled expanded layout so the open cover owns its full width without
/// oscillating with spring motion.
/// </summary>
public static class LiquidDockLayout
{
    public const double PointerRegionHeadroom = 34;
    public const double PointerRegionBottomSlop = 14;
    public const double PointerRegionSideSlop = 20;

    /// <summary>Liquid Bleed accordion width for one index at the given animated anchor blend.</summary>
    public static double ColumnWidth(
        int index,
        int primaryIndex,
        double edgeT,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Liquid Dock item index must be non-negative.");
        if (primaryIndex < -1)
            throw new ArgumentOutOfRangeException(nameof(primaryIndex), primaryIndex, "Primary index must be -1 or non-negative.");
        if (!double.IsFinite(edgeT))
            throw new ArgumentOutOfRangeException(nameof(edgeT), "Liquid Dock anchor blend must be finite.");

        return ColumnWidthUnchecked(index, primaryIndex, LiquidDockPhysics.Clamp01(edgeT), metrics);
    }

    internal static double ColumnWidthUnchecked(int index, int primaryIndex, double edge, LiquidDockMetrics metrics, int count = 0)
    {
        var scale = metrics.Scale;
        var bleedWidth = LiquidDockPhysics.Lerp(80, 74, edge);
        if (primaryIndex >= 0)
        {
            var distance = Math.Abs(index - primaryIndex);
            bleedWidth = distance == 0
                ? LiquidDockPhysics.Lerp(94, 88, edge)
                : distance == 1
                    ? LiquidDockPhysics.Lerp(81, 75, edge)
                    : LiquidDockPhysics.Lerp(77, 71.5, edge);
        }

        if (metrics.ResponsiveBleed)
        {
            var weight = 1.0;
            var weightSum = (double)count;
            if (primaryIndex >= 0 && count > 0)
            {
                var neighbours = (primaryIndex > 0 ? 1 : 0) + (primaryIndex < count - 1 ? 1 : 0);
                weightSum = 2.8 + neighbours * 1.15 + (count - 1 - neighbours) * 0.65;
                var distance = Math.Abs(index - primaryIndex);
                weight = distance == 0 ? 2.8 : distance == 1 ? 1.15 : 0.65;
            }
            bleedWidth = metrics.BleedColumnWidth / scale * weight * (count > 0 ? count / weightSum : 1);
        }

        var width = bleedWidth * scale;
        if (!double.IsFinite(width))
            throw new ArgumentOutOfRangeException(nameof(scale), "Liquid Dock column width overflowed.");
        return Math.Max(0, width);
    }

    /// <summary>Builds centered accordion target slots for <paramref name="primaryIndex"/>.</summary>
    public static LiquidDockAccordionLayout ComputeAccordion(
        int count,
        int primaryIndex,
        double edgeT,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid Dock item count must be non-negative.");
        if (primaryIndex < -1 || (count == 0 ? primaryIndex >= 0 : primaryIndex >= count))
            throw new ArgumentOutOfRangeException(nameof(primaryIndex), primaryIndex, "Primary index is outside the Liquid Dock item count.");
        if (!double.IsFinite(edgeT))
            throw new ArgumentOutOfRangeException(nameof(edgeT), "Liquid Dock anchor blend must be finite.");

        var edge = LiquidDockPhysics.Clamp01(edgeT);
        var widths = new double[count];
        var total = 0.0;
        for (var i = 0; i < count; i++)
        {
            widths[i] = ColumnWidthUnchecked(i, primaryIndex, edge, metrics, count);
            total += widths[i];
        }
        if (!double.IsFinite(total))
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid Dock total width overflowed.");

        var cursor = metrics.CenterX - total * 0.5;
        var left = cursor;
        var slots = new LiquidDockAccordionSlot[count];
        for (var i = 0; i < count; i++)
        {
            var slotLeft = cursor;
            cursor += widths[i];
            slots[i] = new LiquidDockAccordionSlot(
                i,
                slotLeft + widths[i] * 0.5,
                widths[i],
                new LiquidDockRect(slotLeft, 0, cursor, metrics.StageHeight));
        }
        if (!double.IsFinite(cursor))
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid Dock slot extent overflowed.");
        return new LiquidDockAccordionLayout(slots, left, cursor);
    }

    /// <summary>Non-hover accordion layout for the logical anchor; also the stable hit-test space.</summary>
    public static LiquidDockAccordionLayout ComputeStable(
        int count,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics)
    {
        ValidateAnchor(anchor);
        return ComputeAccordion(
            count,
            -1,
            anchor == LiquidDockAnchor.EdgeConnected ? 1 : 0,
            metrics);
    }

    /// <summary>
    /// Liquid Bleed cover under the pointer. The current cover keeps the pointer across its whole
    /// expanded width; leaving it moves to the nearest cover whose own expanded width contains the
    /// pointer, so the choice stays put once the row settles. End covers include the dock flanks.
    /// </summary>
    public static int SelectBleedCover(
        double stageX,
        int currentPrimary,
        LiquidDockAccordionLayout stableLayout,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(stableLayout);
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        ValidateAnchor(anchor);
        if (!double.IsFinite(stageX))
            throw new ArgumentOutOfRangeException(nameof(stageX), stageX, "Pointer stage X must be finite.");

        var count = stableLayout.Count;
        var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(stableLayout.TotalWidth * 0.5, edge, metrics);
        if (count == 0 || Math.Abs(stageX - metrics.CenterX) > activeHalf) return -1;

        var index = currentPrimary;
        if (index < 0 || index >= count)
        {
            index = 0;
            while (index < count - 1 && stageX >= stableLayout.Slots[index].Bounds.Right) index++;
        }

        // Walk one way only: neighbouring expanded covers overlap, so this ends at the first match.
        var direction = 0;
        while (true)
        {
            var (left, right) = ExpandedCoverBounds(index, count, edge, metrics);
            var next = stageX < left ? -1 : stageX >= right ? 1 : 0;
            if (next == 0 || next == -direction || index + next < 0 || index + next >= count) return index;
            direction = next;
            index += next;
        }
    }

    private static (double Left, double Right) ExpandedCoverBounds(int primary, int count, double edge, LiquidDockMetrics metrics)
    {
        var total = 0.0;
        var left = 0.0;
        var right = 0.0;
        for (var i = 0; i < count; i++)
        {
            if (i == primary) left = total;
            total += ColumnWidthUnchecked(i, primary, edge, metrics, count);
            if (i == primary) right = total;
        }
        var origin = metrics.CenterX - total * 0.5;
        return (origin + left, origin + right);
    }

    /// <summary>
    /// Vertical pointer-entry test using the stable target anchor and rest width.
    /// <paramref name="headroom"/> (reference DIPs) overrides the default reach above the resting dock.
    /// </summary>
    public static bool IsPointerInDock(
        double stageX,
        double stageY,
        LiquidDockAccordionLayout stableLayout,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics,
        double headroom = PointerRegionHeadroom)
    {
        ArgumentNullException.ThrowIfNull(stableLayout);
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        ValidateAnchor(anchor);
        if (!double.IsFinite(stageX) || !double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageX), "Pointer coordinates must be finite.");

        var scale = metrics.Scale;
        var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var contentHalf = stableLayout.TotalWidth * 0.5;
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(contentHalf, edge, metrics);
        var bottomY = metrics.StageHeight - LiquidDockGeometry.FloatingClearanceFor(metrics) * (1 - edge);
        var topY = bottomY - LiquidDockPhysics.Lerp(
            LiquidDockGeometry.FloatingDockHeight * scale,
            LiquidDockGeometry.EdgeHeightBleed * scale,
            edge);
        return stageY >= topY - headroom * scale
            && stageY <= metrics.StageHeight + PointerRegionBottomSlop * scale
            && stageX >= metrics.CenterX - activeHalf - PointerRegionSideSlop * scale
            && stageX <= metrics.CenterX + activeHalf + PointerRegionSideSlop * scale;
    }

    internal static bool IsInClickRows(double stageY, LiquidDockAnchor anchor, LiquidDockMetrics metrics,
        double headroom = PointerRegionHeadroom)
    {
        var scale = metrics.Scale;
        var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var bottomY = metrics.StageHeight - LiquidDockGeometry.FloatingClearanceFor(metrics) * (1 - edge);
        var topY = bottomY - LiquidDockPhysics.Lerp(
            LiquidDockGeometry.FloatingDockHeight * scale,
            LiquidDockGeometry.EdgeHeightBleed * scale,
            edge);
        return stageY >= topY - headroom * scale && stageY <= metrics.StageHeight;
    }

    internal static void ValidateAnchor(LiquidDockAnchor anchor)
    {
        if (anchor is not (LiquidDockAnchor.Floating or LiquidDockAnchor.EdgeConnected))
            throw new ArgumentOutOfRangeException(nameof(anchor), anchor, "Unknown Liquid Dock anchor.");
    }
}

/// <summary>
/// Stateful numeric Liquid Dock simulation. It ports the reference's damped springs, 128-node
/// wave field, accordion targets, stable input targets, launch ripple and shape sampling with
/// bounded delta/finite handling, scale-aware geometry and explicit settle/suspend support.
/// </summary>
public sealed class LiquidDockSimulation
{
    private struct Spring
    {
        public double Value;
        public double Velocity;
        public double Target;
        public bool IsSettled;

        public void Snap(double value)
        {
            Value = value;
            Target = value;
            Velocity = 0;
            IsSettled = true;
        }

        public bool Step(
            double target,
            double stiffness,
            double damping,
            double deltaSeconds,
            double positionTolerance,
            double velocityTolerance)
        {
            if (!double.IsFinite(target))
                target = Value;
            if (target != Target)
            {
                Target = target;
                IsSettled = false;
            }
            if (!double.IsFinite(Value) || !double.IsFinite(Velocity))
            {
                Snap(target);
                return false;
            }
            if (IsSettled) return false;

            var force = (Target - Value) * stiffness;
            var damped = Velocity * damping;
            Velocity += (force - damped) * deltaSeconds;
            Value += Velocity * deltaSeconds;
            if (!double.IsFinite(Value) || !double.IsFinite(Velocity))
            {
                Snap(target);
                return false;
            }
            if (Math.Abs(Value - Target) <= positionTolerance && Math.Abs(Velocity) <= velocityTolerance)
            {
                Value = Target;
                Velocity = 0;
                IsSettled = true;
                return false;
            }
            IsSettled = false;
            return true;
        }

        public void StopPreservingValue(double positionTolerance)
        {
            Velocity = 0;
            if (Math.Abs(Value - Target) <= positionTolerance)
            {
                Value = Target;
                IsSettled = true;
            }
            else
            {
                IsSettled = false;
            }
        }
    }

    private const double SweepDurationSeconds = 0.7;
    // A launch surge keeps its own timing and spring whatever the hover style.
    private const double LaunchWaveSeconds = 1;

    private readonly LiquidDockMetrics _metrics;
    private readonly LiquidDockWaveField _wave;
    private readonly LiquidDockHoverRipples _ripples = new();
    private readonly double[] _rippleHeights = new double[LiquidDockPhysics.WaveNodeCount];
    private LiquidDockHoverStyle _hoverStyle = LiquidDockHoverStyle.Default;
    private double _launchWaveRemaining;

    private Spring _edge;
    private Spring _contentHalf;
    private Spring _focus;
    private Spring[] _itemX = [];
    private Spring[] _itemWidth = [];
    private Spring[] _itemHover = [];
    private Spring[] _itemTitle = [];
    private double[] _itemSweep = [];
    private double[] _targetWidths = [];
    private double[] _targetCenters = [];
    private double[] _rowLefts = [];
    private double[] _rowRights = [];

    private int _count;
    private LiquidDockAnchor _anchor;
    private LiquidDockAccordionLayout _stableLayout = null!;
    private int _primaryIndex = -1;
    private int _focusedIndex = -1;
    private bool _pointerActive;
    private double _pointerX;
    private double _pointerY;
    private bool _suspended;
    private bool _needsStep;

    public LiquidDockSimulation(
        int count,
        LiquidDockMetrics? metrics = null,
        LiquidDockAnchor anchor = LiquidDockAnchor.EdgeConnected)
    {
        _metrics = metrics ?? LiquidDockMetrics.Default;
        _metrics.Validate();
        LiquidDockLayout.ValidateAnchor(anchor);
        _anchor = anchor;
        _wave = new LiquidDockWaveField(_metrics.Scale);
        Reset(count);
    }

    public LiquidDockMetrics Metrics => _metrics;
    public LiquidDockWaveField Wave => _wave;
    public int Count => _count;
    public int PrimaryIndex => _primaryIndex;
    public int FocusedIndex => _focusedIndex;
    public bool PointerActive => _pointerActive;
    public double PointerX => _pointerX;
    public double PointerY => _pointerY;
    public bool IsSuspended => _suspended;
    public bool IsSettled => _suspended || (!_needsStep && AllSpringsSettled());

    /// <summary>How covers and surface react to hover/focus; changing it eases from the current pose.</summary>
    public LiquidDockHoverStyle HoverStyle
    {
        get => _hoverStyle;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_hoverStyle == value) return;
            _hoverStyle = value;
            EndHoverEffects();
            _needsStep = true;
        }
    }

    private void EndHoverEffects()
    {
        _ripples.Clear();
        _wave.SetOverlay(null);
        Array.Fill(_itemSweep, 1);
    }

    private void SetPrimary(int index)
    {
        if (index == _primaryIndex) return;
        _primaryIndex = index;
        if (index < 0 || index >= _count) return;
        if (_hoverStyle.RippleAmplitude > 0) _ripples.Start(_itemX[index].Value);
        // Returning to a cover whose band is still crossing lets it finish instead of jumping back.
        if (_hoverStyle.SweepOpacity > 0 && _itemSweep[index] >= 1) _itemSweep[index] = 0;
    }

    public LiquidDockAnchor Anchor
    {
        get => _anchor;
        set
        {
            LiquidDockLayout.ValidateAnchor(value);
            if (_anchor == value) return;
            _anchor = value;
            RebuildStableLayout();
            ResolvePrimaryFromInput();
            _needsStep = true;
        }
    }

    /// <summary>Restores a settled rest state for a new (or the same) item count.</summary>
    public void Reset() => Reset(_count);

    public void Reset(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid Dock item count must be non-negative.");
        _count = count;
        var edgeTarget = _anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        _edge.Snap(edgeTarget);
        _focus.Snap(_metrics.CenterX);
        _wave.Reset();

        _itemX = new Spring[count];
        _itemWidth = new Spring[count];
        _itemHover = new Spring[count];
        _itemTitle = new Spring[count];
        _itemSweep = new double[count];
        EndHoverEffects();
        _launchWaveRemaining = 0;
        _targetWidths = new double[count];
        _targetCenters = new double[count];
        _rowLefts = new double[count];
        _rowRights = new double[count];

        var rest = LiquidDockLayout.ComputeAccordion(count, -1, edgeTarget, _metrics);
        _stableLayout = rest;
        _contentHalf.Snap(rest.TotalWidth * 0.5);
        for (var i = 0; i < count; i++)
        {
            _itemX[i].Snap(rest.Slots[i].CenterX);
            _itemWidth[i].Snap(rest.Slots[i].Width);
            _itemHover[i].Snap(0);
            _itemTitle[i].Snap(0);
            _targetWidths[i] = rest.Slots[i].Width;
            _targetCenters[i] = rest.Slots[i].CenterX;
        }

        _primaryIndex = -1;
        _focusedIndex = -1;
        _pointerActive = false;
        _pointerX = _metrics.CenterX;
        _pointerY = _metrics.StageHeight;
        _suspended = false;
        _needsStep = false;
    }

    public void Suspend()
    {
        if (_suspended) return;
        _suspended = true;
        var scale = _metrics.Scale;
        var positionTolerance = LiquidDockPhysics.ScaledPositionTolerance * scale;
        _edge.StopPreservingValue(LiquidDockPhysics.DimensionlessPositionTolerance);
        _contentHalf.StopPreservingValue(positionTolerance);
        _focus.StopPreservingValue(positionTolerance);
        for (var i = 0; i < _count; i++)
        {
            _itemX[i].StopPreservingValue(positionTolerance);
            _itemWidth[i].StopPreservingValue(positionTolerance);
            _itemHover[i].StopPreservingValue(LiquidDockPhysics.DimensionlessPositionTolerance);
            _itemTitle[i].StopPreservingValue(LiquidDockPhysics.DimensionlessPositionTolerance);
        }
        _wave.ZeroVelocity();
        EndHoverEffects();
    }

    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        _needsStep = _needsStep || !AllSpringsSettled();
    }

    /// <summary>Updates pointer state and the stable pointer target (no animation step required).</summary>
    public void UpdatePointer(double stageX, double stageY)
    {
        if (!double.IsFinite(stageX) || !double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageX), "Pointer coordinates must be finite.");
        _pointerX = stageX;
        _pointerY = stageY;
        var inside = LiquidDockLayout.IsPointerInDock(
            stageX,
            stageY,
            _stableLayout,
            _anchor,
            _metrics,
            PointerHeadroom);
        _pointerActive = inside;
        if (inside) _focusedIndex = -1;
        ResolvePrimaryFromInput();
        _needsStep = true;
    }

    public void ClearPointer()
    {
        _pointerActive = false;
        ResolvePrimaryFromInput();
        _needsStep = true;
    }

    public void FocusNext()
    {
        _pointerActive = false;
        if (_count == 0)
        {
            _focusedIndex = -1;
        }
        else if (_focusedIndex < 0)
        {
            _focusedIndex = 0;
        }
        else
        {
            _focusedIndex = (_focusedIndex + 1) % _count;
        }
        ResolvePrimaryFromInput();
        _needsStep = true;
    }

    public void FocusPrevious()
    {
        _pointerActive = false;
        if (_count == 0)
        {
            _focusedIndex = -1;
        }
        else if (_focusedIndex <= 0)
        {
            _focusedIndex = _count - 1;
        }
        else
        {
            _focusedIndex--;
        }
        ResolvePrimaryFromInput();
        _needsStep = true;
    }

    public void SetFocus(int? index)
    {
        if (index is { } value)
        {
            if (value < 0 || value >= _count)
                throw new ArgumentOutOfRangeException(nameof(index), index, "Focus index is outside the Liquid Dock item count.");
            _focusedIndex = value;
        }
        else
        {
            _focusedIndex = -1;
        }
        _pointerActive = false;
        ResolvePrimaryFromInput();
        _needsStep = true;
    }

    public void ClearFocus()
    {
        _focusedIndex = -1;
        if (!_pointerActive)
        {
            SetPrimary(-1);
            _needsStep = true;
        }
    }

    /// <summary>Index activated by Enter/Space on keyboard focus, or -1 when nothing is focused.</summary>
    public int ActivateFocused() =>
        _focusedIndex >= 0 && _focusedIndex < _count ? _focusedIndex : -1;

    /// <summary>Click hit test matching the hover target, returning an item index or -1.</summary>
    public int HitTest(double stageX, double stageY)
    {
        if (!double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageY), stageY, "Hit-test coordinates must be finite.");
        var index = SelectPointerTarget(stageX);
        return LiquidDockLayout.IsInClickRows(stageY, _anchor, _metrics, PointerHeadroom) ? index : -1;
    }

    /// <summary>Non-mutating pointer target at the supplied coordinates, or -1 outside the dock.</summary>
    public int PointerTargetAt(double stageX, double stageY)
    {
        if (!LiquidDockLayout.IsPointerInDock(stageX, stageY, _stableLayout, _anchor, _metrics, PointerHeadroom))
            return -1;
        return SelectPointerTarget(stageX);
    }

    // An open Bleed cover rises above the resting dock and keeps the pointer up to its raised top.
    private double PointerHeadroom => _primaryIndex >= 0
        ? Math.Max(LiquidDockLayout.PointerRegionHeadroom,
            _hoverStyle.PeakHeight(_metrics, _anchor == LiquidDockAnchor.EdgeConnected ? 1 : 0) / _metrics.Scale)
        : LiquidDockLayout.PointerRegionHeadroom;

    private int SelectPointerTarget(double stageX) =>
        LiquidDockLayout.SelectBleedCover(stageX, _primaryIndex, _stableLayout, _anchor, _metrics);

    public void InjectLaunchRipple(int index)
    {
        if (index < 0 || index >= _count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Launch ripple index is outside the Liquid Dock item count.");
        var edge = LiquidDockPhysics.Clamp01(_edge.Value);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, edge, _metrics);
        _wave.InjectRipple(
            _itemX[index].Value,
            _metrics.CenterX - activeHalf,
            _metrics.CenterX + activeHalf);
        _launchWaveRemaining = LaunchWaveSeconds;
        _needsStep = true;
    }

    public void InjectLaunchImpulse(int index, double strength, double upwardBias = 1.0, double widthScale = 1.0)
    {
        if (index < 0 || index >= _count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Launch impulse index is outside the Liquid Dock item count.");
        var edge = LiquidDockPhysics.Clamp01(_edge.Value);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, edge, _metrics);
        _wave.InjectLaunchImpulse(
            _itemX[index].Value,
            _metrics.CenterX - activeHalf,
            _metrics.CenterX + activeHalf,
            strength,
            upwardBias,
            widthScale);
        _launchWaveRemaining = LaunchWaveSeconds;
        _needsStep = true;
    }

    public void InjectRippleAt(double centerX)
    {
        if (!double.IsFinite(centerX))
            throw new ArgumentOutOfRangeException(nameof(centerX), centerX, "Ripple center must be finite.");
        var edge = LiquidDockPhysics.Clamp01(_edge.Value);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, edge, _metrics);
        _wave.InjectRipple(centerX, _metrics.CenterX - activeHalf, _metrics.CenterX + activeHalf);
        _needsStep = true;
    }

    /// <summary>
    /// Advances all Liquid Dock springs and the wave field by a bounded delta. Returns true while
    /// another animation frame is needed; settled and suspended simulations return false without
    /// changing their snapshot.
    /// </summary>
    public bool Step(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Liquid Dock elapsed time must be non-negative.");
        if (_suspended) return false;

        var deltaSeconds = Math.Min(elapsed.TotalSeconds, LiquidDockPhysics.MaximumDeltaSeconds);
        var hoverSeconds = deltaSeconds * _hoverStyle.Speed;
        // Faster styles take several bounded steps, keeping the explicit springs stable.
        var substeps = Math.Max(1, (int)Math.Ceiling(hoverSeconds / LiquidDockPhysics.MaximumDeltaSeconds - 1e-9));
        for (var i = 0; i < substeps; i++) StepOnce(deltaSeconds / substeps, hoverSeconds / substeps);
        _needsStep = !AllSpringsSettled();
        return _needsStep;
    }

    private void StepOnce(double deltaSeconds, double hoverSeconds)
    {
        var style = _hoverStyle;
        var scale = _metrics.Scale;
        var positionTolerance = LiquidDockPhysics.ScaledPositionTolerance * scale;
        var velocityTolerance = LiquidDockPhysics.ScaledVelocityTolerance * scale;
        var parameterPositionTolerance = LiquidDockPhysics.DimensionlessPositionTolerance;
        var parameterVelocityTolerance = LiquidDockPhysics.DimensionlessVelocityTolerance;

        var edgeTarget = _anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        _edge.Step(edgeTarget, 170 * 0.85, 21 * 1.02, deltaSeconds, parameterPositionTolerance, parameterVelocityTolerance);
        var edgeT = LiquidDockPhysics.Clamp01(_edge.Value);

        var totalTargetWidth = 0.0;
        for (var i = 0; i < _count; i++)
        {
            var width = LiquidDockLayout.ColumnWidthUnchecked(i, _primaryIndex, edgeT, _metrics, _count);
            _targetWidths[i] = width;
            totalTargetWidth += width;
        }
        var cursor = _metrics.CenterX - totalTargetWidth * 0.5;
        for (var i = 0; i < _count; i++)
        {
            _targetCenters[i] = cursor + _targetWidths[i] * 0.5;
            cursor += _targetWidths[i];
        }

        var widthStiffness = 170 * style.WidthStiffness;
        var widthDamping = 21 * style.WidthDamping;
        if (style.IsInstant) _contentHalf.Snap(totalTargetWidth * 0.5);
        _contentHalf.Step(totalTargetWidth * 0.5, widthStiffness, widthDamping, hoverSeconds, positionTolerance, velocityTolerance);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, edgeT, _metrics);
        var activeLeft = _metrics.CenterX - activeHalf;
        var activeRight = _metrics.CenterX + activeHalf;

        var waveActive = _primaryIndex >= 0 && _primaryIndex < _count;
        if (waveActive)
        {
            var primaryX = _itemX[_primaryIndex].Value;
            var rawFocus = _pointerActive
                ? LiquidDockPhysics.Lerp(_pointerX, primaryX, 0.34)
                : primaryX;
            var clampedFocus = LiquidDockPhysics.Clamp(
                rawFocus,
                activeLeft + 24 * scale,
                activeRight - 24 * scale);
            _focus.Step(clampedFocus, 210, 24, hoverSeconds, positionTolerance, velocityTolerance);
        }

        var peakHeight = style.PeakHeight(_metrics, edgeT);
        var sigma = LiquidDockGeometry.Sigma(_metrics) * style.SigmaScale;
        if (_launchWaveRemaining > 0)
        {
            _launchWaveRemaining -= deltaSeconds;
            _wave.Step(deltaSeconds, activeLeft, activeRight, waveActive, _focus.Value, peakHeight, sigma);
        }
        else
        {
            _wave.Step(hoverSeconds, activeLeft, activeRight, waveActive, _focus.Value, peakHeight, sigma,
                style.WaveAttract, style.WaveDamping);
        }
        AdvanceRipples(hoverSeconds, activeLeft, activeRight);

        for (var i = 0; i < _count; i++)
        {
            var hoverTarget = i == _primaryIndex ? 1.0 : 0.0;
            if (style.IsInstant)
            {
                _itemX[i].Snap(_targetCenters[i]);
                _itemWidth[i].Snap(_targetWidths[i]);
                _itemHover[i].Snap(hoverTarget);
                _itemTitle[i].Snap(hoverTarget);
                continue;
            }
            _itemX[i].Step(_targetCenters[i], widthStiffness, widthDamping, hoverSeconds, positionTolerance, velocityTolerance);
            _itemWidth[i].Step(_targetWidths[i], widthStiffness, widthDamping, hoverSeconds, positionTolerance, velocityTolerance);
            _itemHover[i].Step(hoverTarget, 170 * 1.15 * style.FadeStiffness, 21 * 1.05 * style.FadeDamping, hoverSeconds,
                parameterPositionTolerance, parameterVelocityTolerance);
            _itemTitle[i].Step(hoverTarget, 170 * 1.2 * style.FadeStiffness, 21 * 1.05 * style.FadeDamping, hoverSeconds,
                parameterPositionTolerance, parameterVelocityTolerance);
            if (_itemSweep[i] < 1) _itemSweep[i] = Math.Min(1, _itemSweep[i] + hoverSeconds / SweepDurationSeconds);
        }
    }

    private void AdvanceRipples(double seconds, double activeLeft, double activeRight)
    {
        if (!_ripples.IsActive) return;
        _ripples.Advance(seconds);
        if (!_ripples.IsActive)
        {
            _wave.SetOverlay(null);
            return;
        }
        var scale = _metrics.Scale;
        var amplitude = _hoverStyle.RippleAmplitude * scale;
        for (var i = 0; i < _rippleHeights.Length; i++)
        {
            var x = LiquidDockPhysics.Lerp(activeLeft, activeRight, i / (double)(_rippleHeights.Length - 1));
            _rippleHeights[i] = _ripples.Evaluate(x, amplitude, scale);
        }
        _wave.SetOverlay(_rippleHeights);
    }

    /// <summary>Builds a complete renderer-facing numeric snapshot without allocating motion state.</summary>
    public LiquidDockSnapshot Snapshot()
    {
        var edgeT = LiquidDockPhysics.Clamp01(_edge.Value);
        var contentHalf = _contentHalf.Value;
        var shape = LiquidDockGeometry.BuildShape(_metrics, edgeT, contentHalf, _wave);
        // Slot dividers are drawn up to this height, so it has to cover the style's tallest crest.
        var tallestCrest = _hoverStyle.PeakHeight(_metrics, edgeT) * _hoverStyle.Overshoot + _hoverStyle.RippleAmplitude * _metrics.Scale;
        if (tallestCrest > shape.PeakHeight) shape = shape with { PeakHeight = tallestCrest };
        var targetLayout = LiquidDockLayout.ComputeAccordion(_count, _primaryIndex, edgeT, _metrics);
        var items = new LiquidDockItemSnapshot[_count];
        if (_count > 0)
        {
            var scale = _metrics.Scale;
            var center = _metrics.CenterX;
            var hEdge = LiquidDockGeometry.EdgeHeight(_metrics);
            var peakHeight = LiquidDockGeometry.PeakHeight(_metrics);
            var dropHalf = LiquidDockGeometry.DropHalfWidth(contentHalf, _metrics);
            var bottomY = shape.DockBottomY;
            var floatingTopY = shape.FloatingShapeTopY;
            var floatingHeight = shape.FloatingDockHeight;
            var activeLeft = shape.ActiveBounds.Left;
            var activeRight = shape.ActiveBounds.Right;
            var minimumDropSpan = Math.Max(scale, dropHalf);
            var minimumPeak = Math.Max(scale, peakHeight);

            var rowLefts = _rowLefts;
            var rowRights = _rowRights;
            var rowCursor = center - contentHalf;
            var openness = 0.0;
            for (var i = 0; i < _count; i++)
            {
                var width = Math.Max(0, _itemWidth[i].Value);
                rowLefts[i] = rowCursor;
                rowCursor += width;
                rowRights[i] = rowCursor;
                openness += LiquidDockPhysics.Clamp01(_itemHover[i].Value);
            }
            // Summed, so moving between two covers does not flash the rest.
            var extraDim = _hoverStyle.ExtraDim * Math.Min(1, openness);

            for (var i = 0; i < _count; i++)
            {
                var x = _itemX[i].Value;
                var width = Math.Max(0, _itemWidth[i].Value);
                var rowLeft = rowLefts[i];
                var rowRight = rowRights[i];
                var clipLeft = i == 0 ? 0 : rowLeft;
                var clipRight = i == _count - 1 ? _metrics.StageWidth : rowRight;
                var slotWidth = Math.Max(0, clipRight - clipLeft);
                var hover = LiquidDockPhysics.Clamp01(_itemHover[i].Value);
                var uItem = LiquidDockPhysics.Clamp((x - center) / minimumDropSpan, -1, 1);
                var profile = LiquidDockGeometry.DropletProfile(uItem);
                if (_metrics.ResponsiveBleed) profile = 0.75 + 0.25 * profile;
                var localDropHeight = hEdge * profile;
                var pin = LiquidDockGeometry.PinFactor(uItem);
                var rawWave = Math.Max(0, _wave.SampleAtX(x, activeLeft, activeRight));
                var localWaveHeight = rawWave * LiquidDockPhysics.Lerp(1, pin, edgeT);
                var waveRatio = LiquidDockPhysics.Clamp(localWaveHeight / minimumPeak, 0, 1.2);

                var clipBounds = new LiquidDockRect(
                    clipLeft,
                    0,
                    clipRight,
                    _metrics.StageHeight + 10 * scale);
                var restMidY = LiquidDockPhysics.Lerp(
                    floatingTopY + floatingHeight * 0.5,
                    _metrics.StageHeight - localDropHeight * 0.5,
                    edgeT);
                var bleedScale = 1 + waveRatio * 0.06;
                var imageSpan = Math.Max(slotWidth + 32 * scale, hEdge + 68 * scale) * bleedScale;
                var imageCenterX = i == 0
                    ? rowRight - Math.Max(width * 0.5, 92 * scale)
                    : i == _count - 1
                        ? rowLeft + Math.Max(width * 0.5, 92 * scale)
                        : x;
                var localBottomDrop = Math.Min(
                    Math.Max(0, _metrics.StageHeight - bottomY),
                    localWaveHeight * LiquidDockGeometry.FloatingBleedBottomWaveFraction * (1 - edgeT));
                var itemBottomY = bottomY + localBottomDrop;
                var imageLiftShift = localWaveHeight * 0.62 * edgeT;
                var imageBounds = new LiquidDockRect(
                    imageCenterX - imageSpan * 0.5,
                    restMidY - imageSpan * 0.5 - imageLiftShift,
                    imageCenterX + imageSpan * 0.5,
                    restMidY + imageSpan * 0.5 - imageLiftShift);
                var scrimBounds = new LiquidDockRect(
                    clipLeft,
                    itemBottomY - 52 * scale,
                    clipRight,
                    itemBottomY + 6 * scale);
                var titleOpacity = LiquidDockPhysics.Clamp01(_itemTitle[i].Value);
                var titleX = x;
                var titleY = itemBottomY - 10 * scale + (1 - titleOpacity) * 4 * scale;

                var targetSlot = targetLayout.Slots[i];
                items[i] = new LiquidDockItemSnapshot(
                    i,
                    x,
                    width,
                    targetSlot.CenterX,
                    targetSlot.Width,
                    new LiquidDockRect(rowLeft, 0, rowRight, _metrics.StageHeight),
                    clipBounds,
                    targetSlot.Bounds,
                    imageBounds,
                    scrimBounds,
                    hover,
                    0.3 * (1 - hover),
                    hover * 0.95,
                    titleX,
                    titleY,
                    titleOpacity,
                    localWaveHeight,
                    waveRatio)
                {
                    SweepProgress = _itemSweep[i],
                    // Fades with the cover, so leaving mid-crossing does not cut the band off.
                    SweepOpacity = _itemSweep[i] < 1 ? _hoverStyle.SweepOpacity * hover : 0,
                    ExtraDim = extraDim * (1 - hover)
                };
            }
        }

        return new LiquidDockSnapshot(
            _count,
            _metrics,
            _primaryIndex,
            _focusedIndex,
            _pointerActive,
            _pointerX,
            _pointerY,
            _suspended,
            IsSettled,
            shape,
            _stableLayout,
            targetLayout,
            items);
    }

    private void RebuildStableLayout()
    {
        _stableLayout = LiquidDockLayout.ComputeStable(_count, _anchor, _metrics);
    }

    private void ResolvePrimaryFromInput()
    {
        if (_pointerActive)
        {
            SetPrimary(SelectPointerTarget(_pointerX));
        }
        else
        {
            SetPrimary(_focusedIndex >= 0 && _focusedIndex < _count ? _focusedIndex : -1);
        }
    }

    private bool AllSpringsSettled()
    {
        if (!_edge.IsSettled || !_contentHalf.IsSettled || !_wave.IsSettled || _ripples.IsActive)
            return false;
        if (_primaryIndex >= 0 && _primaryIndex < _count && !_focus.IsSettled)
            return false;
        for (var i = 0; i < _count; i++)
        {
            if (!_itemX[i].IsSettled || !_itemWidth[i].IsSettled ||
                !_itemHover[i].IsSettled || !_itemTitle[i].IsSettled || _itemSweep[i] < 1)
                return false;
        }
        return true;
    }
}
