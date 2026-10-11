using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;
using GameShelf.App.Artwork;

namespace GameShelf.App.Views;

public partial class ShelfView : UserControl
{
    public static readonly DependencyProperty MenuProperty = DependencyProperty.Register(
        nameof(Menu), typeof(ShelfMenu), typeof(ShelfView));
    public static readonly DependencyProperty ItemScaleProperty = DependencyProperty.Register(
        nameof(ItemScale), typeof(double), typeof(ShelfView), new PropertyMetadata(1.0, ItemScale_Changed),
        value => value is double scale && double.IsFinite(scale)
            && scale is >= UserSettings.MinimumShelfItemScale and <= UserSettings.MaximumShelfItemScale);
    private GameCase? _activeCase;
    private GameCase? _focusedCase;
    private Point? _lastPointer;
    private GameCase? _mouseFocusedCase, _actionCase;
    private ContextMenu? _actions;
    private ContextMenuOutsideClick? _outsideClick;
    private readonly DispatcherTimer _pointerCheck;
    private readonly DispatcherTimer _feedbackClear;
    private string? _launchGameId;
    private CaseLaunchState _launchState;

    public ShelfView()
    {
        InitializeComponent();
        // Native mouse messages can be coalesced while animated geometry/input regions change.
        // Reconcile only while a pointer interaction is active; idle shelves do not poll.
        _pointerCheck = new(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        _pointerCheck.Tick += (_, _) => ReconcilePointer();
        _feedbackClear = new(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(2.4) };
        _feedbackClear.Tick += (_, _) => ClearLaunchFeedback();
        Unloaded += (_, _) => { _pointerCheck.Stop(); ClearLaunchFeedback(false); if (_actions is not null) _actions.IsOpen = false; };
    }

    public event EventHandler<GameEntry>? CaseInvoked;
    public event EventHandler<GameActionRequest>? GameActionRequested;
    public bool CanEditGames { get; set; }
    internal bool IsSuspended { get; private set; }
    internal bool IsPointerTracking => _pointerCheck.IsEnabled;
    internal bool IsWatchingOutsideClicks => _outsideClick?.IsActive == true;
    public ShelfMenu? Menu { get => (ShelfMenu?)GetValue(MenuProperty); set => SetValue(MenuProperty, value); }
    public double ItemScale { get => (double)GetValue(ItemScaleProperty); set => SetValue(ItemScaleProperty, value); }

    internal void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (IsSuspended) return;
        _feedbackClear.Stop();
        _launchGameId = state == CaseLaunchState.None ? null : gameId;
        _launchState = state;
        foreach (var item in Cases.Items.Cast<GameCasePresentation>())
            item.LaunchState = item.Game.Id == _launchGameId ? state : CaseLaunchState.None;
        if (_actions is not null) _actions.IsOpen = false;
        _lastPointer = null;
        Activate(null);
        if (state != CaseLaunchState.None && state != CaseLaunchState.Launching) _feedbackClear.Start();
    }

    private void ClearLaunchFeedback(bool reconcile = true)
    {
        _feedbackClear.Stop();
        _launchGameId = null;
        _launchState = CaseLaunchState.None;
        foreach (var item in Cases.Items.Cast<GameCasePresentation>()) item.LaunchState = CaseLaunchState.None;
        _lastPointer = null;
        if (reconcile) ReconcilePointer();
    }

    private static void ItemScale_Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var shelf = (ShelfView)sender;
        var scale = (double)e.NewValue;
        shelf.ShelfRow.LayoutTransform = new ScaleTransform(scale, scale);
        // Keep viewport padding and the scrollbar usable at every item size.
        shelf.Height = ShelfMetrics.RowHeight * scale + ShelfMetrics.ViewHeight - ShelfMetrics.RowHeight;
    }

    internal void SetSuspended(bool suspended)
    {
        if (IsSuspended == suspended) return;
        IsSuspended = suspended;
        IsHitTestVisible = !suspended;
        if (!suspended) { Menu?.SetSuspended(false); return; }
        ClearLaunchFeedback(false);
        _pointerCheck.Stop();
        if (_actions is not null) _actions.IsOpen = false;
        if (IsMouseCaptureWithin) Mouse.Capture(null);
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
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
        var bounds = new List<Rect>();
        if (IsSuspended) return bounds;
        var presenter = FindDescendant<ScrollContentPresenter>(Viewport);
        if (presenter is null || !IsLoaded) return bounds;
        var viewport = presenter.TransformToAncestor(this).TransformBounds(new Rect(presenter.RenderSize));
        if (Menu is { IsVisible: true } menu)
        {
            var menuBounds = menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize));
            menuBounds.Intersect(viewport);
            if (!menuBounds.IsEmpty && menuBounds.Width > 0 && menuBounds.Height > 0) bounds.Add(menuBounds);
        }
        foreach (var item in Cases.Items)
        {
            var gameCase = FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item));
            if (gameCase is null) continue;
            var rect = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            rect.Intersect(viewport);
            if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) bounds.Add(rect);
        }
        var scrollbar = FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(Viewport, bar => bar.IsVisible);
        if (scrollbar is { IsVisible: true, ActualHeight: > 0, ActualWidth: > 0 })
            bounds.Add(scrollbar.TransformToAncestor(this).TransformBounds(new Rect(scrollbar.RenderSize)));
        return bounds;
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

    public void SetGames(IReadOnlyList<GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
        if (_actions is not null) _actions.IsOpen = false;
        Activate(null);
        _focusedCase = null;
        _mouseFocusedCase = null;
        Cases.ItemsSource = games.Select(game => new GameCasePresentation(game, artworkDirectory,
            cachedArtwork?.GetValueOrDefault(game.Id))
        { LaunchState = game.Id == _launchGameId ? _launchState : CaseLaunchState.None }).ToArray();
        Dispatcher.BeginInvoke(() => { if (!IsSuspended && _launchGameId is not null) Activate(null); });
    }

    private void Shelf_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (IsSuspended) return;
        var pointer = e.GetPosition(this);
        _pointerCheck.Start();
        UpdatePointer(pointer);
    }

    private void UpdatePointer(Point pointer)
    {
        // Layout can generate MouseMove/enter events under a stationary pointer.
        // Only physical motion may transfer ownership to a neighboring case.
        if (_lastPointer is Point previous && (pointer - previous).Length < 0.5) return;
        _lastPointer = pointer;
        _focusedCase = null; // Physical pointer motion takes over from keyboard navigation.
        if (_actionCase is not null) return;
        if (Menu is { } menu && menu.TransformToAncestor(this).TransformBounds(new Rect(menu.RenderSize)).Contains(pointer))
        {
            Activate(null);
            menu.SetHovered(true);
            return;
        }
        Menu?.SetHovered(false);
        var gameCase = FindCase(InputHitTest(pointer) as DependencyObject);
        if (gameCase is not null) Activate(gameCase);
        // A 2-DIP seam keeps the current case open; empty space clears it.
        else if (FindCaseNearSeam(pointer) is null)
        {
            Activate(_focusedCase);
            _pointerCheck.Stop();
        }
    }

    private void ReconcilePointer()
    {
        if (IsSuspended) { _pointerCheck.Stop(); return; }
        if (_actionCase is not null) return;
        var source = PresentationSource.FromVisual(this) as HwndSource;
        if (!IsVisible || !IsHitTestVisible || source is null || !DesktopNative.GetCursorPos(out var screen)
            || DesktopNative.WindowFromPoint(screen) != source.Handle)
        {
            _lastPointer = null;
            Menu?.SetHovered(false);
            Activate(_focusedCase);
            _pointerCheck.Stop();
            return;
        }
        var point = PointFromScreen(new Point(screen.X, screen.Y));
        if (!new Rect(RenderSize).Contains(point))
        {
            _lastPointer = null;
            Menu?.SetHovered(false);
            Activate(_focusedCase);
            _pointerCheck.Stop();
        }
        else UpdatePointer(point);
    }

    private void Shelf_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsSuspended) return;
        _focusedCase = null;
        _mouseFocusedCase = FindCase(e.OriginalSource as DependencyObject);
        _pointerCheck.Start();
    }

    private void Shelf_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Escape dismisses a mouse-opened popup; it does not begin keyboard shelf navigation.
        if (e.Key == Key.Escape || _actionCase is not null) return;
        _mouseFocusedCase = null;
        _focusedCase = FindCase(Keyboard.FocusedElement as DependencyObject);
        if (_focusedCase is not null) Activate(_focusedCase);
    }

    private GameCase? FindCaseNearSeam(Point pointer)
    {
        foreach (var item in Cases.Items)
        {
            var container = Cases.ItemContainerGenerator.ContainerFromItem(item) as DependencyObject;
            var gameCase = FindDescendantCase(container);
            if (gameCase is null) continue;
            var bounds = gameCase.TransformToAncestor(this).TransformBounds(new Rect(gameCase.RenderSize));
            bounds.Inflate(2, 0);
            if (bounds.Contains(pointer)) return gameCase;
        }
        return null;
    }

    private void Shelf_MouseLeave(object sender, MouseEventArgs e)
    {
        _lastPointer = null;
        Menu?.SetHovered(false);
        if (_actionCase is null) Activate(_focusedCase);
    }

    private void Shelf_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var focused = FindCase(e.NewFocus as DependencyObject);
        _focusedCase = ReferenceEquals(focused, _mouseFocusedCase) ? null : focused;
        if (_focusedCase is not null) Activate(_focusedCase);
        else if (Menu?.IsKeyboardFocusWithin == true) Activate(null);
    }

    private void Shelf_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_actionCase is not null) return; // The action popup owns focus while its cover remains open.
        if (FindCase(e.NewFocus as DependencyObject) is not null) return;
        _focusedCase = null;
        if (!IsMouseOver) Activate(null);
    }

    private void Activate(GameCase? gameCase)
    {
        if (!IsSuspended && _launchGameId is not null)
        {
            var item = Cases.Items.Cast<GameCasePresentation>().FirstOrDefault(item => item.Game.Id == _launchGameId);
            if (item is not null) gameCase = FindDescendantCase(Cases.ItemContainerGenerator.ContainerFromItem(item));
        }
        if (IsSuspended) return;
        if (ReferenceEquals(_activeCase, gameCase)) return;
        _activeCase?.SetExpanded(false);
        _activeCase = gameCase;
        _activeCase?.SetExpanded(true);
    }

    private void Case_Click(object sender, RoutedEventArgs e)
    {
        if (IsSuspended) return;
        if (sender is GameCase { DataContext: GameCasePresentation item })
        {
            CaseInvoked?.Invoke(this, item.Game);
        }
    }

    private void Case_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is GameCase { DataContext: GameCasePresentation item } gameCase)
        { e.Handled = true; OpenActions(gameCase, item.Game); }
    }

    private void OpenActions(GameCase gameCase, GameEntry game)
    {
        if (IsSuspended) return;
        if (_actions is not null) _actions.IsOpen = false;
        _actionCase = gameCase;
        var mouseOpened = ReferenceEquals(_mouseFocusedCase, gameCase);
        Menu?.SetHovered(false);
        Activate(gameCase);
        var menu = new ContextMenu { PlacementTarget = gameCase, Placement = PlacementMode.Top, MinWidth = 240, StaysOpen = false };
        menu.Opened += (_, _) =>
        {
            _outsideClick?.Dispose();
            _outsideClick = new(menu, this);
        };
        menu.Items.Add(new MenuItem { Header = game.Title, IsEnabled = false });
        menu.Items.Add(new Separator());
        Add("Play", () => CaseInvoked?.Invoke(this, game));
        Add("Edit metadata…", () => Request(GameAction.EditMetadata), CanEditGames);
        Add("Artwork…", () => Request(GameAction.Artwork));
        menu.Items.Add(new Separator());
        var index = Cases.Items.Cast<GameCasePresentation>().ToList().FindIndex(item => item.Game.Id == game.Id);
        Add("Move left", () => Request(GameAction.MoveLeft), CanEditGames && index > 0);
        Add("Move right", () => Request(GameAction.MoveRight), CanEditGames && index < Cases.Items.Count - 1);
        menu.Items.Add(new Separator());
        Add("Remove from shelf", () => Request(GameAction.Remove), CanEditGames);
        menu.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_actions, menu)) return;
            _outsideClick?.Dispose();
            _outsideClick = null;
            _actions = null; _actionCase = null;
            // Do not turn the popup's restored mouse focus into persistent keyboard expansion.
            if (mouseOpened) { _mouseFocusedCase = gameCase; _focusedCase = null; }
            _lastPointer = null;
            _pointerCheck.Start();
            ReconcilePointer();
        };
        _actions = menu;
        gameCase.ContextMenu = menu;
        menu.IsOpen = true;
        _pointerCheck.Stop(); // Popup lifetime, rather than polling, pins its owner.

        void Request(GameAction action) => GameActionRequested?.Invoke(this, new(game, action));
        void Add(string label, Action invoke, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled };
            item.Click += (_, _) => invoke();
            menu.Items.Add(item);
        }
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
