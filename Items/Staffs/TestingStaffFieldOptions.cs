namespace SariaMod.Items.Strange
{
    internal static class TestingStaffFieldOptions
    {
        internal static bool Visible => TestingStaffUISystem.SelectedProjectileIndex is 19 or 20;
        internal static int Spirits = 240;
        internal static byte Team;
        internal static int Spacing = 900;
        internal static readonly string[] TeamNames = { "Neutral", "Red", "Green", "Blue", "Yellow", "Pink" };
        // Tile effects a staff barrier applies to the ground in its radius, any
        // mix. Changing it also changes this player's placed test barriers.
        internal const byte FireTiles = 1, IceTiles = 2, PsychicTiles = 4, AllTiles = 7;
        internal static byte TileEffects = PsychicTiles;
        internal static readonly string[] TileEffectNames = { "Fire tiles", "Ice tiles", "Psychic tiles" };
        internal static byte TileEffectBit(int index) => (byte)(1 << index);
    }
}
