using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameShelf.App.Presentation;
using GameShelf.App.Presentation.DockVisibilityAnimations;
using GameShelf.App.Presentation.LaunchAnimations;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;
using GameShelf.Core.Settings;

namespace GameShelf.App.SmokeTests;

/// <summary>
/// Detached/offscreen coverage for the Dock launch-animation system: every kind in both
/// Dock styles, rapid/interrupted/concurrent playback, terminal-state handling, and
/// cleanup invariants. No window is shown and no physical input is sent; all interaction
/// is direct method calls on a detached <see cref="DockView"/>.
/// Finite-kind storyboard clocks are not rendered for a detached visual tree, so natural
/// completion is only observed (never asserted) below; cancellation cleanup is asserted.
/// </summary>
internal static class DockLaunchAnimationChecks
{
    private static readonly GameEntry[] Games =
        Enumerable.Range(0, 4)
            .Select(i => new GameEntry($"anim-{i}", $"Anim {i}", "Fixture", "#384F63"))
            .ToArray();

    internal static void Run()
    {
        DockLaunchAnimationCatalog.ValidateComplete();
        var dock = new DockView { AvailableWidth = 640, IsHitTestVisible = false, DetailsKeyHeld = () => false }; // Not the real keys.
        dock.ApplyLaunchReducedMotion(false); // Deterministic fixture state, independent of host preference.
        dock.SetGames(Games);
        Layout(dock);
        var ids = Games.Select(g => g.Id).ToArray();
        Require(ids.All(id => dock.RealizedGameIds.Contains(id)), "Launch-animation fixture must realize every icon.");

        CheckKindStyleMatrix(dock, ids);
        CheckAnchorModesAdaptation(dock, ids);
        CheckFiniteClockObservation(dock, ids[0]);
        CheckRapidReplacement(dock, ids);
        CheckTerminalStates(dock, ids);
        CheckConcurrentAndSpotlight(dock, ids);
        CheckStyleTogglesMidAnimation(dock, ids);
        CheckSuspensionAndRebuild(dock, ids);
        CheckUnloadAndReregister(dock, ids);
        CheckAuroraTransitions(dock, ids);
        CheckAuroraInputBlocking(dock, ids);
        CheckAuroraSelectedMeltIntensity(dock, ids);
        CheckAuroraMixedOverlap(dock, ids);
        CheckAuroraStrandedRequested(dock, ids);
        CheckAuroraSuspensionAndUnloadCleanup(dock, ids);
        CheckStartStopSanity(dock, ids[0]);
        CheckAuroraHoldReleasesFrameLoop(dock, ids);

        InvokeDockLifecycle(dock, "DockView_Unloaded");
        dock.SetGames([]);
        Require(dock.LaunchAnimationHost.ActiveCount == 0, "Emptying the Dock must leave no active launch animation.");
        Console.WriteLine("PASS: Dock launch-animation kind/style matrix, interruption, terminal, spotlight, suspension, rebuild and cleanup contracts (detached).");
    }

    // ---- 1. Every kind x both styles: state, geometry stability, overlays, cleanup. ----

    private static void CheckKindStyleMatrix(DockView dock, string[] ids)
    {
        foreach (var style in new[] { DockStyle.Connected, DockStyle.Separate })
        foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
        {
            dock.TrayStyle = style;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = kind };
            dock.SettleLiquidForTesting();
            Layout(dock);
            var baseline = Capture(dock, ids);
            var button = IconFor(dock, ids[0]);
            var (content, back, front) = Parts(button);
            Require(IsRestingTransform(content.RenderTransform) && back.Children.Count == 0 && front.Children.Count == 0,
                $"{kind}/{style}: icon must start with no engine transform or overlays.");

            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            Layout(dock);

            var active = kind != DockLaunchAnimationKind.None;
            Require(dock.LaunchAnimationHost.IsActive(ids[0]) == active
                    && dock.LaunchAnimationHost.ActiveKind(ids[0]) == (active ? kind : null)
                    && dock.LaunchAnimationHost.ActiveCount == (active ? 1 : 0),
                $"{kind}/{style}: Launching must activate exactly the configured kind (None stays inactive).");
            Require(button.RenderTransform is TransformGroup { Children.Count: 2 }
                    && ReferenceEquals(button.RenderTransform, baseline.OuterTransform),
                $"{kind}/{style}: the outer magnification TransformGroup must remain the same 2-child group.");
            Require(active
                    ? content.RenderTransform is TransformGroup { Children.Count: 2 }
                    : IsRestingTransform(content.RenderTransform),
                $"{kind}/{style}: the engine must own LaunchContentHost's transform only while active.");
            var (wantBack, wantFront) = ExpectedOverlays(kind);
            Require(back.Children.Count == wantBack && front.Children.Count == wantFront,
                $"{kind}/{style}: overlay children were back={back.Children.Count} front={front.Children.Count}, expected back={wantBack} front={wantFront}.");
            RequireGeometry(dock, ids, baseline, $"{kind}/{style} while active");

            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            Layout(dock);
            AssertClean(dock, ids, $"{kind}/{style} after None");
            RequireGeometry(dock, ids, baseline, $"{kind}/{style} after cleanup");
        }
    }

    private static void CheckAnchorModesAdaptation(DockView dock, string[] ids)
    {
        var previousAnchor = dock.AnchorMode;
        try
        {
            foreach (var anchor in new[] { DockAnchorMode.EdgeConnected, DockAnchorMode.Floating })
            {
                dock.AnchorMode = anchor;
                Layout(dock);
                var stage = $"{anchor}";
                var restTopY = dock.CurrentRenderSnapshot!.Contour.TopContour.Min(p => p.Y);
                var restSize = dock.PreferredWindowSize;
                var restBounds = dock.GetInteractiveBounds().FirstOrDefault();

                // Liquid Surge (SpringBounce) lifts the crest above resting contour without shrinking artwork or altering layout bounds.
                dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
                Layout(dock);
                var surgeSnap = dock.CurrentRenderSnapshot
                    ?? throw new InvalidOperationException($"{stage}: missing snapshot during SpringBounce.");
                var surgeMinTopY = surgeSnap.Contour.TopContour.Min(p => p.Y);
                Require(surgeMinTopY < restTopY - 1.0,
                    $"{stage}: SpringBounce must surge the Liquid Bleed crest upward (rest={restTopY:F2}, surge={surgeMinTopY:F2}).");
                Require(surgeSnap.Items.All(item => item.Effect.ScaleX >= 1.0 - 1e-6 && item.Effect.ScaleY >= 1.0 - 1e-6),
                    $"{stage}: SpringBounce must never shrink artwork below 1.0.");
                Require(dock.PreferredWindowSize == restSize && dock.GetInteractiveBounds().FirstOrDefault() == restBounds,
                    $"{stage}: SpringBounce contour surge must not shift preferred size or activation bounds.");
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
                Layout(dock);

                // Liquid Ripple renders 2 live-clipped shockwave Grid containers (zero unclipped Ellipse) and never shrinks artwork.
                dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Ripple };
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
                Layout(dock);
                var (_, rippleBack, rippleFront) = Parts(IconFor(dock, ids[1]));
                Require(rippleBack.Children.Count == 2 && rippleFront.Children.Count == 0
                        && !Descendants<System.Windows.Shapes.Ellipse>(rippleBack).Any(),
                    $"{stage}: Ripple must use 2 live-clipped Grid shockwave containers with zero legacy Ellipse rings.");
                var rippleGrid0 = rippleBack.Children[0] as Grid
                    ?? throw new InvalidOperationException($"{stage}: Ripple child 0 must be a Grid.");
                var rippleGrid1 = rippleBack.Children[1] as Grid
                    ?? throw new InvalidOperationException($"{stage}: Ripple child 1 must be a Grid.");
                Require(rippleGrid0.Clip is not null && rippleGrid1.Clip is not null,
                    $"{stage}: Ripple Grid containers must be clipped to the cover silhouette.");
                var rippleClipBefore = rippleGrid0.Clip;
                dock.LaunchAnimationHost.RefreshVisualMetrics();
                Require(rippleGrid0.Clip is not null && !ReferenceEquals(rippleGrid0.Clip, rippleClipBefore)
                        && rippleGrid1.Clip is not null,
                    $"{stage}: Ripple RefreshVisualMetrics must refresh live silhouette clips.");
                Require(dock.CurrentRenderSnapshot!.Items.All(item => item.Effect.ScaleX >= 1.0 - 1e-6 && item.Effect.ScaleY >= 1.0 - 1e-6),
                    $"{stage}: Ripple must never shrink artwork below 1.0.");
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);

                // EnergyCharge uses a live-clipped Grid containing outer glow + bright inner core Paths.
                dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
                Layout(dock);
                var (_, _, energyFront) = Parts(IconFor(dock, ids[1]));
                Require(energyFront.Children.Count == 1,
                    $"{stage}: EnergyCharge overlay must contain exactly 1 container.");
                var energyGrid = energyFront.Children[0] as Grid
                    ?? throw new InvalidOperationException($"{stage}: EnergyCharge overlay must use a live-clipped Grid.");
                Require(energyGrid.Clip is not null && energyGrid.Children.Count == 2
                        && energyGrid.Children[1] is System.Windows.Shapes.Path,
                    $"{stage}: EnergyCharge Grid must hold outer glow and bright core Paths with a live clip.");
                var energyOuter = energyGrid.Children[0] as System.Windows.Shapes.Path
                    ?? throw new InvalidOperationException($"{stage}: EnergyCharge child 0 must be the outer glow Path.");
                var energyDataBefore = energyOuter.Data;
                dock.LaunchAnimationHost.RefreshVisualMetrics();
                Require(energyOuter.Data is not null && !ReferenceEquals(energyOuter.Data, energyDataBefore),
                    $"{stage}: EnergyCharge RefreshVisualMetrics must refresh live silhouette geometry.");
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);

                // Spotlight uses a live-clipped Grid container with sheen + dual perimeter Paths, elevates crest, and dims neighbors.
                dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight };
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
                Layout(dock);
                var (_, spotBack, _) = Parts(IconFor(dock, ids[1]));
                Require(spotBack.Children.Count == 1,
                    $"{stage}: Spotlight overlay must contain exactly 1 container.");
                var spotGrid = spotBack.Children[0] as Grid
                    ?? throw new InvalidOperationException($"{stage}: Spotlight overlay must use a live-clipped Grid.");
                Require(spotGrid.Clip is not null && spotGrid.Children.Count == 3
                        && spotGrid.Children[2] is System.Windows.Shapes.Path,
                    $"{stage}: Spotlight Grid must hold sheen and dual perimeter Paths with a live clip.");
                var spotOuter = spotGrid.Children[1] as System.Windows.Shapes.Path
                    ?? throw new InvalidOperationException($"{stage}: Spotlight child 1 must be the outer perimeter Path.");
                var spotSnap = dock.CurrentRenderSnapshot
                    ?? throw new InvalidOperationException($"{stage}: missing snapshot during Spotlight.");
                Require(spotSnap.Items.Where(item => item.Id != ids[1]).All(item => item.Effect.DimFactor < 0.9),
                    $"{stage}: Spotlight must dim non-launched items via RenderSnapshot.Effect.DimFactor.");
                Require(spotSnap.Contour.TopContour.Min(p => p.Y) < restTopY - 0.5,
                    $"{stage}: Spotlight must elevate the launched cover's liquid crest.");
                var spotDataBefore = spotOuter.Data;
                dock.LaunchAnimationHost.RefreshVisualMetrics();
                Require(spotOuter.Data is not null && !ReferenceEquals(spotOuter.Data, spotDataBefore),
                    $"{stage}: Spotlight RefreshVisualMetrics must refresh live silhouette geometry.");
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);

                // Shimmer clips to a live-refreshed static silhouette container without transforming the clip directly.
                dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Shimmer };
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
                Layout(dock);
                var (_, _, shimmerFront) = Parts(IconFor(dock, ids[1]));
                Require(shimmerFront.Children.Count == 1,
                    $"{stage}: Shimmer overlay must contain exactly 1 container.");
                var shimmerGrid = shimmerFront.Children[0] as Grid
                    ?? throw new InvalidOperationException($"{stage}: Shimmer must use a static clipped Grid container.");
                Require(shimmerGrid.Clip is not null,
                    $"{stage}: Shimmer Grid container must carry a live silhouette clip.");
                var shimmerClipBefore = shimmerGrid.Clip;
                dock.LaunchAnimationHost.RefreshVisualMetrics();
                Require(shimmerGrid.Clip is not null && !ReferenceEquals(shimmerGrid.Clip, shimmerClipBefore),
                    $"{stage}: Shimmer RefreshVisualMetrics must refresh its live silhouette clip.");
                dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);

                AssertClean(dock, ids, $"{stage} anchor adaptation");
            }
        }
        finally
        {
            dock.AnchorMode = previousAnchor;
            Layout(dock);
        }
    }

    private static (int Back, int Front) ExpectedOverlays(DockLaunchAnimationKind kind) => kind switch
    {
        DockLaunchAnimationKind.Ripple => (2, 0),
        DockLaunchAnimationKind.EnergyCharge => (0, 1),
        DockLaunchAnimationKind.Spotlight => (1, 0),
        DockLaunchAnimationKind.Shimmer => (0, 1),
        _ => (0, 0), // SpringBounce drives the liquid crest/content transform; None is a no-op; Aurora is scene-level.
    };

    // Finite storyboard clocks advance only while the host renders; a detached tree may
    // never complete. Observe with one bounded dispatcher pump, then verify cancel cleanup.
    private static void CheckFiniteClockObservation(DockView dock, string id)
    {
        dock.LaunchAnimation = new DockLaunchAnimationSpec
            { Kind = DockLaunchAnimationKind.SpringBounce, Speed = UserSettings.MaximumDockLaunchAnimationSpeed };
        dock.ShowLaunchFeedback(id, CaseLaunchState.Launching);
        Require(dock.LaunchAnimationHost.IsActive(id), "Liquid Surge fixture must start before the clock observation.");
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, dock.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(1500) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        var completedNaturally = !dock.LaunchAnimationHost.IsActive(id);
        Console.WriteLine(completedNaturally
            ? "OBSERVE: finite Liquid Surge animation completed and cleaned up detached during a bounded dispatcher pump."
            : "OBSERVE: finite Liquid Surge animation did not complete detached (no rendering pass); cleanup verified via cancel instead.");
        dock.ShowLaunchFeedback(id, CaseLaunchState.None);
        AssertClean(dock, [id], "Liquid Surge after clock observation");
    }

    // ---- 2. Rapid re-launch / kind replacement on one key, overlapping launches. ----

    private static void CheckRapidReplacement(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching); // Immediate same-key re-launch: no restart, no leak.
        Require(host.ActiveCount == 1 && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.SpringBounce,
            "Immediate same-key re-launch must keep a single Liquid Surge session.");

        // Direct host Play replaces the running kind on the same key and disposes the old session.
        Require(host.Play(ids[0], new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Ripple }, CaseLaunchState.Launching),
            "Host Play must replace a running kind on the same key.");
        Require(host.ActiveCount == 1 && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.Ripple,
            "Host Play replacement must leave exactly the new kind active.");
        var (content, back, front) = Parts(IconFor(dock, ids[0]));
        Require(back.Children.Count == 2 && front.Children.Count == 0 && content.RenderTransform is TransformGroup,
            "Replacement must dispose the previous session's overlays/transform before starting the new kind.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        AssertClean(dock, [ids[0]], "after host kind replacement");

        // Sequential different kinds through the view (None between launches).
        foreach (var kind in new[] { DockLaunchAnimationKind.EnergyCharge, DockLaunchAnimationKind.Spotlight, DockLaunchAnimationKind.None })
        {
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = kind };
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(host.ActiveKind(ids[1]) == (kind == DockLaunchAnimationKind.None ? null : kind),
                $"Sequential switch to {kind} must activate exactly that kind (or nothing for None).");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, [ids[1]], $"after sequential {kind}");
        }
    }

    private static void CheckTerminalStates(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var terminals = new[]
        {
            CaseLaunchState.Failed, CaseLaunchState.Cancelled, CaseLaunchState.Demo,
            CaseLaunchState.Suppressed, CaseLaunchState.Requested
        };
        // Loading-dependent kinds stop immediately on every terminal state, per game only.
        foreach (var kind in new[] { DockLaunchAnimationKind.EnergyCharge })
        foreach (var terminal in terminals)
        {
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = kind };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(host.ActiveCount == 2, $"{kind}: both games must be launching before the terminal state.");
            dock.ShowLaunchFeedback(ids[0], terminal);
            Require(!host.IsActive(ids[0]) && host.IsActive(ids[1]) && host.ActiveKind(ids[1]) == kind,
                $"{kind} must stop immediately on {terminal} for that game only.");
            var (_, back, front) = Parts(IconFor(dock, ids[0]));
            Require(back.Children.Count == 0 && front.Children.Count == 0,
                $"{kind} terminal {terminal} must remove that game's overlays immediately.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, ids, $"{kind} after {terminal} cleanup");
        }

        // Finite kinds may settle or already be cleaned after a terminal state; either way
        // no loading kind may linger, and None must restore the clean state.
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Failed);
        Require(!host.IsActive(ids[0]) || host.ActiveKind(ids[0]) == DockLaunchAnimationKind.SpringBounce,
            "A finite kind after a terminal state must be the same kind settling or fully cleaned.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        AssertClean(dock, [ids[0]], "Liquid Surge after Failed + None");

        // Reduced motion: suppresses playback but feedback state is still recorded, and
        // turning it back off resumes only games still recorded as Launching.
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[2], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[2], CaseLaunchState.Failed); // Terminal: must not restart on resume.
        dock.ShowLaunchFeedback(ids[3], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[3], CaseLaunchState.None); // Cleared: must not restart on resume.
        Require(host.ActiveCount == 1 && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge,
            "Reduced-motion fixture must start with only the still-launching game animating.");
        dock.ApplyLaunchReducedMotion(true);
        Require(host.ActiveCount == 0, "Enabling reduced motion must cancel active animations immediately.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        Require(!host.IsActive(ids[0]) && dock.LaunchStateFor(ids[0]) == CaseLaunchState.Launching,
            "Reduced motion must suppress playback while feedback state still records Launching.");
        dock.ApplyLaunchReducedMotion(false);
        Require(host.ActiveCount == 1 && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge
                && !host.IsActive(ids[2]) && !host.IsActive(ids[3]),
            "Leaving reduced motion must resume the still-Launching game's animation and nothing else.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        dock.ShowLaunchFeedback(ids[2], CaseLaunchState.None);
        AssertClean(dock, [ids[0], ids[2], ids[3]], "after reduced-motion cycle");
    }

    private static void CheckConcurrentAndSpotlight(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        // Spotlight + a different kind overlapping (spec changes apply to new launches only).
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
        Require(host.ActiveCount == 2
                && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.Spotlight
                && host.ActiveKind(ids[1]) == DockLaunchAnimationKind.EnergyCharge,
            "Spotlight and another kind must play concurrently on different games.");
        Require(IconFor(dock, ids[0]).Opacity == 1 && IconFor(dock, ids[1]).Opacity < 0.9,
            "Spotlight must dim the other launching icon while keeping its own undimmed.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        Require(IconFor(dock, ids[1]).Opacity == 1 && host.ActiveKind(ids[1]) == DockLaunchAnimationKind.EnergyCharge,
            "Ending the Spotlight must restore dimming and leave the other kind running.");
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
        AssertClean(dock, ids, "after Spotlight + EnergyCharge overlap");

        // Overlapping Spotlights: first key highlighted; ending it switches, ending last restores.
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
        Require(host.ActiveCount == 2 && IconFor(dock, ids[0]).Opacity == 1 && IconFor(dock, ids[1]).Opacity < 0.9,
            "Overlapping Spotlights must highlight the first key and dim the second.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        Require(IconFor(dock, ids[1]).Opacity == 1 && IconFor(dock, ids[0]).Opacity < 0.9,
            "Ending the highlighted Spotlight must switch the highlight to the overlapping Spotlight.");
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
        Require(ids.All(id => IconFor(dock, id).Opacity == 1), "Ending overlapping Spotlights must restore every opacity.");
        AssertClean(dock, ids, "after overlapping Spotlights");
    }

    private static void CheckStyleTogglesMidAnimation(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        dock.TrayStyle = DockStyle.Separate;
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
        Layout(dock);
        var separateSize = dock.PreferredWindowSize;
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge, "Style-toggle fixture must start EnergyCharge.");

        Size? connectedSize = null;
        for (var i = 0; i < 3; i++)
        {
            dock.TrayStyle = DockStyle.Connected;
            Layout(dock);
            connectedSize ??= dock.PreferredWindowSize;
            Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge
                    && dock.RenderedFaces.Count == ids.Length
                    && dock.PreferredWindowSize == connectedSize.Value,
                "Rapid Connected toggles during animation must keep the session and stable style geometry.");
            dock.TrayStyle = DockStyle.Separate;
            Layout(dock);
            Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge
                    && dock.RenderedFaces.Count == ids.Length
                    && dock.PreferredWindowSize == separateSize,
                "Rapid Separate toggles during animation must keep the session and stable style geometry.");
            Require(IconFor(dock, ids[0]).RenderTransform is TransformGroup { Children.Count: 2 },
                "Style toggles must not disturb the magnification transform group.");
        }
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        AssertClean(dock, ids, "after style toggles");
    }

    // ---- 3. Suspension / rebuild / unload cleanup invariants. ----

    private static void CheckSuspensionAndRebuild(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Spotlight };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
        Require(IconFor(dock, ids[1]).Opacity < 0.9, "Spotlight must be dimming before suspension.");
        dock.SetSuspended(true);
        Require(host.ActiveCount == 0 && host.ActiveKeys.Count == 0 && ids.All(id => IconFor(dock, id).Opacity == 1)
                && ids.All(id => IsRestingTransform(Parts(IconFor(dock, id)).Content.RenderTransform)),
            "Suspension mid-Spotlight must cancel everything, restore opacities/transform and leave no active keys.");
        dock.SetSuspended(false);
        dock.ApplyLaunchReducedMotion(false); // Resume may re-read the host preference; keep the fixture deterministic.
        Layout(dock);
        AssertClean(dock, ids, "after suspension resume");

        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.EnergyCharge };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
        dock.SetGames([]); // Empty rebuild unregisters every environment and prunes feedback.
        Layout(dock);
        Require(host.ActiveCount == 0 && !host.ActiveKeys.Contains(ids[0]),
            "Empty SetGames rebuild mid-animation must leave no active session or stale key.");
        dock.SetGames(Games);
        Layout(dock);
        AssertClean(dock, ids, "after empty SetGames rebuild");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge,
            "Rebuilt icons must accept launch animations again.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        AssertClean(dock, [ids[0]], "after rebuilt-icon launch");

        // Same-games rebuild preserves retained Launching states: re-registration restarts
        // playback for exactly the retained keys, with no duplicated overlays from the old
        // sessions (RegisterLaunchEnvironment re-notifies Launching on register).
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
        dock.SetGames(Games);
        Layout(dock);
        Require(host.ActiveCount == 2
                && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.EnergyCharge
                && host.ActiveKind(ids[1]) == DockLaunchAnimationKind.EnergyCharge
                && Parts(IconFor(dock, ids[0])).Front.Children.Count == 1
                && Parts(IconFor(dock, ids[1])).Front.Children.Count == 1,
            "Same-games rebuild must restart exactly the retained Launching animations without stacking overlays.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
        AssertClean(dock, ids, "after same-games rebuild preservation");
    }

    private static void CheckUnloadAndReregister(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.Ripple };
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        var button = IconFor(dock, ids[0]);
        var (_, back, front) = Parts(button);
        Require(back.Children.Count == 2, "Unload fixture must have Ripple overlays before unload.");

        // A detached view never loads; invoke its unload handler directly (same cleanup path).
        InvokeDockLifecycle(dock, "DockView_Unloaded");
        Require(host.ActiveCount == 0 && back.Children.Count == 0 && front.Children.Count == 0
                && IsRestingTransform(Parts(button).Content.RenderTransform),
            "Unload must cancel playback and remove overlays/transforms.");
        dock.SetGames(Games); // Re-register fresh environments.
        InvokeDockLifecycle(dock, "DockView_Loaded");
        Layout(dock);
        Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent,
            "Re-registering after unload must restore a loaded, visible/input-safe Dock fixture.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
        Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.Ripple,
            "Re-registration after unload + rebuild must restart playback.");
        dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
        AssertClean(dock, [ids[0]], "after unload/reregister cycle");
    }

    // ---- 2b. Shared Aurora scene, completion fade, fallback, overlap and cleanup. ----

    private static void CheckAuroraTransitions(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;
        var root = (Panel)dock.FindName("RootGrid")!;
        var rootChildCount = root.Children.Count;
        var sceneHost = (FrameworkElement)dock.FindName("DockSceneHost")!;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            var fake = new FakeAmbientPresenter();
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            dock.TrayStyle = DockStyle.Separate;
            dock.LaunchAnimation = new DockLaunchAnimationSpec
            {
                Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
                AuroraColorMode = DockAuroraColorMode.CustomColors,
                AuroraBrightness = 1.2, AuroraGlowHeight = 96,
                AuroraMorphIntensity = 1.3, Speed = 1.25
            };
            dock.SettleLiquidForTesting();
            Layout(dock);
            var baseline = Capture(dock, ids);
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            Layout(dock);
            Require(host.IsActive(ids[0]) && dock.IsAuroraLaunchActive(ids[0])
                && host.ActiveKind(ids[0]) == DockLaunchAnimationKind.AuroraLiquidMorph,
                "Aurora Liquid Morph must register independently in the shared host.");
            Require(fake.Requests.Count == 1 && fake.Requests[0].Key == ids[0]
                && fake.Requests[0].Spec.Kind == DockLaunchAnimationKind.AuroraLiquidMorph
                && fake.Requests[0].Spec.AuroraGlowHeight == 96
                && fake.Requests[0].Spec.AuroraMorphIntensity == 1.3
                && fake.Requests[0].Palette.Count == 3,
                "Aurora Liquid Morph must request one shared ambient session with the configured palette/settings.");
            Require(scene.IsSceneTransitionActive && scene.AttachedHandleCount == 1
                && scene.LastEffectiveKind == DockLaunchAnimationKind.AuroraLiquidMorph
                && scene.TransitionStartCount >= 1,
                "Liquid Morph must own one scene transition for the dock.");
            Require(sceneHost.RenderTransform is TransformGroup { Children.Count: 3 }
                && sceneHost.RenderTransformOrigin == new Point(0.5, 1),
                "The scene transform must affect the whole dock from a bottom-center origin.");
            Require(root.Children.Count == rootChildCount,
                "Liquid Morph must morph the Dock without adding decorative overlays to the root.");
            Require(IsIdentityTransform(Parts(IconFor(dock, ids[1])).Content.RenderTransform)
                && IconFor(dock, ids[1]).Opacity == 1,
                "The remaining dock icons must stay stationary during Aurora ignition.");
            RequireGeometry(dock, ids, baseline, "Aurora Liquid Morph active");

            // The preview/fast-window path uses the same completion fade and restores everything.
            Require(dock.CompleteAuroraLaunch(ids[0]), "Aurora completion request must be accepted.");
            Require(scene.IsFading && fake.Sessions.Count == 1 && fake.Sessions[0].FadeRequested,
                "Aurora completion must fade the shared ambient light rather than snapping off.");
            scene.ForceFinishFadeForTesting();
            Layout(dock);
            Require(!host.IsActive(ids[0]) && !dock.IsAuroraLaunchActive(ids[0]) && !dock.HasLaunchFeedback(ids[0]),
                "Aurora fade completion must clear the launch session and feedback state.");
            Require(fake.Sessions.All(session => session.Disposed) && root.Children.Count == rootChildCount
                && scene.AttachedHandleCount == 0 && !scene.IsSceneTransitionActive
                && (sceneHost.RenderTransform is null || ReferenceEquals(sceneHost.RenderTransform, Transform.Identity))
                && Math.Abs(sceneHost.Opacity - 1) < 0.0001,
                "Aurora completion must remove overlays, clocks and scene transforms.");
            AssertClean(dock, [ids[0]], "after Aurora completion fade");

            // Dissolve has no liquid overlay and no selected-icon melt transform.
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(host.ActiveKind(ids[1]) == DockLaunchAnimationKind.AuroraDissolve
                && fake.Requests.Count == 2 && fake.Requests[1].Spec.Kind == DockLaunchAnimationKind.AuroraDissolve
                && fake.Requests[1].Spec.AuroraColorMode == DockAuroraColorMode.Rgb,
                "Aurora Dissolve must register independently and share the same ambient presenter.");
            Require(root.Children.Count == rootChildCount
                && sceneHost.RenderTransform is TransformGroup { Children.Count: 3 },
                "Dissolve must use the light fade/translation path without Liquid Morph's overlay.");
            // Failure/timeout cancels immediately, restores the dock and clears ambient light.
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Failed);
            Require(!host.IsActive(ids[1]) && !dock.IsAuroraLaunchActive(ids[1])
                && fake.Sessions[1].Cancelled && fake.Sessions[1].Disposed
                && scene.AttachedHandleCount == 0 && !scene.IsSceneTransitionActive
                && (sceneHost.RenderTransform is null || ReferenceEquals(sceneHost.RenderTransform, Transform.Identity)),
                "Aurora failure must remove light and restore the dock immediately.");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, ids, "after Aurora failed cleanup");

            // Capability fallback: saved Liquid Morph preference remains, rendering falls back to Dissolve.
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = false;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.AuroraLiquidMorph
                && scene.LastEffectiveKind == DockLaunchAnimationKind.AuroraDissolve
                && fake.Requests[^1].Spec.Kind == DockLaunchAnimationKind.AuroraDissolve
                && root.Children.Count == rootChildCount,
                "Unavailable GPU rendering must fall back to Dissolve without changing the saved/active preference kind.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Cancelled);
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            AssertClean(dock, ids, "after Liquid Morph fallback cleanup");
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;

            // Overlapping Aurora launches share one ambient session and one transition.
            var transitionsBefore = scene.TransitionStartCount;
            var ambientBefore = fake.Requests.Count;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(scene.AttachedHandleCount == 2 && fake.Requests.Count == ambientBefore + 1
                && scene.TransitionStartCount == transitionsBefore + 1,
                "Simultaneous Aurora launches must share the scene transition and ambient session.");
            Require(dock.CompleteAuroraLaunch(ids[0]) && !scene.IsFading,
                "One game's completion must not fade ambience needed by another launching game.");
            Require(dock.CompleteAuroraLaunch(ids[1]) && scene.IsFading,
                "The last active Aurora completion must begin exactly one shared fade.");
            scene.ForceFinishFadeForTesting();
            Require(host.ActiveCount == 0 && !dock.HasLaunchFeedback(ids[0]) && !dock.HasLaunchFeedback(ids[1])
                && fake.Sessions.All(session => session.Disposed),
                "Shared Aurora fade completion must clear every waiting game and session.");
            AssertClean(dock, ids, "after overlapping Aurora completion");
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    // The launch wait after the Aurora transition draws nothing, so it must not hold the frame loop.
    private static void CheckAuroraHoldReleasesFrameLoop(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;

        void Frame()
        {
            Thread.Sleep(2);
            typeof(DockView).GetMethod("CompositionTarget_Rendering", PrivateInstance)!
                .Invoke(dock, [dock, EventArgs.Empty]);
        }

        // Frames advance the simulation by real time, so surface ripples take many of them.
        void FramesUntilReleased(string message)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (dock.IsFrameLoopActive && DateTime.UtcNow < deadline) Frame();
            Require(!dock.IsFrameLoopActive && dock.LiquidSimulation.IsSettled, message);
        }

        void Hold()
        {
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve, Speed = 2 };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            Require(dock.IsFrameSubscribed && !scene.IsHolding, "The Aurora transition must keep frames running.");
            var step = typeof(DockLaunchAnimationHost).GetMethod("OnRendering", PrivateInstance)!;
            for (var i = 0; i < 400; i++) step.Invoke(host, [null, EventArgs.Empty]);
            var wait = new DispatcherFrame();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            poll.Tick += (_, _) => { if (scene.IsHolding || DateTime.UtcNow > deadline) wait.Continue = false; };
            poll.Start();
            Dispatcher.PushFrame(wait);
            poll.Stop();
            Require(scene.IsHolding, "The Aurora transition must settle into a hold.");
            FramesUntilReleased("A held Aurora launch must release the frame loop.");
            Require(scene.IsHolding && host.IsActive(ids[0]) && dock.IsAuroraInputBlocked,
                "The frame loop must be released while the Aurora launch is still waiting.");
        }

        try
        {
            SetPrivateField(dock, "_loaded", true); // Allow the frame loop on the detached fixture.
            dock.ApplyLaunchReducedMotion(false);
            dock.SettleLiquidForTesting();

            Hold();
            Require(dock.CompleteAuroraLaunch(ids[0]) && dock.IsFrameSubscribed,
                "The restore fade must restart frames.");
            scene.ForceFinishFadeForTesting();
            FramesUntilReleased("A finished Aurora launch must end frame-free.");
            Require(host.ActiveCount == 0, "A finished Aurora launch must leave no session.");

            Hold();
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(dock.IsFrameSubscribed, "Another launch during an Aurora hold must restart frames.");
            // Settle its surface ripple so only the running session can be keeping the loop.
            dock.SettleLiquidForTesting();
            Frame();
            Require(dock.LiquidSimulation.IsSettled && host.IsActive(ids[1]) && dock.IsFrameSubscribed,
                "A non-Aurora launch must keep frames during an Aurora hold.");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            FramesUntilReleased("The hold must release frames again once the other launch ends.");
            Require(scene.IsHolding && host.IsActive(ids[0]), "The Aurora launch must still be holding.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Failed);
            Require(!dock.IsAuroraInputBlocked && dock.IsFrameSubscribed,
                "An immediate restore must request a frame.");
            FramesUntilReleased("The restored Dock must end frame-free.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            AssertClean(dock, ids, "after Aurora hold frame checks");
        }
        finally
        {
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            SetPrivateField(dock, "_loaded", false);
            typeof(DockView).GetMethod("StopLiquidFrames", PrivateInstance)!.Invoke(dock, []);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    // ---- 2c. Aurora input isolation, selected melt intensity, mixed overlap. ----

    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void SetPrivateField(DockView dock, string name, object? value) =>
        typeof(DockView).GetField(name, PrivateInstance)!.SetValue(dock, value);

    private static object? GetPrivateField(DockView dock, string name) =>
        typeof(DockView).GetField(name, PrivateInstance)!.GetValue(dock);

    // A detached DockView has no PresentationSource, which KeyEventArgs rejects. Supply a
    // hidden, never-shown/non-activating source instead of showing a window for the fixture.
    private static HwndSource CreateHiddenKeyboardInputSource() => new(new HwndSourceParameters("Game Shelf smoke keyboard input")
    {
        WindowStyle = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE: created hidden, never shown.
        ExtendedWindowStyle = unchecked((int)0x08000000), // WS_EX_NOACTIVATE.
        Width = 0, Height = 0, PositionX = -32000, PositionY = -32000
    });

    private static void InvokePreviewKeyDown(DockView dock, PresentationSource inputSource, Key key)
    {
        // A hand-constructed KeyEventArgs needs its RoutedEvent before a handler may set Handled.
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, inputSource, Environment.TickCount, key)
            { RoutedEvent = UIElement.PreviewKeyDownEvent };
        typeof(DockView).GetMethod("DockView_PreviewKeyDown", PrivateInstance)!
            .Invoke(dock, [dock, args]);
        Require(args.Handled || key == Key.Escape, "A blocked keyboard activation must be marked handled.");
    }

    private static void CheckAuroraInputBlocking(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        var fake = new FakeAmbientPresenter();
        using var inputSource = CreateHiddenKeyboardInputSource();
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
            Layout(dock);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                    && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent && !dock.IsVisibilityFullyHidden,
                "Aurora input fixture must start visible, present and input-safe.");

            var launches = 0;
            EventHandler<GameEntry> onLaunch = (_, _) => { launches++; };
            dock.GameLaunchRequested += onLaunch;
            try
            {
                // Hover/keyboard transient state exists before the launch; starting the
                // Aurora session must clear it and block further activation.
                SetPrivateField(dock, "_hoverId", ids[0]);
                SetPrivateField(dock, "_focusId", ids[0]);
                dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
                Require(dock.IsAuroraInputBlocked && scene.IsInputBlocked
                        && !dock.AuroraSceneHitTestVisibleForTesting
                        && GetPrivateField(dock, "_hoverId") is null,
                    "An active Aurora session must block input, hide the scene from hit-testing and clear hover state.");
                // Even with stale transient ids reinstalled, Enter must not launch.
                SetPrivateField(dock, "_hoverId", ids[0]);
                InvokePreviewKeyDown(dock, inputSource, Key.Enter);
                InvokePreviewKeyDown(dock, inputSource, Key.Space);
                Require(launches == 0 && !dock.IsActionsOpen,
                    "Keyboard launch/menu activation must be suppressed while Aurora owns the dock.");
                dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Failed);
                Layout(dock);
            }
            finally
            {
                dock.GameLaunchRequested -= onLaunch;
            }
            Require(!dock.IsAuroraInputBlocked && dock.AuroraSceneHitTestVisibleForTesting
                    && dock.IsVisibilityInputSafe
                    && fake.Sessions.All(session => session.Disposed),
                "Cancelling Aurora must restore normal interaction, visibility input safety and hit-testing.");
            // Normal keyboard activation works again after the session ends.
            var launchesAfter = 0;
            EventHandler<GameEntry> onLaunchAfter = (_, _) => { launchesAfter++; };
            dock.GameLaunchRequested += onLaunchAfter;
            try
            {
                SetPrivateField(dock, "_hoverId", ids[1]);
                SetPrivateField(dock, "_keyboardMode", false);
                InvokePreviewKeyDown(dock, inputSource, Key.Enter);
                Require(launchesAfter == 1, "Keyboard launch must work again after Aurora cleanup.");
            }
            finally
            {
                dock.GameLaunchRequested -= onLaunchAfter;
            }
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, ids, "after Aurora input-blocking checks");
            Require(host.ActiveCount == 0, "Input-blocking checks must leave no active session.");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    private static void CheckAuroraSelectedMeltIntensity(DockView dock, string[] ids)
    {
        var scene = dock.AuroraScene;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        var fake = new FakeAmbientPresenter();
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            Layout(dock);
            double lowScaleX = 0, lowScaleY = 0, lowTranslate = 0;
            double highScaleX = 0, highScaleY = 0, highTranslate = 0;
            foreach (var intensity in new[] { 0.5, 1.5 })
            {
                var spec = new DockLaunchAnimationSpec
                {
                    Kind = DockLaunchAnimationKind.AuroraLiquidMorph,
                    AuroraMorphIntensity = intensity
                };
                dock.LaunchAnimation = spec;
                dock.ShowLaunchFeedback(ids[2], CaseLaunchState.Launching);
                var expected = AuroraAnimationBase.SelectedMeltTargets(intensity, UserSettings.DefaultDockIconSize);
                var melt = AuroraAnimationBase.LastSelectedMeltForTesting
                    ?? throw new InvalidOperationException("Liquid Morph must record its selected-icon melt targets.");
                var phases = AuroraLaunchMath.Phases(DockLaunchAnimationSpec.Normalize(spec),
                    DockLaunchAnimationKind.AuroraLiquidMorph);
                Require(Math.Abs(melt.ScaleX - expected.ScaleX) < 1e-9
                        && Math.Abs(melt.ScaleY - expected.ScaleY) < 1e-9
                        && Math.Abs(melt.TranslateDip - expected.TranslateDip) < 1e-9
                        && melt.Delay == phases.TransitionDelay + TimeSpan.FromTicks((long)(phases.Transition.Ticks * 0.55)),
                    $"Selected melt at Morph Intensity {intensity} must use the shared intensity-driven targets after the other icons.");
                Require(scene.LastNonSelectedMeltScaleXForTesting == AuroraMorphMath.MeltScaleX(intensity)
                        && scene.LastNonSelectedMeltScaleYForTesting == AuroraMorphMath.MeltScaleY(intensity),
                    "Non-selected icon melts must use the same shared Morph Intensity bounds.");
                if (intensity == 0.5)
                {
                    lowScaleX = melt.ScaleX;
                    lowScaleY = melt.ScaleY;
                    lowTranslate = melt.TranslateDip;
                }
                else
                {
                    highScaleX = melt.ScaleX;
                    highScaleY = melt.ScaleY;
                    highTranslate = melt.TranslateDip;
                }
                dock.ShowLaunchFeedback(ids[2], CaseLaunchState.Cancelled);
                dock.ShowLaunchFeedback(ids[2], CaseLaunchState.None);
            }
            Require(highScaleX > lowScaleX && highScaleY < lowScaleY && highTranslate > lowTranslate,
                "Raising Morph Intensity must stretch/flatten/extend the selected melt within the shared bounds.");
            AssertClean(dock, [ids[2]], "after selected-melt intensity checks");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    private static void CheckAuroraMixedOverlap(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;
        var root = (Panel)dock.FindName("RootGrid")!;
        var rootChildCount = root.Children.Count;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        var fake = new FakeAmbientPresenter();
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            Layout(dock);

            // Dissolve first, Liquid Morph joins: the first kind owns the shared scene.
            var transitionsBefore = scene.TransitionStartCount;
            var requestsBefore = fake.Requests.Count;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph };
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(scene.AttachedHandleCount == 2 && scene.TransitionStartCount == transitionsBefore + 1
                    && fake.Requests.Count == requestsBefore + 1
                    && scene.LastEffectiveKind == DockLaunchAnimationKind.AuroraDissolve
                    && root.Children.Count == rootChildCount,
                "Mixed Aurora overlap must keep the first kind's scene (Dissolve wins, no second overlay/ambient).");
            // One of two fails: the other keeps the shared light alive; last completion fades.
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Failed);
            Require(!host.IsActive(ids[1]) && host.IsActive(ids[0]) && scene.IsSceneTransitionActive
                    && !fake.Sessions[^1].Disposed,
                "Failing one of two mixed Aurora launches must leave the other running with its ambient light.");
            Require(dock.CompleteAuroraLaunch(ids[0]) && scene.IsFading,
                "The surviving mixed Aurora launch must complete through the shared fade.");
            scene.ForceFinishFadeForTesting();
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, [ids[0], ids[1]], "after Dissolve-first mixed overlap");

            // Liquid Morph first, Dissolve joins: Liquid Morph owns the scene; cancelling the
            // first leaves the second, and failing the last restores immediately (no fade).
            transitionsBefore = scene.TransitionStartCount;
            requestsBefore = fake.Requests.Count;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph };
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraDissolve };
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            Require(scene.AttachedHandleCount == 2 && scene.TransitionStartCount == transitionsBefore + 1
                    && fake.Requests.Count == requestsBefore + 1
                    && scene.LastEffectiveKind == DockLaunchAnimationKind.AuroraLiquidMorph
                    && root.Children.Count == rootChildCount,
                "Mixed Aurora overlap must keep the first kind's scene (Liquid Morph wins).");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            Require(!host.IsActive(ids[0]) && host.IsActive(ids[1]) && scene.IsSceneTransitionActive
                    && !fake.Sessions[^1].Disposed,
                "Cancelling the first of two mixed Aurora launches must leave the second running.");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Failed);
            Require(host.ActiveCount == 0 && !scene.IsSceneTransitionActive && !scene.IsFading
                    && fake.Sessions[^1].Disposed
                    && root.Children.Count == rootChildCount,
                "Failing the last mixed Aurora launch must restore the dock immediately.");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, [ids[0], ids[1]], "after Liquid-first mixed overlap");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    // ---- 2d. Silent-cancel paths must not strand Aurora Requested feedback. ----

    private static void CheckAuroraStrandedRequested(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        var fake = new FakeAmbientPresenter();
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph };
            Layout(dock);

            // Reduced motion mid-Aurora (Requested): ambient/scene cleaned, clear scheduled,
            // and turning reduced motion back off must not restart a Requested game.
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Requested);
            Require(dock.IsAuroraLaunchActive(ids[0]) && !dock.HasFeedbackTimer(ids[0]),
                "Aurora Requested normally awaits the completion path with no clearing timer.");
            dock.ApplyLaunchReducedMotion(true);
            Require(!host.IsActive(ids[0]) && !scene.IsSceneTransitionActive && !dock.IsAuroraInputBlocked
                    && fake.Sessions[^1].Disposed
                    && dock.LaunchStateFor(ids[0]) == CaseLaunchState.Requested && dock.HasFeedbackTimer(ids[0]),
                "Reduced motion mid-Aurora Requested must clean the scene/ambient and schedule the bounded feedback clear.");
            dock.ApplyLaunchReducedMotion(false);
            Require(!host.IsActive(ids[0]) && dock.HasFeedbackTimer(ids[0]),
                "Leaving reduced motion must not restart a Requested Aurora launch; its clear stays scheduled.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            Require(dock.FeedbackTimerCount == 0, "Clearing stranded Requested feedback must not leak its timer.");

            // Launching (not Requested) still resumes when reduced motion turns off.
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Launching);
            dock.ApplyLaunchReducedMotion(true);
            Require(!host.IsActive(ids[0]) && dock.LaunchStateFor(ids[0]) == CaseLaunchState.Launching,
                "Reduced motion mid-Aurora Launching must cancel playback but retain the Launching state.");
            dock.ApplyLaunchReducedMotion(false);
            Require(host.ActiveKind(ids[0]) == DockLaunchAnimationKind.AuroraLiquidMorph && scene.IsSceneTransitionActive,
                "Leaving reduced motion must resume a still-Launching Aurora animation.");
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.Failed);
            dock.ShowLaunchFeedback(ids[0], CaseLaunchState.None);
            Require(dock.FeedbackTimerCount == 0 && !dock.IsAuroraInputBlocked,
                "Resumed-then-failed Aurora cleanup must leave no timers or input block.");

            // Same-games rebuild mid-Aurora Requested: retained feedback is scheduled to
            // clear, the scene/ambient are cleaned, and Launching rebuilds still restart.
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Requested);
            var sessionsBefore = fake.Sessions.Count;
            dock.SetGames(Games);
            Layout(dock);
            Require(!host.IsActive(ids[1]) && !scene.IsSceneTransitionActive && !dock.IsAuroraInputBlocked
                    && fake.Sessions[sessionsBefore - 1].Disposed
                    && fake.Sessions.Count == sessionsBefore
                    && dock.LaunchStateFor(ids[1]) == CaseLaunchState.Requested && dock.HasFeedbackTimer(ids[1]),
                "Same-games rebuild mid-Aurora Requested must clean the scene and schedule the bounded clear (no new ambient session).");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            Require(dock.FeedbackTimerCount == 0, "Rebuild-stranded Requested cleanup must not leak its timer.");

            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Launching);
            dock.SetGames(Games);
            Layout(dock);
            Require(host.ActiveKind(ids[1]) == DockLaunchAnimationKind.AuroraLiquidMorph
                    && scene.IsSceneTransitionActive && dock.IsAuroraInputBlocked,
                "Same-games rebuild must keep restarting retained Launching Aurora animations.");
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.Cancelled);
            dock.ShowLaunchFeedback(ids[1], CaseLaunchState.None);
            AssertClean(dock, ids, "after stranded-Requested checks");
            Require(dock.FeedbackTimerCount == 0, "No feedback timer may survive the stranded-Requested checks.");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    private static void CheckAuroraSuspensionAndUnloadCleanup(DockView dock, string[] ids)
    {
        var host = dock.LaunchAnimationHost;
        var scene = dock.AuroraScene;
        var root = (Panel)dock.FindName("RootGrid")!;
        var rootChildCount = root.Children.Count;
        var sceneHost = (FrameworkElement)dock.FindName("DockSceneHost")!;
        var previousOverride = DockAuroraScene.LiquidMorphCapabilityOverrideForTesting;
        var fake = new FakeAmbientPresenter();
        try
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = true;
            dock.AuroraPresenter = fake;
            dock.ApplyLaunchReducedMotion(false);
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.AuroraLiquidMorph };
            Layout(dock);

            dock.ShowLaunchFeedback(ids[3], CaseLaunchState.Launching);
            dock.ShowLaunchFeedback(ids[3], CaseLaunchState.Requested);
            Require(scene.IsSceneTransitionActive && dock.IsAuroraInputBlocked,
                "Suspension fixture must start mid-Aurora with input blocked.");
            dock.SetSuspended(true);
            Require(host.ActiveCount == 0 && !scene.IsSceneTransitionActive && !scene.IsFading
                    && !dock.IsAuroraInputBlocked && fake.Sessions[^1].Disposed
                    && root.Children.Count == rootChildCount
                    && (sceneHost.RenderTransform is null || ReferenceEquals(sceneHost.RenderTransform, Transform.Identity))
                    && Math.Abs(sceneHost.Opacity - 1) < 0.0001
                    && !dock.HasLaunchFeedback(ids[3]) && dock.FeedbackTimerCount == 0
                    && !dock.IsHitTestVisible,
                "Suspension mid-Aurora must cancel ambient/overlay/scene, clear feedback/timers and preserve suspended hit-testing.");
            dock.SetSuspended(false);
            dock.ApplyLaunchReducedMotion(false);
            Layout(dock);
            Require(dock.IsHitTestVisible && dock.AuroraSceneHitTestVisibleForTesting,
                "Resuming must restore hit-testing on both the view and the scene host.");
            AssertClean(dock, ids, "after Aurora suspension cleanup");

            dock.ShowLaunchFeedback(ids[3], CaseLaunchState.Launching);
            Require(scene.IsSceneTransitionActive, "Unload fixture must start mid-Aurora.");
            InvokeDockLifecycle(dock, "DockView_Unloaded");
            Require(host.ActiveCount == 0 && !scene.IsSceneTransitionActive && !scene.IsFading
                    && fake.Sessions[^1].Disposed
                    && root.Children.Count == rootChildCount
                    && (sceneHost.RenderTransform is null || ReferenceEquals(sceneHost.RenderTransform, Transform.Identity))
                    && Math.Abs(sceneHost.Opacity - 1) < 0.0001
                    && !dock.HasLaunchFeedback(ids[3]) && dock.FeedbackTimerCount == 0,
                "Unload mid-Aurora must cancel ambient/overlay/scene and clear feedback/timers.");
            dock.SetGames(Games);
            InvokeDockLifecycle(dock, "DockView_Loaded");
            Layout(dock);
            Require(dock.VisibilityAnimationState == DockVisibilityAnimationState.IdleVisible
                    && dock.IsVisibilityInputSafe && dock.IsVisibilityPresent,
                "Reload after unload must restore a visible/input-safe Dock fixture.");
            AssertClean(dock, ids, "after Aurora unload cleanup and rebuild");
            dock.ShowLaunchFeedback(ids[3], CaseLaunchState.Launching);
            Require(host.ActiveKind(ids[3]) == DockLaunchAnimationKind.AuroraLiquidMorph,
                "Rebuilt icons must play Aurora again after unload cleanup.");
            dock.ShowLaunchFeedback(ids[3], CaseLaunchState.None);
            AssertClean(dock, [ids[3]], "after post-unload Aurora replay");
        }
        finally
        {
            DockAuroraScene.LiquidMorphCapabilityOverrideForTesting = previousOverride;
            dock.AuroraPresenter = null;
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = DockLaunchAnimationKind.SpringBounce };
        }
    }

    private sealed class FakeAmbientPresenter : IDockAuroraAmbientPresenter
    {
        public List<DockAuroraAmbientRequest> Requests { get; } = [];
        public List<FakeAmbientSession> Sessions { get; } = [];
        public int ActiveCount => Sessions.Count(session => session.IsActive);
        public IDockAuroraAmbientSession Begin(DockAuroraAmbientRequest request)
        {
            Requests.Add(request);
            var session = new FakeAmbientSession();
            Sessions.Add(session);
            return session;
        }
    }

    private sealed class FakeAmbientSession : IDockAuroraAmbientSession
    {
        public bool IsActive { get; private set; } = true;
        public bool EmergenceStarted { get; private set; }
        public bool FadeRequested { get; private set; }
        public bool Cancelled { get; private set; }
        public bool Disposed { get; private set; }
        public void BeginEmergence(TimeSpan duration) => EmergenceStarted = true;
        public void CompleteFade(TimeSpan duration, Action? completed = null)
        {
            if (_faded || Disposed) { completed?.Invoke(); return; }
            _faded = true;
            FadeRequested = true;
            IsActive = false;
            completed?.Invoke();
        }
        public void Cancel()
        {
            if (Disposed) return;
            Cancelled = true;
            IsActive = false;
        }
        public void Dispose()
        {
            Disposed = true;
            IsActive = false;
        }
        private bool _faded;
    }

    // Start/stop sanity: many cycles return to baseline within a generous bound (no frame-rate claim).
    private static void CheckStartStopSanity(DockView dock, string id)
    {
        var host = dock.LaunchAnimationHost;
        var stopwatch = Stopwatch.StartNew();
        foreach (var kind in Enum.GetValues<DockLaunchAnimationKind>())
        {
            dock.LaunchAnimation = new DockLaunchAnimationSpec { Kind = kind };
            for (var i = 0; i < 10; i++)
            {
                dock.ShowLaunchFeedback(id, CaseLaunchState.Launching);
                dock.ShowLaunchFeedback(id, CaseLaunchState.None);
            }
        }
        stopwatch.Stop();
        Require(host.ActiveCount == 0, "Start/stop cycles must return to zero active animations.");
        AssertClean(dock, [id], "after start/stop sanity");
        Require(stopwatch.Elapsed < TimeSpan.FromSeconds(20),
            $"80 start/stop cycles took {stopwatch.Elapsed}; expected a generous-bound finish well under 20s.");
        Console.WriteLine($"OBSERVE: 80 Dock launch-animation start/stop cycles completed in {stopwatch.ElapsedMilliseconds} ms with counts back at baseline.");
    }

    // ---- Helpers. ----

    private sealed record Geometry(Size Preferred, DockFace[] Faces, Rect? Activation, Point[] Positions, Transform? OuterTransform);

    private static Geometry Capture(DockView dock, string[] ids) => new(
        dock.PreferredWindowSize,
        dock.RenderedFaces.ToArray(),
        dock.GetInteractiveBounds().FirstOrDefault(),
        ids.Select(id => { var b = IconFor(dock, id); return new Point(Canvas.GetLeft(b), Canvas.GetTop(b)); }).ToArray(),
        IconFor(dock, ids[0]).RenderTransform);

    private static void RequireGeometry(DockView dock, string[] ids, Geometry baseline, string stage)
    {
        var now = Capture(dock, ids);
        // The activation surface (first bound) is stable; a title bound may appear while launching.
        Require(now.Preferred == baseline.Preferred && now.Faces.SequenceEqual(baseline.Faces)
                && now.Activation == baseline.Activation && now.Positions.SequenceEqual(baseline.Positions),
            $"{stage}: starting the animation changed preferred size ({baseline.Preferred} -> {now.Preferred}), rendered faces (eq={now.Faces.SequenceEqual(baseline.Faces)}), activation bounds ({baseline.Activation} -> {now.Activation}) or icon positions (eq={now.Positions.SequenceEqual(baseline.Positions)}).");
    }

    private static void AssertClean(DockView dock, IEnumerable<string> ids, string stage)
    {
        var host = dock.LaunchAnimationHost;
        Require(host.ActiveCount == 0 && host.ActiveKeys.Count == 0, $"{stage}: host must have no active keys.");
        foreach (var id in ids)
        {
            var button = IconFor(dock, id);
            var (content, back, front) = Parts(button);
            Require(back.Children.Count == 0 && front.Children.Count == 0, $"{stage}: overlays must be empty for {id}.");
            Require(IsRestingTransform(content.RenderTransform) && content.Opacity == 1, $"{stage}: LaunchContentHost transform/opacity must be restored for {id}.");
            Require(button.Opacity == 1, $"{stage}: button opacity must be restored for {id}.");
            Require(button.RenderTransform is TransformGroup { Children.Count: 2 }, $"{stage}: magnification group must stay intact for {id}.");
        }
    }

    private static (FrameworkElement Content, Canvas Back, Canvas Front) Parts(Button button) => (
        button.Template.FindName("LaunchContentHost", button) as FrameworkElement
            ?? throw new InvalidOperationException("Dock icon template must provide LaunchContentHost."),
        button.Template.FindName("LaunchBackOverlay", button) as Canvas
            ?? throw new InvalidOperationException("Dock icon template must provide LaunchBackOverlay."),
        button.Template.FindName("LaunchOverlay", button) as Canvas
            ?? throw new InvalidOperationException("Dock icon template must provide LaunchOverlay."));

    private static Button IconFor(DockView dock, string id) => Descendants<Button>(dock)
        .First(button => button.DataContext is GameCasePresentation p && p.Game.Id == id);


    /// <summary>WPF's resting RenderTransform is Transform.Identity (its DP default), never engine-owned.</summary>
    private static bool IsRestingTransform(Transform? transform) =>
        transform is null || ReferenceEquals(transform, Transform.Identity);

    private static bool IsIdentityTransform(Transform? transform)
    {
        if (IsRestingTransform(transform)) return true;
        if (transform is not TransformGroup group) return false;
        foreach (var child in group.Children)
        {
            switch (child)
            {
                case ScaleTransform scale when Math.Abs(scale.ScaleX - 1) > 1e-6 || Math.Abs(scale.ScaleY - 1) > 1e-6: return false;
                case SkewTransform skew when Math.Abs(skew.AngleX) > 1e-6 || Math.Abs(skew.AngleY) > 1e-6: return false;
                case TranslateTransform translate when Math.Abs(translate.X) > 1e-6 || Math.Abs(translate.Y) > 1e-6: return false;
                case RotateTransform rotate when Math.Abs(rotate.Angle) > 1e-6: return false;
            }
        }
        return true;
    }

    private static void InvokeDockLifecycle(DockView dock, string methodName)
    {
        var method = typeof(DockView).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"DockView must expose {methodName} to this fixture.");
        method.Invoke(dock, [dock, new RoutedEventArgs()]);
    }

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

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
