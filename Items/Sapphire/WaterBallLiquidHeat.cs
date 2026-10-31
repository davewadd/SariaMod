using SariaMod.Buffs;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class WaterBallLiquidSystem
    {
        internal static bool IsCoolingLiquid(Terraria.Entity entity)
        {
            // Use the engine's body probe for both map and projectile water.
            // Preserve its shared honey result for the caller's own liquid update.
            bool honey = Collision.honey;
            try
            {
                return Collision.WetCollision(entity.position, entity.width, entity.height)
                    && !Collision.LavaCollision(entity.position, entity.width, entity.height);
            }
            finally { Collision.honey = honey; }
        }

        private static void AddPlayerBuff(On.Terraria.Player.orig_AddBuff original, Player player,
            int type, int time, bool quiet, bool foodHack)
        {
            if (type == ModContent.BuffType<Burning2>() && IsCoolingLiquid(player))
            {
                WaterBallLiquidDiagnostics.ObserveHeatProtection(player, true);
                return;
            }
            original(player, type, time, quiet, foodHack);
        }

        private static void AddNpcBuff(On.Terraria.NPC.orig_AddBuff original, NPC npc,
            int type, int time, bool quiet)
        {
            if (type == ModContent.BuffType<Burning2>() && IsCoolingLiquid(npc))
            {
                WaterBallLiquidDiagnostics.ObserveHeatProtection(npc, true);
                return;
            }
            original(npc, type, time, quiet);
        }
    }
}
