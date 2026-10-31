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
            Tooltip.SetDefault("Automatically heals you to full below 50% health\nSaves you from fatal damage and restores health to just above 50%\nNo cooldown");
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
            player.GetModPlayer<FairyHealShardPlayer>().HealShardEquipped = true;
            if (!player.dead && player.statLife < player.statLifeMax2 / 2)
            {
                player.Heal(player.statLifeMax2 - player.statLife);
            }
        }
    }
}
