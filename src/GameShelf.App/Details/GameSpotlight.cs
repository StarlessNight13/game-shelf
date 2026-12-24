using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GameShelf.App.Hosting;

namespace GameShelf.App.Details;

/// <summary>
/// One lit game: holds it enlarged in its layout, shows the light behind a details panel above it, and removes
/// both again. It closes by itself when the panel loses activation or the game leaves the screen.
/// </summary>
internal sealed class GameSpotlight
{
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(220);
    /// <summary>A cover may still be growing when clicked; the light waits this long at most.</summary>
    private static readonly TimeSpan SettleLimit = TimeSpan.FromMilliseconds(420);
    private readonly IGameDetailsSource _source;
    private readonly Func<IReadOnlyList<DesktopMonitor>> _monitors;
    private readonly bool _motion, _highContrast;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly System.Diagnostics.Stopwatch _opening = new();
    private SpotlightWindow? _light, _window;
    private SpotlightBeam? _beam;
    private Rect _bounds;
    private double _scale = 1;
    private bool _lit, _closed;
    /// <summary>The light last asked for; it is on screen unless <see cref="_drawing"/>.</summary>
    private SpotlightLayout? _asked;
    private bool _drawing;

    internal GameSpotlight(IGameDetailsSource source, string gameId, Func<IReadOnlyList<DesktopMonitor>> monitors, bool motion, bool highContrast)
    {
        (_source, GameId, _monitors, _motion, _highContrast) = (source, gameId, monitors, motion, highContrast);
        Light = SpotlightLight.FromCover(SpotlightLight.Sample(source.GetLitGame(gameId)?.Artwork));
        Panel = new(Light, highContrast);
        Panel.CloseRequested += (_, _) => Close();
        Panel.SizeRequested += (_, _) => Rearrange();
        _timer.Tick += (_, _) => Track();
    }

    internal string GameId { get; }
    internal Color Light { get; }
    internal GameDetailsPanel Panel { get; }
    /// <summary>True when the user went to another window, rather than closing the panel.</summary>
    internal bool ClosedByDeactivation { get; private set; }
    /// <summary>Raised once, when closing starts; the windows may still be fading.</summary>
    internal event EventHandler? Closed;

    internal void Begin()
    {
        if (_closed) return;
        if (_source.GetLitGame(GameId) is not { } game) { Close(animate: false); return; }
        _source.HoldGame(GameId);
        _bounds = game.Bounds;
        // Shown at once but empty, while this process may still take the foreground.
        if (!_highContrast) _light = new("Game Shelf light", clickThrough: true);
        _window = new("Game details", clickThrough: false) { Content = Panel };
        Panel.Opacity = 0;
        var layout = Arrange();
        if (_light is not null)
        {
            _light.Place(layout.Window, _scale);
            _light.Show();
            _window.Owner = _light; // Keeps the light directly behind the panel.
        }
        _window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        _window.Deactivated += (_, _) =>
        {
            if (_closed) return;
            ClosedByDeactivation = true;
            Close();
        };
        _window.Closed += (_, _) => { _window = null; Close(animate: false); };
        _window.Show();
        _window.Activate();
        if (_closed) return;
        Panel.Focus(); // Not a button: the Enter that opened the details may still be held down.
        _opening.Start();
        _timer.Start();
    }

    private SpotlightLayout Arrange()
    {
        var monitors = _monitors();
        var monitor = monitors.OrderByDescending(item =>
        {
            var shared = Rect.Intersect(item.Bounds, _bounds);
            return shared.IsEmpty ? 0 : shared.Width * shared.Height;
        }).FirstOrDefault() ?? new DesktopMonitor("", _bounds, _bounds, true);
        _scale = DesktopNative.GetDpiScaleForPhysicalRect(monitor.Bounds) ?? 1;
        var layout = SpotlightLayout.Calculate(_bounds, monitor.Bounds, monitor.WorkArea, _scale, Panel.MeasureContent());
        Panel.Height = layout.Panel.Height / _scale;
        _window?.Place(layout.Panel, _scale);
        return layout;
    }

    /// <summary>The panel's content changed size, for example when a logo arrived.</summary>
    internal void Rearrange()
    {
        if (_closed || !_lit) return;
        ShowLight(Arrange());
    }

    private void Track()
    {
        if (_source.GetLitGame(GameId) is not { } game) { Close(); return; }
        var moved = Math.Max(Math.Max(Math.Abs(game.Bounds.Left - _bounds.Left), Math.Abs(game.Bounds.Right - _bounds.Right)),
            Math.Abs(game.Bounds.Top - _bounds.Top)) / _scale;
        if (!_lit)
        {
            _bounds = game.Bounds;
            if (moved >= 1 && _opening.Elapsed < SettleLimit) return;
            _lit = true;
            _timer.Interval = TimeSpan.FromMilliseconds(100);
            ShowLight(Arrange());
            if (_light is null) Reveal();
            return;
        }
        if (_drawing) return; // The light on screen still belongs to the previous position.
        if (moved > 24)
        {
            _bounds = game.Bounds;
            ShowLight(Arrange());
        }
        else _beam?.Follow(new Vector((game.Bounds.Left + game.Bounds.Right - _bounds.Left - _bounds.Right) / 2 / _scale,
            (game.Bounds.Top - _bounds.Top) / _scale));
    }

    /// <summary>Draws the light in the background, then shows it; the first one also reveals the panel.</summary>
    private async void ShowLight(SpotlightLayout layout)
    {
        if (_light is null) return;
        var outline = _source.GetLitGame(GameId)?.Outline;
        layout = layout.Along(outline);
        if (_asked?.HasSameLight(layout) == true) return;
        _asked = layout;
        _drawing = true;
        var pictures = await Task.Run(() => SpotlightPictures.Draw(layout, Light));
        if (_closed || _light is null || !ReferenceEquals(_asked, layout)) return;
        _drawing = false;
        var running = _beam is not null;
        _beam?.Stop();
        // Moved only now, or the old light would be stretched over the new place.
        _light.Place(layout.Window, _scale);
        _light.Content = _beam = new(layout, Light, outline, pictures);
        // Replacing a burning light must not ignite it again.
        if (running) { if (_motion) _beam.Resume(); return; }
        _beam.Start(_motion);
        Reveal();
    }

    private void Reveal()
    {
        Panel.Opacity = 1;
        if (!_motion) return;
        var shift = new TranslateTransform();
        Panel.RenderTransform = shift;
        var delay = _light is null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(340);
        Panel.BeginAnimation(UIElement.OpacityProperty, Late(0, 1, delay, TimeSpan.FromMilliseconds(420)));
        shift.BeginAnimation(TranslateTransform.YProperty, Late(34, 0, delay, TimeSpan.FromMilliseconds(560)));

        static DoubleAnimationUsingKeyFrames Late(double from, double to, TimeSpan delay, TimeSpan duration) => new()
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(delay)),
                new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(delay + duration), new CubicEase { EasingMode = EasingMode.EaseOut })
            }
        };
    }

    internal void Close(bool animate = true)
    {
        if (_closed)
        {
            if (!animate) Release();
            return;
        }
        _closed = true;
        _timer.Stop();
        _source.HoldGame(null);
        Closed?.Invoke(this, EventArgs.Empty);
        if (!animate || !_motion || !_lit || _window is null) { Release(); return; }
        Panel.IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, FadeOut);
        fade.Completed += (_, _) => Release();
        _light?.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, FadeOut));
        _window.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Release()
    {
        _beam?.Stop();
        var (window, light) = (_window, _light);
        _window = _light = null;
        window?.Close();
        light?.Close();
    }
}
