#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
namespace GameShelf.App.Artwork;

/// <summary>Opt-in workload counters; ordinary builds contain no instrumentation.</summary>
internal static class ArtworkRefreshDiagnostics
{
    internal static long Loads, SelectionReads, BlobReads, Decodes, Presentations, ShelfResets;
    internal static void Reset()
        => Loads = SelectionReads = BlobReads = Decodes = Presentations = ShelfResets = 0;
    internal static object Snapshot() => new
    {
        Loads, SelectionReads, BlobReads, Decodes, Presentations, ShelfResets
    };
}
#endif
