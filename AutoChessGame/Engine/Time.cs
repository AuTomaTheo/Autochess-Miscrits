namespace AutoChessGame.Engine;

/// <summary>
/// Tracks game time: delta time, fixed timestep for simulation, and frame count.
/// Used to separate variable-rate rendering from fixed-rate simulation (e.g. 30 ticks/sec).
/// </summary>
public class Time
{
    /// <summary>Time in seconds since last frame.</summary>
    public double DeltaTime { get; private set; }

    /// <summary>Fixed timestep for simulation (e.g. 1/30 sec).</summary>
    public double FixedDeltaTime { get; set; } = 1.0 / 30.0;

    /// <summary>Accumulated time for fixed updates. When >= FixedDeltaTime, run a fixed tick.</summary>
    public double FixedAccumulator { get; private set; }

    /// <summary>Total elapsed time in seconds since start.</summary>
    public double TotalTime { get; private set; }

    /// <summary>Current frame number since start.</summary>
    public long FrameCount { get; private set; }

    /// <summary>
    /// Call once per frame with the actual elapsed time since last frame.
    /// Updates DeltaTime, TotalTime, FrameCount, and FixedAccumulator.
    /// </summary>
    /// <param name="deltaSeconds">Seconds since last frame (e.g. from Stopwatch or OpenTK).</param>
    public void Update(double deltaSeconds)
    {
        DeltaTime = deltaSeconds;
        TotalTime += deltaSeconds;
        FrameCount++;
        FixedAccumulator += deltaSeconds;
    }

    /// <summary>
    /// Consume one fixed timestep from the accumulator.
    /// Call when FixedAccumulator >= FixedDeltaTime.
    /// Returns true if a fixed step was consumed.
    /// </summary>
    public bool TryConsumeFixedStep()
    {
        if (FixedAccumulator < FixedDeltaTime)
            return false;
        FixedAccumulator -= FixedDeltaTime;
        return true;
    }

    /// <summary>Reset accumulator (e.g. when pausing).</summary>
    public void ResetFixedAccumulator()
    {
        FixedAccumulator = 0;
    }
}
