namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // Everything the switch covered before 2026-11-19 is now permanent, on both
    // sides of the button (the user: "take the current optimizations and put them
    // in the base mod now and out of the debug button"): see ThermalRework.cs for
    // the heat, frost and coat work of 2026-11-04 to 11-07, and Learning/Performance
    // for the earlier pellet, barrier and water work.
    // The switch now covers (2026-11-19, all through ThermalRework.Debug):
    //  - a sprite or wall that frost or heat coats keeps that coat at full strength
    //    under psychic, the one coat carrying the pink turn, instead of a dimmed
    //    coat (Tiles/TileGlow/IceObjectSpriteRenderer.cs, Effects/IceObjectFrost.fx);
    //  - the fire glow is drawn by the graphics card (Tiles/TileGlow/HeatMoltenTerrain.Gpu.cs);
    //  - the heat glow covers everything the walk reaches, a fully zoomed out
    //    screen included, instead of 4,096 cells (Tiles/TileGlow/HeatVisualSweep.cs);
    //  - a smoothly lit full tile is one quad instead of four in the fire, psychic
    //    and frost surfaces (TileMaterialDraw.TryDrawSmooth), the fire's pink turn
    //    is done in whole numbers, and the psychic surface is not rendered when
    //    fire or ice has taken every psychic tile in view;
    //  - where heat meets frost, a twelfth of the frost records is checked per
    //    tick instead of all of them every twelfth (IceArtworkHeatInteraction.cs);
    //  - plain heated tiles buried two deep or more are drawn by the graphics card
    //    instead of by Terraria's tile redraw (HeatMoltenTerrain.Native.cs).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
