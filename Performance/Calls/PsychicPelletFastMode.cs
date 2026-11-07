namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // Everything the switch covered before 2026-11-04 is now permanent, on both
    // sides of the button (the user: "move the current debug stuff to the
    // actual game"): the pellet swarm passes, the barrier GPU work, the water
    // shot planner with its eased arrival and 8 tick replanning, one thermal
    // lookup per tile in the tile redraw, the fire glow cached image, the heat
    // display field's 8 tick refresh, the dense psychic strength and frost
    // index grids, and the psychic object and wall coats. Their history is in
    // Learning/Performance.
    // The switch now covers the heated tile rework (2026-11-04):
    //  - nothing visits every heated tile each tick: a sweep every 15 ticks
    //    removes expired tiles and tiles whose terrain is gone and refreshes the
    //    heat field bounds, the lights replay from lists, and ember and surface
    //    particle rolls pick random tiles at the same overall rate
    //    (Tiles/TileGlow/HeatTileSweep.cs);
    //  - the display field walks the view, one row in eight per tick, moving the
    //    visual states as it goes, and swaps in every 8 ticks; it is built 320 px
    //    past the screen and rebuilds at once only when the camera nearly leaves
    //    that. The artwork tint and hazard bands refresh every 16 ticks instead
    //    of 8, the artwork spread over ticks (Tiles/TileGlow/HeatVisualSweep.cs);
    //  - heated tiles draw in Terraria's tile redraw as 4 lit pieces on the
    //    surface and 1 when buried, instead of 9 (Tiles/TileGlow/IceTileLighting.cs);
    //  - the heat tint on the map is one image refreshed every 8 ticks instead
    //    of a quad per heated tile per frame (UI/SariaMapAreas.cs).
    // And since 2026-11-07:
    //  - every visible wall and object gets its frost or heat coat, with no limit
    //    per draw pass, and frost and heat wall coats go through the cheaper tile
    //    batch quads (Tiles/TileGlow/IceObjectSpriteRenderer.cs);
    //  - fire and ice take over psychic: the psychic surface, tint and coats step
    //    aside where they show, and fire and ice turn slightly pink instead
    //    (PsychicFieldTileVisuals.cs, IceTileLighting.cs, HeatMoltenTerrain.cs,
    //    IceTileSpriteRenderer.cs, IceObjectSpriteRenderer.cs);
    //  - the fire draw covers only what the zoomed view shows, and zooming in
    //    keeps its cached image instead of redrawing it (HeatMoltenTerrain*.cs);
    //  - the heat glow, hazard bands and artwork tint fill outward from the
    //    player, so their limits cut the far edges at any zoom instead of the
    //    rows nearest the player (HeatVisualSweep.cs);
    //  - heat coats trees, crates and other objects and the walls in its radius
    //    the way frost does (Tiles/TileGlow/HeatObjectCoats.cs);
    //  - frost records its history when it lands instead of in a 12 tick pass
    //    over every frosted tile, and its picture is built over six ticks
    //    (IceArtworkHeatInteraction.cs, Tiles/TileGlow/IceFrostStaging.cs).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
