using System.Windows;
using System.Windows.Threading;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

public sealed partial class DockView
{
    private Action? _animationPreviewCleanup;

    internal void CancelAnimationPreview()
    {
        var cleanup = _animationPreviewCleanup;
        _animationPreviewCleanup = null;
        cleanup?.Invoke();
    }

    internal string PreviewAnimation(UserSettings draft, DockVisibilityDirection? direction)
    {
        CancelAnimationPreview();
        if (!_loaded || _suspended || !IsVisible || IsLaunchPresentationActive || IsVisibilityAnimating)
            return "The Dock must be visible, unpaused and idle to preview an animation.";
        var launch = DockLaunchAnimationSpec.From(draft);
        var visibility = DockVisibilityAnimationSpec.From(draft);
        if (direction is null && (_reducedMotion || launch.IsNone)
            || direction is not null && visibility.RespectReducedMotion && !SystemParameters.ClientAreaAnimation)
            return "No animation played: check None and Windows reduced motion.";
        if (direction is { } selected && (selected == DockVisibilityDirection.Appear
                ? visibility.AppearanceKind : visibility.ResolvedDisappearanceKind) == DockVisibilityAnimationKind.None)
            return "The selected visibility animation is None.";
        var oldLaunch = LaunchAnimation;
        var oldVisibility = VisibilityAnimation;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        { Interval = TimeSpan.FromSeconds(10) };
        string? key = null;
        Action<DockVisibilityDirection, DockVisibilityAnimationCompletion>? completed = null;
        Action<string, DockLaunchAnimationKind>? launchCompleted = null;
        _animationPreviewCleanup = () =>
        {
            timer.Stop();
            if (completed is not null) _visibilityController.Completed -= completed;
            if (launchCompleted is not null) _launchAnimationHost.SessionCompleted -= launchCompleted;
            if (key is not null) _launchAnimationHost.Cancel(key);
            if (direction is not null) CompleteVisibilityToVisible();
            LaunchAnimation = oldLaunch;
            VisibilityAnimation = oldVisibility;
        };
        timer.Tick += (_, _) => CancelAnimationPreview();
        try
        {
            LaunchAnimation = launch; // Shared Aurora palette is supplied by the live scene.
            if (direction is { } requested)
            {
                completed = (_, _) => CancelAnimationPreview();
                _visibilityController.Completed += completed;
                VisibilityAnimation = visibility;
                if (requested == DockVisibilityDirection.Appear)
                {
                    PrepareForShow(visibility);
                    RequestShowDock(visibility);
                }
                else RequestHideDock(visibility);
            }
            else
            {
                key = _launchEnvironments.Keys.FirstOrDefault();
                if (key is null)
                {
                    CancelAnimationPreview();
                    return "Add a visible game to the Dock before previewing a launch animation.";
                }
                launchCompleted = (id, _) => { if (id == key) CancelAnimationPreview(); };
                _launchAnimationHost.SessionCompleted += launchCompleted;
                if (!_launchAnimationHost.PlayPreview(key, launch))
                {
                    CancelAnimationPreview();
                    return "The selected launch animation could not start.";
                }
            }
            if (_animationPreviewCleanup is not null) timer.Start();
            return "Playing on the running Dock. No game launched or settings saved.";
        }
        catch
        {
            CancelAnimationPreview();
            throw;
        }
    }
}
