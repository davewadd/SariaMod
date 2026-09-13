using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallGlobalNPC : GlobalNPC
    {
        public override bool InstancePerEntity => true;

        private bool wasInsideWaterBall;

        public override void OnSpawn(NPC npc, IEntitySource source)
        {
            wasInsideWaterBall = false;
        }

        public override bool PreAI(NPC npc)
        {
            if (!npc.active)
            {
                wasInsideWaterBall = false;
                return true;
            }

            bool insideWaterBall = WaterBall.IsInsideAnyWaterBall(npc.Hitbox);
            if (insideWaterBall && !wasInsideWaterBall)
            {
                WaterBall.PlayWaterEntryEffects(new Microsoft.Xna.Framework.Vector2(
                    npc.Center.X,
                    npc.position.Y + npc.height));
            }
            wasInsideWaterBall = insideWaterBall;

            if (insideWaterBall)
            {
                npc.wet = true;
                npc.wetCount = 10;
            }

            return true;
        }
    }
}
