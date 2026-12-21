namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>Reference cover presentation: round medallion circles or full-width liquid bleed.</summary>
public enum LiquidDockCoverStyle
{
    Circles = 0,
    LiquidBleed = 1
}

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
/// follow the animated row/bleed clip; <see cref="ImageBounds"/>, medallion and label fields
/// mirror the reference renderer math; <see cref="TargetBounds"/> is the stable accordion target
/// for the current primary index.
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
    double MedallionX,
    double MedallionY,
    double MedallionScale,
    double LocalWaveHeight,
    double WaveRatio);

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
/// Pure accordion and hit-testing math plus the stateful Liquid Dock simulation. Circles select
/// from the stable, non-hover layout. Liquid Bleed selects from the settled expanded layout so the
/// open cover owns its full width. Neither uses animated positions, so targets cannot oscillate
/// with spring motion.
/// </summary>
public static class LiquidDockLayout
{
    public const double PointerReachMinimum = 44;
    public const double PointerReachFraction = 0.65;
    public const double ClickReachMinimum = 36;
    public const double ClickReachFraction = 0.56;
    public const double PointerRegionHeadroom = 34;
    public const double PointerRegionBottomSlop = 14;
    public const double PointerRegionSideSlop = 20;

    /// <summary>Reference accordion width for one index at the given animated style blends.</summary>
    public static double ColumnWidth(
        int index,
        int primaryIndex,
        double modeT,
        double edgeT,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Liquid Dock item index must be non-negative.");
        if (primaryIndex < -1)
            throw new ArgumentOutOfRangeException(nameof(primaryIndex), primaryIndex, "Primary index must be -1 or non-negative.");
        if (!double.IsFinite(modeT) || !double.IsFinite(edgeT))
            throw new ArgumentOutOfRangeException(nameof(modeT), "Liquid Dock mode blends must be finite.");

        var mode = LiquidDockPhysics.Clamp01(modeT);
        var edge = LiquidDockPhysics.Clamp01(edgeT);
        return ColumnWidthUnchecked(index, primaryIndex, mode, edge, metrics);
    }

    internal static double ColumnWidthUnchecked(int index, int primaryIndex, double mode, double edge, LiquidDockMetrics metrics, int count = 0)
    {
        var scale = metrics.Scale;
        var bleedWidth = LiquidDockPhysics.Lerp(80, 74, edge);
        var circleWidth = LiquidDockPhysics.Lerp(70, 68, edge);
        if (primaryIndex >= 0)
        {
            var distance = Math.Abs(index - primaryIndex);
            bleedWidth = distance == 0
                ? LiquidDockPhysics.Lerp(94, 88, edge)
                : distance == 1
                    ? LiquidDockPhysics.Lerp(81, 75, edge)
                    : LiquidDockPhysics.Lerp(77, 71.5, edge);
            circleWidth = distance == 0
                ? LiquidDockPhysics.Lerp(78, 76, edge)
                : distance == 1
                    ? LiquidDockPhysics.Lerp(71, 69, edge)
                    : LiquidDockPhysics.Lerp(68.5, 66.5, edge);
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

        var width = (circleWidth * (1 - mode) + bleedWidth * mode) * scale;
        if (!double.IsFinite(width))
            throw new ArgumentOutOfRangeException(nameof(scale), "Liquid Dock column width overflowed.");
        return Math.Max(0, width);
    }

    /// <summary>Builds centered accordion target slots for <paramref name="primaryIndex"/>.</summary>
    public static LiquidDockAccordionLayout ComputeAccordion(
        int count,
        int primaryIndex,
        double modeT,
        double edgeT,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Liquid Dock item count must be non-negative.");
        if (primaryIndex < -1 || (count == 0 ? primaryIndex >= 0 : primaryIndex >= count))
            throw new ArgumentOutOfRangeException(nameof(primaryIndex), primaryIndex, "Primary index is outside the Liquid Dock item count.");
        if (!double.IsFinite(modeT) || !double.IsFinite(edgeT))
            throw new ArgumentOutOfRangeException(nameof(modeT), "Liquid Dock mode blends must be finite.");

        var mode = LiquidDockPhysics.Clamp01(modeT);
        var edge = LiquidDockPhysics.Clamp01(edgeT);
        var widths = new double[count];
        var total = 0.0;
        for (var i = 0; i < count; i++)
        {
            widths[i] = ColumnWidthUnchecked(i, primaryIndex, mode, edge, metrics, count);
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

    /// <summary>Non-hover accordion layout for the logical style/anchor; also the stable hit-test space.</summary>
    public static LiquidDockAccordionLayout ComputeStable(
        int count,
        LiquidDockCoverStyle coverStyle,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics)
    {
        ValidateStyle(coverStyle);
        ValidateAnchor(anchor);
        return ComputeAccordion(
            count,
            -1,
            coverStyle == LiquidDockCoverStyle.LiquidBleed ? 1 : 0,
            anchor == LiquidDockAnchor.EdgeConnected ? 1 : 0,
            metrics);
    }

    /// <summary>Nearest stable column for pointer movement using the reference proximity threshold.</summary>
    public static int SelectPointerTarget(
        double stageX,
        LiquidDockAccordionLayout stableLayout,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(stableLayout);
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        if (!double.IsFinite(stageX))
            throw new ArgumentOutOfRangeException(nameof(stageX), stageX, "Pointer stage X must be finite.");

        var best = -1;
        var bestDistance = double.PositiveInfinity;
        var scale = metrics.Scale;
        foreach (var slot in stableLayout.Slots)
        {
            var distance = Math.Abs(stageX - slot.CenterX);
            var reach = Math.Max(PointerReachMinimum * scale, slot.Width * PointerReachFraction);
            if (distance < bestDistance && distance < reach)
            {
                bestDistance = distance;
                best = slot.Index;
            }
        }
        return best;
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
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(stableLayout.TotalWidth * 0.5, 1, edge, metrics);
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
            total += ColumnWidthUnchecked(i, primary, 1, edge, metrics, count);
            if (i == primary) right = total;
        }
        var origin = metrics.CenterX - total * 0.5;
        return (origin + left, origin + right);
    }

    /// <summary>
    /// Vertical pointer-entry test using the stable target style/anchor and rest width.
    /// <paramref name="headroom"/> (reference DIPs) overrides the default reach above the resting dock.
    /// </summary>
    public static bool IsPointerInDock(
        double stageX,
        double stageY,
        LiquidDockAccordionLayout stableLayout,
        LiquidDockCoverStyle coverStyle,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics,
        double headroom = PointerRegionHeadroom)
    {
        ArgumentNullException.ThrowIfNull(stableLayout);
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        ValidateStyle(coverStyle);
        ValidateAnchor(anchor);
        if (!double.IsFinite(stageX) || !double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageX), "Pointer coordinates must be finite.");

        var scale = metrics.Scale;
        var mode = coverStyle == LiquidDockCoverStyle.LiquidBleed ? 1.0 : 0.0;
        var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var contentHalf = stableLayout.TotalWidth * 0.5;
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(contentHalf, mode, edge, metrics);
        var bottomY = metrics.StageHeight - LiquidDockGeometry.FloatingClearance * scale * (1 - edge);
        var topY = bottomY - LiquidDockPhysics.Lerp(
            LiquidDockGeometry.FloatingDockHeight * scale,
            LiquidDockGeometry.EdgeHeightCircles * scale,
            edge);
        return stageY >= topY - headroom * scale
            && stageY <= metrics.StageHeight + PointerRegionBottomSlop * scale
            && stageX >= metrics.CenterX - activeHalf - PointerRegionSideSlop * scale
            && stageX <= metrics.CenterX + activeHalf + PointerRegionSideSlop * scale;
    }

    /// <summary>Click/direct activation hit test using stable columns and reference click reach.</summary>
    public static int HitTest(
        double stageX,
        double stageY,
        LiquidDockAccordionLayout stableLayout,
        LiquidDockCoverStyle coverStyle,
        LiquidDockAnchor anchor,
        LiquidDockMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(stableLayout);
        ArgumentNullException.ThrowIfNull(metrics);
        metrics.Validate();
        ValidateStyle(coverStyle);
        ValidateAnchor(anchor);
        if (!double.IsFinite(stageX) || !double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageX), "Hit-test coordinates must be finite.");

        var scale = metrics.Scale;
        if (!IsInClickRows(stageY, anchor, metrics)) return -1;

        var best = -1;
        var bestDistance = double.PositiveInfinity;
        foreach (var slot in stableLayout.Slots)
        {
            var distance = Math.Abs(stageX - slot.CenterX);
            var reach = Math.Max(ClickReachMinimum * scale, slot.Width * ClickReachFraction);
            if (distance < bestDistance && distance < reach)
            {
                bestDistance = distance;
                best = slot.Index;
            }
        }
        return best;
    }

    internal static bool IsInClickRows(double stageY, LiquidDockAnchor anchor, LiquidDockMetrics metrics,
        double headroom = PointerRegionHeadroom)
    {
        var scale = metrics.Scale;
        var edge = anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var bottomY = metrics.StageHeight - LiquidDockGeometry.FloatingClearance * scale * (1 - edge);
        var topY = bottomY - LiquidDockPhysics.Lerp(
            LiquidDockGeometry.FloatingDockHeight * scale,
            LiquidDockGeometry.EdgeHeightCircles * scale,
            edge);
        return stageY >= topY - headroom * scale && stageY <= metrics.StageHeight;
    }

    internal static void ValidateStyle(LiquidDockCoverStyle coverStyle)
    {
        if (coverStyle is not (LiquidDockCoverStyle.Circles or LiquidDockCoverStyle.LiquidBleed))
            throw new ArgumentOutOfRangeException(nameof(coverStyle), coverStyle, "Unknown Liquid Dock cover style.");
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

    private readonly LiquidDockMetrics _metrics;
    private readonly LiquidDockWaveField _wave;

    private Spring _mode;
    private Spring _edge;
    private Spring _contentHalf;
    private Spring _focus;
    private Spring[] _itemX = [];
    private Spring[] _itemWidth = [];
    private Spring[] _itemHover = [];
    private Spring[] _itemTitle = [];
    private double[] _targetWidths = [];
    private double[] _targetCenters = [];
    private double[] _rowLefts = [];
    private double[] _rowRights = [];

    private int _count;
    private LiquidDockCoverStyle _coverStyle;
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
        LiquidDockCoverStyle coverStyle = LiquidDockCoverStyle.LiquidBleed,
        LiquidDockAnchor anchor = LiquidDockAnchor.EdgeConnected)
    {
        _metrics = metrics ?? LiquidDockMetrics.Default;
        _metrics.Validate();
        LiquidDockLayout.ValidateStyle(coverStyle);
        LiquidDockLayout.ValidateAnchor(anchor);
        _coverStyle = coverStyle;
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

    public LiquidDockCoverStyle CoverStyle
    {
        get => _coverStyle;
        set
        {
            LiquidDockLayout.ValidateStyle(value);
            if (_coverStyle == value) return;
            _coverStyle = value;
            RebuildStableLayout();
            ResolvePrimaryFromInput();
            _needsStep = true;
        }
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
        var modeTarget = _coverStyle == LiquidDockCoverStyle.LiquidBleed ? 1.0 : 0.0;
        var edgeTarget = _anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        _mode.Snap(modeTarget);
        _edge.Snap(edgeTarget);
        _focus.Snap(_metrics.CenterX);
        _wave.Reset();

        _itemX = new Spring[count];
        _itemWidth = new Spring[count];
        _itemHover = new Spring[count];
        _itemTitle = new Spring[count];
        _targetWidths = new double[count];
        _targetCenters = new double[count];
        _rowLefts = new double[count];
        _rowRights = new double[count];

        var rest = LiquidDockLayout.ComputeAccordion(count, -1, modeTarget, edgeTarget, _metrics);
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
        _mode.StopPreservingValue(LiquidDockPhysics.DimensionlessPositionTolerance);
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
            _coverStyle,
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
            _primaryIndex = -1;
            _needsStep = true;
        }
    }

    /// <summary>Index activated by Enter/Space on keyboard focus, or -1 when nothing is focused.</summary>
    public int ActivateFocused() =>
        _focusedIndex >= 0 && _focusedIndex < _count ? _focusedIndex : -1;

    /// <summary>Click hit test matching the hover target, returning an item index or -1.</summary>
    public int HitTest(double stageX, double stageY)
    {
        if (_coverStyle != LiquidDockCoverStyle.LiquidBleed)
            return LiquidDockLayout.HitTest(stageX, stageY, _stableLayout, _coverStyle, _anchor, _metrics);
        if (!double.IsFinite(stageY))
            throw new ArgumentOutOfRangeException(nameof(stageY), stageY, "Hit-test coordinates must be finite.");
        var index = SelectPointerTarget(stageX);
        return LiquidDockLayout.IsInClickRows(stageY, _anchor, _metrics, PointerHeadroom) ? index : -1;
    }

    /// <summary>Non-mutating pointer target at the supplied coordinates, or -1 outside the dock.</summary>
    public int PointerTargetAt(double stageX, double stageY)
    {
        if (!LiquidDockLayout.IsPointerInDock(stageX, stageY, _stableLayout, _coverStyle, _anchor, _metrics, PointerHeadroom))
            return -1;
        return SelectPointerTarget(stageX);
    }

    // An open Bleed cover rises above the resting dock and keeps the pointer up to its raised top.
    private double PointerHeadroom => _coverStyle == LiquidDockCoverStyle.LiquidBleed && _primaryIndex >= 0
        ? Math.Max(LiquidDockLayout.PointerRegionHeadroom, LiquidDockGeometry.PeakHeight(1, _metrics) / _metrics.Scale)
        : LiquidDockLayout.PointerRegionHeadroom;

    private int SelectPointerTarget(double stageX) => _coverStyle == LiquidDockCoverStyle.LiquidBleed
        ? LiquidDockLayout.SelectBleedCover(stageX, _primaryIndex, _stableLayout, _anchor, _metrics)
        : LiquidDockLayout.SelectPointerTarget(stageX, _stableLayout, _metrics);

    public void InjectLaunchRipple(int index)
    {
        if (index < 0 || index >= _count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Launch ripple index is outside the Liquid Dock item count.");
        var mode = LiquidDockPhysics.Clamp01(_mode.Value);
        var edge = LiquidDockPhysics.Clamp01(_edge.Value);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, mode, edge, _metrics);
        _wave.InjectRipple(
            _itemX[index].Value,
            _metrics.CenterX - activeHalf,
            _metrics.CenterX + activeHalf);
        _needsStep = true;
    }

    public void InjectRippleAt(double centerX)
    {
        if (!double.IsFinite(centerX))
            throw new ArgumentOutOfRangeException(nameof(centerX), centerX, "Ripple center must be finite.");
        var mode = LiquidDockPhysics.Clamp01(_mode.Value);
        var edge = LiquidDockPhysics.Clamp01(_edge.Value);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, mode, edge, _metrics);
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
        var scale = _metrics.Scale;
        var positionTolerance = LiquidDockPhysics.ScaledPositionTolerance * scale;
        var velocityTolerance = LiquidDockPhysics.ScaledVelocityTolerance * scale;
        var parameterPositionTolerance = LiquidDockPhysics.DimensionlessPositionTolerance;
        var parameterVelocityTolerance = LiquidDockPhysics.DimensionlessVelocityTolerance;

        var modeTarget = _coverStyle == LiquidDockCoverStyle.LiquidBleed ? 1.0 : 0.0;
        var edgeTarget = _anchor == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        _mode.Step(modeTarget, 170 * 0.9, 21 * 1.05, deltaSeconds, parameterPositionTolerance, parameterVelocityTolerance);
        _edge.Step(edgeTarget, 170 * 0.85, 21 * 1.02, deltaSeconds, parameterPositionTolerance, parameterVelocityTolerance);
        var modeT = LiquidDockPhysics.Clamp01(_mode.Value);
        var edgeT = LiquidDockPhysics.Clamp01(_edge.Value);

        var totalTargetWidth = 0.0;
        for (var i = 0; i < _count; i++)
        {
            var width = LiquidDockLayout.ColumnWidthUnchecked(i, _primaryIndex, modeT, edgeT, _metrics, _count);
            _targetWidths[i] = width;
            totalTargetWidth += width;
        }
        var cursor = _metrics.CenterX - totalTargetWidth * 0.5;
        for (var i = 0; i < _count; i++)
        {
            _targetCenters[i] = cursor + _targetWidths[i] * 0.5;
            cursor += _targetWidths[i];
        }

        _contentHalf.Step(totalTargetWidth * 0.5, 170, 21, deltaSeconds, positionTolerance, velocityTolerance);
        var activeHalf = LiquidDockGeometry.ActiveHalfWidth(_contentHalf.Value, modeT, edgeT, _metrics);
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
            _focus.Step(clampedFocus, 210, 24, deltaSeconds, positionTolerance, velocityTolerance);
        }

        var peakHeight = LiquidDockGeometry.PeakHeight(modeT, _metrics);
        var sigma = LiquidDockGeometry.Sigma(modeT, _metrics);
        _wave.Step(deltaSeconds, activeLeft, activeRight, waveActive, _focus.Value, peakHeight, sigma);

        for (var i = 0; i < _count; i++)
        {
            _itemX[i].Step(_targetCenters[i], 170, 21, deltaSeconds, positionTolerance, velocityTolerance);
            _itemWidth[i].Step(_targetWidths[i], 170, 21, deltaSeconds, positionTolerance, velocityTolerance);
            var hoverTarget = i == _primaryIndex ? 1.0 : 0.0;
            _itemHover[i].Step(hoverTarget, 170 * 1.15, 21 * 1.05, deltaSeconds,
                parameterPositionTolerance, parameterVelocityTolerance);
            _itemTitle[i].Step(hoverTarget, 170 * 1.2, 21 * 1.05, deltaSeconds,
                parameterPositionTolerance, parameterVelocityTolerance);
        }

        _needsStep = !AllSpringsSettled();
        return _needsStep;
    }

    /// <summary>Builds a complete renderer-facing numeric snapshot without allocating motion state.</summary>
    public LiquidDockSnapshot Snapshot()
    {
        var modeT = LiquidDockPhysics.Clamp01(_mode.Value);
        var edgeT = LiquidDockPhysics.Clamp01(_edge.Value);
        var contentHalf = _contentHalf.Value;
        var shape = LiquidDockGeometry.BuildShape(_metrics, modeT, edgeT, contentHalf, _wave);
        var targetLayout = LiquidDockLayout.ComputeAccordion(_count, _primaryIndex, modeT, edgeT, _metrics);
        var items = new LiquidDockItemSnapshot[_count];
        if (_count > 0)
        {
            var scale = _metrics.Scale;
            var center = _metrics.CenterX;
            var hEdge = LiquidDockGeometry.EdgeHeight(modeT, _metrics);
            var peakHeight = LiquidDockGeometry.PeakHeight(modeT, _metrics);
            var dropHalf = LiquidDockGeometry.DropHalfWidth(contentHalf, _metrics, modeT);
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
            for (var i = 0; i < _count; i++)
            {
                var width = Math.Max(0, _itemWidth[i].Value);
                rowLefts[i] = rowCursor;
                rowCursor += width;
                rowRights[i] = rowCursor;
            }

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
                if (_metrics.ResponsiveBleed) profile = modeT * 0.75 + (1 - modeT * 0.75) * profile;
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
                var imageBounds = new LiquidDockRect(
                    imageCenterX - imageSpan * 0.5,
                    restMidY - imageSpan * 0.5 - localWaveHeight * 0.62,
                    imageCenterX + imageSpan * 0.5,
                    restMidY + imageSpan * 0.5 - localWaveHeight * 0.62);
                var scrimBounds = new LiquidDockRect(
                    clipLeft,
                    bottomY - 52 * scale,
                    clipRight,
                    bottomY + 6 * scale);
                var circleScale = 1 + waveRatio * 0.1;
                var edgeCircleCenterY = _metrics.StageHeight - Math.Max(30 * scale, localDropHeight * 0.53);
                var floatingCircleCenterY = floatingTopY + floatingHeight * 0.5;
                var circleCenterY = LiquidDockPhysics.Lerp(floatingCircleCenterY, edgeCircleCenterY, edgeT)
                    - localWaveHeight * 0.78;
                var titleOpacity = LiquidDockPhysics.Clamp01(_itemTitle[i].Value);
                var titleX = x;
                var titleY = bottomY - 10 * scale + (1 - titleOpacity) * 4 * scale;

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
                    x,
                    circleCenterY,
                    circleScale,
                    localWaveHeight,
                    waveRatio);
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
        _stableLayout = LiquidDockLayout.ComputeStable(_count, _coverStyle, _anchor, _metrics);
    }

    private void ResolvePrimaryFromInput()
    {
        if (_pointerActive)
        {
            _primaryIndex = SelectPointerTarget(_pointerX);
        }
        else
        {
            _primaryIndex = _focusedIndex >= 0 && _focusedIndex < _count ? _focusedIndex : -1;
        }
    }

    private bool AllSpringsSettled()
    {
        if (!_mode.IsSettled || !_edge.IsSettled || !_contentHalf.IsSettled || !_wave.IsSettled)
            return false;
        if (_primaryIndex >= 0 && _primaryIndex < _count && !_focus.IsSettled)
            return false;
        for (var i = 0; i < _count; i++)
        {
            if (!_itemX[i].IsSettled || !_itemWidth[i].IsSettled ||
                !_itemHover[i].IsSettled || !_itemTitle[i].IsSettled)
                return false;
        }
        return true;
    }
}
