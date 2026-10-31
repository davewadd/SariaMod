using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using SariaMod.Dusts;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const int PsychicLegSlideTicks = 12;
        private const int PsychicLegFlightTicks = 20;
        // Centers of BOTH feet in authored poses 46 through 56. New rings start
        // only in 46 through 49, where the dress lifts away from the legs.
        private static readonly Vector2[] PsychicLegFootOffsets =
        {
            new(-1f, 29.5f), new(2f, 32f), new(7.5f, 33.5f), new(7f, 32f),
            new(9.5f, 30.5f), new(12f, 26f), new(18f, 25.5f), new(16f, 25f),
            new(16f, 25f), new(15f, 30f), new(11f, 30f)
        };
        private struct PsychicLegLoop
        {
            internal PsychicRingShapeDust.Handle Dust;
            internal bool Active, Detached;
            internal int Age, FlightAge;
            internal float Scale, Rotation;
            internal Vector2 Center, Velocity, TrailMotion;
        }
        private readonly PsychicLegLoop[] psychicLegLoops = new PsychicLegLoop[2];
        private int psychicLegSequence = -1;
        private int psychicLegSpawned;

        internal void UpdatePsychicLegVisual()
        {
            if (Main.dedServ) return;
            bool casting = Transform == 0 && Projectile.ai[0] == 2
                && Projectile.frame >= 46 && Projectile.frame <= 56
                && !Sleep && !Cursed && Eating <= 0 && IsCharging <= 0 && ChannelState <= 0;
            if (casting && psychicLegSequence != AttackSequenceId)
            {
                psychicLegSequence = AttackSequenceId;
                psychicLegSpawned = 0;
            }
            for (int i = 0; i < psychicLegLoops.Length; i++)
            {
                ref PsychicLegLoop loop = ref psychicLegLoops[i];
                if (casting && Projectile.frame <= 49 && Projectile.frame >= 46 + i * 2
                    && (psychicLegSpawned & (1 << i)) == 0)
                {
                    PsychicRingShapeDust.Release(ref loop.Dust);
                    loop = new PsychicLegLoop { Active = true };
                    psychicLegSpawned |= 1 << i;
                }
                if (!loop.Active) continue;
                Vector2 previousCenter = loop.Center;
                loop.Age++;
                if (!loop.Detached)
                {
                    if (casting)
                    {
                        loop.Scale = Projectile.scale;
                        loop.Rotation = Projectile.rotation;
                        Vector2 offset = PsychicLegFootOffsets[Projectile.frame - 46];
                        offset.X *= Projectile.spriteDirection;
                        offset.Y += MathHelper.Lerp(-22f, 5f, PsychicVisuals.Smooth(loop.Age / (float)PsychicLegSlideTicks));
                        loop.Center = Projectile.Center + new Vector2(0f, Projectile.gfxOffY + 1f)
                            + (offset * loop.Scale).RotatedBy(loop.Rotation);
                        loop.Velocity = new Vector2(0f, 1.25f * loop.Scale).RotatedBy(loop.Rotation);
                    }
                    if (!casting || loop.Age >= PsychicLegSlideTicks)
                        loop.Detached = true;
                }
                else
                {
                    loop.Center += loop.Velocity;
                    if (++loop.FlightAge >= PsychicLegFlightTicks) loop.Active = false;
                }
                if (loop.Active) PsychicRingShapeDust.Touch(ref loop.Dust, Projectile, loop.Center);
                else PsychicRingShapeDust.Release(ref loop.Dust);
                if (loop.Age > 1)
                    loop.TrailMotion = PsychicVisuals.ShortTrailMotion(loop.TrailMotion, loop.Center - previousCenter, loop.Scale);
            }
        }

        private void DrawPsychicLegVisual(bool front)
        {
            if (Transform != 0 || Sleep || Cursed || Eating > 0) return;
            if (!psychicLegLoops[0].Active && !psychicLegLoops[1].Active) return;
            PsychicSpriteBatch.Prepare();
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            Main.spriteBatch.End();
            try
            {
                PsychicSpriteBatch.Begin(Vector2.Zero, 1f, 1f - Projectile.alpha / 255f);
                PsychicSpriteBatch.SetTransform(previous.Transform);
                for (int i = 0; i < psychicLegLoops.Length; i++)
                {
                    ref PsychicLegLoop loop = ref psychicLegLoops[i];
                    if (!loop.Active || !loop.Dust.Active) continue;
                    float flight = loop.FlightAge / (float)PsychicLegFlightTicks;
                    float opacity = PsychicVisuals.Smooth(loop.Age / 5f) * (1f - PsychicVisuals.Smooth(flight));
                    float lightGrowth = PsychicVisuals.Smooth(loop.Age / (PsychicLegSlideTicks + (float)PsychicLegFlightTicks));
                    Vector2 lightRadius = new Vector2(MathHelper.Lerp(7f, 44f, lightGrowth), MathHelper.Lerp(2f, 10f, lightGrowth)) * loop.Scale;
                    PsychicSpriteBatch.FootRingLightArc(loop.Center - Main.screenPosition, lightRadius,
                        loop.Age * 0.12f + i, 1.3f * loop.Scale, opacity * 0.06f, 16,
                        front ? 0f : MathHelper.Pi, MathHelper.Pi, loop.Rotation);
                    for (int echo = 2; echo >= 0; echo--)
                    {
                        float growth = PsychicVisuals.Smooth((loop.Age - echo * 2f)
                            / (PsychicLegSlideTicks + (float)PsychicLegFlightTicks));
                        Vector2 radius = new Vector2(MathHelper.Lerp(7f, 44f, growth), MathHelper.Lerp(2f, 10f, growth)) * loop.Scale;
                        float strength = echo == 0 ? 0.66f : (echo == 1 ? 0.1f : 0.04f)
                            * PsychicVisuals.Smooth((loop.Age - echo * 2f) / 5f);
                        PsychicSpriteBatch.FootRingArc(loop.Center - Main.screenPosition - loop.TrailMotion * (echo * 1.5f),
                            radius, loop.Age * 0.12f + i - echo * 0.18f, (echo == 0 ? 1.3f : 1.7f) * loop.Scale,
                            opacity * strength, 32, front ? 0f : MathHelper.Pi, MathHelper.Pi, loop.Rotation);
                    }
                }
                PsychicSpriteBatch.Flush();
            }
            finally { previous.Restore(Main.spriteBatch); }
        }
    }
}
