using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameShelf.App.Details;

/// <summary>The still pictures of one light. They are frozen and may be drawn on any thread.</summary>
internal sealed record SpotlightPictures(BitmapSource Shade, BitmapSource Glow, BitmapSource Beam, BitmapSource EvenRays, BitmapSource OddRays)
{
    /// <param name="layout">Already following the game's outline; see <see cref="SpotlightLayout.Along"/>.</param>
    internal static SpotlightPictures Draw(SpotlightLayout layout, Color color)
    {
        var tint = SpotlightLight.Muted(color);
        return new(SpotlightLight.Shade(layout), SpotlightLight.Glow(layout, tint), SpotlightLight.Beam(layout, tint),
            SpotlightLight.RaySet(layout, tint, 0), SpotlightLight.RaySet(layout, tint, 1));
    }
}

/// <summary>
/// The still parts of the light, computed as small bitmaps that WPF scales up. That gives soft edges without
/// blur effects, which would be redone for every frame of a transparent window.
/// </summary>
internal static class SpotlightLight
{
    /// <summary>Warm gold, for games without usable artwork.</summary>
    internal static readonly Color Fallback = Color.FromRgb(255, 206, 120);
    private const double Step = 3; // DIPs per bitmap pixel.
    private const double Darkness = 0.42;
    /// <summary>Behind the details, which have no card of their own to stand on.</summary>
    private const double TextDarkness = 0.58;

    // Position and width across the beam (-1 to 1), and strength. Uneven on purpose, like real light shafts.
    private static readonly (double At, double Width, double Strength)[] Rays =
    [
        (-0.90, 0.07, 0.75), (-0.66, 0.05, 0.45), (-0.47, 0.10, 0.85), (-0.20, 0.06, 0.55), (-0.03, 0.09, 0.95),
        (0.19, 0.05, 0.50), (0.40, 0.10, 0.80), (0.64, 0.06, 0.55), (0.88, 0.08, 0.80)
    ];

    /// <summary>
    /// The color that gives a cover its character: the hue that covers the most of it, with a preference for cool ones, not the most common shade.
    /// On dark covers that would be a near-black, whose hue means nothing. Null when the artwork cannot be read.
    /// </summary>
    internal static Color? Sample(ImageSource? artwork)
    {
        const int side = 32, hues = 24;
        if (artwork is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } bitmap) return null;
        byte[] pixels;
        try
        {
            if (bitmap.IsDownloading) return null;
            var scale = Math.Min(1, side / (double)Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
            var small = new FormatConvertedBitmap(new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
            pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
            small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        }
        catch (Exception exception) when (exception is NotSupportedException or ArgumentException or InvalidOperationException or OverflowException or COMException)
        {
            return null;
        }
        // Per hue: sums over the pixels that have one. Dark shades and cream lettering hardly count, and strong color counts
        // only up to a limit, so that a small bright patch does not win. The last entry takes every pixel alike.
        var sums = new (double Weight, double R, double G, double B)[hues + 1];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var chroma = max - Math.Min(r, Math.Min(g, b));
            Add(hues, 1);
            if (chroma <= 16) continue;
            var hue = max == r ? (g - b) / chroma + 6 : max == g ? (b - r) / chroma + 2 : (r - g) / chroma + 4;
            Add((int)(hue / 6 * hues) % hues, Math.Min(chroma - 16, 24) * chroma / max);

            void Add(int at, double weight)
            {
                ref var sum = ref sums[at];
                sum = (sum.Weight + weight, sum.R + r * weight, sum.G + g * weight, sum.B + b * weight);
            }
        }
        var all = sums[hues];
        if (all.Weight == 0) return null;
        // Neighboring hues count together, so that one color split between two is not beaten by a lesser one.
        // A green to violet area is preferred to a larger warm one: spread over a wide beam, orange and tan look like haze.
        var best = Enumerable.Range(0, hues).Select(at => (Cool: at is >= 8 and <= 18, Sum: Sum(sums[(at + hues - 1) % hues], Sum(sums[at], sums[(at + 1) % hues]))))
            .MaxBy(item => item.Sum.Weight * (item.Cool ? 6 : 1)).Sum;
        var chosen = best.Weight / all.Weight < 0.25 ? all : best; // Practically gray.
        return Color.FromRgb((byte)(chosen.R / chosen.Weight), (byte)(chosen.G / chosen.Weight), (byte)(chosen.B / chosen.Weight));

        static (double Weight, double R, double G, double B) Sum((double Weight, double R, double G, double B) a, (double Weight, double R, double G, double B) b) =>
            (a.Weight + b.Weight, a.R + b.R, a.G + b.G, a.B + b.B);
    }

    /// <summary>The same hue as a surface tint, for wide areas that would look like fog in the full color.</summary>
    internal static Color Muted(Color light) => Color.FromRgb((byte)(light.R * 0.68), (byte)(light.G * 0.68), (byte)(light.B * 0.68));

    /// <summary>A cover color made bright enough to be light: full brightness, moderate saturation. Grayish covers give a pale slate.</summary>
    internal static Color FromCover(Color? cover)
    {
        if (cover is not { } color) return Fallback;
        double max = Math.Max(color.R, Math.Max(color.G, color.B)), min = Math.Min(color.R, Math.Min(color.G, color.B));
        if (max < 12) return Fallback; // Black has no hue.
        var saturation = (max - min) / max;
        var keep = saturation > 0.55 ? 0.55 / saturation : 1;
        var gray = Math.Clamp((0.3 - saturation) / 0.15, 0, 1);
        byte Channel(byte value, double slate) => (byte)Math.Round(255 * (1 - (1 - value / max) * keep) * (1 - gray) + slate * gray);
        return Color.FromRgb(Channel(color.R, 190), Channel(color.G, 220), Channel(color.B, 245));
    }

    /// <summary>Darkens the beam's surroundings so it also reads on a bright wallpaper; the game itself stays clear.</summary>
    internal static BitmapSource Shade(SpotlightLayout layout) => Draw(layout, Colors.Black, (x, y) =>
    {
        var cover = layout.Cover;
        var half = HalfWidth(layout, y);
        var dx = Math.Max(0, Math.Abs(x - Center(layout)) - half);
        var dy = y < layout.BeamTop ? layout.BeamTop - y : Math.Max(0, y - cover.Bottom);
        // It ends with the beam, rather than as a dark block above it.
        var fade = 1 - Smooth((Height(layout, y) - 0.35) / 0.65);
        var shade = Darkness * fade * (1 - Smooth(Math.Sqrt(dx * dx + dy * dy) / SpotlightLayout.ShadeReach));
        var text = TextDarkness * Behind(layout, x, y);
        // The game itself stays clear, unless the details had to overlap it.
        return (layout.Details.Bottom > cover.Top ? Math.Max(shade * Smooth(Outside(layout, x, y) / 4), text)
            : Math.Max(shade, text) * Smooth(Outside(layout, x, y) / 4), 0);
    });

    /// <summary>The even part of the beam, which starts along the game's whole top edge and widens upward.</summary>
    internal static BitmapSource Beam(SpotlightLayout layout, Color color) =>
        Draw(layout, color, (x, y) => (0.26 * Envelope(layout, x, y, out _) * (1 - 0.35 * Behind(layout, x, y)), 0));

    /// <summary>Every second ray, so that two sets can shimmer against each other.</summary>
    internal static BitmapSource RaySet(SpotlightLayout layout, Color color, int set) => Draw(layout, color, (x, y) =>
    {
        var envelope = Envelope(layout, x, y, out var across);
        if (envelope <= 0) return (0, 0);
        var sum = 0.0;
        for (var i = set; i < Rays.Length; i += 2)
        {
            var offset = (across - Rays[i].At) / Rays[i].Width;
            sum += Rays[i].Strength * Math.Exp(-offset * offset);
        }
        return (Math.Min(0.35, 0.35 * sum * envelope) * (1 - 0.35 * Behind(layout, x, y)), 0);
    });

    /// <summary>The whole game glowing: around its outline, a little over its face, with a tight bloom where the beam leaves it.</summary>
    internal static BitmapSource Glow(SpotlightLayout layout, Color color)
    {
        // Where the details had to overlap the game, a bright line behind their text would be hard to read.
        var hot = layout.Details.Bottom > layout.Cover.Top ? 0.15 : 0.45;
        return Draw(layout, color, (x, y) =>
        {
            var cover = layout.Cover;
            var top = layout.TopAt(x);
            var outside = Outside(layout, x, y);
            double glow;
            if (outside > 0)
                // Hardly any above the edge, where it would lie as haze over the beam and the details.
                glow = (0.62 * Math.Exp(-outside / 9) + 0.34 * Math.Exp(-outside / 34)) * (1 - 0.8 * Smooth((top - y) / 8));
            else
            {
                var inside = Math.Min(Math.Min(x - cover.Left, cover.Right - x), Math.Min(y - top, cover.Bottom - y));
                glow = 0.13 + 0.22 * Math.Exp(-inside / 12);
            }
            var side = Math.Max(0, Math.Abs(x - Center(layout)) - cover.Width / 2 + 4);
            var edge = hot * Math.Exp(-Math.Abs(y - top) / 2.5) * Math.Exp(-side * side / 60);
            return (Math.Min(1, glow + edge), 0.4 * edge);
        });
    }

    private static double Center(SpotlightLayout layout) => layout.Cover.Left + layout.Cover.Width / 2;
    /// <summary>0 at the game's top edge and below, 1 at the top of the beam.</summary>
    private static double Height(SpotlightLayout layout, double y) =>
        Math.Clamp((layout.Cover.Top - y) / Math.Max(1, layout.Cover.Top - layout.BeamTop), 0, 1);
    /// <summary>Straight sides, from the lowest corners of the game's upper edge to the top of the beam.</summary>
    internal static double HalfWidth(SpotlightLayout layout, double y)
    {
        var foot = layout.Cover.Top + layout.Edge.DefaultIfEmpty().Max();
        var share = Math.Clamp((foot - y) / Math.Max(1, foot - layout.BeamTop), 0, 1);
        return layout.Cover.Width / 2 + (layout.BeamHalfWidth - layout.Cover.Width / 2) * share;
    }

    private static double Envelope(SpotlightLayout layout, double x, double y, out double across)
    {
        across = 0;
        if (y > layout.TopAt(x) + Step || y < layout.BeamTop) return 0;
        var height = Height(layout, y);
        across = (x - Center(layout)) / HalfWidth(layout, y);
        var soft = 0.08 + 0.3 * height;
        var fade = 1 - height;
        return Smooth((1 - Math.Abs(across)) / soft) * (0.35 * fade * fade + 0.65 * fade);
    }

    private static double Outside(SpotlightLayout layout, double x, double y)
    {
        var cover = layout.Cover;
        var dx = Math.Max(0, Math.Max(cover.Left - x, x - cover.Right));
        var dy = Math.Max(0, Math.Max(layout.TopAt(x) - y, y - cover.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 1 in the middle of the details, falling off over their whole size. Round and wide, so that it reads as part
    /// of the light's surroundings and never as a card.
    /// </summary>
    private static double Behind(SpotlightLayout layout, double x, double y)
    {
        var area = layout.Details;
        var dx = Math.Abs(x - area.Left - area.Width / 2) / (area.Width / 2);
        var dy = Math.Abs(y - area.Top - area.Height / 2) / (area.Height / 2);
        return 1 - Smooth((Math.Pow(Math.Pow(dx, 2.6) + Math.Pow(dy, 2.6), 1 / 2.6) - 0.45) / 1.05);
    }

    private static double Smooth(double value)
    {
        value = Math.Clamp(value, 0, 1);
        return value * value * (3 - 2 * value);
    }

    /// <param name="light">Opacity and share of white at a point in DIPs.</param>
    private static BitmapSource Draw(SpotlightLayout layout, Color color, Func<double, double, (double Alpha, double White)> light)
    {
        var width = Math.Max(1, (int)Math.Ceiling(layout.Size.Width / Step));
        var height = Math.Max(1, (int)Math.Ceiling(layout.Size.Height / Step));
        var (stepX, stepY) = (layout.Size.Width / width, layout.Size.Height / height);
        var pixels = new byte[width * height * 4];
        Parallel.For(0, height, row =>
        {
            var i = row * width * 4;
            for (var column = 0; column < width; column++, i += 4)
            {
                var (alpha, white) = light((column + 0.5) * stepX, (row + 0.5) * stepY);
                if (alpha <= 0.002) continue;
                byte Channel(byte value) => (byte)Math.Round(alpha * (value + (255 - value) * white));
                pixels[i] = Channel(color.B);
                pixels[i + 1] = Channel(color.G);
                pixels[i + 2] = Channel(color.R);
                pixels[i + 3] = (byte)Math.Round(alpha * 255);
            }
        });
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
