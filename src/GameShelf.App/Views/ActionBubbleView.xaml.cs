using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using GameShelf.App.Artwork;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class ActionBubbleView : UserControl
{
    public event EventHandler<GameEntry>? GameLaunchRequested;
#pragma warning disable CS0067
    public event EventHandler<GameActionRequest>? GameActionRequested;
#pragma warning restore CS0067
    public event EventHandler<BubbleDragEventArgs>? DragMoved;
    public event EventHandler? DragCompleted;
    public event EventHandler? InteractiveBoundsInvalidated;
    public event EventHandler? MenuRequested;

    public bool CanEditGames { get; set; }
    public event EventHandler? PreferredSizeChanged;

    private bool _isExpanded;
    // Hover opens temporarily; a click or keyboard activation keeps it open until dismissed.
    private bool _keepExpanded;
    private bool _hoverExpanded;
    private bool _ignoreHoverUntilLeave;
    public bool IsExpanded => _isExpanded;

    private bool _isSuspended;
    public bool IsSuspended => _isSuspended;

    private Point _anchor;
    public Point Anchor
    {
        get => new Point(_anchor.X - Viewport.HorizontalOffset, _anchor.Y - Viewport.VerticalOffset);
        set { _anchor = value; Relayout(); }
    }

    private BubbleAppearance _appearance;
    public BubbleAppearance Appearance
    {
        get => _appearance;
        set { if (_appearance == value) return; _appearance = value; Relayout(); PreferredSizeChanged?.Invoke(this, EventArgs.Empty); }
    }
    public Size PreferredWindowSize
    {
        get
        {
            var size = BubbleLayout.ContentSize(_games.Count, Appearance);
            return new Size(Math.Min(BubbleMetrics.MaximumViewport, size.Width), Math.Min(BubbleMetrics.MaximumViewport, size.Height));
        }
    }

    public double RingRadius => BubbleMetrics.RingRadius;

    private readonly List<GameEntry> _games = new();
    private string? _artworkDirectory;
    private IReadOnlyDictionary<string, CachedGameArtwork>? _cachedArtwork;
    private readonly Dictionary<string, GameCasePresentation> _presentations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _iconButtons = new(StringComparer.Ordinal);
    private BubbleOutsideClick? _outsideClick;

    private string? _selectedId;

    private readonly DispatcherTimer _feedbackClear;
    private readonly DispatcherTimer _hoverLeave;

    // Drag state
    private Point _dragStart;
    private Point _dragStartScreen;
    private bool _dragStartScreenValid;
    private bool _dragging;
    private bool _suppressClick;

    public ActionBubbleView()
    {
        InitializeComponent();
        _anchor = new Point(PreferredWindowSize.Width / 2.0, PreferredWindowSize.Width / 2.0);
        _feedbackClear = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2.4)
        };
        _feedbackClear.Tick += (_, _) => ClearLaunchFeedback();

        _hoverLeave = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _hoverLeave.Tick += (_, _) => CheckHoverLeave();

        SizeChanged += (_, _) => { Relayout(); CenterViewport(); };
        Loaded += (_, _) => { Relayout(); CenterViewport(); if (!_isSuspended) _hoverLeave.Start(); };
        Unloaded += (_, _) => { _feedbackClear.Stop(); _hoverLeave.Stop(); _outsideClick?.Dispose(); _outsideClick = null; };

        // Position initial
        Relayout();
    }

    public void SetGames(IReadOnlyList<GameEntry> games, string? artworkDirectory = null,
        IReadOnlyDictionary<string, CachedGameArtwork>? cachedArtwork = null)
    {
        _artworkDirectory = artworkDirectory;
        if (cachedArtwork is not null) _cachedArtwork = cachedArtwork;
        _games.Clear();
        _games.AddRange(games);

        // Preserve selection by id; clear if disappeared.
        if (_selectedId is not null && !_games.Any(g => g.Id == _selectedId))
            _selectedId = null;

        RebuildPresentations();
        Relayout();

        RebuildIcons();
        UpdateSelectionLabel();
        PreferredSizeChanged?.Invoke(this, EventArgs.Empty);
        InvalidateInteractiveBounds();
    }

    public void UpdateArtwork(IReadOnlyDictionary<string, CachedGameArtwork> changes)
    {
        Dispatcher.VerifyAccess();
        if (_cachedArtwork is null)
            _cachedArtwork = new Dictionary<string, CachedGameArtwork>(changes, StringComparer.Ordinal);
        else
        {
            var merged = new Dictionary<string, CachedGameArtwork>(_cachedArtwork, StringComparer.Ordinal);
            foreach (var (id, art) in changes) merged[id] = art;
            _cachedArtwork = merged;
        }
        foreach (var (id, art) in changes)
            if (_presentations.TryGetValue(id, out var p)) p.UpdateArtwork(art);
        // Refresh icons' DataContext already bound to presentations; property changes propagate.
        InvalidateInteractiveBounds();
    }

    public void ShowLaunchFeedback(string gameId, CaseLaunchState state)
    {
        if (_isSuspended) return;
        if (!_isExpanded)
        {
            ClearLaunchFeedback();
            return;
        }
        _feedbackClear.Stop();
        foreach (var p in _presentations.Values)
            p.LaunchState = p.Game.Id == gameId ? state : CaseLaunchState.None;

        if (state != CaseLaunchState.None && state != CaseLaunchState.Launching && _isExpanded)
            _feedbackClear.Start();

        // Update icon borders
        InvalidateInteractiveBounds();
    }

    public void SetSuspended(bool suspended)
    {
        if (_isSuspended == suspended) return;
        if (suspended)
        {
            if (MainButton.IsMouseCaptured) MainButton.ReleaseMouseCapture();
            _dragging = false;
            _suppressClick = false;
            _dragStartScreenValid = false;
        }
        _isSuspended = suspended;
        if (suspended) _hoverLeave.Stop();
        else if (IsLoaded) _hoverLeave.Start();
        InvalidateInteractiveBounds();
        IsHitTestVisible = !suspended;
        if (!suspended) return;
        _feedbackClear.Stop();
        ClearSelectionVisuals();
        // collapse
        SetExpanded(false, animate: false);
        _iconButtons.Clear();
    }

    public void SetExpanded(bool expanded) => SetExpanded(expanded, animate: true);

    private void SetExpanded(bool expanded, bool animate)
    {
        _isExpanded = expanded;
        if (!expanded)
        {
            CenterViewport();
            _keepExpanded = false;
            _hoverExpanded = false;
            _feedbackClear.Stop();
            ClearLaunchFeedback();
        }
        UpdateOutsideClick();

        RingContainer.Visibility = Visibility.Visible;
        var toScale = expanded ? 1.0 : 0.0;
        if (!SystemParameters.ClientAreaAnimation || !animate)
        {
            ((ScaleTransform)RingContainer.RenderTransform).ScaleX = toScale;
            ((ScaleTransform)RingContainer.RenderTransform).ScaleY = toScale;
            RingContainer.Opacity = toScale;
            if (!expanded && !_isExpanded) RingContainer.Visibility = Visibility.Collapsed;
            Relayout();
            InvalidateInteractiveBounds();
            return;
        }

        var sx = new DoubleAnimation(((ScaleTransform)RingContainer.RenderTransform).ScaleX, toScale, BubbleMetrics.TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var sy = new DoubleAnimation(((ScaleTransform)RingContainer.RenderTransform).ScaleY, toScale, BubbleMetrics.TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var op = new DoubleAnimation(RingContainer.Opacity, toScale, BubbleMetrics.TransitionDuration);
        sx.Completed += (_, _) =>
        {
            if (!expanded && !_isExpanded) RingContainer.Visibility = Visibility.Collapsed;
            // Render transforms do not request layout. The host consumes dirty input
            // bounds on LayoutUpdated, so schedule that pass for the animation endpoint.
            InvalidateArrange();
            InvalidateInteractiveBounds();
        };
        ((ScaleTransform)RingContainer.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        ((ScaleTransform)RingContainer.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        RingContainer.BeginAnimation(OpacityProperty, op);
        Relayout();
        InvalidateInteractiveBounds();
    }

    private void UpdateOutsideClick()
    {
        _outsideClick?.Dispose();
        _outsideClick = null;
        if (_isExpanded && !_isSuspended)
            _outsideClick = new BubbleOutsideClick(this);
    }

    public IReadOnlyList<Rect> GetInteractiveBounds()
    {
        var bounds = new List<Rect>();
        if (_isSuspended) return bounds;
        if (!IsLoaded) return bounds;

        void Add(FrameworkElement? el)
        {
            if (el is null || !el.IsVisible) return;
            try
            {
                var rect = el.TransformToAncestor(this).TransformBounds(new Rect(el.RenderSize));
                rect.Intersect(new Rect(RenderSize));
                if (!rect.IsEmpty && rect.Width > 0 && rect.Height > 0) bounds.Add(rect);
            }
            catch { }
        }

        Add(MainButton);
        if (_isExpanded)
        {
            foreach (var btn in _iconButtons.Values) Add(btn);
            Add(SelectionLabel.IsVisible ? SelectionLabel : null);
            foreach (var bar in FindScrollBars(Viewport)) Add(bar);

        }
        return bounds;
    }

    private void InvalidateInteractiveBounds() => InteractiveBoundsInvalidated?.Invoke(this, EventArgs.Empty);

    private void RebuildPresentations()
    {
        _presentations.Clear();
        foreach (var game in _games)
        {
            var art = _cachedArtwork?.GetValueOrDefault(game.Id);
            _presentations[game.Id] = new GameCasePresentation(game, _artworkDirectory, art);
        }
    }

    private void RebuildIcons()
    {
        IconLayer.Children.Clear();
        _iconButtons.Clear();
        if (!_isExpanded) return;

        var orbitGames = _games;
        var centers = BubbleLayout.IconCenters(_games.Count, Appearance).Select(p => new Point(p.X + _anchor.X, p.Y + _anchor.Y)).ToArray();

        for (var i = 0; i < orbitGames.Count; i++)
        {
            var game = orbitGames[i];
            var pres = _presentations[game.Id];
            var btn = new Button
            {
                Width = BubbleMetrics.IconDiameter,
                Height = BubbleMetrics.IconDiameter,
                DataContext = pres,
                Template = (ControlTemplate)Resources["BubbleIconTemplate"],
                Cursor = Cursors.Hand,
                ToolTip = game.Title,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 2, Opacity = 0.35 },
                FocusVisualStyle = null,
                Tag = BubbleLayout.CellGeometry(BubbleMetrics.IconDiameter, Appearance),
                Clip = BubbleLayout.CellGeometry(BubbleMetrics.IconDiameter, Appearance),
                // AutomationProperties.Name set below
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, game.Title);
            var center = centers[i];
            Canvas.SetLeft(btn, center.X - BubbleMetrics.IconDiameter / 2.0);
            Canvas.SetTop(btn, center.Y - BubbleMetrics.IconDiameter / 2.0);

            btn.Click += Icon_Click;
            btn.MouseDoubleClick += Icon_DoubleClick;
            // Preview so Button's built-in key handling cannot consume Enter/Space first.
            btn.PreviewKeyDown += Icon_PreviewKeyDown;
            btn.MouseRightButtonUp += Icon_MouseRightButtonUp;
            btn.GotFocus += (_, _) => { btn.BringIntoView(); _selectedId = game.Id; UpdateSelectionLabel(); HighlightSelection(); };

            _iconButtons[game.Id] = btn;
            IconLayer.Children.Add(btn);
        }

        HighlightSelection();
        UpdateSelectionLabel();
    }

    private void HighlightSelection()
    {
        foreach (var (id, btn) in _iconButtons)
        {
            try { btn.ApplyTemplate(); } catch { }
            var ring = btn.Template?.FindName("SelectionRing", btn) as FrameworkElement;
            if (ring is not null)
                ring.Visibility = id == _selectedId ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateSelectionLabel()
    {
        if (_selectedId is not null && _presentations.TryGetValue(_selectedId, out var pres))
        {
            SelectionLabel.Text = pres.Title;
            SelectionLabel.MaxWidth = Math.Max(80, ActualWidth - 16);
            SelectionLabel.Visibility = Visibility.Visible;
            // Keep the selected title in the viewport while the game canvas scrolls.
        }
        else
        {
            SelectionLabel.Visibility = Visibility.Collapsed;
        }
    }

    private void Relayout()
    {
        var content = BubbleLayout.ContentSize(_games.Count, Appearance);
        RootCanvas.Width = content.Width;
        RootCanvas.Height = content.Height;
        _anchor = new Point(content.Width / 2, (content.Height - BubbleMetrics.LabelHeight) / 2);
        MainButton.Tag = BubbleLayout.CellGeometry(BubbleMetrics.ButtonDiameter, Appearance);
        MainButton.Clip = BubbleLayout.CellGeometry(BubbleMetrics.ButtonDiameter, Appearance);
        // Position main button centered on anchor.
        Canvas.SetLeft(MainButton, _anchor.X - BubbleMetrics.ButtonDiameter / 2.0);
        Canvas.SetTop(MainButton, _anchor.Y - BubbleMetrics.ButtonDiameter / 2.0);

        // Ring container spans the whole view so the scale animation can pivot around the ring center.
        RingContainer.Width = content.Width;
        RingContainer.Height = content.Height;
        Canvas.SetLeft(RingContainer, 0);
        Canvas.SetTop(RingContainer, 0);

        if (_isExpanded)
            RebuildIcons();
        InvalidateInteractiveBounds();
    }

    private void Icon_Click(object sender, RoutedEventArgs e)
    {
        if (_isSuspended) return;
        if (sender is not Button btn || btn.DataContext is not GameCasePresentation pres) return;
        // First click selects only.
        _selectedId = pres.Game.Id;
        HighlightSelection();
        UpdateSelectionLabel();
        e.Handled = true;
    }

    private void Icon_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_isSuspended) return;
        if (sender is not Button btn || btn.DataContext is not GameCasePresentation pres) return;
        GameLaunchRequested?.Invoke(this, pres.Game);
        e.Handled = true;
    }

    private void Icon_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isSuspended) return;
        if (sender is not Button btn || btn.DataContext is not GameCasePresentation pres) return;
        switch (e.Key)
        {
            case Key.Enter:
            case Key.Space:
                // Consume the key before the Button template turns it into a mouse-equivalent click.
                e.Handled = true;
                if (e.IsRepeat) return;
                GameLaunchRequested?.Invoke(this, pres.Game);
                break;
            case Key.Left:
            case Key.Right:
            case Key.Up:
            case Key.Down:
                MoveSelection(e.Key);
                e.Handled = true;
                break;
            case Key.Escape:
                SetExpanded(false);
                e.Handled = true;
                break;
        }
    }

    private void MoveSelection(Key key)
    {
        var orbitGames = _games;
        if (orbitGames.Count == 0) return;
        var idx = orbitGames.FindIndex(g => g.Id == _selectedId);
        if (idx < 0) idx = 0;
        if (key == Key.Right || key == Key.Down) idx = (idx + 1) % orbitGames.Count;
        else idx = (idx - 1 + orbitGames.Count) % orbitGames.Count;
        _selectedId = orbitGames[idx].Id;
        HighlightSelection();
        UpdateSelectionLabel();
        // focus
        if (_iconButtons.TryGetValue(_selectedId, out var btn)) btn.Focus();
    }

    private void CenterViewport()
    {
        Viewport.UpdateLayout();
        Viewport.ScrollToHorizontalOffset(Math.Max(0, (_anchor.X - Viewport.ViewportWidth / 2)));
        Viewport.ScrollToVerticalOffset(Math.Max(0, (_anchor.Y - Viewport.ViewportHeight / 2)));
    }

    private void Viewport_ScrollChanged(object sender, ScrollChangedEventArgs e) => InvalidateInteractiveBounds();

    private static IEnumerable<ScrollBar> FindScrollBars(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollBar bar && bar.IsVisible) yield return bar;
            foreach (var nested in FindScrollBars(child)) yield return nested;
        }
    }

    private void MainButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isSuspended || _isExpanded || _ignoreHoverUntilLeave) return;
        _hoverExpanded = true;
        SetExpanded(true);
    }

    private void ActionBubbleView_MouseLeave(object sender, MouseEventArgs e)
    {
        CheckHoverLeave();
    }

    private void CheckHoverLeave()
    {
        if (_isSuspended || !IsLoaded || !IsHitTestVisible || MainButton.IsMouseCaptured) return;
        // Native regions deliberately exclude empty desktop gaps. WPF therefore reports
        // MouseLeave while travelling to an icon; keep hover alive within the view envelope.
        try
        {
            if (!DesktopNative.GetCursorPos(out var cursor)) return;
            if (PresentationSource.FromVisual(this) is not System.Windows.Interop.HwndSource source
                || !DesktopNative.GetWindowRect(source.Handle, out var bounds)) return;
            // Explorer parenting can leave WPF's screen transform stale after native movement.
            var dpi = DesktopNative.GetDpiForWindow(source.Handle);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var local = new Point((cursor.X - bounds.Left) / scale, (cursor.Y - bounds.Top) / scale);
            if (!_isExpanded)
            {
                var button = new Rect(Anchor.X - BubbleMetrics.ButtonDiameter / 2.0,
                    Anchor.Y - BubbleMetrics.ButtonDiameter / 2.0,
                    BubbleMetrics.ButtonDiameter, BubbleMetrics.ButtonDiameter);
                if (!button.Contains(local)) _ignoreHoverUntilLeave = false;
                else if (!_ignoreHoverUntilLeave)
                {
                    _hoverExpanded = true;
                    SetExpanded(true);
                }
                return;
            }
            if (!_hoverExpanded || _keepExpanded || (IsKeyboardFocusWithin && !MainButton.IsKeyboardFocused)
                || new Rect(RenderSize).Contains(local)) return;
        }
        catch { return; }
        SetExpanded(false);
    }

    // Drag handling on main button
    private void MainButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isSuspended) return;
        _dragStart = e.GetPosition(this);
        _dragStartScreenValid = false;
        try
        {
            _dragStartScreen = PointToScreen(_dragStart);
            _dragStartScreenValid = true;
        }
        catch { }
        _dragging = false;
        _suppressClick = false;
        MainButton.CaptureMouse();
    }

    private void MainButton_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isSuspended || !MainButton.IsMouseCaptured) return;
        if (!_dragStartScreenValid) return;

        Point screenNow;
        try
        {
            screenNow = PointToScreen(e.GetPosition(this));
        }
        catch
        {
            // Abort the drag; never continue on view-relative coordinates.
            if (_dragging)
            {
                _dragging = false;
                _suppressClick = false;
                DragCompleted?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                _suppressClick = false;
            }
            _dragStartScreenValid = false;
            if (MainButton.IsMouseCaptured) MainButton.ReleaseMouseCapture();
            QueueSuppressClear();
            return;
        }

        var scale = 1.0;
        try
        {
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is not null)
                scale = source.CompositionTarget.TransformToDevice.M11;
            if (scale <= 0) scale = 1.0;
        }
        catch { scale = 1.0; }

        var dx = (screenNow.X - _dragStartScreen.X) / scale;
        var dy = (screenNow.Y - _dragStartScreen.Y) / scale;
        var delta = new Point(dx, dy);

        if (!_dragging)
        {
            var minH = SystemParameters.MinimumHorizontalDragDistance;
            var minV = SystemParameters.MinimumVerticalDragDistance;
            if (Math.Abs(delta.X) >= minH || Math.Abs(delta.Y) >= minV)
                _dragging = true;
        }
        if (_dragging)
        {
            _suppressClick = true;
            DragMoved?.Invoke(this, new BubbleDragEventArgs { Delta = delta });
        }
    }

    private void MainButton_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isSuspended) return;
        var dragged = _dragging;
        _dragging = false;
        if (MainButton.IsMouseCaptured) MainButton.ReleaseMouseCapture();
        if (dragged)
        {
            _dragging = false;
            DragCompleted?.Invoke(this, EventArgs.Empty);
            QueueSuppressClear();
            e.Handled = true;
            return;
        }
        if (_suppressClick) return;
        // Button.Click can be swallowed after preview capture. Activate explicitly on a clean release.
        ToggleMainButton();
        e.Handled = true;
    }

    private void MainButton_LostMouseCapture(object sender, MouseEventArgs e)
    {
        var dragged = _dragging;
        _dragging = false;
        _dragStartScreenValid = false;
        if (dragged) DragCompleted?.Invoke(this, EventArgs.Empty);
        if (_suppressClick) QueueSuppressClear();
    }

    private void QueueSuppressClear()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _suppressClick = false);
    }

    private void MainButton_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isSuspended) return;
        MenuRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void MainButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSuspended) return;
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }
        ToggleMainButton();
    }

    private void ToggleMainButton()
    {
        if (_isExpanded && _keepExpanded)
        {
            _ignoreHoverUntilLeave = true;
            SetExpanded(false);
            return;
        }
        // Hover may already have opened the ring; the first explicit activation keeps it open.
        _keepExpanded = true;
        if (!_isExpanded) SetExpanded(true);
    }

    private void ActionBubbleView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isSuspended) return;
        // Escape collapses the ring only while it is expanded; otherwise let it bubble to the owner.
        if (e.Key == Key.Escape && _isExpanded)
        {
            _ignoreHoverUntilLeave = true;
            SetExpanded(false);
            e.Handled = true;
            return;
        }
        // Per-icon context menu on keyboard when an icon is focused.
        if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            if (Keyboard.FocusedElement is Button focused && _iconButtons.ContainsValue(focused))
            {
                var game = (_iconButtons.FirstOrDefault(kv => ReferenceEquals(kv.Value, focused)).Key) is string id
                    && _presentations.TryGetValue(id, out var pres) ? pres.Game : null;
                if (game is not null)
                {
                    OpenIconActions(focused, game);
                    e.Handled = true;
                    return;
                }
            }
            MenuRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void Icon_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isSuspended) return;
        if (sender is not Button btn || btn.DataContext is not GameCasePresentation pres) return;
        OpenIconActions(btn, pres.Game);
        e.Handled = true;
    }

    private void OpenIconActions(Button anchor, GameEntry game)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false };
        var items = _games;
        var index = items.ToList().FindIndex(g => g.Id == game.Id);

        var play = new MenuItem { Header = "Play" };
        play.Click += (_, _) => GameLaunchRequested?.Invoke(this, game);
        menu.Items.Add(play);

        menu.Items.Add(new Separator());

        var edit = new MenuItem { Header = "Edit metadata…", IsEnabled = CanEditGames };
        edit.Click += (_, _) => GameActionRequested?.Invoke(this, new GameActionRequest(game, GameAction.EditMetadata));
        menu.Items.Add(edit);

        var art = new MenuItem { Header = "Artwork…" };
        art.Click += (_, _) => GameActionRequested?.Invoke(this, new GameActionRequest(game, GameAction.Artwork));
        menu.Items.Add(art);

        menu.Items.Add(new Separator());

        var moveLeft = new MenuItem { Header = "Move left", IsEnabled = CanEditGames && index > 0 };
        moveLeft.Click += (_, _) => GameActionRequested?.Invoke(this, new GameActionRequest(game, GameAction.MoveLeft));
        menu.Items.Add(moveLeft);

        var moveRight = new MenuItem { Header = "Move right", IsEnabled = CanEditGames && index < items.Count - 1 };
        moveRight.Click += (_, _) => GameActionRequested?.Invoke(this, new GameActionRequest(game, GameAction.MoveRight));
        menu.Items.Add(moveRight);

        menu.Items.Add(new Separator());

        var remove = new MenuItem { Header = "Remove from shelf", IsEnabled = CanEditGames };
        remove.Click += (_, _) => GameActionRequested?.Invoke(this, new GameActionRequest(game, GameAction.Remove));
        menu.Items.Add(remove);

        menu.IsOpen = true;
    }

    private void ClearLaunchFeedback()
    {
        _feedbackClear.Stop();
        foreach (var p in _presentations.Values) p.LaunchState = CaseLaunchState.None;
        InvalidateInteractiveBounds();
    }

    private void ClearSelectionVisuals()
    {
        _selectedId = null;
        SelectionLabel.Visibility = Visibility.Collapsed;
        HighlightSelection();
    }
}

public sealed class BubbleDragEventArgs : EventArgs
{
    public Point Delta { get; set; }
}
