using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimension : ModItem
    {
        public override string Texture => "Terraria/Images/Item_" + ItemID.MagicMirror;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("TrainingDimension");
            Tooltip.SetDefault("Visit your personal Saria training course\nUse again to return to your previous world\nYour changes to the course are saved for this character\nSingle-player only");
        }

        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 28;
            Item.useTime = 45;
            Item.useAnimation = 45;
            Item.useStyle = ItemUseStyleID.HoldUp;
            Item.noMelee = true;
            Item.rare = ItemRarityID.Cyan;
        }

        public override bool CanUseItem(Player player) => !TrainingDimensionTravel.Busy && !player.dead;

        public override bool? UseItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer)
                TrainingDimensionTravel.Toggle(player);
            return true;
        }

        public override void AddRecipes() => CreateRecipe().Register();
    }
}
