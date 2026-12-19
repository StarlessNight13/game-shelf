namespace GameShelf.App.Presentation;

/// <summary>
/// Initial spring tuning from the Dock reference (mass/stiffness/damping 0.1/170/12).
/// Tolerances and step bounds are our own guards, not reference values.
/// </summary>
public sealed record DockSpringSettings
{
    public static DockSpringSettings Default { get; } = new();

    public double Mass { get; init; } = 0.1;
    public double Stiffness { get; init; } = 170;
    public double Damping { get; init; } = 12;
    public double PositionTolerance { get; init; } = 0.002;
    public double VelocityTolerance { get; init; } = 0.02;
    public TimeSpan MaximumElapsed { get; init; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan MaximumSubstep { get; init; } = TimeSpan.FromSeconds(1.0 / 240);

    public void Validate()
    {
        if (!double.IsFinite(Mass) || Mass <= 0)
            throw new ArgumentOutOfRangeException(nameof(Mass), Mass, "Spring mass must be finite and positive.");
        if (!double.IsFinite(Stiffness) || Stiffness <= 0)
            throw new ArgumentOutOfRangeException(nameof(Stiffness), Stiffness, "Spring stiffness must be finite and positive.");
        if (!double.IsFinite(Damping) || Damping < 0)
            throw new ArgumentOutOfRangeException(nameof(Damping), Damping, "Spring damping must be finite and non-negative.");
        if (!double.IsFinite(PositionTolerance) || PositionTolerance <= 0)
            throw new ArgumentOutOfRangeException(nameof(PositionTolerance), PositionTolerance, "Spring position tolerance must be finite and positive.");
        if (!double.IsFinite(VelocityTolerance) || VelocityTolerance <= 0)
            throw new ArgumentOutOfRangeException(nameof(VelocityTolerance), VelocityTolerance, "Spring velocity tolerance must be finite and positive.");
        if (MaximumElapsed <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(MaximumElapsed), MaximumElapsed, "Spring maximum elapsed time must be positive.");
        if (MaximumSubstep <= TimeSpan.Zero || MaximumSubstep > MaximumElapsed)
            throw new ArgumentOutOfRangeException(nameof(MaximumSubstep), MaximumSubstep, "Spring substep must be positive and no longer than the maximum elapsed time.");
    }
}

/// <summary>
/// One damped spring on one scalar channel. Retargeting changes only the target, so the
/// current position and velocity carry through reversals. Long stalls are clamped and
/// integrated in bounded substeps; settling snaps exactly to the target.
/// </summary>
public sealed class DockSpring
{
    public DockSpring(double initialPosition = 0, DockSpringSettings? settings = null, double initialVelocity = 0)
    {
        Settings = settings ?? DockSpringSettings.Default;
        Settings.Validate();
        if (!double.IsFinite(initialPosition))
            throw new ArgumentOutOfRangeException(nameof(initialPosition), initialPosition, "Spring position must be finite.");
        if (!double.IsFinite(initialVelocity))
            throw new ArgumentOutOfRangeException(nameof(initialVelocity), initialVelocity, "Spring velocity must be finite.");
        Position = initialPosition;
        Velocity = initialVelocity;
        Target = initialPosition;
        IsSettled = Velocity == 0;
    }

    private long pendingTicks;

    public DockSpringSettings Settings { get; }
    public double Position { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; private set; }
    public bool IsSettled { get; private set; }

    /// <summary>Changes the target while preserving position and velocity. Returns whether the target changed.</summary>
    public bool Retarget(double target)
    {
        if (!double.IsFinite(target))
            throw new ArgumentOutOfRangeException(nameof(target), target, "Spring target must be finite.");
        if (target == Target) return false;
        Target = target;
        IsSettled = Position == target && Velocity == 0;
        if (IsSettled) pendingTicks = 0;
        return true;
    }

    /// <summary>Advances by the elapsed time and returns true while more frames are needed.</summary>
    public bool Step(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Elapsed time must be non-negative.");
        if (IsSettled) return false;

        pendingTicks += Math.Min(elapsed.Ticks, Settings.MaximumElapsed.Ticks);
        var substepTicks = Settings.MaximumSubstep.Ticks;
        var substepSeconds = substepTicks / (double)TimeSpan.TicksPerSecond;
        while (pendingTicks >= substepTicks)
        {
            var acceleration = (-Settings.Stiffness * (Position - Target) - Settings.Damping * Velocity) / Settings.Mass;
            Velocity += acceleration * substepSeconds;
            Position += Velocity * substepSeconds;
            pendingTicks -= substepTicks;
            if (TrySettle())
            {
                pendingTicks = 0;
                return false;
            }
        }

        if (TrySettle())
        {
            pendingTicks = 0;
            return false;
        }

        return true;
    }

    /// <summary>Stops at the current target without an animation.</summary>
    public void SnapToTarget()
    {
        Position = Target;
        Velocity = 0;
        IsSettled = true;
        pendingTicks = 0;
    }

    /// <summary>Jumps to a value and makes it the target.</summary>
    public void Reset(double value)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Spring position must be finite.");
        Target = value;
        Position = value;
        Velocity = 0;
        IsSettled = true;
        pendingTicks = 0;
    }

    private bool TrySettle()
    {
        if (Math.Abs(Position - Target) > Settings.PositionTolerance || Math.Abs(Velocity) > Settings.VelocityTolerance)
            return false;
        Position = Target;
        Velocity = 0;
        IsSettled = true;
        pendingTicks = 0;
        return true;
    }
}

/// <summary>Animated state for one Dock face. Width and height derive from <see cref="Scale"/>.</summary>
public readonly record struct DockMotionState(int Index, double RestCenterX, double CenterX, double Scale);

/// <summary>
/// Per-icon spring state for the Dock. Callers retarget from stable layout results on pointer,
/// size or scroll changes and step once per frame; pointer event frequency never drives motion.
/// Indices identify entries, so callers must reset on library replacement.
/// </summary>
public sealed class DockMotion
{
    private sealed class Entry(DockSpring scale, DockSpring offset, double restCenterX)
    {
        public DockSpring Scale { get; } = scale;
        public DockSpring Offset { get; } = offset;
        public double RestCenterX { get; set; } = restCenterX;
    }

    private readonly Dictionary<int, Entry> entries = [];
    private bool suspended;

    public DockMotion(DockSpringSettings? settings = null)
    {
        Settings = settings ?? DockSpringSettings.Default;
        Settings.Validate();
    }

    public DockSpringSettings Settings { get; }
    public int Count => entries.Count;
    public bool IsSuspended => suspended;
    public bool IsSettled => suspended || entries.Values.All(entry => entry.Scale.IsSettled && entry.Offset.IsSettled);

    /// <summary>Retargets existing indices, adds new ones and drops missing ones.</summary>
    public void Retarget(IReadOnlyList<DockFace> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        var seen = new HashSet<int>();
        foreach (var face in faces)
        {
            if (!double.IsFinite(face.RestCenterX) || !double.IsFinite(face.CenterX) || !double.IsFinite(face.Scale) || face.Scale <= 0)
                throw new ArgumentOutOfRangeException(nameof(faces), face, "Dock faces must contain finite positions and a positive scale.");
            if (!seen.Add(face.Index))
                throw new ArgumentException($"Dock face index {face.Index} is duplicated.", nameof(faces));

            var offset = face.CenterX - face.RestCenterX;
            if (!entries.TryGetValue(face.Index, out var entry))
            {
                entries.Add(face.Index, new Entry(
                    new DockSpring(face.Scale, Settings),
                    new DockSpring(offset, Settings),
                    face.RestCenterX));
                continue;
            }

            entry.RestCenterX = face.RestCenterX;
            entry.Scale.Retarget(face.Scale);
            entry.Offset.Retarget(offset);
        }

        foreach (var index in entries.Keys.Where(index => !seen.Contains(index)).ToArray())
            entries.Remove(index);
    }

    /// <summary>Advances every spring and returns true while any icon still needs another frame.</summary>
    public bool Step(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(elapsed), elapsed, "Elapsed time must be non-negative.");
        if (suspended) return false;

        var active = false;
        foreach (var entry in entries.Values)
            active |= entry.Scale.Step(elapsed) | entry.Offset.Step(elapsed);
        return active;
    }

    /// <summary>Snapshots in index order; the caller applies these as render transforms.</summary>
    public IReadOnlyList<DockMotionState> Snapshot() =>
        entries
            .OrderBy(pair => pair.Key)
            .Select(pair => new DockMotionState(
                pair.Key,
                pair.Value.RestCenterX,
                pair.Value.RestCenterX + pair.Value.Offset.Position,
                pair.Value.Scale.Position))
            .ToArray();

    /// <summary>Stops animation and parks every icon at its last target until resumed.</summary>
    public void Suspend()
    {
        suspended = true;
        foreach (var entry in entries.Values)
        {
            entry.Scale.SnapToTarget();
            entry.Offset.SnapToTarget();
        }
    }

    public void Resume() => suspended = false;

    /// <summary>Drops all state, for example after the library was replaced.</summary>
    public void Reset()
    {
        entries.Clear();
        suspended = false;
    }
}
