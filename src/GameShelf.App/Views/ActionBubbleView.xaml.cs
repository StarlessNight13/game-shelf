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

    private readonly List<Button> _animatedButtons = new();
    private bool _animationActive;
    private int _animationGeneration;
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
    private ControlTemplate? _scrollBarTemplate;
    private ScrollBar? _horizontalScrollBar;
    private ScrollBar? _verticalScrollBar;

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
        Unloaded += (_, _) => { StopTransition(); _feedbackClear.Stop(); _hoverLeave.Stop(); _outsideClick?.Dispose(); _outsideClick = null; };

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
        // Retain the same hidden cells and lookup together for resume.
    }

    public void SetExpanded(bool expanded) => SetExpanded(expanded, animate: true);

    private void SetExpanded(bool expanded, bool animate)
    {
        if (_isExpanded == expanded && animate)
        {
            if (!SystemParameters.ClientAreaAnimation && _animationActive) FinishTransition();
            return;
        }
        StopTransition(preserveCurrent: true);
        _isExpanded = expanded;
        if (!expanded)
        {
            _keepExpanded = false;
            _hoverExpanded = false;
            _feedbackClear.Stop();
            ClearLaunchFeedback();
        }
        else if (_iconButtons.Count == 0)
        {
            RebuildIcons();
            CenterViewport();
            Viewport.UpdateLayout();
            foreach (var button in _iconButtons.Values)
            {
                var group = (TransformGroup)button.RenderTransform;
                var scale = (ScaleTransform)group.Children[0];
                scale.ScaleX = scale.ScaleY = Appearance == BubbleAppearance.Circle ? 0.45 : 0;
                if (Appearance == BubbleAppearance.Circle)
                {
                    var translate = (TranslateTransform)group.Children[1];
                    translate.X = (_anchor.X - Canvas.GetLeft(button) - button.Width / 2) * BubbleMetrics.CircleStartOffset;
                    translate.Y = (_anchor.Y - Canvas.GetTop(button) - button.Height / 2) * BubbleMetrics.CircleStartOffset;
                }
            }
        }
        UpdateOutsideClick();
        RingContainer.Visibility = Visibility.Visible;
        var motion = animate && IsLoaded && !_isSuspended && SystemParameters.ClientAreaAnimation;
        var generation = ++_animationGeneration;
        foreach (var button in _iconButtons.Values)
        {
            var group = (TransformGroup)button.RenderTransform;
            var scale = (ScaleTransform)group.Children[0];
            var translate = (TranslateTransform)group.Children[1];
            var dx = _anchor.X - (Canvas.GetLeft(button) + BubbleMetrics.IconDiameter / 2);
            var dy = _anchor.Y - (Canvas.GetTop(button) + BubbleMetrics.IconDiameter / 2);
            var circle = Appearance == BubbleAppearance.Circle;
            var viewport = new Rect(Viewport.HorizontalOffset, Viewport.VerticalOffset,
                Math.Max(0, Viewport.ViewportWidth), Math.Max(0, Viewport.ViewportHeight));
            var cell = new Rect(Canvas.GetLeft(button), Canvas.GetTop(button), button.Width, button.Height);
            // Offscreen cells have endpoints, never animation clocks. Scrolling reveals them immediately.
            if (!motion || !viewport.IntersectsWith(cell))
            {
                scale.ScaleX = scale.ScaleY = expanded ? 1 : 0;
                translate.X = expanded || !circle ? 0 : dx * BubbleMetrics.CircleStartOffset;
                translate.Y = expanded || !circle ? 0 : dy * BubbleMetrics.CircleStartOffset;
                continue;
            }
            _animatedButtons.Add(button);
            void Animate(Animatable target, DependencyProperty property, double to, bool overshoot = false)
            {
                var from = (double)target.GetValue(property);
                target.SetValue(property, from);
                var animation = new DoubleAnimation(from, to,
                    expanded ? BubbleMetrics.TransitionDuration : BubbleMetrics.CloseDuration)
                {
                    EasingFunction = overshoot
                        ? new BackEase { Amplitude = BubbleMetrics.PopAmplitude, EasingMode = EasingMode.EaseOut }
                        : new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
            }
            Animate(scale, ScaleTransform.ScaleXProperty, expanded ? 1 : 0, expanded && circle);
            Animate(scale, ScaleTransform.ScaleYProperty, expanded ? 1 : 0, expanded && circle);
            if (circle)
            {
                Animate(translate, TranslateTransform.XProperty, expanded ? 0 : dx * BubbleMetrics.CircleStartOffset, expanded);
                Animate(translate, TranslateTransform.YProperty, expanded ? 0 : dy * BubbleMetrics.CircleStartOffset, expanded);
            }
        }
        if (_animatedButtons.Count == 0) { FinishTransition(); return; }
        _animationActive = true;
        CompositionTarget.Rendering += TransitionRendering;
        // One completion clock for the bounded batch; all property clocks are detached together.
        var completion = new DoubleAnimation(1, 1, expanded ? BubbleMetrics.TransitionDuration : BubbleMetrics.CloseDuration);
        completion.Completed += (_, _) => { if (generation == _animationGeneration) FinishTransition(); };
        RingContainer.BeginAnimation(OpacityProperty, completion);
        InvalidateInteractiveBounds();
    }

    private void TransitionRendering(object? sender, EventArgs e) => InvalidateInteractiveBounds();

    private void StopTransition(bool preserveCurrent = false)
    {
        ++_animationGeneration;
        if (_animationActive) CompositionTarget.Rendering -= TransitionRendering;
        _animationActive = false;
        RingContainer.BeginAnimation(OpacityProperty, null);
        foreach (var button in _animatedButtons)
        {
            var group = (TransformGroup)button.RenderTransform;
            foreach (var transform in group.Children)
            {
                var properties = transform is ScaleTransform
                    ? new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }
                    : new[] { TranslateTransform.XProperty, TranslateTransform.YProperty };
                foreach (var property in properties)
                {
                    var value = (double)transform.GetValue(property);
                    transform.BeginAnimation(property, null);
                    if (!preserveCurrent)
                    {
                        if (transform is ScaleTransform) value = _isExpanded ? 1 : 0;
                        else
                        {
                            var center = property == TranslateTransform.XProperty
                                ? Canvas.GetLeft(button) + button.Width / 2 : Canvas.GetTop(button) + button.Height / 2;
                            var anchor = property == TranslateTransform.XProperty ? _anchor.X : _anchor.Y;
                            value = _isExpanded || Appearance != BubbleAppearance.Circle ? 0 : (anchor - center) * BubbleMetrics.CircleStartOffset;
                        }
                    }
                    transform.SetValue(property, value);
                }
            }
        }
        _animatedButtons.Clear();
    }

    private void FinishTransition()
    {
        StopTransition();
        RingContainer.Visibility = _isExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (!_isExpanded) CenterViewport();
        InvalidateArrange();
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
        if (_isExpanded || _animationActive)
        {
            foreach (var btn in _iconButtons.Values) Add(btn);
            Add(SelectionLabel.IsVisible ? SelectionLabel : null);
            CacheScrollBars();
            Add(_horizontalScrollBar);
            Add(_verticalScrollBar);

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
        StopTransition();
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
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform() } },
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

        // Geometry changes do not replace controls, focus, selection or bindings.
        if (_animationActive) FinishTransition();
        var centers = BubbleLayout.IconCenters(_games.Count, Appearance);
        for (var i = 0; i < _games.Count; i++)
        {
            if (!_iconButtons.TryGetValue(_games[i].Id, out var button)) continue;
            Canvas.SetLeft(button, centers[i].X + _anchor.X - button.Width / 2);
            Canvas.SetTop(button, centers[i].Y + _anchor.Y - button.Height / 2);
            if ((button.Clip is EllipseGeometry) != (Appearance == BubbleAppearance.Circle))
            {
                button.Tag = BubbleLayout.CellGeometry(BubbleMetrics.IconDiameter, Appearance);
                button.Clip = BubbleLayout.CellGeometry(BubbleMetrics.IconDiameter, Appearance);
            }
            var group = (TransformGroup)button.RenderTransform;
            var translate = (TranslateTransform)group.Children[1];
            translate.X = _isExpanded || Appearance != BubbleAppearance.Circle ? 0 : -centers[i].X * BubbleMetrics.CircleStartOffset;
            translate.Y = _isExpanded || Appearance != BubbleAppearance.Circle ? 0 : -centers[i].Y * BubbleMetrics.CircleStartOffset;
        }
        UpdateSelectionLabel();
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

    private void CacheScrollBars()
    {
        Viewport.ApplyTemplate();
        if (ReferenceEquals(_scrollBarTemplate, Viewport.Template)) return;
        _scrollBarTemplate = Viewport.Template;
        _horizontalScrollBar = _scrollBarTemplate?.FindName("PART_HorizontalScrollBar", Viewport) as ScrollBar;
        _verticalScrollBar = _scrollBarTemplate?.FindName("PART_VerticalScrollBar", Viewport) as ScrollBar;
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
        if (_isExpanded && (!_hoverExpanded || _keepExpanded || (IsKeyboardFocusWithin && !MainButton.IsKeyboardFocused))) return;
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
