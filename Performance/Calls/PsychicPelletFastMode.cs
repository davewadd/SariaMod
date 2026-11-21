namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // What it switched before is permanent now, on both sides of the button:
    // the work of 2026-11-04 to 11-07 since 11-19 (ThermalRework.Enabled), and
    // the work of 2026-11-19 and 11-20 since 11-21 (ThermalRework.Second; the
    // user, after the 11-20 recording: "if they are [better] then lets keep
    // these"). See ThermalRework.cs, and Learning/Performance for the earlier
    // pellet, barrier and water work.
    // The switch now covers (2026-11-21, all through ThermalRework.Debug; the user:
    // "the ice effect needs to be really optimized because right now it does not
    // mix well with the other effects at all"):
    //  - where heat meets frost, the frost records are split into their twelfths
    //    once a cycle instead of all read every tick, and the heat around them is
    //    kept in arrays for the cycle instead of worked out again every tick
    //    (Tiles/TileGlow/IceArtworkHeatInteraction.cs, ThermalArtworkAuthority.cs);
    //  - the frost on terrain is drawn by the graphics card: its quads are made once
    //    per frost picture with both pictures' opacities, and the shader blends them
    //    (Tiles/TileGlow/IceTileSpriteRenderer.Gpu.cs, Effects/IceFrostTerrain.fx);
    //  - the frost picture reads the frost records once a cycle instead of three
    //    times, keeps each tile where it is stored instead of copying it out and
    //    back, and works out the material corners from one list of opacities
    //    (Tiles/TileGlow/IceFrostStaging.cs). The picture is the same;
    //  - frost, heat and psychic coats on walls: the lookup after Terraria draws a
    //    wall reuses the one before it, the batch checks are made once per wall pass,
    //    and trees, grass and vines reuse a tile's lookup within a frame; these are
    //    counted instead of timed (Tiles/TileGlow/IceObjectSpriteRenderer.cs);
    //  - the psychic surface is drawn by the graphics card: on the same refresh the
    //    tiles become quads with their coverage at the corners, and the fire glow's
    //    shader colors them every frame, with no cached image
    //    (Tiles/TileGlow/PsychicFieldTileVisuals.Gpu.cs, Effects/HeatMoltenTerrain.fx).
    // And since the second 2026-11-21 recording (the user: "identify where these extra
    // hikes are coming from and lets go for some more major changes"):
    //  - the fire's periodic work waits up to two frames for a draw where Terraria
    //    redraws neither its tiles nor its walls: the heat publish, the artwork
    //    restart and the bands (HeatVisualSweep.cs), and the graphics card rebuild,
    //    whose blend then runs from the build (HeatMoltenTerrain.Gpu.cs,
    //    TerrariaRedrawRhythm.cs);
    //  - the fire's heat texture holds one value per tile and the card blends them,
    //    instead of the CPU working out four corner values per tile;
    //  - the frost picture's three heaviest steps wait the same way, so a picture
    //    takes 8 ticks and its blend spans 8 (IceFrostStaging.cs, TileGlowManager.cs);
    //  - the psychic surface refreshes on the two frames of four with no redraw
    //    (PsychicFieldTileVisuals.Cache.cs).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
