namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>A slow, symmetric swell that tapers to zero at both ends.</summary>
internal static class LiquidDockIdleTide
{
    internal const double PeriodSeconds = 11;

    internal static double TemporalEnvelope(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds)) return 0;
        var phase = Math.IEEERemainder(elapsedSeconds, PeriodSeconds) * (2 * Math.PI / PeriodSeconds);
        return (1 - Math.Cos(phase)) * 0.5;
    }

    internal static double EvaluateWithEnvelope(double u, double envelope)
    {
        var taper = 1 - u * u;
        return taper * taper * envelope;
    }
}
