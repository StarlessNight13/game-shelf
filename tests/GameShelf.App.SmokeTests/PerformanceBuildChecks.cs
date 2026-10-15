using System.Reflection;
using GameShelf.App.Controls;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static void CheckPerformanceBuild()
    {
#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
        const bool diagnosticsExpected = true;
#else
        const bool diagnosticsExpected = false;
#endif
        var assembly = typeof(GameCase).Assembly;
        foreach (var name in new[]
        {
            "GameShelf.App.Presentation.AnimationLayoutDiagnostics",
            "GameShelf.App.Presentation.PointerPathDiagnostics",
            "GameShelf.App.Hosting.DesktopRegionDiagnostics",
            "GameShelf.App.Artwork.ArtworkRefreshDiagnostics"
        })
            Require((assembly.GetType(name) is not null) == diagnosticsExpected,
                $"Performance instrumentation in {name} does not match this build's diagnostic setting.");

        const BindingFlags declaredMethods = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var control in new[] { typeof(GameCase), typeof(ShelfMenu), typeof(LayoutMeasuredStackPanel) })
            foreach (var name in new[] { "MeasureOverride", "ArrangeOverride" })
                Require((control.GetMethod(name, declaredMethods) is not null) == diagnosticsExpected,
                    $"Profiling override {control.Name}.{name} does not match this build's diagnostic setting.");

        foreach (var name in new[]
        {
            "MeasureAnimationLayout", "MeasurePointerPath", "MeasureContextMenu",
            "MeasureShadowEffects", "MeasureArtworkRefresh"
        })
            Require((typeof(Program).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic) is not null) == diagnosticsExpected,
                $"Benchmark entry point {name} does not match this build's diagnostic setting.");

        Console.WriteLine(diagnosticsExpected
            ? "PASS: opt-in performance counters, layout overrides and benchmark entry points are present."
            : "PASS: ordinary build omits performance counters, layout overrides and benchmark entry points.");
    }
}
