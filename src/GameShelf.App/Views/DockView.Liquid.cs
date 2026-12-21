using System.Windows;
using System.Windows.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class DockView
{
    private const int LiquidWindowOverscanItems = 6;
    private const double LiquidMinimumUsableScale = 0.75;
    private const double LiquidReducedMotionSnapStepSeconds = 0.032;
    private const int LiquidReducedMotionMaximumSnapFrames = 600;

    private LiquidDockSimulation _simulation = new(0);
    private LiquidDockSnapshot? _numericSnapshot;
    private LiquidDockRenderSnapshot? _renderSnapshot;
    private LiquidDockMetrics _metrics = LiquidDockMetrics.Default;
    private LiquidDockCoverStyle _coverStyle = LiquidDockCoverStyle.LiquidBleed;
    private LiquidDockAnchor _anchorStyle = LiquidDockAnchor.EdgeConnected;
    private DockAnchorMode _anchorMode = DockAnchorMode.EdgeConnected;
    private DockCoverMode _coverMode = DockCoverMode.LiquidBleed;
    private LiquidDockRenderItem[] _windowItems = [];
    private int _windowItemsStart = -1;
    private int _windowItemsCount = -1;
    private bool _windowItemsDirty = true;
    private int _windowStart;
    private int _windowCount;
    private double _columnWidth = 74;
    private double _flankWidth = 148;
    private double _maxScroll;
    private double _scrollOffset;
    private double _shiftX;
    private double _horizontalPosition = UserSettings.DefaultDockHorizontalPosition;
    private double _stableActiveHalfWidth;
    private Size _preferredSize;
    private Size _notifiedPreferredSize = new(double.NaN, double.NaN);
    private readonly List<DockFace> _targetFacesBuffer = [];
    private readonly List<DockFace> _renderedFacesBuffer = [];
    private IReadOnlyList<DockFace> _targetFaces = [];
    private IReadOnlyList<DockFace> _renderedFaces = [];
    private bool _liquidInitialized;
    private int _syncedButtonsFirst = -1;
    private int _syncedButtonsLast = -1;
    private bool _buttonsDirty = true;
    private double _lastButtonIconSize = double.NaN;
    private Rect? _lastNotifiedInteractiveBounds;
    private bool _lastChromeOverflow;
    private bool _hasLastChromeOverflow;

    /// <summary>Current reference anchor mode for the live Dock surface.</summary>
    public DockAnchorMode AnchorMode
    {
        get => _anchorMode;
        set
        {
            var normalized = Enum.IsDefined(value) ? value : DockAnchorMode.EdgeConnected;
            if (_anchorMode == normalized) return;
            _anchorMode = normalized;
            _anchorStyle = normalized == DockAnchorMode.Floating
                ? LiquidDockAnchor.Floating
                : LiquidDockAnchor.EdgeConnected;
            UpdateLiquidMetricsAndWindow(resetSimulation: false, refreshStyle: true);
            RetargetLiquidMotion();
        }
    }

    /// <summary>Current reference cover mode for the live Dock surface.</summary>
    public DockCoverMode CoverMode
    {
        get => _coverMode;
        set
        {
            var normalized = Enum.IsDefined(value) ? value : DockCoverMode.LiquidBleed;
            if (_coverMode == normalized) return;
            _coverMode = normalized;
            _coverStyle = normalized == DockCoverMode.Circles
                ? LiquidDockCoverStyle.Circles
                : LiquidDockCoverStyle.LiquidBleed;
            UpdateLiquidMetricsAndWindow(resetSimulation: false, refreshStyle: true);
            RetargetLiquidMotion();
        }
    }

    /// <summary>Normalized horizontal position within the work area (0 = left, 0.5 = centered, 1 = right).</summary>
    public double HorizontalPosition
    {
        get => _horizontalPosition;
        set
        {
            var normalized = double.IsFinite(value)
                ? Math.Clamp(value, 0.0, 1.0)
                : UserSettings.DefaultDockHorizontalPosition;
            if (Math.Abs(_horizontalPosition - normalized) < 1e-6) return;
            _horizontalPosition = normalized;
            if (_liquidInitialized)
            {
                ApplyLiquidSnapshot();
                InvalidateInteractiveBounds();
            }
        }
    }

    /// <summary>Exposes the numeric simulation for focused detached checks.</summary>
    internal LiquidDockSimulation LiquidSimulation => _simulation;
    internal LiquidDockSnapshot? CurrentNumericSnapshot => _numericSnapshot;
    internal LiquidDockRenderSnapshot? CurrentRenderSnapshot => _renderSnapshot;
    internal LiquidDockMetrics LiquidMetrics => _metrics;
    internal int LiquidWindowStart => _windowStart;
    internal int LiquidWindowCount => _windowCount;

    private void InitializeLiquidSurface()
    {
        _liquidInitialized = true;
        UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
        ApplyLiquidSnapshot();
    }

    /// <summary>
    /// Recomputes the bounded stage metrics, virtualized library window and scroll extent.
    /// The simulation never owns the complete large-library row; only a bounded active window
    /// around the viewport is simulated while global scroll/focus indices stay stable.
    /// </summary>
    private void UpdateLiquidMetricsAndWindow(bool resetSimulation, bool refreshStyle)
    {
        var scale = _iconSize / LiquidDockMetrics.ReferenceIconSize;
        var desiredWidth = _availableWidth * _dockWidthPercent / 100;
        var available = double.IsFinite(_availableWidth) && _availableWidth > 0 ? _availableWidth : desiredWidth;
        if (!double.IsFinite(scale) || scale <= 0)
            scale = LiquidMinimumUsableScale;
        var effectiveIcon = scale * LiquidDockMetrics.ReferenceIconSize;
        if (!double.IsFinite(effectiveIcon) || effectiveIcon <= 0)
            effectiveIcon = Math.Max(1, UserSettings.MinimumDockIconSize * 0.5);

        var previousMetrics = _metrics;
        var previousColumnWidth = _columnWidth;
        var previousFlankWidth = _flankWidth;
        var previousScroll = _scrollOffset;
        var previousStart = _windowStart;
        var previousCount = _windowCount;
        var previousGameCount = _metricsGameCount;
        // Height determines proportional icon geometry; width independently sets the
        // scroll viewport without squeezing icons when the library or display changes.
        var stageWidth = Math.Min(desiredWidth, available);
        if (!double.IsFinite(stageWidth) || stageWidth <= 0)
            stageWidth = Math.Max(1, desiredWidth);
        var metrics = new LiquidDockMetrics
        {
            IconSize = effectiveIcon,
            StageWidth = stageWidth,
            StageHeight = LiquidDockMetrics.ReferenceStageHeight * scale,
            BleedColumnWidth = Math.Max(30 * scale, (stageWidth - 12 * scale) / Math.Max(1, _games.Count)),
            FloatingCornerRadius = _dockCornerRadius
        };
        metrics.Validate();
        _metrics = metrics;

        var totalGames = _games.Count;
        var previousWindowItemsDirty = _windowItemsDirty;
        var libraryReset = resetSimulation && (previousWindowItemsDirty || previousGameCount != totalGames);
        var modeTarget = _coverStyle == LiquidDockCoverStyle.LiquidBleed ? 1.0 : 0.0;
        var edgeTarget = _anchorStyle == LiquidDockAnchor.EdgeConnected ? 1.0 : 0.0;
        var columnWidth = LiquidDockLayout.ColumnWidth(0, -1, modeTarget, edgeTarget, metrics);
        var totalContentWidth = totalGames * columnWidth;
        var flankWidth = totalGames <= 0
            ? 0
            : Math.Max(0, LiquidDockGeometry.ActiveHalfWidth(totalContentWidth * 0.5, modeTarget, edgeTarget, metrics)
                - totalContentWidth * 0.5);
        var extentWidth = totalContentWidth + 2 * flankWidth;
        var maxScroll = totalGames <= 0 ? 0 : Math.Max(0, extentWidth - metrics.StageWidth);

        _columnWidth = columnWidth;
        _totalContentWidth = totalContentWidth;
        _flankWidth = flankWidth;
        _stableActiveHalfWidth = totalGames <= 0 ? 0 : totalContentWidth * 0.5 + flankWidth;
        _maxScroll = maxScroll;

        var focusIndex = _focusId is not null && _gameIndexes.TryGetValue(_focusId, out var focused) ? focused : -1;
        var geometryChanged = previousGameCount == totalGames && previousGameCount >= 0 &&
            (previousMetrics != metrics
             || Math.Abs(previousColumnWidth - columnWidth) > 1e-6
             || Math.Abs(previousFlankWidth - flankWidth) > 1e-6);
        var focusWasVisible = false;
        if (focusIndex >= 0 && previousColumnWidth > 0.001 && previousMetrics.StageWidth > 0)
        {
            var oldFocusCenter = (focusIndex + 0.5) * previousColumnWidth + previousFlankWidth - previousScroll;
            focusWasVisible = oldFocusCenter >= -0.5 && oldFocusCenter <= previousMetrics.StageWidth + 0.5;
        }

        if (!libraryReset && geometryChanged && previousColumnWidth > 0.001 && double.IsFinite(previousScroll))
        {
            // Keep the focused case (or the global item at the viewport centre) anchored in
            // viewport space while mode/scale changes alter the column and flank geometry.
            if (focusIndex >= 0 && focusWasVisible)
            {
                var oldFocusCenter = (focusIndex + 0.5) * previousColumnWidth + previousFlankWidth - previousScroll;
                _scrollOffset = (focusIndex + 0.5) * columnWidth + flankWidth - oldFocusCenter;
            }
            else
            {
                var contentAtCenter = previousScroll + previousMetrics.StageWidth * 0.5 - previousFlankWidth;
                var centerIndex = contentAtCenter / previousColumnWidth;
                _scrollOffset = centerIndex * columnWidth + flankWidth - metrics.StageWidth * 0.5;
            }
        }
        if (!double.IsFinite(_scrollOffset)) _scrollOffset = 0;
        _scrollOffset = Math.Clamp(_scrollOffset, 0, _maxScroll);
        if (maxScroll > 0.5 && geometryChanged && focusIndex >= 0 && focusWasVisible)
        {
            var margin = Math.Min(80 * metrics.Scale, metrics.StageWidth * 0.25);
            var focusLeft = focusIndex * columnWidth + flankWidth - _scrollOffset;
            var focusRight = (focusIndex + 1) * columnWidth + flankWidth - _scrollOffset;
            if (focusLeft < margin)
                _scrollOffset = focusIndex * columnWidth + flankWidth - margin;
            else if (focusRight > metrics.StageWidth - margin)
                _scrollOffset = (focusIndex + 1) * columnWidth + flankWidth - metrics.StageWidth + margin;
            _scrollOffset = double.IsFinite(_scrollOffset) ? Math.Clamp(_scrollOffset, 0, _maxScroll) : 0;
        }

        if (totalGames <= 0)
        {
            _windowStart = 0;
            _windowCount = 0;
            _scrollOffset = 0;
        }
        else if (_maxScroll <= 0.5)
        {
            // Small libraries simulate the complete row and use the reference centered stage.
            _windowStart = 0;
            _windowCount = totalGames;
            _scrollOffset = 0;
        }
        else
        {
            var visibleCapacity = Math.Max(1, (int)Math.Ceiling(metrics.StageWidth / Math.Max(1, columnWidth)) + 1);
            var targetWindow = Math.Min(totalGames, visibleCapacity + 2 * LiquidWindowOverscanItems);
            var leftContent = _scrollOffset - flankWidth;
            var firstVisible = Math.Clamp((int)Math.Floor(leftContent / Math.Max(0.001, columnWidth)), 0, totalGames - 1);
            var lastVisible = Math.Clamp((int)Math.Ceiling((leftContent + metrics.StageWidth) / Math.Max(0.001, columnWidth)) - 1,
                firstVisible, totalGames - 1);
            var pressedIndex = _pressedId is not null && _gameIndexes.TryGetValue(_pressedId, out var pressed) ? pressed : -1;
            var focusNear = focusIndex >= firstVisible - LiquidWindowOverscanItems
                && focusIndex <= lastVisible + LiquidWindowOverscanItems;
            var pressedNear = pressedIndex >= firstVisible - LiquidWindowOverscanItems
                && pressedIndex <= lastVisible + LiquidWindowOverscanItems;

            var previousEnd = _windowStart + _windowCount;
            var leftMargin = firstVisible == 0 ? 0 : 1;
            var rightMargin = lastVisible == totalGames - 1 ? 0 : 1;
            var focusFits = focusIndex < 0 || !focusNear
                || (focusIndex >= _windowStart + (focusIndex == 0 ? 0 : 1)
                    && focusIndex <= previousEnd - 1 - (focusIndex == totalGames - 1 ? 0 : 1));
            var pressedFits = pressedIndex < 0 || !pressedNear
                || (pressedIndex >= _windowStart + (pressedIndex == 0 ? 0 : 1)
                    && pressedIndex <= previousEnd - 1 - (pressedIndex == totalGames - 1 ? 0 : 1));
            var canKeepWindow = !libraryReset && previousGameCount == totalGames
                && _windowCount > 0 && _windowStart >= 0 && previousEnd <= totalGames
                && firstVisible >= _windowStart + leftMargin
                && lastVisible <= previousEnd - 1 - rightMargin
                && focusFits && pressedFits;
            if (!canKeepWindow)
            {
                var coverMin = firstVisible;
                var coverMax = lastVisible;
                if (focusIndex >= 0 && focusNear)
                {
                    coverMin = Math.Min(coverMin, focusIndex);
                    coverMax = Math.Max(coverMax, focusIndex);
                }
                if (pressedIndex >= 0 && pressedNear)
                {
                    coverMin = Math.Min(coverMin, pressedIndex);
                    coverMax = Math.Max(coverMax, pressedIndex);
                }
                var maxStart = Math.Max(0, totalGames - targetWindow);
                var start = Math.Clamp(firstVisible - LiquidWindowOverscanItems, 0, maxStart);
                if (coverMax >= start + targetWindow)
                    start = Math.Clamp(coverMax - targetWindow + 1, 0, maxStart);
                if (coverMin < start)
                    start = Math.Clamp(coverMin, 0, maxStart);
                if (coverMax >= start + targetWindow)
                    start = Math.Clamp(coverMax - targetWindow + 1, 0, maxStart);
                _windowStart = start;
                _windowCount = Math.Min(targetWindow, totalGames - start);
            }
        }

        var metricsChanged = previousMetrics != metrics;
        var windowChanged = previousStart != _windowStart || previousCount != _windowCount;
        var needNewSimulation = libraryReset || metricsChanged || windowChanged || _simulation.Count != _windowCount;
        if (needNewSimulation)
        {
            var previousSimulation = _simulation;
            var previousPointerActive = previousSimulation.PointerActive;
            var previousPointerX = previousSimulation.PointerX;
            var previousPointerY = previousSimulation.PointerY;
            var previousFocusedIndex = previousSimulation.FocusedIndex;
            var canMapPointer = previousPointerActive && !libraryReset && !metricsChanged
                && previousColumnWidth > 0.001 && previousCount > 0;
            var previousShiftX = canMapPointer
                ? (previousStart + previousCount * 0.5) * previousColumnWidth + previousFlankWidth - previousScroll - previousMetrics.StageWidth * 0.5
                : 0;
            var newShiftX = (_windowStart + _windowCount * 0.5) * columnWidth + flankWidth - _scrollOffset - metrics.StageWidth * 0.5;
            var snapRebase = !libraryReset && !metricsChanged && !resetSimulation && windowChanged;

            _simulation = new LiquidDockSimulation(_windowCount, metrics, _coverStyle, _anchorStyle);
            if (canMapPointer && double.IsFinite(previousShiftX) && double.IsFinite(newShiftX)
                && double.IsFinite(previousPointerX) && double.IsFinite(previousPointerY))
            {
                var viewportX = previousPointerX + previousShiftX;
                // Carry the open cover over so the pointer keeps it across its expanded width.
                var primaryLocal = previousSimulation.PrimaryIndex + previousStart - _windowStart;
                if (previousSimulation.PrimaryIndex >= 0 && primaryLocal >= 0 && primaryLocal < _windowCount)
                    _simulation.SetFocus(primaryLocal);
                _simulation.UpdatePointer(viewportX - newShiftX, previousPointerY);
                if (!_simulation.PointerActive) _simulation.ClearFocus();
            }
            else
            {
                var focusedLocal = focusIndex >= 0 ? focusIndex - _windowStart : -1;
                if (focusedLocal >= 0 && focusedLocal < _windowCount
                    && (!previousPointerActive || previousFocusedIndex >= 0))
                    _simulation.SetFocus(focusedLocal);
            }
            if (snapRebase)
            {
                for (var i = 0; i < LiquidReducedMotionMaximumSnapFrames && !_simulation.IsSettled; i++)
                    if (!_simulation.Step(TimeSpan.FromSeconds(LiquidReducedMotionSnapStepSeconds))) break;
            }
            _windowItemsDirty = true;
        }
        else if (refreshStyle)
        {
            _simulation.CoverStyle = _coverStyle;
            _simulation.Anchor = _anchorStyle;
        }

        _metricsGameCount = totalGames;
        _preferredSize = new Size(metrics.StageWidth, metrics.StageHeight);
        if (_preferredSize != _notifiedPreferredSize)
        {
            _notifiedPreferredSize = _preferredSize;
            Width = _preferredSize.Width;
            Height = _preferredSize.Height;
            PreferredSizeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private double _totalContentWidth;
    private int _metricsGameCount = -1;

    private void ApplyLiquidSnapshot()
    {
        if (!_liquidInitialized) return;
        _numericSnapshot = _simulation.Snapshot();
        var stageWidth = _metrics.StageWidth;
        var stageHeight = _metrics.StageHeight;

        if (_games.Count == 0 || _windowCount == 0)
        {
            _shiftX = 0;
            _renderSnapshot = null;
            LiquidRenderer.Update(null);
            _renderedFacesBuffer.Clear();
            _targetFacesBuffer.Clear();
            _renderedFaces = [];
            _targetFaces = [];
            SyncLiquidButtons(0, -1);
            UpdateLiquidChrome();
            NotifyInteractiveBoundsIfNeeded();
            return;
        }

        var overflow = _maxScroll > 0.5;
        if (overflow)
        {
            _shiftX = (_windowStart + _windowCount * 0.5) * _columnWidth + _flankWidth - _scrollOffset - stageWidth * 0.5;
        }
        else
        {
            // The full reference stage moves with the window; offset the visible dock inside
            // its slack so the normalized horizontal position spans the whole work area.
            var slack = Math.Max(0, stageWidth * 0.5 - _stableActiveHalfWidth);
            var horizontal = double.IsFinite(_horizontalPosition)
                ? Math.Clamp(_horizontalPosition, 0.0, 1.0)
                : UserSettings.DefaultDockHorizontalPosition;
            _shiftX = slack * (horizontal * 2 - 1);
        }

        var firstLocal = _windowCount;
        var lastLocal = -1;
        var overscan = Math.Max(160 * _metrics.Scale, _columnWidth * 2);
        var stableLayout = _numericSnapshot.StableLayout;
        for (var i = 0; i < stableLayout.Slots.Count; i++)
        {
            var slot = stableLayout.Slots[i];
            var left = slot.Bounds.Left + _shiftX;
            var right = slot.Bounds.Right + _shiftX;
            if (right < -overscan || left > stageWidth + overscan) continue;
            firstLocal = Math.Min(firstLocal, i);
            lastLocal = Math.Max(lastLocal, i);
        }
        var focusedLocal = _focusId is not null && _gameIndexes.TryGetValue(_focusId, out var focusGlobal)
            ? focusGlobal - _windowStart
            : -1;
        if (focusedLocal >= 0 && focusedLocal < _windowCount)
        {
            firstLocal = Math.Min(firstLocal, focusedLocal);
            lastLocal = Math.Max(lastLocal, focusedLocal);
        }
        if (_pressedId is not null && _gameIndexes.TryGetValue(_pressedId, out var pressedGlobal))
        {
            var pressedLocal = pressedGlobal - _windowStart;
            if (pressedLocal >= 0 && pressedLocal < _windowCount)
            {
                firstLocal = Math.Min(firstLocal, pressedLocal);
                lastLocal = Math.Max(lastLocal, pressedLocal);
            }
        }
        if (lastLocal < firstLocal)
        {
            // Keep at least one overscan column on each side of the viewport.
            firstLocal = Math.Clamp(firstLocal == _windowCount ? 0 : firstLocal, 0, _windowCount - 1);
            lastLocal = Math.Clamp(lastLocal < firstLocal ? firstLocal : lastLocal, firstLocal, _windowCount - 1);
        }

        EnsureWindowRenderItems();
        var firstGlobal = _windowStart + firstLocal;
        var lastGlobal = _windowStart + lastLocal;
        var options = new LiquidDockRenderOptions(
            HighContrast: _highContrast,
            ReducedMotion: _reducedMotion,
            OffsetX: _shiftX,
            FirstIndex: firstLocal,
            LastIndex: lastLocal,
            RunningIds: _runningIds,
            FocusedIndex: focusedLocal,
            ExtendOuterCoversToStageEdges: firstGlobal == 0 || lastGlobal == _games.Count - 1);
        _renderSnapshot = LiquidDockRenderSnapshotAdapter.ToRenderSnapshot(
            _numericSnapshot, _windowItems, options);
        LiquidRenderer.HighContrastOverride = _highContrast;
        LiquidRenderer.ReducedMotionOverride = _reducedMotion;
        LiquidRenderer.Update(_renderSnapshot);

        _renderedFacesBuffer.Clear();
        _targetFacesBuffer.Clear();
        for (var local = firstLocal; local <= lastLocal; local++)
        {
            var global = _windowStart + local;
            var item = _numericSnapshot.Items[local];
            var targetSlot = _numericSnapshot.TargetLayout.Slots[local];
            var displayedCenter = item.CenterX + _shiftX;
            var targetCenter = targetSlot.CenterX + _shiftX;
            var size = Math.Max(1, item.Width);
            _renderedFacesBuffer.Add(new DockFace(global, targetCenter, displayedCenter, size, stageHeight, 1));
            _targetFacesBuffer.Add(new DockFace(global, targetCenter, targetCenter, Math.Max(1, targetSlot.Width), stageHeight, 1));
        }
        _renderedFaces = _renderedFacesBuffer;
        _targetFaces = _targetFacesBuffer;

        SyncLiquidButtons(_windowStart + firstLocal, _windowStart + lastLocal);
        PositionLiquidButtons();
        UpdateLiquidChrome();
        NotifyInteractiveBoundsIfNeeded();
    }

    private void NotifyInteractiveBoundsIfNeeded()
    {
        var currentBounds = GetLiquidDockBounds();
        var overflow = _maxScroll > 0.5 && _games.Count > 0;
        var shouldNotify = false;
        if (!_hasLastChromeOverflow || _lastChromeOverflow != overflow)
        {
            shouldNotify = true;
        }
        else if (currentBounds.HasValue != _lastNotifiedInteractiveBounds.HasValue)
        {
            shouldNotify = true;
        }
        else if (currentBounds is { } cur && _lastNotifiedInteractiveBounds is { } prev)
        {
            if (_simulation.IsSettled)
            {
                shouldNotify = cur != prev;
            }
            else
            {
                shouldNotify = Math.Abs(cur.Left - prev.Left) >= 2.0
                    || Math.Abs(cur.Top - prev.Top) >= 2.0
                    || Math.Abs(cur.Right - prev.Right) >= 2.0
                    || Math.Abs(cur.Bottom - prev.Bottom) >= 2.0;
            }
        }
        if (!shouldNotify) return;
        _lastNotifiedInteractiveBounds = currentBounds;
        _lastChromeOverflow = overflow;
        _hasLastChromeOverflow = true;
        InvalidateInteractiveBounds();
    }

    private void EnsureWindowRenderItems()
    {
        if (!_windowItemsDirty && _windowItemsStart == _windowStart && _windowItemsCount == _windowCount
            && _windowItems.Length == _windowCount)
            return;
        _windowItems = new LiquidDockRenderItem[_windowCount];
        for (var i = 0; i < _windowCount; i++)
        {
            var game = _games[_windowStart + i];
            var presentation = EnsurePresentation(game);
            _windowItems[i] = new LiquidDockRenderItem(game.Id, game.Title, presentation.Cover);
        }
        _windowItemsStart = _windowStart;
        _windowItemsCount = _windowCount;
        _windowItemsDirty = false;
    }

    private void MarkWindowRenderItemsDirty()
    {
        _windowItemsDirty = true;
        _windowItemsStart = -1;
        _windowItemsCount = -1;
    }

    private void PositionLiquidButtons()
    {
        if (_numericSnapshot is null) return;
        var stageHeight = _metrics.StageHeight;
        var iconSize = double.IsFinite(_metrics.IconSize) && _metrics.IconSize > 0
            ? _metrics.IconSize
            : Math.Max(1, _iconSize);
        var updateViewport = double.IsNaN(_lastButtonIconSize) || Math.Abs(iconSize - _lastButtonIconSize) > 0.01;
        foreach (var (id, button) in _buttons)
        {
            if (!_gameIndexes.TryGetValue(id, out var global)) continue;
            var local = global - _windowStart;
            if (local < 0 || local >= _numericSnapshot.Items.Count) continue;
            var item = _numericSnapshot.Items[local];
            var displayedX = item.CenterX + _shiftX;
            var imageCenterY = (item.ImageBounds.Top + item.ImageBounds.Bottom) * 0.5;
            var circleCenterY = item.MedallionY;
            var centerY = double.IsFinite(imageCenterY) && double.IsFinite(circleCenterY)
                ? LiquidDockPhysics.Lerp(circleCenterY, imageCenterY, _numericSnapshot.Shape.ModeT)
                : stageHeight * 0.5;
            var left = displayedX - iconSize * 0.5;
            var top = centerY - iconSize * 0.5;
            if (double.IsNaN(button.Width) || Math.Abs(button.Width - iconSize) >= 0.25) button.Width = iconSize;
            if (double.IsNaN(button.Height) || Math.Abs(button.Height - iconSize) >= 0.25) button.Height = iconSize;
            var currentLeft = Canvas.GetLeft(button);
            var currentTop = Canvas.GetTop(button);
            if (double.IsNaN(currentLeft) || Math.Abs(currentLeft - left) >= 0.25) Canvas.SetLeft(button, left);
            if (double.IsNaN(currentTop) || Math.Abs(currentTop - top) >= 0.25) Canvas.SetTop(button, top);
            if (updateViewport) UpdateIconViewport(button, iconSize, 1);
        }
        _lastButtonIconSize = iconSize;
    }

    private void UpdateLiquidChrome()
    {
        var hasGames = _games.Count > 0 && _windowCount > 0;
        if (hasGames && _renderSnapshot is not null)
        {
            var width = Math.Max(1, _preferredSize.Width);
            var height = Math.Max(1, _preferredSize.Height);
            if (Tray.Visibility != Visibility.Visible) Tray.Visibility = Visibility.Visible;
            if (Canvas.GetLeft(Tray) != 0) Canvas.SetLeft(Tray, 0);
            if (Canvas.GetTop(Tray) != 0) Canvas.SetTop(Tray, 0);
            if (Tray.Width != width) Tray.Width = width;
            if (Tray.Height != height) Tray.Height = height;
            var radius = height * 0.5;
            var legacyRadius = _style == DockStyle.Connected
                ? new CornerRadius(radius, radius, 0, 0)
                : new CornerRadius(radius);
            if (TraySurface.CornerRadius != legacyRadius) TraySurface.CornerRadius = legacyRadius;
            if (TrayOutline.CornerRadius != legacyRadius) TrayOutline.CornerRadius = legacyRadius;
        }
        else
        {
            if (Tray.Visibility != Visibility.Collapsed) Tray.Visibility = Visibility.Collapsed;
            LiquidRenderer.Update(null);
        }

        var empty = _games.Count == 0;
        var emptyVis = empty ? Visibility.Visible : Visibility.Collapsed;
        if (EmptyState.Visibility != emptyVis) EmptyState.Visibility = emptyVis;
        if (TitleHost.Visibility != Visibility.Collapsed) TitleHost.Visibility = Visibility.Collapsed;
        var overflow = _maxScroll > 0.5 && !empty;
        var navVis = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (PreviousButton.Visibility != navVis) PreviousButton.Visibility = navVis;
        if (NextButton.Visibility != navVis) NextButton.Visibility = navVis;
        var prevEnabled = overflow && _scrollOffset > 0.5;
        var nextEnabled = overflow && _scrollOffset < _maxScroll - 0.5;
        if (PreviousButton.IsEnabled != prevEnabled) PreviousButton.IsEnabled = prevEnabled;
        if (NextButton.IsEnabled != nextEnabled) NextButton.IsEnabled = nextEnabled;
        // Keep scroll navigation in the reserved top strip, clear of the dock silhouette
        // and cover flanks, so the reference core shape stays untouched.
        var navTop = Math.Min(4, Math.Max(0, _preferredSize.Height - NavButtonSize));
        var nextLeft = Math.Max(4, _preferredSize.Width - NavButtonSize - 4);
        if (Canvas.GetLeft(PreviousButton) != 4) Canvas.SetLeft(PreviousButton, 4);
        if (Canvas.GetTop(PreviousButton) != navTop) Canvas.SetTop(PreviousButton, navTop);
        if (Canvas.GetLeft(NextButton) != nextLeft) Canvas.SetLeft(NextButton, nextLeft);
        if (Canvas.GetTop(NextButton) != navTop) Canvas.SetTop(NextButton, navTop);
    }

    private void SyncLiquidButtons(int firstGlobal, int lastGlobal)
    {
        if (!_buttonsDirty && _syncedButtonsFirst == firstGlobal && _syncedButtonsLast == lastGlobal)
            return;

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        if (lastGlobal >= firstGlobal)
            for (var g = Math.Max(0, firstGlobal); g <= Math.Min(_games.Count - 1, lastGlobal); g++)
                wanted.Add(_games[g].Id);

        var itemsChanged = false;
        foreach (var id in _buttons.Keys.Where(id => !wanted.Contains(id)).ToArray())
        {
            IconLayer.Children.Remove(_buttons[id]);
            _buttons.Remove(id);
            UnregisterLaunchEnvironment(id);
            itemsChanged = true;
        }
        var effectiveIconSize = double.IsFinite(_metrics.IconSize) && _metrics.IconSize > 0
            ? _metrics.IconSize
            : Math.Max(1, _iconSize);
        foreach (var id in wanted)
        {
            if (_buttons.TryGetValue(id, out var existing))
            {
                if (!_launchEnvironments.ContainsKey(id))
                {
                    RegisterLaunchEnvironment(id, existing);
                    itemsChanged = true;
                }
                continue;
            }
            var game = _games[_gameIndexes[id]];
            var presentation = EnsurePresentation(game);
            var button = CreateIconButton(presentation);
            UpdateIconViewport(button, effectiveIconSize, 1);
            UpdateButtonAccessibility(button, presentation);
            _buttons[id] = button;
            IconLayer.Children.Add(button);
            RegisterLaunchEnvironment(id, button);
            itemsChanged = true;
        }
        foreach (var (id, button) in _buttons)
            if (_gameIndexes.TryGetValue(id, out var index)) Panel.SetZIndex(button, index + 1);
        _syncedButtonsFirst = firstGlobal;
        _syncedButtonsLast = lastGlobal;
        _buttonsDirty = false;
        if (itemsChanged || _visibilityItemHostsDirty)
        {
            MarkVisibilityItemHostsDirty();
            _visibilityController.RefreshItemTargets();
        }
    }

    private GameCasePresentation EnsurePresentation(GameEntry game)
    {
        if (!_presentations.TryGetValue(game.Id, out var presentation))
        {
            presentation = CreatePresentation(game);
            _presentations[game.Id] = presentation;
        }
        return presentation;
    }

    private void RetargetLiquidMotion(bool coalesceIfAnimating = false)
    {
        if (_reducedMotion)
        {
            _simulation.Suspend();
            SettleLiquidSimulationForReducedMotion();
            ApplyLiquidSnapshot();
            return;
        }
        if (_simulation.IsSuspended) _simulation.Resume();
        if (coalesceIfAnimating && _frameSubscribed) return;
        ApplyLiquidSnapshot();
        if (!_simulation.IsSettled) StartLiquidFrames();
    }

    private void SettleLiquidSimulationForReducedMotion()
    {
        var wasSuspended = _simulation.IsSuspended;
        if (wasSuspended) _simulation.Resume();
        for (var i = 0; i < LiquidReducedMotionMaximumSnapFrames && !_simulation.IsSettled; i++)
            if (!_simulation.Step(TimeSpan.FromSeconds(LiquidReducedMotionSnapStepSeconds))) break;
        if (wasSuspended && !_simulation.IsSuspended) _simulation.Suspend();
    }

    private int LiquidGlobalFromLocal(int local) =>
        local >= 0 && local < _windowCount ? _windowStart + local : -1;

    private int LiquidLocalFromGlobal(int global)
    {
        var local = global - _windowStart;
        return local >= 0 && local < _windowCount ? local : -1;
    }

    private (double X, double Y) LiquidLocalPoint(Point viewPoint)
    {
        var stageHeight = _metrics.StageHeight > 0 ? _metrics.StageHeight : Math.Max(1, _preferredSize.Height);
        var scaleY = ActualHeight > 0.5 ? stageHeight / ActualHeight : 1.0;
        return (viewPoint.X - _shiftX, viewPoint.Y * scaleY);
    }

    private int LiquidHitTest(Point viewPoint)
    {
        var (x, y) = LiquidLocalPoint(viewPoint);
        return LiquidGlobalFromLocal(_simulation.HitTest(x, y));
    }

    private int LiquidUpdatePointer(Point viewPoint)
    {
        var (x, y) = LiquidLocalPoint(viewPoint);
        _simulation.UpdatePointer(x, y);
        return LiquidGlobalFromLocal(_simulation.PrimaryIndex);
    }

    private bool LiquidScrollBy(double delta)
    {
        if (_maxScroll <= 0.5) return false;
        var next = Math.Clamp(_scrollOffset + delta, 0, _maxScroll);
        if (Math.Abs(next - _scrollOffset) < 0.01) return false;
        _scrollOffset = next;
        UpdateLiquidMetricsAndWindow(resetSimulation: false, refreshStyle: false);
        return true;
    }

    private bool EnsureLiquidIndexVisible(int index)
    {
        if (_maxScroll <= 0.5 || index < 0 || index >= _games.Count) return false;
        var left = index * _columnWidth;
        var right = (index + 1) * _columnWidth;
        var margin = Math.Min(80 * _metrics.Scale, _metrics.StageWidth * 0.25);
        var next = _scrollOffset;
        if (left + _flankWidth - next < margin)
            next = left + _flankWidth - margin;
        else if (right + _flankWidth - next > _metrics.StageWidth - margin)
            next = right + _flankWidth - _metrics.StageWidth + margin;
        next = Math.Clamp(next, 0, _maxScroll);
        if (Math.Abs(next - _scrollOffset) < 0.01) return false;
        _scrollOffset = next;
        return true;
    }

    private Rect? GetLiquidDockBounds()
    {
        if (_numericSnapshot is null || _games.Count == 0 || _windowCount == 0) return null;
        var shape = _numericSnapshot.Shape;
        var stageWidth = _metrics.StageWidth;
        var stageHeight = _metrics.StageHeight;
        var centerX = _metrics.CenterX + _shiftX;
        var left = Math.Clamp(centerX - shape.ActiveHalfWidth, 0, stageWidth);
        var right = Math.Clamp(centerX + shape.ActiveHalfWidth, 0, stageWidth);
        var top = double.PositiveInfinity;
        foreach (var p in shape.TopPoints)
        {
            var x = p.X + _shiftX;
            if (x < -64 || x > stageWidth + 64) continue;
            if (p.Y < top) top = p.Y;
        }
        if (!double.IsFinite(top)) top = Math.Max(0, shape.FloatingShapeTopY);
        var bottom = Math.Clamp(shape.DockBottomY, 0, stageHeight);
        top = Math.Clamp(top, 0, stageHeight);
        left = Math.Clamp(left, 0, stageWidth);
        right = Math.Clamp(right, 0, stageWidth);
        if (right - left <= 0.5 || bottom - top <= 0.5) return null;
        // DIP stage bounds need only sub-pixel precision; rounding keeps transient recomputes
        // from publishing one-ULP activation changes to the native host region.
        static double Round(double value) => Math.Round(value, 6);
        left = Round(left);
        right = Round(right);
        top = Round(top);
        bottom = Round(bottom);
        return new Rect(left, top, Round(right - left), Round(bottom - top));
    }

    internal void SettleLiquidForTesting()
    {
        for (var i = 0; i < LiquidReducedMotionMaximumSnapFrames && !_simulation.IsSettled; i++)
            if (!_simulation.Step(TimeSpan.FromSeconds(LiquidReducedMotionSnapStepSeconds))) break;
        ApplyLiquidSnapshot();
    }

    internal void SetLiquidReducedMotionForTesting(bool reduced)
    {
        _reducedMotion = reduced;
        if (reduced)
        {
            StopLiquidFrames();
            _simulation.Suspend();
            SettleLiquidSimulationForReducedMotion();
            ApplyLiquidSnapshot();
        }
        else
        {
            _simulation.Resume();
            RetargetLiquidMotion();
        }
    }

    internal void SetLiquidAnchorModeFromSettings(DockAnchorMode mode)
    {
        _anchorMode = Enum.IsDefined(mode) ? mode : DockAnchorMode.EdgeConnected;
        _anchorStyle = _anchorMode == DockAnchorMode.Floating
            ? LiquidDockAnchor.Floating
            : LiquidDockAnchor.EdgeConnected;
    }

    private void SetLiquidCoverModeFromSettings(DockCoverMode mode)
    {
        _coverMode = Enum.IsDefined(mode) ? mode : DockCoverMode.LiquidBleed;
        _coverStyle = _coverMode == DockCoverMode.Circles
            ? LiquidDockCoverStyle.Circles
            : LiquidDockCoverStyle.LiquidBleed;
    }
}
