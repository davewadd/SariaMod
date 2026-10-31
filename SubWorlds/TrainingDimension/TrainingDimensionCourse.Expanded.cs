using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal static partial class TrainingDimensionCourse
    {
        internal const int OasisLeft = 3470;
        internal const int OasisTop = 205;
        internal const int AllExpandedAreas = (1 << 6) - 1;
        internal static readonly Rectangle[] ExpandedAreas =
        {
            new Rectangle(2210, 176, 110, 224),
            new Rectangle(2320, 190, 320, 114),
            new Rectangle(2640, 190, 172, 114),
            new Rectangle(2812, 190, 302, 114),
            new Rectangle(3114, 176, 298, 128),
            new Rectangle(3412, 175, 460, 129)
        };

        private static readonly TrainingDimensionSchematic.Cell EmptyCourseCell =
            new TrainingDimensionSchematic.Cell(-1, 0, 0, 0, 0, 0, 0, 0, 0, ' ');

        internal static bool ExpandedAreaIsEmpty(int index)
        {
            Rectangle area = ExpandedAreas[index];
            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++)
                if (!EmptyCourseCell.Matches(Main.tile[x, y])) return false;
            foreach (Chest chest in Main.chest)
                if (chest != null && area.Contains(chest.x, chest.y)) return false;
            foreach (Sign sign in Main.sign)
                if (sign != null && area.Contains(sign.x, sign.y)) return false;
            foreach (Point16 position in TileEntity.ByPosition.Keys)
                if (area.Contains(position.X, position.Y)) return false;
            return true;
        }

        internal static int BuildExpandedCourse(int completedAreas, bool preserveExisting)
        {
            for (int index = 0; index < ExpandedAreas.Length; index++)
            {
                int flag = 1 << index;
                if ((completedAreas & flag) != 0 || preserveExisting && !ExpandedAreaIsEmpty(index)) continue;
                switch (index)
                {
                    case 0:
                        Wood(2210, 398, 110, 2);
                        Platform(2220, 2237, 350);
                        Platform(2250, 2267, 302);
                        Platform(2280, 2297, 258);
                        break;
                    case 1:
                        Wood(2320, 230, 320, 3);
                        for (int x = 2340; x < 2640; x += 64) Lamp(x, 229);
                        break;
                    case 2:
                        FillPearlwoodProfile(2640, 2675, 230, 241);
                        FillPearlwoodProfile(2676, 2703, 229, 241);
                        FillPearlwoodProfile(2704, 2731, 227, 241);
                        FillPearlwoodProfile(2732, 2759, 224, 241);
                        FillPearlwoodProfile(2760, 2787, 220, 241);
                        FillPearlwoodProfile(2788, 2811, 230, 241);
                        break;
                    case 3:
                        for (int x = 2812; x <= 3113; x++)
                        {
                            int floor = x >= 2861 && x <= 2868 ? 238
                                : x >= 2925 && x <= 2948 ? 254
                                : x >= 3001 && x <= 3040 ? 274 : 230;
                            Wood(x, floor, 1, 278 - floor);
                        }
                        break;
                    case 4:
                        Wood(3114, 288, 298, 3);
                        Wood(3114, 246, 82, 4);
                        Wood(3216, 236, 28, 4);
                        Wood(3270, 218, 6, 5);
                        Wood(3304, 250, 32, 4);
                        Wood(3360, 270, 52, 4);
                        break;
                    case 5:
                        BuildNaturalOasis();
                        break;
                }
                FrameExpandedTerrain(ExpandedAreas[index]);
                completedAreas |= flag;
            }
            return completedAreas;
        }

        private static void FillPearlwoodProfile(int left, int right, int floor, int bottom) =>
            Wood(left, floor, right - left + 1, bottom - floor);

        private static void BuildNaturalOasis()
        {
            NaturalShore(3412, OasisLeft - 1, 233);
            NaturalShore(OasisLeft + TrainingDimensionOasisLayout.Data.Width, 3871, 232);
            int bottom = OasisTop + TrainingDimensionOasisLayout.Data.Height;
            for (int x = OasisLeft; x < OasisLeft + TrainingDimensionOasisLayout.Data.Width; x++)
            for (int y = bottom; y < 301; y++)
            {
                Tile tile = Main.tile[x, y];
                tile.ClearEverything();
                tile.HasTile = true;
                tile.TileType = TileID.Sandstone;
            }
            TrainingDimensionOasisLayout.Data.Place(OasisLeft, OasisTop);
        }

        private static void NaturalShore(int left, int right, int floor)
        {
            for (int x = left; x <= right; x++)
            for (int y = floor; y < 301; y++)
            {
                Tile tile = Main.tile[x, y];
                tile.ClearEverything();
                tile.HasTile = true;
                tile.TileType = y < floor + 3 ? TileID.Sand : TileID.Sandstone;
            }
        }

        private static void FrameExpandedTerrain(Rectangle area)
        {
            var oasis = new Rectangle(OasisLeft, OasisTop,
                TrainingDimensionOasisLayout.Data.Width, TrainingDimensionOasisLayout.Data.Height);
            for (int x = area.Left; x < area.Right; x++)
            for (int y = area.Top; y < area.Bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (!tile.HasTile || Main.tileFrameImportant[tile.TileType] || oasis.Contains(x, y)) continue;
                tile.TileFrameX = -1;
                tile.TileFrameY = -1;
                WorldGen.TileFrame(x, y, true, true);
            }
        }

        internal static void BuildDryPoolConnector() => Wood(779, 230, 51, 2);

        internal static int RestoreLegacyPoolConnector()
        {
            int restored = 0;
            for (int x = 779; x <= 829; x++)
            for (int y = 230; y <= 242; y++)
            {
                bool oldWood = y >= 241 || (x <= 780 || x >= 828) && y <= 241
                    || x >= 781 && x <= 789 && y >= 233 && y <= 240
                    || x >= 790 && x <= 798 && y >= 236 && y <= 240;
                bool oldWater = !oldWood && x >= 781 && x <= 827 && y >= 232 && y <= 240;
                TrainingDimensionSchematic.Cell before = EmptyCourseCell with
                {
                    Type = oldWood ? (short)TileID.Pearlwood : (short)-1,
                    Liquid = oldWater ? (byte)255 : (byte)0
                };
                Tile tile = Main.tile[x, y];
                if (!before.Matches(tile)) continue;
                TrainingDimensionSchematic.Cell after = EmptyCourseCell with
                {
                    Type = y <= 231 ? (short)TileID.Pearlwood : (short)-1
                };
                if (after.Matches(tile)) continue;
                after.Apply(tile);
                if (tile.HasTile)
                {
                    tile.TileFrameX = -1;
                    tile.TileFrameY = -1;
                    WorldGen.TileFrame(x, y, true, true);
                }
                restored++;
            }
            return restored;
        }
    }
}
