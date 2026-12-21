using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>One placeholder icon in the illustrative Dock settings preview.</summary>
public readonly record struct DockPreviewItem(int Index, Rect Bounds, double Scale, bool Highlighted);

/// <summary>Result of asking the Settings illustration to play a visibility animation preview.</summary>
public enum DockVisibilityPreviewOutcome
{
    /// <summary>The shared visibility controller started a real, bounded preview.</summary>
    Played,
    /// <summary>Reduced motion is effective and the preview respects it.</summary>
    Suppressed,
    /// <summary>The requested style is not registered/implemented; no fallback animation was played.</summary>
    Unavailable,
    /// <summary>The selected effect has no animation (None), so the illustration stays visible.</summary>
    Instant
}

/// <summary>Outcome plus the resolved effect kind of a visibility animation preview request.</summary>
public readonly record struct DockVisibilityPreviewResult(
    DockVisibilityPreviewOutcome Outcome, DockVisibilityAnimationKind Kind);

/// <summary>Illustrative tray and icon bounds for the Dock settings preview.</summary>
public sealed record DockPreviewResult(Rect Tray, IReadOnlyList<DockPreviewItem> Items);

/// <summary>
/// Deterministic layout for the Settings-only Dock illustration. It is not the
/// Dock view geometry or motion model and must not be used for desktop placement.
/// </summary>
public static class DockPreviewLayout
{
    public const int ItemCount = 5;
    public const int HighlightedIndex = 2;
    public const double PeakScale = 2.25;
    public const double GapRatio = 0.3;
    public const double TrayPadding = 8;
    public const double ViewportWidth = 800;
    public const double ViewportHeight = 280;
    public const double BaselineInset = 12;
    private const double BottomOffsetScale = 0.4;
    private static readonly double[] Scales = [1.1, 1.4, 2.25, 1.4, 1.1];

    /// <summary>
    /// Places a five-icon tray inside the illustrative work area. Larger icon sizes
    /// enlarge the tray and icons, horizontal position moves the group, and the bottom
    /// offset raises it. Values outside the supported settings bounds are clamped.
    /// </summary>
    public static DockPreviewResult Calculate(double iconSize, double horizontalPosition, double bottomOffset)
    {
        if (!double.IsFinite(iconSize) || !double.IsFinite(horizontalPosition) || !double.IsFinite(bottomOffset))
            throw new ArgumentOutOfRangeException(nameof(iconSize), "Dock preview values must be finite.");
        var size = Math.Clamp(iconSize, UserSettings.MinimumDockIconSize, UserSettings.MaximumDockIconSize);
        var position = Math.Clamp(horizontalPosition, 0, 1);
        var offset = Math.Clamp(bottomOffset, 0, UserSettings.MaximumDockBottomOffset);
        var gap = size * GapRatio;
        var centers = new double[ItemCount];
        centers[HighlightedIndex] = 0;
        for (var i = HighlightedIndex - 1; i >= 0; i--)
            centers[i] = centers[i + 1] - ((Scales[i] + Scales[i + 1]) / 2 * size + gap);
        for (var i = HighlightedIndex + 1; i < ItemCount; i++)
            centers[i] = centers[i - 1] + ((Scales[i] + Scales[i - 1]) / 2 * size + gap);

        // The magnified group can be wider than the resting tray. Position the whole
        // group so no icon or tray is clipped at either end of the illustration.
        var halfEnvelope = -centers[0] + Scales[0] * size / 2;
        var trayWidth = ItemCount * size + (ItemCount - 1) * gap + TrayPadding * 2;
        var groupWidth = Math.Max(halfEnvelope * 2, trayWidth);
        var groupLeft = position * (ViewportWidth - groupWidth);
        var center = groupLeft + groupWidth / 2;
        var trayBottom = ViewportHeight - BaselineInset - offset * BottomOffsetScale;
        var trayHeight = size + TrayPadding * 2;
        var tray = new Rect(center - trayWidth / 2, trayBottom - trayHeight, trayWidth, trayHeight);
        var items = new DockPreviewItem[ItemCount];
        for (var i = 0; i < ItemCount; i++)
        {
            var width = size * Scales[i];
            items[i] = new(i, new Rect(center + centers[i] - width / 2,
                trayBottom - TrayPadding - width, width, width), Scales[i], i == HighlightedIndex);
        }
        return new(tray, items);
    }
}

/// <summary>
/// Illustrative, noninteractive Dock tray shown in Settings. It accepts no input.
/// In Liquid preview mode (<see cref="LiquidPreviewEnabled"/>), renders the real
/// <see cref="LiquidDockSimulation"/> + <see cref="LiquidDockRenderer"/> surface with
/// smooth morph/crossfade and a single rendering subscription held only while animating.
/// Existing launch/visibility previews run cleanly against the shared scene while pausing
/// the liquid loop so two animation loops never run simultaneously.
/// </summary>
public sealed class DockSettingsPreview : Grid, IDockSpotlightDimmer
{
    /// <summary>Host key for the single highlighted preview icon.</summary>
    internal const string LaunchAnimationPreviewKey = "settings-preview";

    /// <summary>Representative tint of the highlighted preview icon (#RRGGBB of its fill).</summary>
    internal const string PreviewAuroraGameTintHex = "#5B7B6A";
    private static readonly Brush HighlightStroke = Frozen(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
    private static readonly Brush BaselineBrush = Frozen(Color.FromArgb(0x44, 0x80, 0x80, 0x80));
    private static readonly Brush[] IconFills =
    [
        Frozen(Color.FromRgb(0x6C, 0x7A, 0x89)), Frozen(Color.FromRgb(0x8E, 0x6E, 0x53)),
        Frozen(Color.FromRgb(0x5B, 0x7B, 0x6A)), Frozen(Color.FromRgb(0x7A, 0x5C, 0x78)),
        Frozen(Color.FromRgb(0x6B, 0x6F, 0x8A))
    ];
    private static readonly Pen HighlightPen = FrozenPen(HighlightStroke, 1.5);
    private static readonly Pen BaselinePen = FrozenPen(BaselineBrush, 1, dashed: true);
    private static readonly Pen TrayBorderPen = FrozenPen(DockAppearance.TrayBorderBrush(), 1);
    // Not frozen: the system brush itself tracks the high-contrast palette.
    private static readonly Pen HighContrastTrayBorderPen = new(SystemColors.WindowTextBrush, 1);

    /// <summary>Tray border brush matching the real tray, including the high-contrast override.</summary>
    internal static Brush ResolveTrayBorderBrush(bool highContrast) =>
        highContrast ? SystemColors.WindowTextBrush : DockAppearance.TrayBorderBrush();
    private bool _connected;
    public bool Connected
    {
        get => _connected;
        set
        {
            if (_connected == value) return;
            _connected = value;
            SyncTrayLayoutConstraints();
            InvalidateArrange();
            InvalidatePreview();
        }
    }
    private DockBackgroundSpec _backgroundSpec = DockBackgroundSpec.Default;
    private bool _shadowEnabled = UserSettings.DefaultDockShadow;
    private double _shadowOpacity = UserSettings.DefaultDockShadowOpacity;
    private double _iconSize = UserSettings.DefaultDockIconSize;
    private double _horizontalPosition = UserSettings.DefaultDockHorizontalPosition;
    private double _bottomOffset = UserSettings.DefaultDockBottomOffset;
    private readonly Grid _stage;
    private readonly Grid _scene;
    private readonly PreviewBackdropElement _backdrop;
    private readonly Grid _trayVisibilityHost;
    private readonly PreviewTrayElement _trayVisual;
    private readonly FrameworkElement[] _iconVisibilityHosts;
    private readonly Border?[] _iconDimVisuals;
    private readonly Grid _visibilityAmbientHost;
    private readonly Grid _ambientHost;
    private readonly Grid _effectOverlayHost;
    private readonly Canvas _stageBehindOverlay;
    private readonly Border _stageContent;
    private readonly Canvas _stageOverlay;
    private readonly DockLaunchAnimationEnvironment _environment;
    private readonly DockLaunchAnimationHost _launchHost;
    private readonly EmbeddedAuroraPresenter _auroraPresenter;
    private readonly DockAuroraScene _auroraScene;
    private DockLaunchAnimationSpec _launchSpec = DockLaunchAnimationSpec.Default;
    private bool _spotlightDimmed;
    private bool? _reducedMotionOverride;
    private bool? _highContrastOverride;
    private DockVisibilityAnimationController? _visibilityController;
    private DockVisibilityAnimationKind? _activeVisibilityPreviewKind;
    private bool _activeVisibilityRespectsReducedMotion;
    private Rect _visibilityAmbientHostBounds;
    private Rect _trayHostArrangedRect;
    private Rect _trayLocalArrangedRect;
    private (double IconSize, double HorizontalPosition, double BottomOffset, bool Connected)? _trayLayoutSignature;
    private const double MaximumVisibilityAmbientHeight = 220;

    internal const int LiquidPreviewItemCount = 8;
    internal const int LiquidDefaultHoverIndex = 3;
    private static readonly string[] LiquidSampleIds =
        ["sample-0", "sample-1", "sample-2", "sample-3", "sample-4", "sample-5", "sample-6", "sample-7"];
    private static readonly string[] LiquidSampleTitles =
        ["Elden Ring", "Cyberpunk 2077", "Hollow Knight", "Hades II", "Armored Core VI", "Sekiro", "Baldur's Gate 3", "Disco Elysium"];
    private static readonly bool[] LiquidSampleRunning =
        [true, false, false, true, false, false, false, false];
    private static readonly Lazy<ImageSource[]> LiquidSampleArtworks = new(CreateLiquidPlaceholderArtworks);

    private readonly Grid _liquidHost;
    private readonly LiquidDockRenderer _liquidRenderer;
    private readonly LiquidDockSimulation _liquidSimulation;
    private bool _liquidPreviewEnabled;
    private DockCoverMode _coverMode = DockCoverMode.LiquidBleed;
    private DockAnchorMode _anchorMode = DockAnchorMode.EdgeConnected;
    private bool _liquidHoverActive;
    private int _liquidHoverIndex = LiquidDefaultHoverIndex;
    private bool _liquidRenderingAttached;
    private TimeSpan? _lastLiquidRenderTime;
    private LiquidDockSnapshot? _lastLiquidNumericSnapshot;
    private LiquidDockRenderSnapshot? _lastLiquidRenderSnapshot;

    public DockSettingsPreview()
    {
        IsHitTestVisible = false;
        Focusable = false;
        ClipToBounds = true;
        _stageContent = new Border
        {
            Background = IconFills[DockPreviewLayout.HighlightedIndex],
            BorderBrush = HighlightStroke,
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false
        };
        _stageBehindOverlay = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        _stageOverlay = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        _stage = new Grid
        {
            IsHitTestVisible = false,
            ClipToBounds = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        // Stage layer order matters: behind-icon effects (halos/glows/rings) must
        // render under the icon, so the behind overlay is the first child,
        // before the content and the front overlay.
        _stage.Children.Add(_stageBehindOverlay);
        _stage.Children.Add(_stageContent);
        _stage.Children.Add(_stageOverlay);
        _stage.RenderTransform = new ScaleTransform(DockPreviewLayout.PeakScale, DockPreviewLayout.PeakScale);
        _stage.RenderTransformOrigin = new Point(0.5, 1);
        _backdrop = new PreviewBackdropElement(this) { IsHitTestVisible = false };
        _trayVisual = new PreviewTrayElement(this)
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _trayVisibilityHost = new Grid
        {
            IsHitTestVisible = false,
            ClipToBounds = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _trayVisibilityHost.Children.Add(_trayVisual);
        // Tray and icons are real scene children so the shared visibility controller can
        // animate the tray layer and each icon independently. The highlighted center icon
        // keeps its existing base-size _stage (and _stageContent) inside its own wrapper,
        // so visibility transforms never touch the launch-animation transform.
        _iconVisibilityHosts = new FrameworkElement[DockPreviewLayout.ItemCount];
        _iconDimVisuals = new Border?[DockPreviewLayout.ItemCount];
        for (var i = 0; i < DockPreviewLayout.ItemCount; i++)
        {
            var host = new Grid { IsHitTestVisible = false, ClipToBounds = false };
            if (i == DockPreviewLayout.HighlightedIndex)
            {
                host.Children.Add(_stage);
            }
            else
            {
                var visual = new Border
                {
                    Background = IconFills[i % IconFills.Length],
                    BorderThickness = new Thickness(0),
                    IsHitTestVisible = false
                };
                host.Children.Add(visual);
                _iconDimVisuals[i] = visual;
            }
            _iconVisibilityHosts[i] = host;
        }
        _scene = new PreviewSceneGrid(this) { IsHitTestVisible = false, ClipToBounds = false };
        _scene.Children.Add(_backdrop);
        _scene.Children.Add(_trayVisibilityHost);
        foreach (var host in _iconVisibilityHosts)
            if (!ReferenceEquals(host, _iconVisibilityHosts[DockPreviewLayout.HighlightedIndex]))
                _scene.Children.Add(host);
        _scene.Children.Add(_iconVisibilityHosts[DockPreviewLayout.HighlightedIndex]);
        // Visibility ambient light is a dedicated layer behind the scene, anchored to the
        // actual tray placement/baseline. The launch Aurora presenter stays above the scene
        // with its original host and sizing.
        _visibilityAmbientHost = new Grid { IsHitTestVisible = false, ClipToBounds = false };
        _ambientHost = new Grid
        {
            IsHitTestVisible = false,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _effectOverlayHost = new Grid { IsHitTestVisible = false, ClipToBounds = false };
        _liquidSimulation = new LiquidDockSimulation(
            LiquidPreviewItemCount,
            LiquidDockMetrics.Default,
            LiquidDockCoverStyle.LiquidBleed,
            LiquidDockAnchor.EdgeConnected);
        _liquidRenderer = new LiquidDockRenderer
        {
            IsHitTestVisible = false,
            Focusable = false
        };
        _liquidHost = new Grid
        {
            IsHitTestVisible = false,
            Focusable = false,
            ClipToBounds = true,
            Visibility = Visibility.Collapsed
        };
        _liquidHost.Children.Add(_liquidRenderer);
        Children.Add(_visibilityAmbientHost);
        Children.Add(_scene);
        Children.Add(_liquidHost);
        Children.Add(_ambientHost);
        Children.Add(_effectOverlayHost);
        _environment = new DockLaunchAnimationEnvironment(_stageContent, _stageOverlay)
        {
            SpotlightDimmer = this,
            BehindOverlayLayer = _stageBehindOverlay,
            // The preview icon has no GameCasePresentation, so Aurora "Game icon colors"
            // derives its palette from this representative tint of the highlighted icon.
            AuroraGameTintHex = PreviewAuroraGameTintHex
        };
        _auroraPresenter = new EmbeddedAuroraPresenter(_ambientHost, AuroraGlowEdge.Bottom,
            () => SystemParameters.HighContrast ? SystemColors.HighlightColor : null);
        _auroraScene = new DockAuroraScene(_scene, _auroraPresenter, () => PreviewOriginFraction());
        _environment.AuroraScene = _auroraScene;
        _launchHost = new DockLaunchAnimationHost();
        _launchHost.SessionCompleted += LaunchPreview_Ended;
        _launchHost.SessionTimedOut += LaunchPreview_Ended;
        _launchHost.Register(LaunchAnimationPreviewKey, _environment);
        Loaded += DockSettingsPreview_Loaded;
        Unloaded += DockSettingsPreview_Unloaded;
        SyncStage();
        PushLiquidSnapshot();
    }

    private DockPreviewResult CurrentLayout() =>
        DockPreviewLayout.Calculate(_iconSize, _horizontalPosition, Connected ? 0 : _bottomOffset);

    private double PreviewOriginFraction()
    {
        var result = CurrentLayout();
        var item = result.Items[DockPreviewLayout.HighlightedIndex];
        return Math.Clamp((item.Bounds.Left + item.Bounds.Width / 2) / DockPreviewLayout.ViewportWidth, 0, 1);
    }

    private void ArrangeSceneChildren(Size finalSize)
    {
        _backdrop.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        var result = CurrentLayout();
        var tray = result.Tray;
        _trayVisibilityHost.Arrange(tray);
        // Explicitly arrange tray content in the host's local coordinate space at the
        // actual tray size; this prevents Grid from reusing the 800x280 measure slot.
        _trayLocalArrangedRect = new Rect(0, 0, Math.Max(0, tray.Width), Math.Max(0, tray.Height));
        _trayHostArrangedRect = tray;
        _trayVisual.Arrange(_trayLocalArrangedRect);
        foreach (var item in result.Items)
        {
            if (!item.Highlighted && _iconDimVisuals[item.Index] is { } visual)
                visual.CornerRadius = new CornerRadius(Math.Min(item.Bounds.Width, item.Bounds.Height) / 2);
            _iconVisibilityHosts[item.Index].Arrange(item.Bounds);
        }
    }

    private sealed class PreviewBackdropElement(DockSettingsPreview owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext) => owner.DrawBackdrop(drawingContext);
    }

    private sealed class PreviewTrayElement(DockSettingsPreview owner) : FrameworkElement
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var tray = owner.CurrentLayout().Tray;
            return new Size(Math.Max(0, tray.Width), Math.Max(0, tray.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            // The tray is arranged at local (0,0,width,height) inside its visibility host;
            // never inherit the parent scene's viewport-sized arrange slot.
            var tray = owner.CurrentLayout().Tray;
            return new Size(Math.Max(0, tray.Width), Math.Max(0, tray.Height));
        }

        protected override void OnRender(DrawingContext drawingContext) => owner.DrawTray(drawingContext);
    }

    private sealed class PreviewSceneGrid(DockSettingsPreview owner) : Grid
    {
        protected override Size ArrangeOverride(Size finalSize)
        {
            owner.ArrangeSceneChildren(finalSize);
            return finalSize;
        }
    }

    /// <summary>
    /// Enables the live Liquid Dock simulation + renderer preview inside Settings.
    /// Defaults to false so legacy standalone preview fixtures keep exact existing behavior.
    /// </summary>
    public bool LiquidPreviewEnabled
    {
        get => _liquidPreviewEnabled;
        set
        {
            if (_liquidPreviewEnabled == value) return;
            _liquidPreviewEnabled = value;
            UpdatePreviewLayerVisibility();
            InvalidatePreview();
        }
    }

    public DockCoverMode CoverMode => _coverMode;
    public DockAnchorMode AnchorMode => _anchorMode;
    public bool IsLiquidHoverPreviewActive => _liquidHoverActive;

    internal LiquidDockRenderer LiquidRendererForTesting => _liquidRenderer;
    internal LiquidDockSimulation LiquidSimulationForTesting => _liquidSimulation;
    internal LiquidDockSnapshot? CurrentLiquidNumericSnapshotForTesting => _lastLiquidNumericSnapshot;
    internal LiquidDockRenderSnapshot? CurrentLiquidRenderSnapshotForTesting => _lastLiquidRenderSnapshot;
    internal bool IsLiquidRenderingAttachedForTesting => _liquidRenderingAttached;
    internal bool IsLiquidSurfaceVisibleForTesting => _liquidHost.Visibility == Visibility.Visible;

    /// <summary>Test hook overriding <see cref="SystemParameters.HighContrast"/> for liquid preview checks.</summary>
    internal bool? HighContrastOverrideForTesting
    {
        get => _highContrastOverride;
        set
        {
            if (_highContrastOverride == value) return;
            _highContrastOverride = value;
            PushLiquidSnapshot();
            InvalidatePreview();
        }
    }

    private bool EffectiveHighContrast => _highContrastOverride ?? SystemParameters.HighContrast;

    /// <summary>
    /// Updates the Liquid Dock cover/anchor targets and animates smoothly via the single
    /// shared rendering loop (or snaps immediately when reduced motion is active).
    /// </summary>
    public void SetLiquidModes(DockCoverMode coverMode, DockAnchorMode anchorMode, bool snap = false)
    {
        var nextStyle = ToLiquidCoverStyle(coverMode);
        var nextAnchor = ToLiquidAnchor(anchorMode);
        var changed = _coverMode != coverMode || _anchorMode != anchorMode;
        _coverMode = coverMode;
        _anchorMode = anchorMode;

        if (_liquidPreviewEnabled && changed)
        {
            CancelLaunchAnimationPreview();
            CancelVisibilityAnimationPreview();
        }

        _liquidSimulation.CoverStyle = nextStyle;
        _liquidSimulation.Anchor = nextAnchor;

        if (snap || EffectiveReducedMotion)
        {
            SnapLiquidToTargets();
        }
        else
        {
            UpdatePreviewLayerVisibility();
            PushLiquidSnapshot();
            if (_liquidPreviewEnabled && !_liquidSimulation.IsSettled && !IsLaunchAnimationActive && !IsVisibilityPreviewActive)
                EnsureLiquidRendering();
        }

        InvalidateArrange();
    }

    /// <summary>Toggles the illustrative hover/wave lift preview on the specified item.</summary>
    public void SetLiquidHoverPreview(bool active, int itemIndex = LiquidDefaultHoverIndex)
    {
        var clamped = Math.Clamp(itemIndex, 0, LiquidPreviewItemCount - 1);
        _liquidHoverActive = active;
        _liquidHoverIndex = clamped;

        if (_liquidPreviewEnabled)
        {
            CancelLaunchAnimationPreview();
            CancelVisibilityAnimationPreview();
        }

        _liquidSimulation.Resume();
        if (active)
            _liquidSimulation.SetFocus(clamped);
        else
            _liquidSimulation.ClearFocus();

        if (EffectiveReducedMotion)
        {
            AdvanceLiquidSimulationToSettled();
        }
        else
        {
            UpdatePreviewLayerVisibility();
            PushLiquidSnapshot();
            if (_liquidPreviewEnabled && !_liquidSimulation.IsSettled && !IsLaunchAnimationActive && !IsVisibilityPreviewActive)
                EnsureLiquidRendering();
        }
    }

    /// <summary>Snaps the liquid simulation immediately to its current cover/anchor endpoint.</summary>
    public void SnapLiquidToTargets()
    {
        DetachLiquidRendering();
        var focused = _liquidHoverActive ? _liquidHoverIndex : (int?)null;
        _liquidSimulation.Reset(LiquidPreviewItemCount);
        if (focused is { } index)
        {
            _liquidSimulation.SetFocus(index);
            AdvanceLiquidSimulationToSettled();
        }
        else
        {
            PushLiquidSnapshot();
        }
        UpdatePreviewLayerVisibility();
    }

    /// <summary>Stops the liquid rendering subscription cleanly while preserving current state.</summary>
    internal void SuspendLiquidPreview()
    {
        DetachLiquidRendering();
        _liquidSimulation.Suspend();
    }

    /// <summary>
    /// Resumes or snaps the liquid preview upon entering the Dock options page, while
    /// preserving scene ownership if a launch or visibility preview is already active.
    /// </summary>
    internal void ResumeLiquidPreview()
    {
        if (!_liquidPreviewEnabled)
            return;
        if (EffectiveReducedMotion)
        {
            SnapLiquidToTargets();
            return;
        }
        if (IsLaunchAnimationActive || IsVisibilityPreviewActive)
        {
            DetachLiquidRendering();
            _liquidSimulation.Suspend();
            _liquidHost.Visibility = Visibility.Collapsed;
            _scene.Visibility = Visibility.Visible;
            return;
        }
        _liquidSimulation.Resume();
        PushLiquidSnapshot();
        UpdatePreviewLayerVisibility();
    }

    /// <summary>Refreshes liquid snapshot theme/reduced-motion state after OS parameter changes.</summary>
    internal void RefreshLiquidSystemState()
    {
        if (EffectiveReducedMotion && !_liquidSimulation.IsSettled)
            SnapLiquidToTargets();
        else
            PushLiquidSnapshot();
        UpdatePreviewLayerVisibility();
        InvalidatePreview();
    }

    /// <summary>Advances the liquid simulation deterministically for background tests.</summary>
    internal bool AdvanceLiquidPreviewForTesting(TimeSpan elapsed)
    {
        _liquidSimulation.Resume();
        var keepGoing = _liquidSimulation.Step(elapsed);
        PushLiquidSnapshot();
        if (!keepGoing)
            DetachLiquidRendering();
        return keepGoing;
    }

    private void AdvanceLiquidSimulationToSettled()
    {
        var step = TimeSpan.FromMilliseconds(16);
        for (var i = 0; i < 180; i++)
        {
            if (!_liquidSimulation.Step(step))
                break;
        }
        PushLiquidSnapshot();
        DetachLiquidRendering();
    }

    private void PushLiquidSnapshot()
    {
        var numeric = _liquidSimulation.Snapshot();
        _lastLiquidNumericSnapshot = numeric;

        var artworks = LiquidSampleArtworks.Value;
        var metadata = new LiquidDockItemMetadata[numeric.Count];
        for (var i = 0; i < metadata.Length; i++)
        {
            var isFocused = _liquidHoverActive && i == _liquidHoverIndex;
            metadata[i] = new LiquidDockItemMetadata(
                LiquidSampleIds[i % LiquidSampleIds.Length],
                LiquidSampleTitles[i % LiquidSampleTitles.Length],
                artworks[i % artworks.Length],
                LiquidSampleRunning[i % LiquidSampleRunning.Length],
                isFocused);
        }

        var renderSnapshot = LiquidDockSnapshotAdapter.ToRenderSnapshot(
            numeric,
            metadata,
            EffectiveHighContrast,
            EffectiveReducedMotion);
        _lastLiquidRenderSnapshot = renderSnapshot;
        _liquidRenderer.HighContrastOverride = EffectiveHighContrast;
        _liquidRenderer.ReducedMotionOverride = EffectiveReducedMotion;
        _liquidRenderer.Update(renderSnapshot);
    }

    private void UpdatePreviewLayerVisibility()
    {
        if (!_liquidPreviewEnabled)
        {
            DetachLiquidRendering();
            _liquidHost.Visibility = Visibility.Collapsed;
            _scene.Visibility = Visibility.Visible;
            return;
        }

        var legacyActive = IsLaunchAnimationActive || IsVisibilityPreviewActive;
        if (legacyActive)
        {
            DetachLiquidRendering();
            _liquidSimulation.Suspend();
            _liquidHost.Visibility = Visibility.Collapsed;
            _scene.Visibility = Visibility.Visible;
            return;
        }

        _scene.Visibility = Visibility.Collapsed;
        _liquidHost.Visibility = Visibility.Visible;
        _liquidSimulation.Resume();
        if (!_liquidSimulation.IsSettled && !EffectiveReducedMotion && IsLoaded)
            EnsureLiquidRendering();
    }

    private void EnsureLiquidRendering()
    {
        if (_liquidRenderingAttached || !_liquidPreviewEnabled || EffectiveReducedMotion)
            return;
        _lastLiquidRenderTime = null;
        CompositionTarget.Rendering += OnLiquidRenderingFrame;
        _liquidRenderingAttached = true;
    }

    private void DetachLiquidRendering()
    {
        if (!_liquidRenderingAttached)
            return;
        CompositionTarget.Rendering -= OnLiquidRenderingFrame;
        _liquidRenderingAttached = false;
        _lastLiquidRenderTime = null;
    }

    private void OnLiquidRenderingFrame(object? sender, EventArgs e)
    {
        if (!_liquidPreviewEnabled || EffectiveReducedMotion || IsLaunchAnimationActive || IsVisibilityPreviewActive)
        {
            DetachLiquidRendering();
            return;
        }

        var delta = TimeSpan.FromMilliseconds(16);
        if (e is RenderingEventArgs args)
        {
            if (_lastLiquidRenderTime is { } last)
            {
                var elapsed = args.RenderingTime - last;
                if (elapsed <= TimeSpan.Zero)
                    return;
                delta = elapsed;
            }
            _lastLiquidRenderTime = args.RenderingTime;
        }

        var keepGoing = _liquidSimulation.Step(delta);
        PushLiquidSnapshot();
        if (!keepGoing)
            DetachLiquidRendering();
    }

    private void LaunchPreview_Ended(string key, DockLaunchAnimationKind kind)
    {
        if (!string.Equals(key, LaunchAnimationPreviewKey, StringComparison.Ordinal))
            return;
        UpdatePreviewLayerVisibility();
    }

    private static LiquidDockCoverStyle ToLiquidCoverStyle(DockCoverMode mode) =>
        mode == DockCoverMode.Circles ? LiquidDockCoverStyle.Circles : LiquidDockCoverStyle.LiquidBleed;

    private static LiquidDockAnchor ToLiquidAnchor(DockAnchorMode mode) =>
        mode == DockAnchorMode.Floating ? LiquidDockAnchor.Floating : LiquidDockAnchor.EdgeConnected;

    private static ImageSource[] CreateLiquidPlaceholderArtworks()
    {
        (Color Top, Color Bottom, Color Accent)[] palettes =
        [
            (Color.FromRgb(0x16, 0x12, 0x0E), Color.FromRgb(0x09, 0x07, 0x06), Color.FromRgb(0xE8, 0xB8, 0x4E)),
            (Color.FromRgb(0x1A, 0x0A, 0x28), Color.FromRgb(0x06, 0x1A, 0x26), Color.FromRgb(0xFF, 0x2A, 0x85)),
            (Color.FromRgb(0x12, 0x28, 0x48), Color.FromRgb(0x07, 0x0B, 0x15), Color.FromRgb(0xC8, 0xE6, 0xFF)),
            (Color.FromRgb(0x09, 0x28, 0x24), Color.FromRgb(0x05, 0x0D, 0x0C), Color.FromRgb(0x2D, 0xD4, 0xBF)),
            (Color.FromRgb(0x2B, 0x1A, 0x1C), Color.FromRgb(0x0B, 0x09, 0x0B), Color.FromRgb(0xFF, 0x6B, 0x4A)),
            (Color.FromRgb(0x28, 0x15, 0x1E), Color.FromRgb(0x0B, 0x0A, 0x0F), Color.FromRgb(0xDC, 0x26, 0x26)),
            (Color.FromRgb(0x32, 0x14, 0x66), Color.FromRgb(0x09, 0x07, 0x12), Color.FromRgb(0xF5, 0x9E, 0x0B)),
            (Color.FromRgb(0x1E, 0x3A, 0x5C), Color.FromRgb(0x14, 0x1E, 0x28), Color.FromRgb(0xD9, 0x77, 0x06))
        ];

        var images = new ImageSource[palettes.Length];
        for (var i = 0; i < palettes.Length; i++)
        {
            var (top, bottom, accent) = palettes[i];
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var bg = new LinearGradientBrush(top, bottom, 90);
                dc.DrawRectangle(bg, null, new Rect(0, 0, 240, 240));
                var glow = new RadialGradientBrush(
                    Color.FromArgb(0xE0, accent.R, accent.G, accent.B),
                    Color.FromArgb(0x00, accent.R, accent.G, accent.B));
                var cy = 92 + (i % 3) * 16;
                dc.DrawEllipse(glow, null, new Point(120, cy), 92, 92);
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0xAA, accent.R, accent.G, accent.B)), 3.2),
                    new Point(120, cy), 44, 44);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0A, 0x0B, 0x0F)), null, new Rect(0, 178, 240, 62));
            }
            var rtb = new RenderTargetBitmap(240, 240, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            images[i] = rtb;
        }
        return images;
    }

    internal DockAuroraScene AuroraSceneForTesting => _auroraScene;
    internal Grid PreviewSceneForTesting => _scene;
    internal Grid PreviewAmbientHostForTesting => _ambientHost;
    internal Grid PreviewEffectOverlayForTesting => _effectOverlayHost;
    internal FrameworkElement TrayVisibilityHostForTesting => _trayVisibilityHost;
    internal IReadOnlyList<FrameworkElement> IconVisibilityHostsForTesting => _iconVisibilityHosts;
    internal Grid PreviewVisibilityAmbientHostForTesting => _visibilityAmbientHost;
    internal Rect VisibilityAmbientHostBoundsForTesting => _visibilityAmbientHostBounds;
    internal CornerRadius VisibilityTrayCornerRadiusForTesting => CurrentTrayCornerRadius();
    internal bool VisibilityTraySheenSuppressedForTesting => ShouldSuppressVisibilityTraySheen();
    internal FrameworkElement TrayVisualForTesting => _trayVisual;
    internal Rect TrayHostArrangedRectForTesting => _trayHostArrangedRect;
    internal Rect TrayLocalArrangedRectForTesting => _trayLocalArrangedRect;
    internal int ActiveAmbientLayerCount => _ambientHost.Children.OfType<AuroraAmbientLayer>().Count(layer => layer.IsActive);
    internal bool IsAuroraAmbientActive => ActiveAmbientLayerCount > 0;
    internal bool IsPreviewSceneRestored => Math.Abs(_scene.Opacity - 1) < 0.0001
        && (_scene.RenderTransform is null || ReferenceEquals(_scene.RenderTransform, Transform.Identity));
    internal bool AreVisibilitySceneLayersRestoredForTesting =>
        IsPreviewSceneRestored
        && _scene.Clip is null
        && IsLayerRestored(_trayVisibilityHost)
        && _trayVisibilityHost.Effect is null
        && _trayVisibilityHost.Children.Count == 1
        && _iconVisibilityHosts.All(IsLayerRestored)
        && _visibilityAmbientHost.Children.Count == 0;

    private static bool IsLayerRestored(FrameworkElement element) =>
        Math.Abs(element.Opacity - 1) < 0.0001
        && (element.RenderTransform is null || ReferenceEquals(element.RenderTransform, Transform.Identity))
        && element.Clip is null;

    internal DockVisibilityGeometrySnapshot CaptureVisibilityGeometryForTesting() => CaptureVisibilityGeometry();
    internal DockVisibilityAnimationKind? VisibilityPreviewEffectiveKindForTesting => _visibilityController?.EffectiveKind;
    internal bool VisibilityPreviewUsedFallbackForTesting => _visibilityController?.UsedFallback == true;
    internal DockVisibilityAmbientFrame VisibilityPreviewAmbientFrameForTesting =>
        _visibilityController?.CurrentAmbientFrame ?? DockVisibilityAmbientFrame.None;
    internal bool AdvanceVisibilityPreviewForTesting(TimeSpan delta) =>
        _visibilityController?.AdvanceForTesting(delta) ?? false;

    /// <summary>Environment tint used for Aurora Game-icon-colors previews (tests/diagnostics).</summary>
    internal string? PreviewAuroraTintHexForTesting => _environment.AuroraGameTintHex;

    /// <summary>Palette resolved by the last Aurora scene start (tests/diagnostics).</summary>
    internal IReadOnlyList<DockLaunchRgba>? LastAuroraPaletteForTesting => _auroraScene.LastPaletteForTesting;

    /// <summary>Tint hex handed to the last Aurora scene start (tests/diagnostics).</summary>
    internal string? LastAuroraGameTintHexForTesting => _auroraScene.LastGameTintHexForTesting;

    /// <summary>Requests the graceful completion fade for the running preview (tests/diagnostics).</summary>
    internal bool CompleteLaunchAnimationPreviewForTesting() => _launchHost.Complete(LaunchAnimationPreviewKey);

    /// <summary>Safety-clamped base icon size handed to the animation engine (never the magnified size).</summary>
    internal double LaunchAnimationBaseSize => DockLaunchAnimationBounds.NormalizeBaseSize(_iconSize);

    /// <summary>Stage grid for tests: children must be [behind overlay, content, front overlay].</summary>
    internal Grid StageForTesting => _stage;

    /// <summary>Behind-icon overlay layer for tests (must be the stage's first child).</summary>
    internal Canvas BehindOverlayForTesting => _stageBehindOverlay;

    /// <summary>Normalized launch-animation spec currently shown by the highlighted preview icon.</summary>
    public DockLaunchAnimationSpec LaunchAnimationSpec => _launchSpec;

    /// <summary>Number of preview plays that actually started (tests/diagnostics).</summary>
    public int LaunchAnimationPlayCount { get; private set; }

    /// <summary>Alias used by diagnostics: successful preview plays.</summary>
    internal int LaunchAnimationReplayCount => LaunchAnimationPlayCount;

    public int ActiveLaunchAnimationCount => _launchHost.ActiveCount;
    public bool IsLaunchAnimationActive => _launchHost.IsActive(LaunchAnimationPreviewKey);
    public DockLaunchAnimationKind? ActiveLaunchAnimationKind => _launchHost.ActiveKind(LaunchAnimationPreviewKey);

    // Visibility-animation preview bridge. The illustration owns an isolated
    // DockVisibilityAnimationController over its own scene, using the same
    // renderer/definitions as the live Dock, so a preview never touches the
    // desktop Dock, never launches a game and needs no runtime hookup. Every
    // non-None style delegates to the shared controller (resolved through the
    // catalog, with its safe fallback if a definition is unavailable).
    public bool IsVisibilityPreviewActive => _visibilityController?.IsAnimating == true;

    /// <summary>Kind of the running visibility preview, or null when idle.</summary>
    public DockVisibilityAnimationKind? ActiveVisibilityPreviewKind => _activeVisibilityPreviewKind;

    /// <summary>Number of visibility previews that actually started (tests/diagnostics).</summary>
    public int VisibilityPreviewPlayCount { get; private set; }

    /// <summary>Current visibility state machine value of the illustration (tests/diagnostics).</summary>
    public DockVisibilityAnimationState VisibilityPreviewState =>
        _visibilityController?.State ?? DockVisibilityAnimationState.IdleVisible;

    /// <summary>Current 0..1 visibility progress of the illustration (tests/diagnostics).</summary>
    public double VisibilityPreviewProgress => _visibilityController?.CurrentProgress ?? 1;

    /// <summary>
    /// Plays a bounded appearance/disappearance preview against the isolated
    /// illustration with the shared visibility controller. The illustration is
    /// always left visible afterwards (a disappearance preview restores it on
    /// completion or cancellation) and any launch-animation preview is cancelled
    /// first so only one renderer owns the preview scene.
    /// </summary>
    public DockVisibilityPreviewResult PlayVisibilityPreview(DockVisibilityAnimationSpec spec, DockVisibilityDirection direction)
    {
        spec = DockVisibilityAnimationSpec.Normalize(spec);
        var kind = direction == DockVisibilityDirection.Appear ? spec.AppearanceKind : spec.ResolvedDisappearanceKind;
        if (spec.RespectReducedMotion && EffectiveReducedMotion)
        {
            CancelVisibilityAnimationPreview();
            return new(DockVisibilityPreviewOutcome.Suppressed, kind);
        }
        if (kind == DockVisibilityAnimationKind.None)
        {
            CancelVisibilityAnimationPreview();
            return new(DockVisibilityPreviewOutcome.Instant, kind);
        }
        if (!DockVisibilityAnimationCatalog.IsImplemented(kind))
        {
            // Never silently substitute Glide when a style failed to register.
            CancelVisibilityAnimationPreview();
            return new(DockVisibilityPreviewOutcome.Unavailable, kind);
        }
        // One scene owner at a time: a launch/Aurora preview transforms the same scene.
        CancelLaunchAnimationPreview();
        var controller = EnsureVisibilityController();
        controller.SetReducedMotion(false);
        if (direction == DockVisibilityDirection.Appear)
        {
            // Replaying must start from the hidden frame instead of no-opping at progress 1.
            controller.SnapHidden();
            controller.RequestAppear(spec, reducedMotion: false);
        }
        else
        {
            controller.SnapVisible();
            controller.RequestDisappear(spec, reducedMotion: false);
        }
        if (controller.UsedFallback)
        {
            CancelVisibilityAnimationPreview();
            return new(DockVisibilityPreviewOutcome.Unavailable, kind);
        }
        if (!controller.IsAnimating)
        {
            controller.SnapVisible();
            return new(DockVisibilityPreviewOutcome.Instant, controller.EffectiveKind);
        }
        _activeVisibilityPreviewKind = controller.EffectiveKind;
        _activeVisibilityRespectsReducedMotion = spec.RespectReducedMotion;
        VisibilityPreviewPlayCount++;
        UpdatePreviewLayerVisibility();
        InvalidateArrange();
        return new(DockVisibilityPreviewOutcome.Played, controller.EffectiveKind);
    }

    /// <summary>Stops any visibility preview and restores the illustration to its visible frame.</summary>
    public void CancelVisibilityAnimationPreview()
    {
        _activeVisibilityPreviewKind = null;
        _activeVisibilityRespectsReducedMotion = false;
        _visibilityController?.SnapVisible();
        UpdatePreviewLayerVisibility();
        InvalidateArrange();
    }

    private DockVisibilityAnimationController EnsureVisibilityController()
    {
        if (_visibilityController is not null) return _visibilityController;
        _visibilityController = new DockVisibilityAnimationController(
            _scene,
            CaptureVisibilityGeometry,
            targets: new DockVisibilitySceneTargets
            {
                TrayTarget = _trayVisibilityHost,
                ItemTargetsProvider = () => _iconVisibilityHosts,
                AmbientHost = _visibilityAmbientHost,
                AuroraSpecProvider = () => _launchSpec,
                TrayCornerRadiusProvider = () => CurrentTrayCornerRadius(),
                SuppressTraySheenProvider = () => ShouldSuppressVisibilityTraySheen(),
                IsPreview = true
            });
        _visibilityController.Completed += VisibilityPreview_Completed;
        return _visibilityController;
    }

    private void VisibilityPreview_Completed(DockVisibilityDirection direction, DockVisibilityAnimationCompletion completion)
    {
        _activeVisibilityPreviewKind = null;
        _activeVisibilityRespectsReducedMotion = false;
        // Never leave the illustration hidden: a disappearance preview is a
        // bounded demonstration, not a state change.
        if (direction == DockVisibilityDirection.Disappear) _visibilityController?.SnapVisible();
        UpdatePreviewLayerVisibility();
        InvalidateArrange();
    }

    private DockVisibilityGeometrySnapshot CaptureVisibilityGeometry()
    {
        var result = CurrentLayout();
        var content = result.Tray;
        foreach (var item in result.Items) content = Rect.Union(content, item.Bounds);
        // Dock-equivalent outer bounds in _scene coordinates: horizontal/top edges align
        // with the actual tray and magnified icons, and the bottom stays at the illustration's
        // actual baseline. This keeps clip origins over the dock (not the full 800x280
        // viewport) and keeps SpringRise/Unfold distances proportional to the dock.
        var baselineY = DockPreviewLayout.ViewportHeight - DockPreviewLayout.BaselineInset;
        var layoutBottom = Math.Max(content.Bottom, baselineY);
        var layout = new Rect(content.Left, content.Top, content.Width, Math.Max(0, layoutBottom - content.Top));
        // TrayTarget is arranged at the tray rect, so its local layout box is (0,0,w,h).
        // DockVisibilityTrayApplier assigns frame clips directly to that target in local
        // coordinates and blends clips against EffectiveTrayBounds, which must therefore
        // be tray-local rather than outer scene coordinates.
        var trayBounds = new Rect(0, 0, result.Tray.Width, result.Tray.Height);
        return new DockVisibilityGeometrySnapshot(layout, content,
            Connected ? DockStyle.Connected : DockStyle.Separate)
        {
            TrayBounds = trayBounds
        };
    }

    /// <summary>True while a Spotlight preview is dimming the other four icons.</summary>
    internal bool IsSpotlightDimmed => _spotlightDimmed;

    /// <summary>How many times the other icons entered the dimmed state (tests/diagnostics).</summary>
    internal int SpotlightDimCount { get; private set; }

    /// <summary>Test hook: overrides <see cref="SystemParameters.ClientAreaAnimation"/> when set.</summary>
    internal bool? ReducedMotionOverrideForTesting
    {
        get => _reducedMotionOverride;
        set
        {
            var changed = _reducedMotionOverride != value;
            _reducedMotionOverride = value;
            SyncReducedMotion();
            // Only a visibility preview that respects reduced motion is cancelled by a
            // reduced-motion change; an explicit visibility override keeps running.
            if (changed && value == true && _activeVisibilityRespectsReducedMotion)
                CancelVisibilityAnimationPreview();
            if (changed)
                RefreshLiquidSystemState();
        }
    }

    /// <summary>Effective reduced-motion state: test override, else Windows client-area animation preference.</summary>
    public bool EffectiveReducedMotion => _reducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>Stores the spec to preview next without starting playback.</summary>
    public void SetLaunchAnimationSpec(DockLaunchAnimationSpec spec)
    {
        _launchSpec = DockLaunchAnimationSpec.Normalize(spec);
        _environment.BaseSize = LaunchAnimationBaseSize;
        InvalidateArrange();
        if (_launchSpec.IsNone) _launchHost.Cancel(LaunchAnimationPreviewKey);
    }

    /// <summary>Plays the current spec as a bounded one-shot preview; false when suppressed (None/reduced motion).</summary>
    public bool PlayLaunchAnimationPreview()
    {
        SyncReducedMotion();
        _environment.BaseSize = LaunchAnimationBaseSize;
        if (_launchSpec.IsNone || EffectiveReducedMotion)
        {
            // A suppressed launch preview does not own the scene; leave any unrelated
            // visibility preview running.
            _launchHost.Cancel(LaunchAnimationPreviewKey);
            return false;
        }
        // One scene owner at a time: a launch preview transforms the same scene.
        CancelVisibilityAnimationPreview();
        if (!_launchHost.PlayPreview(LaunchAnimationPreviewKey, _launchSpec)) return false;
        LaunchAnimationPlayCount++;
        UpdatePreviewLayerVisibility();
        return true;
    }

    public bool PlayLaunchAnimationPreview(DockLaunchAnimationSpec spec)
    {
        SetLaunchAnimationSpec(spec);
        return PlayLaunchAnimationPreview();
    }

    /// <summary>Restarts the preview animation with the current spec (Replay button).</summary>
    public bool ReplayLaunchAnimationPreview() => PlayLaunchAnimationPreview();

    public void CancelLaunchAnimationPreview()
    {
        // Only tear down the scene when this preview's launch/Aurora presentation is
        // actually active. Cancelling an inactive launch must not reset _scene transforms
        // owned by an unrelated visibility preview.
        if (_launchHost.IsActive(LaunchAnimationPreviewKey))
            _launchHost.Cancel(LaunchAnimationPreviewKey);
        if (_auroraScene.IsInputBlocked || _auroraScene.IsSceneTransitionActive
            || _auroraScene.IsFading || _auroraScene.AttachedHandleCount > 0)
            _auroraScene.CancelAll();
        if (_auroraPresenter.Layer is not null || _auroraPresenter.ActiveLayerCount > 0)
            _auroraPresenter.Cancel();
        SetSpotlight(null);
        UpdatePreviewLayerVisibility();
    }

    /// <summary>Applies an explicit reduced-motion state (used by Settings when Windows preference changes).</summary>
    public void SetLaunchAnimationReducedMotion(bool reduced) => ReducedMotionOverrideForTesting = reduced;

    private void SyncReducedMotion() => _launchHost.SetReducedMotion(EffectiveReducedMotion);

    /// <summary>Spotlight dimming of the non-highlighted icons; restored exactly on a null key.</summary>
    public void SetSpotlight(string? spotlightKey)
    {
        var dimmed = spotlightKey is not null;
        if (_spotlightDimmed == dimmed) return;
        _spotlightDimmed = dimmed;
        if (dimmed) SpotlightDimCount++;
        foreach (var visual in _iconDimVisuals)
            if (visual is not null) visual.Opacity = dimmed ? 0.35 : 1;
        InvalidatePreview();
    }

    internal void DockSettingsPreview_Loaded(object sender, RoutedEventArgs e)
    {
        _launchHost.Register(LaunchAnimationPreviewKey, _environment);
        SyncReducedMotion();
        SyncStage();
        UpdatePreviewLayerVisibility();
    }

    internal void DockSettingsPreview_Unloaded(object sender, RoutedEventArgs e) => HandlePreviewUnloaded();

    /// <summary>Cancels any active preview and unregisters the stage (unload/disposal cleanup).</summary>
    internal void HandlePreviewUnloaded()
    {
        DetachLiquidRendering();
        CancelLaunchAnimationPreview();
        CancelVisibilityAnimationPreview();
        _visibilityController?.Dispose();
        _visibilityController = null;
        _launchHost.Unregister(LaunchAnimationPreviewKey);
        SetSpotlight(null);
    }

    private void InvalidatePreviewLayout()
    {
        // Width/Height changes on descendants do not reliably dirty the fixed-size scene/root
        // in every WPF layout path (including detached fixtures). Invalidate the whole chain
        // explicitly; this runs only on settings geometry changes, never per animation frame.
        _trayVisual.InvalidateMeasure();
        _trayVisual.InvalidateArrange();
        _trayVisibilityHost.InvalidateMeasure();
        _trayVisibilityHost.InvalidateArrange();
        _scene.InvalidateMeasure();
        _scene.InvalidateArrange();
        InvalidateMeasure();
        InvalidateArrange();
    }

    private void SyncTrayLayoutConstraints()
    {
        var tray = CurrentLayout().Tray;
        var width = Math.Max(0, tray.Width);
        var height = Math.Max(0, tray.Height);
        var constraintsChanged = false;
        if (!_trayVisibilityHost.Width.Equals(width))
        {
            _trayVisibilityHost.Width = width;
            constraintsChanged = true;
        }
        if (!_trayVisibilityHost.Height.Equals(height))
        {
            _trayVisibilityHost.Height = height;
            constraintsChanged = true;
        }
        if (!_trayVisual.Width.Equals(width))
        {
            _trayVisual.Width = width;
            constraintsChanged = true;
        }
        if (!_trayVisual.Height.Equals(height))
        {
            _trayVisual.Height = height;
            constraintsChanged = true;
        }
        var signature = (_iconSize, _horizontalPosition, _bottomOffset, _connected);
        var geometryChanged = _trayLayoutSignature is null || !_trayLayoutSignature.Value.Equals(signature);
        _trayLayoutSignature = signature;
        if (constraintsChanged || geometryChanged)
            InvalidatePreviewLayout();
    }

    private void SyncStage()
    {
        var baseSize = LaunchAnimationBaseSize;
        _stage.Width = baseSize;
        _stage.Height = baseSize;
        _stageContent.CornerRadius = new CornerRadius(baseSize / 2);
        _environment.BaseSize = baseSize;
        SyncTrayLayoutConstraints();
        InvalidateArrange();
        InvalidatePreview();
    }

    private void InvalidatePreview()
    {
        _backdrop.InvalidateVisual();
        _trayVisual.InvalidateVisual();
        foreach (var host in _iconVisibilityHosts) host.InvalidateVisual();
        InvalidateVisual();
    }

    public double IconSize
    {
        get => _iconSize;
        set => SetValue(ref _iconSize, value, UserSettings.DefaultDockIconSize);
    }

    public double HorizontalPosition
    {
        get => _horizontalPosition;
        set => SetValue(ref _horizontalPosition, value, UserSettings.DefaultDockHorizontalPosition);
    }

    public double BottomOffset
    {
        get => _bottomOffset;
        set => SetValue(ref _bottomOffset, value, UserSettings.DefaultDockBottomOffset);
    }

    /// <summary>Material drawn for the tray; resolved through the shared DockAppearance API.</summary>
    public DockBackgroundSpec BackgroundSpec
    {
        get => _backgroundSpec;
        set
        {
            if (_backgroundSpec.Equals(value)) return;
            _backgroundSpec = value;
            InvalidatePreview();
        }
    }

    public DockBackgroundKind BackgroundKind => _backgroundSpec.Kind;

    public bool ShadowEnabled
    {
        get => _shadowEnabled;
        set
        {
            if (_shadowEnabled == value) return;
            _shadowEnabled = value;
            InvalidatePreview();
        }
    }

    public double ShadowOpacity
    {
        get => _shadowOpacity;
        set
        {
            var next = ClampOpacity(value);
            if (Math.Abs(_shadowOpacity - next) < 0.0001) return;
            _shadowOpacity = next;
            InvalidatePreview();
        }
    }

    public void Update(double iconSize, double horizontalPosition, double bottomOffset, DockBackgroundSpec background,
        bool shadowEnabled, double shadowOpacity)
    {
        _iconSize = FiniteOr(iconSize, UserSettings.DefaultDockIconSize);
        _horizontalPosition = FiniteOr(horizontalPosition, UserSettings.DefaultDockHorizontalPosition);
        _bottomOffset = FiniteOr(bottomOffset, UserSettings.DefaultDockBottomOffset);
        _backgroundSpec = background;
        _shadowEnabled = shadowEnabled && !Connected;
        _shadowOpacity = ClampOpacity(shadowOpacity);
        SyncStage();
        InvalidatePreview();
    }

    public void Update(double iconSize, double horizontalPosition, double bottomOffset, DockBackgroundSpec background) =>
        Update(iconSize, horizontalPosition, bottomOffset, background, _shadowEnabled, _shadowOpacity);

    public void Update(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Connected = settings.DockStyle == DockStyle.Connected;
        Update(settings.DockHeight / 7, settings.DockHorizontalPosition, settings.DockBottomOffset,
            DockBackgroundSpec.From(settings), settings.DockShadow, settings.DockShadowOpacity);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        _visibilityAmbientHost.Measure(size);
        _scene.Measure(size);
        _liquidHost.Measure(size);
        _ambientHost.Measure(size);
        _effectOverlayHost.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        // PreviewSceneGrid.ArrangeOverride lays out the backdrop, tray host and each
        // per-icon wrapper inside the outer visibility target. The highlighted wrapper is
        // exactly the magnified item bounds; the base-size _stage (2.25x bottom-center
        // scale) is centered/bottom-aligned inside it, preserving its previous geometry.
        _scene.Arrange(new Rect(size));
        ArrangeLiquidHost(size);
        var tray = CurrentLayout().Tray;
        var visibilityAmbientHeight = Math.Max(tray.Height, MaximumVisibilityAmbientHeight);
        _visibilityAmbientHostBounds = new Rect(tray.Left, tray.Bottom - visibilityAmbientHeight,
            Math.Max(1, tray.Width), visibilityAmbientHeight);
        _visibilityAmbientHost.Arrange(_visibilityAmbientHostBounds);
        var glowHeight = Math.Clamp(_launchSpec.AuroraGlowHeight, 40, DockPreviewLayout.ViewportHeight);
        _ambientHost.Arrange(new Rect(0, DockPreviewLayout.ViewportHeight - glowHeight, DockPreviewLayout.ViewportWidth, glowHeight));
        _effectOverlayHost.Arrange(new Rect(size));
        return size;
    }

    private void ArrangeLiquidHost(Size viewport)
    {
        // Maintain exact 1040:280 stage aspect ratio; icon size scales visually within bounds
        // without clipping flanks, and horizontal position slides cleanly across remaining slack.
        // Bottom edge is strictly flush with the illustrative work-area bottom (y = 280), so
        // Edge-Connected sits flush and Floating shows the scaled 26 DIP clearance gap.
        var clampedSize = Math.Clamp(_iconSize, UserSettings.MinimumDockIconSize, UserSettings.MaximumDockIconSize);
        var sizeFraction = (clampedSize - UserSettings.MinimumDockIconSize)
            / (UserSettings.MaximumDockIconSize - UserSettings.MinimumDockIconSize);
        var widthFactor = 0.82 + 0.18 * sizeFraction;
        var hostWidth = viewport.Width * widthFactor;
        var hostHeight = hostWidth * (LiquidDockRenderMetrics.StageHeight / LiquidDockRenderMetrics.StageWidth);
        if (hostHeight > viewport.Height)
        {
            hostHeight = viewport.Height;
            hostWidth = hostHeight * (LiquidDockRenderMetrics.StageWidth / LiquidDockRenderMetrics.StageHeight);
        }
        var horizontal = Math.Clamp(_horizontalPosition, 0.0, 1.0);
        var left = horizontal * Math.Max(0.0, viewport.Width - hostWidth);
        var top = viewport.Height - hostHeight;
        _liquidHost.Arrange(new Rect(left, top, hostWidth, hostHeight));
        _liquidRenderer.Arrange(new Rect(0, 0, hostWidth, hostHeight));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var viewport = new Rect(0, 0, DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        var background = _liquidPreviewEnabled && EffectiveHighContrast
            ? SystemColors.WindowBrush
            : DockBackgroundSwatch.IllustrativeWallpaper;
        // Illustrative wallpaper stays put while the dock/tray transforms into light.
        drawingContext.DrawRectangle(background, null, viewport);
        if (_liquidPreviewEnabled && _liquidHost.Visibility == Visibility.Visible)
        {
            var pen = EffectiveHighContrast ? HighContrastTrayBorderPen : BaselinePen;
            drawingContext.DrawLine(pen,
                new Point(16, DockPreviewLayout.ViewportHeight - 0.5),
                new Point(DockPreviewLayout.ViewportWidth - 16, DockPreviewLayout.ViewportHeight - 0.5));
        }
    }

    private void DrawBackdrop(DrawingContext drawingContext)
    {
        var baseline = DockPreviewLayout.ViewportHeight - DockPreviewLayout.BaselineInset;
        drawingContext.DrawLine(BaselinePen, new Point(16, baseline), new Point(DockPreviewLayout.ViewportWidth - 16, baseline));
    }

    private CornerRadius CurrentTrayCornerRadius()
    {
        var tray = CurrentLayout().Tray;
        var radius = tray.Height / 2;
        return Connected ? new CornerRadius(radius, radius, 0, 0) : new CornerRadius(radius);
    }

    private bool ShouldSuppressVisibilityTraySheen()
    {
        if (SystemParameters.HighContrast) return true;
        if (_backgroundSpec.Kind == DockBackgroundKind.Transparent) return true;
        var brush = DockAppearance.ResolveBackground(_backgroundSpec, highContrast: false);
        return brush switch
        {
            null => true,
            SolidColorBrush solid => solid.Color.A == 0 || solid.Opacity <= 0.005,
            _ => brush.Opacity <= 0.005
        };
    }

    private void DrawTray(DrawingContext drawingContext)
    {
        // Draw from the exact shared tray-local geometry rather than the element's
        // RenderSize, so the visual always matches DockPreviewLayout even inside a
        // scaled/composed Settings Viewbox tree.
        var tray = CurrentLayout().Tray;
        var width = Math.Max(0, tray.Width);
        var height = Math.Max(0, tray.Height);
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        var rect = new Rect(0, 0, width, height);
        var highContrast = SystemParameters.HighContrast;
        var trayPen = highContrast ? HighContrastTrayBorderPen : TrayBorderPen;
        var trayBrush = DockAppearance.ResolveBackground(_backgroundSpec, highContrast);
        var trayRadius = height / 2;
        var shadowVisible = !Connected && _shadowEnabled && _shadowOpacity > 0;
        if (shadowVisible)
        {
            var shadowRect = rect;
            shadowRect.Offset(0, 3);
            shadowRect.Inflate(2, 2);
            var alpha = (byte)Math.Round(0x66 * _shadowOpacity);
            drawingContext.DrawRoundedRectangle(Frozen(Color.FromArgb(alpha, 0, 0, 0)), null,
                shadowRect, trayRadius + 2, trayRadius + 2);
        }
        if (Connected)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(rect.BottomLeft, true, true);
                context.LineTo(new Point(rect.Left, rect.Top + trayRadius), true, false);
                context.QuadraticBezierTo(rect.TopLeft, new Point(rect.Left + trayRadius, rect.Top), true, false);
                context.LineTo(new Point(rect.Right - trayRadius, rect.Top), true, false);
                context.QuadraticBezierTo(rect.TopRight, new Point(rect.Right, rect.Top + trayRadius), true, false);
                context.LineTo(rect.BottomRight, true, false);
            }
            drawingContext.DrawGeometry(trayBrush, trayPen, geometry);
        }
        else drawingContext.DrawRoundedRectangle(trayBrush, trayPen, rect, trayRadius, trayRadius);
    }

    private void SetValue(ref double field, double value, double fallback)
    {
        var next = FiniteOr(value, fallback);
        if (field.Equals(next)) return;
        field = next;
        SyncStage();
        InvalidatePreview();
    }

    private static double FiniteOr(double value, double fallback) => double.IsFinite(value) ? value : fallback;

    private static double ClampOpacity(double value) => Math.Clamp(FiniteOr(value, UserSettings.DefaultDockShadowOpacity),
        UserSettings.MinimumDockShadowOpacity, UserSettings.MaximumDockShadowOpacity);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness);
        if (dashed) pen.DashStyle = new DashStyle(new double[] { 4, 4 }, 0);
        pen.Freeze();
        return pen;
    }
}
