using Microsoft.Xna.Framework;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Dusts;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Netcode.FireSoundSync;
using SariaMod.TileGlow;
namespace SariaMod.Items.Sapphire
{
    /// <summary>
    /// Sapphire's low-damage counterpart to the Ruby Eruption projectile.
    /// The hitbox and animation intentionally match Eruption so the frozen
    /// WaterBall burst covers the same radius without reproducing its damage.
    /// </summary>
    public class IceBurst : CircularHitboxProjectile
    {
        internal const int FixedDamage = 1;
        private const int EruptionHitboxDiameter = 800;
        internal const float HitboxRadius = EruptionHitboxDiameter * 0.5f;
        private const int VisualTailTicks = IcyWindVisual.LifetimeTicks;
        private const int TileGlowUpdateInterval = 10;
        private const int InnerWindVisualCount = 6;
        private const int MiddleWindVisualCount = 10;
        private const int OuterWindVisualCount = 12;
        private const int EdgeWindVisualCount = 14;
        private const float InnerWindVisualRadius = 48f;
        private const float MiddleWindVisualRadius = 150f;
        private const float OuterWindVisualRadius = 255f;
        private const float EdgeWindVisualRadius = 350f;
        private const float WindVisualAngleJitter = 0.12f;
        private const float WindVisualRadiusJitter = 12f;
        private const int SnowRingTravelTicks = 25;
        private const float SnowRingVelocityDamping = 0.99f;
        private const float SnowRingRangeSafetyMargin = 1.08f;
        private const float SnowRingRangeExtensionMultiplier = 1.30f;
        private const float SnowRingFogVelocityMultiplier = 15f;
        private const float CenterWindScaleMultiplier = 1.35f;
        private const float EdgeWindScaleMultiplier = 0.55f;
        private const int LateIceShimmerStartTick = 17;
        private const int LateIceShimmerWaveInterval = 3;
        private const int LateIceShimmerWaveCount = 3;
        private const int LateIceShimmerDustPerWave = 6;
        private const int LateIceShimmerDriftDustPerWave = 3;
        private const int CenterSnowDustCount = 5;
        private const int SnowfallDustCount = 12;
        private const int IceShimmerDustCount = 32;
        private const int IceShimmerDriftDustCount = 12;
        private const float IceShimmerDustInset = 12f;
        private const float IceShimmerDriftBand = 18f;
        private const float IceShimmerDriftMinimumSpeed = 0.9f;
        private const float IceShimmerDriftMaximumSpeed = 1.5f;
        private bool attackFinished;
        private int visualTailTimeLeft;
        private int lastGlowTick;
        private bool icyWindVisualsSpawned;
        private bool snowfallDustSpawned;
        private int attackVisualTick;
        private float icyWindVisualPhase;
        private bool gustWaveDiagnosticLogged;
        private bool gustLimitDiagnosticLogged;
        private int gustVisualsSuppressed;
        private Dust snowRingDiagnosticDust;
        private Vector2 snowRingDiagnosticStart;
        private float snowRingDiagnosticSphereRadius;
        private int snowRingDiagnosticTicks;
        private bool snowRingDiagnosticLogged;

        protected override float GetCircularHitboxDiameter()
        {
            return EruptionHitboxDiameter;
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Ice Burst");
            ProjectileID.Sets.TrailCacheLength[base.Projectile.type] = 6;
            ProjectileID.Sets.TrailingMode[base.Projectile.type] = 0;
            ProjectileID.Sets.DrawScreenCheckFluff[base.Projectile.type] = 1200;
            Main.projFrames[base.Projectile.type] = 5;
        }
        private int HitBomb;
        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(HitBomb);
        }
        public override void ReceiveExtraAI(BinaryReader reader)
        {
            HitBomb = reader.ReadInt32();
        }
        public override void SetDefaults()
        {
            // Keep the same 800x800 bounds as Eruption. Colliding below
            // resolves those bounds as the same 400px-radius circle.
            base.Projectile.width = EruptionHitboxDiameter;
            base.Projectile.height = EruptionHitboxDiameter;
            base.Projectile.alpha = 300;
            base.Projectile.friendly = true;
            base.Projectile.tileCollide = false;
            base.Projectile.penetrate = -1;
            base.Projectile.timeLeft = 200;
            base.Projectile.ignoreWater = true;
            base.Projectile.hide = true;
            base.Projectile.usesLocalNPCImmunity = true;
            base.Projectile.localNPCHitCooldown = 1000;
            base.Projectile.damage = FixedDamage;
        }

        public override void OnSpawn(IEntitySource source)
        {
            Projectile.damage = FixedDamage;
            Projectile.originalDamage = FixedDamage;
        }
        public override bool? CanCutTiles()
        {
            return false;
        }
        public override void AI()
        {
            if (!icyWindVisualsSpawned)
            {
                icyWindVisualsSpawned = true;
                icyWindVisualPhase = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                if (!Main.dedServ)
                {
                    // Networked gust projectiles are owner-spawned. Dust is
                    // client-local, so each client creates its own stationary
                    // shimmer field when it first observes the burst.
                    SpawnIceShimmerDust();
                    SpawnSnowfallDust();
                }
            }

            if (!Main.dedServ && !attackFinished)
            {
                if (Main.myPlayer == Projectile.owner)
                {
                    SpawnTimedIcyWindVisuals(attackVisualTick);
                }

                SpawnLateIceShimmerDust(attackVisualTick);
                attackVisualTick++;
            }

            if (attackFinished)
            {
                Projectile.friendly = false;
                Projectile.damage = 0;
                Projectile.velocity = Vector2.Zero;
                visualTailTimeLeft--;
                if (visualTailTimeLeft <= 0)
                {
                    Projectile.Kill();
                }

                return;
            }

            Player player = Main.player[base.Projectile.owner];
            FairyProjectile.HomeInOnNPC(base.Projectile, ignoreTiles: true, 600f, 25f, 20f);
            Projectile.SariaBaseDamage();
            Projectile.damage = FixedDamage;
            SpawnSnowRingDust();
            UpdateSnowRingRangeDiagnostic();
            SpawnCenterSnowDust();
            ApplyTileGlow();
            Lighting.AddLight(Projectile.Center, TorchID.Ice);
            {
                Projectile.knockBack = 50;
                base.Projectile.frameCounter++;
                if (base.Projectile.frameCounter >= 5)
                {
                    base.Projectile.frame++;
                    base.Projectile.frameCounter = 0;
                }
                if (base.Projectile.frame >= Main.projFrames[base.Projectile.type])
                {
                    base.Projectile.frame = Main.projFrames[base.Projectile.type] - 1;
                    attackFinished = true;
                    visualTailTimeLeft = VisualTailTicks;
                    Projectile.friendly = false;
                    Projectile.damage = 0;
                    Projectile.velocity = Vector2.Zero;
                }
                if (base.Projectile.timeLeft == 199)
                {
                    if (Main.myPlayer == Projectile.owner)
                    {
                        FireSoundId soundId = Main.rand.NextBool()
                            ? FireSoundId.IceBurst1
                            : FireSoundId.IceBurst2;
                        PlaySyncedIceBurstSound(soundId);
                    }
                }
            }
        }

        private void SpawnTimedIcyWindVisuals(int activeTick)
        {
            int visualType = ModContent.ProjectileType<IcyWindVisual>();
            switch (activeTick)
            {
                case 0:
                    SpawnIcyWindVisualRing(
                        visualType,
                        InnerWindVisualCount,
                        InnerWindVisualRadius,
                        1.15f,
                        1.65f,
                        icyWindVisualPhase);
                    SpawnIcyWindVisualRing(
                        visualType,
                        MiddleWindVisualCount / 2,
                        MiddleWindVisualRadius,
                        0.85f,
                        1.45f,
                        icyWindVisualPhase + 0.3f);
                    break;

                case 2:
                    SpawnIcyWindVisualRing(
                        visualType,
                        InnerWindVisualCount / 2,
                        InnerWindVisualRadius,
                        1.15f,
                        1.65f,
                        icyWindVisualPhase + 0.15f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        MiddleWindVisualCount / 2,
                        MiddleWindVisualRadius,
                        0.85f,
                        1.45f,
                        icyWindVisualPhase + 0.45f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        OuterWindVisualCount / 2,
                        OuterWindVisualRadius,
                        0.65f,
                        1.25f,
                        icyWindVisualPhase + 0.75f);
                    break;

                case 4:
                    SpawnIcyWindVisualRing(
                        visualType,
                        MiddleWindVisualCount / 2,
                        MiddleWindVisualRadius,
                        0.85f,
                        1.45f,
                        icyWindVisualPhase + 0.6f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        OuterWindVisualCount / 2,
                        OuterWindVisualRadius,
                        0.65f,
                        1.25f,
                        icyWindVisualPhase + 0.9f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        EdgeWindVisualCount / 2,
                        EdgeWindVisualRadius,
                        0.55f,
                        1.1f,
                        icyWindVisualPhase + 1.2f);
                    break;

                case 6:
                    SpawnIcyWindVisualRing(
                        visualType,
                        OuterWindVisualCount / 2,
                        OuterWindVisualRadius,
                        0.65f,
                        1.25f,
                        icyWindVisualPhase + 1.05f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        EdgeWindVisualCount / 2,
                        EdgeWindVisualRadius,
                        0.55f,
                        1.1f,
                        icyWindVisualPhase + 1.35f);
                    break;

                case 8:
                    SpawnIcyWindVisualRing(
                        visualType,
                        OuterWindVisualCount / 2,
                        OuterWindVisualRadius,
                        0.65f,
                        1.25f,
                        icyWindVisualPhase + 1.35f);
                    SpawnIcyWindVisualRing(
                        visualType,
                        EdgeWindVisualCount / 2,
                        EdgeWindVisualRadius,
                        0.55f,
                        1.1f,
                        icyWindVisualPhase + 1.65f);
                    if (!gustWaveDiagnosticLogged)
                    {
                        SariaDebug.LogSilent(
                            "IceBurstVisuals",
                            $"Spawned bounded late gust wave at activeTick={activeTick}, "
                                + $"outerCount={OuterWindVisualCount / 2}, "
                                + $"edgeCount={EdgeWindVisualCount / 2}, "
                                + $"projectile={Projectile.whoAmI}.");
                        gustWaveDiagnosticLogged = true;
                    }
                    break;
            }
        }

        private void SpawnSnowfallDust()
        {
            if (snowfallDustSpawned || Main.dedServ || Main.netMode == NetmodeID.Server)
                return;

            snowfallDustSpawned = true;
            for (int i = 0; i < SnowfallDustCount; i++)
            {
                if (!SnowfallDust.TrySpawn(Projectile.Center, out _, spreadRadius: 120f))
                    break;
            }
        }

        private void SpawnIceShimmerDust()
        {
            SpawnIceShimmerDustWave(
                IceShimmerDustCount,
                IceShimmerDriftDustCount);
        }

        private void SpawnLateIceShimmerDust(int activeTick)
        {
            if (activeTick < LateIceShimmerStartTick
                || (activeTick - LateIceShimmerStartTick) % LateIceShimmerWaveInterval != 0)
                return;

            int wave = (activeTick - LateIceShimmerStartTick) / LateIceShimmerWaveInterval;
            if (wave >= LateIceShimmerWaveCount)
                return;

            SpawnIceShimmerDustWave(
                LateIceShimmerDustPerWave,
                LateIceShimmerDriftDustPerWave);
        }

        private void SpawnIceShimmerDustWave(int stationaryCount, int driftCount)
        {
            int dustType = ModContent.DustType<IceShimmerDust>();
            float maximumRadius = Math.Max(
                0f,
                GetCircularHitboxRadius() - IceShimmerDustInset);

            for (int i = 0; i < stationaryCount; i++)
            {
                if (!VisualDustLimiter.TryReserveIceBurstDustSlot())
                    break;

                float distance = (float)Math.Sqrt(Main.rand.NextFloat()) * maximumRadius;
                float angle = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                Vector2 position = Projectile.Center
                    + Vector2.UnitX.RotatedBy(angle) * distance;
                Dust dust = Dust.NewDustPerfect(
                    position,
                    dustType,
                    Vector2.Zero,
                    Scale: Main.rand.NextFloat(0.65f, 1.05f));
                dust.noGravity = true;
                dust.velocity = Vector2.Zero;
                dust.fadeIn = Math.Max(0.1f, dust.scale);
            }

            if (driftCount <= 0)
                return;

            float driftMinimumRadius = Math.Max(0f, maximumRadius - IceShimmerDriftBand);
            for (int i = 0; i < driftCount; i++)
            {
                if (!VisualDustLimiter.TryReserveIceBurstDustSlot())
                    break;

                float distance = Main.rand.NextFloat(
                    driftMinimumRadius,
                    maximumRadius);
                float angle = Main.rand.NextFloat(0f, MathHelper.TwoPi);
                Vector2 direction = Vector2.UnitX.RotatedBy(angle);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center + direction * distance,
                    dustType,
                    direction * Main.rand.NextFloat(
                        IceShimmerDriftMinimumSpeed,
                        IceShimmerDriftMaximumSpeed),
                    Scale: Main.rand.NextFloat(0.65f, 1.05f));
                dust.noGravity = true;
                dust.fadeIn = -Math.Max(0.1f, dust.scale);
            }
        }

        private void SpawnIcyWindVisualRing(
            int visualType,
            int count,
            float ringRadius,
            float minimumScale,
            float maximumScale,
            float phase)
        {
            if (count <= 0)
                return;

            for (int i = 0; i < count; i++)
            {
                float angle = phase
                    + MathHelper.TwoPi * i / count
                    + Main.rand.NextFloat(-WindVisualAngleJitter, WindVisualAngleJitter);
                float radius = Math.Max(
                    0f,
                    ringRadius + Main.rand.NextFloat(-WindVisualRadiusJitter, WindVisualRadiusJitter));
                float normalizedRadius = MathHelper.Clamp(
                    radius / Math.Max(1f, GetCircularHitboxRadius()),
                    0f,
                    1f);
                float distanceScaleMultiplier = MathHelper.Lerp(
                    CenterWindScaleMultiplier,
                    EdgeWindScaleMultiplier,
                    normalizedRadius);
                float scale = MathHelper.Clamp(
                    Main.rand.NextFloat(minimumScale, maximumScale) * distanceScaleMultiplier,
                    0.45f,
                    1.8f);
                float maximumCenterRadius = Math.Max(
                    0f,
                    GetCircularHitboxRadius() - 49f * scale);
                radius = Math.Min(radius, maximumCenterRadius);
                Vector2 position = Projectile.Center + Vector2.UnitX.RotatedBy(angle) * radius;
                float rotation = Main.rand.NextFloat(0f, MathHelper.TwoPi);

                if (!IcyWindVisual.TryReserveSpawnSlot())
                {
                    gustVisualsSuppressed++;
                    if (!gustLimitDiagnosticLogged)
                    {
                        SariaDebug.LogSilent(
                            "IceBurstVisualLimiter",
                            $"Gust limit reached for projectile={Projectile.whoAmI}; "
                                + $"activeLimit={IcyWindVisual.MaximumConcurrentInstances}. "
                                + "Additional gust visuals are suppressed until existing gusts expire.");
                        gustLimitDiagnosticLogged = true;
                    }

                    continue;
                }

                Projectile.NewProjectile(
                    Projectile.GetSource_FromThis(),
                    position.X,
                    position.Y,
                    0f,
                    0f,
                    visualType,
                    0,
                    0f,
                    Projectile.owner,
                    scale,
                    rotation);
            }
        }

        private void SpawnSnowRingDust()
        {
            // Match ColdWaveHitBox exactly: all of these dusts are emitted
            // from the center and travel radially. The only adjustment is
            // the velocity-radius calibration so the slowest ring reaches
            // IceBurst's circular hitbox radius during the burst.
            float sphereRadius = GetSnowRingSphereRadius();

            for (int i = 0; i < 1 && VisualDustLimiter.TryReserveIceBurstDustSlot(); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(sphereRadius, sphereRadius);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center,
                    ModContent.DustType<SnowRingFog>(),
                    speed * 15f,
                    Scale: 4f);
                dust.noGravity = true;

                if (snowRingDiagnosticDust == null && !snowRingDiagnosticLogged)
                {
                    snowRingDiagnosticDust = dust;
                    snowRingDiagnosticStart = dust.position;
                    snowRingDiagnosticSphereRadius = sphereRadius;
                    snowRingDiagnosticTicks = 0;
                }
            }

            for (int i = 0; i < 3 && VisualDustLimiter.TryReserveIceBurstDustSlot(); i++)
            {
                Vector2 speed = Main.rand.NextVector2CircularEdge(sphereRadius, sphereRadius);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center,
                    ModContent.DustType<SnowRing>(),
                    speed * -18f,
                    Scale: 5.2f);
                dust.noGravity = true;
            }
        }

        private float GetSnowRingSphereRadius()
        {
            float travelWeight = 0f;
            float dampingFactor = 1f;
            for (int i = 0; i < SnowRingTravelTicks; i++)
            {
                travelWeight += dampingFactor;
                dampingFactor *= SnowRingVelocityDamping;
            }

            return Math.Max(
                0.05f,
                GetCircularHitboxRadius()
                    * SnowRingRangeSafetyMargin
                    * SnowRingRangeExtensionMultiplier
                    / (SnowRingFogVelocityMultiplier * travelWeight));
        }

        private void UpdateSnowRingRangeDiagnostic()
        {
            if (snowRingDiagnosticDust == null || snowRingDiagnosticLogged)
                return;

            snowRingDiagnosticTicks++;
            if (snowRingDiagnosticTicks < SnowRingTravelTicks)
                return;

            float observedDistance = Vector2.Distance(
                snowRingDiagnosticStart,
                snowRingDiagnosticDust.position);
            float targetDistance = GetCircularHitboxRadius()
                * SnowRingRangeSafetyMargin
                * SnowRingRangeExtensionMultiplier;
            bool reachedTarget = observedDistance >= targetDistance * 0.95f;
            global::SariaMod.SariaMod.Instance?.Logger?.Info(
                $"IceBurst ring range diagnostic: {snowRingDiagnosticTicks} ticks, "
                + $"fog displacement {observedDistance:0.0}px, target {targetDistance:0.0}px, "
                + $"sphere radius {snowRingDiagnosticSphereRadius:0.0000}, "
                + $"reached target: {reachedTarget}.");
            snowRingDiagnosticLogged = true;
        }

        private void SpawnCenterSnowDust()
        {
            // This is the eruption's SmokeDust6 spawn pattern, using the
            // existing snow-textured SnowRing behavior in its place.
            for (int i = 0; i < CenterSnowDustCount; i++)
            {
                if (!VisualDustLimiter.TryReserveIceBurstDustSlot())
                    break;

                Vector2 speed = Main.rand.NextVector2CircularEdge(1f, 1f);
                Dust dust = Dust.NewDustPerfect(
                    Projectile.Center,
                    ModContent.DustType<SnowRing>(),
                    speed * 13f,
                    Scale: 3.5f);
                // Match SmokeDust6's spawn behavior while keeping the
                // existing SnowRing texture and type.
                dust.velocity *= Main.rand.NextVector2CircularEdge(1f, 1f) * 2f;
                dust.noGravity = true;
                dust.noLight = true;
                dust.scale = 5f;
            }
        }

        private void ApplyTileGlow()
        {
            // Opposing heat is server-authoritative. Do not replay the frost
            // independently on client AI ticks, which could reverse that order.
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            int currentTick = (int)Main.GameUpdateCount;
            if (currentTick - lastGlowTick < TileGlowUpdateInterval)
                return;

            lastGlowTick = currentTick;
            if (Main.netMode == NetmodeID.Server)
                TileGlowNetworking.SendRadiusGlowPacket(Projectile.Center, GetCircularHitboxRadius(),
                    TileGlowManager.DefaultGlowDuration);
            else
                TileGlowManager.ApplyGlowInRadius(Projectile.Center, GetCircularHitboxRadius(),
                    TileGlowManager.DefaultGlowDuration);
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
            overPlayers.Add(index);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            // The circular projectile is a hidden hitbox. IcyWindVisual owns the
            // visible burst so the copied projectile texture is never drawn.
            return false;
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            Player player = Main.player[base.Projectile.owner];
            FairyPlayer modPlayer = player.Fairy();
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Frostburn2>()] = false;
            target.AddBuff(ModContent.BuffType<Frostburn2>(), 200);
            modPlayer.AwardSariaXp(1);
            HealBubbleSpawnHelper.SpawnFromHit(Projectile);
            knockback = 20f;
            if (target.type == NPCID.Mothron || target.type == NPCID.MourningWood || target.type == NPCID.Everscream)
            {
                damage *= 6;
            }
            damage = FixedDamage;
            int myPlayer = Main.myPlayer;
            if (Main.player[myPlayer].position.X + (float)(Main.player[myPlayer].width / 2) < Projectile.position.X + (float)(Projectile.width / 2))
            {
                hitDirection = 1;
            }
            else
            {
                hitDirection = -1;
            }
        }
        private void PlaySyncedIceBurstSound(FireSoundId soundId)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                SoundStyle style = soundId switch
                {
                    FireSoundId.IceBurst1 => new SoundStyle("SariaMod/Sounds/IceBurst1"),
                    FireSoundId.IceBurst2 => new SoundStyle("SariaMod/Sounds/IceBurst2"),
                    _ => default
                };

                if (style != default)
                    SoundEngine.PlaySound(style, Projectile.Center);

                return;
            }

            // In multiplayer, always let the local client hear the sound if this is their projectile.
            if (Main.myPlayer == Projectile.owner)
            {
                SoundStyle localStyle = soundId switch
                {
                    FireSoundId.IceBurst1 => new SoundStyle("SariaMod/Sounds/IceBurst1"),
                    FireSoundId.IceBurst2 => new SoundStyle("SariaMod/Sounds/IceBurst2"),
                    _ => default
                };

                if (localStyle != default)
                    SoundEngine.PlaySound(localStyle, Projectile.Center);
            }

            // Clients (including host-and-play) send to the server; the server then broadcasts.
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (Main.myPlayer != Projectile.owner)
                    return;

                ModPacket packet = Mod.GetPacket();
                FireSoundSyncMessage.Write(packet, Projectile, soundId);
                packet.Send();
                return;
            }

            // Dedicated server: broadcast directly.
            if (Main.netMode == NetmodeID.Server)
            {
                ModPacket packet = Mod.GetPacket();
                FireSoundSyncMessage.Write(packet, Projectile, soundId);
                packet.Send();
            }
        }
    }
}
