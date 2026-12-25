using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using System.ComponentModel;
using GameShelf.App.Hosting;
using GameShelf.App.Controls;
using GameShelf.App.Details;
using GameShelf.App.Presentation;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Artwork;

namespace GameShelf.App.Views;

public partial class ShelfView : UserControl, IGameDetailsSource
{
    public static readonly DependencyProperty MenuProperty = DependencyProperty.Register(
        nameof(Menu), typeof(ShelfMenu), typeof(ShelfView),
        new PropertyMetadata(null, Menu_Changed));
    public static readonly DependencyProperty ItemScaleProperty = DependencyProperty.Register(
        nameof(ItemScale), typeof(double), typeof(ShelfView), new PropertyMetadata(1.0, ItemScale_Changed),
        value => value is double scale && double.IsFinite(scale)
            && scale is >= UserSettings.MinimumShelfItemScale and <= UserSettings.MaximumShelfItemScale);
    private GameCase? _activeCase;
    private Size _notifiedPreferredSize = new(double.NaN, double.NaN);
    private GameCase? _focusedCase;
    private Point? _lastPointer;
    private GameCase? _mouseFocusedCase, _actionCase;
    private ContextMenu? _actions;
    private ContextMenuOutsideClick? _outsideClick;
    private readonly DesktopMenuForeground _menuForeground = new();
    private readonly DispatcherTimer _pointerCheck;
    private readonly Dictionary<string, CaseLaunchState> _launchStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DispatcherTimer> _feedbackTimers = new(StringComparer.Ordinal);
    private string? _pinnedLaunchId;
    /// <summary>The game whose details are open; its cover stays expanded.</summary>
    private string? _heldId;
    /// <summary>Whether the last press on a case asked for details; null for a click that began on the keyboard.</summary>
    private bool? _pressForDetails;
    internal Func<bool> DetailsKeyHeld { get; set; } = DetailsGesture.IsHeld;
    private readonly Dictionary<string, GameCasePresentation> _presentations = new(StringComparer.Ordinal);
    private GameCase[]? _interactiveCases;
    private ScrollContentPresenter? _interactiveViewport;
    private ScrollBar? _interactiveScrollbar;
    private readonly HashSet<FrameworkElement> _interactiveVisuals = [];
    private int? _unfilteredVisibleCount;
    private string? _artworkDirectory;
    private static readonly DependencyPropertyDescriptor ViewportTemplateDescriptor =
        DependencyPropertyDescriptor.FromProperty(Control.TemplateProperty, typeof(ScrollViewer));

    public ShelfView()
    {
        InitializeComponent();
        AmbientLightingInitialize();
        UpdateGeometry();
        SizeChanged += InteractiveVisual_SizeChanged;
        ShelfRow.SizeChanged += InteractiveVisual_SizeChanged;
        MenuPresenter.SizeChanged += InteractiveVisual_SizeChanged;
        Viewport.ScrollChanged += (_, _) =>
        {
            UpdateNoResultsArea();
            InvalidateInteractiveBounds();
        };
        Cases.ItemContainerGenerator.ItemsChanged += (_, _) => InvalidateInteractiveVisuals();
        Cases.ItemContainerGenerator.StatusChanged += (_, _) => InvalidateInteractiveVisuals();
        Loaded += (_, _) =>
        {
            ViewportTemplateDescriptor.AddValueChanged(Viewport, ViewportTemplate_Changed);
            InvalidateInteractiveVisuals();
            if (NoResults.Visibility == Visibility.Visible) UpdateNoResultsArea();
        };
        Unloaded += (_, _) =>
        {
            ViewportTemplateDescriptor.RemoveValueChanged(Viewport, ViewportTemplate_Changed);
            InvalidateInteractiveVisuals();
        };
        // Native mouse messages can be coalesced while animated geometry/input regions change.
        // Reconcile only while a pointer interaction is active; idle shelves do not poll.
        _pointerCheck = new(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        _pointerCheck.Tick += (_, _) => ReconcilePointer();
        Unloaded += (_, _) => { _pointerCheck.Stop(); ClearLaunchFeedback(false); if (_actions is not null) _actions.IsOpen = false; _menuForeground.Dispose(); };
    }

    public event EventHandler? ClearFiltersRequested;
    public void SetNoResults(bool visible)
    {
        NoResults.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) UpdateNoResultsArea();
        InvalidateInteractiveBounds();
    }
    private void ClearFilters_Click(object sender, RoutedEventArgs e) => ClearFiltersRequested?.Invoke(this, EventArgs.Empty);

    public event EventHandler<GameEntry>? CaseInvoked;
    public event EventHandler<GameActionRequest>? GameActionRequested;
    public Action<ContextMenu>? PopulateAppActions { get; set; }
    public bool CanEditGames { get; set; }
    /// <summary>Development sample sessions also cover demo games, so their history can be opened.</summary>
    internal bool ShowsSampleHistory { get; set; } = Application.Current is App { SamplePlaytime: true };
    public bool CanReorderGames { get; set; } = true;
    public bool IsFilterActive { get; set; }
    internal bool IsSuspended { get; private set; }
    internal bool HasLaunchFeedback => _launchStates.Count > 0;
    /// <summary>Raised when the last launch feedback on this view is gone.</summary>
    internal event EventHandler? LaunchFeedbackEnded;
    internal bool IsPointerTracking => _pointerCheck.IsEnabled;
    internal bool IsWatchingOutsideClicks => _outsideClick?.IsActive == true;
    /// <summary>Raised when the user moves to another case, not when a refresh, launch or closing menu changes it.</summary>
    internal event EventHandler? GameHighlighted;
    internal event EventHandler? InteractiveBoundsInvalidated;
    /// <summary>Raised when <see cref="PreferredWidth"/> or <see cref="Height"/> changes (catalog size, item scale or board).</summary>
    internal event EventHandler? PreferredSizeChanged;

    /// <summary>
    /// Width in DIPs that fits every case spine with one cover fully expanded, and the shelf board,
    /// so hover never needs the scrollbar when the work area is wide enough. Never narrower than the
    /// original 1040-DIP shelf; hosts clamp it to the work area, where the scrollbar remains the overflow path.
    /// </summary>
    public double PreferredWidth => CalculatePreferredWidth(_unfilteredVisibleCount ?? Cases.Items.Count, ItemScale, Menu?.Appearance);

    /// <summary>Sets the visible unfiltered count used for stable host/board geometry.</summary>
    public void SetUnfilteredVisibleCount(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (_unfilteredVisibleCount == count) return;
        _unfilteredVisibleCount = count;
        UpdateGeometry();
    }

    internal static double CalculatePreferredWidth(int caseCount, double itemScale, ShelfBoardAppearance? board)
    {
        var row = Math.Max(ExpandedRowWidth(caseCount), board is null ? 0 : BoardWidth(caseCount, board));
        // The 8-DIP viewport padding on each side is not scaled; 2 DIPs of slack keep
        // device-pixel rounding from tipping an exact fit into overflow.
        return Math.Max(1040 * itemScale, row * itemScale + 16 + 2);
    }

    /// <summary>Unscaled width of all spines with one of them opened to a cover.</summary>
    internal static double ExpandedRowWidth(int caseCount) => caseCount <= 0 ? 0
        : caseCount * (ShelfMetrics.SpineWidth + ShelfMetrics.Gap) + ShelfMetrics.CoverWidth - ShelfMetrics.SpineWidth;

    /// <summary>Unscaled board width: fixed, or the expanded row plus a small overhang on each side.</summary>
    internal static double BoardWidth(int caseCount, ShelfBoardAppearance board) => board.FitsCases
        ? Math.Max(ShelfMetrics.CoverWidth, ExpandedRowWidth(caseCount)) + 2 * ShelfMetrics.BoardOverhang
        : board.Width;

    public ShelfMenu? Menu { get => (ShelfMenu?)GetValue(MenuProperty); set => SetValue(MenuProperty, value); }
    public double ItemScale { get => (double)GetValue(ItemScaleProperty); set => SetValue(ItemScaleProperty, value); }

    internal void SetTitleFont(string? name, double sizePercent)
    {
        GameCase.SetTitleFontFamily(this, GameTitleFont.Resolve(name, GameTitleFont.ShelfDefault));
        GameCase.SetTitleScale(this, sizePercent / 100);
    }

    internal void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (IsSuspended) return;
        if (state == CaseLaunchState.None)
        {
            ClearLaunchFeedbackFor(gameId);
        }
        else
        {
            _launchStates[gameId] = state;
            _pinnedLaunchId = gameId;
            if (_presentations.TryGetValue(gameId, out var item)) item.LaunchState = state;
            CancelFeedbackTimer(gameId);
            if (state != CaseLaunchState.Launching) ScheduleFeedbackClear(gameId);
        }
        if (_actions is not null) _actions.IsOpen = false;
        _lastPointer = null;
        Activate(null);
    }

    private void ScheduleFeedbackClear(string gameId)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(2.4) };
        timer.Tick += (_, _) =>
        {
            ClearLaunchFeedbackFor(gameId);
            ReconcilePointer();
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
        var ended = _launchStates.Remove(gameId) && _launchStates.Count == 0;
        if (_pinnedLaunchId == gameId)
            _pinnedLaunchId = _launchStates.FirstOrDefault(pair => pair.Value == CaseLaunchState.Launching).Key
                ?? _launchStates.Keys.FirstOrDefault();
        if (_presentations.TryGetValue(gameId, out var item)) item.LaunchState = CaseLaunchState.None;
        if (ended) LaunchFeedbackEnded?.Invoke(this, EventArgs.Empty);
    }

    private void PruneLaunchFeedback(IReadOnlyList<GameEntry> games)
    {
        var hadFeedback = HasLaunchFeedback;
        var present = games.Select(game => game.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _launchStates.Keys.ToArray())
        {
            if (present.Contains(id)) continue;
            CancelFeedbackTimer(id);
            _launchStates.Remove(id);
        }
        if (_pinnedLaunchId is null || !_launchStates.ContainsKey(_pinnedLaunchId))
            _pinnedLaunchId = _launchStates.FirstOrDefault(pair => pair.Value == CaseLaunchState.Launching).Key
                ?? _launchStates.Keys.FirstOrDefault();
        if (hadFeedback && !HasLaunchFeedback) LaunchFeedbackEnded?.Invoke(this, EventArgs.Empty);
    }

    private void ClearLaunchFeedback(bool reconcile = true)
    {
        var hadFeedback = HasLaunchFeedback;
        foreach (var timer in _feedbackTimers.Values) timer.Stop();
        _feedbackTimers.Clear();
        _launchStates.Clear();
        _pinnedLaunchId = null;
        foreach (var item in _presentations.Values) item.LaunchState = CaseLaunchState.None;
        _lastPointer = null;
        if (reconcile) ReconcilePointer();
        if (hadFeedback) LaunchFeedbackEnded?.Invoke(this, EventArgs.Empty);
    }

    private static void ItemScale_Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var shelf = (ShelfView)sender;
        var scale = (double)e.NewValue;
        var transform = new ScaleTransform(scale, scale);
        transform.Freeze();
        shelf.ShelfRow.LayoutTransform = transform;
        shelf.UpdateGeometry();
        shelf.InvalidateInteractiveBounds();
    }

    private static void Menu_Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var shelf = (ShelfView)sender;
        if (e.OldValue is ShelfMenu previous) previous.AppearanceChanged -= shelf.Menu_AppearanceChanged;
        if (e.NewValue is ShelfMenu current) current.AppearanceChanged += shelf.Menu_AppearanceChanged;
        shelf.UpdateGeometry();
        shelf.InvalidateInteractiveVisuals();
    }

    private void Menu_AppearanceChanged(object? sender, EventArgs e)
    {
        UpdateGeometry();
        InvalidateInteractiveBounds();
    }

    /// <summary>Sizes the board and the view's height from the catalog, item scale and board appearance.</summary>
    private void UpdateGeometry()
    {
        var board = Menu?.Appearance;
        var boardHeight = board?.Height ?? 0;
        MenuPresenter.Width = board is null ? double.NaN : BoardWidth(_unfilteredVisibleCount ?? Cases.Items.Count, board);
        // Keep the case headroom, viewport padding and scrollbar usable at every item and board size.
        Height = (ShelfMetrics.RowHeight + boardHeight) * ItemScale + ShelfMetrics.ViewHeight - ShelfMetrics.RowHeight;
        UpdateNoResultsArea();
        var size = new Size(PreferredWidth, Height);
        if (size == _notifiedPreferredSize) return;
        _notifiedPreferredSize = size;
        PreferredSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetSuspended(bool suspended)
    {
        if (IsSuspended == suspended) return;
        IsSuspended = suspended;
        if (suspended) SuspendAmbientLighting(); else SyncAmbientLighting();
        InvalidateInteractiveBounds();
        IsHitTestVisible = !suspended;
        if (!suspended) { Menu?.SetSuspended(false); return; }
        ClearLaunchFeedback(false);
        _pointerCheck.Stop();
        if (_actions is not null) _actions.IsOpen = false;
        _menuForeground.Dispose();
        if (IsMouseCaptureWithin) Mouse.Capture(null);
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        _heldId = null;
        _activeCase = _focusedCase = _mouseFocusedCase = _actionCase = null;
        _lastPointer = null;
        Menu?.SetSuspended(true);
        foreach (var item in Cases.Items)
            FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item))?.ResetExpansion();
        _pointerCheck.Stop(); // Closing a popup may have requested reconciliation.
    }

    /// <summary>Visible face/scrollbar bounds in this view's DIPs, without transparent padding.</summary>
    public IReadOnlyList<Rect> GetInteractiveBounds()
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = DesktopRegionDiagnostics.Measure(DesktopRegionDiagnostics.Operation.Bounds);
#endif
        var bounds = new List<Rect>();
        if (IsSuspended) return bounds;
        EnsureInteractiveVisuals();
        var presenter = _interactiveViewport;
        if (presenter is null || !IsLoaded) return bounds;
        var viewport = presenter.TransformToAncestor(this).TransformBounds(new Rect(presenter.RenderSize));
        if (Menu is { IsVisible: true } menu)
        {
            var menuBounds = menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize));
            menuBounds.Intersect(viewport);
            if (!menuBounds.IsEmpty && menuBounds.Width > 0 && menuBounds.Height > 0) bounds.Add(menuBounds);
        }
        if (NoResults.IsVisible)
        {
            var rect = NoResults.TransformToAncestor(this).TransformBounds(new Rect(NoResults.RenderSize));
            rect.Intersect(viewport);
            rect.Intersect(NoResultsArea.TransformToAncestor(this).TransformBounds(new Rect(NoResultsArea.RenderSize)));
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) bounds.Add(rect);
        }
        foreach (var gameCase in _interactiveCases ?? [])
        {
            if (!gameCase.IsVisible) continue;
            var rect = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            rect.Intersect(viewport);
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) bounds.Add(rect);
        }
        var scrollbar = _interactiveScrollbar;
        if (scrollbar is { IsVisible: true, ActualHeight: > 0, ActualWidth: > 0 })
            bounds.Add(scrollbar.TransformToAncestor(this).TransformBounds(new Rect(scrollbar.RenderSize)));
        return bounds;
    }

    private void UpdateNoResultsArea()
    {
        if (NoResults.Visibility != Visibility.Visible) return;
        var presenter = _interactiveViewport ?? FindDescendant<ScrollContentPresenter>(Viewport);
        if (presenter is null || MenuPresenter.RenderSize.Height <= 0) return;
        var viewport = presenter.TransformToAncestor(this).TransformBounds(new Rect(presenter.RenderSize));
        var board = MenuPresenter.TransformToAncestor(this).TransformBounds(new Rect(MenuPresenter.RenderSize));
        var height = ShelfMetrics.CaseHeight * ItemScale;
        var left = viewport.Left;
        var top = board.Top - height;
        if (Canvas.GetLeft(NoResultsArea) == left && Canvas.GetTop(NoResultsArea) == top
            && NoResultsArea.Width == viewport.Width && NoResultsArea.Height == height) return;
        Canvas.SetLeft(NoResultsArea, left);
        Canvas.SetTop(NoResultsArea, top);
        NoResultsArea.Width = viewport.Width;
        NoResultsArea.Height = height;
        InvalidateInteractiveBounds();
    }

    private void InvalidateInteractiveBounds() => InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);

    private void InteractiveVisual_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (NoResults.Visibility == Visibility.Visible) UpdateNoResultsArea();
        InvalidateInteractiveBounds();
    }
    private void InteractiveVisual_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => InvalidateInteractiveBounds();
    private void ViewportTemplate_Changed(object? sender, EventArgs e) => InvalidateInteractiveVisuals();
    private void InteractiveVisual_Unloaded(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource)) InvalidateInteractiveVisuals();
    }

    private void InvalidateInteractiveVisuals()
    {
        foreach (var visual in _interactiveVisuals)
        {
            visual.SizeChanged -= InteractiveVisual_SizeChanged;
            visual.IsVisibleChanged -= InteractiveVisual_IsVisibleChanged;
            visual.Unloaded -= InteractiveVisual_Unloaded;
        }
        _interactiveVisuals.Clear();
        _interactiveCases = null;
        _interactiveViewport = null;
        _interactiveScrollbar = null;
        InvalidateInteractiveBounds();
    }

    private void EnsureInteractiveVisuals()
    {
        if (_interactiveCases is not null || !IsLoaded) return;
        _interactiveViewport = FindDescendant<ScrollContentPresenter>(Viewport);
        if (_interactiveViewport is null) return;
        // Cache identities, never transforms: scrolling, centering and width animation
        // require fresh TransformToAncestor results after each relevant layout.
        _interactiveScrollbar = Viewport.Template.FindName("PART_HorizontalScrollBar", Viewport) as ScrollBar
            ?? FindDescendant<ScrollBar>(Viewport, bar => bar.Orientation == Orientation.Horizontal);
        _interactiveCases = Cases.Items.Cast<object>()
            .Select(item => FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item)))
            .OfType<GameCase>().ToArray();
        Track(_interactiveViewport);
        Track(_interactiveScrollbar);
        Track(Menu);
        Track(NoResults);
        foreach (var gameCase in _interactiveCases) Track(gameCase);

        void Track(FrameworkElement? visual)
        {
            if (visual is null || !_interactiveVisuals.Add(visual)) return;
            visual.SizeChanged += InteractiveVisual_SizeChanged;
            visual.IsVisibleChanged += InteractiveVisual_IsVisibleChanged;
            visual.Unloaded += InteractiveVisual_Unloaded;
        }
    }

    private static T? FindDescendant<T>(DependencyObject element, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T match && (predicate is null || predicate(match))) return match;
            if (FindDescendant(child, predicate) is T descendant) return descendant;
        }
        return null;
    }

    /// <summary>
    /// <see cref="SetGames"/>, except that a view already showing exactly these games keeps its cases, with
    /// their focus, hover, popup and launch feedback, and only re-syncs artwork.
    /// </summary>
    internal void ShowGames(IReadOnlyList<GameEntry> games, string? artworkDirectory,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork, bool force = false)
    {
        if (force || Cases.ItemsSource is not GameCasePresentation[] shown || _artworkDirectory != artworkDirectory
            || !shown.Select(item => item.Game).SequenceEqual(games))
        {
            SetGames(games, artworkDirectory, cachedArtwork);
            return;
        }
        PruneLaunchFeedback(games);
        foreach (var item in shown) item.UpdateArtwork(cachedArtwork?.GetValueOrDefault(item.Game.Id));
        ResyncAmbientLightingArtwork();
    }

    /// <summary>Raised when an action menu closes.</summary>
    internal event EventHandler? ActionsClosed;
    /// <summary>Raised when an action menu is on screen.</summary>
    internal event EventHandler? ActionsOpened;
    /// <summary>Stands in for a real popup, which background checks must not open.</summary>
    internal bool? ActionsOpenForTesting { get; set; }
    internal bool IsActionsOpen => ActionsOpenForTesting ?? _actions?.IsOpen == true;
    private void OnActionsClosed() => ActionsClosed?.Invoke(this, EventArgs.Empty);

    /// <summary>Drops the cases and their images; the next <see cref="ShowGames"/> builds them again.</summary>
    internal void ReleaseGames()
    {
        InvalidateInteractiveVisuals();
        ClearLaunchFeedback(false);
        if (_actions is not null) _actions.IsOpen = false;
        _pointerCheck.Stop();
        _heldId = null;
        _activeCase = _focusedCase = _mouseFocusedCase = _actionCase = null;
        ClearAmbientLight(animate: false);
        _lastPointer = null;
        Cases.ItemsSource = null;
        _presentations.Clear();
    }

    public void SetGames(IReadOnlyList<GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        Interlocked.Increment(ref ArtworkRefreshDiagnostics.ShelfResets);
#endif
        InvalidateInteractiveVisuals();
        PruneLaunchFeedback(games);
        if (_actions is not null) _actions.IsOpen = false;
        _heldId = null;
        Activate(null);
        _focusedCase = null;
        _mouseFocusedCase = null;
        _artworkDirectory = artworkDirectory;
        Cases.ItemsSource = games.Select(game => new GameCasePresentation(game, artworkDirectory,
            cachedArtwork?.GetValueOrDefault(game.Id))
        { LaunchState = _launchStates.GetValueOrDefault(game.Id, CaseLaunchState.None) }).ToArray();
        _presentations.Clear();
        foreach (var item in Cases.Items.Cast<GameCasePresentation>()) _presentations[item.Game.Id] = item;
        UpdateGeometry();
        Dispatcher.BeginInvoke(() => { if (!IsSuspended && _pinnedLaunchId is not null) Activate(null); });
    }

    internal void UpdateArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        Dispatcher.VerifyAccess();
        foreach (var (id, artwork) in changes)
            if (_presentations.TryGetValue(id, out var item)) item.UpdateArtwork(artwork);
        ResyncAmbientLightingArtwork();
    }

    private void Shelf_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (IsSuspended) return;
        var pointer = e.GetPosition(this);
        _pointerCheck.Start();
        UpdatePointer(pointer);
    }

    private void UpdatePointer(Point pointer, bool byUser = true)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = PointerPathDiagnostics.Measure(PointerPathDiagnostics.Operation.UpdatePointer);
#endif
        // Layout can generate MouseMove/enter events under a stationary pointer.
        // Only physical motion may transfer ownership to a neighboring case.
        if (_lastPointer is Point previous && (pointer - previous).Length < 0.5) return;
        _lastPointer = pointer;
        _focusedCase = null; // Physical pointer motion takes over from keyboard navigation.
        if (_actionCase is not null) return;
        // The board never expands; standing over it simply closes any open cover.
        if (Menu is { } menu && menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize)).Contains(pointer))
        {
            Activate(null);
            return;
        }
        GameCase? gameCase;
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using (PointerPathDiagnostics.Measure(PointerPathDiagnostics.Operation.HitTest))
#endif
            gameCase = FindCase(InputHitTest(pointer) as DependencyObject);
        if (gameCase is not null) Highlight(gameCase, byUser);
        // A 2-DIP seam keeps the current case open; empty space clears it.
        else if (FindCaseNearSeam(pointer) is null)
        {
            Activate(_focusedCase);
            _pointerCheck.Stop();
        }
    }

    private void ReconcilePointer(bool byUser = true)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = PointerPathDiagnostics.Measure(PointerPathDiagnostics.Operation.Reconcile);
#endif
        if (IsSuspended) { _pointerCheck.Stop(); return; }
        if (_actionCase is not null) return;
        var source = PresentationSource.FromVisual(this) as HwndSource;
        if (!IsVisible || !IsHitTestVisible || source is null || !DesktopNative.GetCursorPos(out var screen)
            || DesktopNative.WindowFromPoint(screen) != source.Handle)
        {
            _lastPointer = null;
            Activate(_focusedCase);
            _pointerCheck.Stop();
            return;
        }
        var point = PointFromScreen(new Point(screen.X, screen.Y));
        if (!new Rect(RenderSize).Contains(point))
        {
            _lastPointer = null;
            Activate(_focusedCase);
            _pointerCheck.Stop();
        }
        else UpdatePointer(point, byUser);
    }

    private void Shelf_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsSuspended) return;
        // A press on a case while the board dropdown is open only dismisses the dropdown;
        // it must never launch or open the case underneath.
        if (Menu is { IsOpen: true } menu && !menu.Contains(e.OriginalSource))
        {
            menu.Dismiss();
            e.Handled = true;
            return;
        }
        _focusedCase = null;
        _mouseFocusedCase = FindCase(e.OriginalSource as DependencyObject);
        // Read now: the key may be up again before the button is.
        if (e.ChangedButton == MouseButton.Left) _pressForDetails = DetailsKeyHeld();
        _pointerCheck.Start();
    }

    private void Shelf_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        _pressForDetails = null;
        // Escape dismisses a mouse-opened popup; it does not begin keyboard shelf navigation.
        if (e.Key == Key.Escape || _actionCase is not null) return;
        _mouseFocusedCase = null;
        _focusedCase = FindCase(Keyboard.FocusedElement as DependencyObject);
        if (_focusedCase is not null) Activate(_focusedCase);
    }

    private GameCase? FindCaseNearSeam(Point pointer)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = PointerPathDiagnostics.Measure(PointerPathDiagnostics.Operation.Seam);
#endif
        EnsureInteractiveVisuals();
        if (_interactiveCases is null) return null;
        // Flat, bottom-aligned cases occupy this panel. Reject space outside the
        // row before transforming every face, preserving the same seam allowance.
        // The row uses only axis-aligned item scaling; translating its corners
        // avoids allocating a transform for this common rejection check.
        var rowBounds = new Rect(Cases.TranslatePoint(new Point(), this),
            Cases.TranslatePoint(new Point(Cases.ActualWidth, Cases.ActualHeight), this));
        rowBounds.Inflate(2, 0);
        if (!rowBounds.Contains(pointer)) return null;
        if (_activeCase is { IsVisible: true } activeCase)
        {
            var activeBounds = activeCase.TransformToAncestor(this).TransformBounds(new Rect(activeCase.RenderSize));
            activeBounds.Inflate(2, 0);
            if (activeBounds.Contains(pointer)) return activeCase;
        }
        // Share the invalidated identity cache used by native bounds. Always read
        // current transforms: width animation, centering and scrolling move seams.
        foreach (var gameCase in _interactiveCases)
        {
            if (ReferenceEquals(gameCase, _activeCase)) continue;
            var bounds = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            bounds.Inflate(2, 0);
            if (bounds.Contains(pointer)) return gameCase;
        }
        return null;
    }

    private void Shelf_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastPointer = null;
        if (_actionCase is null) Activate(_focusedCase);
    }

    private void Shelf_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var focused = FindCase(e.NewFocus as DependencyObject);
        _focusedCase = ReferenceEquals(focused, _mouseFocusedCase) ? null : focused;
        // Focus arriving from outside the row is window activation or a closing menu.
        if (_focusedCase is not null) Highlight(_focusedCase, FindCase(e.OldFocus as DependencyObject) is not null);
        else if (Menu?.IsKeyboardFocusWithin == true) Activate(null);
    }

    private void Shelf_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_actionCase is not null) return; // The action popup owns focus while its cover remains open.
        if (FindCase(e.NewFocus as DependencyObject) is not null) return;
        _focusedCase = null;
        if (!IsMouseOver) Activate(null);
    }

    private void Highlight(GameCase gameCase, bool byUser)
    {
        var previous = _activeCase;
        Activate(gameCase);
        // A launch-pinned cover keeps its place, so nothing was highlighted.
        if (byUser && !ReferenceEquals(previous, _activeCase) && ReferenceEquals(_activeCase, gameCase))
            GameHighlighted?.Invoke(this, EventArgs.Empty);
    }

    private void Activate(GameCase? gameCase)
    {
        if (!IsSuspended && _pinnedLaunchId is not null && _launchStates.ContainsKey(_pinnedLaunchId))
        {
            if (_presentations.TryGetValue(_pinnedLaunchId, out var item))
                gameCase = FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item));
        }
        if (_heldId is not null && FindCase(_heldId) is { } held) gameCase = held;
        if (IsSuspended) return;
        if (ReferenceEquals(_activeCase, gameCase)) return;
        _activeCase?.SetExpanded(false);
        _activeCase = gameCase;
        _activeCase?.SetExpanded(true);
        SyncAmbientLighting();
    }

    private void Case_Click(object sender, RoutedEventArgs e)
    {
        var details = _pressForDetails ?? DetailsKeyHeld();
        _pressForDetails = null;
        if (IsSuspended) return;
        if (sender is GameCase { DataContext: GameCasePresentation item })
        {
            if (details) GameActionRequested?.Invoke(this, new(item.Game, GameAction.Details));
            else CaseInvoked?.Invoke(this, item.Game);
        }
    }

    private void Case_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is GameCase { DataContext: GameCasePresentation item } gameCase)
        { e.Handled = true; OpenActions(gameCase, item.Game); }
    }

    private void OpenActions(GameCase gameCase, GameEntry game)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        using var measurement = PointerPathDiagnostics.Measure(PointerPathDiagnostics.Operation.OpenActions);
#endif
        if (IsSuspended) return;
        if (_actions is not null) _actions.IsOpen = false;
        _actionCase = gameCase;
        var mouseOpened = ReferenceEquals(_mouseFocusedCase, gameCase);
        Activate(gameCase);
        var menu = new ContextMenu { PlacementTarget = gameCase, Placement = PlacementMode.Top, MinWidth = 240, StaysOpen = false };
        menu.Opened += (_, _) =>
        {
            _outsideClick?.Dispose();
            _outsideClick = new(menu, this);
            ActionsOpened?.Invoke(this, EventArgs.Empty);
        };
        menu.Items.Add(new MenuItem { Header = game.Title, IsEnabled = false });
        menu.Items.Add(new Separator());
        Add("Play", () => CaseInvoked?.Invoke(this, game));
        Add("Details", () => Request(GameAction.Details));
        Add("Edit metadata…", () => Request(GameAction.EditMetadata), CanEditGames);
        Add("Artwork…", () => Request(GameAction.Artwork));
        Add("Play history…", () => Request(GameAction.History), !game.IsDemo || ShowsSampleHistory);
        Add("Open folder", () => Request(GameAction.OpenFolder), InstallFolder.IsOffered(game));
        Add("Toggle favorite", () => Request(GameAction.ToggleFavorite), CanEditGames);
        menu.Items.Add(new Separator());
        var index = _presentations.TryGetValue(game.Id, out var pres) ? Cases.Items.IndexOf(pres) : -1;
        Add("Move left", () => Request(GameAction.MoveLeft), CanEditGames && CanReorderGames && !IsFilterActive && index > 0);
        Add("Move right", () => Request(GameAction.MoveRight), CanEditGames && CanReorderGames && !IsFilterActive && index < Cases.Items.Count - 1);
        menu.Items.Add(new Separator());
        Add("Remove from shelf", () => Request(GameAction.Remove), CanEditGames);
        menu.Items.Add(new Separator());
        PopulateAppActions?.Invoke(menu);
        HwndSource? menuHost = null;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(gameCase.ContextMenu, menu)) gameCase.ContextMenu = null;
            _menuForeground.Release(menuHost, deferDispose: true);
            OnActionsClosed();
            if (!ReferenceEquals(_actions, menu)) return;
            _outsideClick?.Dispose();
            _outsideClick = null;
            _actions = null; _actionCase = null;
            // Do not turn the popup's restored mouse focus into persistent keyboard expansion.
            if (mouseOpened) { _mouseFocusedCase = gameCase; _focusedCase = null; }
            _lastPointer = null;
            _pointerCheck.Start();
            ReconcilePointer(byUser: false);
        };
        menuHost = _menuForeground.Open(this, gameCase);
        if (menuHost?.RootVisual is UIElement anchor) menu.PlacementTarget = anchor;
        _actions = menu;
        gameCase.ContextMenu = menu;
        menu.IsOpen = true;
        if (!menu.IsOpen) _menuForeground.Release(menuHost, deferDispose: false);
        _pointerCheck.Stop(); // Popup lifetime, rather than polling, pins its owner.

        void Request(GameAction action) => GameActionRequested?.Invoke(this, new(game, action));
        void Add(string label, Action invoke, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => invoke();
            menu.Items.Add(item);
        }
    }

    private GameCase? FindCase(string gameId) => _presentations.TryGetValue(gameId, out var item)
        ? FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item)) : null;

    LitGame? IGameDetailsSource.GetLitGame(string gameId)
    {
        if (IsSuspended || FindCase(gameId) is not { IsVisible: true } gameCase || PresentationSource.FromVisual(gameCase) is null) return null;
        return new(new Rect(gameCase.PointToScreen(new Point()), gameCase.PointToScreen(new Point(gameCase.ActualWidth, gameCase.ActualHeight))),
            null, _presentations[gameId].Cover);
    }

    void IGameDetailsSource.HoldGame(string? gameId)
    {
        if (_heldId == gameId) return;
        _heldId = gameId;
        if (gameId is not null) { Activate(null); return; }
        if (IsSuspended) return;
        // Back to whatever is under the pointer or focused now.
        _lastPointer = null;
        _pointerCheck.Start();
        ReconcilePointer(byUser: false);
    }

    private static GameCase? FindCase(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is GameCase gameCase) return gameCase;
            element = VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    private static GameCase? FindDescendantCase(DependencyObject? element)
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        PointerPathDiagnostics.VisitDescendant();
#endif
        if (element is GameCase gameCase) return gameCase;
        if (element is null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var result = FindDescendantCase(VisualTreeHelper.GetChild(element, i));
            if (result is not null) return result;
        }
        return null;
    }
}
