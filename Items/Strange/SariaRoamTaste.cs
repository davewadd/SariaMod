using Terraria.ID;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// What the different forms make of their surroundings. It follows the places that already strengthen or weaken them
    /// (SariaCombatExtensions.SariaBiomeEffectivness): rain makes water and electricity stronger, and a ghost does not get wet.
    /// </summary>
    internal static class SariaRoamTaste
    {
        internal const int Psychic = 0, Water = 1, Fire = 2, Electric = 3, Rock = 4, Insect = 5, Ghost = 6;

        internal static bool MindsRain(int form) => form is not (Water or Electric or Ghost);
        internal static bool LikesWater(int form) => form == Water;

        /// <summary>How much a thing interests her, 0 = not at all.</summary>
        internal static float InterestIn(int tile, int form) => tile switch
        {
            TileID.Campfire or TileID.Fireplace => form switch { Fire => 15f, Water or Insect => 0f, _ => 10f },
            TileID.Heart => 12f,
            TileID.ChristmasTree => 13f,
            TileID.MusicBoxes => 10f,
            TileID.FishBowl => form == Water ? 14f : form == Fire ? 0f : 9f,
            TileID.Sunflower or TileID.BloomingHerbs or TileID.DyePlants => form switch { Insect => 15f, Fire or Ghost => 0f, _ => 9f },
            TileID.Bookcases => form == Psychic ? 13f : 8f,
            TileID.Pianos => 8f,
            TileID.Containers or TileID.Containers2 or TileID.GrandfatherClocks or TileID.Statues => 6f,
            TileID.Painting3X3 or TileID.Painting4X3 or TileID.Painting6X4 => 6f,
            TileID.Tombstones => form == Ghost ? 14f : 4f,
            TileID.Crystals or TileID.ExposedGems => form == Rock ? 14f : 8f,
            TileID.DemonAltar or TileID.ShadowOrbs => form == Ghost ? 10f : 0f,
            _ => 0f,
        };
    }
}
