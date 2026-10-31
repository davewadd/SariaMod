using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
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
        internal const int LifetimeTicks = 30;
        // IceBurst currently emits 69 gusts over its timed opening waves.
        // Keeping two complete bursts resident preserves ordinary visuals and
        // makes a third overlapping burst the point where limiting begins.
        internal const int MaximumConcurrentInstances = 2 * 69;

        private const int FrameCount = 7;
        private const int FrameDuration = 3;
        private const float MinimumScale = 0.45f;
        private const float MaximumScale = 1.8f;
        private const float BaseOpacity = 0.72f;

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
            Projectile.hide = true;
        }

        public override bool? CanDamage()
        {
            return false;
        }

        internal static bool TryReserveSpawnSlot()
        {
            if (Main.dedServ)
                return false;

            int activeCount = 0;
            int visualType = ModContent.ProjectileType<IcyWindVisual>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active || projectile.type != visualType)
                    continue;

                activeCount++;
                if (activeCount >= MaximumConcurrentInstances)
                    return false;
            }

            return true;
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
            Projectile.scale = GetVisualScale();
            Projectile.rotation = Projectile.ai[1] + GetRotationSpeed() * elapsedTicks;
            Projectile.frame = Math.Min(
                elapsedTicks / FrameDuration,
                FrameCount - 1);
        }

        private float GetVisualScale()
        {
            // Barrier gusts encode centered rendering with a negative scale.
            // Positive values retain the existing IceBurst rendering path.
            return MathHelper.Clamp(
                Projectile.ai[0] == 0f ? 1f : Math.Abs(Projectile.ai[0]),
                MinimumScale,
                MaximumScale);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Projectile.ai[0] >= 0f)
                return true;

            Texture2D texture = TextureAssets.Projectile[Projectile.type].Value;
            Rectangle frame = texture.Frame(1, FrameCount, 0, Projectile.frame);
            // The default draw origin uses the 2x2 projectile bounds. Anchor
            // this visual at the frame center used by the barrier's fit test.
            Main.EntitySpriteDraw(
                texture,
                Projectile.Center - Main.screenPosition,
                frame,
                Projectile.GetAlpha(lightColor),
                Projectile.rotation,
                frame.Size() * 0.5f,
                GetVisualScale(),
                SpriteEffects.None,
                0);
            return false;
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
            // Keep the gust visible across tile, projectile, and player layers.
            overPlayers.Add(index);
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
            return Color.White * (BaseOpacity * opacity);
        }
    }
}
