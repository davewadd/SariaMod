using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterBallGlobalProjectile : GlobalProjectile
    {
        public override bool InstancePerEntity => true;

        private bool wasInsideWaterBall;

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            wasInsideWaterBall = false;
        }

        public override bool PreAI(Projectile projectile)
        {
            if (!projectile.active)
            {
                wasInsideWaterBall = false;
                return true;
            }

            if (WaterBall.ShouldIgnoreProjectileForWaterInteraction(projectile))
            {
                wasInsideWaterBall = false;
                return true;
            }

            bool insideWaterBall = WaterBall.IsInsideAnyWaterBall(projectile.Hitbox);
            if (insideWaterBall && !wasInsideWaterBall)
            {
                WaterBall.PlayWaterEntryEffects(new Microsoft.Xna.Framework.Vector2(
                    projectile.Center.X,
                    projectile.position.Y + projectile.height));
            }
            wasInsideWaterBall = insideWaterBall;

            if (insideWaterBall)
            {
                projectile.wet = true;
                projectile.wetCount = 10;
            }

            return true;
        }
    }
}
