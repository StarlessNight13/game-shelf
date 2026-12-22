using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using GameShelf.App.Hosting;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

/// <summary>
/// Detached/offscreen regression coverage for Dock visibility animations: complete
/// catalog, both Dock geometries/material layers, endpoint/no-ambient contracts,
/// deterministic reversal and mixed-effect continuity through AdvanceForTesting,
/// rapid reversals, live settings/reduced-motion snaps, the partial-state input
/// gate, narrow Liquid Formation tray geometry, and exact cleanup at rest. No
/// window is shown, no physical input is sent, and no dispatcher pump is needed.
/// </summary>
internal static class DockVisibilityAnimationChecks
{
    private const double Eps = 0.0005;
    private const double ExactTolerance = 0.000001;

    private static readonly double[] SampleProgress = [0, 0.02, 0.18, 0.35, 0.5, 0.72, 0.96, 1];

    private static readonly DockVisibilityAnimationKind[] MaterialLayerKinds =
    [
        DockVisibilityAnimationKind.AuroraFormation,
        DockVisibilityAnimationKind.LiquidFormation
    ];

    private static readonly GameEntry[] Games =
        Enumerable.Range(0, 4)
            .Select(i => new GameEntry($"vis-{i}", $"Visibility {i}", "Fixture", "#384F63"))
            .ToArray();

    private static void CheckSheenSurfaceCoordinates()
    {
        var tray = new Grid { Width = 800, Height = 300 };
        Geometry silhouette = new EllipseGeometry(new Rect(190, 218, 360, 56));
        silhouette.Freeze();
        var applier = new DockVisibilityTrayApplier(tray, sheenGeometryProvider: () => silhouette);
        var frame = new DockVisibilityTrayFrame(DockVisibilityFrame.Visible, SheenOpacity: 0.3, SheenOffset: 0.6);
        applier.Apply(frame, DockStyle.Separate, highContrast: false);
        var overlay = tray.Children.OfType<Border>().Single();
        Require(overlay.Margin.Left == 190 && overlay.Margin.Top == 218
            && overlay.Width == 360 && overlay.Height == 56,
            "Sheen must cover the offset visible surface rather than its 800x300 stage.");
        Require(overlay.Clip is { } clip && clip.Bounds.TopLeft == new Point(0, 0)
            && clip.Bounds.Width == 360 && !clip.FillContains(new Point(0, 0)),
            "Sheen silhouette must be translated into overlay-local coordinates and retain its shape.");
        var originalClip = overlay.Clip;
        applier.Apply(frame with { SheenOffset = 0.7 }, DockStyle.Separate, highContrast: false);
        Require(ReferenceEquals(originalClip, overlay.Clip),
            "Moving the sheen brush over a fixed silhouette must reuse the overlay clip.");
        silhouette = new EllipseGeometry(new Rect(220, 210, 300, 64));
        applier.Apply(frame, DockStyle.Separate, highContrast: false);
        Require(overlay.Margin.Left == 220 && overlay.Margin.Top == 210 && overlay.Width == 300,
            "An unchanged animation frame must still follow a changed renderer silhouette.");
        applier.Restore();
        Require(tray.Children.Count == 0, "Sheen cleanup must remove the temporary overlay.");
    }

    internal static void Run()
    {
        CheckSheenSurfaceCoordinates();
        CheckCatalogAndSpec();
        CheckDefinitionContracts();
        CheckNoneAndReverseAppearance();
        CheckSameStyleReversal();
        CheckMixedEffectContinuity();
        CheckRapidReversals();
        CheckLiveSettingsAndReducedMotion();
        CheckPartialInputGate();
        CheckCleanupAndRestAtEndpoints();
        CheckLiquidFormationNarrowTray();
        CheckSoftwareRenderingFallback();
        CheckDockMaterialPreservation();
        CheckDockLifecycleCleanup();
        CheckPreviewNeverReportsHidden();
        Console.WriteLine("PASS: Dock visibility-animation catalog, both layouts/material layers, endpoints, deterministic reversal/continuity, rapid reversals, live settings/reduced motion, input gate, narrow Liquid tray and cleanup contracts (detached).");
    }

    // ---- Catalog and settings projection. ----

    private static void CheckCatalogAndSpec()
    {
        var expectedValues = new[] { 0, 1, 2, 3, 5, 6, 8, 12 };
        var kinds = Enum.GetValues<DockVisibilityAnimationKind>();
        Require(kinds.Length == expectedValues.Length
                && kinds.Select(kind => (int)kind).Order().SequenceEqual(expectedValues),
            "Visibility-kind persistence values must remain the 8 active non-renumbered values.");
        Require(DockVisibilityAnimationCatalog.AllKinds.OrderBy(k => (int)k).SequenceEqual(kinds.OrderBy(k => (int)k))
                && DockVisibilityAnimationCatalog.ImplementedKinds.OrderBy(k => (int)k).SequenceEqual(kinds.OrderBy(k => (int)k)),
            "The catalog must list and implement all 8 active kinds in selector order.");

        var types = new HashSet<Type>();
        foreach (var kind in kinds)
        {
            Require(DockVisibilityAnimationCatalog.TryGet(kind, out var definition)
                    && definition.Kind == kind
                    && types.Add(definition.GetType()),
                $"{kind} must have its own unique registered definition.");
            var resolved = DockVisibilityAnimationCatalog.Resolve(kind, out var effectiveKind, out var usedFallback);
            Require(!usedFallback && effectiveKind == kind && ReferenceEquals(resolved, definition),
                $"{kind} must resolve to its own definition without fallback.");
            Require(!string.IsNullOrWhiteSpace(DockVisibilityAnimationCatalog.DisplayName(kind))
                    && !string.IsNullOrWhiteSpace(DockVisibilityAnimationCatalog.DescriptionFor(kind)),
                $"{kind} must expose display/description metadata.");
            if (kind == DockVisibilityAnimationKind.None)
                Require(definition.NominalDuration == TimeSpan.Zero && definition.EarlyInputProgressThreshold == 0,
                    "None must be the instant input-safe no-op.");
            else
                Require(definition.NominalDuration > TimeSpan.Zero
                        && definition.NominalDisappearDuration > TimeSpan.Zero
                        && double.IsFinite(definition.EarlyInputProgressThreshold)
                        && definition.EarlyInputProgressThreshold is >= 0 and <= 1,
                    $"{kind} must declare positive appear/disappear durations and a 0..1 early-input threshold.");
        }

        foreach (var retired in new[] { 4, 7, 9, 10, 11 })
        {
            var retiredResolved = DockVisibilityAnimationCatalog.Resolve((DockVisibilityAnimationKind)retired, out var retiredFallback, out var retiredUsedFallback);
            Require(retiredUsedFallback && Enum.IsDefined(retiredFallback)
                    && DockVisibilityAnimationCatalog.IsImplemented(retiredFallback)
                    && retiredResolved.Kind == retiredFallback,
                $"Retired persisted value {retired} must resolve to a defined implemented fallback.");
        }

        var fallback = DockVisibilityAnimationCatalog.Resolve((DockVisibilityAnimationKind)999, out var fallbackKind, out var fallbackUsed);
        Require(fallbackUsed && Enum.IsDefined(fallbackKind)
                && DockVisibilityAnimationCatalog.IsImplemented(fallbackKind)
                && fallback.Kind == fallbackKind
                && DockVisibilityAnimationCatalog.GetOrFallback((DockVisibilityAnimationKind)999).Kind == fallbackKind,
            "Unknown persisted kinds must resolve to a defined implemented fallback consistently.");

        var projected = DockVisibilityAnimationSpec.From(new UserSettings
        {
            DockAppearanceAnimation = DockVisibilityAnimationKind.Cascade,
            DockDisappearanceAnimation = DockVisibilityAnimationKind.LiquidFormation,
            DockVisibilityAnimationSpeedPercent = 150,
            DockVisibilityAnimationIntensityPercent = 75,
            DockRespectReducedMotion = false
        });
        Require(projected.AppearanceKind == DockVisibilityAnimationKind.Cascade
                && projected.DisappearanceKind == DockVisibilityAnimationKind.LiquidFormation
                && projected.RespectReducedMotion == false
                && Math.Abs(projected.SpeedPercent - 150) < ExactTolerance
                && Math.Abs(projected.IntensityPercent - 75) < ExactTolerance
                && Math.Abs(projected.EffectiveSpeed - 1.5) < ExactTolerance
                && Math.Abs(projected.EffectiveIntensity - 0.75) < ExactTolerance,
            "From(UserSettings) must project every visibility setting.");
        var normalized = DockVisibilityAnimationSpec.Normalize(new DockVisibilityAnimationSpec
        {
            AppearanceKind = (DockVisibilityAnimationKind)999,
            DisappearanceKind = (DockVisibilityAnimationKind)999,
            SpeedPercent = 999,
            IntensityPercent = double.NaN,
            RespectReducedMotion = false
        });
        Require(normalized.AppearanceKind == DockVisibilityAnimationSpec.Default.AppearanceKind
                && normalized.DisappearanceKind is null
                && Math.Abs(normalized.SpeedPercent - UserSettings.MaximumDockVisibilityAnimationSpeedPercent) < ExactTolerance
                && Math.Abs(normalized.IntensityPercent - UserSettings.DefaultDockVisibilityAnimationIntensityPercent) < ExactTolerance
                && !normalized.RespectReducedMotion,
            "Normalization must default invalid kinds and clamp finite bounds safely.");
    }

    // ---- Pure definitions: both styles, layers and endpoints. ----

    private static void CheckDefinitionContracts()
    {
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        foreach (var kind in Enum.GetValues<DockVisibilityAnimationKind>())
        {
            var definition = DockVisibilityAnimationCatalog.GetOrFallback(kind);
            var spec = new DockVisibilityAnimationSpec { AppearanceKind = kind, RespectReducedMotion = false };
            var geometry = CreateGeometry(style);
            foreach (var highContrast in new[] { false, true })
            foreach (var liquid in new[] { true, false })
            {
                var stage = $"{kind}/{style}/hc={highContrast}/liquid={liquid}";
                var appear = CreateContext(kind, DockVisibilityDirection.Appear, spec, geometry, highContrast, liquid);
                var reverse = CreateContext(kind, DockVisibilityDirection.Disappear, spec, geometry, highContrast, liquid);
                var hidden = definition.GetFrame(0, appear);
                var visible = definition.GetFrame(1, appear);
                RequireFinite(hidden, $"{stage} outer@0");
                RequireFinite(visible, $"{stage} outer@1");
                Require(hidden.Progress <= Eps && hidden.Opacity <= Eps && !hidden.IsVisibleIdentity,
                    $"{stage}: outer progress 0 must be the hidden endpoint.");
                Require(visible.IsVisibleIdentity && Near(visible.Progress, 1),
                    $"{stage}: outer progress 1 must be identity visible.");
                var trayVisible = definition.GetTrayFrame(1, appear);
                RequireFinite(trayVisible, $"{stage} tray@1");
                Require(trayVisible.HasIdentityVisual, $"{stage}: tray endpoint must be identity visible.");
                var liquidFormationHighContrast = kind == DockVisibilityAnimationKind.LiquidFormation && highContrast;
                if (definition.UsesTrayLayer && !liquidFormationHighContrast)
                    Require(Enumerable.Range(1, 19).Select(i => i / 20.0)
                            .Any(p => !definition.GetTrayFrame(p, appear).HasIdentityVisual),
                        $"{stage}: tray-layer effect must produce a non-identity mid-transition tray frame.");

                foreach (var count in new[] { 1, 3, 5 })
                for (var index = 0; index < count; index++)
                {
                    var itemHidden = definition.GetItemFrame(0, index, count, appear);
                    RequireFinite(itemHidden, $"{stage} item@0");
                    if (definition.UsesStagger)
                        Require(itemHidden.Opacity <= Eps, $"{stage}: staggered icon {index}/{count} must start hidden.");
                    var itemVisible = definition.GetItemFrame(1, index, count, appear);
                    RequireFinite(itemVisible, $"{stage} item@1");
                    Require(itemVisible.IsVisibleIdentity, $"{stage}: icon {index}/{count} must end identity visible.");
                }

                var ambient0 = definition.GetAmbientFrame(0, appear);
                var ambient1 = definition.GetAmbientFrame(1, appear);
                RequireFinite(ambient0, $"{stage} ambient@0");
                RequireFinite(ambient1, $"{stage} ambient@1");
                Require(ambient0.Kind == DockVisibilityAmbientKind.None && ambient0.IsInactive
                        && ambient1.Kind == DockVisibilityAmbientKind.None && ambient1.IsInactive,
                    $"{stage}: both outer endpoints must have no ambient frame.");

                foreach (var progress in SampleProgress)
                {
                    var outer = definition.GetFrame(progress, appear);
                    var tray = definition.GetTrayFrame(progress, appear);
                    var ambient = definition.GetAmbientFrame(progress, appear);
                    var dOuter = definition.GetFrame(progress, reverse);
                    var dTray = definition.GetTrayFrame(progress, reverse);
                    var dAmbient = definition.GetAmbientFrame(progress, reverse);
                    RequireFinite(outer, $"{stage} outer");
                    RequireFinite(tray, $"{stage} tray");
                    RequireFinite(ambient, $"{stage} ambient");
                    RequireFinite(dOuter, $"{stage} disappear outer");
                    RequireFinite(dTray, $"{stage} disappear tray");
                    RequireFinite(dAmbient, $"{stage} disappear ambient");
                    if (liquidFormationHighContrast && progress is > 0 and < 1)
                        Require(tray.HasIdentityVisual && dTray.HasIdentityVisual,
                            $"{stage}: Liquid Formation must keep the High Contrast tray at identity throughout both transitions.");
                    if (!definition.UsesAmbientLayer)
                        Require(ambient.Kind == DockVisibilityAmbientKind.None && ambient.IsInactive
                                && dAmbient.Kind == DockVisibilityAmbientKind.None && dAmbient.IsInactive,
                            $"{stage}: ambient-free effect emitted ambient at {progress}.");
                    for (var index = 0; index < 3; index++)
                    {
                        var item = definition.GetItemFrame(progress, index, 3, appear);
                        var dItem = definition.GetItemFrame(progress, index, 3, reverse);
                        RequireFinite(item, $"{stage} item@{progress}");
                        RequireFinite(dItem, $"{stage} disappear item@{progress}");
                    }
                }
                if (liquidFormationHighContrast)
                {
                    Require(!definition.GetFrame(0.15, appear).HasIdentityVisual
                            && !definition.GetFrame(0.15, reverse).HasIdentityVisual
                            && !definition.GetItemFrame(0.5, 1, 3, appear).HasIdentityVisual
                            && !definition.GetItemFrame(0.5, 1, 3, reverse).HasIdentityVisual,
                        $"{stage}: Liquid Formation must still animate the outer and item layers in High Contrast.");
                }
                var dHidden = definition.GetFrame(0, reverse);
                var dVisible = definition.GetFrame(1, reverse);
                Require(dHidden.Progress <= Eps && dHidden.Opacity <= Eps && !dHidden.IsVisibleIdentity,
                    $"{stage}: disappear progress 0 must be hidden endpoint.");
                Require(dVisible.IsVisibleIdentity && Near(dVisible.Progress, 1),
                    $"{stage}: disappear progress 1 must be visible identity.");
                Require(definition.GetTrayFrame(1, reverse).HasIdentityVisual,
                    $"{stage}: disappear tray endpoint must be visible identity.");
                Require(definition.GetAmbientFrame(0, reverse).IsInactive
                        && definition.GetAmbientFrame(1, reverse).IsInactive,
                    $"{stage}: disappear ambient endpoints must be inactive.");
                if (kind == DockVisibilityAnimationKind.Unfold)
                {
                    var midClip = definition.GetFrame(0.5, appear).Clip;
                    var contentBounds = geometry.VisibleContentBounds;
                    Require(midClip is { } clip
                            && Near(clip.Left + clip.Width * 0.5, contentBounds.Left + contentBounds.Width * 0.5, 1.0),
                        $"{stage}: Unfold must expand horizontally from the center of VisibleContentBounds.");
                }
            }
            if (definition.UsesAmbientLayer)
            {
                var context = CreateContext(kind, DockVisibilityDirection.Appear, spec, geometry, false, true);
                Require(Enumerable.Range(1, 19).Select(i => i / 20.0)
                        .Any(p => !definition.GetAmbientFrame(p, context).IsInactive),
                    $"{kind}/{style}: ambient-layer effect must produce active mid-transition ambient.");
            }
        }
    }

    // ---- None and Match Appearance behavior. ----

    private static void CheckNoneAndReverseAppearance()
    {
        var reverse = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.Glide, DisappearanceKind = null };
        Require(reverse.IsReverseDisappearance && reverse.ResolvedDisappearanceKind == DockVisibilityAnimationKind.Glide,
            "Null DisappearanceKind must resolve to Match Appearance.");
        var same = reverse with { DisappearanceKind = DockVisibilityAnimationKind.Glide };
        Require(same.IsReverseDisappearance && same.ResolvedDisappearanceKind == DockVisibilityAnimationKind.Glide,
            "Explicit same-kind disappearance must resolve to that kind.");
        var mixed = reverse with { AppearanceKind = DockVisibilityAnimationKind.Unfold, DisappearanceKind = DockVisibilityAnimationKind.Cascade };
        Require(!mixed.IsReverseDisappearance && mixed.ResolvedDisappearanceKind == DockVisibilityAnimationKind.Cascade,
            "A different disappearance kind must resolve to its own timeline.");

        const DockStyle style = DockStyle.Connected;
        var scene = new SyntheticScene(style);
        using var controller = scene.CreateController();
        var completed = new List<(DockVisibilityDirection Direction, DockVisibilityAnimationCompletion Completion)>();
        controller.Completed += (direction, completion) => completed.Add((direction, completion));

        var none = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.None, RespectReducedMotion = false };
        controller.RequestDisappear(none, false);
        Require(controller.State == DockVisibilityAnimationState.IdleHidden && Near(controller.CurrentProgress, 0)
                && !controller.IsAnimating && !controller.IsInputSafe && !Hooked(controller)
                && completed.SequenceEqual([(DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Finished)]),
            "None disappearance must resolve immediately with no hooks/timers/ambient.");
        RequireSceneHidden(scene, "None disappearance");
        completed.Clear();
        controller.RequestAppear(none, false);
        Require(controller.State == DockVisibilityAnimationState.IdleVisible && Near(controller.CurrentProgress, 1)
                && !controller.IsAnimating && controller.IsInputSafe && !Hooked(controller)
                && completed.SequenceEqual([(DockVisibilityDirection.Appear, DockVisibilityAnimationCompletion.Finished)]),
            "None appearance from hidden must resolve immediately.");
        RequireSceneVisible(scene, "None appearance");

        var noneAppear = new DockVisibilityAnimationSpec
        {
            AppearanceKind = DockVisibilityAnimationKind.None,
            DisappearanceKind = DockVisibilityAnimationKind.LiquidFormation,
            RespectReducedMotion = false
        };
        completed.Clear();
        controller.RequestDisappear(noneAppear, false);
        Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear
                && controller.IsAnimating && controller.EffectiveKind == DockVisibilityAnimationKind.LiquidFormation,
            "Explicit non-None disappearance must animate even when appearance is None.");
        controller.AdvanceForTesting(ScaleTicks(
            DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.LiquidFormation).NominalDisappearDuration, 0.5));
        Require(controller.CurrentProgress is > 0.1 and < 0.9, "Explicit Liquid Formation disappearance must become partial.");
        completed.Clear();
        controller.RequestAppear(noneAppear, false);
        Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating
                && !Hooked(controller)
                && completed.SequenceEqual([(DockVisibilityDirection.Appear, DockVisibilityAnimationCompletion.Retargeted)]),
            "None appearance retarget must snap visible and stop hooks/timers.");
        RequireSceneVisible(scene, "None appearance retarget");

        var noneDisappear = new DockVisibilityAnimationSpec
        {
            AppearanceKind = DockVisibilityAnimationKind.Glide,
            DisappearanceKind = DockVisibilityAnimationKind.None,
            RespectReducedMotion = false
        };
        controller.SnapHidden(noneDisappear);
        controller.RequestAppear(noneDisappear, false);
        controller.AdvanceForTesting(ScaleTicks(DurationFor(DockVisibilityAnimationKind.Glide, noneDisappear, style), 0.5));
        Require(controller.State == DockVisibilityAnimationState.AnimatingAppear, "Glide appearance must animate.");
        completed.Clear();
        controller.RequestDisappear(noneDisappear, false);
        Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating
                && !Hooked(controller)
                && completed.SequenceEqual([(DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Retargeted)]),
            "None disappearance retarget must snap hidden and stop hooks/timers.");
        RequireSceneHidden(scene, "None disappearance retarget");
    }

    // ---- Same-style deterministic reversal through all layers. ----

    private static void CheckSameStyleReversal()
    {
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        foreach (var kind in Enum.GetValues<DockVisibilityAnimationKind>())
        {
            if (kind == DockVisibilityAnimationKind.None) continue;
            var stage = $"{kind}/{style}";
            var scene = new SyntheticScene(style);
            var baseline = CaptureScene(scene);
            using var controller = scene.CreateController();
            var spec = new DockVisibilityAnimationSpec { AppearanceKind = kind, RespectReducedMotion = false };
            var duration = DurationFor(kind, spec, style);
            controller.SnapHidden(spec);
            controller.RequestAppear(spec, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingAppear && Hooked(controller),
                $"{stage}: appearance must own one frame/timer hook.");
            controller.AdvanceForTesting(ScaleTicks(duration, 0.5));
            var mid = controller.CurrentProgress;
            Require(mid is > 0.45 and < 0.55, $"{stage}: deterministic advance reached {mid}, not halfway.");
            var frames = CaptureFrames(controller);
            var visuals = CaptureSceneVisuals(scene);

            controller.RequestDisappear(spec, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear
                    && controller.EffectiveKind == kind && Near(controller.CurrentProgress, mid),
                $"{stage}: same-style Match Appearance must continue from current progress.");
            RequireFramesEqual(frames, controller, $"{stage} reverse");
            RequireSceneVisualsNear(scene, visuals, $"{stage} reverse");

            controller.AdvanceForTesting(TimeSpan.FromTicks((long)Math.Round(duration.Ticks * 0.5 * 0.2)));
            var reversed = controller.CurrentProgress;
            Require(reversed < mid - 0.05 && reversed > 0, $"{stage}: reverse must move toward hidden.");
            frames = CaptureFrames(controller);
            visuals = CaptureSceneVisuals(scene);
            controller.RequestAppear(spec, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingAppear && Near(controller.CurrentProgress, reversed),
                $"{stage}: reversing back must retain captured progress.");
            RequireFramesEqual(frames, controller, $"{stage} reverse back");
            RequireSceneVisualsNear(scene, visuals, $"{stage} reverse back");
            controller.AdvanceForTesting(TimeSpan.FromTicks(duration.Ticks * 4));
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating && !Hooked(controller),
                $"{stage}: settled appearance must leave no active hooks/timers.");
            RequireSceneExact(scene, baseline, $"{stage} settled visible");
        }
    }

    // ---- Mixed-effect continuity from currently rendered outer/tray/icon/ambient. ----

    private static void CheckMixedEffectContinuity()
    {
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
            {
                var stage = $"mixed/{style}";
                var scene = new SyntheticScene(style);
                using var controller = scene.CreateController();
                var spec = new DockVisibilityAnimationSpec
                {
                    AppearanceKind = DockVisibilityAnimationKind.AuroraFormation,
                    DisappearanceKind = DockVisibilityAnimationKind.CurtainReveal,
                    RespectReducedMotion = false
                };
                var appearDuration = DurationFor(DockVisibilityAnimationKind.AuroraFormation, spec, style);
                var curtainDuration = DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.CurtainReveal).NominalDisappearDuration;
                controller.SnapHidden(spec);
                controller.RequestAppear(spec, false);
                controller.AdvanceForTesting(ScaleTicks(appearDuration, 0.35));
                var progress = controller.CurrentProgress;
                var captured = CaptureFrames(controller);
                Require(progress is > 0.30 and < 0.40
                        && !captured.Outer.HasIdentityVisual
                        && captured.Outer.Clip is null
                        && !captured.Tray.HasIdentityVisual
                        && captured.Items.Length == scene.Items.Length && captured.Items.All(item => !item.HasIdentityVisual)
                        && !captured.Ambient.IsInactive && captured.Ambient.Kind == DockVisibilityAmbientKind.AuroraGlow
                        && scene.Ambient.Children.Count > 1,
                    $"{stage}: fixture must render non-identity outer/tray/icon/ambient frames.");
                var visuals = CaptureSceneVisuals(scene);
                var ambientCount = scene.Ambient.Children.Count;

                var completed = new List<(DockVisibilityDirection Direction, DockVisibilityAnimationCompletion Completion)>();
                controller.Completed += (direction, completion) => completed.Add((direction, completion));
                controller.RequestDisappear(spec, false);
                Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear
                        && controller.IsAnimating
                        && controller.EffectiveKind == DockVisibilityAnimationKind.CurtainReveal
                        && Near(controller.CurrentProgress, progress),
                    $"{stage}: retarget must switch kind immediately while retaining progress.");
                RequireFramesEqual(captured, controller, $"{stage} retarget");
                RequireSceneVisualsNear(scene, visuals, $"{stage} retarget");
                Require(scene.Ambient.Children.Count == ambientCount,
                    $"{stage}: immediate retarget must preserve mounted ambient.");

                var transition = TimeSpan.FromTicks(Math.Max(1, (long)Math.Round(curtainDuration.Ticks * progress)));
                controller.AdvanceForTesting(TimeSpan.FromTicks(Math.Max(1, transition.Ticks / 500)));
                var tiny = CaptureFrames(controller);
                RequireFramesFinite(tiny, $"{stage} tiny");
                // Aurora leaves the outer layer unclipped. Curtain Reveal introduces
                // its clip from the full layout bounds on the first blended frame.
                var fullBounds = scene.Geometry.LayoutBounds;
                var expectedTiny = captured with { Outer = captured.Outer with { Clip = fullBounds } };
                RequireFramesNear(expectedTiny, tiny, 0.03, $"{stage} tiny");
                Require(tiny.Outer.Clip is { } tinyClip && tinyClip.Height < fullBounds.Height,
                    $"{stage}: the first blended clip must start closing from the full layout bounds.");
                Require(!controller.CurrentAmbientFrame.IsInactive
                        && controller.CurrentAmbientFrame.Kind == DockVisibilityAmbientKind.AuroraGlow,
                    $"{stage}: tiny retarget step must not snap ambient off.");

                controller.AdvanceForTesting(TimeSpan.FromTicks((long)Math.Round(transition.Ticks * 0.598)));
                var handoff = controller.CurrentProgress;
                Require(handoff is > 0.05 and < 0.25, $"{stage}: handoff must be partway back toward hidden.");
                var curtain = DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.CurtainReveal);
                var curtainContext = CreateContext(DockVisibilityAnimationKind.CurtainReveal,
                    DockVisibilityDirection.Disappear, spec, CreateGeometry(style),
                    SystemParameters.HighContrast, liquid: true);
                Require(controller.CurrentFrame.VisualEquals(curtain.GetFrame(handoff, curtainContext))
                        && controller.CurrentTrayFrame.VisualEquals(curtain.GetTrayFrame(handoff, curtainContext))
                        && controller.CurrentAmbientFrame.VisualEquals(curtain.GetAmbientFrame(handoff, curtainContext))
                        && controller.CurrentAmbientFrame.IsInactive
                        && scene.Ambient.Children.Count == 1,
                    $"{stage}: completed handoff must match pure CurtainReveal outer/tray/ambient and remove ambient.");
                for (var i = 0; i < controller.CurrentItemFrames.Count; i++)
                    Require(controller.CurrentItemFrames[i].VisualEquals(
                            curtain.GetItemFrame(handoff, i, controller.CurrentItemFrames.Count, curtainContext)),
                        $"{stage}: icon {i} did not hand off to CurtainReveal.");

                controller.AdvanceForTesting(TimeSpan.FromTicks(transition.Ticks * 2));
                Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating
                        && !controller.IsInputSafe && !Hooked(controller)
                        && scene.Ambient.Children.Count == 1
                        && completed.Count > 0
                        && completed[^1] == (DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Finished),
                    $"{stage}: mixed retarget must settle hidden with no hooks/timers/ambient.");
            }
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
        }
    }

    // ---- Several rapid reversals. ----

    private static void CheckRapidReversals()
    {
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        {
            var stage = $"rapid/{style}";
            var scene = new SyntheticScene(style);
            var baseline = CaptureScene(scene);
            using var controller = scene.CreateController();
            var spec = new DockVisibilityAnimationSpec
            {
                AppearanceKind = DockVisibilityAnimationKind.AuroraFormation,
                RespectReducedMotion = false
            };
            var duration = DurationFor(DockVisibilityAnimationKind.AuroraFormation, spec, style);
            controller.SnapHidden(spec);
            controller.RequestAppear(spec, false);
            var direction = DockVisibilityDirection.Appear;
            for (var i = 0; i < 16; i++)
            {
                var progress = controller.CurrentProgress;
                var remaining = controller.State == DockVisibilityAnimationState.AnimatingAppear ? 1 - progress : progress;
                Require(remaining > 0.001, $"{stage}: reversal {i} has no remaining distance.");
                controller.AdvanceForTesting(ScaleTicks(duration, remaining * 0.1));
                Require(controller.IsAnimating && Hooked(controller), $"{stage}: reversal {i} must remain hooked mid-flight.");
                var before = CaptureFrames(controller);
                var visuals = CaptureSceneVisuals(scene);
                RequireFramesFinite(before, $"{stage} reversal {i}");
                if (direction == DockVisibilityDirection.Appear)
                {
                    controller.RequestDisappear(spec, false);
                    direction = DockVisibilityDirection.Disappear;
                    Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear, $"{stage}: reversal {i} did not hide.");
                }
                else
                {
                    controller.RequestAppear(spec, false);
                    direction = DockVisibilityDirection.Appear;
                    Require(controller.State == DockVisibilityAnimationState.AnimatingAppear, $"{stage}: reversal {i} did not show.");
                }
                RequireFramesEqual(before, controller, $"{stage} reversal {i}");
                RequireSceneVisualsNear(scene, visuals, $"{stage} reversal {i}");
            }
            controller.RequestDisappear(spec, false);
            controller.AdvanceForTesting(TimeSpan.FromTicks(duration.Ticks * 4));
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating && !Hooked(controller),
                $"{stage}: final disappearance must settle cleanly.");
            RequireSceneHidden(scene, $"{stage} hidden");
            controller.RequestAppear(spec, false);
            controller.AdvanceForTesting(TimeSpan.FromTicks(duration.Ticks * 4));
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating && !Hooked(controller),
                $"{stage}: post-rapid appearance must settle cleanly.");
            RequireSceneExact(scene, baseline, $"{stage} visible");
        }
    }

    // ---- Live settings and reduced-motion snaps. ----

    private static void CheckLiveSettingsAndReducedMotion()
    {
        const DockStyle style = DockStyle.Connected;
        var scene = new SyntheticScene(style);
        var baseline = CaptureScene(scene);
        using (var controller = scene.CreateController())
        {
            var glide = new DockVisibilityAnimationSpec
            {
                AppearanceKind = DockVisibilityAnimationKind.Glide,
                RespectReducedMotion = false
            };
            var glideDuration = DurationFor(DockVisibilityAnimationKind.Glide, glide, style);
            controller.SnapHidden(glide);
            controller.RequestAppear(glide, false);
            controller.AdvanceForTesting(ScaleTicks(glideDuration, 0.5));
            var mid = controller.CurrentProgress;
            var frames = CaptureFrames(controller);
            var visuals = CaptureSceneVisuals(scene);
            controller.UpdateSpec(glide with { SpeedPercent = 200 }, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingAppear
                    && controller.EffectiveKind == DockVisibilityAnimationKind.Glide
                    && Near(controller.CurrentProgress, mid),
                "Live speed update must retarget immediately from current progress.");
            RequireFramesEqual(frames, controller, "speed update");
            RequireSceneVisualsNear(scene, visuals, "speed update");
            controller.AdvanceForTesting(ScaleTicks(glideDuration, 0.30));
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !Hooked(controller),
                "Updated 200% speed must settle the remaining half-timeline immediately.");
            RequireSceneExact(scene, baseline, "speed update settled");

            controller.RequestDisappear(glide, false);
            controller.AdvanceForTesting(ScaleTicks(glideDuration, 0.4));
            var mid2 = controller.CurrentProgress;
            frames = CaptureFrames(controller);
            visuals = CaptureSceneVisuals(scene);
            var liquidSpec = new DockVisibilityAnimationSpec
            {
                AppearanceKind = DockVisibilityAnimationKind.LiquidFormation,
                IntensityPercent = 130,
                RespectReducedMotion = false
            };
            controller.UpdateSpec(liquidSpec, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear
                    && controller.EffectiveKind == DockVisibilityAnimationKind.LiquidFormation
                    && Near(controller.CurrentProgress, mid2),
                "Live kind/intensity update must retarget immediately while disappearing.");
            RequireFramesEqual(frames, controller, "kind update");
            RequireSceneVisualsNear(scene, visuals, "kind update");
            controller.AdvanceForTesting(TimeSpan.FromTicks(glideDuration.Ticks * 4));
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !Hooked(controller),
                "Updated kind must settle hidden with no hooks/timers.");
            controller.UpdateSpec(liquidSpec with { AppearanceKind = DockVisibilityAnimationKind.Cascade }, false);
            Require(controller.EffectiveKind == DockVisibilityAnimationKind.Cascade
                    && controller.State == DockVisibilityAnimationState.IdleHidden && !Hooked(controller),
                "Setting updates while hidden must resolve the next effective kind.");
            controller.RequestAppear(liquidSpec with { AppearanceKind = DockVisibilityAnimationKind.Cascade }, false);
            Require(controller.EffectiveKind == DockVisibilityAnimationKind.Cascade && controller.IsAnimating,
                "Next appearance must use the updated kind immediately.");
            controller.AdvanceForTesting(TimeSpan.FromTicks(glideDuration.Ticks * 5));
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !Hooked(controller),
                "Updated appearance must settle visible with no hooks/timers.");
            RequireSceneExact(scene, baseline, "kind update settled");
        }

        var reducedScene = new SyntheticScene(style);
        var reducedBaseline = CaptureScene(reducedScene);
        using (var controller = reducedScene.CreateController())
        {
            var spec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.Glide, RespectReducedMotion = false };
            var duration = DurationFor(DockVisibilityAnimationKind.Glide, spec, style);
            var completed = new List<(DockVisibilityDirection Direction, DockVisibilityAnimationCompletion Completion)>();
            controller.Completed += (direction, completion) => completed.Add((direction, completion));
            controller.SnapHidden(spec);
            controller.RequestAppear(spec, false);
            controller.AdvanceForTesting(ScaleTicks(duration, 0.5));
            completed.Clear();
            controller.SetReducedMotion(true);
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating
                    && controller.IsInputSafe && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Appear, DockVisibilityAnimationCompletion.Cancelled)]),
                "Reduced motion mid-appearance must snap visible and cancel clocks.");
            RequireSceneExact(reducedScene, reducedBaseline, "reduced appear snap");

            completed.Clear();
            controller.RequestDisappear(spec, true);
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Finished)]),
                "Reduced-motion disappearance must snap hidden without hooks/timers.");
            RequireSceneHidden(reducedScene, "reduced disappearance");
            completed.Clear();
            controller.RequestAppear(spec, true);
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Appear, DockVisibilityAnimationCompletion.Finished)]),
                "Reduced-motion appearance must snap visible without hooks/timers.");
            RequireSceneExact(reducedScene, reducedBaseline, "reduced appearance");

            controller.RequestDisappear(spec, false);
            controller.AdvanceForTesting(ScaleTicks(duration, 0.5));
            completed.Clear();
            controller.SetReducedMotion(true);
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Cancelled)]),
                "Reduced motion mid-disappearance must snap hidden.");
            RequireSceneHidden(reducedScene, "reduced hide snap");
            controller.SetReducedMotion(false);
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating,
                "Disabling reduced motion must not restart an endpoint.");

            controller.RequestAppear(spec, false);
            controller.AdvanceForTesting(ScaleTicks(duration, 0.5));
            controller.CancelKeepCurrentFrame();
            completed.Clear();
            controller.SetReducedMotion(true);
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && !controller.IsAnimating && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Appear, DockVisibilityAnimationCompletion.Cancelled)]),
                "Reduced motion on a frozen appearance must snap visible.");
            RequireSceneExact(reducedScene, reducedBaseline, "reduced frozen snap");

            controller.SetReducedMotion(false);
            controller.RequestDisappear(spec, false);
            controller.AdvanceForTesting(ScaleTicks(duration, 0.4));
            completed.Clear();
            controller.UpdateSpec(spec, true);
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && !controller.IsAnimating && !Hooked(controller)
                    && completed.SequenceEqual([(DockVisibilityDirection.Disappear, DockVisibilityAnimationCompletion.Cancelled)]),
                "Reduced motion setting update during disappearance must snap hidden.");
            controller.Dispose();
        }

        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        dock.ApplyLaunchReducedMotion(false);
        dock.SetGames(Games);
        Layout(dock);
        var ids = Games.Select(game => game.Id).ToArray();
        var dockBaseline = CaptureDockSnapshot(dock, ids);
        var glideSpec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.Glide, RespectReducedMotion = false };
        dock.VisibilityAnimation = glideSpec;
        dock.PrepareForShow(glideSpec, false);
        Require(dock.VisibilityController.EffectiveKind == DockVisibilityAnimationKind.Glide, "Prepared DockView must resolve Glide.");
        var dockDuration = DurationFor(DockVisibilityAnimationKind.Glide, glideSpec, dock.TrayStyle);
        dock.RequestShowDock(glideSpec, false);
        dock.VisibilityController.AdvanceForTesting(ScaleTicks(dockDuration, 0.5));
        var dockFrames = CaptureFrames(dock.VisibilityController);
        var liquidViewSpec = new DockVisibilityAnimationSpec
        {
            AppearanceKind = DockVisibilityAnimationKind.LiquidFormation,
            SpeedPercent = 200,
            IntensityPercent = 130,
            RespectReducedMotion = false
        };
        dock.VisibilityAnimation = liquidViewSpec;
        Require(dock.VisibilityAnimation.Equals(DockVisibilityAnimationSpec.Normalize(liquidViewSpec))
                && dock.VisibilityController.EffectiveKind == DockVisibilityAnimationKind.LiquidFormation
                && dock.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingAppear
                && Near(dock.VisibilityProgress, 0.5),
            "DockView.VisibilityAnimation assignment must apply live during animation.");
        RequireFramesEqual(dockFrames, dock.VisibilityController, "DockView live update");
        dock.SetVisibilityReducedMotion(true);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                && Near(dock.VisibilityProgress, 1) && !dock.IsVisibilityAnimating && dock.IsVisibilityInputSafe
                && !Hooked(dock.VisibilityController),
            "DockView reduced motion during appearance must snap visible.");
        RequireDockSnapshot(dock, ids, dockBaseline, "DockView reduced show");
        Require(dock.RequestHideDock(liquidViewSpec, true), "DockView reduced hide must resolve immediately.");
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                && dock.IsVisibilityFullyHidden && !dock.IsVisibilityPresent && !dock.IsVisibilityInputSafe
                && !dock.IsVisibilityAnimating && !Hooked(dock.VisibilityController)
                && dock.GetInteractiveBoundsForVisibility().Count == 0
                && dock.GetVisibilityRegionBoundsForHosting().Count == 0,
            "DockView reduced hide must snap hidden with no bounds/hooks/timers.");
        dock.RequestShowDock(liquidViewSpec, true);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                && !dock.IsVisibilityAnimating && dock.IsVisibilityInputSafe
                && dock.GetInteractiveBoundsForVisibility().Count > 0 && !Hooked(dock.VisibilityController),
            "DockView reduced show must snap visible with no hooks/timers.");
        RequireDockSnapshot(dock, ids, dockBaseline, "DockView reduced hide/show");
    }

    // ---- Partial-state input gate. ----

    private static void CheckPartialInputGate()
    {
        const DockStyle style = DockStyle.Separate;
        var threshold = Math.Clamp(
            DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.Cascade).EarlyInputProgressThreshold,
            0.5, 1.0);
        var spec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.Cascade, RespectReducedMotion = false };
        var duration = DurationFor(DockVisibilityAnimationKind.Cascade, spec, style);
        var scene = new SyntheticScene(style);
        using (var controller = scene.CreateController())
        {
            controller.SnapHidden(spec);
            Require(!controller.IsInputSafe, "Hidden controller must reject input.");
            controller.RequestAppear(spec, false);
            Require(!controller.IsInputSafe, "Appearance at progress 0 must reject input.");
            if (threshold > 0.55)
            {
                controller.AdvanceForTesting(ScaleTicks(duration, Math.Min(0.9, threshold - 0.04)));
                Require(!controller.IsInputSafe, $"Input must remain gated below threshold {threshold:0.00}.");
            }
            if (threshold < 0.99)
            {
                controller.AdvanceForTesting(ScaleTicks(duration, Math.Min(0.98, threshold + 0.02) - controller.CurrentProgress));
                Require(controller.IsInputSafe, $"Input must open above threshold {threshold:0.00}.");
                controller.RequestDisappear(spec, false);
                Require(controller.State == DockVisibilityAnimationState.AnimatingDisappear && !controller.IsInputSafe,
                    "Disappearance must gate input immediately.");
            }
        }

        var frozenScene = new SyntheticScene(style);
        using (var controller = frozenScene.CreateController())
        {
            controller.SnapHidden(spec);
            controller.RequestAppear(spec, false);
            controller.AdvanceForTesting(ScaleTicks(duration, 0.2));
            controller.CancelKeepCurrentFrame();
            Require(controller.State == DockVisibilityAnimationState.IdleIntermediate
                    && !controller.IsAnimating && !controller.IsInputSafe && !Hooked(controller),
                "Frozen partial must remain non-interactive with no hooks/timers.");
            var frozen = controller.CurrentProgress;
            controller.RequestAppear(spec, false);
            Require(controller.State == DockVisibilityAnimationState.AnimatingAppear
                    && Near(controller.CurrentProgress, frozen) && !controller.IsInputSafe,
                "Resuming a frozen partial must retain progress and input gating.");
            controller.AdvanceForTesting(TimeSpan.FromTicks(duration.Ticks * 3));
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && controller.IsInputSafe && !Hooked(controller),
                "Settled visible controller must accept input.");
            controller.Dispose();
            Require(!controller.IsInputSafe, "Disposed controller must reject input.");
        }

        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        dock.ApplyLaunchReducedMotion(false);
        dock.SetGames(Games);
        Layout(dock);
        var dockSpec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.Cascade, RespectReducedMotion = false };
        var dockDuration = DurationFor(DockVisibilityAnimationKind.Cascade, dockSpec, dock.TrayStyle);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent
                && dock.GetInteractiveBoundsForVisibility().Count > 0,
            "Settled DockView must be present and input-safe.");
        dock.PrepareForShow(dockSpec, false);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                && dock.IsVisibilityFullyHidden && !dock.IsVisibilityPresent && !dock.IsVisibilityInputSafe
                && dock.GetInteractiveBoundsForVisibility().Count == 0
                && dock.GetVisibilityRegionBoundsForHosting().Count == 0 && !Hooked(dock.VisibilityController),
            "Prepared hidden DockView must reject input and expose no bounds.");
        dock.RequestShowDock(dockSpec, false);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingAppear && !dock.IsVisibilityInputSafe,
            "DockView appearance at progress 0 must gate input.");
        dock.VisibilityController.AdvanceForTesting(ScaleTicks(dockDuration, Math.Min(0.9, threshold - 0.04)));
        Require(!dock.IsVisibilityInputSafe, "DockView input must remain gated below threshold.");
        if (threshold < 0.98)
        {
            dock.VisibilityController.AdvanceForTesting(
                ScaleTicks(dockDuration, Math.Min(0.98, threshold + 0.02) - dock.VisibilityController.CurrentProgress));
            Require(dock.IsVisibilityInputSafe && dock.IsVisibilityPresent, "DockView input must open above threshold.");
            Require(dock.RequestHideDock(dockSpec, false), "DockView hide must be accepted without launch ownership.");
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingDisappear && !dock.IsVisibilityInputSafe,
                "DockView disappearance must gate input.");
            dock.CancelVisibilityAnimationKeepFrame();
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleIntermediate
                    && !dock.IsVisibilityPresent && !dock.IsVisibilityFullyHidden && !dock.IsVisibilityInputSafe
                    && !dock.IsVisibilityAnimating && dock.GetInteractiveBoundsForVisibility().Count == 0
                    && dock.GetVisibilityRegionBoundsForHosting().Count > 0 && !Hooked(dock.VisibilityController),
                "Frozen DockView partial must be non-interactive, still painted, and at rest.");
            dock.CompleteVisibilityToVisible();
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                    && dock.IsVisibilityInputSafe && dock.GetInteractiveBoundsForVisibility().Count > 0
                    && !Hooked(dock.VisibilityController),
                "Completing to visible must restore input and cleanup.");
        }
    }

    // ---- Endpoint snaps, cancel/reset/unload and dispose cleanup. ----

    private static void CheckCleanupAndRestAtEndpoints()
    {
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        foreach (var kind in Enum.GetValues<DockVisibilityAnimationKind>())
        {
            var stage = $"cleanup/{kind}/{style}";
            var scene = new SyntheticScene(style);
            var baseline = CaptureScene(scene);
            using var controller = scene.CreateController();
            RequireRest(controller, $"{stage} constructed");
            var events = 0;
            controller.FrameApplied += () => events++;
            controller.ApplyFrameForCurrentTime();
            Require(events == 0, $"{stage}: idle controller emitted a frame.");
            var spec = new DockVisibilityAnimationSpec { AppearanceKind = kind, RespectReducedMotion = false };
            controller.SnapHidden(spec);
            Require(controller.State == DockVisibilityAnimationState.IdleHidden && Near(controller.CurrentProgress, 0)
                    && !controller.IsAnimating && !controller.IsInputSafe && !Hooked(controller)
                    && controller.CurrentAmbientFrame.IsInactive && scene.Ambient.Children.Count == 1
                    && VisualOf(scene.Outer).Opacity <= Eps,
                $"{stage}: SnapHidden must apply the hidden endpoint without ambient/hooks/timers.");
            var hiddenOuter = VisualOf(scene.Outer);
            var beforeEvents = events;
            controller.ApplyFrameForCurrentTime();
            Require(events == beforeEvents && VisualNear(VisualOf(scene.Outer), hiddenOuter, ExactTolerance),
                $"{stage}: hidden controller must emit zero frames at rest.");
            controller.SnapVisible();
            Require(controller.State == DockVisibilityAnimationState.IdleVisible && Near(controller.CurrentProgress, 1)
                    && !controller.IsAnimating && controller.IsInputSafe && !Hooked(controller)
                    && controller.CurrentFrame.IsVisibleIdentity && controller.CurrentTrayFrame.HasIdentityVisual
                    && controller.CurrentItemFrames.All(frame => frame.IsVisibleIdentity)
                    && controller.CurrentAmbientFrame.IsInactive,
                $"{stage}: SnapVisible must apply the identity endpoint without ambient/hooks/timers.");
            RequireSceneExact(scene, baseline, $"{stage} SnapVisible");
            var visibleOuter = VisualOf(scene.Outer);
            beforeEvents = events;
            controller.ApplyFrameForCurrentTime();
            Require(events == beforeEvents && VisualNear(VisualOf(scene.Outer), visibleOuter, ExactTolerance),
                $"{stage}: visible controller must emit zero frames at rest.");
        }

        var prior = new SyntheticScene(DockStyle.Separate, withPriorState: true);
        var priorBaseline = CaptureScene(prior);
        var priorSpec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.AuroraFormation, RespectReducedMotion = false };
        var priorDuration = DurationFor(DockVisibilityAnimationKind.AuroraFormation, priorSpec, DockStyle.Separate);
        var priorController = prior.CreateController();
        try
        {
            priorController.SnapHidden(priorSpec);
            priorController.RequestAppear(priorSpec, false);
            priorController.AdvanceForTesting(ScaleTicks(priorDuration, 0.35));
            Require(priorController.IsAnimating && Hooked(priorController) && prior.Ambient.Children.Count > 1,
                "Prior-state fixture must be mid-flight with ambient/hooks.");
            Require(!ElementMatches(prior.Outer, priorBaseline.Outer), "Prior-state fixture must change the outer layer.");
            var frozen = CaptureFrames(priorController);
            var frozenVisuals = CaptureSceneVisuals(prior);
            priorController.CancelKeepCurrentFrame();
            Require(priorController.State == DockVisibilityAnimationState.IdleIntermediate
                    && !priorController.IsAnimating && !priorController.IsInputSafe && !Hooked(priorController),
                "CancelKeepCurrentFrame must freeze non-interactive with no hooks/timers.");
            RequireFramesEqual(frozen, priorController, "frozen");
            RequireSceneVisualsNear(prior, frozenVisuals, "frozen");
            Require(prior.Ambient.Children.Count > 1, "Frozen partial must retain rendered ambient.");
            var frozenEvents = 0;
            priorController.FrameApplied += () => frozenEvents++;
            Require(!priorController.AdvanceForTesting(priorDuration), "Frozen controller must not advance.");
            priorController.ApplyFrameForCurrentTime();
            Require(frozenEvents == 0, "Frozen controller must emit zero frames at rest.");
            priorController.CancelToVisible();
            Require(priorController.State == DockVisibilityAnimationState.IdleVisible && !priorController.IsAnimating
                    && !Hooked(priorController),
                "CancelToVisible must restore idle visible with no hooks/timers.");
            RequireSceneExact(prior, priorBaseline, "CancelToVisible");

            priorController.SnapHidden(priorSpec);
            priorController.RequestAppear(priorSpec, false);
            priorController.AdvanceForTesting(ScaleTicks(priorDuration, 0.5));
            Require(priorController.IsAnimating && prior.Ambient.Children.Count > 1, "Reset fixture must be mid-flight.");
            priorController.ResetForUnload();
            Require(priorController.State == DockVisibilityAnimationState.IdleHidden && Near(priorController.CurrentProgress, 0)
                    && !priorController.IsAnimating && !priorController.IsInputSafe && !Hooked(priorController)
                    && priorController.CurrentItemFrames.Count == 0
                    && priorController.CurrentAmbientFrame.IsInactive && prior.Ambient.Children.Count == 1,
                "ResetForUnload must stop hooks/timers and clear state/ambient while hidden.");
            RequireSceneExact(prior, priorBaseline, "ResetForUnload");
            Require(!priorController.AdvanceForTesting(priorDuration), "Reset controller must not advance while hidden.");

            priorController.RequestAppear(priorSpec, false);
            Require(priorController.State == DockVisibilityAnimationState.AnimatingAppear && Hooked(priorController),
                "Reset controller must be reusable.");
            priorController.AdvanceForTesting(TimeSpan.FromTicks(priorDuration.Ticks * 3));
            Require(priorController.State == DockVisibilityAnimationState.IdleVisible && !Hooked(priorController),
                "Post-reset appearance must settle visible.");
            RequireSceneExact(prior, priorBaseline, "post-reset visible");

            priorController.RequestDisappear(priorSpec, false);
            priorController.AdvanceForTesting(ScaleTicks(priorDuration, 0.4));
            priorController.Dispose();
            Require(priorController.State == DockVisibilityAnimationState.IdleHidden && Near(priorController.CurrentProgress, 0)
                    && !priorController.IsAnimating && !priorController.IsInputSafe && !Hooked(priorController)
                    && priorController.CurrentItemFrames.Count == 0
                    && priorController.CurrentAmbientFrame.IsInactive && prior.Ambient.Children.Count == 1,
                "Dispose must stop hooks/timers and clear state/ambient while non-interactive.");
            RequireSceneExact(prior, priorBaseline, "Dispose");
            var disposedFrame = priorController.CurrentFrame;
            priorController.CancelToVisible();
            priorController.RequestAppear(priorSpec, false);
            priorController.SnapVisible();
            priorController.SetReducedMotion(true);
            Require(priorController.State == DockVisibilityAnimationState.IdleHidden && !priorController.IsAnimating
                    && !Hooked(priorController) && priorController.CurrentFrame.VisualEquals(disposedFrame)
                    && !priorController.AdvanceForTesting(priorDuration),
                "Disposed controller must ignore later calls with zero frames/timers.");
            RequireSceneExact(prior, priorBaseline, "Disposed no-op calls");
        }
        finally
        {
            priorController.Dispose();
        }
    }

    // ---- Liquid Formation narrow tray regression (1..3 icons, full/fallback GPU). ----

    private static void CheckLiquidFormationNarrowTray()
    {
        var definition = DockVisibilityAnimationCatalog.GetOrFallback(DockVisibilityAnimationKind.LiquidFormation);
        var spec = new DockVisibilityAnimationSpec
        {
            AppearanceKind = DockVisibilityAnimationKind.LiquidFormation,
            RespectReducedMotion = false
        };
        var contexts = new (string Name, bool HighContrast, bool Liquid)[]
        {
            ("full", false, true),
            ("fallback-gpu", false, false),
            ("fallback-hc", true, true)
        };
        foreach (var iconSize in new[] { UserSettings.MinimumDockIconSize, UserSettings.DefaultDockIconSize })
        foreach (var count in new[] { 1, 2, 3 })
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        {
            var metrics = DockMetrics.ForIconSize(iconSize);
            var trayWidth = DockLayout.RestWidth(count, metrics) + 16; // 8 DIP Dock tray padding per side.
            var trayHeight = iconSize + 16;
            var tray = new Rect(20, 40, trayWidth, trayHeight);
            var geometry = new DockVisibilityGeometrySnapshot(
                new Rect(0, 0, Math.Max(440, trayWidth + 80), trayHeight + 80), tray, style)
            { TrayBounds = tray };
            foreach (var (name, highContrast, liquid) in contexts)
            {
                var stage = $"liquid-narrow/{name}/{count}@{iconSize}/{style}";
                var context = CreateContext(DockVisibilityAnimationKind.LiquidFormation,
                    DockVisibilityDirection.Appear, spec, geometry, highContrast, liquid);
                for (var i = 0; i <= 20; i++)
                {
                    var progress = i / 20.0;
                    var outer = definition.GetFrame(progress, context);
                    RequireFinite(outer, $"{stage} outer@{progress}");
                    Require(Near(outer.ScaleX, 1) && Near(outer.ScaleY, 1)
                            && Near(outer.SkewX, 0) && Near(outer.SkewY, 0) && Near(outer.Rotation, 0),
                        $"{stage}: outer layer must remain 1:1 crisp at {progress}.");
                    var trayFrame = definition.GetTrayFrame(progress, context);
                    RequireFinite(trayFrame, $"{stage} tray@{progress}");
                    Require(double.IsFinite(trayFrame.Transform.ScaleX) && trayFrame.Transform.ScaleX > 0
                            && double.IsFinite(trayFrame.Transform.ScaleY) && trayFrame.Transform.ScaleY > 0,
                        $"{stage}: narrow tray must keep finite positive scale at {progress} (got {trayFrame.Transform.ScaleX},{trayFrame.Transform.ScaleY}).");
                    var ambient = definition.GetAmbientFrame(progress, context);
                    RequireFinite(ambient, $"{stage} ambient@{progress}");
                    if (progress > 0 && progress < 1)
                    {
                        Require(trayFrame.SoftBlurRadius <= 0.05
                                && ambient.Kind == DockVisibilityAmbientKind.None
                                && ambient.IsInactive,
                            $"{stage}: redesigned Liquid Formation must stay blur-free and ambient-free at {progress}.");
                        if (highContrast)
                            Require(trayFrame.SheenOpacity <= 0.001,
                                $"{stage}: high contrast must suppress liquid sheen.");
                    }
                }
                if (!highContrast)
                    Require(definition.GetTrayFrame(0.55, context).SheenOpacity > 0.001,
                        $"{stage}: non-high-contrast Liquid Formation must emit subtle tray sheen.");
                var anyAnimatedIcon = false;
                for (var index = 0; index < count; index++)
                {
                    var item = definition.GetItemFrame(0.5, index, count, context);
                    RequireFinite(item, $"{stage} item[{index}]@0.5");
                    Require(item.ScaleX is >= 0.92 and <= 1 && Near(item.ScaleX, item.ScaleY)
                            && Near(item.SkewX, 0) && Near(item.SkewY, 0)
                            && Near(item.Rotation, 0) && item.Clip is null
                            && definition.GetItemFrame(1, index, count, context).IsVisibleIdentity,
                        $"{stage}: icon {index} must scale uniformly and settle at 1:1 on narrow trays.");
                    anyAnimatedIcon |= !item.HasIdentityVisual;
                }
                Require(anyAnimatedIcon, $"{stage}: icons must still animate on narrow trays.");
            }
        }
    }

    // ---- Explicit SoftwareOnly capability regression. ----

    private static void CheckSoftwareRenderingFallback()
    {
        var previousRenderMode = RenderOptions.ProcessRenderMode;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = null;
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            Require(!DockVisibilityAnimationController.IsLiquidMorphAvailable(),
                "Explicit SoftwareOnly rendering must disable tray blur/liquid capability independently of the reported WPF tier.");

            const DockStyle style = DockStyle.Connected;
            foreach (var kind in new[]
                     {
                         DockVisibilityAnimationKind.AuroraFormation,
                         DockVisibilityAnimationKind.LiquidFormation
                     })
            {
                var stage = $"software/{kind}";
                var scene = new SyntheticScene(style);
                using var controller = scene.CreateController();
                var spec = new DockVisibilityAnimationSpec { AppearanceKind = kind, RespectReducedMotion = false };
                controller.SnapHidden(spec);
                controller.RequestAppear(spec, false);
                controller.AdvanceForTesting(ScaleTicks(DurationFor(kind, spec, style), 0.25));
                Require(controller.IsAnimating && controller.State == DockVisibilityAnimationState.AnimatingAppear,
                    $"{stage}: fixture must be mid-flight.");
                Require(controller.CurrentTrayFrame.SoftBlurRadius <= 0.05
                        && scene.Tray.Effect is null,
                    $"{stage}: SoftwareOnly must not attach a tray BlurEffect.");

                if (kind == DockVisibilityAnimationKind.AuroraFormation)
                {
                    Require(!controller.CurrentAmbientFrame.IsInactive
                            && controller.CurrentAmbientFrame.Kind == DockVisibilityAmbientKind.AuroraGlow
                            && scene.Ambient.Children.Count > 1,
                        $"{stage}: lightweight Aurora ambient must remain active in SoftwareOnly.");
                }
                else
                {
                    Require(controller.CurrentAmbientFrame.IsInactive
                            && controller.CurrentAmbientFrame.Kind == DockVisibilityAmbientKind.None
                            && scene.Ambient.Children.Count == 1,
                        $"{stage}: redesigned Liquid Formation must stay ambient-free in SoftwareOnly.");
                }
            }
        }
        finally
        {
            RenderOptions.ProcessRenderMode = previousRenderMode;
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
        }
    }

    // ---- Live Dock material-preserving layers in both styles. ----

    private static void CheckDockMaterialPreservation()
    {
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
            dock.ApplyLaunchReducedMotion(false);
            dock.SetGames(Games);
            Layout(dock);
            var ids = Games.Select(game => game.Id).ToArray();
            Require(ids.All(id => dock.RealizedGameIds.Contains(id)), "Material fixture must realize every icon.");
            var visibilityHost = (FrameworkElement)dock.FindName("DockVisibilityHost")!;
            var tray = (FrameworkElement)dock.FindName("Tray")!;
            var trayHost = (FrameworkElement)dock.FindName("TrayVisibilityHost")!;
            var traySurface = (Border)dock.FindName("TraySurface")!;
            var trayOutline = (Border)dock.FindName("TrayOutline")!;
            var ambientHost = (Panel)dock.FindName("VisibilityAmbientHost")!;
            dock.ShadowEnabled = true;
            dock.ShadowOpacity = 0.4;

            foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
            {
                dock.TrayStyle = style;
                dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Acrylic };
                Layout(dock);
                var baseline = CaptureDockSnapshot(dock, ids);
                Require(traySurface.Background is not null, $"{style}: material fixture must have a tray material.");
                var textEffects = Descendants<TextBlock>(dock).Select(text => (Text: text, Effect: text.Effect)).ToArray();
                var baselineTrayHostChildren = ((Panel)trayHost).Children.Count;

                foreach (var kind in MaterialLayerKinds)
                {
                    var stage = $"material/{kind}/{style}";
                    var spec = new DockVisibilityAnimationSpec { AppearanceKind = kind, RespectReducedMotion = false };
                    var duration = DurationFor(kind, spec, style);
                    var restContour = dock.CurrentRenderSnapshot!.Contour.TopContour;
                    dock.VisibilityAnimation = spec;
                    dock.PrepareForShow(spec, false);
                    dock.RequestShowDock(spec, false);
                    dock.VisibilityController.AdvanceForTesting(ScaleTicks(duration, 0.25));
                    Require(dock.IsVisibilityAnimating && dock.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingAppear
                            && !dock.IsVisibilityInputSafe,
                        $"{stage}: appearance must be mid-flight and input-gated at 25%.");
                    Require(!IsIdentityVisual(VisualOf(visibilityHost)),
                        $"{stage}: outer visibility host must carry the transition.");
                    if (kind == DockVisibilityAnimationKind.AuroraFormation)
                    {
                        Require(!IsIdentityVisual(VisualOf(trayHost)),
                            $"{stage}: the tray must carry the Aurora material transition.");
                        Require(ambientHost.Children.Count > baseline.AmbientHost.Children.Length,
                            $"{stage}: Aurora Formation must mount its isolated ambient layer.");
                    }
                    else
                    {
                        Require(!dock.CurrentRenderSnapshot!.Contour.TopContour.SequenceEqual(restContour),
                            $"{stage}: Liquid Formation must morph the rendered contour.");
                        dock.VisibilityController.AdvanceForTesting(ScaleTicks(duration, 0.30));
                        Require(ambientHost.Children.Count == baseline.AmbientHost.Children.Length,
                            $"{stage}: redesigned Liquid Formation must not mount an ambient layer.");
                        Require(IsIdentityVisual(VisualOf(trayHost)) && trayHost.Effect is null
                                && ((Panel)trayHost).Children.Count
                                    == baselineTrayHostChildren + (SystemParameters.HighContrast ? 0 : 1),
                            $"{stage}: only the silhouette-clipped sheen may be added to the tray.");
                    }
                    if (!SystemParameters.HighContrast)
                    {
                        if (kind == DockVisibilityAnimationKind.LiquidFormation)
                            Require(trayHost.Effect is null,
                                $"{stage}: redesigned Liquid Formation must not attach a tray BlurEffect.");
                        else if (kind == DockVisibilityAnimationKind.AuroraFormation)
                            Require(trayHost.Effect is BlurEffect,
                                $"{stage}: full-capability Aurora tray must apply the tray-only soft blur effect.");
                    }

                    RequireElementExact(CaptureElementState(tray), baseline.Tray, $"{stage} tray");
                    RequireElementExact(CaptureElementState(traySurface), baseline.TraySurface, $"{stage} tray surface");
                    RequireElementExact(CaptureElementState(trayOutline), baseline.TrayOutline, $"{stage} tray outline");
                    Require(ReferenceEquals(traySurface.Background, baseline.TraySurface.Background)
                            && ReferenceEquals(tray.Effect, baseline.Tray.Effect)
                            && traySurface.CornerRadius == baseline.TraySurface.CornerRadius,
                        $"{stage}: tray material/shadow/radius must be preserved during animation.");
                    foreach (var icon in baseline.Icons)
                    {
                        var button = IconFor(dock, icon.Id);
                        var content = (FrameworkElement)button.Template.FindName("LaunchContentHost", button)!;
                        var face = (Border)button.Template.FindName("Face", button)!;
                        Require(ReferenceEquals(button.RenderTransform, icon.ButtonTransform),
                            $"{stage}: icon magnification transform changed for {icon.Id}.");
                        RequireElementExact(CaptureElementState(content), icon.Content, $"{stage} content {icon.Id}");
                        Require(ReferenceEquals(face.Clip, icon.FaceClip)
                                && ReferenceEquals(face.RenderTransform, icon.FaceTransform)
                                && face.Effect is null,
                            $"{stage}: icon face must not receive tray effects for {icon.Id}.");
                    }
                    foreach (var (text, effect) in textEffects)
                        Require(ReferenceEquals(text.Effect, effect) && text.Effect is null,
                            $"{stage}: text must not receive the tray-only visibility effect.");

                    dock.CompleteVisibilityToVisible();
                    Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                            && !dock.IsVisibilityAnimating && dock.IsVisibilityInputSafe
                            && !Hooked(dock.VisibilityController),
                        $"{stage}: completion must settle visible with no hooks/timers.");
                    RequireDockSnapshot(dock, ids, baseline, $"{stage} cleanup");
                }
            }

            // Legacy background settings must not suppress the current renderer silhouette.
            dock.BackgroundSpec = DockBackgroundSpec.Default with { Kind = DockBackgroundKind.Transparent };
            Layout(dock);
            var transparentBaseline = CaptureDockSnapshot(dock, ids);
            var auroraSpec = new DockVisibilityAnimationSpec
            {
                AppearanceKind = DockVisibilityAnimationKind.AuroraFormation,
                RespectReducedMotion = false
            };
            dock.VisibilityAnimation = auroraSpec;
            dock.PrepareForShow(auroraSpec, false);
            dock.RequestShowDock(auroraSpec, false);
            dock.VisibilityController.AdvanceForTesting(
                ScaleTicks(DurationFor(DockVisibilityAnimationKind.AuroraFormation, auroraSpec, dock.TrayStyle), 0.25));
            Require(SystemParameters.HighContrast
                    ? ((Panel)trayHost).Children.Count == transparentBaseline.TrayHost.Children.Length
                    : ((Panel)trayHost).Children.OfType<Border>().Any(border => border.Clip is not null),
                "Liquid surface sheen must use its silhouette independently of hidden legacy background settings.");
            if (SystemParameters.HighContrast)
                Require(trayHost.Effect is null,
                    "High-contrast transparent tray must omit both tray sheen and blur.");
            else
                Require(trayHost.Effect is BlurEffect,
                    "Transparent tray must keep tray-only blur gate tied to GPU capability.");
            dock.CompleteVisibilityToVisible();
            RequireDockSnapshot(dock, ids, transparentBaseline, "transparent capability cleanup");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
        }
    }

    // ---- Live DockView unload/loaded and suspension cleanup. ----

    private static void CheckDockLifecycleCleanup()
    {
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        DockView dock = null!;
        var loaded = false;
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
            dock.ApplyLaunchReducedMotion(false);
            dock.SetGames(Games);
            Layout(dock);
            var ids = Games.Select(game => game.Id).ToArray();
            var visibilityHost = (FrameworkElement)dock.FindName("DockVisibilityHost")!;
            var ambientHost = (Panel)dock.FindName("VisibilityAmbientHost")!;
            var spec = new DockVisibilityAnimationSpec { AppearanceKind = DockVisibilityAnimationKind.AuroraFormation, RespectReducedMotion = false };
            var duration = DurationFor(DockVisibilityAnimationKind.AuroraFormation, spec, dock.TrayStyle);
            dock.VisibilityAnimation = spec;
            var baseline = CaptureDockSnapshot(dock, ids);

            dock.PrepareForShow(spec, false);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                    && dock.IsVisibilityFullyHidden && !Hooked(dock.VisibilityController),
                "Prepared lifecycle fixture must be hidden at rest.");
            dock.RequestShowDock(spec, false);
            dock.VisibilityController.AdvanceForTesting(ScaleTicks(duration, 0.35));
            Require(dock.IsVisibilityAnimating && ambientHost.Children.Count > 0 && !IsIdentityVisual(VisualOf(visibilityHost)),
                "Unload fixture must be mid-appearance with ambient/outer layers active.");
            InvokeDockLifecycle(dock, "DockView_Unloaded");
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                    && dock.IsVisibilityFullyHidden && !dock.IsVisibilityPresent && !dock.IsVisibilityInputSafe
                    && !dock.IsVisibilityAnimating && dock.VisibilityVisibleBounds.IsEmpty
                    && dock.GetInteractiveBoundsForVisibility().Count == 0
                    && dock.GetVisibilityRegionBoundsForHosting().Count == 0
                    && !Hooked(dock.VisibilityController) && ambientHost.Children.Count == 0
                    && dock.VisibilityController.CurrentItemFrames.Count == 0
                    && dock.VisibilityController.CurrentAmbientFrame.IsInactive,
                "DockView unload must cancel and restore layers with no ambient/hooks/timers/bounds.");
            RequireDockSnapshot(dock, ids, baseline, "DockView unload");
            Require(!dock.VisibilityController.AdvanceForTesting(duration), "Unloaded controller must be at rest.");

            InvokeDockLifecycle(dock, "DockView_Loaded");
            loaded = true;
            Layout(dock);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                    && !dock.IsVisibilityAnimating && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent
                    && dock.GetInteractiveBoundsForVisibility().Count > 0
                    && !Hooked(dock.VisibilityController) && ambientHost.Children.Count == 0,
                "DockView reload must restore visible interaction with no hooks/timers.");
            RequireDockSnapshot(dock, ids, baseline, "DockView loaded");

            dock.PrepareForShow(spec, false);
            dock.RequestShowDock(spec, false);
            dock.VisibilityController.AdvanceForTesting(ScaleTicks(duration, 0.35));
            Require(dock.IsVisibilityAnimating && ambientHost.Children.Count > 0,
                "Suspension fixture must be mid-appearance with ambient.");
            dock.SetSuspended(true);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                    && dock.IsVisibilityFullyHidden && !dock.IsVisibilityPresent && !dock.IsVisibilityInputSafe
                    && !dock.IsVisibilityAnimating && ambientHost.Children.Count == 0
                    && !Hooked(dock.VisibilityController)
                    && dock.GetInteractiveBoundsForVisibility().Count == 0,
                "Suspension mid-appearance must snap hidden and stop ambient/hooks/timers.");
            Require(!dock.VisibilityController.AdvanceForTesting(duration), "Suspended controller must be at rest.");
            dock.SetSuspended(false);
            Layout(dock);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                    && !dock.IsVisibilityAnimating && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent
                    && dock.GetInteractiveBoundsForVisibility().Count > 0
                    && ambientHost.Children.Count == 0 && !Hooked(dock.VisibilityController),
                "Resuming DockView must restore the visible interactive state with no hooks/timers.");
            RequireDockSnapshot(dock, ids, baseline, "DockView resumed");
            InvokeDockLifecycle(dock, "DockView_Unloaded");
            loaded = false;
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleHidden
                    && !dock.IsVisibilityAnimating && !Hooked(dock.VisibilityController),
                "Final unload must leave the visibility controller hidden at rest.");
        }
        finally
        {
            if (loaded)
            {
                try { InvokeDockLifecycle(dock, "DockView_Unloaded"); }
                catch { /* Preserve the original failure. */ }
            }
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
        }
    }

    // ---- Live Settings previews must never look like a host hide. ----

    private static void CheckPreviewNeverReportsHidden()
    {
        // A window source without WS_VISIBLE makes the view IsVisible without showing anything.
        using var source = new HwndSource(new HwndSourceParameters("Game Shelf preview check", 640, 300) { WindowStyle = 0 });
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false };
        source.RootVisual = dock;
        using var adapter = new DockDesktopContentView(dock);
        dock.ApplyLaunchReducedMotion(false);
        dock.SetGames(Games);
        Layout(dock);
        try
        {
            var draft = new UserSettings
            {
                DockAppearanceAnimation = DockVisibilityAnimationKind.Glide,
                DockDisappearanceAnimation = DockVisibilityAnimationKind.Glide,
                DockRespectReducedMotion = false
            };
            var rendererHid = false;
            var hostToldHidden = false;
            adapter.VisibilityStateChanged += (_, _) =>
            {
                rendererHid |= dock.IsVisibilityFullyHidden;
                hostToldHidden |= adapter.IsVisibilityFullyHidden;
            };

            dock.PreviewAnimation(draft, DockVisibilityDirection.Appear);
            Require(rendererHid && dock.IsAnimationPreviewPlaying && dock.IsVisibilityAnimating,
                "Appearance preview must play from the hidden frame.");
            dock.VisibilityController.AdvanceForTesting(TimeSpan.FromSeconds(30));
            Require(!hostToldHidden && !dock.IsAnimationPreviewPlaying && adapter.IsVisibilityInputReady,
                "Appearance preview must finish visible without a host hide.");

            rendererHid = false;
            dock.PreviewAnimation(draft, DockVisibilityDirection.Disappear);
            dock.VisibilityController.AdvanceForTesting(TimeSpan.FromSeconds(30));
            Require(rendererHid && dock.IsVisibilityFullyHidden && dock.IsAnimationPreviewPlaying
                    && !hostToldHidden && !adapter.IsVisibilityFullyHidden,
                "The hidden hold of a disappearance preview must not make the host hide its window.");

            // Choosing another animation during the hold plays it at once and ends visible.
            dock.PreviewAnimation(draft, DockVisibilityDirection.Appear);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.AnimatingAppear,
                "A new appearance preview must start during the hidden hold.");
            dock.VisibilityController.AdvanceForTesting(TimeSpan.FromSeconds(30));
            Require(!hostToldHidden && adapter.IsVisibilityInputReady, "Replaced preview must finish visible.");

            dock.ForceHideDockImmediate();
            Require(adapter.IsVisibilityFullyHidden, "A real hide must still reach the host.");
            dock.CompleteVisibilityToVisible();
        }
        finally
        {
            dock.CancelAnimationPreview();
            source.RootVisual = null;
        }
    }

    // ---- Fixtures and focused helpers. ----

    private sealed class SyntheticScene
    {
        public Grid Outer { get; } = new();
        public Grid Tray { get; } = new();
        public Border TraySurface { get; } = new() { Background = Brushes.SlateGray };
        public FrameworkElement[] Items { get; } = [new Grid(), new Grid(), new Grid()];
        public Grid Ambient { get; } = new();
        public Border AmbientSentinel { get; } = new();
        public DockVisibilityGeometrySnapshot Geometry { get; }

        public SyntheticScene(DockStyle style, bool withPriorState = false)
        {
            Geometry = CreateGeometry(style);
            Tray.Children.Add(TraySurface);
            Ambient.Children.Add(AmbientSentinel);
            if (!withPriorState) return;
            Outer.Opacity = 0.73;
            Outer.RenderTransform = new ScaleTransform(1.2, 0.9);
            Outer.RenderTransformOrigin = new Point(0.25, 0.75);
            Outer.Clip = new RectangleGeometry(new Rect(1, 2, 30, 40));
            Tray.Opacity = 0.81;
            Tray.RenderTransform = new TranslateTransform(3, 4);
            Tray.RenderTransformOrigin = new Point(0.3, 0.6);
            Tray.Clip = new RectangleGeometry(new Rect(2, 3, 40, 50));
            Tray.Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.4 };
            Items[0].Opacity = 0.65;
            Items[0].RenderTransform = new ScaleTransform(0.8, 1.1);
            Items[0].Clip = new RectangleGeometry(new Rect(0.5, 1.5, 9, 11));
            Items[1].Opacity = 0.55;
            Items[1].RenderTransform = new TranslateTransform(-2, 5);
            Items[2].Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1 };
        }

        public DockVisibilityAnimationController CreateController() =>
            new(Outer, () => Geometry, targets: new DockVisibilitySceneTargets
            {
                TrayTarget = Tray,
                ItemTargetsProvider = () => Items,
                AmbientHost = Ambient,
                AuroraSpecProvider = () => DockLaunchAnimationSpec.Default,
                IsPreview = false
            });
    }

    private readonly record struct Frames(
        DockVisibilityFrame Outer,
        DockVisibilityTrayFrame Tray,
        DockVisibilityFrame[] Items,
        DockVisibilityAmbientFrame Ambient);

    private readonly record struct LayerVisual(double Opacity, Matrix Transform, Rect? Clip, bool HasEffect, int ChildCount);

    private readonly record struct SceneVisuals(
        LayerVisual Outer,
        LayerVisual Tray,
        LayerVisual[] Items,
        int AmbientChildren,
        LayerVisual? AmbientContainer);

    private readonly record struct ElementState(
        double Opacity,
        Point Origin,
        Transform? Transform,
        Geometry? Clip,
        Effect? Effect,
        UIElement[] Children,
        Brush? Background,
        Brush? BorderBrush,
        Thickness? BorderThickness,
        CornerRadius? CornerRadius);

    private sealed record SceneSnapshot(ElementState Outer, ElementState Tray, ElementState TraySurface, ElementState[] Items, ElementState Ambient);

    private readonly record struct IconSnapshot(
        string Id,
        ElementState Host,
        ElementState Content,
        Transform? ButtonTransform,
        Geometry? FaceClip,
        Transform? FaceTransform);

    private sealed record DockSnapshot(
        ElementState Outer,
        ElementState Tray,
        ElementState TrayHost,
        ElementState AmbientHost,
        ElementState TraySurface,
        ElementState TrayOutline,
        IconSnapshot[] Icons);

    private static DockVisibilityGeometrySnapshot CreateGeometry(DockStyle style)
    {
        var layout = new Rect(0, 0, 440, 180);
        var content = new Rect(20, 48, 400, 104);
        var tray = new Rect(32, 64, 376, 88);
        return new DockVisibilityGeometrySnapshot(layout, content, style) { TrayBounds = tray };
    }

    private static DockVisibilityAnimationContext CreateContext(
        DockVisibilityAnimationKind kind,
        DockVisibilityDirection direction,
        DockVisibilityAnimationSpec spec,
        DockVisibilityGeometrySnapshot geometry,
        bool highContrast,
        bool liquid) =>
        new(kind, direction, DockVisibilityAnimationSpec.Normalize(spec), geometry, isPreview: false)
        {
            HighContrast = highContrast,
            LiquidMorphAvailable = liquid
        };

    private static TimeSpan DurationFor(DockVisibilityAnimationKind kind, DockVisibilityAnimationSpec spec, DockStyle style)
    {
        var definition = DockVisibilityAnimationCatalog.GetOrFallback(kind);
        return CreateContext(kind, DockVisibilityDirection.Appear, spec, CreateGeometry(style), false, true)
            .ScaleDuration(definition.NominalDuration);
    }

    private static TimeSpan ScaleTicks(TimeSpan duration, double fraction) =>
        TimeSpan.FromTicks(Math.Max(1L, (long)Math.Round(duration.Ticks * fraction)));

    private static bool Hooked(DockVisibilityAnimationController controller) =>
        controller.IsRenderHookSubscribedForTesting && controller.IsWatchdogRunningForTesting;

    private static void RequireRest(DockVisibilityAnimationController controller, string stage) =>
        Require(!controller.IsAnimating && !controller.IsRenderHookSubscribedForTesting && !controller.IsWatchdogRunningForTesting,
            $"{stage}: controller must have no active frames/timers at rest.");

    private static Frames CaptureFrames(DockVisibilityAnimationController controller) =>
        new(controller.CurrentFrame, controller.CurrentTrayFrame,
            controller.CurrentItemFrames.ToArray(), controller.CurrentAmbientFrame);

    private static void RequireFramesEqual(Frames expected, DockVisibilityAnimationController actual, string stage)
    {
        Require(actual.CurrentFrame.VisualEquals(expected.Outer)
                && actual.CurrentTrayFrame.VisualEquals(expected.Tray)
                && actual.CurrentAmbientFrame.VisualEquals(expected.Ambient)
                && actual.CurrentItemFrames.Count == expected.Items.Length,
            $"{stage}: outer/tray/icon/ambient layers jumped instead of continuing from captured frames.");
        for (var i = 0; i < expected.Items.Length; i++)
            Require(actual.CurrentItemFrames[i].VisualEquals(expected.Items[i]), $"{stage}: icon {i} jumped.");
    }

    private static void RequireFramesFinite(Frames frames, string stage)
    {
        RequireFinite(frames.Outer, $"{stage} outer");
        RequireFinite(frames.Tray, $"{stage} tray");
        RequireFinite(frames.Ambient, $"{stage} ambient");
        foreach (var item in frames.Items) RequireFinite(item, $"{stage} item");
    }

    private static void RequireFramesNear(Frames expected, Frames actual, double tolerance, string stage)
    {
        Require(FrameNear(expected.Outer, actual.Outer, tolerance)
                && TrayNear(expected.Tray, actual.Tray, tolerance)
                && AmbientNear(expected.Ambient, actual.Ambient, tolerance)
                && expected.Items.Length == actual.Items.Length,
            $"{stage}: frames changed discontinuously during handoff.");
        for (var i = 0; i < expected.Items.Length; i++)
            Require(FrameNear(expected.Items[i], actual.Items[i], tolerance), $"{stage}: icon {i} changed discontinuously.");
    }

    private static bool FrameNear(DockVisibilityFrame left, DockVisibilityFrame right, double tolerance) =>
        Near(left.Opacity, right.Opacity, tolerance)
        && Near(left.ScaleX, right.ScaleX, tolerance)
        && Near(left.ScaleY, right.ScaleY, tolerance)
        && Near(left.TranslateX, right.TranslateX, tolerance)
        && Near(left.TranslateY, right.TranslateY, tolerance)
        && Near(left.SkewX, right.SkewX, tolerance)
        && Near(left.SkewY, right.SkewY, tolerance)
        && Near(left.Rotation, right.Rotation, tolerance)
        && Near(left.ClipRadiusX, right.ClipRadiusX, tolerance)
        && Near(left.ClipRadiusY, right.ClipRadiusY, tolerance)
        && ClipNear(left.Clip, right.Clip, tolerance);

    private static bool TrayNear(DockVisibilityTrayFrame left, DockVisibilityTrayFrame right, double tolerance) =>
        FrameNear(left.Transform, right.Transform, tolerance)
        && Near(left.SoftBlurRadius, right.SoftBlurRadius, tolerance)
        && Near(left.SheenOpacity, right.SheenOpacity, tolerance)
        && Near(left.SheenOffset, right.SheenOffset, tolerance);

    private static bool AmbientNear(DockVisibilityAmbientFrame left, DockVisibilityAmbientFrame right, double tolerance) =>
        (left.IsInactive && right.IsInactive)
        || (left.Kind == right.Kind
            && Near(left.Opacity, right.Opacity, tolerance)
            && Near(left.ScaleX, right.ScaleX, tolerance)
            && Near(left.ScaleY, right.ScaleY, tolerance)
            && Near(left.TranslateY, right.TranslateY, tolerance)
            && Near(left.Phase, right.Phase, tolerance)
            && Near(left.GlowHeightDip, right.GlowHeightDip, tolerance));

    private static bool ClipNear(Rect? left, Rect? right, double tolerance) =>
        left is null || right is null
            ? left is null && right is null
            : Near(left.Value.X, right.Value.X, tolerance) && Near(left.Value.Y, right.Value.Y, tolerance)
                && Near(left.Value.Width, right.Value.Width, tolerance) && Near(left.Value.Height, right.Value.Height, tolerance);

    private static void RequireFinite(DockVisibilityFrame frame, string stage)
    {
        Require(double.IsFinite(frame.Progress) && double.IsFinite(frame.Opacity)
                && double.IsFinite(frame.ScaleX) && double.IsFinite(frame.ScaleY)
                && double.IsFinite(frame.TranslateX) && double.IsFinite(frame.TranslateY)
                && double.IsFinite(frame.SkewX) && double.IsFinite(frame.SkewY)
                && double.IsFinite(frame.Rotation) && double.IsFinite(frame.ClipRadiusX) && double.IsFinite(frame.ClipRadiusY)
                && frame.Progress is >= 0 and <= 1,
            $"{stage}: non-finite frame {frame}.");
        if (frame.Clip is { } clip)
            Require(double.IsFinite(clip.X) && double.IsFinite(clip.Y) && double.IsFinite(clip.Width)
                    && double.IsFinite(clip.Height) && clip.Width >= 0 && clip.Height >= 0,
                $"{stage}: invalid clip {clip}.");
    }

    private static void RequireFinite(DockVisibilityTrayFrame frame, string stage)
    {
        RequireFinite(frame.Transform, $"{stage} transform");
        Require(double.IsFinite(frame.SoftBlurRadius) && double.IsFinite(frame.SheenOpacity) && double.IsFinite(frame.SheenOffset),
            $"{stage}: non-finite tray effect {frame}.");
    }

    private static void RequireFinite(DockVisibilityAmbientFrame frame, string stage) =>
        Require(double.IsFinite(frame.Opacity) && double.IsFinite(frame.ScaleX) && double.IsFinite(frame.ScaleY)
                && double.IsFinite(frame.TranslateY) && double.IsFinite(frame.Phase) && double.IsFinite(frame.GlowHeightDip),
            $"{stage}: non-finite ambient frame {frame}.");

    private static void RequireSceneHidden(SyntheticScene scene, string stage) =>
        Require(VisualOf(scene.Outer).Opacity <= Eps && scene.Ambient.Children.Count == 1 && scene.Tray.Children.Count == 1,
            $"{stage}: hidden target must have zero outer opacity and no ambient/sheen layers.");

    private static void RequireSceneVisible(SyntheticScene scene, string stage)
    {
        var outer = CaptureElementState(scene.Outer);
        Require(Near(outer.Opacity, 1) && outer.Clip is null
                && (outer.Transform is null || ReferenceEquals(outer.Transform, Transform.Identity))
                && scene.Ambient.Children.Count == 1,
            $"{stage}: visible target must be restored to identity with no ambient.");
    }

    private static SceneSnapshot CaptureScene(SyntheticScene scene) =>
        new(CaptureElementState(scene.Outer), CaptureElementState(scene.Tray),
            CaptureElementState(scene.TraySurface), scene.Items.Select(CaptureElementState).ToArray(),
            CaptureElementState(scene.Ambient));

    private static void RequireSceneExact(SyntheticScene scene, SceneSnapshot expected, string stage)
    {
        RequireElementExact(CaptureElementState(scene.Outer), expected.Outer, $"{stage} outer");
        RequireElementExact(CaptureElementState(scene.Tray), expected.Tray, $"{stage} tray");
        RequireElementExact(CaptureElementState(scene.TraySurface), expected.TraySurface, $"{stage} tray surface");
        Require(scene.Items.Length == expected.Items.Length, $"{stage}: item count changed.");
        for (var i = 0; i < expected.Items.Length; i++)
            RequireElementExact(CaptureElementState(scene.Items[i]), expected.Items[i], $"{stage} item {i}");
        RequireElementExact(CaptureElementState(scene.Ambient), expected.Ambient, $"{stage} ambient");
        Require(scene.Ambient.Children.Count == 1 && ReferenceEquals(scene.Ambient.Children[0], scene.AmbientSentinel),
            $"{stage}: ambient sentinel must survive exactly.");
    }

    private static bool ElementMatches(FrameworkElement element, ElementState prior) =>
        Near(element.Opacity, prior.Opacity) && ReferenceEquals(element.RenderTransform, prior.Transform)
        && ReferenceEquals(element.Clip, prior.Clip) && ReferenceEquals(element.Effect, prior.Effect);

    private static SceneVisuals CaptureSceneVisuals(SyntheticScene scene) =>
        new(VisualOf(scene.Outer), VisualOf(scene.Tray), scene.Items.Select(VisualOf).ToArray(),
            scene.Ambient.Children.Count,
            scene.Ambient.Children.OfType<Canvas>().LastOrDefault() is { } container ? VisualOf(container) : null);

    private static void RequireSceneVisualsNear(SyntheticScene scene, SceneVisuals expected, string stage)
    {
        var actual = CaptureSceneVisuals(scene);
        Require(VisualNear(actual.Outer, expected.Outer, ExactTolerance)
                && VisualNear(actual.Tray, expected.Tray, ExactTolerance)
                && actual.Items.Length == expected.Items.Length
                && actual.AmbientChildren == expected.AmbientChildren
                && (actual.AmbientContainer is null) == (expected.AmbientContainer is null),
            $"{stage}: rendered target layers snapped.");
        for (var i = 0; i < expected.Items.Length; i++)
            Require(VisualNear(actual.Items[i], expected.Items[i], ExactTolerance), $"{stage}: icon {i} snapped.");
        if (actual.AmbientContainer is { } a && expected.AmbientContainer is { } e)
            Require(VisualNear(a, e, ExactTolerance), $"{stage}: ambient container snapped.");
    }

    private static LayerVisual VisualOf(FrameworkElement element) =>
        new(element.Opacity, element.RenderTransform?.Value ?? Matrix.Identity,
            element.Clip is RectangleGeometry clip ? clip.Rect : null,
            element.Effect is not null, element is Panel panel ? panel.Children.Count : 0);

    private static bool IsIdentityVisual(LayerVisual visual) =>
        Near(visual.Opacity, 1) && Near(visual.Transform.M11, 1) && Near(visual.Transform.M22, 1)
        && Near(visual.Transform.M12, 0) && Near(visual.Transform.M21, 0)
        && Near(visual.Transform.OffsetX, 0) && Near(visual.Transform.OffsetY, 0) && visual.Clip is null;

    private static bool VisualNear(LayerVisual left, LayerVisual right, double tolerance) =>
        Near(left.Opacity, right.Opacity, tolerance)
        && Near(left.Transform.M11, right.Transform.M11, tolerance)
        && Near(left.Transform.M12, right.Transform.M12, tolerance)
        && Near(left.Transform.M21, right.Transform.M21, tolerance)
        && Near(left.Transform.M22, right.Transform.M22, tolerance)
        && Near(left.Transform.OffsetX, right.Transform.OffsetX, tolerance)
        && Near(left.Transform.OffsetY, right.Transform.OffsetY, tolerance)
        && ClipNear(left.Clip, right.Clip, tolerance)
        && left.HasEffect == right.HasEffect && left.ChildCount == right.ChildCount;

    private static ElementState CaptureElementState(FrameworkElement element)
    {
        var children = element is Panel panel ? panel.Children.Cast<UIElement>().ToArray() : Array.Empty<UIElement>();
        var border = element as Border;
        return new ElementState(
            element.Opacity, element.RenderTransformOrigin, element.RenderTransform,
            element.Clip, element.Effect, children,
            border?.Background, border?.BorderBrush, border?.BorderThickness, border?.CornerRadius);
    }

    private static void RequireElementExact(ElementState actual, ElementState expected, string stage)
    {
        Require(Near(actual.Opacity, expected.Opacity, ExactTolerance)
                && Near(actual.Origin.X, expected.Origin.X, ExactTolerance)
                && Near(actual.Origin.Y, expected.Origin.Y, ExactTolerance),
            $"{stage}: opacity/origin not restored exactly.");
        Require(ReferenceEquals(actual.Transform, expected.Transform)
                && ReferenceEquals(actual.Clip, expected.Clip)
                && ReferenceEquals(actual.Effect, expected.Effect),
            $"{stage}: transform/clip/effect not restored to exact prior references.");
        Require(actual.Children.Length == expected.Children.Length
                && actual.Children.Zip(expected.Children).All(pair => ReferenceEquals(pair.First, pair.Second)),
            $"{stage}: children not restored exactly.");
        Require(ReferenceEquals(actual.Background, expected.Background)
                && ReferenceEquals(actual.BorderBrush, expected.BorderBrush)
                && actual.BorderThickness == expected.BorderThickness
                && actual.CornerRadius == expected.CornerRadius,
            $"{stage}: material/border properties not preserved.");
    }

    private static DockSnapshot CaptureDockSnapshot(DockView dock, string[] ids)
    {
        var icons = ids.Select(id =>
        {
            var button = IconFor(dock, id);
            var host = (FrameworkElement)button.Template.FindName("VisibilityItemHost", button)!;
            var content = (FrameworkElement)button.Template.FindName("LaunchContentHost", button)!;
            var face = (Border)button.Template.FindName("Face", button)!;
            return new IconSnapshot(id, CaptureElementState(host), CaptureElementState(content),
                button.RenderTransform, face.Clip, face.RenderTransform);
        }).ToArray();
        return new DockSnapshot(
            CaptureElementState((FrameworkElement)dock.FindName("DockVisibilityHost")!),
            CaptureElementState((FrameworkElement)dock.FindName("Tray")!),
            CaptureElementState((FrameworkElement)dock.FindName("TrayVisibilityHost")!),
            CaptureElementState((Panel)dock.FindName("VisibilityAmbientHost")!),
            CaptureElementState((FrameworkElement)dock.FindName("TraySurface")!),
            CaptureElementState((FrameworkElement)dock.FindName("TrayOutline")!),
            icons);
    }

    private static void RequireDockSnapshot(DockView dock, string[] ids, DockSnapshot expected, string stage)
    {
        var actual = CaptureDockSnapshot(dock, ids);
        RequireElementExact(actual.Outer, expected.Outer, $"{stage} outer");
        RequireElementExact(actual.Tray, expected.Tray, $"{stage} tray");
        RequireElementExact(actual.TrayHost, expected.TrayHost, $"{stage} tray host");
        RequireElementExact(actual.AmbientHost, expected.AmbientHost, $"{stage} ambient host");
        RequireElementExact(actual.TraySurface, expected.TraySurface, $"{stage} tray surface");
        RequireElementExact(actual.TrayOutline, expected.TrayOutline, $"{stage} tray outline");
        Require(actual.Icons.Length == expected.Icons.Length, $"{stage}: icon snapshot count changed.");
        for (var i = 0; i < expected.Icons.Length; i++)
        {
            var expectedIcon = expected.Icons[i];
            var actualIcon = actual.Icons[i];
            Require(actualIcon.Id == expectedIcon.Id, $"{stage}: icon order changed.");
            RequireElementExact(actualIcon.Host, expectedIcon.Host, $"{stage} item host {expectedIcon.Id}");
            RequireElementExact(actualIcon.Content, expectedIcon.Content, $"{stage} content {expectedIcon.Id}");
            var button = IconFor(dock, expectedIcon.Id);
            var face = (Border)button.Template.FindName("Face", button)!;
            Require(ReferenceEquals(button.RenderTransform, expectedIcon.ButtonTransform)
                    && ReferenceEquals(face.Clip, expectedIcon.FaceClip)
                    && ReferenceEquals(face.RenderTransform, expectedIcon.FaceTransform),
                $"{stage}: icon magnification/face state changed for {expectedIcon.Id}.");
        }
    }

    private static void InvokeDockLifecycle(DockView dock, string methodName)
    {
        var method = typeof(DockView).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"DockView must expose {methodName} for this detached fixture.");
        method.Invoke(dock, [dock, new RoutedEventArgs()]);
    }

    private static Button IconFor(DockView dock, string id) => Descendants<Button>(dock)
        .First(button => button.DataContext is GameCasePresentation presentation && presentation.Game.Id == id);

    private static void Layout(DockView dock)
    {
        dock.Measure(dock.PreferredWindowSize);
        dock.Arrange(new Rect(dock.PreferredWindowSize));
        dock.UpdateLayout();
        dock.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        dock.UpdateLayout();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static bool Near(double left, double right, double tolerance = Eps) =>
        (double.IsFinite(left) && double.IsFinite(right) && Math.Abs(left - right) <= tolerance)
        || (double.IsNaN(left) && double.IsNaN(right));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
