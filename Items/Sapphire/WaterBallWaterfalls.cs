using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterBallWaterfalls : ModSystem
    {
        public override void Load()
        {
            if (Main.dedServ) return;
            // Only waterfall traversal needs the virtual liquid amounts. Terrain
            // lighting and the ordinary tile-liquid renderer still read the map.
            IL.Terraria.WaterfallManager.DrawWaterfall += WaterBallLiquidReads.PatchReads;
        }

        public override void Unload()
        {
            IL.Terraria.WaterfallManager.DrawWaterfall -= WaterBallLiquidReads.PatchReads;
        }
    }
}
