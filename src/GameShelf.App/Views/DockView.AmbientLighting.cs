using System.Windows;
using System.Windows.Media;
using GameShelf.App.Presentation.AmbientLighting;
using GameShelf.Core.Settings;

namespace GameShelf.App.Views;

/// <summary>
/// Opt-in Dynamic Ambient Lighting wiring for the Liquid Dock. The glow follows the Dock's
/// existing pointer/keyboard-focus resolution, samples only the locally displayed front-cover
/// bitmap, and is reconciled from the existing liquid snapshot/frame paths so it owns no timer,
/// clock or <c>CompositionTarget.Rendering</c> subscription: the glow never keeps the frame
/// loop alive. The <c>AmbientLightLayer</c> lives behind the Liquid renderer inside the
/// surface, so the Explorer host's native window region still crops it to the dock's
/// interactive bounds; no separate window, region or hit-test change is made.
/// </summary>
public sealed partial class DockView
{
    private DynamicAmbientLightController? _ambientLight;
    private UserSettings? _ambientSettings;
    private AmbientLightOptions _ambientLightOptions = AmbientLightOptions.Default;
    private bool _ambientLightingEnabled;
    private string? _ambientActiveId;

    /// <summary>Saved Dynamic Ambient Lighting preference is enabled; default remains off.</summary>
    internal bool AmbientLightingEnabled => _ambientLightingEnabled;

    /// <summary>True while the ambient layer holds an active glow target (before it is cleared).</summary>
    internal bool IsAmbientLit => AmbientLightLayer.IsLit;

    /// <summary>Id of the game the ambient glow currently follows, or null when inactive.</summary>
    internal string? AmbientActiveGameKey => _ambientActiveId;

    /// <summary>
    /// Applies saved Dynamic Ambient Lighting preferences (opt-in, appearance only) to this
    /// Dock. MainWindow fans the current previewed/saved <see cref="UserSettings"/> out here;
    /// disabling fades the glow out without touching the Liquid surface, frame loop or
    /// interactive geometry. Inert demo cases, placeholder and missing artwork stay unlit.
    /// </summary>
    internal void ApplyAmbientLightingSettings(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Dispatcher.VerifyAccess();
        _ambientSettings = settings;
        _ambientLightingEnabled = settings.DynamicAmbientLightingEnabled;
        _ambientLightOptions = AmbientLightOptions.FromSettings(settings, _reducedMotion, _highContrast);
        if (_ambientLight is { } controller) controller.Options = _ambientLightOptions;
        SyncAmbientLighting();
    }

    /// <summary>
    /// Re-binds live system reduced-motion/High Contrast state into the ambient options after
    /// <see cref="UpdateSystemSettings"/> detected a change, without altering the saved
    /// feature preference. Reduced motion snaps transitions; High Contrast suppresses the glow.
    /// </summary>
    private void RefreshAmbientLightSystemPreferences()
    {
        if (_ambientSettings is not { } settings) return;
        _ambientLightOptions = AmbientLightOptions.FromSettings(settings, _reducedMotion, _highContrast);
        if (_ambientLight is { } controller) controller.Options = _ambientLightOptions;
        SyncAmbientLighting();
    }

    /// <summary>
    /// Creates the controller on first use so the default disabled feature allocates no
    /// controller or sampler. The XAML layer itself stays empty (0 x 0 DesiredSize, no hit
    /// testing) while off, so disabled-state layout and input are unchanged.
    /// </summary>
    private DynamicAmbientLightController EnsureAmbientLightController()
    {
        var controller = _ambientLight;
        if (controller is null)
        {
            controller = new DynamicAmbientLightController(AmbientLightLayer, _ambientLightOptions);
            _ambientLight = controller;
        }
        return controller;
    }

    /// <summary>
    /// Reconciles the ambient glow with the Dock's single active hover/focus target, its
    /// displayed cover and its stage anchor, plus suspension, visibility and Aurora state.
    /// Diff-based and allocation-free on the steady path; called only from the existing liquid
    /// snapshot/frame code so motion updates piggyback on work the Dock already performs.
    /// </summary>
    private void SyncAmbientLighting()
    {
        if (!_ambientLightingEnabled)
        {
            if (!IsVisible || _suspended || !IsVisibilityPresent)
            {
                // Hidden or suspended: snap any in-progress fade, including one started when the
                // feature was disabled, so no ambient clock keeps running off-screen.
                SnapAmbientLighting();
                return;
            }
            // Disabled but still present: fade out over the existing surface and leave no lit
            // slot behind. Once the fade starts the layer/id checks make later frames cheap.
            if (_ambientActiveId is not null || AmbientLightLayer.IsLit)
                ClearAmbientLighting(animate: true);
            return;
        }

        if (!CanShowAmbientLighting)
        {
            // Suspended, hidden, fully faded out, unloaded or High Contrast: snap instead of
            // fading, and snap a fade that is already underway so nothing keeps animating
            // behind a surface the user cannot see.
            SnapAmbientLighting();
            return;
        }

        // Hover wins over focus, matching the Dock's own launch-target emphasis.
        var id = _hoverId ?? _focusId;
        if (id is null || !TryResolveAmbientTarget(id, out var cover, out var placeholderOrDemo, out var anchor))
        {
            if (_ambientActiveId is not null || AmbientLightLayer.IsLit) ClearAmbientLighting(animate: true);
            return;
        }

        var controller = EnsureAmbientLightController();
        // One active item only: repeating the same key and bitmap instance is a no-op, a
        // replaced cached bitmap is re-sampled once, and demo/missing art clears the glow.
        controller.SetActive(id, cover, placeholderOrDemo);
        controller.SetAnchor(anchor);
        _ambientActiveId = id;
    }

    private bool CanShowAmbientLighting =>
        _loaded
        && !_suspended
        && !_highContrast
        && IsVisible
        && IsVisibilityPresent
        && !AuroraBlocksInput
        && _games.Count > 0
        && _windowCount > 0;

    /// <summary>
    /// Resolves the exact displayed cover and stage anchor for one game. The item must be part
    /// of the simulated window (index/window scope, no realization or sampling for off-window
    /// ids) and its displayed center must still be inside the stage, so a scrolled or rebased
    /// cover never lights a glow behind the dock.
    /// </summary>
    private bool TryResolveAmbientTarget(
        string id,
        out ImageSource? cover,
        out bool placeholderOrDemo,
        out Point anchor)
    {
        cover = null;
        placeholderOrDemo = true;
        anchor = default;

        var index = IndexOf(id);
        if (index < 0 || index >= _games.Count) return false;
        var local = index - _windowStart;
        if (local < 0 || local >= _windowCount) return false;
        if (_numericSnapshot is not { } snapshot || local >= snapshot.Items.Count) return false;

        var item = snapshot.Items[local];
        // Same stage mapping as the realized icon buttons (see PositionLiquidButtons).
        var centerX = item.CenterX + _shiftX;
        var centerY = (item.ImageBounds.Top + item.ImageBounds.Bottom) * 0.5;
        if (!double.IsFinite(centerX) || !double.IsFinite(centerY)) return false;
        var reach = _ambientLightOptions.RadiusDip;
        if (centerX < -reach || centerX > _metrics.StageWidth + reach) return false;

        var game = _games[index];
        var presentation = EnsurePresentation(game);
        cover = presentation.DockArtwork;
        placeholderOrDemo = game.IsDemo || cover is null;
        anchor = new Point(centerX, centerY);
        return true;
    }

    private void ClearAmbientLighting(bool animate)
    {
        _ambientActiveId = null;
        _ambientLight?.Clear(animate);
    }

    private void SnapAmbientLighting()
    {
        _ambientActiveId = null;
        // Clear snaps the layer even when a fade is already underway, so no animation clock
        // outlives suspension, hiding or unloading.
        _ambientLight?.Clear(animate: false);
    }
}
