using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // A straight enemy shot for the Testing Staff. Reflection owns its velocity
    // and allegiance afterward; this AI never turns it hostile again.
    public class BarrierTestBolt : ModProjectile
    {
        private bool initialized;
        public override string Texture => "Terraria/Images/Projectile_" + ProjectileID.DeathLaser;

        public override void SetStaticDefaults() => DisplayName.SetDefault("Barrier Test Bolt");

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 10;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.aiStyle = -1;
            Projectile.timeLeft = 300;
            Projectile.penetrate = 1;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
        }

        public override void AI()
        {
            if (!initialized)
            {
                initialized = true;
                if (Projectile.ai[0] == 1f)
                {
                    Projectile.hostile = false;
                    Projectile.friendly = true;
                    FlashBarrier.PlayReflectionFeedback(Projectile, Projectile.Fairy());
                }
            }
            if (Projectile.velocity.LengthSquared() > 0.001f)
                Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
        }
    }
}
