using GameShelf.Core.Settings;

namespace GameShelf.App.Presentation.LaunchAnimations;

/// <summary>A WPF-free RGBA color parsed from a validated settings hex string.</summary>
public readonly record struct DockLaunchRgba(byte Alpha, byte Red, byte Green, byte Blue)
{
    public static bool TryParse(string? hex, out DockLaunchRgba color)
    {
        color = default;
        if (!UserSettings.IsHexColor(hex)) return false;
        var span = hex!.AsSpan(1);
        if (span.Length == 6) span = "FF" + span.ToString();
        color = new DockLaunchRgba(
            byte.Parse(span[..2], System.Globalization.NumberStyles.HexNumber),
            byte.Parse(span[2..4], System.Globalization.NumberStyles.HexNumber),
            byte.Parse(span[4..6], System.Globalization.NumberStyles.HexNumber),
            byte.Parse(span[6..8], System.Globalization.NumberStyles.HexNumber));
        return true;
    }

    public static DockLaunchRgba FromOpaque(byte red, byte green, byte blue) => new(255, red, green, blue);

    /// <summary>Applies brightness and returns an alpha-composited opaque RGB value.</summary>
    public DockLaunchRgba WithBrightness(double brightness, double alpha = 1)
    {
        var factor = double.IsFinite(brightness) ? Math.Clamp(brightness, 0.25, 1.75) : 1;
        return new DockLaunchRgba(
            (byte)Math.Clamp((int)Math.Round(255 * alpha), 0, 255),
            (byte)Math.Clamp((int)Math.Round(Red * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(Green * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(Blue * factor), 0, 255));
    }

    public string ToHex() => $"#{Red:X2}{Green:X2}{Blue:X2}";
}

/// <summary>
/// Normalized, WPF-free launch-animation settings. <see cref="Normalize"/> clamps values,
/// replaces an undefined kind or bad color with the defaults, and is the only way the host consumes
/// settings — invalid persisted values therefore degrade to a safe animation, never an exception.
/// Limitation: this app targets WPF on .NET 10 with no Windows App SDK, so all playback uses WPF
/// retained animation clocks (see the host); native WinUI/Composition cannot reach the layered
/// Explorer-child WPF host and is deliberately not used.
/// </summary>
public sealed record DockLaunchAnimationSpec
{
    public DockLaunchAnimationKind Kind { get; init; } = DockLaunchAnimationKind.SpringBounce;
    public double Speed { get; init; } = UserSettings.DefaultDockLaunchAnimationSpeed;
    public double Intensity { get; init; } = UserSettings.DefaultDockLaunchAnimationIntensity;
    public string ColorHex { get; init; } = UserSettings.DefaultDockLaunchAnimationColor;
    public DockAuroraColorMode AuroraColorMode { get; init; } = DockAuroraColorMode.Rgb;
    public double AuroraBrightness { get; init; } = UserSettings.DefaultDockAuroraBrightness;
    public double AuroraGlowHeight { get; init; } = UserSettings.DefaultDockAuroraGlowHeight;
    public DockAuroraColorMovement AuroraColorMovement { get; init; } = DockAuroraColorMovement.Flowing;
    public string AuroraCustomColor1Hex { get; init; } = UserSettings.DefaultDockAuroraCustomColor1;
    public string AuroraCustomColor2Hex { get; init; } = UserSettings.DefaultDockAuroraCustomColor2;
    public string AuroraCustomColor3Hex { get; init; } = UserSettings.DefaultDockAuroraCustomColor3;
    public double AuroraMorphIntensity { get; init; } = UserSettings.DefaultDockAuroraMorphIntensity;

    public static DockLaunchAnimationSpec Default { get; } = new();

    public bool IsNone => Kind == DockLaunchAnimationKind.None;

    /// <summary>True for both Aurora variants; they share lighting and life-cycle rules.</summary>
    public bool IsAurora => Kind is DockLaunchAnimationKind.AuroraLiquidMorph or DockLaunchAnimationKind.AuroraDissolve;

    /// <summary>Parsed effect color (defaults when the hex is invalid, which Normalize prevents).</summary>
    public DockLaunchRgba Color => DockLaunchRgba.TryParse(ColorHex, out var color)
        ? color : new DockLaunchRgba(255, 225, 20, 33);

    public DockLaunchRgba AuroraCustomColor1 => DockLaunchRgba.TryParse(AuroraCustomColor1Hex, out var color)
        ? color : new DockLaunchRgba(255, 255, 77, 109);

    public DockLaunchRgba AuroraCustomColor2 => DockLaunchRgba.TryParse(AuroraCustomColor2Hex, out var color)
        ? color : new DockLaunchRgba(255, 77, 139, 255);

    public DockLaunchRgba AuroraCustomColor3 => DockLaunchRgba.TryParse(AuroraCustomColor3Hex, out var color)
        ? color : new DockLaunchRgba(255, 69, 224, 176);

    /// <summary>Duration divisor: higher speed means proportionally shorter animations.</summary>
    public double EffectiveSpeedScale => ClampSpeed(Speed);

    public static DockLaunchAnimationSpec From(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Normalize(new DockLaunchAnimationSpec
        {
            Kind = settings.DockLaunchAnimation,
            Speed = settings.DockLaunchAnimationSpeed,
            Intensity = settings.DockLaunchAnimationIntensity,
            ColorHex = settings.DockLaunchAnimationColor,
            AuroraColorMode = settings.DockAuroraColorMode,
            AuroraBrightness = settings.DockAuroraBrightness,
            AuroraGlowHeight = settings.DockAuroraGlowHeight,
            AuroraColorMovement = settings.DockAuroraColorMovement,
            AuroraCustomColor1Hex = settings.DockAuroraCustomColor1,
            AuroraCustomColor2Hex = settings.DockAuroraCustomColor2,
            AuroraCustomColor3Hex = settings.DockAuroraCustomColor3,
            AuroraMorphIntensity = settings.DockAuroraMorphIntensity
        });
    }

    public static DockLaunchAnimationSpec Normalize(DockLaunchAnimationSpec? spec)
    {
        spec ??= Default;
        return new DockLaunchAnimationSpec
        {
            Kind = Enum.IsDefined(spec.Kind) ? spec.Kind : Default.Kind,
            Speed = ClampSpeed(spec.Speed),
            Intensity = double.IsFinite(spec.Intensity)
                ? Math.Clamp(spec.Intensity, UserSettings.MinimumDockLaunchAnimationIntensity, UserSettings.MaximumDockLaunchAnimationIntensity)
                : UserSettings.DefaultDockLaunchAnimationIntensity,
            ColorHex = DockLaunchRgba.TryParse(spec.ColorHex, out _)
                ? spec.ColorHex!.ToUpperInvariant()
                : UserSettings.DefaultDockLaunchAnimationColor,
            AuroraColorMode = Enum.IsDefined(spec.AuroraColorMode) ? spec.AuroraColorMode : DockAuroraColorMode.Rgb,
            AuroraBrightness = ClampFinite(spec.AuroraBrightness, UserSettings.MinimumDockAuroraBrightness,
                UserSettings.MaximumDockAuroraBrightness, UserSettings.DefaultDockAuroraBrightness),
            AuroraGlowHeight = ClampFinite(spec.AuroraGlowHeight, UserSettings.MinimumDockAuroraGlowHeight,
                UserSettings.MaximumDockAuroraGlowHeight, UserSettings.DefaultDockAuroraGlowHeight),
            AuroraColorMovement = Enum.IsDefined(spec.AuroraColorMovement) ? spec.AuroraColorMovement : DockAuroraColorMovement.Flowing,
            AuroraCustomColor1Hex = NormalizeHex(spec.AuroraCustomColor1Hex, UserSettings.DefaultDockAuroraCustomColor1),
            AuroraCustomColor2Hex = NormalizeHex(spec.AuroraCustomColor2Hex, UserSettings.DefaultDockAuroraCustomColor2),
            AuroraCustomColor3Hex = NormalizeHex(spec.AuroraCustomColor3Hex, UserSettings.DefaultDockAuroraCustomColor3),
            AuroraMorphIntensity = ClampFinite(spec.AuroraMorphIntensity, UserSettings.MinimumDockAuroraMorphIntensity,
                UserSettings.MaximumDockAuroraMorphIntensity, UserSettings.DefaultDockAuroraMorphIntensity)
        };
    }

    private static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static string NormalizeHex(string? value, string fallback) =>
        DockLaunchRgba.TryParse(value, out _) ? value!.ToUpperInvariant() : fallback;

    public static double ClampSpeed(double speed) => double.IsFinite(speed)
        ? Math.Clamp(speed, UserSettings.MinimumDockLaunchAnimationSpeed, UserSettings.MaximumDockLaunchAnimationSpeed)
        : UserSettings.DefaultDockLaunchAnimationSpeed;

    /// <summary>Scales a nominal duration by speed, bounded so extremes stay usable.</summary>
    public TimeSpan Duration(TimeSpan nominal)
    {
        var scaled = nominal.TotalSeconds / EffectiveSpeedScale;
        return TimeSpan.FromSeconds(Math.Clamp(scaled, 0.05, 30));
    }
}
