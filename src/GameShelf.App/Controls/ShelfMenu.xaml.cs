using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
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
        new PropertyMetadata(null, (sender, e) => ((ShelfMenu)sender).DropdownContent.Content = e.NewValue));

    /// <summary>Screen-pixel distance below which a press/release on the board counts as a click, not a drag.</summary>
    private const double ClickSlop = 4;
    private ShelfBoardAppearance _appearance = ShelfBoardAppearance.Default;
    private bool _suspended;
    private Point? _pressedAt;
    private bool _suppressClick;
    private bool _focusOnOpen;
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
        MouseEnter += (_, _) => HoverShade.Opacity = _suspended ? 0 : 1;
        MouseLeave += (_, _) => HoverShade.Opacity = 0;
        GotKeyboardFocus += (_, _) => UpdateFocusRing();
        LostKeyboardFocus += (_, _) => UpdateFocusRing();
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
        if (_suspended || !IsVisible || Dropdown.IsOpen) return;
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
        Height = _appearance.Height;
        Board.Background = _appearance.Background;
        var radius = _appearance.CornerRadius;
        Board.CornerRadius = radius;
        // Inner layers sit inside the 1-unit outline; the focus ring sits 3 units outside it.
        Lip.CornerRadius = HoverShade.CornerRadius = Inset(radius, -1);
        FocusRing.CornerRadius = Inset(radius, 3);
        BoardLabel.Text = _appearance.Text;
        BoardLabel.Foreground = _appearance.Foreground;
        Chevron.Foreground = _appearance.Foreground;
        // Text follows the board height so short boards stay legible and tall boards stay balanced.
        BoardLabel.FontSize = Math.Clamp(_appearance.Height * 0.5, 8, 22);
        Chevron.FontSize = Math.Clamp(_appearance.Height * 0.55, 8, 20);
        Chevron.Visibility = _appearance.Height >= 14 ? Visibility.Visible : Visibility.Collapsed;
        if (Dropdown.IsOpen) UpdateDropdownScale();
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
        if (_suspended || IsWithinDropdown(e.OriginalSource)) return;
        // A press on the board while the dropdown is open closes it; its release must not reopen it.
        _suppressClick = Dropdown.IsOpen;
        if (_suppressClick) Dismiss();
        _pressedAt = DesktopNative.GetCursorPos(out var point) ? new Point(point.X, point.Y) : null;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_pressedAt is not Point pressed || IsWithinDropdown(e.OriginalSource)) return;
        _pressedAt = null;
        // Screen coordinates: the board moves with the window while it is being dragged.
        var moved = DesktopNative.GetCursorPos(out var point) && (new Point(point.X, point.Y) - pressed).Length >= ClickSlop;
        if (!moved && !_suppressClick) Open();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (IsWithinDropdown(e.OriginalSource)) return;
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
        Dismiss();
        Focus();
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
        if (DropdownFace.IsKeyboardFocusWithin) Focus();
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
