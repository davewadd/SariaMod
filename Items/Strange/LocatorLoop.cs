using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public class LocatorLoop : ModProjectile
    {
        internal const float OrbitRadius = 64f;
        private const int OrbitTicks = 120;
        private readonly LocatorShimmerVisuals shimmerVisuals = new LocatorShimmerVisuals();
        public override void Kill(int timeLeft) => shimmerVisuals.Clear();

        public override string Texture => "SariaMod/Items/Strange/Locator";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Psychic Locator Loop");
            ProjectileID.Sets.TrailingMode[Type] = 0;
            ProjectileID.Sets.TrailCacheLength[Type] = 100;
        }

        public override void SetDefaults()
        {
            Projectile.width = 100;
            Projectile.height = 100;
            Projectile.netImportant = true;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.ignoreWater = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.extraUpdates = 1;
            Projectile.timeLeft = 60 * 20 * (Projectile.extraUpdates + 1);
        }

        public override bool? CanDamage() => false;
        public override bool? CanCutTiles() => false;
        public override bool ShouldUpdatePosition() => false;

        public override void AI()
        {
            Vector2 previousCenter = Projectile.Center;
            Projectile.rotation = MathHelper.WrapAngle(Projectile.rotation
                + MathHelper.TwoPi / (OrbitTicks * (Projectile.extraUpdates + 1)));
            Projectile.Center = new Vector2(Projectile.ai[0], Projectile.ai[1])
                + Projectile.rotation.ToRotationVector2() * OrbitRadius;
            Projectile.velocity = Projectile.Center - previousCenter;
            shimmerVisuals.Update(Projectile);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(Projectile.rotation);
            writer.Write(Projectile.timeLeft);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            Projectile.rotation = reader.ReadSingle();
            Projectile.timeLeft = reader.ReadInt32();
        }

        public override bool PreDraw(ref Color lightColor)
        {
            shimmerVisuals.Draw(Projectile);
            return false;
        }
    }
}
