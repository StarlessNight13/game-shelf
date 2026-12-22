namespace GameShelf.App.Artwork;

/// <summary>
/// Device-pixel boxes that decoded artwork has to fill (not fit inside), for the cover and for the Shelf
/// spine at crop zoom 1. A decode never upscales and never exceeds the 660×930 fit box, so the default
/// value (<see cref="Full"/>) is the full-size decode.
/// </summary>
public readonly record struct ArtworkDecodeTarget
{
    public const int MaximumWidth = 660;
    public const int MaximumHeight = 930;
    private readonly bool _reduced;
    private readonly int _coverWidth, _coverHeight, _spineWidth, _spineHeight;

    /// <param name="spineWidth">Zero when spines are not drawn (Dock).</param>
    public ArtworkDecodeTarget(int coverWidth, int coverHeight, int spineWidth = 0, int spineHeight = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(coverWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(coverHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(spineWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(spineHeight);
        coverWidth = Math.Min(coverWidth, MaximumWidth);
        coverHeight = Math.Min(coverHeight, MaximumHeight);
        spineWidth = Math.Min(spineWidth, MaximumWidth);
        spineHeight = spineWidth == 0 ? 0 : Math.Min(spineHeight, MaximumHeight);
        // One canonical value for the full decode, so equality means "no reload needed".
        if (coverWidth == MaximumWidth && coverHeight == MaximumHeight
            && spineWidth == MaximumWidth && spineHeight == MaximumHeight) return;
        _reduced = true;
        _coverWidth = coverWidth; _coverHeight = coverHeight;
        _spineWidth = spineWidth; _spineHeight = spineHeight;
    }

    public static ArtworkDecodeTarget Full => default;
    public int CoverWidth => _reduced ? _coverWidth : MaximumWidth;
    public int CoverHeight => _reduced ? _coverHeight : MaximumHeight;
    public int SpineWidth => _reduced ? _spineWidth : MaximumWidth;
    public int SpineHeight => _reduced ? _spineHeight : MaximumHeight;

    /// <summary>True when any face could need more pixels than under <paramref name="other"/>.</summary>
    internal bool Exceeds(ArtworkDecodeTarget other) => CoverWidth > other.CoverWidth || CoverHeight > other.CoverHeight
        || SpineWidth > other.SpineWidth || SpineHeight > other.SpineHeight;

    /// <summary>Box for a cover image; <paramref name="derivedSpineZoom"/> is set when the spine is cropped from it.</summary>
    internal (int Width, int Height) CoverFill(double? derivedSpineZoom)
    {
        if (derivedSpineZoom is not { } zoom || SpineWidth == 0) return (CoverWidth, CoverHeight);
        var spine = SpineFill(zoom);
        return (Math.Max(CoverWidth, spine.Width), Math.Max(CoverHeight, spine.Height));
    }

    /// <summary>Box for a spine that has its own image. Zoomed crops show fewer source pixels, so they need more.</summary>
    internal (int Width, int Height) SpineFill(double zoom) => SpineWidth == 0 ? (CoverWidth, CoverHeight)
        : (Math.Min(MaximumWidth, (int)Math.Ceiling(SpineWidth * zoom)), Math.Min(MaximumHeight, (int)Math.Ceiling(SpineHeight * zoom)));
}
