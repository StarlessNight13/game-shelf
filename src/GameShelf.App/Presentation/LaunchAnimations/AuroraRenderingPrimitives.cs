using System.Windows;
using System.Windows.Media;
using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>
/// Allocation-free value signature representing the active Aurora palette inputs so callers
/// rebuild frozen gradient brushes only when palette settings, accent or high contrast change.
/// </summary>
internal readonly record struct AuroraPaletteSignature(
    bool HighContrast,
    Color HighContrastColor,
    DockAuroraColorMode ColorMode,
    Color SystemAccent,
    string? CustomColor1Hex,
    string? CustomColor2Hex,
    string? CustomColor3Hex);

/// <summary>
/// Shared frozen-brush, lobe-geometry and palette resolution primitives reused by both
/// Aurora launch layers (<see cref="AuroraAmbientLayer"/>) and Dock visibility ambient layers.
/// </summary>
internal static class AuroraRenderingPrimitives
{
    public static AuroraPaletteSignature CaptureSignature(DockLaunchAnimationSpec spec, bool highContrast)
    {
        if (highContrast)
        {
            return new AuroraPaletteSignature(
                HighContrast: true,
                HighContrastColor: SystemColors.HighlightColor,
                ColorMode: DockAuroraColorMode.Rgb,
                SystemAccent: default,
                CustomColor1Hex: null,
                CustomColor2Hex: null,
                CustomColor3Hex: null);
        }

        var mode = spec.AuroraColorMode;
        var accent = mode == DockAuroraColorMode.SystemAccent
            ? SystemParameters.WindowGlassColor
            : default;
        var custom = mode == DockAuroraColorMode.CustomColors;
        return new AuroraPaletteSignature(
            HighContrast: false,
            HighContrastColor: default,
            ColorMode: mode,
            SystemAccent: accent,
            CustomColor1Hex: custom ? spec.AuroraCustomColor1Hex : null,
            CustomColor2Hex: custom ? spec.AuroraCustomColor2Hex : null,
            CustomColor3Hex: custom ? spec.AuroraCustomColor3Hex : null);
    }

    public static IReadOnlyList<DockLaunchRgba> ResolvePalette(
        DockLaunchAnimationSpec spec,
        bool highContrast,
        Color? highContrastColor = null,
        DockLaunchRgba? gameTint = null)
    {
        if (highContrast || highContrastColor is not null)
        {
            var hc = highContrastColor ?? SystemColors.HighlightColor;
            var rgba = new DockLaunchRgba(hc.A, hc.R, hc.G, hc.B);
            return [rgba, rgba];
        }

        var accentColor = SystemParameters.WindowGlassColor;
        var accent = accentColor.A == 0 && accentColor.R == 0 && accentColor.G == 0 && accentColor.B == 0
            ? (DockLaunchRgba?)null
            : new DockLaunchRgba(255, accentColor.R, accentColor.G, accentColor.B);
        var resolved = AuroraPaletteResolver.Resolve(spec, gameTint, accent);
        return resolved.Count > 0 ? resolved : AuroraPaletteResolver.RgbDefault;
    }

    public static RadialGradientBrush CreateFrozenLobeBrush(
        Color color,
        double baseAlpha,
        int index,
        AuroraGlowEdge edge = AuroraGlowEdge.Bottom,
        double radius = 0.62,
        double midStopAlphaFactor = 0.46,
        double alternateLobeAlphaFactor = 0.82)
    {
        // Slight per-lobe falloff variation keeps the horizon organic without saturation spikes.
        var alpha = (byte)Math.Clamp((int)Math.Round(255 * baseAlpha * (index % 2 == 0 ? 1.0 : alternateLobeAlphaFactor)), 0, 255);
        var mid = (byte)Math.Clamp((int)Math.Round(alpha * midStopAlphaFactor), 0, 255);
        var tail = (byte)Math.Clamp((int)Math.Round(alpha * 0.12), 0, 255);
        var centerY = edge == AuroraGlowEdge.Top ? 0.24 : 0.82;
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, centerY),
            GradientOrigin = new Point(0.5, centerY),
            RadiusX = radius,
            RadiusY = radius,
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(mid, color.R, color.G, color.B), 0.44),
                new GradientStop(Color.FromArgb(tail, color.R, color.G, color.B), 0.76),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    public const double VisibilityLobeCenterY = 0.78;
    public const double VisibilityLobeRadiusX = 0.48;
    public const double VisibilityLobeRadiusY = 0.74;

    /// <summary>
    /// Frozen radial-gradient lobe brush for bounded Dock visibility ambient rectangles.
    /// <see cref="VisibilityLobeRadiusX"/> (&lt; 0.50) and <see cref="VisibilityLobeRadiusY"/>
    /// (&lt; <see cref="VisibilityLobeCenterY"/>) guarantee alpha reaches exact zero strictly
    /// inside the left, right and top edges of each quad so overlapping lobes have zero seams.
    /// </summary>
    public static RadialGradientBrush CreateBoundedVisibilityLobeBrush(
        Color color,
        double baseAlpha,
        int index,
        double midStopAlphaFactor = 0.62,
        double alternateLobeAlphaFactor = 0.86)
    {
        var alpha = (byte)Math.Clamp((int)Math.Round(255 * baseAlpha * (index % 2 == 0 ? 1.0 : alternateLobeAlphaFactor)), 0, 255);
        var upper = (byte)Math.Clamp((int)Math.Round(alpha * midStopAlphaFactor), 0, 255);
        var mid = (byte)Math.Clamp((int)Math.Round(alpha * 0.26), 0, 255);
        var tail = (byte)Math.Clamp((int)Math.Round(alpha * 0.06), 0, 255);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, VisibilityLobeCenterY),
            GradientOrigin = new Point(0.5, VisibilityLobeCenterY),
            RadiusX = VisibilityLobeRadiusX,
            RadiusY = VisibilityLobeRadiusY,
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(alpha, color.R, color.G, color.B), 0.00),
                new GradientStop(Color.FromArgb(upper, color.R, color.G, color.B), 0.28),
                new GradientStop(Color.FromArgb(mid, color.R, color.G, color.B), 0.54),
                new GradientStop(Color.FromArgb(tail, color.R, color.G, color.B), 0.78),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.00)
            }
        };
        brush.Freeze();
        return brush;
    }

    public static (double Width, double Height, double Left, double Top) ComputeLobeRect(
        double fieldWidth,
        double fieldHeight,
        (double CenterXFraction, double WidthFraction, double HeightFraction, double DelayFraction) blob,
        AuroraGlowEdge edge = AuroraGlowEdge.Bottom,
        bool compactLiquid = false)
    {
        var width = compactLiquid
            ? fieldWidth * (0.24 + 0.24 * blob.WidthFraction)
            : fieldWidth * (0.34 + 0.32 * blob.WidthFraction);
        var height = compactLiquid
            ? fieldHeight * (0.72 + 0.34 * blob.HeightFraction)
            : fieldHeight * (0.92 + 0.36 * blob.HeightFraction);
        var left = fieldWidth * blob.CenterXFraction - width / 2;
        var top = edge == AuroraGlowEdge.Top ? -height * 0.22 : fieldHeight - height * 0.78;
        return (width, height, left, top);
    }
}
