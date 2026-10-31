using System;
using Microsoft.Xna.Framework;
using SariaMod.Dusts;
using SariaMod.Items.Sapphire;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private bool swimmingVisualActive;
        private float swimmingVisualBlend;
        private int swimmingBubbleTimer;
        private bool swimmingSurfaceWasResting;
        private int swimmingSurfaceWobble;

        internal bool UseFormalSwimmingFeet => swimmingVisualActive;
        internal bool UseSwimmingIdleArms { get; private set; }

        private void UpdateSwimmingVisuals(bool grounded)
        {
            // Share the liquid-walking shoulder rule and the support result already
            // sampled by the feet effects. This never changes movement or frames.
            bool shouldersSubmerged = IsSubmergedToShoulders();
            bool surfaceResting = _linkCableManual && !grounded
                && Math.Abs(Projectile.velocity.Y) < 0.01f && IsAtSwimmingSurface(Projectile.position);
            if (surfaceResting && !swimmingSurfaceWasResting) swimmingSurfaceWobble = WaterSurfaceSettleTicks;
            else if (swimmingSurfaceWobble > 0) swimmingSurfaceWobble--;
            if (!surfaceResting) swimmingSurfaceWobble = 0;
            swimmingSurfaceWasResting = surfaceResting;
            UseSwimmingIdleArms = shouldersSubmerged && !Projectile.lavaWet;
            swimmingVisualActive = (Projectile.wet || surfaceResting) && !Projectile.lavaWet
                && !grounded && shouldersSubmerged;
            WaterBallLiquidDiagnostics.ObserveSariaSwimming(Projectile, shouldersSubmerged, grounded, swimmingVisualActive);
            swimmingVisualBlend = MathHelper.Lerp(swimmingVisualBlend,
                swimmingVisualActive ? 1f : 0f, 0.1f);
            if (swimmingVisualBlend < 0.001f) swimmingVisualBlend = 0f;

            if (!swimmingVisualActive)
            {
                swimmingBubbleTimer = 0;
                return;
            }
            if (Main.dedServ || Main.netMode == NetmodeID.Server) return;
            if (swimmingBubbleTimer > 0 && --swimmingBubbleTimer > 0) return;

            bool moving = Projectile.velocity.LengthSquared() > 0.0625f;
            swimmingBubbleTimer = (moving ? 12 : 28) + Main.rand.Next(-3, 4);

            float angle = Main.rand.NextFloat(MathHelper.TwoPi);
            float radius = Main.rand.NextFloat(0.65f, 1f);
            Vector2 position = Projectile.Center + new Vector2(
                (float)Math.Cos(angle) * Projectile.width * 0.42f,
                (float)Math.Sin(angle) * Projectile.height * 0.42f) * radius;
            if (!WaterBallLiquidSystem.TryGetLiquidAtPoint(position, out int liquidType)
                || liquidType == LiquidID.Lava || !VisualDustLimiter.TryReserveColdDustSlot()) return;

            Vector2 velocity = new Vector2(
                Main.rand.NextFloat(-0.15f, 0.15f) - Projectile.velocity.X * 0.04f,
                Main.rand.NextFloat(-0.7f, -0.35f)
                    + MathHelper.Clamp(Projectile.velocity.Y * 0.03f, -0.12f, 0.12f));
            Dust bubble = Dust.NewDustPerfect(position,
                ModContent.DustType<WaterBallAirBubbleDust>(), velocity);
            bubble.scale = Main.rand.NextFloat(0.55f, 0.9f);
            bubble.alpha = 85;
            bubble.noGravity = true;
        }

        private SwimmingDrawScope BeginSwimmingDraw()
        {
            bool locomotion = (Projectile.frame >= 0 && Projectile.frame <= SariaIdleAnimator.IdleFrameMax)
                || (Projectile.frame >= 36 && Projectile.frame <= 43);
            bool canBob = locomotion && !Sleep && !IsPlayerAsleep && Eating <= 0
                && !Sneezing && ChannelState <= 0 && !IsTransforming
                && (Projectile.ai[0] == 0f || Projectile.ai[0] == 3f || Projectile.ai[0] == 4f);
            float offset = 0f;
            if (canBob && swimmingVisualBlend > 0f)
            {
                float phase = (Main.GameUpdateCount % 180) * (MathHelper.TwoPi / 180f)
                    + Projectile.identity * 0.7f;
                float amplitude = Projectile.velocity.LengthSquared() > 0.0625f ? 1.25f : 2.1f;
                offset = (float)Math.Sin(phase) * amplitude * swimmingVisualBlend;
                if (swimmingSurfaceWasResting)
                {
                    float settle = swimmingSurfaceWobble / (float)WaterSurfaceSettleTicks;
                    float ripple = (WaterSurfaceSettleTicks - swimmingSurfaceWobble) * 0.24f;
                    offset += (float)Math.Sin(ripple) * 5f * settle * settle;
                }
            }
            return new SwimmingDrawScope(Projectile, offset);
        }

        private readonly struct SwimmingDrawScope : IDisposable
        {
            private readonly Projectile projectile;
            private readonly float originalOffset;

            public SwimmingDrawScope(Projectile projectile, float offset)
            {
                this.projectile = projectile;
                originalOffset = projectile.gfxOffY;
                projectile.gfxOffY += offset;
            }

            public void Dispose()
            {
                projectile.gfxOffY = originalOffset;
            }
        }
    }
}
