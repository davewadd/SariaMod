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
    // Made permanent 2026-10-31 evening (the user: "make it normal, no DEBUG"):
    // the pellet swarm (single player), GPU tails, pre-drawn heads, tail sample
    // budget, separation neighbor cap, exact NPC contact gate and the single
    // tinted dark tile. Nothing reads this switch any more; it stays as a free
    // A/B switch for the next experiment (and the recording's DEBUG marker).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
