namespace GameShelf.App.Presentation;

/// <summary>Reference proportions in DIPs, with fixed-height expansion per the user's preference.</summary>
public static class ShelfMetrics
{
    public const double SpineWidth = 50;
    public const double CoverWidth = 294;
    public const double CaseHeight = 430;
    public const double Gap = 2;
    public const double RowHeight = 450;
    public const double ViewHeight = RowHeight + 28;
    public static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(240);
}
