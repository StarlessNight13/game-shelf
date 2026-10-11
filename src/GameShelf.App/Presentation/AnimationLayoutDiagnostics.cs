#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
using System.Diagnostics;

namespace GameShelf.App.Presentation;

internal static class AnimationLayoutDiagnostics
{
    private static bool _enabled;
    private static long _caseGeometryUpdates;
    private static long _menuGeometryUpdates;
    private static long _caseMeasureCalls;
    private static long _caseMeasureTicks;
    private static long _caseArrangeCalls;
    private static long _caseArrangeTicks;
    private static long _menuMeasureCalls;
    private static long _menuMeasureTicks;
    private static long _menuArrangeCalls;
    private static long _menuArrangeTicks;
    private static long _shelfRowMeasureCalls;
    private static long _shelfRowMeasureTicks;
    private static long _shelfRowArrangeCalls;
    private static long _shelfRowArrangeTicks;
    private static long _caseItemsMeasureCalls;
    private static long _caseItemsMeasureTicks;
    private static long _caseItemsArrangeCalls;
    private static long _caseItemsArrangeTicks;

    public static void Begin()
    {
        _enabled = false;
        _caseGeometryUpdates = 0;
        _menuGeometryUpdates = 0;
        _caseMeasureCalls = 0;
        _caseMeasureTicks = 0;
        _caseArrangeCalls = 0;
        _caseArrangeTicks = 0;
        _menuMeasureCalls = 0;
        _menuMeasureTicks = 0;
        _menuArrangeCalls = 0;
        _menuArrangeTicks = 0;
        _shelfRowMeasureCalls = 0;
        _shelfRowMeasureTicks = 0;
        _shelfRowArrangeCalls = 0;
        _shelfRowArrangeTicks = 0;
        _caseItemsMeasureCalls = 0;
        _caseItemsMeasureTicks = 0;
        _caseItemsArrangeCalls = 0;
        _caseItemsArrangeTicks = 0;
        _enabled = true;
    }

    public static AnimationLayoutMeasurement End()
    {
        _enabled = false;
        return new(
            _caseGeometryUpdates,
            _menuGeometryUpdates,
            _caseMeasureCalls,
            ToMilliseconds(_caseMeasureTicks),
            _caseArrangeCalls,
            ToMilliseconds(_caseArrangeTicks),
            _menuMeasureCalls,
            ToMilliseconds(_menuMeasureTicks),
            _menuArrangeCalls,
            ToMilliseconds(_menuArrangeTicks),
            _shelfRowMeasureCalls,
            ToMilliseconds(_shelfRowMeasureTicks),
            _shelfRowArrangeCalls,
            ToMilliseconds(_shelfRowArrangeTicks),
            _caseItemsMeasureCalls,
            ToMilliseconds(_caseItemsMeasureTicks),
            _caseItemsArrangeCalls,
            ToMilliseconds(_caseItemsArrangeTicks));
    }

    public static long BeginOperation() => _enabled ? Stopwatch.GetTimestamp() : 0;

    public static void RecordCaseGeometryUpdate()
    {
        if (_enabled) _caseGeometryUpdates++;
    }

    public static void RecordMenuGeometryUpdate()
    {
        if (_enabled) _menuGeometryUpdates++;
    }

    public static void RecordPanelMeasure(string role, long startedAt)
    {
        if (startedAt == 0) return;
        if (role == "ShelfRow") Record(ref _shelfRowMeasureCalls, ref _shelfRowMeasureTicks, startedAt);
        else if (role == "CaseItems") Record(ref _caseItemsMeasureCalls, ref _caseItemsMeasureTicks, startedAt);
    }

    public static void RecordPanelArrange(string role, long startedAt)
    {
        if (startedAt == 0) return;
        if (role == "ShelfRow") Record(ref _shelfRowArrangeCalls, ref _shelfRowArrangeTicks, startedAt);
        else if (role == "CaseItems") Record(ref _caseItemsArrangeCalls, ref _caseItemsArrangeTicks, startedAt);
    }

    public static void RecordCaseMeasure(long startedAt) => Record(ref _caseMeasureCalls, ref _caseMeasureTicks, startedAt);
    public static void RecordCaseArrange(long startedAt) => Record(ref _caseArrangeCalls, ref _caseArrangeTicks, startedAt);
    public static void RecordMenuMeasure(long startedAt) => Record(ref _menuMeasureCalls, ref _menuMeasureTicks, startedAt);
    public static void RecordMenuArrange(long startedAt) => Record(ref _menuArrangeCalls, ref _menuArrangeTicks, startedAt);

    private static void Record(ref long calls, ref long ticks, long startedAt)
    {
        if (startedAt == 0) return;
        calls++;
        ticks += Stopwatch.GetTimestamp() - startedAt;
    }

    private static double ToMilliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}

internal sealed record AnimationLayoutMeasurement(
    long CaseGeometryUpdates,
    long MenuGeometryUpdates,
    long CaseMeasureCalls,
    double CaseMeasureMilliseconds,
    long CaseArrangeCalls,
    double CaseArrangeMilliseconds,
    long MenuMeasureCalls,
    double MenuMeasureMilliseconds,
    long MenuArrangeCalls,
    double MenuArrangeMilliseconds,
    long ShelfRowMeasureCalls,
    double ShelfRowMeasureMilliseconds,
    long ShelfRowArrangeCalls,
    double ShelfRowArrangeMilliseconds,
    long CaseItemsMeasureCalls,
    double CaseItemsMeasureMilliseconds,
    long CaseItemsArrangeCalls,
    double CaseItemsArrangeMilliseconds);
#endif
