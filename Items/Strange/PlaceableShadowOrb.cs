using System.Collections.Generic;
using System.Reflection;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SariaMod.Items.Strange
{
    public class PlaceableShadowOrb : ModItem
    {
        private static TileObjectData registeredPlacementData;

        public override string Texture => "Terraria/Images/Item_" + ItemID.ShadowOrb;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Placeable Shadow Orb");
            Tooltip.SetDefault("Places a breakable Corruption Shadow Orb\nBreaking it gives normal loot and counts toward summoning the Eater of Worlds");
            RegisterPlacementData();
        }

        internal void RegisterPlacementData()
        {
            if (TileObjectData.GetTileData(TileID.ShadowOrbs, 0) != null)
                return;

            // In 1.4.3, the legacy PlaceTile path creates only one tile for an orb.
            // Supply its missing footprint so createTile uses TileObject placement
            // and the normal multiplayer placement packet instead.
            TileObjectData.newTile.CopyFrom(TileObjectData.Style2x2);
            // Keep the standard floor anchor: 1.4.3 cannot safely reject an
            // obstructed footprint with zero anchors. Native CheckOrb still
            // allows the orb to remain floating after its support is removed.
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.addTile(TileID.ShadowOrbs);
            registeredPlacementData = TileObjectData.GetTileData(TileID.ShadowOrbs, 0);
        }

        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 24;
            Item.maxStack = 999;
            Item.useTurn = true;
            Item.autoReuse = true;
            Item.useAnimation = 15;
            Item.useTime = 10;
            Item.useStyle = ItemUseStyleID.Swing;
            Item.consumable = true;
            Item.value = 0;
            Item.createTile = TileID.ShadowOrbs;
            Item.placeStyle = 0;
        }

        public override void Unload()
        {
            if (registeredPlacementData == null)
                return;

            // 1.4.3 preserves vanilla entries on mod unload and has no public
            // removal API. Restore only the entry this item registered.
            var tileData = (IList<TileObjectData>)typeof(TileObjectData)
                .GetField("_data", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            if (ReferenceEquals(tileData[TileID.ShadowOrbs], registeredPlacementData))
                tileData[TileID.ShadowOrbs] = null;
            registeredPlacementData = null;
        }
    }
}
