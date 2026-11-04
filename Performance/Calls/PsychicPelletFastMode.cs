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
    //  - the heated tile update reads a tile's terrain every tick only on
    //    screen, once per sweep off screen, and rolls for an ember before it
    //    reads the tile below; the visual states advance in place with a tick
    //    stamp marking the live ones (Tiles/TileGlow/HeatTileSweep.cs);
    //  - the heat tint on the map is one image refreshed every 8 ticks instead
    //    of a quad per heated tile per frame (UI/SariaMapAreas.cs);
    //  - the heat display field is built 320 px past the screen, the camera
    //    forces a rebuild only when the screen plus 160 px leaves that, and
    //    the screen's chunks are visited before the margin's (HeatVisualField.cs).
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
