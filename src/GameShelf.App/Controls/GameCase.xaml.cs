using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using GameShelf.App.Presentation;

namespace GameShelf.App.Controls;

public partial class GameCase : Button
{
    public static DropShadowEffect SharedDropShadow { get; } = CreateSharedDropShadow();

    private static readonly IEasingFunction EaseOut = CreateEaseOut();
    private static readonly SolidColorBrush LaunchingBrush = CreateFrozenBrush(0x69, 0xCF, 0xFF);
    private static readonly SolidColorBrush RequestedBrush = CreateFrozenBrush(0x6C, 0xCB, 0x5F);
    private static readonly SolidColorBrush FailedBrush = CreateFrozenBrush(0xFF, 0x99, 0xA4);
    private static readonly SolidColorBrush SuppressedBrush = CreateFrozenBrush(0xF2, 0xC6, 0x6D);
    private static readonly SolidColorBrush DefaultAccentBrush = CreateFrozenBrush(0xB3, 0xBA, 0xC4);

    private static DropShadowEffect CreateSharedDropShadow()
    {
        var effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 3, Opacity = 0.32 };
        effect.Freeze();
        return effect;
    }

    private static IEasingFunction CreateEaseOut()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
    // Inline XAML would parse and seal a new template for every case. Cached per UI thread.
    [ThreadStatic] private static ControlTemplate? s_template;
    private static ControlTemplate SharedTemplate => s_template ??= (ControlTemplate)((ResourceDictionary)Application.LoadComponent(
        new Uri("/GameShelf.App;component/controls/gamecase.xaml", UriKind.Relative)))["GameCaseTemplate"];

    public static readonly DependencyProperty ExpansionProperty = DependencyProperty.Register(
        nameof(Expansion), typeof(double), typeof(GameCase),
        new PropertyMetadata(0.0, OnExpansionChanged));
    public static readonly DependencyProperty LaunchStateProperty = DependencyProperty.Register(
        nameof(LaunchState), typeof(CaseLaunchState), typeof(GameCase),
        new PropertyMetadata(CaseLaunchState.None, (sender, _) => ((GameCase)sender).UpdateLaunchVisual()));

    /// <summary>Set on the owning view; every case below it inherits the value for its titles only.</summary>
    public static readonly DependencyProperty TitleFontFamilyProperty = DependencyProperty.RegisterAttached(
        "TitleFontFamily", typeof(FontFamily), typeof(GameCase),
        new FrameworkPropertyMetadata(GameTitleFont.Resolve(null, GameTitleFont.ShelfDefault), FrameworkPropertyMetadataOptions.Inherits));
    public static FontFamily GetTitleFontFamily(DependencyObject element) => (FontFamily)element.GetValue(TitleFontFamilyProperty);
    public static void SetTitleFontFamily(DependencyObject element, FontFamily value) => element.SetValue(TitleFontFamilyProperty, value);

    /// <summary>Title size relative to 100%; set and inherited like the title font.</summary>
    public static readonly DependencyProperty TitleScaleProperty = DependencyProperty.RegisterAttached(
        "TitleScale", typeof(double), typeof(GameCase),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.Inherits,
            (sender, _) => (sender as GameCase)?.UpdateTitleSize()));
    public static double GetTitleScale(DependencyObject element) => (double)element.GetValue(TitleScaleProperty);
    public static void SetTitleScale(DependencyObject element, double value) => element.SetValue(TitleScaleProperty, value);

    private TextBlock? _coverTitle, _spineTitle;
    private FrameworkElement? _coverFace;
    private FrameworkElement? _spineFace;
    private ContentPresenter? _itemContainer;
    private bool _expanded;
    private int _appliedLayer;
    private int _animationVersion;
    private Border? _launchRing, _launchPanel, _launchSweep;
    private FrameworkElement? _launchTrack;
    private System.Windows.Shapes.Path? _launchSpinner;
    private TextBlock? _launchText, _launchIcon;

    public GameCase()
    {
        // Local values, so theme and implicit styles cannot change the case.
        Cursor = Cursors.Hand;
        Padding = new Thickness(0);
        BorderThickness = new Thickness(0);
        VerticalAlignment = VerticalAlignment.Bottom;
        Background = Brushes.Transparent;
        FocusVisualStyle = null;
        Style = null;
        SetBinding(AutomationProperties.NameProperty, new Binding("Title"));
        SetBinding(AutomationProperties.AutomationIdProperty, new Binding("Game.Id"));
        SetBinding(AutomationProperties.HelpTextProperty, new Binding("InvocationHelp"));
        Template = SharedTemplate;
        Margin = new Thickness(0, 0, ShelfMetrics.Gap, 0);
        Height = ShelfMetrics.CaseHeight;
        UpdateGeometry();
        IsVisibleChanged += (_, _) => UpdateLaunchVisual();
        Unloaded += (_, _) => StopLaunchAnimation();
    }

    public CaseLaunchState LaunchState
    {
        get => (CaseLaunchState)GetValue(LaunchStateProperty);
        set => SetValue(LaunchStateProperty, value);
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

#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
    protected override Size MeasureOverride(Size availableSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.MeasureOverride(availableSize); }
        finally { AnimationLayoutDiagnostics.RecordCaseMeasure(startedAt); }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.ArrangeOverride(finalSize); }
        finally { AnimationLayoutDiagnostics.RecordCaseArrange(startedAt); }
    }
#endif

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _coverFace = GetTemplateChild("CoverFace") as FrameworkElement;
        _spineFace = GetTemplateChild("SpineFace") as FrameworkElement;
        _coverTitle = GetTemplateChild("CoverTitle") as TextBlock;
        _spineTitle = GetTemplateChild("SpineTitle") as TextBlock;
        UpdateTitleSize();
        StopLaunchAnimation();
        _launchRing = GetTemplateChild("LaunchRing") as Border;
        _launchPanel = GetTemplateChild("LaunchPanel") as Border;
        _launchSweep = GetTemplateChild("LaunchSweep") as Border;
        _launchTrack = GetTemplateChild("LaunchTrack") as FrameworkElement;
        _launchSpinner = GetTemplateChild("LaunchSpinner") as System.Windows.Shapes.Path;
        _launchText = GetTemplateChild("LaunchText") as TextBlock;
        _launchIcon = GetTemplateChild("LaunchIcon") as TextBlock;
        // Template Freezables can be shared/frozen; each animated face needs its own transforms.
        if (_launchSpinner is not null) _launchSpinner.RenderTransform = new RotateTransform();
        if (_launchSweep is not null) _launchSweep.RenderTransform = new TranslateTransform();
        UpdateGeometry();
        UpdateLaunchVisual();
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);

        // ItemsControl layers the ContentPresenter, so cache it instead of walking the visual tree per frame.
        if (oldParent is ContentPresenter oldContainer && Panel.GetZIndex(oldContainer) != 0)
            Panel.SetZIndex(oldContainer, 0);

        _itemContainer = VisualTreeHelper.GetParent(this) as ContentPresenter;
        if (_itemContainer is not null && Panel.GetZIndex(_itemContainer) != _appliedLayer)
            Panel.SetZIndex(_itemContainer, _appliedLayer);
    }

    private void UpdateTitleSize()
    {
        var scale = GetTitleScale(this);
        if (_coverTitle is not null) _coverTitle.FontSize = GameTitleFont.ShelfCoverSize * scale;
        if (_spineTitle is not null) _spineTitle.FontSize = GameTitleFont.ShelfSpineSize * scale;
    }

    private void StopLaunchAnimation()
    {
        _launchRing?.BeginAnimation(OpacityProperty, null);
        _launchPanel?.BeginAnimation(OpacityProperty, null);
        if (_launchSpinner?.RenderTransform is RotateTransform { IsFrozen: false } spin) spin.BeginAnimation(RotateTransform.AngleProperty, null);
        if (_launchSweep?.RenderTransform is TranslateTransform { IsFrozen: false } sweep) sweep.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private void UpdateLaunchVisual()
    {
        StopLaunchAnimation();
        if (_launchRing is null || _launchPanel is null || _launchText is null || _launchIcon is null
            || _launchSpinner is null || _launchSweep is null || _launchTrack is null) return;
        var status = LaunchState switch
        {
            CaseLaunchState.Launching => "Launching…",
            CaseLaunchState.Requested => "Launch requested",
            CaseLaunchState.Failed => "Launch failed",
            CaseLaunchState.Demo => "Demo only",
            CaseLaunchState.Cancelled => "Launch cancelled",
            CaseLaunchState.Suppressed => "Already requested",
            _ => string.Empty
        };
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, status);
        var visible = LaunchState != CaseLaunchState.None && IsVisible;
        _launchRing.Visibility = _launchPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        var pending = LaunchState == CaseLaunchState.Launching;
        var accent = LaunchState switch
        {
            CaseLaunchState.Launching => LaunchingBrush,
            CaseLaunchState.Requested => RequestedBrush,
            CaseLaunchState.Failed => FailedBrush,
            CaseLaunchState.Suppressed => SuppressedBrush,
            _ => DefaultAccentBrush
        };
        _launchRing.BorderBrush = _launchSpinner.Stroke = _launchIcon.Foreground = _launchSweep.Background = accent;
        _launchText.Text = status;
        _launchIcon.Text = LaunchState == CaseLaunchState.Requested ? "✓" : LaunchState == CaseLaunchState.Failed ? "×" : "•";
        _launchIcon.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
        _launchSpinner.Visibility = _launchTrack.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        if (!SystemParameters.ClientAreaAnimation) return;
        _launchPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        _launchRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(700))
        { AutoReverse = true, RepeatBehavior = pending ? RepeatBehavior.Forever : new RepeatBehavior(1) });
        if (!pending) return;
        ((RotateTransform)_launchSpinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
        ((TranslateTransform)_launchSweep.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-64, ShelfMetrics.CoverWidth, TimeSpan.FromMilliseconds(1100))
            { RepeatBehavior = RepeatBehavior.Forever });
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
            EasingFunction = EaseOut,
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
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        AnimationLayoutDiagnostics.RecordCaseGeometryUpdate();
#endif
        var progress = Math.Clamp(Expansion, 0, 1);
        Width = ShelfMetrics.SpineWidth + (ShelfMetrics.CoverWidth - ShelfMetrics.SpineWidth) * progress;
        if (_coverFace is not null)
        {
            _coverFace.Opacity = progress;
            _coverFace.Visibility = progress > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_spineFace is not null)
        {
            _spineFace.Opacity = 1 - progress;
            _spineFace.Visibility = progress < 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        var layer = progress > 0 ? 1 : 0;
        if (_appliedLayer == layer) return;

        _appliedLayer = layer;
        Panel.SetZIndex(this, layer);
        if (_itemContainer is not null && Panel.GetZIndex(_itemContainer) != layer)
            Panel.SetZIndex(_itemContainer, layer);
    }
}
