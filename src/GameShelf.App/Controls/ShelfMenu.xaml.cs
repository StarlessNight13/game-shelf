using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Settings;

namespace GameShelf.App.Controls;

/// <summary>
/// The physical shelf board under the cases. It never expands; a click, Enter/Space/Down or
/// right-click opens a dropdown with the Game Shelf options.
/// </summary>
/// <remarks>
/// The dropdown stays open without mouse capture, because the desktop shelf window is never
/// activated. It closes on Escape, a press on the shelf (handled by <see cref="ShelfView"/>),
/// a press elsewhere (a global hook) and suspension/unload.
/// </remarks>
[ContentProperty(nameof(MenuContent))]
public partial class ShelfMenu : UserControl
{
    public static readonly DependencyProperty MenuContentProperty = DependencyProperty.Register(
        nameof(MenuContent), typeof(object), typeof(ShelfMenu),
        new PropertyMetadata(null, (sender, e) => ((ShelfMenu)sender).SetMenuContent(e.NewValue)));

    /// <summary>Screen-pixel distance below which a press/release on the board counts as a click, not a drag.</summary>
    private const double ClickSlop = 4;
    private ShelfBoardAppearance _appearance = ShelfBoardAppearance.Default;
    private bool _suspended;
    private Point? _pressedAt;
    private bool _suppressClick;
    private bool _focusOnOpen;
    private bool _showingOverflow;
    private ContextMenuOutsideClick? _outsideClick;

    public ShelfMenu()
    {
        InitializeComponent();
        Dropdown.PlacementTarget = this;
        // Centered on the board: below it when there is room, otherwise above (the usual case near the taskbar).
        Dropdown.CustomPopupPlacementCallback = (popup, target, _) =>
        [
            new(new Point((target.Width - popup.Width) / 2, target.Height), PopupPrimaryAxis.Horizontal),
            new(new Point((target.Width - popup.Width) / 2, -popup.Height), PopupPrimaryAxis.Horizontal)
        ];
        Dropdown.Opened += Dropdown_Opened;
        Dropdown.Closed += Dropdown_Closed;
        DropdownFace.KeyDown += DropdownFace_KeyDown;
        Widgets.WidgetCommand += (_, e) =>
        {
            if (Dropdown.IsOpen && _showingOverflow && e.Kind != BoardWidgetKind.Menu) Dismiss();
            WidgetCommand?.Invoke(this, e);
        };
        Widgets.OverflowRequested += (_, _) => OpenOverflow();
        MouseEnter += (_, _) => HoverShade.Opacity = _suspended ? 0 : 1;
        MouseLeave += (_, _) => HoverShade.Opacity = 0;
        GotKeyboardFocus += (_, _) => UpdateFocusRing();
        LostKeyboardFocus += (_, _) => UpdateFocusRing();
        Board.SizeChanged += (_, _) =>
        {
            UpdateBoardInsets();
            if (_appearance.HasImage) UpdateBoardBackground();
        };
        Unloaded += (_, _) => Dismiss();
        ApplyAppearance();
    }

#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
    protected override Size MeasureOverride(Size availableSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.MeasureOverride(availableSize); }
        finally { AnimationLayoutDiagnostics.RecordMenuMeasure(startedAt); }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.ArrangeOverride(finalSize); }
        finally { AnimationLayoutDiagnostics.RecordMenuArrange(startedAt); }
    }
#endif

    public object? MenuContent { get => GetValue(MenuContentProperty); set => SetValue(MenuContentProperty, value); }

    /// <summary>Raised when the board's size or look changes, so the owning shelf can re-measure.</summary>
    public event EventHandler? AppearanceChanged;
    public event EventHandler<BoardWidgetCommandEventArgs>? WidgetCommand;

    public void UpdateGameCounts(int total, int matching, bool isFiltered)
        => Widgets.UpdateGameCounts(Math.Max(0, total), isFiltered ? Math.Max(0, matching) : null);

    public ShelfBoardAppearance Appearance
    {
        get => _appearance;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Equals(_appearance, value)) return;
            _appearance = value;
            ApplyAppearance();
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsOpen => Dropdown.IsOpen;

    /// <summary>
    /// Opens the options dropdown; <paramref name="focusFirst"/> moves keyboard focus into it.
    /// WPF defers opening until the board is loaded, so <see cref="IsOpen"/> can lag a just-attached board.
    /// </summary>
    public void Open(bool focusFirst = false)
    {
        if (_suspended || !IsVisible || Dropdown.IsOpen && !_showingOverflow) return;
        focusFirst |= _showingOverflow && DropdownFace.IsKeyboardFocusWithin;
        ShowDropdownPage(showOverflow: false);
        OpenDropdown(focusFirst);
    }

    private void OpenOverflow()
    {
        if (_suspended || !IsVisible || !Widgets.HasOverflow) return;
        if (Dropdown.IsOpen && _showingOverflow) { Dismiss(); return; }
        var content = Widgets.CreateOverflowContent();
        StyleMenuContent(content, _appearance.MenuPalette.Foreground, _appearance.Style.MenuSpacing);
        OverflowContent.Content = content;
        ShowDropdownPage(showOverflow: true);
        OpenDropdown(Widgets.OverflowButton.IsKeyboardFocused);
    }

    private void ShowDropdownPage(bool showOverflow)
    {
        if (showOverflow != _showingOverflow) DropdownScroll.ScrollToTop();
        _showingOverflow = showOverflow;
        DropdownContent.Visibility = showOverflow ? Visibility.Collapsed : Visibility.Visible;
        OverflowContent.Visibility = showOverflow ? Visibility.Visible : Visibility.Collapsed;
        if (!showOverflow) OverflowContent.Content = null;
    }

    private void OpenDropdown(bool focusFirst)
    {
        Dropdown.PopupAnimation = SystemParameters.ClientAreaAnimation && SystemParameters.MenuAnimation
            ? PopupAnimation.Fade : PopupAnimation.None;
        if (Dropdown.IsOpen)
        {
            if (focusFirst) DropdownFace.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            return;
        }
        _focusOnOpen = focusFirst;
        UpdateDropdownScale();
        Dropdown.IsOpen = true;
    }

    /// <summary>
    /// A popup inherits its placement target's scale, so the shelf's Item size would resize the dropdown.
    /// Cancel that scale and apply only the dropdown's own text size (the options are 14 units by default).
    /// </summary>
    private void UpdateDropdownScale()
    {
        var targetScale = 1.0;
        if (PresentationSource.FromVisual(this)?.RootVisual is Visual root && root.IsAncestorOf(this))
        {
            // Measure a unit vector, which works for any 2D ancestor transform without assuming its type.
            var transform = TransformToAncestor(root);
            var length = (transform.Transform(new Point(1, 0)) - transform.Transform(new Point(0, 0))).Length;
            if (double.IsFinite(length) && length > 0) targetScale = length;
        }
        var scale = _appearance.DropdownFontSize / UserSettings.DefaultDropdownFontSize / targetScale;
        if (DropdownFace.LayoutTransform is ScaleTransform current && Math.Abs(current.ScaleX - scale) < 0.0001) return;
        var next = new ScaleTransform(scale, scale);
        next.Freeze();
        DropdownFace.LayoutTransform = next;
    }

    public void Dismiss()
    {
        _pressedAt = null;
        _focusOnOpen = false;
        foreach (var picker in FindPickers(DropdownFace)) picker.IsDropDownOpen = false;
        Dropdown.IsOpen = false;
        // Do not rely on Closed alone: the global mouse hook must never outlive this board.
        _outsideClick?.Dispose();
        _outsideClick = null;
    }

    internal void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        if (!suspended) return;
        Dismiss();
        _pressedAt = null;
        HoverShade.Opacity = 0;
    }

    private void ApplyAppearance()
    {
        var style = _appearance.Style;
        Height = _appearance.Height;
        var radius = _appearance.CornerRadius;
        Board.CornerRadius = radius;
        Board.BorderBrush = ShelfBoardMaterial.Solid(ShelfBoardAppearance.ParseColor(style.BorderColor) ?? Color.FromArgb(0xB0, 0x12, 0x14, 0x18));
        Board.BorderThickness = new Thickness(style.BorderThickness);
        Board.Effect = style.Shadow ? DropShadow(10, .32) : null;
        Lip.Visibility = style.Highlight ? Visibility.Visible : Visibility.Collapsed;
        Lip.CornerRadius = HoverShade.CornerRadius = Inset(radius, -style.BorderThickness);
        FocusRing.CornerRadius = Inset(radius, 3);
        Chevron.Foreground = _appearance.Foreground;
        Chevron.FontSize = Math.Clamp(_appearance.Height * 0.55, 8, 20);
        UpdateBoardInsets();
        UpdateBoardBackground();
        if (_showingOverflow && Dropdown.IsOpen) Dismiss();
        Widgets.ApplyAppearance(_appearance);
        var palette = _appearance.MenuPalette;
        DropdownShadow.Background = palette.Background;
        DropdownShadow.BorderBrush = palette.Border;
        DropdownShadow.Effect = style.Shadow ? DropShadow(12, .4) : null;
        StyleMenuContent(MenuContent, palette.Foreground, style.MenuSpacing);
        if (Dropdown.IsOpen) UpdateDropdownScale();
    }

    private void UpdateBoardBackground()
    {
        var inset = Board.BorderThickness.Left * 2;
        Board.Background = _appearance.BackgroundFor(new Size(Math.Max(0, Board.ActualWidth - inset),
            Math.Max(0, Board.ActualHeight - inset)));
    }

    private void UpdateBoardInsets()
    {
        var outline = Board.BorderThickness.Left;
        BoardHighlights.Margin = new Thickness(outline);
        var hasChevron = _appearance.Height >= 14 && Board.ActualWidth >= 72;
        Chevron.Visibility = hasChevron ? Visibility.Visible : Visibility.Collapsed;
        // The right-side chevron has a matching left inset, so the widget row stays centered.
        var horizontal = hasChevron ? 28 : Math.Min(outline, Math.Max(0, (Board.ActualWidth - 26) / 2));
        var vertical = Math.Min(outline, Math.Max(0, (_appearance.Height - 8) / 2));
        Widgets.Margin = new Thickness(horizontal, vertical, horizontal, vertical);
    }

    private void SetMenuContent(object? content)
    {
        DropdownContent.Content = content;
        StyleMenuContent(content, _appearance.MenuPalette.Foreground, _appearance.Style.MenuSpacing);
    }

    internal static void StyleMenuContent(object? content, Brush foreground, double spacing)
    {
        if (content is not FrameworkElement element) return;
        element.SetCurrentValue(TextElement.ForegroundProperty, foreground);
        if (element is Button button)
        {
            var margin = button.Margin;
            button.SetCurrentValue(MarginProperty, new Thickness(margin.Left, margin.Top, margin.Right, spacing));
        }
        foreach (var child in LogicalTreeHelper.GetChildren(element))
            StyleMenuContent(child, foreground, spacing);
    }

    private static DropShadowEffect DropShadow(double radius, double opacity)
    {
        var effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = radius, ShadowDepth = 3, Opacity = opacity };
        effect.Freeze();
        return effect;
    }

    private static CornerRadius Inset(CornerRadius radius, double by)
    {
        static double Adjust(double value, double by) => value <= 0 ? 0 : Math.Max(0, value + by);
        return new(Adjust(radius.TopLeft, by), Adjust(radius.TopRight, by), Adjust(radius.BottomRight, by), Adjust(radius.BottomLeft, by));
    }

    private void UpdateFocusRing() => FocusRing.Visibility = IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _pressedAt = null;
        if (_suspended || IsWithinDropdown(e.OriginalSource)) return;
        if (WidgetButtonFrom(e.OriginalSource) is { } widget)
        {
            if (!ReferenceEquals(widget, Widgets.OverflowButton)) Dismiss();
            // ButtonBase consumes the bubbling mouse-down, so the shelf's drag grip never sees it.
            return;
        }
        // A press on the board while the dropdown is open closes it; its release must not reopen it.
        _suppressClick = Dropdown.IsOpen;
        if (_suppressClick) Dismiss();
        _pressedAt = DesktopNative.GetCursorPos(out var point) ? new Point(point.X, point.Y) : null;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        var pressed = _pressedAt;
        _pressedAt = null;
        if (pressed is null || IsWithinDropdown(e.OriginalSource) || IsWidgetInteraction(e.OriginalSource)) return;
        // Screen coordinates: the board moves with the window while it is being dragged.
        var moved = DesktopNative.GetCursorPos(out var point) && (new Point(point.X, point.Y) - pressed.Value).Length >= ClickSlop;
        if (!moved && !_suppressClick) Open();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (IsWithinDropdown(e.OriginalSource) || IsWidgetInteraction(e.OriginalSource)) return;
        e.Handled = true;
        Open();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsKeyboardFocused) return;
        if (e.Key is Key.Enter or Key.Space or Key.Down or Key.F4 or Key.Apps
            || (e.Key == Key.System && e.SystemKey == Key.Down))
        {
            e.Handled = true;
            Open(focusFirst: true);
        }
    }

    private void DropdownFace_KeyDown(object sender, KeyEventArgs e)
    {
        // Keep Escape inside the dropdown; it must not reach the window and exit the shelf.
        if (e.Key != Key.Escape || e.Handled) return;
        e.Handled = true;
        var overflow = _showingOverflow;
        Dismiss();
        if (!overflow || !Widgets.OverflowButton.Focus()) Focus();
    }

    private void Dropdown_Opened(object? sender, EventArgs e)
    {
        if (_suspended || !IsLoaded) { Dismiss(); return; }
        UpdateDropdownScale(); // The shelf may have been re-scaled while the open was pending.
        if (_focusOnOpen)
        {
            _focusOnOpen = false;
            DropdownFace.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
        _outsideClick?.Dispose();
        _outsideClick = null;
        // A non-activated desktop child does not see clicks that go straight to Explorer.
        if (FindAncestor<ShelfView>(this) is { } shelf)
            _outsideClick = new(DropdownFace, () => Dropdown.IsOpen, Dismiss, shelf);
    }

    private void Dropdown_Closed(object? sender, EventArgs e)
    {
        _outsideClick?.Dispose();
        _outsideClick = null;
        if (!_suspended && DropdownFace.IsKeyboardFocusWithin
            && (!_showingOverflow || !Widgets.OverflowButton.Focus())) Focus();
        if (!Dropdown.IsOpen) ShowDropdownPage(showOverflow: false);
    }

    /// <summary>True for a button on the board independently of the template element that was hit.</summary>
    public bool IsWidgetInteraction(object? source) => WidgetButtonFrom(source) is not null;

    private ButtonBase? WidgetButtonFrom(object? source)
    {
        ButtonBase? button = null;
        for (var element = source as DependencyObject; element is not null && !ReferenceEquals(element, this); element = ParentOf(element))
        {
            if (element is ButtonBase candidate) button = candidate;
            if (ReferenceEquals(element, Widgets)) return button;
        }
        return null;
    }

    /// <summary>True for the board itself or anything in its dropdown.</summary>
    internal bool Contains(object? source)
        => IsWithinDropdown(source) || source is DependencyObject element && (ReferenceEquals(element, this) || IsAncestorOf(element));

    private bool IsWithinDropdown(object? source)
    {
        for (var element = source as DependencyObject; element is not null; element = ParentOf(element))
            if (ReferenceEquals(element, DropdownFace)) return true;
        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject element)
        => (element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : null)
            ?? LogicalTreeHelper.GetParent(element);

    private static T? FindAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (var current = ParentOf(element); current is not null; current = ParentOf(current))
            if (current is T match) return match;
        return null;
    }

    private static IEnumerable<ComboBox> FindPickers(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ComboBox picker) yield return picker;
            foreach (var nested in FindPickers(child)) yield return nested;
        }
    }
}
