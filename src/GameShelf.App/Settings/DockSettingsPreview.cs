using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Settings;

/// <summary>One placeholder icon in the illustrative Dock settings preview.</summary>
public readonly record struct DockPreviewItem(int Index, Rect Bounds, double Scale, bool Highlighted);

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
/// The tray and non-highlighted icons are drawn statically; the highlighted
/// center icon is a real child stage (at base icon size, magnified by an outer
/// transform exactly like a Dock button) so the shared launch-animation host
/// can play the selected animation against it.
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
    public bool Connected { get; set; }
    private DockBackgroundSpec _backgroundSpec = DockBackgroundSpec.Default;
    private bool _shadowEnabled = UserSettings.DefaultDockShadow;
    private double _shadowOpacity = UserSettings.DefaultDockShadowOpacity;
    private double _iconSize = UserSettings.DefaultDockIconSize;
    private double _horizontalPosition = UserSettings.DefaultDockHorizontalPosition;
    private double _bottomOffset = UserSettings.DefaultDockBottomOffset;
    private readonly Grid _stage;
    private readonly Grid _scene;
    private readonly PreviewBackdropElement _backdrop;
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

    public DockSettingsPreview()
    {
        IsHitTestVisible = false;
        Focusable = false;
        ClipToBounds = false;
        _stageContent = new Border
        {
            Background = IconFills[DockPreviewLayout.HighlightedIndex],
            BorderBrush = HighlightStroke,
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false
        };
        _stageBehindOverlay = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        _stageOverlay = new Canvas { IsHitTestVisible = false, ClipToBounds = false };
        _stage = new Grid { IsHitTestVisible = false, ClipToBounds = false };
        // Stage layer order matters: behind-icon effects (halos/glows/rings) must
        // render under the icon, so the behind overlay is the first child,
        // before the content and the front overlay.
        _stage.Children.Add(_stageBehindOverlay);
        _stage.Children.Add(_stageContent);
        _stage.Children.Add(_stageOverlay);
        _stage.RenderTransform = new ScaleTransform(DockPreviewLayout.PeakScale, DockPreviewLayout.PeakScale);
        _stage.RenderTransformOrigin = new Point(0.5, 1);
        _backdrop = new PreviewBackdropElement(this) { IsHitTestVisible = false };
        _scene = new Grid { IsHitTestVisible = false, ClipToBounds = false };
        _scene.Children.Add(_backdrop);
        _scene.Children.Add(_stage);
        _ambientHost = new Grid
        {
            IsHitTestVisible = false,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _effectOverlayHost = new Grid { IsHitTestVisible = false, ClipToBounds = false };
        Children.Add(_scene);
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
        _auroraScene = new DockAuroraScene(_scene, _effectOverlayHost, _auroraPresenter, () => PreviewOriginFraction());
        _environment.AuroraScene = _auroraScene;
        _launchHost = new DockLaunchAnimationHost();
        _launchHost.Register(LaunchAnimationPreviewKey, _environment);
        Loaded += DockSettingsPreview_Loaded;
        Unloaded += DockSettingsPreview_Unloaded;
        SyncStage();
    }

    private double PreviewOriginFraction()
    {
        var result = DockPreviewLayout.Calculate(_iconSize, _horizontalPosition, Connected ? 0 : _bottomOffset);
        var item = result.Items[DockPreviewLayout.HighlightedIndex];
        return Math.Clamp((item.Bounds.Left + item.Bounds.Width / 2) / DockPreviewLayout.ViewportWidth, 0, 1);
    }

    private sealed class PreviewBackdropElement(DockSettingsPreview owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext) => owner.DrawBackdrop(drawingContext);
    }

    internal DockAuroraScene AuroraSceneForTesting => _auroraScene;
    internal Grid PreviewSceneForTesting => _scene;
    internal Grid PreviewAmbientHostForTesting => _ambientHost;
    internal Grid PreviewEffectOverlayForTesting => _effectOverlayHost;
    internal int ActiveAmbientLayerCount => _ambientHost.Children.OfType<AuroraAmbientLayer>().Count(layer => layer.IsActive);
    internal bool IsAuroraAmbientActive => ActiveAmbientLayerCount > 0;
    internal bool IsPreviewSceneRestored => Math.Abs(_scene.Opacity - 1) < 0.0001
        && (_scene.RenderTransform is null || ReferenceEquals(_scene.RenderTransform, Transform.Identity));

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

    /// <summary>True while a Spotlight preview is dimming the other four icons.</summary>
    internal bool IsSpotlightDimmed => _spotlightDimmed;

    /// <summary>How many times the other icons entered the dimmed state (tests/diagnostics).</summary>
    internal int SpotlightDimCount { get; private set; }

    /// <summary>Test hook: overrides <see cref="SystemParameters.ClientAreaAnimation"/> when set.</summary>
    internal bool? ReducedMotionOverrideForTesting
    {
        get => _reducedMotionOverride;
        set { _reducedMotionOverride = value; SyncReducedMotion(); }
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
            _launchHost.Cancel(LaunchAnimationPreviewKey);
            return false;
        }
        if (!_launchHost.PlayPreview(LaunchAnimationPreviewKey, _launchSpec)) return false;
        LaunchAnimationPlayCount++;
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
        _launchHost.Cancel(LaunchAnimationPreviewKey);
        _auroraScene.CancelAll();
        _auroraPresenter.Cancel();
        SetSpotlight(null);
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
        InvalidatePreview();
    }

    internal void DockSettingsPreview_Loaded(object sender, RoutedEventArgs e)
    {
        _launchHost.Register(LaunchAnimationPreviewKey, _environment);
        SyncReducedMotion();
        SyncStage();
    }

    internal void DockSettingsPreview_Unloaded(object sender, RoutedEventArgs e) => HandlePreviewUnloaded();

    /// <summary>Cancels any active preview and unregisters the stage (unload/disposal cleanup).</summary>
    internal void HandlePreviewUnloaded()
    {
        CancelLaunchAnimationPreview();
        _launchHost.Unregister(LaunchAnimationPreviewKey);
        SetSpotlight(null);
    }

    private void SyncStage()
    {
        var baseSize = LaunchAnimationBaseSize;
        _stage.Width = baseSize;
        _stage.Height = baseSize;
        _stageContent.CornerRadius = new CornerRadius(baseSize / 2);
        _environment.BaseSize = baseSize;
        InvalidateArrange();
        InvalidatePreview();
    }

    private void InvalidatePreview()
    {
        _backdrop.InvalidateVisual();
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
        Update(settings.DockIconSize, settings.DockHorizontalPosition, settings.DockBottomOffset,
            DockBackgroundSpec.From(settings), settings.DockShadow, settings.DockShadowOpacity);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        _scene.Measure(size);
        _ambientHost.Measure(size);
        _effectOverlayHost.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = new Size(DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight);
        _scene.Arrange(new Rect(size));
        _backdrop.Arrange(new Rect(size));
        // Arrange the base-size stage so its 2.25x bottom-center scale lands
        // exactly on the highlighted item's magnified bounds.
        var result = DockPreviewLayout.Calculate(_iconSize, _horizontalPosition, Connected ? 0 : _bottomOffset);
        var item = result.Items[DockPreviewLayout.HighlightedIndex];
        var baseSize = LaunchAnimationBaseSize;
        var left = item.Bounds.Left + (item.Bounds.Width - baseSize) / 2;
        var top = item.Bounds.Bottom - baseSize;
        _stage.Arrange(new Rect(left, top, baseSize, baseSize));
        var glowHeight = Math.Clamp(_launchSpec.AuroraGlowHeight, 40, DockPreviewLayout.ViewportHeight);
        _ambientHost.Arrange(new Rect(0, DockPreviewLayout.ViewportHeight - glowHeight, DockPreviewLayout.ViewportWidth, glowHeight));
        _effectOverlayHost.Arrange(new Rect(size));
        return size;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        // Illustrative wallpaper stays put while the dock/tray transforms into light.
        drawingContext.DrawRectangle(DockBackgroundSwatch.IllustrativeWallpaper, null,
            new Rect(0, 0, DockPreviewLayout.ViewportWidth, DockPreviewLayout.ViewportHeight));
    }

    private void DrawBackdrop(DrawingContext drawingContext)
    {
        var result = DockPreviewLayout.Calculate(_iconSize, _horizontalPosition, Connected ? 0 : _bottomOffset);
        var baseline = DockPreviewLayout.ViewportHeight - DockPreviewLayout.BaselineInset;
        drawingContext.DrawLine(BaselinePen, new Point(16, baseline), new Point(DockPreviewLayout.ViewportWidth - 16, baseline));
        var highContrast = SystemParameters.HighContrast;
        var trayPen = highContrast ? HighContrastTrayBorderPen : TrayBorderPen;
        var trayBrush = DockAppearance.ResolveBackground(_backgroundSpec, highContrast);
        var trayRadius = result.Tray.Height / 2;
        var shadowVisible = !Connected && _shadowEnabled && _shadowOpacity > 0;
        if (shadowVisible)
        {
            var shadowRect = result.Tray;
            shadowRect.Offset(0, 3);
            shadowRect.Inflate(2, 2);
            var alpha = (byte)Math.Round(0x66 * _shadowOpacity);
            drawingContext.DrawRoundedRectangle(Frozen(Color.FromArgb(alpha, 0, 0, 0)), null,
                shadowRect, trayRadius + 2, trayRadius + 2);
        }
        if (Connected)
        {
            var rect = result.Tray;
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
        else drawingContext.DrawRoundedRectangle(trayBrush, trayPen, result.Tray, trayRadius, trayRadius);
        // The highlighted icon is the child stage (drawn after this); only the
        // four neighbours are drawn here, dimmed while a Spotlight preview runs.
        var dimmed = _spotlightDimmed;
        if (dimmed) drawingContext.PushOpacity(0.35);
        try
        {
            foreach (var item in result.Items)
            {
                if (item.Highlighted) continue;
                var radius = Math.Min(item.Bounds.Width, item.Bounds.Height) / 2;
                drawingContext.DrawRoundedRectangle(IconFills[item.Index % IconFills.Length],
                    null, item.Bounds, radius, radius);
            }
        }
        finally
        {
            if (dimmed) drawingContext.Pop();
        }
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
