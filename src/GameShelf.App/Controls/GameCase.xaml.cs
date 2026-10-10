using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GameShelf.App.Presentation;

namespace GameShelf.App.Controls;

public partial class GameCase : Button
{
    public static readonly DependencyProperty ExpansionProperty = DependencyProperty.Register(
        nameof(Expansion), typeof(double), typeof(GameCase),
        new PropertyMetadata(0.0, OnExpansionChanged));

    private FrameworkElement? _coverFace;
    private FrameworkElement? _spineFace;
    private bool _expanded;
    private int _animationVersion;

    public GameCase()
    {
        InitializeComponent();
        Margin = new Thickness(0, 0, ShelfMetrics.Gap, 0);
        UpdateGeometry();
    }

    public double Expansion
    {
        get => (double)GetValue(ExpansionProperty);
        set => SetValue(ExpansionProperty, value);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Button already maps Enter/Space to Click. Ignore held-key auto-repeat.
        if (e.IsRepeat && e.Key is Key.Enter or Key.Space) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _coverFace = GetTemplateChild("CoverFace") as FrameworkElement;
        _spineFace = GetTemplateChild("SpineFace") as FrameworkElement;
        UpdateGeometry();
    }

    public void SetExpanded(bool expanded)
    {
        if (_expanded == expanded) return;
        _expanded = expanded;
        var version = ++_animationVersion;
        var target = expanded ? 1.0 : 0.0;
        var current = Expansion;
        // Replace the previous clock and start at its current value, including mid-flight reversal.
        SetValue(ExpansionProperty, current);
        BeginAnimation(ExpansionProperty, null);
        if (Math.Abs(current - target) < 0.001)
        {
            SetValue(ExpansionProperty, target);
            return;
        }

        var animation = new DoubleAnimation(current, target, ShelfMetrics.TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        animation.Completed += (_, _) =>
        {
            if (version != _animationVersion) return;
            SetValue(ExpansionProperty, target);
            BeginAnimation(ExpansionProperty, null);
            if (expanded && IsKeyboardFocused)
                BringIntoView(new Rect(-4, -4, ActualWidth + 8, ActualHeight + 8));
        };
        BeginAnimation(ExpansionProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    internal void ResetExpansion()
    {
        ++_animationVersion;
        _expanded = false;
        BeginAnimation(ExpansionProperty, null);
        Expansion = 0;
    }

    private static void OnExpansionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        => ((GameCase)sender).UpdateGeometry();

    private void UpdateGeometry()
    {
        var progress = Math.Clamp(Expansion, 0, 1);
        Width = ShelfMetrics.SpineWidth + (ShelfMetrics.CoverWidth - ShelfMetrics.SpineWidth) * progress;
        Height = ShelfMetrics.CaseHeight + (ShelfMetrics.CoverHeight - ShelfMetrics.CaseHeight) * progress;
        if (Lift is not null) Lift.Y = -ShelfMetrics.CoverLift * progress;
        if (_coverFace is not null) _coverFace.Opacity = progress;
        if (_spineFace is not null) _spineFace.Opacity = 1 - progress;
        var layer = progress > 0 ? 1 : 0;
        Panel.SetZIndex(this, layer);
        // ItemsControl arranges ContentPresenters, so layer the item container as well.
        if (VisualTreeHelper.GetParent(this) is ContentPresenter container)
            Panel.SetZIndex(container, layer);
    }
}
