using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    public sealed class TrainingDimensionInputCapture : GlobalItem
    {
        public override bool CanUseItem(Item item, Player player) => player.whoAmI != Main.myPlayer
            || !TrainingDimensionOverlay.BlocksMouse;
    }
}
