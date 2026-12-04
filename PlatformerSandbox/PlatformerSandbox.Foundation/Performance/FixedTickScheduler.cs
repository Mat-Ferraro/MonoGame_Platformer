namespace PlatformerSandbox.Foundation.Performance;

/// <summary>Render-independent 60 Hz scheduling. Exact rational accounting in
/// TimeSpan units, bounded catch-up and observable discarded wall time. This
/// controls scheduling only: a consumed tick always has the same simulation dt.</summary>
public sealed class FixedTickScheduler
{
    public const int TickRate = 60;
    public const double FixedStepSeconds = 1d / TickRate;
    public const int MaxTicksPerUpdate = 8;
    public const int MaxBacklogTicks = 15;
    private const long TickUnits = TimeSpan.TicksPerSecond;
    private const long BacklogLimit = MaxBacklogTicks * TickUnits;
    private long _pending;
    public int TicksThisUpdate { get; private set; }
    public long TotalTicks { get; private set; }
    public double PendingMilliseconds => _pending * (1000.0 / (TickUnits * TickRate));
    public double DiscardedMilliseconds { get; private set; }
    public long OverloadUpdates { get; private set; }
    /// <summary>Presentation only; clamp to committed endpoint during backlog.</summary>
    public double RenderAlpha => Math.Min(1,_pending/(double)TickUnits);
    public bool HasDueTick => _pending >= TickUnits;
    public void BeginUpdate(TimeSpan elapsed)
    {
        TicksThisUpdate = 0;
        long incoming = Math.Max(0, elapsed.Ticks);
        // Scale only the portion that fits, so a pathological elapsed value
        // cannot overflow the integer accumulator.
        long accepted = Math.Min(incoming, BacklogLimit / TickRate + 1);
        long combined = _pending + accepted * TickRate;
        if (combined > BacklogLimit || accepted < incoming)
        {
            DiscardedMilliseconds += (incoming - accepted) / (double)TimeSpan.TicksPerMillisecond
                + Math.Max(0, combined - BacklogLimit) * (1000.0 / (TickUnits * TickRate));
            OverloadUpdates++;
        }
        _pending = Math.Min(combined, BacklogLimit);
    }
    public bool TryConsumeTick()
    {
        if (!HasDueTick || TicksThisUpdate >= MaxTicksPerUpdate) return false;
        _pending -= TickUnits;
        TicksThisUpdate++;
        TotalTicks++;
        return true;
    }
    // Explicit capture boundary only; never used to hide overload.
    public void ClearPending() => _pending = 0;
}
