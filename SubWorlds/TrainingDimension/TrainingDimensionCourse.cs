using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal static partial class TrainingDimensionCourse
    {
        internal const int Version = 5;
        internal const int Width = 4200;
        internal const int Height = 800;
        internal const int Floor = 230;
        private static readonly int[] UnevenSurface = { 227, 227, 228, 228, 229, 230, 230, 231, 231, 232,
            232, 231, 230, 230, 229, 228, 228, 228, 229, 229, 230, 231,
            231, 230, 229, 229, 228, 227, 227, 228, 229, 230, 230, 230 };
        internal static Vector2 PlayerEntrance => new Vector2(260 * 16, Floor * 16 - 42);
        internal static Vector2 Point(int x, int y) => new Vector2(x * 16 + 8, y * 16 + 8);

        internal static void Build()
        {
            // CreateNewWorld already clears the world. The vanilla Reset pass
            // additionally chooses ocean/dungeon positions that require a full-sized world.
            Liquid.ReInit();
            WorldGen.SetupStatueList();
            WorldGen.gen = true;
            WorldGen.noTileActions = true;
            Main.worldID = WorldGen.genRand.Next(int.MaxValue);
            WorldGen.RandomizeTreeStyle();
            WorldGen.RandomizeCaveBackgrounds();
            WorldGen.RandomizeBackgrounds(WorldGen.genRand);
            WorldGen.RandomizeMoonState();
            WorldGen.TreeTops.CopyExistingWorldInfoForWorldGeneration();
            WorldGen.SavedOreTiers.Copper = TileID.Copper;
            WorldGen.SavedOreTiers.Iron = TileID.Iron;
            WorldGen.SavedOreTiers.Silver = TileID.Silver;
            WorldGen.SavedOreTiers.Gold = TileID.Gold;
            Main.slimeRainTime = -216000;
            Main.cloudBGActive = 0;
            Main.worldSurface = 420;
            Main.rockLayer = 620;
            Main.spawnTileX = 260;
            Main.spawnTileY = Floor;
            Main.dungeonX = 1120;
            Main.dungeonY = 450;
            Main.dayTime = true;
            Main.time = 27000;
            Main.raining = false;
            Main.rainTime = 0;
            Main.maxRaining = 0;
            Main.windSpeedCurrent = 0;
            Main.windSpeedTarget = 0;
            Main.hardMode = false;
            Main.bloodMoon = false;
            Main.eclipse = false;

            // Only the exercise strip is built. Native terrain passes never run.
            Wood(250, Floor, 247, 2);
            Wood(576, Floor, 204, 2);
            Wood(829, Floor, 55, 2);

            House(250, 274, 222, false);
            for (int x = 286; x < 330; x += 14)
                Lamp(x, Floor - 1);

            // Steps, a half block, and slopes share a continuous ground strip.
            for (int step = 0; step < 4; step++)
                Wood(336 + step * 5, Floor - step - 1, 5, step + 1);
            UnevenTerrain();

            Wood(395, Floor - 4, 21, 1);
            Door(406, Floor);
            Wood(422, Floor - 5, 17, 1);
            Wood(431, Floor - 4, 3, 1);

            // An upper platform and a lower corridor with a drop opening.
            Platform(448, 477, 221);
            Wood(448, 225, 21, 1);
            Wood(448, 226, 1, 4);
            Platform(471, 476, 225);

            // Raised openings and ledges above a catch floor.
            Wood(497, 246, 80, 2);
            Wood(501, 230, 6, 16);
            Wood(516, 226, 7, 20);
            Wood(534, 220, 7, 26);
            Wood(551, 226, 7, 20);
            Wood(567, 230, 7, 16);
            Wood(516, 222, 7, 1);

            House(592, 635, 217, true);
            ForestPatch(643, 677);
            Lamp(688, Floor - 1);
            Lamp(717, Floor - 1);
            Wood(739, 222, 1, 8);
            Lamp(756, Floor - 1);

            BuildDryPoolConnector();
            ForestPatch(843, 882);
            BuildExtension();
            BuildCastleWing();
            BuildExpandedCourse(0, false);

            for (int x = 249; x <= 885; x++)
            for (int y = 215; y <= 248; y++)
                WorldGen.SquareTileFrame(x, y, true);
            LinkHouseTeleporter();
        }

        private static void Wood(int x, int y, int width, int height)
        {
            for (int column = x; column < x + width; column++)
            for (int row = y; row < y + height; row++)
            {
                Tile tile = Main.tile[column, row];
                tile.ClearEverything();
                tile.HasTile = true;
                tile.TileType = TileID.Pearlwood;
            }
        }

        private static int Style(int itemType)
        {
            var item = new Item();
            item.SetDefaults(itemType);
            return item.placeStyle;
        }

        private static void Platform(int left, int right, int y)
        {
            int style = Style(ItemID.PearlwoodPlatform);
            for (int x = left; x <= right; x++)
                WorldGen.PlaceTile(x, y, TileID.Platforms, true, true, -1, style);
        }

        private static void Door(int x, int floor)
        {
            for (int y = floor - 3; y < floor; y++)
                Main.tile[x, y].ClearTile();
            WorldGen.PlaceTile(x, floor - 1, TileID.ClosedDoor, true, false, -1, Style(ItemID.PearlwoodDoor));
        }

        private static void House(int left, int right, int roof, bool upstairs)
        {
            Wood(left, roof, right - left + 1, 1);
            Wood(left, roof + 1, 1, Floor - roof - 1);
            Wood(right, roof + 1, 1, Floor - roof - 1);
            for (int x = left + 1; x < right; x++)
            for (int y = roof + 1; y < Floor; y++)
                Main.tile[x, y].WallType = WallID.Pearlwood;
            Door(left, Floor);
            Door(right, Floor);
            WorldGen.PlaceChest(left + 6, Floor - 1, TileID.Containers, false, Style(ItemID.PearlwoodChest));
            if (upstairs)
            {
                Platform(left + 13, right - 3, 224);
                WorldGen.PlaceChest(left + 21, 223, TileID.Containers, false, Style(ItemID.PearlwoodChest));
                WorldGen.PlaceTile(left + 13, Floor - 1, TileID.Tables, true, false, -1, Style(ItemID.PearlwoodTable));
                WorldGen.PlaceTile(left + 16, Floor - 1, TileID.Chairs, true, false, -1, Style(ItemID.PearlwoodChair));
            }
            Lamp(left + 3, Floor - 1);
            Lamp(right - 3, Floor - 1);
        }

        private static void Lamp(int x, int y) => WorldGen.PlaceTile(x, y, TileID.Torches, true);

        private static void ForestPatch(int left, int right)
        {
            for (int x = left; x <= right; x++)
            {
                for (int y = Floor; y < Floor + 5; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.ClearEverything();
                    tile.HasTile = true;
                    tile.TileType = y == Floor ? TileID.Grass : TileID.Dirt;
                }
                if (x % 9 == 0)
                    WorldGen.GrowTree(x, Floor);
            }
        }

        private static void UnevenTerrain()
        {
            int[] surface = UnevenSurface;
            for (int i = 0; i < surface.Length; i++)
            {
                int x = 356 + i;
                for (int y = 226; y <= 239; y++)
                    Main.tile[x, y].ClearEverything();
                for (int y = surface[i]; y <= 237; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.HasTile = true;
                    tile.TileType = y == surface[i] ? TileID.Grass : TileID.Dirt;
                }
                Tile top = Main.tile[x, surface[i]];
                if (i > 0 && i + 1 < surface.Length)
                {
                    if (surface[i + 1] > surface[i]) top.Slope = SlopeType.SlopeDownLeft;
                    else if (surface[i - 1] > surface[i]) top.Slope = SlopeType.SlopeDownRight;
                    else if (i % 5 == 0) top.IsHalfBlock = true;
                }
            }
        }

        internal static int RestoreLegacyGroundSlopes()
        {
            int changed = 0;
            for (int i = 1; i + 1 < UnevenSurface.Length; i++)
            {
                bool dropsRight = UnevenSurface[i + 1] > UnevenSurface[i];
                bool dropsLeft = UnevenSurface[i - 1] > UnevenSurface[i];
                if (!dropsRight && !dropsLeft) continue;
                Tile tile = Main.tile[356 + i, UnevenSurface[i]];
                SlopeType previous = dropsRight ? SlopeType.SlopeDownRight : SlopeType.SlopeDownLeft;
                if (!tile.HasTile || tile.TileType != TileID.Grass || tile.Slope != previous
                    || tile.IsHalfBlock || tile.WallType != 0 || tile.TileColor != 0 || tile.WallColor != 0
                    || tile.LiquidAmount != 0 || tile.RedWire || tile.GreenWire || tile.BlueWire || tile.YellowWire
                    || tile.HasActuator || tile.IsActuated) continue;
                tile.Slope = dropsRight ? SlopeType.SlopeDownLeft : SlopeType.SlopeDownRight;
                changed++;
            }
            return changed;
        }
    }
}
