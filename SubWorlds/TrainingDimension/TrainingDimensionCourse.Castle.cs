using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod.SubWorlds
{
    internal static partial class TrainingDimensionCourse
    {
        internal static readonly Rectangle CastleArea = new Rectangle(1076, 110, 1134, 292);
        internal const int CastleLeft = 1200;
        internal const int CastleTop = 120;

        internal static bool CastleAreaIsEmpty()
        {
            for (int x = CastleArea.Left; x < CastleArea.Right; x++)
            for (int y = CastleArea.Top; y < CastleArea.Bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile || tile.WallType != 0 || tile.LiquidAmount != 0) return false;
            }
            return true;
        }

        internal static void BuildCastleWing()
        {
            TrainingDimensionCastleLayout.Data.Place(CastleLeft, CastleTop);
            Wood(1076, 230, 14, 2);
            Wood(1090, 220, 99, 65);
            // Two opposing L bends and a long descent. The entrance is three
            // tiles high; inside turns widen to allow a real player-sized body.
            ClearPassage(1090, 227, 30, 3);
            ClearPassage(1115, 227, 5, 22);
            ClearPassage(1115, 245, 30, 4);
            ClearPassage(1140, 235, 5, 14);
            ClearPassage(1140, 235, 35, 4);
            ClearPassage(1170, 235, 5, 48);
            ClearPassage(1170, 279, 19, 4);
            Platform(1115, 1119, 231);
            Platform(1170, 1174, 251);
            Platform(1170, 1174, 265);
            Wood(1189, 283, CastleLeft - 1189, 1);
            Wood(1076, 398, 1134, 2);
            foreach (Point light in new[] { new Point(1102, 228), new Point(1118, 246),
                new Point(1154, 237), new Point(1173, 263), new Point(1184, 281) })
                Lamp(light.X, light.Y);
            AddCastleReadingSpots();
            for (int x = CastleArea.Left; x < CastleArea.Right; x++)
            for (int y = CastleArea.Top; y < CastleArea.Bottom; y++)
                if (x < CastleLeft - 1 || x > CastleLeft + TrainingDimensionCastleLayout.Data.Width
                    || y < CastleTop - 1 || y > CastleTop + TrainingDimensionCastleLayout.Data.Height)
                    WorldGen.SquareTileFrame(x, y, true);
        }

        private static void ClearPassage(int left, int top, int width, int height)
        {
            for (int x = left; x < left + width; x++)
            for (int y = top; y < top + height; y++)
            {
                Main.tile[x, y].ClearTile();
                Main.tile[x, y].WallType = WallID.Pearlwood;
            }
        }

        internal static void AddCastleReadingSpots()
        {
            PlaceCourseFurniture(1360, 248, TileID.Bookcases, Style(ItemID.PearlwoodBookcase));
            PlaceCourseFurniture(1375, 261, TileID.MusicBoxes, Style(ItemID.MusicBoxOverworldDay));
            if (Terraria.ModLoader.ModLoader.TryGetMod("SariaMod", out _))
                PlaceCourseFurniture(1356, 248, Terraria.ModLoader.ModContent.TileType<Tiles.StrangeBookcase>());
        }
    }
}
