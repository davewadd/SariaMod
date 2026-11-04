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
    // tinted dark tile.
    // Water form A/B, 2026-11-02 (Learning/Performance/FormStressTest20261102.md):
    //  - the cheaper water shot planner (Items/Sapphire/SariaWaterShotPlanner.Fast.cs),
    //    replanning at most every 8 ticks while Saria moves (Saria.WaterAim.cs);
    //  - planned water balls ease into their stop point
    //    (IceImbuedWaterBall.GetPlannedVelocity, chosen at release and synced);
    //  - a shot that would park just in front of a tile flies into it instead
    //    when it hits at least as many enemies.
    // Tile redraw with frost or heat, 2026-11-02: one thermal lookup per tile
    // instead of three (Tiles/TileGlow/IceObjectSpriteRenderer.cs, At).
    // 2026-11-03: a dark tile the frost tint alone brightened keeps its native
    // piece count (Tiles/TileGlow/IceTileLighting.cs), as the psychic tint does.
    // Tile effects A/B, 2026-11-03 (fire, ice and psychic tile effect totals in
    // the PERF panel show each side):
    //  - the fire glow is drawn into a cached image every other frame and
    //    composited each frame (Tiles/TileGlow/HeatMoltenTerrain.Cache.cs),
    //    like the psychic tile surface;
    //  - the heat display field is rebuilt every 8 ticks instead of 4 with the
    //    frame blend spanning the same interval (HeatVisualField.cs), and the
    //    rebuild skips a second history expiry in the authority's tick;
    //  - the psychic tile material reads neighbor strengths from a dense
    //    array filled once per prepare (PsychicFieldTileVisuals.cs), the same
    //    coverage grids as the dictionary path;
    //  - the visible frost tiles are indexed by a dense grid for the per tile
    //    lookups inside Terraria's tile redraw (TileGlowManager.cs).
    // Psychic tile rules, 2026-11-04: the psychic tiles also coat what fire and
    // ice reach, platforms, objects, trees, grass, vines and walls
    // (Tiles/TileGlow/PsychicFieldTileVisuals.Sprites.cs). Off, it is terrain only.
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
