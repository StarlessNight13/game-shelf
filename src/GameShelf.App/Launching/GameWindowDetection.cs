namespace GameShelf.App.Launching;

/// <summary>Identity snapshot of a fullscreen window: owning process plus rounded physical bounds.</summary>
public readonly record struct GameWindowFingerprint(uint ProcessId, int Left, int Top, int Width, int Height);

/// <summary>Filters the fullscreen windows that can end an Aurora launch effect.</summary>
public static class GameWindowDetection
{
    public static bool IsCandidate(bool fullscreen, bool toolWindow, bool ownProcess, string? className) =>
        fullscreen && !toolWindow && !ownProcess
        && className is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "#32769" or "GameShelfAurora");

    /// <summary>
    /// True when a candidate is not the exact baseline window. A reused HWND whose baseline
    /// owner closed still counts as new when the process or the rounded bounds differ.
    /// </summary>
    public static bool IsNewFromBaseline(GameWindowFingerprint? baseline, GameWindowFingerprint candidate) =>
        baseline is null || baseline.Value != candidate;
}
