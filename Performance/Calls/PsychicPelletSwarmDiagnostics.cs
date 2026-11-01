namespace SariaMod.Performance
{
    // Counts for the pellet swarm's strike budget (Items/Strange/PsychicPelletSwarm.Hits.cs).
    // Recording 20261031-161859 showed a volley reaching about 200 enemies in one
    // tick: LocatorPelletDamage 16 ms, ProjectilesPhase 25 ms, SariaNpcHitEffect
    // 9.7 ms. Strikes counts every Projectile.Damage the swarm runs; Held counts
    // contacts that waited for a later tick because the budget was used up.
    internal static class PsychicPelletSwarmDiagnostics
    {
        // Per-pellet detail timers (separation, targeting, field search, move and
        // hit, history, shapes, shimmer). The profiler is on in every game, and
        // each scope reads the clock and the allocation counter twice: with 1000
        // swarm pellets that was about 16000 scopes a tick, about 1 ms of the
        // 2.5 ms pellet update (recording 20261101-091759). They stay off unless
        // SARIA_SWARM_DETAILED_TIMING=1 is set when the game starts;
        // PsychicPelletUpdate still times the whole swarm.
        internal static readonly bool DetailedTiming =
            System.Environment.GetEnvironmentVariable("SARIA_SWARM_DETAILED_TIMING") == "1";

        internal static PerformanceScope MeasureDetail(PerformanceCategory category)
            => DetailedTiming ? PerformanceProfiler.Measure(category) : default;

        internal static void RecordStrike()
        {
            if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.SwarmStrikes);
        }

        internal static void RecordHeld()
        {
            if (PerformanceProfiler.Enabled) PerformanceProfiler.IncrementCounter(PerformanceCounter.SwarmStrikesHeld);
        }
    }
}
