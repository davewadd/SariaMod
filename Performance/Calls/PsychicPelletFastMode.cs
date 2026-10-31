namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // The earlier pellet fast mode passes are now permanent. This switch now
    // covers the aggressive pass for dense scenes, 2026-10-30:
    //  - pellets: tail sample budget, pre-drawn heads
    //    (Items/Strange/LocatorPelletHeadAtlas.cs), separation neighbor cap,
    //    exact NPC contact before the native damage checks
    //    (Items/Strange/LocatorPelletFastPath.cs);
    //  - barriers: dark tinted tiles drawn as one piece
    //    (Tiles/TileGlow/IceTileLighting.cs).
    // Made permanent 2026-10-31 (GPU use 86% -> 29% with 6 barriers):
    // stacked barriers drawn as their first 2, the low-resolution glow layer
    // and the ring/disc shape meshes (Learning/Performance/
    // PsychicBarrierGpuOptimization20261031.txt).
    // Swarm, 2026-10-31: in single player, governed pellets (Testing Staff,
    // barrier and psychic bonus pellets) spawned while this is on live in
    // Items/Strange/PsychicPelletSwarm.cs instead of the projectile pool, and
    // stay there until they end even if the switch is turned off. Saria's
    // attack pellets and multiplayer always use projectiles.
    // On (default): the aggressive paths. Off: the previous (permanent) paths.
    // Gameplay code reads this, so it lives in Performance/Calls.
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
