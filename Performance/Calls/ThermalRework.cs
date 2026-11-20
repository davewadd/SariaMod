namespace SariaMod.Diagnostics
{
    // The heat, frost and coat rework that was on the DEBUG button from
    // 2026-11-04 to 11-19 and is now what the game always runs:
    //  - nothing visits every heated tile each tick: a sweep every 15 ticks
    //    removes expired tiles and tiles whose terrain is gone and refreshes the
    //    heat field bounds, the lights replay from lists, and ember and surface
    //    particle rolls pick random tiles at the same overall rate
    //    (Tiles/TileGlow/HeatTileSweep.cs);
    //  - the display field walks the view, one row in eight per tick, moving the
    //    visual states as it goes, and swaps in every 8 ticks; it is built 320 px
    //    past the screen and rebuilds at once only when the camera nearly leaves
    //    that. The artwork tint and hazard bands refresh every 16 ticks, the
    //    artwork spread over ticks, and all three fill outward from the player
    //    (Tiles/TileGlow/HeatVisualSweep.cs);
    //  - heated tiles draw in Terraria's tile redraw as 4 lit pieces on the
    //    surface and 1 when buried, instead of 9 (Tiles/TileGlow/IceTileLighting.cs);
    //  - the heat tint on the map is one image refreshed every 8 ticks
    //    (UI/SariaMapAreas.cs);
    //  - every visible wall and object gets its frost or heat coat, with no limit
    //    per draw pass (Tiles/TileGlow/IceObjectSpriteRenderer.cs), and heat coats
    //    objects and walls in its radius the way frost does (HeatObjectCoats.cs);
    //  - fire and ice take over psychic tiles and turn slightly pink
    //    (PsychicFieldTileVisuals.cs, IceTileLighting.cs, HeatMoltenTerrain.cs);
    //  - the fire draw covers only the zoomed view and zooming in keeps its
    //    cached image (HeatMoltenTerrain*.cs);
    //  - frost records its history when it lands, and its picture is built over
    //    six ticks (IceArtworkHeatInteraction.cs, IceFrostStaging.cs).
    // Nothing in the game turns Enabled off and no button reaches it. The original
    // passes stay in the files only because the regression harnesses in Tests/
    // still check them exactly; those harnesses turn this off for that.
    internal static class ThermalRework
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;

        // What the DEBUG button now switches: changes made after 2026-11-19.
        internal static bool Debug => Enabled && PsychicPelletFastMode.Enabled;
    }
}
