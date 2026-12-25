using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Details;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Presentation.LiquidDock;
using GameShelfCoreCatalog = GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

/// <summary>
/// Opt-in Liquid Dock surface. The live surface is rendered by <see cref="LiquidDockRenderer"/> from
/// bounded <see cref="LiquidDockSimulation"/> snapshots; buttons remain transparent focus,
/// automation, launch-animation and menu hosts over the shared visual. It never starts a process.
/// </summary>
public sealed partial class DockView : UserControl, IGameDetailsSource
{
    private const double DockPeakScale = 2.25;
    private const double RestCornerRadiusFraction = 0.5;
    private const double PeakCornerRadiusFraction = 0.5;
    private const double TitleTop = 2;
    private const double TitleGap = 6;
    private const double BottomGutter = 8;
    private const double NavButtonSize = 28;

    private readonly List<GameShelfCoreCatalog.GameEntry> _games = [];
    private readonly Dictionary<string, int> _gameIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameCasePresentation> _presentations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly HashSet<string> _runningIds = new(StringComparer.Ordinal);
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
    private double _iconSize = UserSettings.DefaultDockIconSize;
    private double _availableWidth = 1040;
    private string? _artworkDirectory;
    private IReadOnlyDictionary<string, CachedGameArtwork>? _cachedArtwork;
    private bool _cachedArtworkOwned;
    private bool _suspended;
    // Display-rate CompositionTarget.Rendering subscription; pure idle uses _idleFrameTimer instead.
    private bool _frameSubscribed;
    private long _lastFrameTimestamp;
    private TimeSpan _lastRenderingTime;
    private DispatcherTimer? _idleFrameTimer;
    // 30 ms lands on the second default 15.6 ms Windows timer tick (~31 ms, ~32 fps);
    // a 33 ms interval would round up to the third (~47 ms).
    private static readonly TimeSpan IdleFrameInterval = TimeSpan.FromMilliseconds(30);
    private bool _reducedMotion;
    private bool _highContrast;
    private DockBackgroundSpec _backgroundSpec = DockBackgroundSpec.Default;
    private bool _shadowEnabled = UserSettings.DefaultDockShadow;
    private double _shadowOpacity = UserSettings.DefaultDockShadowOpacity;
    private Point? _pointer;
    private bool _pointerActive;
    private bool _keyboardMode;
    private string? _hoverId;
    private string? _focusId;
    private string? _titleId;
    private string? _pressedId;
    private int _pressedIndex = -1;
    private bool _pressedForDetails;
    /// <summary>The game whose details are open; its cover stays enlarged.</summary>
    private string? _heldId;
    internal Func<bool> DetailsKeyHeld { get; set; } = DetailsGesture.IsHeld;
    private Point _pressPoint;
    private bool _releasingCapture;
    private ContextMenu? _actions;
    private DockOutsideClick? _outsideClick;
    private readonly DesktopMenuForeground _menuForeground = new();
    private string? _menuTargetId;
    private bool _loaded;
    private DockStyle _style;

    public DockView()
    {
        _launchAnimationHost = new DockLaunchAnimationHost(ApplySpotlightDim);
        InitializeComponent();
        _auroraScene = new DockAuroraScene(DockSceneHost, _auroraPresenter,
            ResolveAuroraOriginFraction,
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
                TraySheenGeometryProvider = GetTraySheenGeometry,
                IsPreview = false
            });
        _visibilityController.BeforeTrayFrameApplied += ApplyLiquidAnimationFrame;
        _visibilityController.FrameApplied += OnVisibilityControllerFrameApplied;
        _launchAnimationHost.SessionCompleted += OnLaunchAnimationSessionCompleted;
        _launchAnimationHost.SessionTimedOut += OnLaunchAnimationTimedOut;
        _auroraScene.ActiveStateChanged += OnAuroraActiveStateChanged;
        _auroraScene.VisualsRestoring += OnAuroraVisualsRestoring;
        Loaded += DockView_Loaded;
        Unloaded += DockView_Unloaded;
        IsVisibleChanged += DockView_IsVisibleChanged;
        SizeChanged += (_, _) => { InvalidateInteractiveBounds(); };
        UpdateSystemSettings();
        ApplyTheme();
        InitializeLiquidSurface();
        _visibilityController.SnapVisible();
    }

    /// <summary>Raised only for a validated release on the same current stable commit/game.</summary>
    public event EventHandler<GameShelfCoreCatalog.GameEntry>? GameLaunchRequested;
    /// <summary>Raised when the user moves to another game, not when a refresh, scroll or closing menu changes it.</summary>
    internal event EventHandler? GameHighlighted;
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
        ? new Rect(Canvas.GetLeft(Tray), Canvas.GetTop(Tray), Tray.Width, Tray.Height)
        : Rect.Empty;

    public DockStyle TrayStyle
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            ApplyTheme();
            ApplyLiquidSnapshot();
        }
    }

    public bool CanEditGames { get; set; }
    /// <summary>Development sample sessions also cover demo games, so their history can be opened.</summary>
    internal bool ShowsSampleHistory { get; set; } = Application.Current is App { SamplePlaytime: true };
    public bool CanReorderGames { get; set; } = true;

    private double _dockWidthPercent = 100;
    private double _dockCornerRadius = 20;
    public double DockWidthPercent
    {
        get => _dockWidthPercent;
        set
        {
            var width = double.IsFinite(value) ? Math.Clamp(value, 25, 100) : 100;
            if (Math.Abs(width - _dockWidthPercent) < 0.0001) return;
            _dockWidthPercent = width;
            UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
            RetargetLiquidMotion();
        }
    }

    public double DockCornerRadius
    {
        get => _dockCornerRadius;
        set
        {
            var radius = double.IsFinite(value) ? Math.Clamp(value, 0, 60) : 20;
            if (Math.Abs(radius - _dockCornerRadius) < 0.0001) return;
            _dockCornerRadius = radius;
            UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
            RetargetLiquidMotion();
        }
    }

    public double DockHeight
    {
        get => _iconSize * LiquidDockMetrics.ReferenceStageHeight / LiquidDockMetrics.ReferenceIconSize;
        set => IconSize = value * LiquidDockMetrics.ReferenceIconSize / LiquidDockMetrics.ReferenceStageHeight;
    }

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
            foreach (var button in _buttons.Values) UpdateIconViewport(button, _iconSize, 1);
            _lastButtonIconSize = _iconSize;
            UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
            RetargetLiquidMotion();
        }
    }

    /// <summary>
    /// Legacy Dock Background material. Persisted and applied to the retained legacy
    /// surface resources for compatibility; the reference Liquid Dock renderer drives
    /// the visible appearance in both reference modes.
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

    public IDockAuroraAmbientPresenter? AuroraPresenter
    {
        get => _auroraPresenter.Inner;
        set => _auroraPresenter.Inner = value;
    }

    internal void SetTitleFont(string? name, double sizePercent) => LiquidRenderer.SetTitleFont(name, sizePercent / 100);

    internal CaseLaunchState LaunchStateFor(string gameId) =>
        _launchStates.GetValueOrDefault(gameId, CaseLaunchState.None);
    internal bool HasLaunchFeedback(string gameId) => _launchStates.ContainsKey(gameId);
    internal bool HasFeedbackTimer(string gameId) => _feedbackTimers.ContainsKey(gameId);
    internal int FeedbackTimerCount => _feedbackTimers.Count;
    internal IReadOnlySet<string> RunningGameIds => _runningIds;

    internal bool IsAuroraInputBlocked => _auroraScene.IsInputBlocked;
    private bool AuroraBlocksInput => _auroraScene.IsInputBlocked;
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
            if (IdleAnimation != DockIdleAnimationKind.None) ApplyLiquidAnimationFrame();
        }
    }

    /// <summary>The frame loop may be released while Aurora holds the Dock, so restores request a frame.</summary>
    private void OnAuroraVisualsRestoring()
    {
        if (_liquidInitialized) StartLiquidFrames();
    }

    private void SuppressAuroraInteraction()
    {
        CloseActions();
        CancelPress();
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _simulation.ClearPointer();
        _simulation.ClearFocus();
        if (_liquidInitialized) ApplyLiquidSnapshot();
    }

    internal bool IsAuroraLaunchActive(string gameId) =>
        _launchAnimationHost.ActiveKind(gameId) is { } kind
        && DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting;

    internal bool CompleteAuroraLaunch(string gameId) =>
        IsAuroraLaunchActive(gameId) && _launchAnimationHost.Complete(gameId);

    internal void CancelAuroraLaunch(string gameId)
    {
        if (IsAuroraLaunchActive(gameId)) _launchAnimationHost.Cancel(gameId);
        if (_launchStates.ContainsKey(gameId))
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
            ApplyLiquidSnapshot();
            InvalidateInteractiveBounds();
        }
        NotifyIfLaunchDeferralCleared();
    }

    private void OnLaunchAnimationSessionCompleted(string gameId, DockLaunchAnimationKind kind)
    {
        if (DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting && _launchStates.ContainsKey(gameId))
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
        }
        if (_liquidInitialized) ApplyLiquidSnapshot();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    private void OnLaunchAnimationTimedOut(string gameId, DockLaunchAnimationKind kind)
    {
        if (DockLaunchAnimationCatalog.Get(kind).SupportsAuroraLighting && _launchStates.ContainsKey(gameId))
        {
            ClearLaunchFeedbackFor(gameId);
            UpdateButtonAccessibility();
            UpdateTitle();
        }
        if (_liquidInitialized) ApplyLiquidSnapshot();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    /// <summary>Legacy detached tray shadow; the Liquid Dock renderer draws its own reference shadow.</summary>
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

    /// <summary>Work-area width in DIPs; the stage scales uniformly within this width.</summary>
    public double AvailableWidth
    {
        get => _availableWidth;
        set
        {
            if (!double.IsFinite(value) || value <= 0) return;
            if (Math.Abs(value - _availableWidth) < 0.0001) return;
            _availableWidth = value;
            UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
            ApplyLiquidSnapshot();
            RetargetLiquidMotion();
        }
    }

    public Size PreferredWindowSize => _preferredSize;

    /// <summary>Bottom-centre design anchor of the stage; hosts map it to the selected work area.</summary>
    public Point Anchor
    {
        get => new(_preferredSize.Width * 0.5, _preferredSize.Height);
        set { }
    }

    public bool IsSuspended => _suspended;

    internal int RealizedGameCount => _buttons.Count;
    internal IReadOnlyList<string> RealizedGameIds => _buttons.Keys.ToArray();
    internal bool IsFrameSubscribed => _frameSubscribed;
    internal bool IsIdleFrameTimerRunning => _idleFrameTimer?.IsEnabled == true;
    internal bool IsFrameLoopActive => _frameSubscribed || IsIdleFrameTimerRunning;
    internal double ScrollOffset => _scrollOffset;
    internal double MaximumScroll => _maxScroll;
    /// <summary>Raised when an action menu closes.</summary>
    internal event EventHandler? ActionsClosed;
    /// <summary>Raised when an action menu is on screen.</summary>
    internal event EventHandler? ActionsOpened;
    /// <summary>Stands in for a real popup, which background checks must not open.</summary>
    internal bool? ActionsOpenForTesting { get; set; }
    internal bool IsActionsOpen => ActionsOpenForTesting ?? _actions?.IsOpen == true;
    private void OnActionsClosed() => ActionsClosed?.Invoke(this, EventArgs.Empty);
    internal IReadOnlyList<DockFace> RenderedFaces => _renderedFaces;

    public void SetGames(IReadOnlyList<GameShelfCoreCatalog.GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        Dispatcher.VerifyAccess();
        CloseActions();
        CancelPress();
        _heldId = null;
        _artworkDirectory = artworkDirectory;
        if (cachedArtwork is not null) _cachedArtwork = cachedArtwork;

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
        _runningIds.Clear();
        PruneLaunchFeedbackToGames();
        ScheduleClearForStrandedAuroraRequested(strandedAuroraRequested);
        _cachedArtworkOwned = false;
        _presentations.Clear();
        _buttons.Clear();
        IconLayer.Children.Clear();
        _buttonsDirty = true;
        _syncedButtonsFirst = -1;
        _syncedButtonsLast = -1;
        _lastButtonIconSize = double.NaN;
        _lastNotifiedInteractiveBounds = null;
        _hasLastChromeOverflow = false;
        MarkVisibilityItemHostsDirty();
        MarkWindowRenderItemsDirty();
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _focusId = null;
        _titleId = null;
        _scrollOffset = 0;
        _renderedFacesBuffer.Clear();
        _targetFacesBuffer.Clear();
        _renderedFaces = [];
        _targetFaces = [];
        UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: true);
        RetargetLiquidMotion();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    public void UpdateArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        Dispatcher.VerifyAccess();
        if (_cachedArtwork is null || !_cachedArtworkOwned)
        {
            var merged = _cachedArtwork is null
                ? new Dictionary<string, CachedGameArtwork>(changes, StringComparer.Ordinal)
                : new Dictionary<string, CachedGameArtwork>(_cachedArtwork, StringComparer.Ordinal);
            foreach (var (id, art) in changes) merged[id] = art;
            _cachedArtwork = merged;
            _cachedArtworkOwned = true;
        }
        else if (_cachedArtwork is Dictionary<string, CachedGameArtwork> owned)
        {
            foreach (var (id, art) in changes) owned[id] = art;
        }
        foreach (var (id, art) in changes)
            if (_presentations.TryGetValue(id, out var presentation)) presentation.UpdateArtwork(art);
        MarkWindowRenderItemsDirty();
        if (_liquidInitialized) ApplyLiquidSnapshot();
        UpdateButtonAccessibility();
        InvalidateInteractiveBounds();
    }

    internal void SetRunningGames(IEnumerable<string>? runningIds)
    {
        var next = new HashSet<string>(StringComparer.Ordinal);
        if (runningIds is not null)
        {
            foreach (var id in runningIds)
            {
                if (_gameIndexes.TryGetValue(id, out var index) && !_games[index].IsDemo
                    && !id.StartsWith("demo-", StringComparison.Ordinal))
                    next.Add(id);
            }
        }
        if (_runningIds.SetEquals(next)) return;
        _runningIds.Clear();
        foreach (var id in next) _runningIds.Add(id);
        if (_liquidInitialized) ApplyLiquidSnapshot();
    }

    public void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (state == CaseLaunchState.Launching) CancelAnimationPreview();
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
            var awaitingWindow = state == CaseLaunchState.Requested
                && _launchAnimationHost.ActiveKind(gameId) is { } activeKind
                && DockLaunchAnimationCatalog.Get(activeKind).SupportsAuroraLighting;
            if (state is not CaseLaunchState.Launching && !awaitingWindow) ScheduleFeedbackClear(gameId);
        }
        UpdateButtonAccessibility();
        UpdateTitle();
        if (_liquidInitialized) ApplyLiquidSnapshot();
        if (!_reducedMotion && !_suspended && _loaded && NeedsFrameLoop) StartLiquidFrames();
        InvalidateInteractiveBounds();
        NotifyIfLaunchDeferralCleared();
    }

    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        if (suspended) CancelAnimationPreview();
        _suspended = suspended;
        IsHitTestVisible = !suspended;
        if (suspended)
        {
            CloseActions();
            CancelPress();
            _heldId = null;
            StopLiquidFrames();
            ResetIdleVisualState();
            _pointer = null;
            _pointerActive = false;
            _keyboardMode = false;
            _hoverId = null;
            _focusId = null;
            _titleId = null;
            _menuTargetId = null;
            if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
            ClearLaunchFeedback();
            _simulation.ClearPointer();
            _simulation.ClearFocus();
            _simulation.Suspend();
            _launchAnimationHost.CancelAll();
            _auroraScene.CancelAll();
            UnregisterAllLaunchEnvironments();
            HandleVisibilitySuspended(true);
            ApplyLiquidSnapshot();
            InvalidateInteractiveBounds();
            return;
        }

        HandleVisibilitySuspended(false);
        _simulation.Resume();
        UpdateSystemSettings();
        UpdateLiquidMetricsAndWindow(resetSimulation: false, refreshStyle: true);
        ApplyLiquidSnapshot();
        RetargetLiquidMotion();
        InvalidateInteractiveBounds();
    }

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
        _simulation.ClearPointer();
        _simulation.ClearFocus();
        RetargetLiquidMotion();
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

        if (GetLiquidDockBounds() is { } dockBounds) Add(dockBounds);
        if (TitleHost.IsVisible) Add(BoundsOf(TitleHost));
        if (PreviousButton.IsVisible) Add(BoundsOf(PreviousButton));
        if (NextButton.IsVisible) Add(BoundsOf(NextButton));
        return bounds;
    }

    private Rect? ActivationBounds() => GetLiquidDockBounds();

    private Rect BoundsOf(FrameworkElement element) =>
        element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));

    private void DockView_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
        SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
        UpdateSystemSettings();
        HandleVisibilityLoaded();
        UpdateLiquidMetricsAndWindow(resetSimulation: false, refreshStyle: true);
        ApplyLiquidSnapshot();
        RetargetLiquidMotion();
        InvalidateInteractiveBounds();
    }

    private void DockView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            ResetIdleVisualState();
            SyncAmbientLighting();
            if (!NeedsFrameLoop) StopLiquidFrames();
        }
        else if (IdleAnimation != DockIdleAnimationKind.None)
        {
            ApplyLiquidAnimationFrame();
        }
    }

    private void DockView_Unloaded(object sender, RoutedEventArgs e)
    {
        CancelAnimationPreview();
        _loaded = false;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        StopLiquidFrames();
        ResetIdleVisualState();
        ClearLaunchFeedback();
        _launchAnimationHost.CancelAll();
        _auroraScene.CancelAll();
        UnregisterAllLaunchEnvironments();
        HandleVisibilityUnloaded();
        CloseActions();
        _menuForeground.Dispose();
        CancelPress();
        _pointer = null;
        _pointerActive = false;
        _keyboardMode = false;
        _hoverId = null;
        _titleId = null;
        _simulation.ClearPointer();
        _simulation.ClearFocus();
        _simulation.Suspend();
        // Ambient lighting: release the glow and its state; recreated on first use next load.
        _ambientLight?.Dispose();
        _ambientLight = null;
        _ambientActiveId = null;
        InvalidateInteractiveBounds();
    }

    private void UserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_loaded) ApplyTheme();
        });
    }

    private void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) ApplyTheme();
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
                StopLiquidFrames();
                ResetIdleVisualState();
                _simulation.Suspend();
                SettleLiquidSimulationForReducedMotion();
                if (_liquidInitialized) ApplyLiquidSnapshot();
            }
            else
            {
                _simulation.Resume();
                RetargetLiquidMotion();
            }
        }
        SyncVisibilityReducedMotion();

        if (SystemParameters.HighContrast != _highContrast)
        {
            _highContrast = SystemParameters.HighContrast;
            if (_highContrast) ResetIdleVisualState();
            ApplyTheme();
            if (_liquidInitialized) ApplyLiquidSnapshot();
            if (!NeedsFrameLoop) StopLiquidFrames();
        }

        // Live reduced-motion/High Contrast changes re-bind the ambient glow options; the
        // saved Dynamic Ambient Lighting preference itself is untouched.
        RefreshAmbientLightSystemPreferences();
    }

    internal void ApplyLaunchReducedMotion(bool reduced)
    {
        _reducedMotion = reduced;
        if (reduced)
        {
            StopIdleFrameTimer();
            ResetIdleVisualState();
        }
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
        // The Liquid Dock renderer owns its own reference ambient shadow. Never attach the
        // legacy tray DropShadowEffect to the Tray host that contains the live liquid surface;
        // legacy Separate + shadow preferences remain persisted but must not leak a second shadow.
        Tray.Effect = null;
        TrayOutline.BorderThickness = _style == DockStyle.Connected ? new Thickness(1, 1, 1, 0) : new Thickness(1);
        TraySurface.Effect = null;
        UpdateButtonAccessibility();
        if (_liquidInitialized) ApplyLiquidSnapshot();
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void RetargetMotion() => RetargetLiquidMotion();
    private void ApplyMotionSnapshot() => ApplyLiquidSnapshot();

    private void StartFrames() => StartLiquidFrames();
    private void StopFrames() => StopLiquidFrames();

    private bool IsPureIdle =>
        _simulation.IsSettled
        && !_launchAnimationHost.IsAnyActive
        && !_auroraScene.IsInputBlocked
        && !IsVisibilityAnimating;

    /// <summary>
    /// Starts the frame loop, or moves it between its two drivers: a ~30 FPS timer for pure idle
    /// contour motion (so WPF's render loop is not held at display rate) and Rendering otherwise.
    /// Motion is time-based and the last timestamp carries across a handover.
    /// </summary>
    private void StartLiquidFrames()
    {
        if (_suspended || _reducedMotion || !_loaded) return;
        if (!IsFrameLoopActive) _lastFrameTimestamp = Stopwatch.GetTimestamp();
        if (IsPureIdle && (ShouldAnimateIdleContour || _idleBlend > 0.001))
        {
            UnsubscribeRendering();
            if (_idleFrameTimer is null)
            {
                _idleFrameTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
                {
                    Interval = IdleFrameInterval
                };
                _idleFrameTimer.Tick += IdleFrameTimer_Tick;
            }
            if (!_idleFrameTimer.IsEnabled) _idleFrameTimer.Start();
            return;
        }

        StopIdleFrameTimer();
        if (_frameSubscribed) return;
        _lastRenderingTime = TimeSpan.MinValue;
        CompositionTarget.Rendering += CompositionTarget_Rendering;
        _frameSubscribed = true;
    }

    private void StopLiquidFrames()
    {
        StopIdleFrameTimer();
        UnsubscribeRendering();
    }

    private void StopIdleFrameTimer() => _idleFrameTimer?.Stop();

    private void UnsubscribeRendering()
    {
        if (!_frameSubscribed) return;
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        _frameSubscribed = false;
    }

    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        // WPF can raise Rendering more than once for one composed frame.
        if (e is RenderingEventArgs rendering)
        {
            if (rendering.RenderingTime == _lastRenderingTime) return;
            _lastRenderingTime = rendering.RenderingTime;
        }
        AdvanceLiquidFrame();
    }

    private void IdleFrameTimer_Tick(object? sender, EventArgs e)
    {
        // Interaction, launch or visibility motion needs display-rate frames.
        if (!IsPureIdle) StartLiquidFrames();
        else AdvanceLiquidFrame();
    }

    private void AdvanceLiquidFrame()
    {
        if (_suspended || _reducedMotion || !_loaded)
        {
            ResetIdleVisualState();
            StopLiquidFrames();
            return;
        }
        var now = Stopwatch.GetTimestamp();
        var elapsed = TimeSpan.FromSeconds((now - _lastFrameTimestamp) / (double)Stopwatch.Frequency);
        if (elapsed <= TimeSpan.Zero) return;
        _lastFrameTimestamp = now;

        if (IsPureIdle)
        {
            AdvanceIdleState(elapsed.TotalSeconds);
            ApplyLiquidAnimationFrame();
            if (NeedsFrameLoop) StartLiquidFrames();
            else StopLiquidFrames();
            return;
        }

        var layoutMoving = !_simulation.IsSettled;
        if (layoutMoving) _simulation.Step(elapsed);
        AdvanceIdleState(elapsed.TotalSeconds);
        if (layoutMoving) ApplyLiquidSnapshot();
        else ApplyLiquidAnimationFrame();
        if (_launchAnimationHost.IsAnyActive)
            _launchAnimationHost.RefreshVisualMetrics();
        if (!NeedsFrameLoop) StopLiquidFrames();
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

    private void UpdateTitle()
    {
        _titleId = null;
        if (TitleHost is not null) TitleHost.Visibility = Visibility.Collapsed;
    }

    private void ScrollBy(double delta)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput || _maxScroll <= 0.5) return;
        CancelPress();
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        _keyboardMode = false;
        _simulation.ClearPointer();
        if (!LiquidScrollBy(delta)) return;
        RetargetLiquidMotion();
        InvalidateInteractiveBounds();
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e) =>
        ScrollBy(-Math.Max(_columnWidth, _metrics.StageWidth * 0.8));

    private void NextButton_Click(object sender, RoutedEventArgs e) =>
        ScrollBy(Math.Max(_columnWidth, _metrics.StageWidth * 0.8));

    private void EmptySettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DockView_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { e.Handled = true; return; }
        if (_suspended || _actions?.IsOpen == true) return;
        MovePointer(e.GetPosition(this));
    }

    private void MovePointer(Point point)
    {
        if (_heldId is not null) return;
        // Layout raises MouseMove under a stationary pointer too.
        var byUser = !_menuJustClosed && (_lastMove is not { } last || (point - last).Length >= 0.5);
        _menuJustClosed = false;
        _lastMove = point;
        var previous = HighlightedId;
        _pointer = point;
        _pointerActive = true;
        _keyboardMode = false;
        var global = LiquidUpdatePointer(point);
        _pointerActive = _simulation.PointerActive;
        _hoverId = global >= 0 && global < _games.Count ? _games[global].Id : null;
        if (byUser && _hoverId is not null && _hoverId != previous) GameHighlighted?.Invoke(this, EventArgs.Empty);
        UpdateGameCursor(point);
        RetargetLiquidMotion(coalesceIfAnimating: true);
    }

    private string? HighlightedId => _keyboardMode ? _focusId : _hoverId;
    /// <summary>The first move after a menu only restores the hover the menu took away.</summary>
    private bool _menuJustClosed;
    /// <summary>Last pointer position; unlike <see cref="_pointer"/> it survives refreshes and keyboard navigation.</summary>
    private Point? _lastMove;

    /// <summary>The covers are drawn, not elements, so the hand follows the same hit test as a click.</summary>
    private void UpdateGameCursor(Point point) => Cursor = LiquidHitTest(point) >= 0 ? Cursors.Hand : null;

    private void DockView_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastMove = null;
        if (_actions?.IsOpen == true || _heldId is not null) return;
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        Cursor = null;
        _simulation.ClearPointer();
        RetargetLiquidMotion();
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
        var index = LiquidHitTest(point);
        if (index < 0 || index >= _games.Count)
        {
            _pointer = point;
            _pointerActive = true;
            _keyboardMode = false;
            _hoverId = null;
            var missGlobal = LiquidUpdatePointer(point);
            _pointerActive = _simulation.PointerActive;
            _hoverId = missGlobal >= 0 && missGlobal < _games.Count ? _games[missGlobal].Id : null;
            RetargetLiquidMotion();
            return;
        }

        _pressedId = _games[index].Id;
        _pressedIndex = index;
        _pressedForDetails = DetailsKeyHeld(); // Read now: the key may be up again before the button is.
        _pressPoint = point;
        _pointer = point;
        _pointerActive = true;
        _keyboardMode = false;
        _hoverId = _pressedId;
        LiquidUpdatePointer(point);
        CaptureMouse();
        if (_buttons.TryGetValue(_pressedId, out var button)) button.Focus();
        RetargetLiquidMotion();
        e.Handled = true;
    }

    private void DockView_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) { CancelPress(releaseCapture: true); e.Handled = true; return; }
        if (_pressedId is null) return;
        var id = _pressedId;
        var index = _pressedIndex;
        var details = _pressedForDetails;
        var point = e.GetPosition(this);
        CancelPress(releaseCapture: true);
        e.Handled = true;
        if (_suspended || _actions?.IsOpen == true || index < 0 || index >= _games.Count) return;
        if (!string.Equals(_games[index].Id, id, StringComparison.Ordinal)) return;
        if ((point - _pressPoint).Length > Math.Max(SystemParameters.MinimumHorizontalDragDistance,
                SystemParameters.MinimumVerticalDragDistance)) return;
        var hit = LiquidHitTest(point);
        if (hit != index) return;
        if (details) RequestDetails(index);
        else RequestLaunch(index);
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
        var index = LiquidHitTest(point);
        if (index >= 0 && index < _games.Count)
        {
            OpenGameActions(index);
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

    private void RequestLaunch(int index)
    {
        if (_suspended || index < 0 || index >= _games.Count) return;
        if (!_reducedMotion && !AuroraBlocksInput && !VisibilityBlocksInput && _launchAnimation.IsNone)
            InjectLiquidRipple(index);
        GameLaunchRequested?.Invoke(this, _games[index]);
        if (!_reducedMotion && _loaded && !_simulation.IsSettled) StartLiquidFrames();
    }

    private void RequestDetails(int index)
    {
        if (_suspended || AuroraBlocksInput || VisibilityBlocksInput || index < 0 || index >= _games.Count) return;
        GameActionRequested?.Invoke(this, new GameActionRequest(_games[index], GameAction.Details));
    }

    LitGame? IGameDetailsSource.GetLitGame(string gameId)
    {
        if (_suspended || !IsVisible || PresentationSource.FromVisual(IconLayer) is null
            || !_presentations.TryGetValue(gameId, out var presentation)
            || GetLiquidCover(gameId) is not { } cover) return null;
        var outline = cover.Outline.CloneCurrentValue();
        outline.Transform = new MatrixTransform(outline.Transform.Value * new Matrix(1, 0, 0, 1, -cover.Bounds.Left, -cover.Bounds.Top));
        outline.Freeze();
        return new(new Rect(IconLayer.PointToScreen(cover.Bounds.TopLeft), IconLayer.PointToScreen(cover.Bounds.BottomRight)),
            outline, presentation.DockArtwork);
    }

    void IGameDetailsSource.HoldGame(string? gameId)
    {
        if (_heldId == gameId) return;
        _heldId = gameId;
        if (_suspended) return;
        if (gameId is not null && !_keyboardMode)
        {
            // The click also focused the game. Drop that, or its cover would stay enlarged once the details close.
            _focusId = null;
            if (IsKeyboardFocusWithin)
            {
                FocusManager.SetFocusedElement(FocusManager.GetFocusScope(this), null);
                Keyboard.ClearFocus();
            }
        }
        else if (gameId is null && !IsKeyboardFocusWithin)
        {
            // Focus went to the details or another window meanwhile. If it returns, it enlarges its game again.
            _focusId = null;
            _keyboardMode = false;
        }
        // Like an open game menu: the cover stays up without a pointer over it.
        _hoverId = gameId;
        _pointer = null;
        _pointerActive = false;
        _simulation.ClearPointer();
        var id = gameId ?? _focusId;
        if (id is not null && LiquidLocalFromGlobal(IndexOf(id)) is var local and >= 0) _simulation.SetFocus(local);
        else _simulation.ClearFocus();
        if (gameId is null) _menuJustClosed = true; // The next move only restores hover; it is not a new highlight.
        RetargetLiquidMotion();
        SyncIdlePlayback();
    }

    private void InjectLiquidRipple(int globalIndex)
    {
        var local = LiquidLocalFromGlobal(globalIndex);
        if (local >= 0 && local < _windowCount)
            _simulation.InjectLaunchRipple(local);
    }

    private void DockView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_suspended) return;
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
                if (AuroraBlocksInput || VisibilityBlocksInput) { e.Handled = true; return; }
                var launchId = _keyboardMode ? _focusId : _hoverId ?? _focusId;
                var launchIndex = launchId is null ? -1 : IndexOf(launchId);
                if (launchIndex < 0) return;
                if (DetailsKeyHeld()) RequestDetails(launchIndex);
                else RequestLaunch(launchIndex);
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

    private int IndexOf(string id) => _gameIndexes.TryGetValue(id, out var index) ? index : -1;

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
        var previous = HighlightedId;
        FocusIndex(current);
        if (_focusId is not null && _keyboardMode && _focusId != previous) GameHighlighted?.Invoke(this, EventArgs.Empty);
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
        _simulation.ClearPointer();
        var scrolled = EnsureLiquidIndexVisible(index);
        if (scrolled)
        {
            UpdateLiquidMetricsAndWindow(resetSimulation: true, refreshStyle: false);
        }
        var local = LiquidLocalFromGlobal(index);
        if (local >= 0)
        {
            _simulation.SetFocus(local);
        }
        ApplyLiquidSnapshot();
        RetargetLiquidMotion();
        if (_buttons.TryGetValue(_focusId, out var button)) button.Focus();
        UpdateTitle();
        InvalidateInteractiveBounds();
    }

    private void Icon_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        if (sender is not Button { DataContext: GameCasePresentation presentation }) return;
        // Tab between games. FocusIndex has already set the id, and a press has an active pointer.
        var tabbed = !_pointerActive && _focusId != presentation.Game.Id
            && e.OldFocus is Button { DataContext: GameCasePresentation };
        _focusId = presentation.Game.Id;
        if (tabbed) GameHighlighted?.Invoke(this, EventArgs.Empty);
        if (!_pointerActive)
        {
            _keyboardMode = true;
            var local = LiquidLocalFromGlobal(IndexOf(_focusId));
            if (local >= 0) _simulation.SetFocus(local);
        }
        RetargetLiquidMotion();
    }

    private void DockView_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (AuroraBlocksInput || VisibilityBlocksInput) return;
        if (e.NewFocus is Button { DataContext: GameCasePresentation presentation })
        {
            _focusId = presentation.Game.Id;
            if (!_pointerActive)
            {
                _keyboardMode = true;
                var local = LiquidLocalFromGlobal(IndexOf(_focusId));
                if (local >= 0) _simulation.SetFocus(local);
            }
            RetargetLiquidMotion();
        }
    }

    private void DockView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_actions?.IsOpen == true || _heldId is not null) return;
        if (e.NewFocus is DependencyObject target && IsAncestorOf(target)) return;
        _focusId = null;
        if (!_pointerActive) _keyboardMode = false;
        _simulation.ClearFocus();
        RetargetLiquidMotion();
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
        var local = LiquidLocalFromGlobal(index);
        if (local >= 0) _simulation.SetFocus(local);
        RetargetLiquidMotion();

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
            ActionsOpened?.Invoke(this, EventArgs.Empty);
        };
        menu.Items.Add(new MenuItem { Header = game.Title, IsEnabled = false });
        menu.Items.Add(new Separator());
        Add("Play", () => RequestLaunch(IndexOf(game.Id)));
        Add("Details", () => Request(GameAction.Details));
        Add("Edit metadata…", () => Request(GameAction.EditMetadata), CanEditGames);
        Add("Artwork…", () => Request(GameAction.Artwork));
        Add("Play history…", () => Request(GameAction.History), !game.IsDemo || ShowsSampleHistory);
        Add("Open folder", () => Request(GameAction.OpenFolder), InstallFolder.IsOffered(game));
        Add("Toggle favorite", () => Request(GameAction.ToggleFavorite), CanEditGames);
        menu.Items.Add(new Separator());
        Add("Move left", () => Request(GameAction.MoveLeft), CanEditGames && CanReorderGames && index > 0);
        Add("Move right", () => Request(GameAction.MoveRight), CanEditGames && CanReorderGames && index < _games.Count - 1);
        menu.Items.Add(new Separator());
        Add("Remove from shelf", () => Request(GameAction.Remove), CanEditGames);
        menu.Items.Add(new Separator());
        PopulateAppActions?.Invoke(menu);
        var menuHost = _menuForeground.Open(this, target);
        if (menuHost?.RootVisual is UIElement anchor) menu.PlacementTarget = anchor;
        menu.Closed += (_, _) =>
        {
            _menuForeground.Release(menuHost, deferDispose: true);
            OnActionsClosed();
            if (!ReferenceEquals(_actions, menu)) return;
            _outsideClick?.Dispose();
            _outsideClick = null;
            _actions = null;
            _menuTargetId = null;
            _menuJustClosed = true;
            _hoverId = null;
            _pointerActive = false;
            _simulation.ClearPointer();
            if (_focusId is not null && LiquidLocalFromGlobal(IndexOf(_focusId)) is var focusLocal and >= 0)
                _simulation.SetFocus(focusLocal);
            else
                _simulation.ClearFocus();
            RetargetLiquidMotion();
        };
        _actions = menu;
        menu.IsOpen = true;
        if (!menu.IsOpen) _menuForeground.Release(menuHost, deferDispose: false);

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

    private GameCasePresentation CreatePresentation(GameShelfCoreCatalog.GameEntry game)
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
            BorderBrush = Brushes.White,
            Background = Brushes.Transparent
        };
        AutomationProperties.SetName(button, presentation.Title);
        AutomationProperties.SetHelpText(button, presentation.InvocationHelp);
        button.GotKeyboardFocus += Icon_GotKeyboardFocus;
        button.ApplyTemplate();
        if (button.Template.FindName("Face", button) is Border face)
        {
            face.Width = _iconSize;
            face.Height = _iconSize;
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
        if (Resources["DockTextBrush"] is Brush text) button.Foreground = text;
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

    private void RegisterLaunchEnvironment(string gameId, Button button)
    {
        if (button.Template.FindName("LaunchContentHost", button) is not FrameworkElement content ||
            button.Template.FindName("LaunchOverlay", button) is not Panel overlay)
            return;
        var environment = new DockLaunchAnimationEnvironment(content, overlay, _iconSize)
        {
            BaseSizeProvider = () => _iconSize,
            BehindOverlayLayer = button.Template.FindName("LaunchBackOverlay", button) as Panel,
            AuroraScene = _auroraScene,
            VisualMetricsProvider = () => BuildLaunchVisualMetrics(gameId),
            LiquidSurfaceImpulse = (strength, upwardBias, widthScale) => InjectLaunchSurfaceImpulse(gameId, strength, upwardBias, widthScale)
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
        if (_spotlightPriorOpacity.Remove(gameId, out var prior)
            && _buttons.TryGetValue(gameId, out var button))
            button.Opacity = prior;
        _launchAnimationHost.Unregister(gameId);
    }

    private void UnregisterAllLaunchEnvironments()
    {
        _launchAnimationHost.CancelAll();
        _spotlightKey = null;
        RestoreSpotlightDim();
        foreach (var id in _launchEnvironments.Keys.ToArray())
            _launchAnimationHost.Unregister(id);
        _launchEnvironments.Clear();
        _buttonsDirty = true;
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
        if (_liquidInitialized) ApplyLiquidSnapshot();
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
        if (_liquidInitialized) ApplyLiquidSnapshot();
    }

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
        if (_liquidInitialized) ApplyLiquidSnapshot();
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
            if (_liquidInitialized) ApplyLiquidSnapshot();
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
        if (_liquidInitialized) ApplyLiquidSnapshot();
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
