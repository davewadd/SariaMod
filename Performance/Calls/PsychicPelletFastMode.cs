namespace SariaMod.Diagnostics
{
    // Live A/B switch, left-click on the right-side DEBUG button
    // (NetworkProfilerUIPanel). Right-click (packet inspector) is separate.
    // What it switched before is permanent now, on both sides of the button:
    // the work of 2026-11-04 to 11-07 since 11-19 (ThermalRework.Enabled), the
    // work of 2026-11-19 and 11-20 since 11-21 (ThermalRework.Second), and the
    // work of 2026-11-21 since that day's recordings (ThermalRework.Third; the
    // user: "keep the parts we need"). See ThermalRework.cs, and Learning/Performance
    // for the earlier pellet, barrier and water work.
    // What it switches now (ThermalRework.Debug), since 2026-12-22:
    //  - plain solid tiles, the cave background and walls drawn in one go each, with
    //    the light and colors Terraria gives them (Tiles/TerrainRedraw/,
    //    Tiles/TileGlow/IceObjectSpriteRenderer.Walls.cs);
    //  - the coats of walls read on all processor cores, and no timing scope per
    //    coated sprite (IceObjectSpriteRenderer.cs);
    //  - the fire's and the frost's quads made by several cores (HeatMoltenTerrain.Shared.cs,
    //    HeatVisualDense.cs, IceTileSpriteRenderer.Gpu.cs), and the haze over hot ground
    //    sent in one buffer (HeatHazardFogRenderer.cs);
    //  - a heat sweep over a very large number of tiles shared between processor
    //    cores (HeatTileSweep.cs), and on a dedicated server every 15 ticks as elsewhere,
    //    not every tick (HeatVisualField.cs).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
