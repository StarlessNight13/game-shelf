using System.ComponentModel;
using System.Windows;
using GameShelf.App.Controls;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.AmbientLighting;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

/// <summary>
/// Opt-in Dynamic Ambient Lighting wiring for Shelf mode. The glow follows the Shelf's existing
/// pointer/keyboard-focus activation (<see cref="Activate"/>), samples only the locally
/// displayed front-cover bitmap of the active case and is reconciled from existing updates
/// (activation, hover expansion ticks, scrolling, artwork replacement, suspension, visibility and
/// settings): it owns no timer or <c>CompositionTarget.Rendering</c> subscription, so the glow
/// never adds idle frame activity and never keeps the pointer reconciliation timer alive. The
/// <see cref="AmbientLightLayer"/> is hosted behind the Shelf content in the root Grid, so the
/// disabled state keeps the exact default layout, hit geometry and appearance; the Explorer
/// host's native window region still crops the glow to the Shelf's interactive bounds (no
/// separate window, region or hit-test change is made).
/// </summary>
public partial class ShelfView
{
    private static readonly DependencyPropertyDescriptor AmbientExpansionDescriptor =
        DependencyPropertyDescriptor.FromProperty(GameCase.ExpansionProperty, typeof(GameCase));

    private UserSettings? _ambientSettings;
    private DynamicAmbientLightController? _ambientLight;
    private bool _ambientLightingEnabled;
    private bool _ambientLightingHooked;
    private string? _ambientActiveKey;
    private GameCase? _ambientTrackedCase;
    private GameCase? _ambientLayoutCase;
    private bool _ambientAnchorPending;

    /// <summary>Saved Dynamic Ambient Lighting preference is enabled; default remains off.</summary>
    internal bool AmbientLightingEnabled => _ambientLightingEnabled;

    /// <summary>True while the ambient layer has a lit glow target (before a fade completes).</summary>
    internal bool IsAmbientLit => _ambientLight is not null && AmbientLightLayer.IsLit;

    /// <summary>Id of the game the ambient glow currently follows, or null when inactive.</summary>
    internal string? AmbientActiveGameKey => _ambientActiveKey;

    /// <summary>
    /// Hooks the existing Loaded/Unloaded events once from the Shelf constructor. Everything else
    /// stays in this partial: the controller is created lazily only while the feature is enabled
    /// and rebuilt after an unload disposed the previous one. While off no controller, sampler or
    /// layer work runs and the layer itself stays empty.
    /// </summary>
    private void AmbientLightingInitialize()
    {
        Loaded += (_, _) => AmbientLightingLoaded();
        Unloaded += (_, _) => AmbientLightingUnloaded();
    }

    /// <summary>
    /// Applies saved Dynamic Ambient Lighting preferences (opt-in, appearance only) to this
    /// Shelf. MainWindow fans the current previewed/saved <see cref="UserSettings"/> out here;
    /// disabling fades the glow out without touching the Shelf layout, pointer checkpoint or
    /// interactive geometry. Inert demo cases, placeholder and missing artwork stay unlit.
    /// </summary>
    internal void ApplyAmbientLightingSettings(UserSettings settings)
    {
        Dispatcher.VerifyAccess();
        ArgumentNullException.ThrowIfNull(settings);
        _ambientSettings = settings;
        _ambientLightingEnabled = settings.DynamicAmbientLightingEnabled;
        if (_ambientLightingEnabled)
        {
            if (_ambientLight is { } controller) controller.Options = BuildAmbientOptions(settings);
            else if (IsLoaded) EnsureAmbientLightController();
        }
        SyncAmbientLighting(animateClear: IsLoaded && IsVisible && !IsSuspended);
    }

    private static AmbientLightOptions BuildAmbientOptions(UserSettings settings)
        => AmbientLightOptions.FromSettings(
            settings,
            reducedMotion: !SystemParameters.ClientAreaAnimation,
            highContrast: SystemParameters.HighContrast);

    private void EnsureAmbientLightController()
    {
        if (_ambientLight is not null) return;
        var options = _ambientSettings is { } settings
            ? BuildAmbientOptions(settings)
            : AmbientLightOptions.Default;
        _ambientLight = new DynamicAmbientLightController(AmbientLightLayer, options);
    }

    private void AmbientLightingLoaded()
    {
        if (!_ambientLightingHooked)
        {
            _ambientLightingHooked = true;
            SystemParameters.StaticPropertyChanged += AmbientLightingSystemParametersChanged;
            IsVisibleChanged += AmbientLightingIsVisibleChanged;
            Viewport.ScrollChanged += AmbientLightingScrollChanged;
        }
        if (_ambientLightingEnabled && _ambientLight is null) EnsureAmbientLightController();
        SyncAmbientLighting(animateClear: false);
    }

    private void AmbientLightingUnloaded()
    {
        if (_ambientLightingHooked)
        {
            _ambientLightingHooked = false;
            SystemParameters.StaticPropertyChanged -= AmbientLightingSystemParametersChanged;
            IsVisibleChanged -= AmbientLightingIsVisibleChanged;
            Viewport.ScrollChanged -= AmbientLightingScrollChanged;
        }
        TrackAmbientCase(null);
        TrackAmbientLayoutCase(null);
        _ambientActiveKey = null;
        if (_ambientLight is { } controller)
        {
            // Dispose clears immediately, removing any in-flight color/leave fade clocks.
            _ambientLight = null;
            controller.Dispose();
        }
    }

    /// <summary>
    /// Live system reduced-motion/High Contrast changes re-bind the ambient options without
    /// altering the saved preference. Reduced motion snaps transitions; High Contrast suppresses
    /// the glow immediately.
    /// </summary>
    private void AmbientLightingSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation)))
            return;
        if (_ambientLight is not { } controller || _ambientSettings is not { } settings) return;
        controller.Options = BuildAmbientOptions(settings);
        if (SystemParameters.HighContrast) ClearAmbientLight(animate: false);
        else SyncAmbientLighting();
    }

    private void AmbientLightingIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            ClearAmbientLight(animate: false);
            return;
        }
        SyncAmbientLighting();
    }

    private void AmbientLightingScrollChanged(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (_ambientLightingEnabled) RefreshAmbientLightingAnchor();
    }

    private bool AmbientLightingAllowed =>
        _ambientLightingEnabled
        && _ambientLight is not null
        && IsLoaded
        && !IsSuspended
        && IsVisible
        && !SystemParameters.HighContrast;

    private bool CanShowAmbientLighting =>
        AmbientLightingAllowed
        && _activeCase is { IsVisible: true } active
        && active.DataContext is GameCasePresentation;

    /// <summary>
    /// Reconciles the ambient glow with the Shelf's current active case, topmost pointer/focus
    /// resolution, scroll, suspension and visibility. Diff-based: repeating the same key, cover
    /// bitmap and demo/placeholder flag is a no-op inside the controller. Called only from
    /// existing Shelf updates, never from a timer or rendering subscription.
    /// </summary>
    private void SyncAmbientLighting(bool animateClear = true)
    {
        if (_ambientLight is not { } controller) return;
        if (!AmbientLightingAllowed || _activeCase is not { } activeCase
            || activeCase.DataContext is not GameCasePresentation active)
        {
            ClearAmbientLight(animateClear);
            return;
        }

        if (ResolveAmbientAnchor() is not { } anchor)
        {
            // The active case is not arranged or is transiently disconnected: lighting it would
            // reuse stale coordinates. Clear any prior glow and wait for layout/scroll/expansion
            // updates to provide a valid anchor.
            DeferAmbientLightingForLayout(activeCase);
            return;
        }

        TrackAmbientLayoutCase(null);
        controller.SetAnchor(anchor);
        controller.SetActive(active.Game.Id, active.Cover, active.Game.IsDemo || active.Cover is null);
        _ambientActiveKey = active.Game.Id;
        TrackAmbientCase(activeCase);
    }

    /// <summary>
    /// Clears the glow and stops following the active case. Snapping (<c>animate: false</c>)
    /// always forwards to the controller when it exists so in-flight fades are stopped even
    /// after the layer has already become unlit; ordinary animated clears remain gated.
    /// </summary>
    private void ClearAmbientLight(bool animate)
    {
        if (_ambientLight is { } controller && (!animate || AmbientLightLayer.IsLit || _ambientActiveKey is not null))
            controller.Clear(animate);
        _ambientActiveKey = null;
        TrackAmbientCase(null);
        TrackAmbientLayoutCase(null);
    }

    /// <summary>
    /// Suspension (desktop host attach, layout switches, hide) clears the glow immediately so no
    /// fade keeps running while the Shelf is not present.
    /// </summary>
    private void SuspendAmbientLighting() => ClearAmbientLight(animate: false);

    private void DeferAmbientLightingForLayout(GameCase activeCase)
    {
        if (!AmbientLightingAllowed)
        {
            ClearAmbientLight(animate: false);
            return;
        }
        if (_ambientAnchorPending && ReferenceEquals(_ambientLayoutCase, activeCase)) return;
        ClearAmbientLight(animate: false);
        TrackAmbientLayoutCase(activeCase);
    }

    private void TrackAmbientLayoutCase(GameCase? gameCase)
    {
        if (ReferenceEquals(_ambientLayoutCase, gameCase))
        {
            _ambientAnchorPending = gameCase is not null;
            return;
        }
        if (_ambientLayoutCase is { } previous)
        {
            previous.LayoutUpdated -= AmbientCaseLayoutUpdated;
            previous.SizeChanged -= AmbientCaseSizeChanged;
            previous.IsVisibleChanged -= AmbientCaseIsVisibleChanged;
            previous.Loaded -= AmbientCaseLoaded;
        }
        _ambientLayoutCase = gameCase;
        _ambientAnchorPending = gameCase is not null;
        if (gameCase is not null)
        {
            gameCase.LayoutUpdated += AmbientCaseLayoutUpdated;
            gameCase.SizeChanged += AmbientCaseSizeChanged;
            gameCase.IsVisibleChanged += AmbientCaseIsVisibleChanged;
            gameCase.Loaded += AmbientCaseLoaded;
        }
    }

    private void AmbientCaseLayoutUpdated(object? sender, EventArgs e) => RetryAmbientAnchor();
    private void AmbientCaseSizeChanged(object sender, SizeChangedEventArgs e) => RetryAmbientAnchor();
    private void AmbientCaseIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => RetryAmbientAnchor();
    private void AmbientCaseLoaded(object sender, RoutedEventArgs e) => RetryAmbientAnchor();

    private void RetryAmbientAnchor()
    {
        if (!_ambientAnchorPending) return;
        if (!AmbientLightingAllowed || _activeCase is not { } activeCase
            || !ReferenceEquals(activeCase, _ambientLayoutCase))
        {
            TrackAmbientLayoutCase(null);
            return;
        }
        if (ResolveAmbientAnchor() is null) return;
        SyncAmbientLighting(animateClear: false);
    }

    /// <summary>
    /// Re-syncs the active cover after cached artwork changed (replacement, removal or template
    /// switch); the controller re-samples only a replaced bitmap instance and otherwise no-ops.
    /// </summary>
    private void ResyncAmbientLightingArtwork()
    {
        if (!_ambientLightingEnabled) return;
        SyncAmbientLighting();
    }

    /// <summary>
    /// Subscribes to the active case's existing hover-expansion animation value so the glow
    /// follows the displayed front cover as the case opens/closes, without adding a rendering
    /// subscription or timer. The handler is attached only while the feature is enabled and the
    /// Shelf is present, and detached on clear, suspend, unload or deactivation.
    /// </summary>
    private void TrackAmbientCase(GameCase? gameCase)
    {
        if (ReferenceEquals(_ambientTrackedCase, gameCase)) return;
        if (_ambientTrackedCase is { } previous)
            AmbientExpansionDescriptor.RemoveValueChanged(previous, AmbientCaseExpansionChanged);
        _ambientTrackedCase = gameCase;
        if (gameCase is not null)
            AmbientExpansionDescriptor.AddValueChanged(gameCase, AmbientCaseExpansionChanged);
    }

    private void AmbientCaseExpansionChanged(object? sender, EventArgs e)
    {
        if (!_ambientLightingEnabled || _ambientLight is null) return;
        if (!CanShowAmbientLighting || !ReferenceEquals(sender, _activeCase)) return;
        if (!AmbientLightLayer.IsLit) return;
        RefreshAmbientLightingAnchor();
    }

    private void RefreshAmbientLightingAnchor()
    {
        if (_ambientLight is not { } controller || !_ambientLightingEnabled) return;
        if (_ambientAnchorPending)
        {
            RetryAmbientAnchor();
            return;
        }
        if (_activeCase is null || !AmbientLightLayer.IsLit) return;
        if (ResolveAmbientAnchor() is { } anchor)
        {
            controller.SetAnchor(anchor);
            return;
        }
        // A lit glow whose target can no longer resolve must not stay at stale coordinates.
        DeferAmbientLightingForLayout(_activeCase);
    }

    /// <summary>
    /// Glow center for the active case in layer-local DIPs: the displayed front cover's bounds
    /// center (the cover face fills the case). The case lives in the scrolled row and the layer is
    /// its sibling under the view's root Grid, so neither is an ancestor of the other:
    /// <c>TransformToAncestor</c> would throw here and the transform goes through
    /// the shared root instead. It reads the current scroll offset and item scale, so scrolling,
    /// expansion and scale changes move the glow with the cover. Null when the case is not
    /// displayed, has no finite laid-out size, or is not connected to the same presentation
    /// source as the layer (a transient disconnect during unload/hosting switches).
    /// </summary>
    private Point? ResolveAmbientAnchor()
    {
        if (_activeCase is not { IsVisible: true } gameCase) return null;
        if (!gameCase.IsLoaded || !AmbientLightLayer.IsLoaded) return null;
        var size = gameCase.RenderSize;
        if (!IsFinitePositive(size.Width) || !IsFinitePositive(size.Height)) return null;
        var source = PresentationSource.FromVisual(gameCase);
        if (source is null || !ReferenceEquals(source, PresentationSource.FromVisual(AmbientLightLayer)))
            return null;
        Rect bounds;
        try
        {
            bounds = gameCase.TransformToVisual(AmbientLightLayer).TransformBounds(new Rect(size));
        }
        catch (InvalidOperationException)
        {
            // Both visuals are connected to the same source, so this only covers a visual tree
            // that was detached between the guards above; skip the frame instead of crashing.
            return null;
        }
        if (bounds.IsEmpty || !IsFinitePositive(bounds.Width) || !IsFinitePositive(bounds.Height))
            return null;
        return new Point(bounds.Left + bounds.Width * 0.5, bounds.Top + bounds.Height * 0.5);
    }

    private static bool IsFinitePositive(double value) => double.IsFinite(value) && value > 0;
}
