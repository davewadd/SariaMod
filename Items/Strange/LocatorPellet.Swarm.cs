namespace SariaMod.Items.Strange
{
    // Stand-in mode for PsychicPelletSwarm (PsychicPelletSwarm.Hits.cs and
    // Effects/Saria/PsychicPelletSwarm.Draw.cs). A stand-in is a LocatorPellet
    // made with new Projectile() + SetDefaults that never spawns and is never
    // in Main.projectile. Only stand-ins set SwarmStandIn, so projectile
    // pellets (and Saria's attack pellets) never take these branches.
    public partial class LocatorPellet
    {
        internal bool SwarmStandIn { get; private set; }
        // Set by ModifyHitNPC when the stand-in's hit landed.
        internal bool SwarmStandInStruck { get; private set; }

        internal void MarkSwarmStandIn() => SwarmStandIn = true;

        // Resets every per-pellet field before a hit: the account (ticket,
        // world, session, kind, field, damage, recover), the hit, recall and
        // acknowledgement state, phase 0 (InstallAccount), penetrate 1 and
        // cooldown 7. Finish belongs to the swarm record, so the stand-in's own
        // FinishExtra stays off (it is never killed anyway).
        internal void LoadSwarmStandIn(ulong world, PsychicPelletAccount account)
        {
            SwarmStandInStruck = false;
            ExtraHit = false;
            ExtraRecalling = false;
            extraRecallFade = 0;
            extraFinished = true;
            extraUnacknowledgedTicks = 0;
            PelletAcknowledged = true;
            triangleSpawnTimer = 0;
            fastTarget = LocatorPelletFastPath.NeverSearched;
            InstallAccount(world, account);
        }

        // In place of Projectile.Kill() in ModifyHitNPC. Leaves the stand-in as
        // Kill leaves a pellet for the rest of the damage pass (inactive, no
        // time left) without Kill's identity map write or Kill hooks.
        private void EndSwarmStandInHit()
        {
            SwarmStandInStruck = true;
            Projectile.timeLeft = 0;
            Projectile.active = false;
        }
    }
}
