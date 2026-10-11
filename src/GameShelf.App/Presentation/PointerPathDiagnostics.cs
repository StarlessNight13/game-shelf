#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;

namespace GameShelf.App.Presentation;

// UI-thread-only, opt-in counters. Ordinary builds omit all pointer instrumentation.
internal static class PointerPathDiagnostics
{
    internal enum Operation { Reconcile, UpdatePointer, Seam, HitTest, OpenActions }
    private static readonly long[] Calls = new long[5];
    private static readonly long[] Ticks = new long[5];
    private static bool _enabled;
    private static long _descendantVisits;

    internal static void Begin()
    {
        Array.Clear(Calls);
        Array.Clear(Ticks);
        _descendantVisits = 0;
        _enabled = true;
    }

    internal static Snapshot End()
    {
        _enabled = false;
        return new(_descendantVisits, Enum.GetValues<Operation>().ToDictionary(operation => operation.ToString(),
            operation => new Measurement(Calls[(int)operation], Ticks[(int)operation] * 1000d / Stopwatch.Frequency)));
    }

    internal static void VisitDescendant() { if (_enabled) _descendantVisits++; }
    internal static Scope Measure(Operation operation) => new(operation, _enabled ? Stopwatch.GetTimestamp() : 0);
    internal sealed record Snapshot(long DescendantVisits, IReadOnlyDictionary<string, Measurement> Operations);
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
