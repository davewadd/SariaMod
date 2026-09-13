using Microsoft.Xna.Framework;
using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    /// <summary>
    /// A non-damaging animated wind puff used to dress large ice effects.
    /// Its projectile exists only to synchronize and draw the visual.
    /// </summary>
    public sealed class IcyWindVisual : ModProjectile
    {
        internal const int LifetimeTicks = 45;

        private const int FrameCount = 7;
        private const int FrameDuration = 5;
        private const float MinimumScale = 0.45f;
        private const float MaximumScale = 1.8f;

        public override string Texture => "SariaMod/Items/Sapphire/IcyWindVisual";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Icy Wind Visual");
            Main.projFrames[Projectile.type] = FrameCount;
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = 800;
        }

        public override void SetDefaults()
        {
            Projectile.width = 2;
            Projectile.height = 2;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = LifetimeTicks;
            Projectile.netImportant = true;
        }

        public override bool? CanDamage()
        {
            return false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            return false;
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        public override bool MinionContactDamage()
        {
            return false;
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;

            int elapsedTicks = Math.Max(0, LifetimeTicks - Projectile.timeLeft);
            Projectile.scale = MathHelper.Clamp(
                Projectile.ai[0] <= 0f ? 1f : Projectile.ai[0],
                MinimumScale,
                MaximumScale);
            Projectile.rotation = Projectile.ai[1] + GetRotationSpeed() * elapsedTicks;
            Projectile.frame = Math.Min(
                elapsedTicks / FrameDuration,
                FrameCount - 1);
        }

        private float GetRotationSpeed()
        {
            int turnIndex = Projectile.identity % 17;
            if (turnIndex < 0)
                turnIndex += 17;

            return (turnIndex - 8) * 0.006f;
        }

        public override Color? GetAlpha(Color lightColor)
        {
            float opacity = MathHelper.Clamp(Projectile.timeLeft / 12f, 0f, 1f);
            return Color.White * opacity;
        }
    }
}
