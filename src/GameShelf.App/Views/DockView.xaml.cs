using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.Core.Artwork;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Presentation.LaunchAnimations;

namespace GameShelf.App.Views;

/// <summary>
/// Opt-in horizontal Dock. Stable rest geometry is calculated by <see cref="DockLayout"/>,
/// spring state by <see cref="DockMotion"/>; this view owns tray, virtualization, focus,
/// overflow, artwork and event-only activation. It never starts a process.
/// </summary>
public sealed partial class DockView : UserControl
{
    private const double DockPeakScale = 2.25;
    private const double RestCornerRadiusFraction = 0.5;
    private const double PeakCornerRadiusFraction = 0.5;
    private const double ControlGutter = 36;
    private const double TrayPadding = 8;
    private const double TitleHeight = 26;
    private const double TitleGap = 6;
    private const double TitleTop = 2;
    private const double BottomGutter = 8;
    private const double MinimumEmptyWidth = 280;
    private const double NavButtonSize = 28;
    private const double BoundedOvershoot = 0.08;

    private readonly List<GameEntry> _games = [];
    private readonly Dictionary<string, int> _gameIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameCasePresentation> _presentations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly DockMotion _motion = new();
    private readonly DockLaunchAnimationHost _launchAnimationHost;
    private readonly AuroraPresenterProxy _auroraPresenter = new();
    private readonly DockAuroraScene _auroraScene;
    private readonly DockVisibilityAnimationController _visibilityController;
    private readonly Dictionary<string, CaseLaunchState> _launchStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DispatcherTimer> _feedbackTimers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DockLaunchAnimationEnvironment> _launchEnvironments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _spotlightPriorOpacity = new(StringComparer.Ordinal);
    private DockLaunchAnimationSpec _launchAnimation = DockLaunchAnimationSpec.Default;
    private DockVisibilityAnimationSpec _visibilityAnimation = DockVisibilityAnimationSpec.Default;
    private string? _spotlightKey;
    private string? _lastLaunchId;
    private DockMetrics _metrics = DockMetrics.ForIconSize(UserSettings.DefaultDockIconSize);
    private double _iconSize = UserSettings.DefaultDockIconSize;
    private double _availableWidth = 1040;
    private string? _artworkDirectory;
    private IReadOnlyDictionary<string, CachedGameArtwork>? _cachedArtwork;
    private Size _preferredSize;
    private Size _notifiedPreferredSize = new(double.NaN, double.NaN);
    private Point _anchor = new(double.NaN, double.NaN);
    private bool _suspended;
    private bool _frameSubscribed;
    private long _lastFrameTimestamp;
    private bool _reducedMotion;
    private bool _highContrast;
    private DockBackgroundSpec _backgroundSpec = DockBackgroundSpec.Default;
    private bool _shadowEnabled = UserSettings.DefaultDockShadow;
    private double _shadowOpacity = UserSettings.DefaultDockShadowOpacity;
    // Keep the shadow within the 8-DIP bottom gutter so it is not clipped at the host edge.
    private readonly DropShadowEffect _trayShadow = new()
    {
        Color = Color.FromArgb(0x66, 0, 0, 0),
        BlurRadius = 6,
        ShadowDepth = 2
    };
    private double _viewportLeft;
    private double _viewportWidth;
    private double _maxScroll;
    private double _scrollOffset;
    private double _originX;
    private double _baselineY;
    private DockEnvelope? _envelope;
    private IReadOnlyList<DockFace> _targetFaces = [];
    private IReadOnlyList<DockFace> _renderedFaces = [];
    private Point? _pointer;
    private bool _pointerActive;
    private bool _keyboardMode;
    private string? _hoverId;
    private string? _focusId;
    private string? _titleId;
    private string? _pressedId;
    private int _pressedIndex = -1;
    private Point _pressPoint;
    private bool _releasingCapture;
    private ContextMenu? _actions;
    private DockOutsideClick? _outsideClick;
    private string? _menuTargetId;
    private bool _loaded;

    public DockView()
    {
        _launchAnimationHost = new DockLaunchAnimationHost(ApplySpotlightDim);
        InitializeComponent();
        _auroraScene = new DockAuroraScene(DockSceneHost, RootGrid, _auroraPresenter,
            () => 0.5,
            () => _buttons.Select(pair => (
                pair.Key,
                (pair.Value.Template.FindName("LaunchContentHost", pair.Value) as FrameworkElement)!)));
        _visibilityController = new DockVisibilityAnimationController(
            DockVisibilityHost,
            GetVisibilityGeometrySnapshot,
            targets: new DockVisibilitySceneTargets
            {
                TrayTarget = TrayVisibilityHost,
                ItemTargetsProvider = GetVisibilityItemHosts,
                AmbientHost = VisibilityAmbientHost,
                AuroraSpecProvider = () => _launchAnimation,
                TrayCornerRadiusProvider = () => TraySurface.CornerRadius,
                SuppressTraySheenProvider = ShouldSuppressTraySheen,
                IsPreview = false
            });
        _visibilityController.Completed += OnVisibilityControllerCompleted;
        _visibilityController.FrameApplied += OnVisibilityControllerFrameApplied;
        _launchAnimationHost.SessionCompleted += OnLaunchAnimationSessionCompleted;
        _launchAnimationHost.SessionTimedOut += OnLaunchAnimationTimedOut;
        _auroraScene.ActiveStateChanged += OnAuroraActiveStateChanged;
        Loaded += DockView_Loaded;
        Unloaded += DockView_Unloaded;
        SizeChanged += (_, _) => InvalidateInteractiveBounds();
        UpdateSystemSettings();
        ApplyTheme();
        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        // Default is visible in normal desktop/runtime usage; hosting/preview call the
        // explicit APIs below to animate show/hide.
        _visibilityController.SnapVisible();
    }

    /// <summary>Raised only for a validated release on the same current transformed face.</summary>
    public event EventHandler<GameEntry>? GameLaunchRequested;
    /// <summary>Raised for Play/edit/artwork/favorite/order/remove requests; the host validates them.</summary>
    public event EventHandler<GameActionRequest>? GameActionRequested;
    /// <summary>Raised for the application menu from the tray background or keyboard.</summary>
    public event EventHandler? MenuRequested;
    /// <summary>Raised by the empty-state add affordance.</summary>
    public event EventHandler? SettingsRequested;
    public Action<ContextMenu>? PopulateAppActions { get; set; }
    public event EventHandler? InteractiveBoundsInvalidated;
    public event EventHandler? PreferredSizeChanged;

    /// <summary>Current tray material bounds in this view's DIPs; empty while hidden.</summary>
    public Rect BackdropBounds => Tray.Visibility == Visibility.Visible
        ? new Rect(Canvas.GetLeft(Tray), Canvas.GetTop(Tray), Tray.ActualWidth, Tray.ActualHeight)
        : Rect.Empty;

    private DockStyle _style;
    public DockStyle TrayStyle
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            ApplyTheme();
            RecalculateGeometry();
            RetargetMotion();
            ApplyMotionSnapshot();
        }
    }

    public bool CanEditGames { get; set; }

    /// <summary>Configured base icon size, clamped to the supported 32–64 DIP range.</summary>
    public double IconSize
    {
        get => _iconSize;
        set
        {
            var clamped = double.IsFinite(value)
                ? Math.Clamp(value, UserSettings.MinimumDockIconSize, UserSettings.MaximumDockIconSize)
                : UserSettings.DefaultDockIconSize;
            if (Math.Abs(clamped - _iconSize) < 0.0001) return;
            _iconSize = clamped;
            _metrics = DockMetrics.ForIconSize(clamped);
            RecalculateGeometry();
            RebuildVisibleControls();
            RetargetMotion();
            InvalidateInteractiveBounds();
        }
    }

    /// <summary>
    /// Tray background material, applied immediately without restart. Both
    /// Connected and Separated styles share this surface; only their geometry
    /// and shadow differ. High contrast overrides the selected material.
    /// </summary>
    public DockBackgroundSpec BackgroundSpec
    {
        get => _backgroundSpec;
        set
        {
            if (_backgroundSpec.Equals(value)) return;
            _backgroundSpec = value;
            ApplyTheme();
        }
    }

    /// <summary>Dock launch animation, applied live to the shared host (normalized immediately).</summary>
    public DockLaunchAnimationSpec LaunchAnimation
    {
        get => _launchAnimation;
        set
        {
            _launchAnimation = DockLaunchAnimationSpec.Normalize(value);
            _launchAnimationHost.SetDefaultSpec(_launchAnimation);
        }
    }

    internal DockLaunchAnimationHost LaunchAnimationHost => _launchAnimationHost;
    internal DockAuroraScene AuroraScene => _auroraScene;
    internal bool LaunchReducedMotion => _launchAnimationHost.ReducedMotion;

    /// <summary>Ambient light presenter (live overlay or preview); null uses the no-op presenter.</summary>
    public IDockAuroraAmbientPresenter? AuroraPresenter
    {
        get => _auroraPresenter.Inner;
        set => _auroraPresenter.Inner = value;
    }
    internal CaseLaunchState LaunchStateFor(string gameId) =>
        _launchStates.GetValueOrDefault(gameId, CaseLaunchState.None);
    internal bool HasLaunchFeedback(string gameId) => _launchStates.ContainsKey(gameId);
    internal bool HasFeedbackTimer(string gameId) => _feedbackTimers.ContainsKey(gameId);
    internal int FeedbackTimerCount => _feedbackTimers.Count;

    /// <summary>True while an Aurora transition/ambient session owns the invisible dock.</summary>
    internal bool IsAuroraInputBlocked => _auroraScene.IsInputBlocked;
    private bool AuroraBlocksInput => _auroraScene.IsInputBlocked;

    /// <summary>Scene host hit-test state (tests/diagnostics): false while Aurora owns the scene.</summary>
    internal bool AuroraSceneHitTestVisibleForTesting => DockSceneHost.IsHitTestVisible;

    private void OnAuroraActiveStateChanged(bool active)
    {
        if (active)
        {
            SuppressAuroraInteraction();
        }
        else
        {
            CancelPress();
            InvalidateInteractiveBounds();
            NotifyIfLaunchDeferralCleared();
        }
    }

    /// <summary>
    /// While Aurora dissolved the dock, no click/right-click/wheel/hover/keyboard
    /// activation may reach the view (its transparent background would otherwise still
    /// receive the UserControl handlers). Cancels any press, closes actions and clears
    /// transient pointer state; normal interaction resumes when the session ends.
    /// </summary>
    private void SuppressAuroraInteraction()
    {
        CloseActions();
        CancelPress();
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        RetargetMotion();
        ApplyMotionSnapshot();
    }

    /// <summary>True only while this game's Aurora animation (ignition/dissolve/ambient) is active.</summary>
    internal bool IsAuroraLaunchActive(string gameId) =>
        _launchAnimationHost.ActiveKind(gameId) is { } kind
        && DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting;

    /// <summary>Requests the Aurora completion fade because the launched game window became visible.</summary>
    internal bool CompleteAuroraLaunch(string gameId) =>
        IsAuroraLaunchActive(gameId) && _launchAnimationHost.Complete(gameId);

    /// <summary>Removes ambient light and restores the Dock immediately on timeout/cancel.</summary>
    internal void CancelAuroraLaunch(string gameId)
    {
        if (IsAuroraLaunchActive(gameId)) _launchAnimationHost.Cancel(gameId);
        if (_launchStates.ContainsKey(gameId))
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
            InvalidateInteractiveBounds();
        }
        NotifyIfLaunchDeferralCleared();
    }

    private void OnLaunchAnimationSessionCompleted(string gameId, DockLaunchAnimationKind kind)
    {
        if (DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting && _launchStates.ContainsKey(gameId))
        {
            // Natural completion of the shared fade: restore feedback/state for the launched game.
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
            InvalidateInteractiveBounds();
        }
        NotifyIfLaunchDeferralCleared();
    }

    private void OnLaunchAnimationTimedOut(string gameId, DockLaunchAnimationKind kind)
    {
        if (DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting && _launchStates.ContainsKey(gameId))
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
            InvalidateInteractiveBounds();
        }
        NotifyIfLaunchDeferralCleared();
    }

    /// <summary>Shows the detached Dock tray shadow; Connected style never draws the shadow.</summary>
    public bool ShadowEnabled
    {
        get => _shadowEnabled;
        set
        {
            if (_shadowEnabled == value) return;
            _shadowEnabled = value;
            ApplyTheme();
        }
    }

    /// <summary>Detached Dock shadow opacity, clamped to the supported 0–1 range.</summary>
    public double ShadowOpacity
    {
        get => _shadowOpacity;
        set
        {
            var clamped = double.IsFinite(value)
                ? Math.Clamp(value, UserSettings.MinimumDockShadowOpacity, UserSettings.MaximumDockShadowOpacity)
                : UserSettings.DefaultDockShadowOpacity;
            if (Math.Abs(clamped - _shadowOpacity) < 0.0001) return;
            _shadowOpacity = clamped;
            ApplyTheme();
        }
    }

    /// <summary>Work-area width in DIPs; the view reserves its controls and magnification envelope.</summary>
    public double AvailableWidth
    {
        get => _availableWidth;
        set
        {
            if (!double.IsFinite(value) || value <= 0) return;
            if (Math.Abs(value - _availableWidth) < 0.0001) return;
            _availableWidth = value;
            RecalculateGeometry();
            RebuildVisibleControls();
            RetargetMotion();
            InvalidateInteractiveBounds();
        }
    }

    public Size PreferredWindowSize => _preferredSize;

    /// <summary>
    /// Local bottom-centre design anchor of the tray. Defaults to the preferred window's
    /// bottom centre; the host maps this point to the selected work area without moving it
    /// during animation.
    /// </summary>
    public Point Anchor
    {
        get => ResolveAnchor();
        set
        {
            _anchor = value;
            RecalculateGeometry();
            RebuildVisibleControls();
            RetargetMotion();
            InvalidateInteractiveBounds();
        }
    }

    public bool IsSuspended => _suspended;

    internal int RealizedGameCount => _buttons.Count;
    internal IReadOnlyList<string> RealizedGameIds => _buttons.Keys.ToArray();
    internal bool IsFrameSubscribed => _frameSubscribed;
    internal double ScrollOffset => _scrollOffset;
    internal double MaximumScroll => _maxScroll;
    internal bool IsActionsOpen => _actions?.IsOpen == true;
    internal IReadOnlyList<DockFace> RenderedFaces => _renderedFaces;
    internal DockMotion Motion => _motion;

    public void SetGames(IReadOnlyList<GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        Dispatcher.VerifyAccess();
        CloseActions();
        CancelPress();
        _artworkDirectory = artworkDirectory;
        if (cachedArtwork is not null) _cachedArtwork = cachedArtwork;

        // Cancelling below is silent for Aurora sessions: a retained game still recorded
        // as Requested would strand its feedback forever (no timer, no restart). Capture
        // those ids now and schedule the normal bounded clear after the cancel/prune.
        var strandedAuroraRequested = CollectAuroraRequestedFeedback(
            new HashSet<string>(games.Select(game => game.Id), StringComparer.Ordinal));
        _launchAnimationHost.CancelAll();
        _spotlightKey = null;
        RestoreSpotlightDim();
        foreach (var id in _launchEnvironments.Keys.ToArray()) UnregisterLaunchEnvironment(id);
        _games.Clear();
        _games.AddRange(games);
        _gameIndexes.Clear();
        for (var i = 0; i < _games.Count; i++) _gameIndexes[_games[i].Id] = i;
        PruneLaunchFeedbackToGames();
        ScheduleClearForStrandedAuroraRequested(strandedAuroraRequested);
        _presentations.Clear();
        _buttons.Clear();
        IconLayer.Children.Clear();
        MarkVisibilityItemHostsDirty();
        _motion.Reset();
        _targetFaces = [];
        _renderedFaces = [];
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _focusId = null;
        _titleId = null;
        _scrollOffset = 0;

        if (_focusId is not null && !_gameIndexes.ContainsKey(_focusId)) _focusId = null;

        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    public void UpdateArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        Dispatcher.VerifyAccess();
        if (_cachedArtwork is null)
        {
            _cachedArtwork = new Dictionary<string, CachedGameArtwork>(changes, StringComparer.Ordinal);
        }
        else
        {
            var merged = new Dictionary<string, CachedGameArtwork>(_cachedArtwork, StringComparer.Ordinal);
            foreach (var (id, art) in changes) merged[id] = art;
            _cachedArtwork = merged;
        }

        foreach (var (id, art) in changes)
            if (_presentations.TryGetValue(id, out var presentation)) presentation.UpdateArtwork(art);
        UpdateButtonAccessibility();
        InvalidateInteractiveBounds();
    }

    public void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (_suspended) return;
        if (state == CaseLaunchState.None)
        {
            ClearLaunchFeedbackFor(gameId);
        }
        else if (!_games.Any(game => game.Id == gameId))
        {
            ClearLaunchFeedbackFor(gameId);
        }
        else
        {
            _launchStates[gameId] = state;
            _lastLaunchId = gameId;
            if (_presentations.TryGetValue(gameId, out var presentation))
                presentation.LaunchState = state;
            CancelFeedbackTimer(gameId);
            _launchAnimationHost.NotifyState(gameId, state);
            // Aurora keeps its ambient flow after Windows accepts the launch; the
            // completion fade (or failure/timeout) clears this state later.
            var awaitingWindow = state == CaseLaunchState.Requested
                && _launchAnimationHost.ActiveKind(gameId) is { } activeKind
                && DockLaunchAnimationCatalog.Get(activeKind).SupportsAuroraLighting;
            if (state is not CaseLaunchState.Launching && !awaitingWindow) ScheduleFeedbackClear(gameId);
        }
        UpdateButtonAccessibility();
        UpdateTitle();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        IsHitTestVisible = !suspended;
        if (suspended)
        {
            CloseActions();
            CancelPress();
            StopFrames();
            _pointer = null;
            _pointerActive = false;
            _keyboardMode = false;
            _hoverId = null;
            _focusId = null;
            _titleId = null;
            _menuTargetId = null;
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
            ClearLaunchFeedback();
            _motion.Reset();
            RecalculateGeometry();
            RebuildVisibleControls();
            RetargetMotion();
            ApplyMotionSnapshot();
            _motion.Suspend();
            _launchAnimationHost.CancelAll();
            _auroraScene.CancelAll();
            UnregisterAllLaunchEnvironments();
            HandleVisibilitySuspended(true);
            InvalidateInteractiveBounds();
            return;
        }

        HandleVisibilitySuspended(false);
        _motion.Resume();
        UpdateSystemSettings();
        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        InvalidateInteractiveBounds();
    }

    /// <summary>
    /// Escape contract: close an open menu first, then clear transient pointer/keyboard
    /// presentation. Returns false when the host should handle Escape itself.
    /// </summary>
    public bool TryDismiss()
    {
        if (_actions is not null)
        {
            CloseActions();
            return true;
        }
        if (_pressedId is not null)
        {
            CancelPress();
            return true;
        }

        var hadTransient = _pointerActive || _hoverId is not null || _focusId is not null
            || (_titleId is not null && _launchStates.Count == 0);
        if (!hadTransient) return false;

        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _focusId = null;
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        RetargetMotion();
        ApplyMotionSnapshot();
        InvalidateInteractiveBounds();
        return true;
    }

    public IReadOnlyList<Rect> GetInteractiveBounds()
    {
        var bounds = new List<Rect>();
        if (_suspended || ActualWidth <= 0 || ActualHeight <= 0) return bounds;
        var view = new Rect(RenderSize);
        if (view.IsEmpty || view.Width <= 0 || view.Height <= 0) return bounds;

        void Add(Rect rect)
        {
            rect.Intersect(view);
            if (!rect.IsEmpty && rect.Width > 0.5 && rect.Height > 0.5) bounds.Add(rect);
        }

        if (_games.Count == 0)
        {
            if (EmptyState.Visibility == Visibility.Visible
                && EmptySettingsButton.Visibility == Visibility.Visible)
                Add(BoundsOf(EmptySettingsButton));
            return bounds;
        }

        // One stable activation surface over the tray and connected icon envelope prevents
        // gap crossing from collapsing magnification. It is deliberately not the full window.
        var activation = ActivationBounds();
        if (activation is { } surface) Add(surface);
        if (TitleHost.IsVisible) Add(BoundsOf(TitleHost));
        if (PreviousButton.IsVisible) Add(BoundsOf(PreviousButton));
        if (NextButton.IsVisible) Add(BoundsOf(NextButton));
        return bounds;
    }

    private Rect BoundsOf(FrameworkElement element) =>
        element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));

    private Rect? ActivationBounds()
    {
        if (_renderedFaces.Count == 0 && _targetFaces.Count == 0) return null;
        var faces = _renderedFaces.Count > 0 ? _renderedFaces : _targetFaces;
        var left = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        foreach (var face in faces)
        {
            left = Math.Min(left, face.Left);
            right = Math.Max(right, face.Right);
        }
        if (!double.IsFinite(left) || !double.IsFinite(right)) return null;
        left = Math.Min(left, -TrayPadding) + _originX;
        right = Math.Max(right, DockLayout.RestWidth(_games.Count, _metrics) + TrayPadding) + _originX;
        var top = _baselineY - _metrics.BaseSize * _metrics.MaximumScale - TrayPadding - TitleGap;
        var bottom = _baselineY + TrayPadding;
        return new Rect(new Point(left, top), new Point(right, bottom));
    }

    private void DockView_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
        SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
        UpdateSystemSettings();
        HandleVisibilityLoaded();
        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        InvalidateInteractiveBounds();
    }

    private void DockView_Unloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        StopFrames();
        ClearLaunchFeedback();
        _launchAnimationHost.CancelAll();
        _auroraScene.CancelAll();
        UnregisterAllLaunchEnvironments();
        HandleVisibilityUnloaded();
        CloseActions();
        CancelPress();
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _titleId = null;
        _motion.Suspend();
        InvalidateInteractiveBounds();
    }

    private void UserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_loaded && _style == DockStyle.Connected) ApplyTheme();
        });
    }

    private void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_style == DockStyle.Connected) ApplyTheme();
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation)
            or nameof(SystemParameters.HighContrast))
            UpdateSystemSettings();
    }

    private void UpdateSystemSettings()
    {
        var reduced = !SystemParameters.ClientAreaAnimation;
        if (reduced != _reducedMotion)
        {
            ApplyLaunchReducedMotion(reduced);
            if (reduced)
            {
                _motion.Suspend();
                StopFrames();
                ApplyMotionSnapshot();
            }
            else
            {
                _motion.Resume();
                RetargetMotion();
            }
        }
        SyncVisibilityReducedMotion();

        if (SystemParameters.HighContrast != _highContrast)
        {
            _highContrast = SystemParameters.HighContrast;
            ApplyTheme();
        }
    }

    internal void ApplyLaunchReducedMotion(bool reduced)
    {
        _reducedMotion = reduced;
        // Host cancellation is silent for Aurora: capture Requested ids first so they get
        // the normal bounded clear instead of stranding (Launching resumes below as before;
        // Requested deliberately does not restart).
        var strandedAuroraRequested = reduced ? CollectAuroraRequestedFeedback() : [];
        _launchAnimationHost.SetReducedMotion(reduced);
        if (reduced)
        {
            ScheduleClearForStrandedAuroraRequested(strandedAuroraRequested);
            _spotlightKey = null;
            RestoreSpotlightDim();
            NotifyIfLaunchDeferralCleared();
            return;
        }
        // Motion restored: resume playback for launches still recorded as Launching.
        // NotifyState is a no-op for an already-active key; the IsActive guard keeps an
        // always-false call from restarting a running animation.
        foreach (var (gameId, state) in _launchStates)
            if (state == CaseLaunchState.Launching && _launchEnvironments.ContainsKey(gameId)
                && !_launchAnimationHost.IsActive(gameId))
                _launchAnimationHost.NotifyState(gameId, CaseLaunchState.Launching);
    }

    private void ApplyTheme()
    {
        if (_highContrast)
        {
            Resources["DockTrayBrush"] = SystemColors.WindowBrush;
            Resources["DockTrayBorderBrush"] = SystemColors.WindowTextBrush;
            Resources["DockTextBrush"] = SystemColors.WindowTextBrush;
            Resources["DockTitleBackgroundBrush"] = SystemColors.WindowBrush;
            Resources["DockFocusBrush"] = SystemColors.HighlightBrush;
            Resources["DockNavBackgroundBrush"] = SystemColors.ControlBrush;
            Resources["DockNavBorderBrush"] = SystemColors.ControlTextBrush;
        }
        else
        {
            Resources["DockTrayBrush"] = DockAppearance.ResolveBackground(_backgroundSpec);
            Resources["DockTrayBorderBrush"] = DockAppearance.TrayBorderBrush();
            Resources["DockTextBrush"] = Frozen(DockAppearance.Foreground);
            Resources["DockTitleBackgroundBrush"] = Frozen(Color.FromArgb(0xE6, 0x10, 0x12, 0x14));
            Resources["DockFocusBrush"] = Frozen(DockAppearance.Primary);
            Resources["DockNavBackgroundBrush"] = Frozen(DockAppearance.Muted);
            Resources["DockNavBorderBrush"] = Frozen(DockAppearance.Border);
        }
        // The tray fill comes from ResolveBackground for both styles (native
        // backdrop blur is unavailable in this host); only Connected geometry
        // and shadow omission differ above.
        if (_style == DockStyle.Connected || !_shadowEnabled || _shadowOpacity <= 0)
        {
            Tray.Effect = null;
        }
        else
        {
            _trayShadow.Opacity = _shadowOpacity;
            Tray.Effect = _trayShadow;
        }
        TrayOutline.BorderThickness = _style == DockStyle.Connected ? new Thickness(1, 1, 1, 0) : new Thickness(1);
        TraySurface.Effect = null;
        UpdateButtonAccessibility();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void RecalculateGeometry()
    {
        var count = _games.Count;
        var metrics = _metrics;
        var restWidth = DockLayout.RestWidth(count, metrics);
        var faceHeight = metrics.BaseSize * metrics.MaximumScale;
        var gutter = Math.Max(ControlGutter, metrics.BaseSize * 0.7);
        var available = double.IsFinite(_availableWidth) && _availableWidth > 0 ? _availableWidth : 1040;
        var minimum = count == 0 ? MinimumEmptyWidth : 2 * gutter + metrics.BaseSize;
        double width;
        _envelope = null;

        if (count == 0)
        {
            width = Math.Min(available, Math.Max(1, Math.Max(minimum, MinimumEmptyWidth)));
        }
        else
        {
            var desired = restWidth + 2 * metrics.Influence + 2 * gutter + 8;
            if (desired <= available)
            {
                // Bounded, icon-only envelope; the view adds tray/title/control gutters below.
                _envelope = DockLayout.ComputeEnvelope(count, metrics, 0, BoundedOvershoot);
                desired = Math.Max(desired, _envelope.Value.Width + 2 * gutter + 8);
            }
            width = Math.Min(available, Math.Max(1, Math.Max(minimum, desired)));
        }

        var height = TitleTop + TitleHeight + TitleGap + faceHeight + TrayPadding + (_style == DockStyle.Connected ? 0 : BottomGutter);
        _preferredSize = new Size(width, height);
        Width = width;
        Height = height;

        gutter = Math.Min(gutter, Math.Max(1, width / 4));
        _viewportLeft = gutter;
        _viewportWidth = Math.Max(1, width - 2 * gutter);
        _maxScroll = Math.Max(0, restWidth - _viewportWidth);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, _maxScroll);

        var anchor = ResolveAnchor();
        _baselineY = anchor.Y - TrayPadding;
        if (restWidth <= _viewportWidth)
        {
            var centered = anchor.X - restWidth / 2;
            if (_envelope is { } envelope)
            {
                var min = _viewportLeft - envelope.Left;
                var max = _viewportLeft + _viewportWidth - envelope.Right;
                centered = Math.Clamp(centered, Math.Min(min, max), Math.Max(min, max));
            }
            _originX = centered;
        }
        else
        {
            _originX = _viewportLeft - _scrollOffset;
        }

        if (_preferredSize != _notifiedPreferredSize)
        {
            _notifiedPreferredSize = _preferredSize;
            PreferredSizeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private Point ResolveAnchor()
    {
        var width = _preferredSize.Width > 0 ? _preferredSize.Width : _availableWidth;
        var height = _preferredSize.Height > 0 ? _preferredSize.Height : 200;
        var faceHeight = _metrics.BaseSize * _metrics.MaximumScale;
        var minY = TitleTop + TitleHeight + TitleGap + faceHeight + TrayPadding;
        var maxY = Math.Max(minY, height - (_style == DockStyle.Connected ? 0 : BottomGutter));
        var x = double.IsFinite(_anchor.X) ? Math.Clamp(_anchor.X, 0, width) : width / 2;
        var y = double.IsFinite(_anchor.Y) ? Math.Clamp(_anchor.Y, minY, maxY) : maxY;
        return new Point(x, y);
    }

    private (int Start, int End) VisibleRange()
    {
        var count = _games.Count;
        if (count == 0) return (0, -1);
        if (_maxScroll <= 0.5) return (0, count - 1);

        var overscan = _metrics.Influence + _metrics.Nudge + _metrics.BaseSize * _metrics.MaximumScale + 8;
        var left = _scrollOffset - overscan;
        var right = _scrollOffset + _viewportWidth + overscan;
        var start = (int)Math.Floor((left - _metrics.BaseSize / 2) / _metrics.Pitch) - 1;
        var end = (int)Math.Ceiling((right - _metrics.BaseSize / 2) / _metrics.Pitch) + 1;
        start = Math.Clamp(start, 0, count - 1);
        end = Math.Clamp(end, start, count - 1);

        if (_focusId is not null && IndexOf(_focusId) is var focus and >= 0)
        {
            start = Math.Min(start, focus);
            end = Math.Max(end, focus);
        }
        if (_pressedId is not null && IndexOf(_pressedId) is var pressed and >= 0)
        {
            start = Math.Min(start, pressed);
            end = Math.Max(end, pressed);
        }
        return (start, end);
    }

    private int IndexOf(string id)
        => _gameIndexes.TryGetValue(id, out var index) ? index : -1;

    private void RebuildVisibleControls()
    {
        var (start, end) = VisibleRange();
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        for (var i = start; i <= end; i++) wanted.Add(_games[i].Id);

        var itemsChanged = false;
        foreach (var id in _buttons.Keys.Where(id => !wanted.Contains(id)).ToArray())
        {
            IconLayer.Children.Remove(_buttons[id]);
            _buttons.Remove(id);
            UnregisterLaunchEnvironment(id);
            itemsChanged = true;
        }

        var baseSize = _metrics.BaseSize;
        var centers = DockLayout.StableCenters(_games.Count, _metrics);
        for (var i = start; i <= end; i++)
        {
            var game = _games[i];
            if (!_presentations.TryGetValue(game.Id, out var presentation))
            {
                presentation = CreatePresentation(game);
                _presentations[game.Id] = presentation;
            }

            if (!_buttons.TryGetValue(game.Id, out var button))
            {
                button = CreateIconButton(presentation);
                _buttons[game.Id] = button;
                IconLayer.Children.Add(button);
                RegisterLaunchEnvironment(game.Id, button);
                itemsChanged = true;
            }
            else if (!_launchEnvironments.ContainsKey(game.Id))
            {
                RegisterLaunchEnvironment(game.Id, button);
            }

            button.DataContext = presentation;
            button.Width = baseSize;
            button.Height = baseSize;
            UpdateIconViewport(button, _metrics.BaseSize, 1);
            Canvas.SetLeft(button, _originX + centers[i] - baseSize / 2);
            Canvas.SetTop(button, _baselineY - baseSize);
            Panel.SetZIndex(button, i + 1);
            UpdateButtonAccessibility(button, presentation);
        }
        if (itemsChanged || _visibilityItemHostsDirty)
        {
            MarkVisibilityItemHostsDirty();
            _visibilityController.RefreshItemTargets();
        }
    }

    private GameCasePresentation CreatePresentation(GameEntry game)
    {
        var presentation = new GameCasePresentation(game, _artworkDirectory, _cachedArtwork?.GetValueOrDefault(game.Id));
        if (_launchStates.TryGetValue(game.Id, out var state)) presentation.LaunchState = state;
        return presentation;
    }

    private Button CreateIconButton(GameCasePresentation presentation)
    {
        var button = new Button
        {
            DataContext = presentation,
            Template = (ControlTemplate)Resources["DockIconTemplate"],
            RenderTransformOrigin = new Point(0.5, 1),
            RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform() } },
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            IsTabStop = true,
            ToolTip = presentation.Title,
            BorderThickness = new Thickness(0),
            BorderBrush = Brushes.White
        };
        AutomationProperties.SetName(button, presentation.Title);
        AutomationProperties.SetHelpText(button, presentation.InvocationHelp);
        button.GotKeyboardFocus += Icon_GotKeyboardFocus;
        button.ApplyTemplate();
        if (button.Template.FindName("Face", button) is Border face)
        {
            face.Width = _metrics.BaseSize;
            face.Height = _metrics.BaseSize;
            face.Clip = new RectangleGeometry();
            UpdateArtworkClip(face, 1);
        }
        return button;
    }

    private void UpdateButtonAccessibility()
    {
        foreach (var button in _buttons.Values)
            if (button.DataContext is GameCasePresentation presentation)
                UpdateButtonAccessibility(button, presentation);
    }

    private void UpdateButtonAccessibility(Button button, GameCasePresentation presentation)
    {
        AutomationProperties.SetName(button, presentation.Title);
        AutomationProperties.SetHelpText(button, presentation.InvocationHelp);
        AutomationProperties.SetItemStatus(button, StatusText(presentation.LaunchState));
        button.ToolTip = presentation.Title;
        button.Foreground = (Brush)Resources["DockTextBrush"];
        button.BorderBrush = _highContrast ? SystemColors.HighlightBrush : Brushes.White;
    }

    private static string StatusText(CaseLaunchState state) => state switch
    {
        CaseLaunchState.Launching => "Launching…",
        CaseLaunchState.Requested => "Launch requested",
        CaseLaunchState.Failed => "Launch failed",
        CaseLaunchState.Demo => "Demo only",
        CaseLaunchState.Cancelled => "Launch cancelled",
        CaseLaunchState.Suppressed => "Already requested",
        _ => string.Empty
    };

    private void RetargetMotion()
    {
        if (_games.Count == 0)
        {
            _targetFaces = [];
            _renderedFaces = [];
            _motion.Reset();
            ApplyMotionSnapshot();
            return;
        }

        var pointerContentX = PointerContentX();
        var (start, end) = VisibleRange();
        if (start > end)
        {
            _targetFaces = [];
            _renderedFaces = [];
            ApplyMotionSnapshot();
            return;
        }

        // Keep motion indices in the stable full-library order. Only the realized/overscan
        // range is calculated, but faces are re-indexed to that stable order before retarget.
        var subsetCount = end - start + 1;
        var pointerSubset = pointerContentX - start * _metrics.Pitch;
        var subset = DockLayout.Compute(subsetCount, _metrics, pointerSubset, _baselineY);
        var faces = new DockFace[subset.Faces.Count];
        for (var i = 0; i < subset.Faces.Count; i++)
        {
            var face = subset.Faces[i];
            faces[i] = new DockFace(
                face.Index + start,
                face.RestCenterX + start * _metrics.Pitch,
                face.CenterX + start * _metrics.Pitch,
                face.Size,
                face.BottomY,
                face.Scale);
        }

        _targetFaces = faces;
        _motion.Retarget(faces);
        if (_reducedMotion)
        {
            if (!_motion.IsSuspended) _motion.Suspend();
            ApplyMotionSnapshot();
            return;
        }

        if (_motion.IsSuspended) _motion.Resume();
        ApplyMotionSnapshot();
        if (!_motion.IsSettled) StartFrames();
    }

    private double PointerContentX()
    {
        if (_actions?.IsOpen == true && _menuTargetId is not null && IndexOf(_menuTargetId) is var menuIndex and >= 0)
            return StableCenter(menuIndex);
        if (_keyboardMode && _focusId is not null && IndexOf(_focusId) is var focusIndex and >= 0)
            return StableCenter(focusIndex);
        if (_pointerActive && _pointer is { } pointer)
            return pointer.X - _originX;
        return -_metrics.Influence * 2;
    }

    private double StableCenter(int index) => _metrics.BaseSize / 2 + index * _metrics.Pitch;

    private void StartFrames()
    {
        if (_frameSubscribed || _suspended || _reducedMotion || !_loaded) return;
        _lastFrameTimestamp = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += CompositionTarget_Rendering;
        _frameSubscribed = true;
    }

    private void StopFrames()
    {
        if (!_frameSubscribed) return;
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        _frameSubscribed = false;
    }

    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        if (_suspended || _reducedMotion || !_loaded)
        {
            StopFrames();
            return;
        }
        var now = Stopwatch.GetTimestamp();
        var elapsed = TimeSpan.FromSeconds((now - _lastFrameTimestamp) / (double)Stopwatch.Frequency);
        _lastFrameTimestamp = now;
        if (elapsed <= TimeSpan.Zero) return;

        var active = _motion.Step(elapsed);
        ApplyMotionSnapshot();
        if (!active) StopFrames();
    }

    private void ApplyMotionSnapshot()
    {
        var states = _motion.Snapshot();
        var byIndex = new Dictionary<int, DockMotionState>(states.Count);
        foreach (var state in states) byIndex[state.Index] = state;

        var rendered = new List<DockFace>(_buttons.Count);
        foreach (var button in _buttons.Values)
        {
            if (button.DataContext is not GameCasePresentation presentation) continue;
            var index = IndexOf(presentation.Game.Id);
            if (index < 0) continue;
            DockFace face;
            if (byIndex.TryGetValue(index, out var state))
                face = new DockFace(index, state.RestCenterX, state.CenterX,
                    _metrics.BaseSize * state.Scale, _baselineY, state.Scale);
            else
                face = _targetFaces.FirstOrDefault(candidate => candidate.Index == index);
            if (face.Index != index) continue;

            var transform = (TransformGroup)button.RenderTransform;
            var scale = (ScaleTransform)transform.Children[0];
            var translate = (TranslateTransform)transform.Children[1];
            scale.ScaleX = scale.ScaleY = face.Scale;
            translate.X = face.CenterX - face.RestCenterX;
            UpdateIconViewport(button, _metrics.BaseSize, face.Scale);
            rendered.Add(face);
        }

        rendered.Sort((left, right) => left.Index.CompareTo(right.Index));
        // Independent springs can briefly approach one another more closely than their
        // final geometry. Clamp only the rendered centers so faces remain ordered and
        // activatable throughout a reversal; targets and spring velocity stay untouched.
        for (var i = 1; i < rendered.Count; i++)
        {
            var previous = rendered[i - 1];
            var current = rendered[i];
            var minimumCenter = previous.CenterX + (previous.Size + current.Size) / 2;
            if (current.CenterX >= minimumCenter) continue;
            current = current with { CenterX = minimumCenter };
            rendered[i] = current;
            if (_buttons.TryGetValue(_games[current.Index].Id, out var button))
                ((TranslateTransform)((TransformGroup)button.RenderTransform).Children[1]).X = current.CenterX - current.RestCenterX;
        }
        _renderedFaces = rendered;
        UpdateTray();
        UpdateTitle();
        UpdateOverflowControls();
        UpdateEmptyState();
        InvalidateInteractiveBounds();
    }

    internal static void UpdateArtworkClip(Border face, double scale)
    {
        var width = double.IsNaN(face.Width) ? face.ActualWidth : face.Width;
        var height = double.IsNaN(face.Height) ? face.ActualHeight : face.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            face.Clip is not RectangleGeometry clip) return;
        var progress = Math.Clamp((scale - 1) / (DockPeakScale - 1), 0, 1);
        var radius = Math.Min(width, height) * (RestCornerRadiusFraction +
            (PeakCornerRadiusFraction - RestCornerRadiusFraction) * progress);
        clip.Rect = new Rect(0, 0, width, height);
        clip.RadiusX = clip.RadiusY = radius;
    }

    internal static void UpdateIconViewport(Button button, double baseSize, double scale)
    {
        if (button.Template.FindName("Face", button) is not Border face) return;
        face.Width = baseSize;
        face.Height = baseSize;
        if (face.Clip is not RectangleGeometry) face.Clip = new RectangleGeometry();
        UpdateArtworkClip(face, scale);
        var radius = ((RectangleGeometry)face.Clip).RadiusX;
        face.CornerRadius = new CornerRadius(radius);
        if (button.Template.FindName("ArtworkRing", button) is Border artworkRing)
            artworkRing.CornerRadius = new CornerRadius(radius);
        if (button.Template.FindName("LaunchRing", button) is Border launchRing)
            launchRing.CornerRadius = new CornerRadius(Math.Max(0, radius - 1));
        if (button.Template.FindName("FocusRing", button) is Border focusRing)
            focusRing.CornerRadius = new CornerRadius(radius + focusRing.BorderThickness.Left);
    }

    private void UpdateTray()
    {
        if (_renderedFaces.Count == 0 || _games.Count == 0)
        {
            Tray.Visibility = Visibility.Collapsed;
            return;
        }

        var left = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        foreach (var face in _renderedFaces)
        {
            left = Math.Min(left, face.Left);
            right = Math.Max(right, face.Right);
        }
        var trayLeft = left + _originX - TrayPadding;
        var trayRight = right + _originX + TrayPadding;
        var trayTop = _baselineY - _metrics.BaseSize - TrayPadding;
        var trayBottom = _baselineY + TrayPadding;
        Tray.Visibility = Visibility.Visible;
        Canvas.SetLeft(Tray, trayLeft);
        Canvas.SetTop(Tray, trayTop);
        Tray.Width = Math.Max(1, trayRight - trayLeft);
        Tray.Height = Math.Max(1, trayBottom - trayTop);
        var trayRadius = Tray.Height / 2;
        TraySurface.CornerRadius = (_style == DockStyle.Connected ? new CornerRadius(trayRadius, trayRadius, 0, 0) : new CornerRadius(trayRadius));
        TrayOutline.CornerRadius = (_style == DockStyle.Connected ? new CornerRadius(trayRadius, trayRadius, 0, 0) : new CornerRadius(trayRadius));
    }

    private void UpdateTitle()
    {
        var id = _actions?.IsOpen == true ? _menuTargetId : _hoverId;
        if (id is null && _keyboardMode) id = _focusId;
        id ??= _lastLaunchId is not null && _launchStates.ContainsKey(_lastLaunchId)
            ? _lastLaunchId
            : _launchStates.FirstOrDefault(pair => pair.Value == CaseLaunchState.Launching).Key
                ?? _launchStates.Keys.FirstOrDefault();
        var index = id is null ? -1 : IndexOf(id);
        if (index < 0)
        {
            _titleId = null;
            TitleHost.Visibility = Visibility.Collapsed;
            return;
        }

        var game = _games[index];
        var face = _renderedFaces.FirstOrDefault(candidate => candidate.Index == index);
        if (face.Index != index) face = _targetFaces.FirstOrDefault(candidate => candidate.Index == index);
        if (face.Index != index) face = new DockFace(index, StableCenter(index), StableCenter(index),
            _metrics.BaseSize, _baselineY, 1);

        _titleId = id;
        TitleText.Text = game.Title;
        TitleHost.Visibility = Visibility.Visible;
        var maxWidth = Math.Max(80, ActualWidth - 16);
        TitleText.MaxWidth = Math.Max(40, maxWidth - 18);
        TitleHost.Measure(new Size(maxWidth, TitleHeight + 8));
        var titleWidth = Math.Min(maxWidth, TitleHost.DesiredSize.Width);
        var left = Math.Clamp(face.CenterX + _originX - titleWidth / 2, 4, Math.Max(4, ActualWidth - titleWidth - 4));
        var top = Math.Clamp(face.Top - TitleGap - TitleHost.DesiredSize.Height, 2,
            Math.Max(2, _baselineY - TitleHost.DesiredSize.Height - 2));
        Canvas.SetLeft(TitleHost, left);
        Canvas.SetTop(TitleHost, top);
    }

    private void UpdateOverflowControls()
    {
        var overflow = _maxScroll > 0.5 && _games.Count > 0;
        PreviousButton.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.IsEnabled = overflow && _scrollOffset > 0.5;
        NextButton.IsEnabled = overflow && _scrollOffset < _maxScroll - 0.5;
        var top = Math.Clamp(_baselineY - NavButtonSize / 2, 2, Math.Max(2, ActualHeight - NavButtonSize - 2));
        Canvas.SetLeft(PreviousButton, 2);
        Canvas.SetTop(PreviousButton, top);
        Canvas.SetLeft(NextButton, Math.Max(2, ActualWidth - NavButtonSize - 2));
        Canvas.SetTop(NextButton, top);
    }

    private void UpdateEmptyState()
    {
        var empty = _games.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
        {
            Tray.Visibility = Visibility.Collapsed;
            TitleHost.Visibility = Visibility.Collapsed;
        }
    }

    private void ScrollBy(double delta)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput || _maxScroll <= 0.5) return;
        var next = Math.Clamp(_scrollOffset + delta, 0, _maxScroll);
        if (Math.Abs(next - _scrollOffset) < 0.01) return;
        CancelPress();
        _scrollOffset = next;
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        _keyboardMode = false;
        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        InvalidateInteractiveBounds();
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e) =>
        ScrollBy(-Math.Max(_metrics.Pitch, _viewportWidth * 0.8));

    private void NextButton_Click(object sender, RoutedEventArgs e) =>
        ScrollBy(Math.Max(_metrics.Pitch, _viewportWidth * 0.8));

    private void EmptySettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DockView_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { e.Handled = true; return; }
        if (_suspended || _actions?.IsOpen == true) return;
        var point = e.GetPosition(this);
        _pointer = point;
        _pointerActive = true;
        _keyboardMode = false;
        var face = HitTestFace(point);
        _hoverId = face is { } hit ? _games[hit.Index].Id : null;
        RetargetMotion();
        ApplyMotionSnapshot();
    }

    private void DockView_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_actions?.IsOpen == true) return;
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        RetargetMotion();
        ApplyMotionSnapshot();
    }

    private void DockView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { CancelPress(); e.Handled = true; return; }
        if (_suspended) return;
        if (_actions?.IsOpen == true)
        {
            CloseActions();
            e.Handled = true;
            return;
        }

        var point = e.GetPosition(this);
        var face = HitTestFace(point);
        if (face is not { } hit)
        {
            _pointer = point;
            _pointerActive = true;
            _keyboardMode = false;
            _hoverId = null;
            RetargetMotion();
            ApplyMotionSnapshot();
            return;
        }

        _pressedId = _games[hit.Index].Id;
        _pressedIndex = hit.Index;
        _pressPoint = point;
        _pointer = point;
        _pointerActive = true;
        _keyboardMode = false;
        _hoverId = _pressedId;
        CaptureMouse();
        if (_buttons.TryGetValue(_pressedId, out var button)) button.Focus();
        e.Handled = true;
    }

    private void DockView_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { CancelPress(releaseCapture: true); e.Handled = true; return; }
        if (_pressedId is null) return;
        var id = _pressedId;
        var index = _pressedIndex;
        var point = e.GetPosition(this);
        CancelPress(releaseCapture: true);
        e.Handled = true;
        if (_suspended || _actions?.IsOpen == true || index < 0 || index >= _games.Count) return;
        if (!string.Equals(_games[index].Id, id, StringComparison.Ordinal)) return;
        if ((point - _pressPoint).Length > Math.Max(SystemParameters.MinimumHorizontalDragDistance,
                SystemParameters.MinimumVerticalDragDistance)) return;
        var face = HitTestFace(point);
        if (face is not { } hit || hit.Index != index) return;
        GameLaunchRequested?.Invoke(this, _games[index]);
    }

    private void DockView_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_releasingCapture) return;
        CancelPress(releaseCapture: false);
    }

    private void CancelPress(bool releaseCapture = false)
    {
        _pressedId = null;
        _pressedIndex = -1;
        if (releaseCapture && IsMouseCaptured)
        {
            _releasingCapture = true;
            try { ReleaseMouseCapture(); }
            finally { _releasingCapture = false; }
        }
        else if (IsMouseCaptured && !releaseCapture)
        {
            _releasingCapture = true;
            try { ReleaseMouseCapture(); }
            finally { _releasingCapture = false; }
        }
    }

    private void DockView_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { e.Handled = true; return; }
        if (_suspended) return;
        if (_actions?.IsOpen == true)
        {
            CloseActions();
            e.Handled = true;
            return;
        }

        var point = e.GetPosition(this);
        var face = HitTestFace(point);
        if (face is { } hit)
        {
            OpenGameActions(hit.Index);
            e.Handled = true;
            return;
        }
        if (ActivationBounds()?.Contains(point) == true)
        {
            MenuRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void DockView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { e.Handled = true; return; }
        if (_suspended || _maxScroll <= 0.5) return;
        ScrollBy(-e.Delta * 0.8);
        e.Handled = true;
    }

    private DockFace? HitTestFace(Point point)
    {
        // Topmost actual rendered face wins during a transient spring overlap.
        var faces = _renderedFaces.Count > 0 ? _renderedFaces : _targetFaces;
        DockFace? found = null;
        foreach (var face in faces)
        {
            var rect = new Rect(face.Left + _originX, face.Top, face.Size, face.Size);
            if (!rect.Contains(point)) continue;
            if (found is not { } current || face.Index > current.Index) found = face;
        }
        return found;
    }

    private void DockView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_suspended) return;
        // No keyboard launch/menu/focus activation while the dock is dissolved into Aurora
        // light or hidden/transitioning out; Escape dismissal stays available.
        if ((AuroraBlocksInput || VisibilityBlocksInput) && e.Key != Key.Escape) { e.Handled = true; return; }
        var sourceButton = e.OriginalSource as Button;
        var gameButton = sourceButton is not null && _buttons.ContainsValue(sourceButton);

        switch (e.Key)
        {
            case Key.Escape:
                if (TryDismiss()) e.Handled = true;
                return;
            case Key.Left:
            case Key.Right:
            case Key.Home:
            case Key.End:
                if (_games.Count == 0 || (sourceButton is not null && !gameButton)) return;
                MoveFocus(e.Key);
                e.Handled = true;
                return;
            case Key.Enter:
            case Key.Space:
                if (sourceButton is not null && !gameButton) return;
                if (e.IsRepeat) { e.Handled = true; return; }
                var launchId = _keyboardMode ? _focusId : _hoverId ?? _focusId;
                var launchIndex = launchId is null ? -1 : IndexOf(launchId);
                if (launchIndex < 0) return;
                GameLaunchRequested?.Invoke(this, _games[launchIndex]);
                e.Handled = true;
                return;
            case Key.Apps:
            case Key.F10 when (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
                if (sourceButton is not null && !gameButton)
                {
                    MenuRequested?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return;
                }
                var menuId = _keyboardMode ? _focusId : _hoverId ?? _focusId;
                if (menuId is not null && IndexOf(menuId) is var menuIndex and >= 0)
                    OpenGameActions(menuIndex);
                else
                    MenuRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
        }
    }

    private void MoveFocus(Key key)
    {
        var current = _focusId is not null ? IndexOf(_focusId) : -1;
        if (current < 0) current = _hoverId is not null ? IndexOf(_hoverId) : 0;
        current = key switch
        {
            Key.Home => 0,
            Key.End => _games.Count - 1,
            Key.Left => Math.Max(0, current - 1),
            Key.Right => Math.Min(_games.Count - 1, current + 1),
            _ => current
        };
        FocusIndex(current);
    }

    private void FocusIndex(int index)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput || _games.Count == 0) return;
        index = Math.Clamp(index, 0, _games.Count - 1);
        _keyboardMode = true;
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        _focusId = _games[index].Id;
        EnsureIndexVisible(index);
        RecalculateGeometry();
        RebuildVisibleControls();
        RetargetMotion();
        ApplyMotionSnapshot();
        if (_buttons.TryGetValue(_focusId, out var button)) button.Focus();
        UpdateTitle();
        InvalidateInteractiveBounds();
    }

    private void EnsureIndexVisible(int index)
    {
        if (_maxScroll <= 0.5) return;
        var center = StableCenter(index);
        var half = _metrics.BaseSize * _metrics.MaximumScale / 2 + TrayPadding;
        var left = center - half;
        var right = center + half;
        if (left < _scrollOffset) _scrollOffset = Math.Clamp(left, 0, _maxScroll);
        else if (right > _scrollOffset + _viewportWidth)
            _scrollOffset = Math.Clamp(right - _viewportWidth, 0, _maxScroll);
    }

    private void Icon_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        if (sender is not Button { DataContext: GameCasePresentation presentation }) return;
        _focusId = presentation.Game.Id;
        if (!_pointerActive) _keyboardMode = true;
        RetargetMotion();
        ApplyMotionSnapshot();
    }

    private void DockView_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        if (e.NewFocus is Button { DataContext: GameCasePresentation presentation })
        {
            _focusId = presentation.Game.Id;
            if (!_pointerActive) _keyboardMode = true;
            RetargetMotion();
        }
    }

    private void DockView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_actions?.IsOpen == true) return;
        if (e.NewFocus is DependencyObject target && IsAncestorOf(target)) return;
        _focusId = null;
        if (!_pointerActive) _keyboardMode = false;
        RetargetMotion();
        ApplyMotionSnapshot();
    }

    private void OpenGameActions(int index)
    {
        if (_suspended || AuroraBlocksInput || VisibilityBlocksInput || index < 0 || index >= _games.Count) return;
        CloseActions();
        var game = _games[index];
        _menuTargetId = game.Id;
        _hoverId = game.Id;
        _pointer = null;
        _pointerActive = false;
        RetargetMotion();
        ApplyMotionSnapshot();

        var target = _buttons.TryGetValue(game.Id, out var button) ? (UIElement)button : Surface;
        var menu = new ContextMenu
        {
            PlacementTarget = target,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            MinWidth = 240
        };
        menu.Opened += (_, _) =>
        {
            _outsideClick?.Dispose();
            _outsideClick = new DockOutsideClick(menu, () => menu.IsOpen, () => menu.IsOpen = false, this);
        };
        menu.Items.Add(new MenuItem { Header = game.Title, IsEnabled = false });
        menu.Items.Add(new Separator());
        Add("Play", () => GameLaunchRequested?.Invoke(this, game));
        Add("Edit metadata…", () => Request(GameAction.EditMetadata), CanEditGames);
        Add("Artwork…", () => Request(GameAction.Artwork));
        Add("Toggle favorite", () => Request(GameAction.ToggleFavorite), CanEditGames);
        menu.Items.Add(new Separator());
        Add("Move left", () => Request(GameAction.MoveLeft), CanEditGames && index > 0);
        Add("Move right", () => Request(GameAction.MoveRight), CanEditGames && index < _games.Count - 1);
        menu.Items.Add(new Separator());
        Add("Remove from shelf", () => Request(GameAction.Remove), CanEditGames);
        menu.Items.Add(new Separator());
        PopulateAppActions?.Invoke(menu);
        menu.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_actions, menu)) return;
            _outsideClick?.Dispose();
            _outsideClick = null;
            _actions = null;
            _menuTargetId = null;
            _hoverId = null;
            _pointerActive = false;
            RetargetMotion();
            ApplyMotionSnapshot();
        };
        _actions = menu;
        menu.IsOpen = true;

        void Request(GameAction action) => GameActionRequested?.Invoke(this, new GameActionRequest(game, action));
        void Add(string label, Action invoke, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => invoke();
            menu.Items.Add(item);
        }
    }

    private void CloseActions()
    {
        _outsideClick?.Dispose();
        _outsideClick = null;
        var menu = _actions;
        _actions = null;
        if (menu is not null) menu.IsOpen = false;
        _menuTargetId = null;
    }

    private void RegisterLaunchEnvironment(string gameId, Button button)
    {
        if (button.Template.FindName("LaunchContentHost", button) is not FrameworkElement content ||
            button.Template.FindName("LaunchOverlay", button) is not Panel overlay)
            return;
        var environment = new DockLaunchAnimationEnvironment(content, overlay, _metrics.BaseSize)
        {
            BaseSizeProvider = () => _metrics.BaseSize,
            BehindOverlayLayer = button.Template.FindName("LaunchBackOverlay", button) as Panel,
            AuroraScene = _auroraScene
        };
        _launchEnvironments[gameId] = environment;
        _launchAnimationHost.Register(gameId, environment);
        if (_launchStates.TryGetValue(gameId, out var state) && state == CaseLaunchState.Launching)
            _launchAnimationHost.NotifyState(gameId, state);
        ApplySpotlightToButton(gameId, button);
    }

    private void UnregisterLaunchEnvironment(string gameId)
    {
        _launchEnvironments.Remove(gameId);
        // Restore this icon's exact prior opacity before discarding its entry; the host
        // unregister below may fire a Spotlight restore/switch callback for other icons.
        if (_spotlightPriorOpacity.Remove(gameId, out var prior)
            && _buttons.TryGetValue(gameId, out var button))
            button.Opacity = prior;
        _launchAnimationHost.Unregister(gameId);
    }

    private void UnregisterAllLaunchEnvironments()
    {
        // Cancel while every prior opacity is still recorded: cancelling a Spotlight fires
        // the dim-restore callback, which needs those entries to undim each icon. Discarding
        // an entry first would leave an early dimmed icon dimmed for good.
        _launchAnimationHost.CancelAll();
        _spotlightKey = null;
        RestoreSpotlightDim();
        foreach (var id in _launchEnvironments.Keys.ToArray())
            _launchAnimationHost.Unregister(id);
        _launchEnvironments.Clear();
    }

    private void ApplySpotlightDim(string? spotlightKey, bool dimmed)
    {
        if (!dimmed || spotlightKey is null)
        {
            _spotlightKey = null;
            RestoreSpotlightDim();
            return;
        }
        _spotlightKey = spotlightKey;
        foreach (var (id, button) in _buttons) ApplySpotlightToButton(id, button);
    }

    private void ApplySpotlightToButton(string gameId, Button button)
    {
        if (_spotlightKey is null) return;
        if (gameId == _spotlightKey)
        {
            if (_spotlightPriorOpacity.Remove(gameId, out var prior)) button.Opacity = prior;
        }
        else if (!_spotlightPriorOpacity.ContainsKey(gameId))
        {
            _spotlightPriorOpacity[gameId] = button.Opacity;
            button.Opacity = Math.Clamp(button.Opacity * 0.35, 0, 1);
        }
    }

    private void RestoreSpotlightDim()
    {
        foreach (var (id, prior) in _spotlightPriorOpacity)
            if (_buttons.TryGetValue(id, out var button)) button.Opacity = prior;
        _spotlightPriorOpacity.Clear();
    }

    /// <summary>
    /// Aurora Requested feedback has no clearing timer while an ambient session runs (the
    /// watcher/completion path normally clears it). Callers cancelling the host silently
    /// (SetGames rebuild, reduced motion) collect these ids before cancelling so the
    /// feedback can be scheduled for the normal 2.4 s clear instead of stranding.
    /// </summary>
    private List<string> CollectAuroraRequestedFeedback(HashSet<string>? retainedIds = null)
    {
        var ids = new List<string>();
        foreach (var (gameId, state) in _launchStates)
        {
            if (state != CaseLaunchState.Requested) continue;
            if (retainedIds is not null && !retainedIds.Contains(gameId)) continue;
            if (IsAuroraLaunchActive(gameId)) ids.Add(gameId);
        }
        return ids;
    }

    private void ScheduleClearForStrandedAuroraRequested(IEnumerable<string> gameIds)
    {
        var scheduled = false;
        foreach (var gameId in gameIds)
        {
            if (_launchStates.GetValueOrDefault(gameId) != CaseLaunchState.Requested) continue;
            if (_feedbackTimers.ContainsKey(gameId)) continue;
            ScheduleFeedbackClear(gameId);
            scheduled = true;
        }
        if (!scheduled) return;
        UpdateButtonAccessibility();
        UpdateTitle();
        InvalidateInteractiveBounds();
    }

    private void ScheduleFeedbackClear(string gameId)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2.4)
        };
        timer.Tick += (_, _) =>
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
            InvalidateInteractiveBounds();
        };
        _feedbackTimers[gameId] = timer;
        timer.Start();
    }

    private void CancelFeedbackTimer(string gameId)
    {
        if (_feedbackTimers.Remove(gameId, out var timer)) timer.Stop();
    }

    private void ClearLaunchFeedbackFor(string gameId)
    {
        CancelFeedbackTimer(gameId);
        _launchStates.Remove(gameId);
        if (_lastLaunchId == gameId)
            _lastLaunchId = _launchStates.FirstOrDefault(pair => pair.Value == CaseLaunchState.Launching).Key
                ?? _launchStates.Keys.FirstOrDefault();
        if (_presentations.TryGetValue(gameId, out var presentation))
            presentation.LaunchState = CaseLaunchState.None;
        _launchAnimationHost.NotifyState(gameId, CaseLaunchState.None);
        NotifyIfLaunchDeferralCleared();
    }

    private void PruneLaunchFeedbackToGames()
    {
        foreach (var id in _launchStates.Keys.ToArray())
            if (!_gameIndexes.ContainsKey(id)) ClearLaunchFeedbackFor(id);
    }

    private void ClearLaunchFeedback()
    {
        foreach (var timer in _feedbackTimers.Values) timer.Stop();
        _feedbackTimers.Clear();
        _launchStates.Clear();
        _lastLaunchId = null;
        foreach (var presentation in _presentations.Values) presentation.LaunchState = CaseLaunchState.None;
        _launchAnimationHost.CancelAll();
        _auroraScene.CancelAll();
        _spotlightKey = null;
        RestoreSpotlightDim();
        UpdateButtonAccessibility();
        UpdateTitle();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    private sealed class AuroraPresenterProxy : IDockAuroraAmbientPresenter
    {
        public IDockAuroraAmbientPresenter? Inner { get; set; }
        public IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request) =>
            (Inner ?? NullAuroraAmbientPresenter.Instance).Begin(request);
    }

    private void InvalidateInteractiveBounds() => InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);
}
