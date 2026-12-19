namespace GameShelf.App.Presentation;

/// <summary>
/// Initial Dock dimensions in device-independent pixels. These are tuning values for
/// visual review, not a claim of matching the reference on a real desktop. Pure data so
/// geometry and motion can be checked without a window.
/// </summary>
public sealed record DockMetrics
{
    public const double ReferenceBaseSize = 40;
    public const double ReferenceGap = 12;
    public const double ReferenceInfluence = 110;
    public const double ReferenceNudge = 40;
    public const double PeakMagnification = 2.25;

    public static DockMetrics Default { get; } = new();

    /// <summary>Resting square icon size.</summary>
    public double BaseSize { get; init; } = ReferenceBaseSize;

    /// <summary>Resting space between neighbouring icons.</summary>
    public double Gap { get; init; } = ReferenceGap;

    /// <summary>Pointer distance over which an icon grows and is pushed outward.</summary>
    public double Influence { get; init; } = ReferenceInfluence;

    /// <summary>Maximum outward displacement of a neighbour at half influence.</summary>
    public double Nudge { get; init; } = ReferenceNudge;

    /// <summary>Peak scale directly under the pointer.</summary>
    public double MaximumScale { get; init; } = PeakMagnification;

    /// <summary>Distance between adjacent stable icon centers.</summary>
    public double Pitch => BaseSize + Gap;

    /// <summary>Scales spacing, influence and nudge with the configured icon size; the peak stays 2.25×.</summary>
    public static DockMetrics ForIconSize(double iconSize)
    {
        if (!double.IsFinite(iconSize) || iconSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(iconSize), iconSize, "Dock icon size must be a finite positive value.");
        var ratio = iconSize / ReferenceBaseSize;
        var metrics = new DockMetrics
        {
            BaseSize = iconSize,
            Gap = ReferenceGap * ratio,
            Influence = ReferenceInfluence * ratio,
            Nudge = ReferenceNudge * ratio
        };
        metrics.Validate();
        return metrics;
    }

    public void Validate()
    {
        if (!double.IsFinite(BaseSize) || BaseSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(BaseSize), BaseSize, "Dock base size must be finite and positive.");
        if (!double.IsFinite(Gap) || Gap < 0)
            throw new ArgumentOutOfRangeException(nameof(Gap), Gap, "Dock gap must be finite and non-negative.");
        if (!double.IsFinite(Influence) || Influence <= 0)
            throw new ArgumentOutOfRangeException(nameof(Influence), Influence, "Dock influence must be finite and positive.");
        if (!double.IsFinite(Nudge) || Nudge < 0)
            throw new ArgumentOutOfRangeException(nameof(Nudge), Nudge, "Dock nudge must be finite and non-negative.");
        if (!double.IsFinite(MaximumScale) || MaximumScale < 1)
            throw new ArgumentOutOfRangeException(nameof(MaximumScale), MaximumScale, "Dock maximum scale must be finite and at least 1.");
        if (!double.IsFinite(BaseSize + Gap))
            throw new ArgumentOutOfRangeException(nameof(Gap), Gap, "Dock pitch must be finite.");
        if (!double.IsFinite(BaseSize * MaximumScale))
            throw new ArgumentOutOfRangeException(nameof(MaximumScale), MaximumScale, "Dock maximum face size must be finite.");
    }
}
