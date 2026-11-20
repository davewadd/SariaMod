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
    //  - a sprite that frost or heat coats keeps that coat at full strength under
    //    psychic, with a faint psychic coat over it for the pink turn, instead of
    //    a dimmed coat and no psychic coat (Tiles/TileGlow/IceObjectSpriteRenderer.cs);
    //  - the heat glow covers everything the walk reaches, a fully zoomed out
    //    screen included, instead of 4,096 cells (Tiles/TileGlow/HeatVisualSweep.cs);
    //  - further cost cuts listed in Learning/Performance/FormStressTest20261102.md
    //    under 2026-11-19.
    internal static class PsychicPelletFastMode
    {
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle() => Enabled = !Enabled;
    }
}
