namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Pure, WPF-free contour-motion sample for the Liquid Dock idle ripple cadence.
/// Produces a short damped outward ripple burst followed by a longer rest.
/// </summary>
internal readonly struct LiquidDockIdleRipple
{
    internal const double BurstDurationSeconds = 2.4;
    internal const double RestDurationSeconds = 9.0;

    private const double OriginLimit = 0.72;
    private const double GoldenRatioConjugate = 0.6180339887498949;
    private const double WaveNumber = 10.5;
    private const double WaveAngularSpeed = 12.0;
    private const double SpatialDamping = 2.0;
    private const double TemporalDamping = 1.1;
    private const double FadeInFraction = 0.14;
    private const double FadeOutFraction = 0.24;

    private readonly double _origin;
    private readonly double _phase;
    private readonly double _amplitude;

    internal LiquidDockIdleRipple(double elapsedSeconds, double origin)
    {
        _origin = origin;
        var t = elapsedSeconds / BurstDurationSeconds;
        _phase = WaveAngularSpeed * t;
        _amplitude = t is > 0 and < 1
            ? SmoothStep(t / FadeInFraction) * SmoothStep((1 - t) / FadeOutFraction) * Math.Exp(-TemporalDamping * t)
            : 0;
    }

    // Deterministic seeds spread across the surface and avoid both ends.
    internal static double GetOrigin(int burstIndex)
    {
        var phase = (unchecked((uint)burstIndex) + 0.5) * GoldenRatioConjugate;
        return ((phase - Math.Floor(phase)) * 2 - 1) * OriginLimit;
    }

    internal double Evaluate(double u)
    {
        if (_amplitude == 0) return 0;
        var distance = Math.Abs(u - _origin);
        return Math.Cos(WaveNumber * distance - _phase) * Math.Exp(-SpatialDamping * distance) * _amplitude;
    }

    private static double SmoothStep(double x)
    {
        var t = Math.Clamp(x, 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
