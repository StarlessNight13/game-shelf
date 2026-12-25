using System.Windows.Threading;
using GameShelf.App.Presentation.LiquidDock;
using GameShelf.App.Settings;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class DockView
{
    private const int HoverPreviewCovers = 4;
    private const double HoverPreviewStepSeconds = 0.75;

    private LiquidDockHoverStyle _hoverStyle = LiquidDockHoverStyle.Default;

    /// <summary>How covers and the surface react to hover and keyboard focus.</summary>
    internal LiquidDockHoverStyle HoverStyle
    {
        get => _hoverStyle;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_hoverStyle == value) return;
            _hoverStyle = value;
            _simulation.HoverStyle = value;
            if (_liquidInitialized) RetargetLiquidMotion();
        }
    }

    /// <summary>
    /// Applies the draft's hover animation to the running Dock until Settings saves or cancels.
    /// With <paramref name="play"/>, also opens a few covers in turn; the mouse is never moved.
    /// </summary>
    internal string PreviewHoverAnimation(UserSettings draft, bool play)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!_loaded || _suspended || !IsVisible)
            return "The Dock must be visible and unpaused to preview hover animations.";
        if (play) StopActivePreviewPlayback();
        CapturePreviewBaselineIfNeeded();
        HoverStyle = LiquidDockHoverStyle.From(draft);
        var name = DockHoverAnimationSettingsHelper.DisplayName(HoverStyle.Kind);
        if (!play) return $"{name} applied to the running Dock. Save to keep it.";
        if (_games.Count == 0 || _windowCount == 0) return $"Add or show a game to see {name}.";
        if (_heldId is not null || _actions?.IsOpen == true || _launchAnimationHost.IsAnyActive || VisibilityBlocksInput || AuroraBlocksInput)
            return $"{name} applied. Close the open game or wait for the current animation, then preview again.";
        PlayHoverTour();
        return _reducedMotion
            ? $"{name} applied. Covers open instantly because Windows animations are off."
            : $"Previewing {name} on the running Dock.";
    }

    private void PlayHoverTour()
    {
        var count = Math.Min(HoverPreviewCovers, _games.Count);
        var center = _scrollOffset + _metrics.StageWidth * 0.5 - _flankWidth;
        var middle = _maxScroll > 0.5 ? (int)(center / Math.Max(0.001, _columnWidth)) : _games.Count / 2;
        var next = Math.Clamp(middle - count / 2, 0, _games.Count - count);
        var end = next + count;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        { Interval = TimeSpan.FromSeconds(HoverPreviewStepSeconds / _hoverStyle.Speed) };
        var started = false;
        _activePlaybackCleanup = () =>
        {
            timer.Stop();
            // The user's own pointer or keyboard already owns the Dock once it is used.
            if (_pointerActive || _heldId is not null) return;
            var focused = _keyboardMode && _focusId is not null && _gameIndexes.TryGetValue(_focusId, out var index)
                ? LiquidLocalFromGlobal(index) : -1;
            if (focused >= 0) _simulation.SetFocus(focused);
            else _simulation.ClearFocus();
            RetargetLiquidMotion();
        };
        timer.Tick += (_, _) => Advance();
        _keyboardMode = false;
        _pointer = null;
        _pointerActive = false;
        _hoverId = null;
        Advance();
        timer.Start();

        void Advance()
        {
            var local = next < end ? LiquidLocalFromGlobal(next) : -1;
            if (local < 0 || started && (_pointerActive || _keyboardMode || _heldId is not null))
            {
                StopActivePreviewPlayback();
                return;
            }
            started = true;
            next++;
            _simulation.SetFocus(local);
            RetargetLiquidMotion();
        }
    }
}
