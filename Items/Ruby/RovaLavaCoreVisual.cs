using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Dusts;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    /// <summary>Draws the hand-edited core layers, ribbon echo and charge entrance.</summary>
    internal static class RovaLavaCoreVisual
    {
        private static readonly Asset<Texture2D>[] Layers = new Asset<Texture2D>[6];
        private static readonly string[] LayerNames = { "1", "2", "3", "4", "5", "3.5" };
        private static readonly int[] DrawOrder = { 0, 1, 5, 2, 3, 4 };
        private static readonly Texture2D[] SoftenedLayers = new Texture2D[2];
        private static readonly Dictionary<int, LavaCoreState> States = new Dictionary<int, LavaCoreState>();

        internal static void PrepareAssets()
        {
            if (Main.dedServ) return;
            for (int layer = 0; layer < Layers.Length; layer++)
            {
                Layers[layer] ??= ModContent.Request<Texture2D>(
                    "SariaMod/Items/Ruby/RovaLayer" + LayerNames[layer], AssetRequestMode.ImmediateLoad);
                Texture2D texture = Layers[layer].Value;
                if (layer < SoftenedLayers.Length)
                {
                    if (SoftenedLayers[layer] == null || SoftenedLayers[layer].IsDisposed)
                        SoftenedLayers[layer] = RovaCoreLayerEdges.CreateTexture(texture);
                }
                else
                    RovaCoreFlameFlicker.PrepareMask(texture, layer);
            }
            RovaCoreLayerWarp.PrepareAssets();
            RovaCoreHeatVisual.PrepareAssets();
            RovaBeamSpriteVisual.PrepareAssets();
            RovaVisualAssets.TryGetSoftGlobFrame(1, out _, out _);
        }

        private sealed class LavaCoreState
        {
            public int Owner;
            public int Identity;
            public int Age;
            public int LastBurstShotSequence = -1;
            public int BeamFadeStartAge = -1;
            // Extra outer-ring ticks earned while the beam fires or cools.
            public float RingBoost;
            public float Activity;
            public readonly RovaCoreRibbonMotion Ribbons = new RovaCoreRibbonMotion();
            public readonly RovaCoreHeatVisual Heat = new RovaCoreHeatVisual();
            // Their own small budgets, so core smoke never evicts explosion smoke.
            // The heated ring stays behind the core layers while the beam fires.
            public readonly EruptionSmokeVisuals RingSmoke = new EruptionSmokeVisuals(MaximumCoreRingPuffs)
            {
                Independent = true,
                FadeStep = 3
            };
            // The cooling vent smoke draws over the whole core after the beam ends.
            public readonly EruptionSmokeVisuals Smoke = new EruptionSmokeVisuals(MaximumCoreSmokePuffs)
            {
                Independent = true,
                FadeStep = 3
            };
        }

        internal const int MaximumCoreSmokePuffs = 30;
        internal const int CoreSmokeIntervalTicks = 4;
        internal const int MaximumCoreRingPuffs = 48;
        // One ring every half second, born at the core's edge (the outer layer
        // is 132 px wide) so the smoke circles the core instead of covering it.
        internal const int CoreRingIntervalTicks = 30;
        internal const int CoreRingPuffCount = 12;
        private const float CoreRingStartRadius = 52f;
        private const float CoreRingSpeed = 2f;
        private const float CoreRingPuffScale = 0.32f;
        // The cooling smoke thins to this share of the firing smoke.
        private const float CoolingSmokeFloor = 0.4f;
        private const int CoolingSmokeFadeTicks = 360;

        // 1 while firing, easing toward the floor through the cooldown, 0 while charging.
        private static float GetTargetActivity(RovaCenter rova)
        {
            if (rova == null || rova.CoreVisualCharging) return 0f;
            if (!rova.CoreVisualResting) return 1f;
            return GetVentActivity(rova);
        }

        // The center vent smoke starts when the beam finishes and thins through the cooldown.
        private static float GetVentActivity(RovaCenter rova)
        {
            if (rova == null || !rova.CoreVisualResting) return 0f;
            return MathHelper.Lerp(1f, CoolingSmokeFloor,
                MathHelper.Clamp(rova.CoreVisualCooldownTicks / (float)CoolingSmokeFadeTicks, 0f, 1f));
        }

        private static bool IsFiring(RovaCenter rova)
            => rova != null && !rova.CoreVisualCharging && !rova.CoreVisualResting;

        private static void UpdateCoreSmoke(LavaCoreState state, RovaCenter rova, Vector2 center)
        {
            state.RingSmoke.Update();
            state.Smoke.Update();
            if (IsFiring(rova) && state.Age % CoreRingIntervalTicks == 0)
            {
                // Each ring turns by the golden angle so its puffs fill the gaps of the last one.
                float phase = state.Age / CoreRingIntervalTicks * EruptionSmokeVisuals.GoldenAngle;
                for (int i = 0; i < CoreRingPuffCount; i++)
                {
                    Vector2 direction = (phase + i * MathHelper.TwoPi / CoreRingPuffCount
                        + Main.rand.NextFloat(-0.12f, 0.12f)).ToRotationVector2();
                    state.RingSmoke.SpawnCooling(center + direction * CoreRingStartRadius,
                        direction * (CoreRingSpeed * Main.rand.NextFloat(0.9f, 1.1f)), CoreRingPuffScale);
                }
            }

            float vent = GetVentActivity(rova);
            if (vent <= 0.01f || state.Age % CoreSmokeIntervalTicks != 0
                || Main.rand.NextFloat() > vent) return;
            Vector2 position = center + new Vector2(Main.rand.NextFloat(-16f, 16f), Main.rand.NextFloat(-10f, 6f));
            Vector2 velocity = new Vector2(Main.rand.NextFloat(-0.35f, 0.35f), -Main.rand.NextFloat(1.4f, 2.4f));
            state.Smoke.Spawn(position, velocity, Main.rand.NextBool(4) ? EruptionSmokeKind.Red : EruptionSmokeKind.Smoke);
        }

        public static void Update(Projectile projectile)
        {
            if (Main.dedServ)
                return;

            LavaCoreState state = GetState(projectile);
            state.Age++;
            RovaCenter rova = projectile.ModProjectile as RovaCenter;
            state.Ribbons.Update(state.Age, rova?.CoreVisualChargeTimer ?? state.Age,
                rova?.CoreVisualCharging ?? true, rova?.CoreVisualForming ?? true,
                rova?.CoreVisualResting ?? false, rova?.CoreVisualCooldownTicks ?? 0,
                rova?.CoreVisualPrechargeTicks ?? 0);
            var heatPose = RovaCoreLayerAnimation.GetPose(1, state.Age,
                rova?.CoreVisualChargeTimer ?? state.Age, rova?.CoreVisualCharging ?? true,
                rova?.CoreVisualForming ?? true);
            state.Heat.Update(projectile.Center, heatPose.Scale, heatPose.Opacity);
            float targetActivity = GetTargetActivity(rova);
            state.Activity += MathHelper.Clamp(targetActivity - state.Activity, -1f / 30f, 1f / 30f);
            state.RingBoost += (RovaCoreLayerAnimation.ActiveOuterRingClockRate - 1f) * state.Activity;
            UpdateCoreSmoke(state, rova, projectile.Center);

            if (projectile.ModProjectile is RovaCenter center
                && center.CoreVisualCharging
                && center.CoreVisualChargeTimer >= RovaCoreLayerAnimation.StarBurstStartTicks
                && center.CoreVisualChargeTimer < RovaCoreLayerAnimation.StarSettleTicks
                && state.LastBurstShotSequence != center.BeamShotSequenceValue)
            {
                state.LastBurstShotSequence = center.BeamShotSequenceValue;
                SpawnStarFlames(projectile.Center);
            }

            float sunlightPulse = 0.88f + (float)Math.Sin(state.Age * 0.055f) * 0.12f;
            Lighting.AddLight(
                projectile.Center,
                new Vector3(1f, 0.58f, 0.12f) * (3.35f * sunlightPulse));
        }

        public static void Draw(Projectile projectile)
            => Draw(projectile, projectile.Center - Main.screenPosition);

        public static void Draw(Projectile projectile, RovaBeam beam)
            => Draw(projectile, projectile.Center - Main.screenPosition, beam);

        internal static void Draw(Projectile projectile, Vector2 center)
            => Draw(projectile, center, null);

        internal static void Draw(Projectile projectile, Vector2 center, RovaBeam beam)
        {
            if (Main.dedServ)
                return;

            LavaCoreState state = GetState(projectile);
            RovaCenter rova = projectile.ModProjectile as RovaCenter;
            int chargeTimer = rova?.CoreVisualChargeTimer ?? state.Age;
            bool charging = rova?.CoreVisualCharging ?? true;
            bool initialFormation = rova?.CoreVisualForming ?? true;
            if (charging)
                state.BeamFadeStartAge = -1;
            else if (beam?.IsBeamEnding == true)
                state.BeamFadeStartAge = state.Age - beam.CoreFadeElapsedTicks;
            // The beam can retire after the center's AI ran, before cooldown advances.
            bool continuingFade = beam == null && !charging && state.BeamFadeStartAge >= 0;
            float fadeProgress = beam?.CoreFadeProgress ?? (rova?.CoreVisualResting == true ? 1f : 0f);
            if (continuingFade)
                fadeProgress = 1f;
            float beamAlpha = beam?.GetBeamEndpointAlpha() ?? (1f - fadeProgress);
            int ringFadeTicks = beam?.CoreFadeElapsedTicks
                ?? (rova?.CoreVisualResting == true ? RovaBeam.BeamFadeOutTicks + rova.CoreVisualCooldownTicks : 0);
            if (continuingFade)
                ringFadeTicks = Math.Max(ringFadeTicks, state.Age - state.BeamFadeStartAge);
            // Smoke lives in world space; the sentry preview draws the core elsewhere.
            bool drawSmoke = Vector2.DistanceSquared(center, projectile.Center - Main.screenPosition) < 1f;

            foreach (int layer in DrawOrder)
            {
                if (layer == 5)
                {
                    var heatPose = RovaCoreLayerAnimation.GetPose(1, state.Age, chargeTimer, charging, initialFormation);
                    state.Heat.Draw(projectile.Center, center, heatPose.Scale, heatPose.Opacity, state.Age);
                    if (drawSmoke)
                        state.RingSmoke.Draw();
                }
                // The wide beam and traveling impacts stay behind layer 4, including during its fade.
                if (layer == 3)
                    beam?.DrawBodyUnderLayerFour();
                RovaCoreLayerAnimation.LayerPose pose = RovaCoreLayerAnimation.GetPose(
                    layer == 5 ? 2 : layer, state.Age, chargeTimer, charging, initialFormation);
                if (layer == 2 || layer == 5)
                {
                    float entranceRotation = pose.Rotation - state.Age * 0.014f;
                    pose = new RovaCoreLayerAnimation.LayerPose(
                        (layer == 5 ? state.Ribbons.EchoRotation : state.Ribbons.Rotation) + entranceRotation,
                        pose.Scale * (layer == 5 ? state.Ribbons.DarkScale : state.Ribbons.BrightScale),
                        pose.Opacity * (layer == 5 ? state.Ribbons.DarkOpacity : state.Ribbons.BrightOpacity));
                }
                pose = RovaCoreLayerAnimation.ApplyBeamFade(layer, pose, fadeProgress, beamAlpha,
                    ringFadeTicks / (float)RovaCoreLayerAnimation.RingFadeTicks);
                if (pose.Opacity <= 0f || pose.Scale <= 0f)
                    continue;

                Layers[layer] ??= ModContent.Request<Texture2D>(
                    "SariaMod/Items/Ruby/RovaLayer" + LayerNames[layer], AssetRequestMode.ImmediateLoad);
                Texture2D texture = Layers[layer].Value;
                if (layer < SoftenedLayers.Length)
                {
                    if (SoftenedLayers[layer] == null || SoftenedLayers[layer].IsDisposed)
                        SoftenedLayers[layer] = RovaCoreLayerEdges.CreateTexture(texture);
                    texture = SoftenedLayers[layer];
                    if (layer == 0)
                        RovaCoreLayerWarp.DrawActiveOuterRing(Main.spriteBatch, texture, center, pose, state.Age,
                            state.Age + (int)state.RingBoost, MathHelper.Lerp(RovaCoreLayerAnimation.OuterRingExitGrowth,
                                RovaCoreLayerAnimation.ActiveOuterRingExitGrowth, state.Activity));
                    else
                        RovaCoreLayerWarp.Draw(Main.spriteBatch, texture, center, pose, state.Age, layer);
                    continue;
                }
                Main.spriteBatch.Draw(
                    texture,
                    center,
                    null,
                    Color.White * pose.Opacity,
                    pose.Rotation,
                    new Vector2(texture.Width * 0.5f, texture.Height * 0.5f),
                    pose.Scale,
                    SpriteEffects.None,
                    0f);
                RovaCoreFlameFlicker.Draw(Main.spriteBatch, texture, center, pose, layer,
                    projectile.identity, state.Age);
            }

            // The cooling vent smoke rises over every core layer.
            if (drawSmoke)
                state.Smoke.Draw();
        }

        public static void Remove(int projectileIndex)
        {
            States.Remove(projectileIndex);
        }

        internal static void Unload()
        {
            States.Clear();
            Array.Clear(Layers, 0, Layers.Length);
            RovaCoreLayerWarp.Unload();
            RovaCoreFlameFlicker.Unload();
            RovaCoreHeatVisual.Unload();
            RovaBeamSpriteVisual.Unload();
            for (int layer = 0; layer < SoftenedLayers.Length; layer++)
            {
                SoftenedLayers[layer]?.Dispose();
                SoftenedLayers[layer] = null;
            }
        }

        private static void SpawnStarFlames(Vector2 center)
        {
            const int count = 16;
            float offset = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < count; i++)
            {
                float angle = offset + i * MathHelper.TwoPi / count + Main.rand.NextFloat(-0.08f, 0.08f);
                Vector2 direction = angle.ToRotationVector2();
                Vector2 velocity = direction * Main.rand.NextFloat(2.4f, 4.8f)
                    + direction.RotatedBy(MathHelper.PiOver2) * 0.6f;
                Dust flame = Dust.NewDustPerfect(center + direction * 2f,
                    ModContent.DustType<FlameDust2>(), velocity);
                flame.velocity = velocity;
                flame.scale = Main.rand.NextFloat(1.1f, 1.65f);
                flame.noGravity = true;
            }
        }

        private static LavaCoreState GetState(Projectile projectile)
        {
            if (!States.TryGetValue(projectile.whoAmI, out LavaCoreState state)
                || state.Owner != projectile.owner || state.Identity != projectile.identity)
            {
                state = new LavaCoreState { Owner = projectile.owner, Identity = projectile.identity };
                States[projectile.whoAmI] = state;
            }

            return state;
        }
    }
}
