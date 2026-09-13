using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
namespace SariaMod.Items.Emerald
{
    public class HealShard : ModItem
    {
        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Living Green Shard");
            Tooltip.SetDefault("You should'nt even have this");
        }
        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 22;
            Item.maxStack = 1;
            Item.consumable = false;
            Item.value = Item.sellPrice(0, 30, 0, 0);
            Item.rare = ItemRarityID.Lime;
            Item.accessory = true;
        }
        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            if (!player.dead && player.statLife < player.statLifeMax2 / 2)
            {
                player.Heal(player.statLifeMax2 - player.statLife);
            }
        }
    }
}
