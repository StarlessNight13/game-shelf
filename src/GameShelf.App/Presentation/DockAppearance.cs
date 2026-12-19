using System.Windows;
using System.Windows.Media;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation;

/// <summary>
/// Immutable description of the Dock tray background material. Appearance only;
/// it never supplies launch or discovery information. Defaults mirror
/// <see cref="UserSettings"/> so an unset view matches fresh preferences.
/// </summary>
public readonly record struct DockBackgroundSpec(
    DockBackgroundKind Kind,
    string CustomColor,
    double CustomOpacity,
    string CustomTintColor,
    double CustomTintOpacity,
    double CustomLuminosity)
{
    /// <summary>Same defaults as <see cref="UserSettings"/>: Mica over the default custom tint.</summary>
    public static DockBackgroundSpec Default =>
        new(DockBackgroundKind.Mica, "#101214", 0.72, "#101214", 0.72, 0.5);

    /// <summary>Projects persisted dock background preferences into a render-time spec.</summary>
    public static DockBackgroundSpec From(UserSettings settings) => settings is null
        ? Default
        : new DockBackgroundSpec(
            settings.DockBackground,
            settings.DockBackgroundCustomColor,
            settings.DockBackgroundCustomOpacity,
            settings.DockBackgroundCustomTintColor,
            settings.DockBackgroundCustomTintOpacity,
            settings.DockBackgroundCustomLuminosity);
}

/// <summary>
/// Dark obsidian palette for the Dock plus frozen fallback brushes for every
/// <see cref="DockBackgroundKind"/>. The Dock is hosted as an Explorer-child
/// layered transparent window where native Mica/Acrylic, host-backdrop and
/// WCA blur-behind cannot be applied, and no Windows App SDK is referenced.
/// Mica/Acrylic options therefore resolve to distinguishable tinted solid
/// fallback materials here; they do not sample or blur the live wallpaper.
/// </summary>
public static class DockAppearance
{
    internal static readonly Color Base = Color.FromRgb(0x09, 0x0A, 0x0B);
    internal static readonly Color Elevated = Color.FromRgb(0x10, 0x12, 0x14);
    internal static readonly Color Muted = Color.FromRgb(0x1C, 0x1F, 0x22);
    internal static readonly Color Border = Color.FromRgb(0x25, 0x29, 0x2D);
    internal static readonly Color Primary = Color.FromRgb(0xE1, 0x14, 0x21);
    internal static readonly Color Brand = Color.FromRgb(0x6D, 0x00, 0x15);
    internal static readonly Color Accent = Color.FromRgb(0x47, 0x12, 0x16);
    internal static readonly Color Foreground = Color.FromRgb(0xFA, 0xFA, 0xFA);

    private const double DefaultCustomOpacity = 0.72;
    private const double DefaultCustomLuminosity = 0.5;

    // Built-in fallback materials, frozen once. Mica keeps the former
    // translucent obsidian tint; Mica Alt is more opaque and bluer; Acrylic
    // is lighter and more transparent, Acrylic Thin lighter still.
    private static readonly Brush SolidTray = FrozenSolid(Color.FromArgb(0xFF, 0x10, 0x12, 0x14));
    private static readonly Brush MicaTray = FrozenSolid(Color.FromArgb(0xB8, 0x09, 0x0A, 0x0B));
    private static readonly Brush MicaAltTray = FrozenSolid(Color.FromArgb(0xE6, 0x16, 0x1E, 0x26));
    private static readonly Brush AcrylicTray = FrozenSolid(Color.FromArgb(0x99, 0x2E, 0x3A, 0x44));
    private static readonly Brush AcrylicThinTray = FrozenSolid(Color.FromArgb(0x66, 0x4A, 0x57, 0x61));
    private static readonly Brush TrayBorder = FrozenSolid(Border);

    // Small bounded caches for custom materials. The resolved cache is keyed
    // by the raw spec values (checked before any hex parsing, so repeated
    // slider-scrubbing/swatch-rendering calls do not reparse strings on a
    // hit); the ARGB cache deduplicates distinct inputs that resolve to the
    // same color. Both reuse one frozen brush instead of allocating.
    private static readonly object CacheLock = new();
    private static readonly Dictionary<uint, Brush> CustomCache = new();
    private static readonly Dictionary<ResolvedCacheKey, Brush> ResolvedCache = new();
    private const int MaxCachedBrushes = 128;

    // Raw-input cache key. Doubles are keyed by bit pattern so NaN payloads
    // used by malformed-input fallback hash/equal deterministically; -0 and
    // +0 (and non-canonical NaNs) simply miss and resolve to the same color.
    private readonly struct ResolvedCacheKey : IEquatable<ResolvedCacheKey>
    {
        private readonly DockBackgroundKind _kind;
        private readonly string? _customColor;
        private readonly string? _customTintColor;
        private readonly long _customOpacityBits;
        private readonly long _customTintOpacityBits;
        private readonly long _customLuminosityBits;
        private readonly bool _highContrast;

        internal ResolvedCacheKey(DockBackgroundSpec spec, bool highContrast)
        {
            _kind = spec.Kind;
            _customColor = spec.CustomColor;
            _customTintColor = spec.CustomTintColor;
            _customOpacityBits = BitConverter.DoubleToInt64Bits(spec.CustomOpacity);
            _customTintOpacityBits = BitConverter.DoubleToInt64Bits(spec.CustomTintOpacity);
            _customLuminosityBits = BitConverter.DoubleToInt64Bits(spec.CustomLuminosity);
            _highContrast = highContrast;
        }

        public bool Equals(ResolvedCacheKey other) =>
            _kind == other._kind
            && string.Equals(_customColor, other._customColor, StringComparison.Ordinal)
            && string.Equals(_customTintColor, other._customTintColor, StringComparison.Ordinal)
            && _customOpacityBits == other._customOpacityBits
            && _customTintOpacityBits == other._customTintOpacityBits
            && _customLuminosityBits == other._customLuminosityBits
            && _highContrast == other._highContrast;

        public override bool Equals(object? obj) => obj is ResolvedCacheKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            _kind, _customColor, _customTintColor,
            _customOpacityBits, _customTintOpacityBits, _customLuminosityBits, _highContrast);
    }

    /// <summary>
    /// Resolves a background spec to a frozen brush. Never throws for malformed
    /// colors or out-of-range/non-finite values: values are clamped or fall
    /// back to the default tray color/opacity (persistence validation in Core
    /// remains responsible for rejecting bad saved values). High contrast
    /// always wins and returns the system window brush.
    /// </summary>
    public static Brush ResolveBackground(DockBackgroundSpec spec, bool highContrast = false)
    {
        if (highContrast) return SystemColors.WindowBrush;

        return spec.Kind switch
        {
            DockBackgroundKind.Transparent => Brushes.Transparent,
            DockBackgroundKind.Solid => SolidTray,
            DockBackgroundKind.MicaAlt => MicaAltTray,
            DockBackgroundKind.Acrylic => AcrylicTray,
            DockBackgroundKind.AcrylicThin => AcrylicThinTray,
            DockBackgroundKind.CustomColor => ResolveCustom(spec, () =>
                CustomColorBrush(spec.CustomColor, spec.CustomOpacity)),
            DockBackgroundKind.CustomAcrylic => ResolveCustom(spec, () =>
                CustomAcrylicBrush(spec.CustomTintColor, spec.CustomTintOpacity, spec.CustomLuminosity)),
            // Mica and any undefined kind cast into storage fall back to Mica.
            _ => MicaTray
        };
    }

    internal static Brush TrayBorderBrush() => TrayBorder;

    // Cache lookup keyed by the raw spec happens before the factory parses
    // any hex text; only a miss runs the parse/resolve work. The factory
    // result is frozen (via CachedBrush) before it is stored.
    private static Brush ResolveCustom(DockBackgroundSpec spec, Func<Brush> factory)
    {
        var key = new ResolvedCacheKey(spec, highContrast: false);
        lock (CacheLock)
        {
            if (ResolvedCache.TryGetValue(key, out var cached)) return cached;
        }

        var brush = factory();
        lock (CacheLock)
        {
            if (ResolvedCache.TryGetValue(key, out var raced)) return raced;
            if (ResolvedCache.Count >= MaxCachedBrushes) ResolvedCache.Clear();
            ResolvedCache[key] = brush;
            return brush;
        }
    }

    private static Brush CustomColorBrush(string? colorText, double opacity)
    {
        var color = TryParseHex(colorText) ?? Elevated;
        var alpha = EffectiveAlpha(color.A, SafeOpacity(opacity, DefaultCustomOpacity));
        return CachedBrush(WithAlpha(color, alpha));
    }

    private static Brush CustomAcrylicBrush(string? tintText, double tintOpacity, double luminosity)
    {
        var tint = TryParseHex(tintText) ?? Elevated;
        var alpha = EffectiveAlpha(tint.A, SafeOpacity(tintOpacity, DefaultCustomOpacity));
        var adjusted = AdjustLuminosity(tint, SafeFraction(luminosity, DefaultCustomLuminosity));
        return CachedBrush(WithAlpha(adjusted, alpha));
    }

    private static Brush CachedBrush(Color color)
    {
        var key = (uint)color.A << 24 | (uint)color.R << 16 | (uint)color.G << 8 | color.B;
        lock (CacheLock)
        {
            if (CustomCache.TryGetValue(key, out var cached)) return cached;
            if (CustomCache.Count >= MaxCachedBrushes) CustomCache.Clear();
            var brush = FrozenSolid(color);
            CustomCache[key] = brush;
            return brush;
        }
    }

    /// <summary>Accepts #RRGGBB or #AARRGGBB; anything else is treated as missing.</summary>
    private static Color? TryParseHex(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = text.Trim();
        if (value.Length is not (7 or 9) || value[0] != '#') return null;
        var digits = value.AsSpan(1);
        if (digits.IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0) return null;
        try
        {
            return (Color?)ColorConverter.ConvertFromString(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static double SafeOpacity(double value, double fallback) =>
        SafeFraction(value, fallback);

    private static double SafeFraction(double value, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : fallback;

    private static byte EffectiveAlpha(byte parsedAlpha, double opacity) =>
        (byte)Math.Round(parsedAlpha * opacity);

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    /// <summary>
    /// Reflects luminosity 0–1 in the fallback tint: 0.5 keeps the tint,
    /// lower values darken it by up to 45% (at 0 the channel factor floors
    /// at 0.55, so it does not reach black), higher values lighten it
    /// toward white (by up to 55% of the remaining distance at 1).
    /// </summary>
    private static Color AdjustLuminosity(Color color, double luminosity)
    {
        if (luminosity <= 0.5)
        {
            var factor = 0.55 + luminosity * 0.9;
            return Color.FromRgb(Scale(color.R, factor), Scale(color.G, factor), Scale(color.B, factor));
        }

        var mix = (luminosity - 0.5) * 2 * 0.55;
        return Color.FromRgb(
            Lighten(color.R, mix), Lighten(color.G, mix), Lighten(color.B, mix));

        static byte Scale(byte channel, double factor) =>
            (byte)Math.Clamp(Math.Round(channel * factor), 0, 255);

        static byte Lighten(byte channel, double mix) =>
            (byte)Math.Round(channel + (255 - channel) * mix);
    }

    private static SolidColorBrush FrozenSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
