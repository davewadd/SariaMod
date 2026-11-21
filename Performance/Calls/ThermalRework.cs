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

        // The second round, on the DEBUG button on 2026-11-19 and 11-20 and kept
        // on 11-21 after the 11-20 recording (fire and psychic at about 40,000
        // heated tiles: 50.5 fps with it, 44.7 without):
        //  - the heat glow covers everything the walk reaches, a fully zoomed out
        //    screen included, instead of 4,096 cells (HeatVisualSweep.cs,
        //    HeatVisualDense.cs), and the graphics card draws it
        //    (HeatMoltenTerrain.Gpu.cs, Effects/HeatMoltenTerrain.fx);
        //  - plain heated tiles buried two deep or more are drawn by the graphics
        //    card instead of by Terraria's tile redraw (HeatMoltenTerrain.Native.cs);
        //  - a smoothly lit full tile is one quad instead of four in the fire,
        //    psychic and frost surfaces (TileMaterialDraw.TryDrawSmooth), the fire's
        //    pink turn is in whole numbers, and the psychic surface is not rendered
        //    when fire or ice has taken every psychic tile in view;
        //  - a sprite or wall that frost or heat coats keeps that coat at full
        //    strength under psychic, the one coat carrying the pink turn
        //    (IceObjectSpriteRenderer.cs, Effects/IceObjectFrost.fx);
        //  - where heat meets frost, a twelfth of the frost records is checked per
        //    tick instead of all of them every twelfth (ThermalArtworkAuthority.cs).
        // Like Enabled, only the harnesses turn it off, to compare it with before.
        internal static bool SecondEnabled { get; private set; } = true;

        internal static void ToggleSecond() => SecondEnabled = !SecondEnabled;

        internal static bool Second => Enabled && SecondEnabled;

        // The third round, on the DEBUG button through 2026-11-21 and kept after the
        // recordings that day (fire, ice and psychic together: 56 to 60 fps with it,
        // 50 to 55 without; and no fire rebuild on a tile redraw frame in 2,250):
        //  - where heat meets frost, the frost records are split once a cycle and the
        //    heat around them kept in arrays (IceArtworkHeatInteraction.cs,
        //    ThermalArtworkAuthority.cs);
        //  - the graphics card draws the terrain frost (IceTileSpriteRenderer.Gpu.cs)
        //    and the psychic surface (PsychicFieldTileVisuals.Gpu.cs);
        //  - the frost picture reads its records once a cycle, in place (IceFrostStaging.cs);
        //  - wall and object coats reuse their lookups (IceObjectSpriteRenderer.cs);
        //  - the fire's, frost's and psychic surface's periodic work waits for a frame
        //    where Terraria redraws neither tiles nor walls (TerrariaRedrawRhythm.cs),
        //    and the fire's heat texture holds one value per tile (HeatMoltenTerrain.Gpu.cs).
        // Like the others, only the harnesses turn it off, to compare it with before.
        internal static bool ThirdEnabled { get; private set; } = true;

        internal static void ToggleThird() => ThirdEnabled = !ThirdEnabled;

        internal static bool Third => Second && ThirdEnabled;

        // What the DEBUG button now switches: changes made after the 2026-11-21 recordings.
        internal static bool Debug => Third && PsychicPelletFastMode.Enabled;
    }
}
