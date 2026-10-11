using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using GameShelf.App.Presentation;

namespace GameShelf.App.Controls;

[ContentProperty(nameof(MenuContent))]
public partial class ShelfMenu : UserControl
{
    public static readonly DependencyProperty MenuContentProperty = DependencyProperty.Register(
        nameof(MenuContent), typeof(object), typeof(ShelfMenu));
    public static readonly DependencyProperty ExpansionProperty = DependencyProperty.Register(
        nameof(Expansion), typeof(double), typeof(ShelfMenu), new PropertyMetadata(0.0, OnExpansionChanged));

    private bool _hovered, _expanded;
    private bool _suspended;
    private bool _menuFaceVisible, _menuFaceInteractive;
    private int _appliedLayer;
    private int _popupCount;
    private int _animationVersion;
    private readonly HashSet<ComboBox> _pickers = [];

    public ShelfMenu()
    {
        InitializeComponent();
        IsMouseCaptureWithinChanged += (_, _) => UpdateExpansion();
        Margin = new Thickness(0, 0, ShelfMetrics.Gap, 0);
        Height = ShelfMetrics.CaseHeight;
        Loaded += (_, _) =>
        {
            foreach (var picker in FindPickers(MenuFace))
            {
                if (!_pickers.Add(picker)) continue;
                picker.DropDownOpened += Popup_Opened;
                picker.DropDownClosed += Popup_Closed;
            }
        };
        UpdateGeometry();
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
    public double Expansion { get => (double)GetValue(ExpansionProperty); set => SetValue(ExpansionProperty, value); }

    public void SetHovered(bool hovered)
    {
        if (_suspended) return;
        if (_hovered == hovered) return;
        _hovered = hovered;
        UpdateExpansion();
    }

    public void Dismiss()
    {
        foreach (var picker in FindPickers(MenuFace)) picker.IsDropDownOpen = false;
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        _hovered = false;
        _popupCount = 0;
        Animate(false);
    }

    internal void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        if (!suspended) return;
        Dismiss();
        ++_animationVersion;
        _expanded = false;
        BeginAnimation(ExpansionProperty, null);
        Expansion = 0;
    }

    private void Menu_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => UpdateExpansion();
    private void Menu_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => UpdateExpansion();
    private void Popup_Opened(object? sender, EventArgs e) { _popupCount++; UpdateExpansion(); }
    private void Popup_Closed(object? sender, EventArgs e) { _popupCount = Math.Max(0, _popupCount - 1); UpdateExpansion(); }
    private void UpdateExpansion() => Animate(!_suspended && (_hovered || IsKeyboardFocusWithin || IsMouseCaptureWithin || _popupCount > 0));

    private void Animate(bool expanded)
    {
        if (_expanded == expanded) return;
        _expanded = expanded;
        var version = ++_animationVersion;
        var target = expanded ? 1.0 : 0.0;
        var current = Expansion;
        SetValue(ExpansionProperty, current);
        BeginAnimation(ExpansionProperty, null);
        if (Math.Abs(current - target) < 0.001) { Expansion = target; return; }
        var animation = new DoubleAnimation(current, target, ShelfMetrics.TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        animation.Completed += (_, _) =>
        {
            if (version != _animationVersion) return;
            Expansion = target;
            BeginAnimation(ExpansionProperty, null);
            if (expanded && IsKeyboardFocusWithin) BringIntoView(new Rect(-4, -4, ActualWidth + 8, ActualHeight + 8));
        };
        BeginAnimation(ExpansionProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnExpansionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        => ((ShelfMenu)sender).UpdateGeometry();

    private void UpdateGeometry()
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        AnimationLayoutDiagnostics.RecordMenuGeometryUpdate();
#endif
        var progress = Math.Clamp(Expansion, 0, 1);
        Width = ShelfMetrics.SpineWidth + (ShelfMetrics.CoverWidth - ShelfMetrics.SpineWidth) * progress;
        MenuFace.Opacity = progress;
        // Hidden content must neither capture clicks nor enter keyboard navigation.
        var menuFaceVisible = progress > 0;
        if (_menuFaceVisible != menuFaceVisible)
        {
            _menuFaceVisible = menuFaceVisible;
            MenuFace.Visibility = menuFaceVisible ? Visibility.Visible : Visibility.Hidden;
        }
        var menuFaceInteractive = progress >= 0.99;
        if (_menuFaceInteractive != menuFaceInteractive)
        {
            _menuFaceInteractive = menuFaceInteractive;
            MenuFace.IsHitTestVisible = menuFaceInteractive;
        }
        SpineFace.Opacity = 1 - progress;
        var layer = progress > 0 ? 1 : 0;
        if (_appliedLayer == layer) return;
        _appliedLayer = layer;
        Panel.SetZIndex(this, layer);
    }

    private static IEnumerable<ComboBox> FindPickers(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ComboBox picker) yield return picker;
            foreach (var nested in FindPickers(child)) yield return nested;
        }
    }
}
