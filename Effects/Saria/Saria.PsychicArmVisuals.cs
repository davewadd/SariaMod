using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Ruby;
using Terraria;
using SariaMod.Dusts;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const int PsychicArmFlightTicks = 16;
        private const int PsychicHandRingCycleTicks = 36;
        internal float PsychicArmGlowOpacity { get; private set; }

        internal void UpdatePsychicArmGlowOpacity(float target, float fadeStep)
        {
            // An eye-only reset must not cut off the arm's remaining fade.
            PsychicArmGlowOpacity = Math.Max(target, PsychicArmGlowOpacity - fadeStep);
        }

        private struct PsychicArmLoop
        {
            internal PsychicRingShapeDust.Handle Dust;
            internal bool Active, Detached, Binding, FollowsOwner;
            internal int Age, FlightAge, Direction, BindAge, FinishAge, ExitCycle;
            internal float Scale, Rotation, EmissionProgress, EmissionOpacity, EmissionDrawOpacity, EmissionRotation;
            internal Vector2 Center, Velocity, TrailMotion, BindStart, OwnerAnchor, EmissionRadius, SourceCenter;
        }

        private readonly PsychicArmLoop[] psychicArmLoops = new PsychicArmLoop[3];
        private int psychicArmSequence = -1;
        private int psychicArmSpawned;

        internal void UpdatePsychicArmVisual()
        {
            if (Main.dedServ) return;
            bool casting = Transform == 0 && Projectile.ai[0] == 2
                && Projectile.frame >= 45 && Projectile.frame <= 56
                && !Sleep && !Cursed && Eating <= 0 && IsCharging <= 0 && ChannelState <= 0;
            Vector2 hand = default;
            bool attached = casting && SariaAttackMarkedSpot.TryGetMarkedSpotPosition(Projectile,
                Math.Min(Projectile.frame, 52), out hand);
            Vector2 ownerAnchor = Projectile.Center + new Vector2(0f, Projectile.gfxOffY);
            bool followsOwner = casting && (Projectile.frame < 50 || !psychicHandDetached);
            if (casting && psychicArmSequence != AttackSequenceId)
            {
                psychicArmSequence = AttackSequenceId;
                psychicArmSpawned = 0;
            }
            for (int i = 0; i < psychicArmLoops.Length; i++)
            {
                ref PsychicArmLoop loop = ref psychicArmLoops[i];
                int startFrame = 45 + i * 2;
                int releaseFrame = i == 2 ? 50 : startFrame + 2;
                if (attached && Projectile.frame >= startFrame && Projectile.frame < releaseFrame
                    && (psychicArmSpawned & (1 << i)) == 0)
                {
                    PsychicRingShapeDust.Release(ref loop.Dust);
                    loop = new PsychicArmLoop { Active = true, FollowsOwner = true, OwnerAnchor = ownerAnchor,
                        ExitCycle = -1, EmissionDrawOpacity = 1f };
                    psychicArmSpawned |= 1 << i;
                }
                if (!loop.Active) continue;
                Vector2 previousCenter = loop.Center;
                // Leaving the wrist is not the final release. Carry the forming
                // cluster with the caster until the hand's existing release point.
                if (loop.FollowsOwner && loop.Detached)
                {
                    Vector2 movement = ownerAnchor - loop.OwnerAnchor;
                    loop.Center += movement;
                    loop.BindStart += movement;
                }
                loop.OwnerAnchor = ownerAnchor;
                loop.FollowsOwner &= followsOwner;
                loop.Age++;
                if (!loop.Detached)
                {
                    if (attached)
                    {
                        loop.Direction = Projectile.spriteDirection;
                        loop.Scale = Projectile.scale;
                        loop.Rotation = Projectile.rotation;
                        loop.Velocity = new Vector2(2.4f * loop.Direction * loop.Scale, 0f).RotatedBy(loop.Rotation);
                        loop.Center = hand - new Vector2(6f * loop.Direction * loop.Scale, 0f).RotatedBy(loop.Rotation);
                    }
                    if (!attached || Projectile.frame >= releaseFrame)
                    {
                        loop.Detached = true;
                        loop.FlightAge = 0;
                    }
                }
                else
                {
                    if (!loop.Binding)
                        loop.Center += loop.Velocity * (1f - PsychicVisuals.Smooth((loop.FlightAge - 8f) / 12f));
                    loop.FlightAge++;
                }
                if (loop.Detached && !loop.Binding && casting && Projectile.frame >= 50 && psychicHandOpacity > 0f)
                {
                    loop.Binding = true;
                    loop.BindStart = loop.Center;
                }
                if (loop.Binding)
                {
                    float bind = PsychicVisuals.Smooth(loop.BindAge / 14f);
                    int emissionAge = Math.Max(0, loop.BindAge + (2 - i) * PsychicHandRingCycleTicks / 3 - 6);
                    int cycle = emissionAge / PsychicHandRingCycleTicks;
                    if (!casting && loop.ExitCycle < 0)
                        loop.ExitCycle = Math.Max(0, emissionAge - 1) / PsychicHandRingCycleTicks;
                    // Drain the current contours on exit. A finished cast never
                    // births a fresh ring during its existing twelve-tick fade.
                    if (loop.ExitCycle >= 0) cycle = loop.ExitCycle;
                    float progress = Math.Clamp((emissionAge - cycle * PsychicHandRingCycleTicks)
                        / (float)PsychicHandRingCycleTicks, 0f, 1f);
                    loop.EmissionProgress = progress;
                    loop.EmissionOpacity = PsychicVisuals.Smooth(progress / .14f)
                        * (1f - PsychicVisuals.Smooth((progress - .64f) / .26f));
                    loop.EmissionDrawOpacity = MathHelper.Lerp(1f, loop.EmissionOpacity, bind);
                    float plane = i * 1.9f + cycle * .67f + progress * 1.4f;
                    float radius = 5.5f + 17f * progress;
                    loop.EmissionRadius = new Vector2(radius * (.68f + .16f * MathF.Sin(plane)), radius);
                    loop.EmissionRotation = loop.Direction * ((i - 1) * .8f + MathF.Sin(plane) * .26f);
                    // Keep the rear edge within the source's light while bright.
                    // Even the narrowest projected plane has radius .52 * radius,
                    // so its rear edge stays within four pixels of the source.
                    Vector2 offset = new Vector2(-6f + 13f * progress,
                        (i - 1) * (2f + progress * 5f)) * loop.Scale;
                    offset.X *= loop.Direction;
                    Vector2 destination = PsychicHandCenter + offset.RotatedBy(loop.Rotation);
                    loop.Center = Vector2.Lerp(loop.BindStart + loop.Velocity * loop.BindAge, destination, bind);
                    loop.SourceCenter = PsychicHandCenter
                        - new Vector2(8f * loop.Direction * loop.Scale, 0f).RotatedBy(loop.Rotation);
                    loop.BindAge++;
                }
                if (!casting && ++loop.FinishAge >= 12) loop.Active = false;
                if (loop.Active) PsychicRingShapeDust.Touch(ref loop.Dust, Projectile, loop.Center);
                else PsychicRingShapeDust.Release(ref loop.Dust);
                if (loop.Age > 1)
                    loop.TrailMotion = PsychicVisuals.ShortTrailMotion(loop.TrailMotion, loop.Center - previousCenter, loop.Scale);
            }
        }

        internal Vector2 PsychicArmLoopCenter(int index)
        {
            ref PsychicArmLoop loop = ref psychicArmLoops[index];
            // Native movement and draw-pose offsets can happen after AI. Resolve
            // the attached position from the current body instead of predicting it.
            return loop.Center + (loop.FollowsOwner
                ? Projectile.Center + new Vector2(0f, Projectile.gfxOffY) - loop.OwnerAnchor : Vector2.Zero);
        }

        private void DrawPsychicArmVisual(bool front)
        {
            if (Transform != 0 || Sleep || Cursed || Eating > 0) return;
            bool visible = false;
            for (int i = 0; i < psychicArmLoops.Length; i++) visible |= psychicArmLoops[i].Active;
            if (!visible) return;
            PsychicSpriteBatch.Prepare();
            var previous = new RovaCoreLayerWarp.BatchState(Main.spriteBatch);
            Main.spriteBatch.End();
            try
            {
                PsychicSpriteBatch.Begin(Vector2.Zero, 1f, 1f - Projectile.alpha / 255f);
                PsychicSpriteBatch.SetTransform(previous.Transform);
                for (int i = 0; i < psychicArmLoops.Length; i++)
                {
                    ref PsychicArmLoop loop = ref psychicArmLoops[i];
                    if (!loop.Active || !loop.Dust.Active) continue;
                    float flight = Math.Min(1f, loop.FlightAge / (float)PsychicArmFlightTicks);
                    float opacity = PsychicVisuals.Smooth(loop.Age / 4f) * (1f - PsychicVisuals.Smooth(loop.FinishAge / 12f));
                    float scale = loop.Scale * (0.6f + 0.25f * PsychicVisuals.Smooth(loop.Age / 6f) + 0.15f * flight);
                    float bind = PsychicVisuals.Smooth(Math.Max(0f, loop.BindAge - 1f) / 14f);
                    Vector2 radius = Vector2.Lerp(new Vector2(5.5f, 18f), loop.EmissionRadius, bind) * scale;
                    float rotation = loop.Rotation + bind * loop.EmissionRotation;
                    float start = (front == (loop.Direction > 0) ? -1f : 1f) * MathHelper.PiOver2;
                    Vector2 center = PsychicArmLoopCenter(i) - Main.screenPosition;
                    if (bind > 0f)
                    {
                        Vector2 source = center + loop.SourceCenter - loop.Center;
                        PsychicSpriteBatch.RingDustGlow(source, scale * 1.4f, opacity * bind * .85f);
                        PsychicSpriteBatch.HandSourceDustArc(source, scale, loop.Age * .16f, i,
                            opacity * bind * .8f, start, MathHelper.Pi, loop.Rotation);
                    }
                    opacity *= loop.EmissionDrawOpacity;
                    PsychicSpriteBatch.HandRingLightArc(center, radius,
                        loop.Age * 0.16f + i, 0.9f * scale, opacity * 0.075f, 12, start, MathHelper.Pi, rotation);
                    for (int echo = 2; echo >= 1; echo--)
                        PsychicSpriteBatch.HandRingArc(center - loop.TrailMotion * (echo * 1.5f),
                            radius, loop.Age * 0.16f + i - echo * 0.24f,
                            1.15f * scale, opacity * (echo == 1 ? 0.1f : 0.04f)
                                * PsychicVisuals.Smooth((loop.Age - echo * 2f) / 4f),
                            24, start, MathHelper.Pi, rotation);
                    PsychicSpriteBatch.HandRingArc(center, radius,
                        loop.Age * 0.16f + i, 0.9f * scale, opacity * 0.72f, 24, start, MathHelper.Pi, rotation);
                }
                PsychicSpriteBatch.Flush();
            }
            finally { previous.Restore(Main.spriteBatch); }
        }
    }
}
