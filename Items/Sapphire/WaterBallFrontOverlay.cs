using Microsoft.Xna.Framework;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public class WaterBallFrontOverlay : WaterBallVisualLayer
    {
        public override string Texture => "SariaMod/Items/Sapphire/WaterBall";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Water Ball Front Overlay");
            Main.projFrames[Projectile.type] = 4;
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = 88;
            Projectile.height = 88;
            Projectile.netImportant = true;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = WaterBall.LifetimeTicks;
            Projectile.hide = true;
        }

        public override bool? CanDamage() => false;

        public override bool? CanCutTiles() => false;

        public override bool MinionContactDamage() => false;

        public override bool? CanHitNPC(NPC target) => false;

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
        }

        public override void AI()
        {
            if (TryGetParent(out Projectile parent))
                SynchronizeWithParent(parent);
        }

        protected override void ApplyParentAppearance(Projectile parent)
        {
            Projectile.frame = parent.frame;

            float pulseBrightness = WaterBall.GetWaterBallPulseBrightness(
                parent,
                0.8f);
            float opacity = MathHelper.Clamp(
                0.5f * pulseBrightness,
                0f,
                1f);
            Projectile.alpha = 255 - (int)(opacity * 255f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            return false;
        }
    }
}
