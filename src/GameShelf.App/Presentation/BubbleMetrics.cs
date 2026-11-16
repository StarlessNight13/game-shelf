namespace GameShelf.App.Presentation;

/// <summary>DIP constants for the Action Bubble layout so host and tests can reason about sizes.</summary>
public static class BubbleMetrics
{
    public const double ButtonDiameter = 48;
    public const double RingRadius = 52;
    public const double IconDiameter = 48;
    public const double LabelHeight = 24;
    public const double Inset = 8;
    public const double Gutter = 4;
    public const double MaximumViewport = 640;
    public const double MinimumRingRadius = 60;
    public static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(240);
    public static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(160);
    public const double CircleStartOffset = 0.85;
    public const double PopAmplitude = 0.35;
}