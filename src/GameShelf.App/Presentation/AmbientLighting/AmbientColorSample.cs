using System.Windows.Media;

namespace GameShelf.App.Presentation.AmbientLighting;

/// <summary>
/// Result of dominant-color sampling for one already-local artwork bitmap.
/// <see cref="None"/> is the neutral no-glow fallback for missing, demo,
/// placeholder, downloading or unsupported artwork.
/// </summary>
public readonly record struct AmbientColorSample(bool HasColor, Color Color)
{
    /// <summary>Neutral no-glow fallback.</summary>
    public static AmbientColorSample None => default;

    /// <summary>Creates an opaque RGB sample; fully transparent colors become <see cref="None"/>.</summary>
    public static AmbientColorSample FromColor(Color color) => color.A == 0
        ? None
        : new AmbientColorSample(true, Color.FromRgb(color.R, color.G, color.B));
}
