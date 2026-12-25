using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Settings;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class DockView
{
    private (DockLaunchAnimationSpec Launch, DockVisibilityAnimationSpec Visibility, DockIdleAnimationKind Idle, Presentation.LiquidDock.LiquidDockHoverStyle Hover)? _settingsDraftBaseline;
    private Action? _activePlaybackCleanup;

    /// <summary>True while a Settings preview is playing; it always ends with the Dock visible.</summary>
    internal bool IsAnimationPreviewPlaying => _activePlaybackCleanup is not null;

    /// <summary>
    /// Raised when <see cref="IdleAnimation"/> may have changed, so the desktop host can start or stop
    /// watching for the Dock being hidden. Applying live settings ends in CommitAnimationPreviewBaseline.
    /// </summary>
    internal event EventHandler? IdleAnimationApplied;

    private void RaiseIdleAnimationApplied() => IdleAnimationApplied?.Invoke(this, EventArgs.Empty);

    internal void CommitAnimationPreviewBaseline()
    {
        _settingsDraftBaseline = null;
        RaiseIdleAnimationApplied();
    }

    internal void CancelAnimationPreview()
    {
        StopActivePreviewPlayback();
        if (_settingsDraftBaseline is { } baseline)
        {
            _settingsDraftBaseline = null;
            LaunchAnimation = baseline.Launch;
            VisibilityAnimation = baseline.Visibility;
            IdleAnimation = baseline.Idle;
            HoverStyle = baseline.Hover;
            RaiseIdleAnimationApplied();
        }
    }

    private void StopActivePreviewPlayback()
    {
        var cleanup = _activePlaybackCleanup;
        _activePlaybackCleanup = null;
        cleanup?.Invoke();
    }

    private void CapturePreviewBaselineIfNeeded()
    {
        _settingsDraftBaseline ??= (LaunchAnimation, VisibilityAnimation, IdleAnimation, HoverStyle);
    }

    internal string PreviewIdleAnimation(UserSettings draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!_loaded || _suspended || !IsVisible)
            return "The Dock must be visible and unpaused to preview idle animations.";
        CapturePreviewBaselineIfNeeded();
        IdleAnimation = draft.DockIdleAnimation;
        RaiseIdleAnimationApplied(); // The host may pause it at once, which the message below reports.
        if (draft.DockIdleAnimation == DockIdleAnimationKind.None)
            return "Idle animation paused on the running Dock.";
        var name = DockIdleAnimationSettingsHelper.DisplayName(IdleAnimation);
        if (_reducedMotion)
            return $"{name} is paused because Windows animations are off.";
        if (_highContrast)
            return $"{name} is paused while Windows High Contrast is on.";
        if (_games.Count == 0 || _windowCount == 0)
            return $"Add or show a game to see {name}.";
        if (IdleAnimation == DockIdleAnimationKind.Ripples && _idleRippleTimer?.IsEnabled == true)
        {
            ResetIdleVisualState();
            ApplyLiquidAnimationFrame();
        }
        if (_idleMotionPaused)
            return $"{name} plays when the Dock is visible.";
        return ShouldAnimateIdle
            ? $"Previewing {name} on the running Dock."
            : $"{name} starts when the Dock finishes its current animation.";
    }

    internal string PreviewAnimation(UserSettings draft, DockVisibilityDirection? direction)
    {
        ArgumentNullException.ThrowIfNull(draft);
        StopActivePreviewPlayback();
        if (!_loaded || _suspended || !IsVisible)
            return "The Dock must be visible and unpaused to preview an animation.";
        if (_auroraScene.IsInputBlocked && direction is not null)
            CompleteVisibilityToVisible();
        var launch = DockLaunchAnimationSpec.From(draft);
        var visibility = DockVisibilityAnimationSpec.From(draft);
        if (direction is null && (_reducedMotion || launch.IsNone)
            || direction is not null && visibility.RespectReducedMotion && !SystemParameters.ClientAreaAnimation)
            return "No animation played: check None and Windows reduced motion.";
        if (direction is { } selected && (selected == DockVisibilityDirection.Appear
                ? visibility.AppearanceKind : visibility.ResolvedDisappearanceKind) == DockVisibilityAnimationKind.None)
            return "The selected visibility animation is None.";

        CapturePreviewBaselineIfNeeded();
        var safetyTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        { Interval = TimeSpan.FromSeconds(10) };
        DispatcherTimer? revealTimer = null;
        string? key = null;
        Action<DockVisibilityDirection, DockVisibilityAnimationCompletion>? completed = null;
        Action<string, DockLaunchAnimationKind>? launchCompleted = null;
        var cleaning = false;
        _activePlaybackCleanup = () =>
        {
            if (cleaning) return;
            cleaning = true;
            safetyTimer.Stop();
            revealTimer?.Stop();
            if (completed is not null) _visibilityController.Completed -= completed;
            if (launchCompleted is not null) _launchAnimationHost.SessionCompleted -= launchCompleted;
            if (key is not null) _launchAnimationHost.Cancel(key);
            if (direction is not null) CompleteVisibilityToVisible();
        };
        safetyTimer.Tick += (_, _) => StopActivePreviewPlayback();
        try
        {
            LaunchAnimation = launch; // Shared Aurora palette is supplied by the live scene.
            IdleAnimation = draft.DockIdleAnimation;
            RaiseIdleAnimationApplied();
            if (direction is { } requested)
            {
                if (requested == DockVisibilityDirection.Appear)
                {
                    completed = (dir, completion) =>
                    {
                        if (dir == DockVisibilityDirection.Appear && completion == DockVisibilityAnimationCompletion.Finished)
                            StopActivePreviewPlayback();
                    };
                    _visibilityController.Completed += completed;
                    VisibilityAnimation = visibility;
                    PrepareForShow(visibility);
                    RequestShowDock(visibility);
                }
                else
                {
                    completed = (dir, completion) =>
                    {
                        if (dir == DockVisibilityDirection.Disappear && completion == DockVisibilityAnimationCompletion.Finished)
                        {
                            // Hold cleanly in the hidden state so the user sees the full exit,
                            // then smoothly reappear instead of popping back instantly.
                            revealTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
                            { Interval = TimeSpan.FromMilliseconds(400) };
                            revealTimer.Tick += (_, _) =>
                            {
                                revealTimer?.Stop();
                                if (visibility.AppearanceKind == DockVisibilityAnimationKind.None)
                                    StopActivePreviewPlayback();
                                else
                                    RequestShowDock(visibility);
                            };
                            revealTimer.Start();
                        }
                        else if (dir == DockVisibilityDirection.Appear && completion == DockVisibilityAnimationCompletion.Finished)
                        {
                            StopActivePreviewPlayback();
                        }
                    };
                    _visibilityController.Completed += completed;
                    VisibilityAnimation = visibility;
                    CompleteVisibilityToVisible();
                    RequestHideDock(visibility, deferWhileLaunchActive: false);
                }
            }
            else
            {
                CompleteVisibilityToVisible();
                key = PickCenterVisibleGameKey();
                if (key is null)
                {
                    StopActivePreviewPlayback();
                    return "Add a visible game to the Dock before previewing a launch animation.";
                }
                launchCompleted = (id, _) => { if (id == key) StopActivePreviewPlayback(); };
                _launchAnimationHost.SessionCompleted += launchCompleted;
                if (!_launchAnimationHost.PlayPreview(key, launch))
                {
                    StopActivePreviewPlayback();
                    return "The selected launch animation could not start.";
                }
                ApplyLiquidAnimationFrame();
                StartLiquidFrames();
            }
            if (_activePlaybackCleanup is not null) safetyTimer.Start();
            return "Playing on the running Dock. No game launched or settings saved.";
        }
        catch
        {
            StopActivePreviewPlayback();
            throw;
        }
    }

    private string? PickCenterVisibleGameKey()
    {
        if (_renderSnapshot is { Items.Count: > 0 } snap)
        {
            var mid = snap.Items.Count / 2;
            for (var offset = 0; offset < snap.Items.Count; offset++)
            {
                var right = mid + offset;
                if (right < snap.Items.Count && _launchEnvironments.ContainsKey(snap.Items[right].Id))
                    return snap.Items[right].Id;
                var left = mid - offset;
                if (offset > 0 && left >= 0 && _launchEnvironments.ContainsKey(snap.Items[left].Id))
                    return snap.Items[left].Id;
            }
        }
        return _launchEnvironments.Keys.FirstOrDefault();
    }
}
