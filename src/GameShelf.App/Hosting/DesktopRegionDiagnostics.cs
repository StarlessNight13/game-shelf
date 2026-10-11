#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;

namespace GameShelf.App.Hosting;

// Opt-in, UI-thread-only counters; ordinary builds contain no instrumentation.
internal static class DesktopRegionDiagnostics
{
    internal enum Operation { LayoutUpdated, Update, Bounds, Apply }
    private static readonly long[] Calls = new long[4];
    private static readonly long[] Ticks = new long[4];
    private static bool _enabled;

    internal static void Begin()
    {
        Array.Clear(Calls);
        Array.Clear(Ticks);
        _enabled = true;
    }

    internal static IReadOnlyDictionary<string, Measurement> End()
    {
        _enabled = false;
        return Enum.GetValues<Operation>().ToDictionary(operation => operation.ToString(),
            operation => new Measurement(Calls[(int)operation], Ticks[(int)operation] * 1000.0 / Stopwatch.Frequency));
    }

    internal static Scope Measure(Operation operation) => new(operation, _enabled ? Stopwatch.GetTimestamp() : 0);
    internal readonly record struct Measurement(long Calls, double Milliseconds);
    internal readonly struct Scope(Operation operation, long started) : IDisposable
    {
        public void Dispose()
        {
            if (started == 0) return;
            Calls[(int)operation]++;
            Ticks[(int)operation] += Stopwatch.GetTimestamp() - started;
        }
    }
}
#endif
