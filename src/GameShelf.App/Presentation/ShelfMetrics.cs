namespace GameShelf.App.Presentation;

/// <summary>Source-video pixel estimates, interpreted as DIPs at 100% scaling.</summary>
public static class ShelfMetrics
{
    public const double SpineWidth = 50;
    public const double CoverWidth = 294;
    public const double CaseHeight = 430;
    public const double CoverHeight = 442;
    public const double CoverLift = 8;
    public const double Gap = 2;
    public const double ViewHeight = 478;
    public static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(240);
}
