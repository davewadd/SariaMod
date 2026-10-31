using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SariaMod.SubWorlds
{
    internal static partial class TrainingDimensionCourse
    {
        internal static readonly Rectangle ExtensionArea = new Rectangle(887, 140, 189, 108);

        internal static bool ExtensionAreaIsEmpty()
        {
            for (int x = ExtensionArea.Left; x < ExtensionArea.Right; x++)
            for (int y = ExtensionArea.Top; y < ExtensionArea.Bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile || tile.WallType != 0 || tile.LiquidAmount != 0) return false;
            }
            return true;
        }

        internal static void BuildExtension()
        {
            // Keep the original exercise strip intact. This wing occupies only
            // the previously empty eastern area, including a catch floor.
            Wood(888, 246, 188, 2);
            Wood(888, 230, 21, 2);
            Wood(912, 226, 5, 1);
            Wood(922, 220, 4, 1);
            Platform(929, 947, 214);
            TrainingDimensionCabinLayout.Data.Place(940, 145);
            Platform(979, 983, 204);
            Wood(987, 195, 3, 1);
            Wood(997, 186, 4, 1);
            Wood(1007, 201, 3, 1);
            Platform(1018, 1024, 214);
            Wood(996, 230, 64, 2);
            House(1000, 1035, 216, true);
            Wood(1044, 225, 8, 1);
            Wood(1049, 221, 3, 1);
            Lamp(901, 229);
            Lamp(1055, 229);
            AddBookcases();
            for (int x = ExtensionArea.Left; x < ExtensionArea.Right; x++)
            for (int y = ExtensionArea.Top; y < ExtensionArea.Bottom; y++)
                if (x < 939 || x > 940 + TrainingDimensionCabinLayout.Data.Width
                    || y < 144 || y > 145 + TrainingDimensionCabinLayout.Data.Height)
                    WorldGen.SquareTileFrame(x, y, true);
        }

        internal static void AddBookcases()
        {
            PlaceCourseFurniture(616, 229, TileID.Bookcases, Style(ItemID.PearlwoodBookcase));
            PlaceCourseFurniture(1028, 229, TileID.Bookcases, Style(ItemID.PearlwoodBookcase));
            PlaceCourseFurniture(621, 229, TileID.MusicBoxes, Style(ItemID.MusicBoxOverworldDay));
            PlaceCourseFurniture(1020, 229, TileID.MusicBoxes, Style(ItemID.MusicBoxOverworldDay));
            if (!ModLoader.TryGetMod("SariaMod", out _)) return;
            int type = ModContent.TileType<Tiles.StrangeBookcase>();
            if (type < TileID.Count) return; // Standalone native fixtures have no mod tile registration.
            foreach (Point spot in new[] { new Point(269, 229), new Point(626, 229), new Point(981, 203), new Point(1009, 229) })
                PlaceCourseFurniture(spot.X, spot.Y, type);
        }

        internal static bool PlaceCourseFurniture(int x, int y, int type, int style = 0)
        {
            TileObjectData data = TileObjectData.GetTileData(type, style);
            if (data == null || data.FlattenAnchors) return false;
            int left = x - data.Origin.X, top = y - data.Origin.Y;
            if (left < 1 || top < 1 || left + data.Width >= Main.maxTilesX
                || top + data.Height >= Main.maxTilesY) return false;
            for (int column = left; column < left + data.Width; column++)
            for (int row = top; row < top + data.Height; row++)
                if (Main.tile[column, row].HasTile) return false;
            return TileObject.CanPlace(x, y, type, style, 1, out TileObject placement)
                && TileObject.Place(placement);
        }
    }
}
