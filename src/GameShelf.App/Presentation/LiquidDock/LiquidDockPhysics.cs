namespace GameShelf.App.Presentation.LiquidDock;

/// <summary>
/// Reference tuning for the Liquid Dock numeric port. Lengths in the reference are expressed
/// for a 40 DIP base icon and are scaled uniformly by <see cref="LiquidDockMetrics.Scale"/>;
/// spring rates and field coefficients are time-based and remain unchanged. Deltas are bounded
/// to match the reference frame clamp, and the wave field stays finite under hostile input.
/// </summary>
public static class LiquidDockPhysics
{
    public const int WaveNodeCount = 128;
    public const int WaveSubsteps = 2;
    public const double AttractK = 148;
    public const double TensionK = 520;
    public const double DampingK = 18.5;
    public const double MaximumDeltaSeconds = 0.032;

    /// <summary>Minimum simulated span across the 128 nodes, in reference DIPs (scaled).</summary>
    public const double MinimumWaveSpan = 120;

    /// <summary>Hard safety ceilings per unit scale; normal reference motion is far below these.</summary>
    public const double MaximumWaveHeight = 512;
    public const double MaximumWaveVelocity = 8192;

    public const double WavePositionTolerance = 0.002;
    public const double WaveVelocityTolerance = 0.02;
    public const double WaveAccelerationTolerance = 0.05;
    internal const double ScaledPositionTolerance = 0.002;
    internal const double ScaledVelocityTolerance = 0.02;
    internal const double DimensionlessPositionTolerance = 0.0001;
    internal const double DimensionlessVelocityTolerance = 0.001;

    public static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

    public static double Lerp(double from, double to, double amount) => from + (to - from) * amount;

    public static double Clamp(double value, double minimum, double maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;

    public static bool IsFinite(double value) => double.IsFinite(value);
}

/// <summary>
/// The reference's 128-node coupled spring-damper wave field. Heights are DIPs scaled with the
/// Dock's base icon size, positions are local stage DIPs. Each <see cref="Step"/> runs the two
/// reference substeps with explicit bounded delta, sanitizes non-finite/oversized values and
/// snaps to rest/equilibrium so callers can stop animation timers when settled.
/// </summary>
public sealed class LiquidDockWaveField
{
    private readonly double _scale;
    private readonly double _maximumHeight;
    private readonly double _maximumVelocity;
    private readonly double[] _height = new double[LiquidDockPhysics.WaveNodeCount];
    private readonly double[] _velocity = new double[LiquidDockPhysics.WaveNodeCount];
    private readonly double[] _nextHeight = new double[LiquidDockPhysics.WaveNodeCount];
    private double[]? _overlay;
    private readonly double[] _targetHeight = new double[LiquidDockPhysics.WaveNodeCount];

    private bool _settled = true;
    private bool _hasParameters;
    private double _lastLeft;
    private double _lastRight;
    private double _lastFocus;
    private double _lastPeak;
    private double _lastSigma;
    private bool _lastActive;

    public LiquidDockWaveField(double scale = 1)
    {
        if (!double.IsFinite(scale) || scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Wave scale must be finite and positive.");
        _maximumHeight = LiquidDockPhysics.MaximumWaveHeight * scale;
        _maximumVelocity = LiquidDockPhysics.MaximumWaveVelocity * scale;
        if (!double.IsFinite(_maximumHeight) || !double.IsFinite(_maximumVelocity))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Wave scale is too large.");
        _scale = scale;
    }

    public int NodeCount => LiquidDockPhysics.WaveNodeCount;
    public double Scale => _scale;
    public bool IsSettled => _settled;
    public double MaximumHeight => _maximumHeight;
    public double MaximumVelocity => _maximumVelocity;

    public double GetHeight(int index)
    {
        if ((uint)index >= (uint)_height.Length)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Wave node index is out of range.");
        return _height[index] + (_overlay?[index] ?? 0);
    }

    public double GetVelocity(int index)
    {
        if ((uint)index >= (uint)_velocity.Length)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Wave node index is out of range.");
        return _velocity[index];
    }

    public double[] CopyHeights() => (double[])_height.Clone();

    public double[] CopyVelocities() => (double[])_velocity.Clone();

    /// <summary>Linear interpolation across the 128 nodes for <paramref name="u"/> in 0..1.</summary>
    public double Sample(double u)
    {
        if (!double.IsFinite(u))
            throw new ArgumentOutOfRangeException(nameof(u), u, "Wave sample coordinate must be finite.");
        var clamped = LiquidDockPhysics.Clamp01(u);
        var position = clamped * (_height.Length - 1);
        var low = (int)Math.Floor(position);
        var high = Math.Min(_height.Length - 1, low + 1);
        var fraction = position - low;
        var height = _height[low] * (1 - fraction) + _height[high] * fraction;
        return _overlay is null ? height : height + _overlay[low] * (1 - fraction) + _overlay[high] * fraction;
    }

    /// <summary>
    /// Per-node heights shown on top of the simulated field without feeding back into it; null removes them.
    /// The array is borrowed and may be refilled between frames.
    /// </summary>
    internal void SetOverlay(double[]? overlay)
    {
        if (overlay is not null && overlay.Length != _height.Length)
            throw new ArgumentException("A wave overlay needs one height per node.", nameof(overlay));
        _overlay = overlay;
    }

    /// <summary>Reference sampleWaveH across the active bounds; uses a scaled minimum 1-DIP span.</summary>
    public double SampleAtX(double x, double leftX, double rightX)
    {
        if (!double.IsFinite(x) || !double.IsFinite(leftX) || !double.IsFinite(rightX))
            throw new ArgumentOutOfRangeException(nameof(x), "Wave sample coordinates must be finite.");
        var span = Math.Max(_scale, rightX - leftX);
        var u = LiquidDockPhysics.Clamp01((x - leftX) / span);
        return Sample(u);
    }

    /// <summary>
    /// Adds the launch ripple velocity profile from the reference around <paramref name="centerX"/>.
    /// Existing height/velocity and any active field motion are preserved.
    /// </summary>
    public void InjectRipple(double centerX, double leftX, double rightX)
    {
        if (!double.IsFinite(centerX) || !double.IsFinite(leftX) || !double.IsFinite(rightX))
            throw new ArgumentOutOfRangeException(nameof(centerX), "Ripple bounds and center must be finite.");
        var span = Math.Max(LiquidDockPhysics.MinimumWaveSpan * _scale, rightX - leftX);
        var innerSigma = 26 * _scale;
        var outerSigma = 64 * _scale;
        var innerDenominator = 2 * innerSigma * innerSigma;
        var outerDenominator = 2 * outerSigma * outerSigma;
        if (!double.IsFinite(span) || span <= 0 || !double.IsFinite(innerDenominator) ||
            innerDenominator <= 0 || !double.IsFinite(outerDenominator) || outerDenominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(centerX), "Ripple bounds are not representable at this scale.");

        var injected = false;
        for (var i = 0; i < _height.Length; i++)
        {
            var u = i / (double)(_height.Length - 1);
            var x = leftX + u * span;
            var dx = x - centerX;
            var inner = Math.Exp(-(dx * dx) / innerDenominator);
            var outer = Math.Exp(-(dx * dx) / outerDenominator);
            var impulse = _scale * (-135 * inner + 42 * outer);
            if (!double.IsFinite(impulse)) continue;
            var velocity = _velocity[i] + impulse;
            if (!double.IsFinite(velocity)) velocity = Math.Sign(impulse) * _maximumVelocity;
            _velocity[i] = LiquidDockPhysics.Clamp(velocity, -_maximumVelocity, _maximumVelocity);
            if (_velocity[i] != 0) injected = true;
        }
        if (injected) _settled = false;
    }

    /// <summary>
    /// Adds a scaled launch impulse around <paramref name="centerX"/> so each launch animation
    /// drives its own liquid crest rise or splash rebound without disturbing prior wave motion.
    /// </summary>
    public void InjectLaunchImpulse(
        double centerX,
        double leftX,
        double rightX,
        double strength,
        double upwardBias = 1.0,
        double widthScale = 1.0)
    {
        if (!double.IsFinite(centerX) || !double.IsFinite(leftX) || !double.IsFinite(rightX))
            throw new ArgumentOutOfRangeException(nameof(centerX), "Launch impulse bounds and center must be finite.");
        if (!double.IsFinite(strength) || strength <= 0) return;

        var s = Math.Clamp(strength, 0.0, 2.5);
        var bias = double.IsFinite(upwardBias) ? Math.Clamp(upwardBias, -1.5, 1.5) : 1.0;
        var wScale = double.IsFinite(widthScale) ? Math.Clamp(widthScale, 0.5, 2.5) : 1.0;
        var span = Math.Max(LiquidDockPhysics.MinimumWaveSpan * _scale, rightX - leftX);
        var innerSigma = 30 * _scale * wScale;
        var outerSigma = 78 * _scale * wScale;
        var innerDenominator = 2 * innerSigma * innerSigma;
        var outerDenominator = 2 * outerSigma * outerSigma;
        if (!double.IsFinite(span) || span <= 0 || !double.IsFinite(innerDenominator) ||
            innerDenominator <= 0 || !double.IsFinite(outerDenominator) || outerDenominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(centerX), "Launch impulse bounds are not representable at this scale.");

        var injected = false;
        for (var i = 0; i < _height.Length; i++)
        {
            var u = i / (double)(_height.Length - 1);
            var x = leftX + u * span;
            var dx = x - centerX;
            var inner = Math.Exp(-(dx * dx) / innerDenominator);
            var outer = Math.Exp(-(dx * dx) / outerDenominator);
            var impulse = _scale * s * (185 * bias * inner - 52 * bias * outer);
            if (!double.IsFinite(impulse)) continue;
            var velocity = _velocity[i] + impulse;
            if (!double.IsFinite(velocity)) velocity = Math.Sign(impulse) * _maximumVelocity;
            _velocity[i] = LiquidDockPhysics.Clamp(velocity, -_maximumVelocity, _maximumVelocity);
            if (_velocity[i] != 0) injected = true;
        }
        if (injected) _settled = false;
    }

    /// <summary>
    /// Advances the coupled Laplacian field by a bounded delta in two explicit substeps, matching
    /// the reference equation. Returns true while another frame is needed.
    /// </summary>
    public bool Step(
        double elapsedSeconds,
        double leftX,
        double rightX,
        bool active,
        double focusX,
        double peakHeight,
        double sigma,
        double attractScale = 1,
        double dampingScale = 1)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds), elapsedSeconds, "Wave elapsed seconds must be finite and non-negative.");
        if (!double.IsFinite(leftX) || !double.IsFinite(rightX) || !double.IsFinite(focusX) ||
            !double.IsFinite(peakHeight) || peakHeight < 0 || !double.IsFinite(sigma) || sigma <= 0)
            throw new ArgumentOutOfRangeException(nameof(leftX), "Wave bounds, focus, peak and sigma must be finite and valid.");

        var dt = Math.Min(elapsedSeconds, LiquidDockPhysics.MaximumDeltaSeconds);
        if (dt <= 0)
            return !_settled;

        if (_settled && _hasParameters && active == _lastActive &&
            leftX == _lastLeft && rightX == _lastRight && focusX == _lastFocus &&
            peakHeight == _lastPeak && sigma == _lastSigma)
            return false;

        var attractK = LiquidDockPhysics.AttractK * attractScale;
        var dampingK = LiquidDockPhysics.DampingK * dampingScale;

        _settled = false;
        _hasParameters = true;
        _lastLeft = leftX;
        _lastRight = rightX;
        _lastActive = active;
        _lastFocus = focusX;
        _lastPeak = peakHeight;
        _lastSigma = sigma;

        var span = Math.Max(LiquidDockPhysics.MinimumWaveSpan * _scale, rightX - leftX);
        var inverseTwoSigmaSq = 1 / (2 * sigma * sigma);
        var subDt = dt / LiquidDockPhysics.WaveSubsteps;
        if (active)
        {
            var invCount = 1.0 / (_height.Length - 1);
            for (var i = 0; i < _height.Length; i++)
            {
                var x = leftX + (i * invCount) * span;
                var dx = x - focusX;
                _targetHeight[i] = peakHeight * Math.Exp(-(dx * dx) * inverseTwoSigmaSq);
            }
        }
        else
        {
            Array.Clear(_targetHeight);
        }

        for (var substep = 0; substep < LiquidDockPhysics.WaveSubsteps; substep++)
        {
            for (var i = 0; i < _height.Length; i++)
            {
                var targetHeight = _targetHeight[i];
                var leftHeight = i > 0 ? _height[i - 1] : _height[i];
                var rightHeight = i < _height.Length - 1 ? _height[i + 1] : _height[i];
                var laplacian = leftHeight + rightHeight - 2 * _height[i];
                var acceleration = (targetHeight - _height[i]) * attractK
                    + laplacian * LiquidDockPhysics.TensionK
                    - _velocity[i] * dampingK;
                _velocity[i] += acceleration * subDt;
                _nextHeight[i] = _height[i] + _velocity[i] * subDt;
            }
            for (var i = 0; i < _height.Length; i++)
                _height[i] = _nextHeight[i];
        }

        var maxHeight = 0.0;
        var maxVelocity = 0.0;
        for (var i = 0; i < _height.Length; i++)
        {
            var height = _height[i];
            var velocity = _velocity[i];
            if (!double.IsFinite(height) || !double.IsFinite(velocity))
            {
                Reset();
                return false;
            }
            height = LiquidDockPhysics.Clamp(height, -_maximumHeight, _maximumHeight);
            velocity = LiquidDockPhysics.Clamp(velocity, -_maximumVelocity, _maximumVelocity);
            _height[i] = height;
            _velocity[i] = velocity;
            maxHeight = Math.Max(maxHeight, Math.Abs(height));
            maxVelocity = Math.Max(maxVelocity, Math.Abs(velocity));
        }

        var heightTolerance = LiquidDockPhysics.WavePositionTolerance * _scale;
        var velocityTolerance = LiquidDockPhysics.WaveVelocityTolerance * _scale;
        var accelerationTolerance = LiquidDockPhysics.WaveAccelerationTolerance * _scale;

        if (!active)
        {
            if (maxVelocity <= velocityTolerance && maxHeight <= heightTolerance)
            {
                Array.Clear(_height);
                Array.Clear(_velocity);
                _settled = true;
                return false;
            }
            return true;
        }

        if (maxVelocity <= velocityTolerance)
        {
            var maxAcceleration = 0.0;
            for (var i = 0; i < _height.Length; i++)
            {
                var targetHeight = _targetHeight[i];
                var leftHeight = i > 0 ? _height[i - 1] : _height[i];
                var rightHeight = i < _height.Length - 1 ? _height[i + 1] : _height[i];
                var laplacian = leftHeight + rightHeight - 2 * _height[i];
                var acceleration = (targetHeight - _height[i]) * attractK
                    + laplacian * LiquidDockPhysics.TensionK
                    - _velocity[i] * dampingK;
                if (!double.IsFinite(acceleration))
                {
                    Reset();
                    return false;
                }
                maxAcceleration = Math.Max(maxAcceleration, Math.Abs(acceleration));
            }

            if (maxAcceleration <= accelerationTolerance)
            {
                Array.Clear(_velocity);
                _settled = true;
                return false;
            }
        }

        return true;
    }

    public void Reset()
    {
        Array.Clear(_height);
        Array.Clear(_velocity);
        Array.Clear(_nextHeight);
        _settled = true;
        _hasParameters = false;
        _lastLeft = 0;
        _lastRight = 0;
        _lastFocus = 0;
        _lastPeak = 0;
        _lastSigma = 0;
        _lastActive = false;
    }

    /// <summary>Clears momentum without changing the current shape; used by suspension.</summary>
    public void ZeroVelocity()
    {
        Array.Clear(_velocity);
        if (!_settled)
        {
            var anyHeight = false;
            for (var i = 0; i < _height.Length; i++)
            {
                if (_height[i] != 0)
                {
                    anyHeight = true;
                    break;
                }
            }
            if (!anyHeight) _settled = true;
        }
    }
}
