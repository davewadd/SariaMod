namespace SariaMod.Performance
{
    // Counts for the pellet swarm's strike budget (Items/Strange/PsychicPelletSwarm.Hits.cs).
    // Recording 20261031-161859 showed a volley reaching about 200 enemies in one
    // tick: LocatorPelletDamage 16 ms, ProjectilesPhase 25 ms, SariaNpcHitEffect
    // 9.7 ms. Strikes counts every Projectile.Damage the swarm runs; Held counts
    // contacts that waited for a later tick because the budget was used up.
    internal static class PsychicPelletSwarmDiagnostics
    {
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
