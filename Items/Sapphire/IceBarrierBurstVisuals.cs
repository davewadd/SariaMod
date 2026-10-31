using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    /// <summary>
    /// Full-size IceBurst particles in the two ice barriers' smaller area.
    /// Owns only visual state; radius comes from the existing barrier hitbox.
    /// </summary>
    internal sealed class IceBarrierBurstVisuals
    {
        private const int EmissionTicks = 24;
        private const int CenterSnowInterval = 3;
        private const int OpeningRingCountPerType = 50;
        private const float OpeningRingScale = 5.1f;
        private const float IceBurstRadius = 400f;
        private const float GustScaleMultiplier = 0.85f;
        private const float GustEdgeInset = 4f;
        // Preserve two complete original barrier rings, plus their opening
        // shimmers and center accents, before suppressing excess visuals.
        private const int DustBudgetPerTick = 2 * (OpeningRingCountPerType * 2 + 10 + 1);
        private static ulong lastDustBudgetTick = ulong.MaxValue;
        private static int dustReservations;

        private int visualTick;
        private float windPhase;
        private bool gustBoundsDiagnosticLogged;

        internal void Update(Projectile projectile, float radius)
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server
                || !projectile.active || radius <= 0f || visualTick >= EmissionTicks)
                return;

            // Scale positions and travel only. Particle images stay full size.
            float areaRatio = radius / IceBurstRadius;
            Lighting.AddLight(projectile.Center, TorchID.Ice);
            if (visualTick == 0)
            {
                windPhase = Main.rand.NextFloat(MathHelper.TwoPi);
                int ringDustSpawned = SpawnBarrierRing(projectile.Center);
                SpawnShimmers(projectile.Center, radius, areaRatio, 8, 2);
                SariaDebug.LogSilent(
                    "IceBarrierVisuals",
                    $"projectile={projectile.whoAmI}, radius={radius:0.0}, "
                        + $"openingRingDust={ringDustSpawned}/{OpeningRingCountPerType * 2}, "
                        + $"ringScale={OpeningRingScale}, gustScaleMultiplier={GustScaleMultiplier}, "
                        + "shimmerScale=0.65..1.05; particle sizes are independent of radius.");
                for (int i = 0; i < 3; i++)
                {
                    if (!SnowfallDust.TrySpawn(projectile.Center, out _,
                        spreadRadius: 120f * areaRatio))
                        break;
                }
            }

            // Match IceBurst's owner-spawned, synchronized, harmless gusts.
            if (Main.myPlayer == projectile.owner)
            {
                switch (visualTick)
                {
                    case 0:
                        SpawnGustRing(projectile, radius, areaRatio, 2, 0.12f, 1.55f, 1.8f, windPhase);
                        SpawnGustRing(projectile, radius, areaRatio, 3, 0.48f, 0.9f, 1.35f, windPhase + 0.3f);
                        break;
                    case 3:
                        SpawnGustRing(projectile, radius, areaRatio, 4, 0.83f, 0.55f, 0.9f, windPhase + 0.6f);
                        break;
                    case 6:
                        SpawnGustRing(projectile, radius, areaRatio, 3, 0.48f, 0.9f, 1.35f, windPhase + 0.9f);
                        break;
                    case 9:
                        SpawnGustRing(projectile, radius, areaRatio, 4, 0.83f, 0.55f, 0.9f, windPhase + 1.2f);
                        break;
                }
            }

            if (visualTick % CenterSnowInterval == 0)
                SpawnCenterSnow(projectile.Center, areaRatio);

            if (visualTick == 17 || visualTick == 20 || visualTick == 23)
                SpawnShimmers(projectile.Center, radius, areaRatio, 2, 1);

            visualTick++;
        }

        private void SpawnGustRing(
            Projectile projectile, float radius, float areaRatio, int count,
            float radiusFraction, float minimumScale, float maximumScale, float phase)
        {
            int visualType = ModContent.ProjectileType<IcyWindVisual>();
            Vector2 frameSize = TextureAssets.Projectile[visualType].Value
                .Frame(1, Main.projFrames[visualType]).Size();
            float frameRadius = frameSize.Length() * 0.5f;
            for (int i = 0; i < count; i++)
            {
                if (!IcyWindVisual.TryReserveSpawnSlot())
                    break;

                float angle = phase + MathHelper.TwoPi * i / count
                    + Main.rand.NextFloat(-0.12f, 0.12f);
                float scale = MathHelper.Clamp(
                    Main.rand.NextFloat(minimumScale, maximumScale) * GustScaleMultiplier,
                    0.45f, 1.8f);
                // Match IcyWindVisual's centered draw, including every corner
                // at every rotation, and leave a small gap inside the hitbox.
                float maximumCenterRadius = radius - GustEdgeInset - frameRadius * scale;
                if (maximumCenterRadius < 0f)
                    continue;
                float distance = MathHelper.Clamp(
                    radius * radiusFraction + Main.rand.NextFloat(-12f, 12f) * areaRatio,
                    0f, maximumCenterRadius);
                Vector2 position = projectile.Center + angle.ToRotationVector2() * distance;
                Projectile.NewProjectile(
                    projectile.GetSource_FromThis(),
                    position.X, position.Y, 0f, 0f, visualType, 0, 0f,
                    // Negative scale requests centered drawing on every client.
                    projectile.owner, -scale, Main.rand.NextFloat(MathHelper.TwoPi));

                if (!gustBoundsDiagnosticLogged)
                {
                    SariaDebug.LogSilent(
                        "IceBarrierGustBounds",
                        $"projectile={projectile.whoAmI}, frame={frameSize}, scale={scale:0.000}, "
                            + $"centerDistance={distance:0.0}, "
                            + $"maximumExtent={distance + frameRadius * scale:0.0}, "
                            + $"barrierRadius={radius:0.0}, inset={GustEdgeInset}, centeredDraw=True.");
                    gustBoundsDiagnosticLogged = true;
                }
            }
        }

        private static int SpawnBarrierRing(Vector2 center)
        {
            // Restore the original barrier's two opening loops, including
            // their center origin, dust scales, density, and radial velocities.
            int spawned = 0;
            for (int i = 0; i < OpeningRingCountPerType && TryReserveDustSlots(1); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(0.45f, 0.45f);
                Dust snow = Dust.NewDustPerfect(center, ModContent.DustType<SnowRing>(),
                    speed * -18f, Scale: OpeningRingScale);
                snow.noGravity = true;
                spawned++;
            }
            for (int i = 0; i < OpeningRingCountPerType && TryReserveDustSlots(1); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(0.35f, 0.35f);
                Dust fog = Dust.NewDustPerfect(center, ModContent.DustType<SnowRingFog>(),
                    speed * 20f, Scale: OpeningRingScale);
                fog.noGravity = true;
                spawned++;
            }
            return spawned;
        }

        private static void SpawnCenterSnow(Vector2 center, float areaRatio)
        {
            // IceBurst's separate SmokeDust6-style accent, using snow.
            if (TryReserveDustSlots(1))
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                Dust snow = Dust.NewDustPerfect(center, ModContent.DustType<SnowRing>(),
                    speed * (13f * areaRatio), Scale: 3.5f);
                snow.velocity *= Main.rand.NextVector2CircularEdge(1f, 1f) * 2f;
                snow.noGravity = true;
                snow.noLight = true;
                snow.scale = 5f;
            }
        }

        private static void SpawnShimmers(
            Vector2 center, float radius, float areaRatio, int stationaryCount, int driftCount)
        {
            int dustType = ModContent.DustType<IceShimmerDust>();
            // Use IceBurst's full shimmer sizes inside the barrier's smaller area.
            const float minimumScale = 0.65f;
            const float maximumScale = 1.05f;
            float maximumRadius = Math.Max(0f, radius - 16f * maximumScale);
            for (int i = 0; i < stationaryCount + driftCount; i++)
            {
                if (!TryReserveDustSlots(1))
                    break;

                bool drifting = i >= stationaryCount;
                float angle = Main.rand.NextFloat(MathHelper.TwoPi);
                Vector2 direction = angle.ToRotationVector2();
                float distance = drifting
                    ? Main.rand.NextFloat(0.8f, 0.9f) * maximumRadius
                    : MathF.Sqrt(Main.rand.NextFloat()) * maximumRadius;
                Vector2 velocity = drifting
                    ? direction * Main.rand.NextFloat(0.9f, 1.5f) * areaRatio
                    : Vector2.Zero;
                Dust shimmer = Dust.NewDustPerfect(center + direction * distance, dustType,
                    velocity, Scale: Main.rand.NextFloat(minimumScale, maximumScale));
                shimmer.noGravity = true;
                shimmer.velocity = velocity;
                shimmer.fadeIn = (drifting ? -1f : 1f) * Math.Max(0.1f, shimmer.scale);
            }
        }

        private static bool TryReserveDustSlots(int count)
        {
            if (lastDustBudgetTick != Main.GameUpdateCount)
            {
                lastDustBudgetTick = Main.GameUpdateCount;
                dustReservations = 0;
            }

            if (dustReservations + count > DustBudgetPerTick
                || !VisualDustLimiter.TryReserveHalfCapacitySlots(count))
                return false;

            dustReservations += count;
            return true;
        }
    }
}
