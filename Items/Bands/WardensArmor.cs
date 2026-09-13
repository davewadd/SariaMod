using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Bands
{
    public class WardensArmor : ModItem
    {
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Warden's Armor");
            Tooltip.SetDefault("Changes your vanity to melee Titanium armor with a Winter Cape, Squire's Shield, and Tattered Dragon Wings");
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.value = Terraria.Item.sellPrice(0, 0, 50, 0);
            Item.rare = ItemRarityID.Blue;
            Item.accessory = true;
            Item.vanity = true;
            Item.canBePlacedInVanityRegardlessOfConditions = true;
        }
    }
}
