using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GameShelf.App.Details;

/// <summary>The light itself: the game ignites, the beam rises out of it, and dust drifts up while it stays on.</summary>
internal sealed class SpotlightBeam : Grid
{
    internal static readonly TimeSpan Ignite = TimeSpan.FromMilliseconds(150);
    internal static readonly TimeSpan Rise = TimeSpan.FromMilliseconds(650);
    private readonly TranslateTransform _follow = new();
    private readonly Color _color;
    private readonly SpotlightDust _dust;
    private readonly Image _shade = Picture(), _glow = Picture(), _even = Picture(), _evenRays = Picture(), _oddRays = Picture();
    // A canvas, so that the lines are neither stretched nor aligned.
    private readonly Canvas _rim = new();
    private readonly Grid _beam;
    private readonly ScaleTransform _spread = new(1, 1);

    /// <param name="layout">The one <paramref name="pictures"/> were drawn for.</param>
    internal SpotlightBeam(SpotlightLayout layout, Color color, Geometry? outline, SpotlightPictures pictures)
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _color = color;
        _dust = new(layout, color);
        _beam = new() { RenderTransform = _spread, Children = { _even, _evenRays, _oddRays } };
        Drawn = Traced = layout;
        Show(layout, outline, pictures);
        Children.Add(_shade);
        Children.Add(new Grid { RenderTransform = _follow, Children = { _beam, _glow } });
        Children.Add(_rim); // Placed exactly by Trace, so it does not follow.
        Children.Add(new Grid { RenderTransform = _follow, Children = { _dust } });
    }

    /// <summary>The layout the soft pictures belong to.</summary>
    internal SpotlightLayout Drawn { get; private set; }
    /// <summary>The layout the lines around the game belong to; ahead of <see cref="Drawn"/> while the game moves.</summary>
    internal SpotlightLayout Traced { get; private set; }

    /// <summary>Takes new pictures without interrupting the opening or the dust.</summary>
    internal void Show(SpotlightLayout layout, Geometry? outline, SpotlightPictures pictures)
    {
        Drawn = layout;
        _shade.Source = pictures.Shade;
        _glow.Source = pictures.Glow;
        _even.Source = pictures.Beam;
        _evenRays.Source = pictures.EvenRays;
        _oddRays.Source = pictures.OddRays;
        _spread.CenterX = layout.Cover.Left + layout.Cover.Width / 2;
        _spread.CenterY = layout.Cover.Top;
        _dust.Layout = layout;
        Trace(layout, outline);
    }

    /// <summary>
    /// Puts the lines exactly on a game that is still moving or growing. The soft pictures only move along; they are
    /// too slow to draw for every frame.
    /// </summary>
    internal void Trace(SpotlightLayout layout, Geometry? outline)
    {
        Traced = layout;
        var (now, drawn) = (layout.Cover, Drawn.Cover);
        (_follow.X, _follow.Y) = ((now.Left + now.Right - drawn.Left - drawn.Right) / 2, now.Top - drawn.Top);
        _rim.Children.Clear();
        _rim.Children.Add(new Path
        {
            Data = outline ?? new RectangleGeometry(new Rect(now.Size), 2, 2), Stroke = Solid(Color.FromArgb(90, _color.R, _color.G, _color.B)),
            StrokeThickness = 1, RenderTransform = new TranslateTransform(now.Left, now.Top)
        });
        _rim.Children.Add(UpperEdge(layout, Color.FromArgb(70, _color.R, _color.G, _color.B), 3.5));
        _rim.Children.Add(UpperEdge(layout, Mix(_color, 0.55), 1.2));
    }

    /// <summary>A thin line of light along the game's upper edge, fading out towards its corners.</summary>
    private static Path UpperEdge(SpotlightLayout layout, Color color, double thickness)
    {
        var (cover, clear) = (layout.Cover, Color.FromArgb(0, color.R, color.G, color.B));
        var points = Enumerable.Range(0, 97).Select(i => cover.Left + cover.Width * i / 96).Select(x => new Point(x, layout.TopAt(x))).ToArray();
        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(points[0], isFilled: false, isClosed: false);
            context.PolyLineTo(points[1..], isStroked: true, isSmoothJoin: true);
        }
        line.Freeze();
        var brush = new LinearGradientBrush([new(clear, 0), new(color, 0.22), new(color, 0.78), new(clear, 1)], new Point(cover.Left, 0), new Point(cover.Right, 0))
        { MappingMode = BrushMappingMode.Absolute };
        brush.Freeze();
        return new() { Data = line, Stroke = brush, StrokeThickness = thickness };
    }

    internal static Color Mix(Color color, double white) => Color.FromRgb((byte)(color.R + (255 - color.R) * white),
        (byte)(color.G + (255 - color.G) * white), (byte)(color.B + (255 - color.B) * white));

    internal static Brush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal bool IsMoving => _dust.IsMoving;

    internal void Start(bool motion)
    {
        if (!motion) return; // Everything is already in its final, lit state.
        foreach (var part in new UIElement[] { _shade, _glow, _rim }) Fade(part, Ignite, TimeSpan.Zero);
        Fade(_beam, Rise, Ignite / 2);
        Fade(_dust, Rise, Ignite);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _spread.BeginAnimation(ScaleTransform.ScaleYProperty, From(0.05, Rise, Ignite / 2, ease));
        _spread.BeginAnimation(ScaleTransform.ScaleXProperty, From(0.75, Rise, Ignite / 2, ease));
        Shimmer(_evenRays, 0.55, 2.3);
        Shimmer(_oddRays, 0.6, 3.1);
        _dust.Start();
    }

    internal void Stop()
    {
        _dust.Stop();
        _evenRays.BeginAnimation(OpacityProperty, null);
        _oddRays.BeginAnimation(OpacityProperty, null);
    }

    private static void Fade(UIElement element, TimeSpan duration, TimeSpan delay) =>
        element.BeginAnimation(OpacityProperty, From(0, duration, delay, null));

    private static DoubleAnimationUsingKeyFrames From(double start, TimeSpan duration, TimeSpan delay, IEasingFunction? ease) => new()
    {
        KeyFrames =
        {
            new DiscreteDoubleKeyFrame(start, KeyTime.FromTimeSpan(TimeSpan.Zero)),
            new DiscreteDoubleKeyFrame(start, KeyTime.FromTimeSpan(delay)),
            new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + duration), ease)
        }
    };

    private static void Shimmer(UIElement element, double low, double seconds)
    {
        var animation = new DoubleAnimation(1, low, TimeSpan.FromSeconds(seconds))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(animation, 30);
        element.BeginAnimation(OpacityProperty, animation);
    }

    private static Image Picture()
    {
        var image = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
        return image;
    }
}

/// <summary>Sparks and soft motes rising through the beam at about 30 fps.</summary>
internal sealed class SpotlightDust : FrameworkElement
{
    private const int Count = 38;
    private readonly Brush _spark, _mote;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly System.Diagnostics.Stopwatch _clock = new();

    internal SpotlightDust(SpotlightLayout layout, Color color)
    {
        Layout = layout;
        _spark = SpotlightBeam.Solid(SpotlightBeam.Mix(color, 0.6));
        _mote = SpotlightBeam.Solid(SpotlightLight.Muted(color));
        _timer.Tick += (_, _) => InvalidateVisual();
        Unloaded += (_, _) => Stop();
    }

    internal SpotlightLayout Layout { get; set; }
    internal bool IsMoving => _timer.IsEnabled;
    internal void Start() { _clock.Start(); _timer.Start(); }
    internal void Stop() { _clock.Stop(); _timer.Stop(); }

    protected override void OnRender(DrawingContext context)
    {
        var time = _clock.Elapsed.TotalSeconds;
        var cover = Layout.Cover;
        for (var i = 0; i < Count; i++)
        {
            var mote = i % 3 == 0;
            var height = (Noise(i + 200) + time * (0.018 + 0.03 * Noise(i + 300))) % 1;
            var half = cover.Width / 2 + (Layout.BeamHalfWidth - cover.Width / 2) * height;
            var x = cover.Left + cover.Width / 2 + (Noise(i + 100) * 2 - 1) * half * 0.9 + Math.Sin(time / 1.5 + i) * 4;
            var y = cover.Top + (Layout.BeamTop - cover.Top) * height;
            var radius = mote ? 4 + 6 * Noise(i) : 0.9 + 0.8 * Noise(i);
            context.PushOpacity(Math.Sin(Math.PI * height) * (mote ? 0.17 : 0.9));
            context.DrawEllipse(mote ? _mote : _spark, null, new Point(x, y), radius, radius);
            context.Pop();
        }
    }

    /// <summary>Fixed pseudo-random values, so every opening looks the same.</summary>
    private static double Noise(int seed)
    {
        var value = Math.Sin(seed * 91.7) * 43758.5;
        return value - Math.Floor(value);
    }
}
