using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public class WaterBallFoamUnderlay : ModProjectile
    {
        private const int FrameSpeed = 11;
        private const int FadeCycleTicks = 180;

        public override string Texture => "SariaMod/Items/Sapphire/WaterBall Foam";

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Water Ball Foam Underlay");
            Main.projFrames[Projectile.type] = 9;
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

        public override void DrawBehind(
            int index,
            System.Collections.Generic.List<int> behindNPCsAndTiles,
            System.Collections.Generic.List<int> behindNPCs,
            System.Collections.Generic.List<int> behindProjectiles,
            System.Collections.Generic.List<int> overPlayers,
            System.Collections.Generic.List<int> overWiresUI)
        {
        }

        public override void AI()
        {
            int parentIndex = (int)Projectile.ai[0];
            if (!Main.projectile.IndexInRange(parentIndex))
            {
                Projectile.Kill();
                return;
            }

            Projectile parent = Main.projectile[parentIndex];
            if (!parent.active || !WaterBall.IsWaterBallProjectile(parent))
            {
                Projectile.Kill();
                return;
            }

            Projectile.position = parent.position;
            Projectile.velocity = Vector2.Zero;
            Projectile.rotation = parent.rotation + MathHelper.Pi;
            Projectile.scale = parent.scale;
            Projectile.gfxOffY = parent.gfxOffY;
            Projectile.timeLeft = parent.timeLeft;

            Projectile.frameCounter++;
            if (Projectile.frameCounter >= FrameSpeed)
            {
                Projectile.frameCounter = 0;
                Projectile.frame++;
                if (Projectile.frame >= Main.projFrames[Projectile.type])
                    Projectile.frame = 0;
            }

            float fadePhase = (float)(Main.GameUpdateCount % FadeCycleTicks) / FadeCycleTicks;
            float visibility = MathHelper.Lerp(
                0.2f,
                0.5f,
                0.5f + 0.5f * (float)System.Math.Sin(fadePhase * MathHelper.TwoPi));
            Projectile.alpha = 255 - (int)(visibility * 255f);
        }

        public override bool PreDraw(ref Color lightColor)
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

        public override bool? CanHitNPC(NPC target)
        {
            return false;
        }
    }
}
