using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Gores;
using SariaMod;
using SariaMod.Items.Strange;
using SariaMod.Netcode;
using SariaMod.TileGlow;
using SariaMod.Performance;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    /// <summary>
    /// RovaBeam: the fire beam projectile fired from RovaCenter.
    /// Fixed length (one screen width), with optional right-hold target guidance.
    /// Collides with tiles, applies heavy damage/knockback, and heats tiles.
    /// </summary>
    public partial class RovaBeam : ModProjectile
    {
        private const float MaxBeamLength = 2000f; // ~1 screen width
        private const float BeamCollisionWidth = 26f * SpriteScale;
        private const float BeamGlobStartDistance = 29f;
        private const float BeamStartupTravelSpeed = 12f; // roughly standard Terraria bullet velocity
        private const float BeamEstablishedTravelSpeed = 32f;
        private const int BeamStartupDurationTicks = 120; // 2 seconds at 60 FPS
        private const float ManualTurnSpeed = 0.026f; // Moon Lord death beam style sluggish turn
        private const float AutoSweepTotalAngle = 6.8067847f; // 390 degrees: one full turn plus 30 degrees
        private const int AutoFullSpeedSweepTicks = 520;
        private const float AutoTurnSpeed = AutoSweepTotalAngle / AutoFullSpeedSweepTicks;
        private const float AutoInitialTurnScale = 0.3f;
        private const int AutoAccelerationTicks = 180;
        private const int AutoSweepDurationTicks = 584;
        internal const int BeamFadeOutTicks = 24;
        private const int ServerTopologyMismatchGraceTicks = 2;
        internal const int BeamDrawScreenFluff = 4800;
        internal const int MaximumActiveBeamTicks = 600; // 10 seconds at 60 FPS; shared by every aim mode.
        private const float ImpactGlobMergeRange = 56f;
        private const int ImpactGlobCooldownTicks = 10;
        private const int ImpactGlobCount = 5;
        private const int MaxCoreSplashGlobs = 96;
        internal static readonly Color CoreSplashInnerColor = new Color(255, 255, 220);
        // Additive orange glow around each launched glob.
        private static readonly Color CoreSplashHaloColor = new Color(255, 96, 18, 0);

        private readonly int[] PlayerHitCooldowns = new int[256];
        private readonly int[] FriendlyNPCHitCooldowns = new int[200];
        private readonly List<RovaLavaGlob> LavaGlobs = new List<RovaLavaGlob>();
        private readonly List<RovaCoreSplashGlob> CoreSplashGlobs = new List<RovaCoreSplashGlob>();
        private readonly List<RovaBeamImpactZone> ImpactGlobZones = new List<RovaBeamImpactZone>();
        private bool InitialCoreSplashPlayed;
        private bool BeamEnding;
        private bool FireUpgrade2Active;
        private bool AutoSweepMode;
        private int BeamFadeTimer;
        private int BeamActiveTimer;
        private int BeamStartupTimer;
        private int AutoSweepTimer;
        private int StateSyncTimer;
        private int EndpointProjectileIndex = -1;
        private int CenterProjectileIndex = -1;
        private int ZtargetProjectileIndex = -1;
        private const int MaxFirePillars = 5;
        private readonly List<int> FirePillarProjectileIndices = new List<int>();
        private bool PillarSurfaceContactActive;
        private int LastPillarTileX = int.MinValue;
        private int LastPillarTileY = int.MinValue;
        private Vector2 LastPillarSurfaceNormal = -Vector2.UnitY;
        private bool SurfaceContactReached;
        private float SurfaceContactDistance = MaxBeamLength;
        private Vector2 SurfaceContactPosition;
        private Vector2 SurfaceNormal = -Vector2.UnitY;
        private int SurfaceContactTileX = -1;
        private int SurfaceContactTileY = -1;
        private readonly FadingSoundPlayer BeamLoopSound = new FadingSoundPlayer(
            fadeOutSpeed: 0.72f / BeamFadeOutTicks)
        {
            TargetVolume = 0.72f
        };
        private bool RovaFirePlayed;
        internal int ShotSequence;
        private int CenterEpoch;
        private ulong AdmissionNonce;
        private bool IsServerAccepted;
        private int MissingParentTimer;
        private bool RetirementAnnounced;
        private RovaRetireReason PendingRetireReason = RovaRetireReason.Natural;
        private bool SuppressLifecycleCallbacks;

        internal int CenterEpochValue => CenterEpoch;
        internal ulong AdmissionNonceValue => AdmissionNonce;
        internal bool ServerAccepted =>
            Main.netMode == NetmodeID.SinglePlayer || IsServerAccepted;
        internal RovaBeamKey BeamKey => new RovaBeamKey(
            new RovaCenterKey(
                Projectile.owner,
                (int)Projectile.ai[0],
                CenterEpoch),
            ShotSequence,
            Projectile.identity);

        private struct RovaCoreSplashGlob
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public float Age;
            public float Life;
            public float Size;
            public Color Color;
        }

        private struct RovaBeamImpactZone
        {
            public Vector2 Position;
            public int TimeLeft;
        }

        private float BeamLength
        {
            get => Projectile.localAI[1];
            set => Projectile.localAI[1] = value;
        }

        private float BeamTravelLength;

        private float CurrentAngle
        {
            get => Projectile.rotation;
            set => Projectile.rotation = value;
        }

        internal static float GetTravelTicksToDistance(float distance)
        {
            distance = MathHelper.Clamp(distance, 0f, MaxBeamLength);
            if (float.IsNaN(distance)) return MaximumActiveBeamTicks;
            int first = 1;
            int last = MaximumActiveBeamTicks;
            while (first < last)
            {
                int middle = (first + last) / 2;
                if (AutomaticLengths[middle] >= distance) last = middle;
                else first = middle + 1;
            }
            return first;
        }

        internal static float GetClockwiseAutoLead(float distance)
        {
            return AutomaticLeads[(int)GetTravelTicksToDistance(distance)];
        }

        private static float GetAutoTurnSpeedForTick(int elapsedTicks)
        {
            float progress = MathHelper.Clamp(
                elapsedTicks / (float)AutoAccelerationTicks,
                0f,
                1f);
            float easedProgress = progress * progress * (3f - 2f * progress);
            float speedScale = MathHelper.Lerp(
                AutoInitialTurnScale,
                1f,
                easedProgress);
            return AutoTurnSpeed * speedScale;
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 1;
            ProjectileID.Sets.MinionShot[Projectile.type] = true;

            // RovaCenter draws the beam as part of its composite. Extend both
            // projectile draw ranges so that a distant source does not cull
            // the beam or its center before the beam can be rendered.
            ProjectileID.Sets.DrawScreenCheckFluff[Projectile.type] = BeamDrawScreenFluff;
            int rovaCenterType = ModContent.ProjectileType<RovaCenter>();
            ProjectileID.Sets.DrawScreenCheckFluff[rovaCenterType] = Math.Max(
                ProjectileID.Sets.DrawScreenCheckFluff[rovaCenterType],
                BeamDrawScreenFluff);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(CenterEpoch);
            writer.Write(ShotSequence);
            writer.Write(AdmissionNonce);
            writer.Write(IsServerAccepted);
            writer.Write(Projectile.timeLeft);
            writer.Write(BeamLength);
            writer.Write(BeamTravelLength);
            writer.Write(BeamActiveTimer);
            writer.Write(BeamStartupTimer);
            writer.Write(AutoSweepTimer);
            writer.Write(CurrentAngle);
            writer.Write(Projectile.ai[1]);
            writer.Write(BeamEnding);
            writer.Write(AutoSweepMode);
            writer.Write(BeamFadeTimer);
            writer.Write(SurfaceContactReached);
            writer.Write(SurfaceContactDistance);
            writer.Write(SurfaceContactPosition.X);
            writer.Write(SurfaceContactPosition.Y);
            writer.Write(SurfaceNormal.X);
            writer.Write(SurfaceNormal.Y);
            writer.Write(SurfaceContactTileX);
            writer.Write(SurfaceContactTileY);
            writer.Write(SurfaceContactIsLiquid);
            writer.Write(LiquidContactPosition.X);
            writer.Write(LiquidContactPosition.Y);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            int receivedCenterEpoch = reader.ReadInt32();
            bool wasBeamEnding = BeamEnding;
            int receivedShotSequence = reader.ReadInt32();
            ulong receivedAdmissionNonce = reader.ReadUInt64();
            bool receivedServerAccepted = reader.ReadBoolean();
            int receivedTimeLeft = reader.ReadInt32();
            float receivedBeamLength = reader.ReadSingle();
            float receivedBeamTravelLength = reader.ReadSingle();
            int receivedBeamActiveTimer = reader.ReadInt32();
            int receivedBeamStartupTimer = reader.ReadInt32();
            int receivedAutoSweepTimer = reader.ReadInt32();
            float receivedCurrentAngle = reader.ReadSingle();
            float receivedRemainingSweep = reader.ReadSingle();
            bool receivedBeamEnding = reader.ReadBoolean();
            bool receivedAutoSweepMode = reader.ReadBoolean();
            int receivedBeamFadeTimer = reader.ReadInt32();
            bool receivedSurfaceContactReached = reader.ReadBoolean();
            float receivedSurfaceContactDistance = reader.ReadSingle();
            Vector2 receivedSurfaceContactPosition =
                new Vector2(reader.ReadSingle(), reader.ReadSingle());
            Vector2 receivedSurfaceNormal =
                new Vector2(reader.ReadSingle(), reader.ReadSingle());
            int receivedSurfaceContactTileX = reader.ReadInt32();
            int receivedSurfaceContactTileY = reader.ReadInt32();
            bool receivedLiquidContact = reader.ReadBoolean();
            Vector2 receivedLiquidPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle());

            // The server creates accepted beams itself. A client projectile
            // snapshot is never allowed to rewind the canonical sweep, fade,
            // damage, or shot state.
            if (Main.netMode == NetmodeID.Server)
                return;

            CenterEpoch = receivedCenterEpoch;
            ShotSequence = receivedShotSequence;
            AdmissionNonce = receivedAdmissionNonce;
            IsServerAccepted = receivedServerAccepted;
            Projectile.timeLeft = Math.Max(1, receivedTimeLeft);
            BeamLength = receivedBeamLength;
            BeamTravelLength = receivedBeamTravelLength;
            BeamActiveTimer = receivedBeamActiveTimer;
            BeamStartupTimer = receivedBeamStartupTimer;
            AutoSweepTimer = receivedAutoSweepTimer;
            CurrentAngle = receivedCurrentAngle;
            Projectile.ai[1] = receivedRemainingSweep;
            BeamEnding = receivedBeamEnding;
            AutoSweepMode = receivedAutoSweepMode;
            BeamFadeTimer = receivedBeamFadeTimer;
            SurfaceContactReached = receivedSurfaceContactReached;
            SurfaceContactDistance = receivedSurfaceContactDistance;
            SurfaceContactPosition = receivedSurfaceContactPosition;
            SurfaceNormal = receivedSurfaceNormal;
            SurfaceContactTileX = receivedSurfaceContactTileX;
            SurfaceContactTileY = receivedSurfaceContactTileY;
            SurfaceContactIsLiquid = receivedLiquidContact;
            LiquidContactPosition = receivedLiquidPosition;

            if (!wasBeamEnding && BeamEnding && !Main.dedServ && BeamLoopSound.IsPlaying)
                BeamLoopSound.Stop();
        }

        public override void SetDefaults()
        {
            // ModifyDamageHitbox supplies the exact bounds of the current line.
            // Keep the body small for engine systems that do not use that hook.
            Projectile.width = 18;
            Projectile.height = 18;
            Projectile.netImportant = true;
            Projectile.alpha = 0;
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = MaximumActiveBeamTicks + BeamFadeOutTicks + 2;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 25; // 25 frames hit immunity
            Projectile.minionSlots = 0f;
            Projectile.extraUpdates = 0;
            Projectile.DamageType = DamageClass.Summon;
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        public override bool MinionContactDamage()
        {
            return false;
        }

        public override bool CanHitPvp(Player target)
        {
            // Player contact uses the manual max-life hazard below for every
            // player, regardless of PvP/team settings. Prevent Terraria's
            // friendly-projectile PvP pass from adding a second beam hit.
            return false;
        }

        public override bool? CanDamage()
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                if (!IsServerAccepted)
                    return false;

                Projectile centerProjectile = FindRovaCenter();
                if (centerProjectile?.ModProjectile is not RovaCenter center
                    || !center.CenterKey.Equals(BeamKey.Center)
                    || center.BeamShotSequenceValue != ShotSequence
                    || center.ActiveBeamIdentityValue != Projectile.identity)
                {
                    return false;
                }
            }

            // The beam remains damaging during its visual/audio taper and only
            // becomes harmless when the projectile is removed.
            return null;
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (BeamTravelLength <= 0f || IsBeyondLiquidContact(targetHitbox)) return false;
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamHits);

            Vector2 beamEnd = Projectile.Center + CurrentAngle.ToRotationVector2() * BeamTravelLength;
            float collisionPoint = 0f;
            return Collision.CheckAABBvLineCollision(
                targetHitbox.TopLeft(),
                targetHitbox.Size(),
                Projectile.Center,
                beamEnd,
                BeamCollisionWidth,
                ref collisionPoint
            );
        }

        public override void ModifyDamageHitbox(ref Rectangle hitbox)
        {
            Vector2 beamEnd = Projectile.Center
                + CurrentAngle.ToRotationVector2() * BeamTravelLength;
            int padding = (int)Math.Ceiling(BeamCollisionWidth) + 2;
            int left = (int)Math.Floor(Math.Min(Projectile.Center.X, beamEnd.X)) - padding;
            int top = (int)Math.Floor(Math.Min(Projectile.Center.Y, beamEnd.Y)) - padding;
            int right = (int)Math.Ceiling(Math.Max(Projectile.Center.X, beamEnd.X)) + padding;
            int bottom = (int)Math.Ceiling(Math.Max(Projectile.Center.Y, beamEnd.Y)) + padding;
            hitbox = new Rectangle(
                left,
                top,
                Math.Max(1, right - left),
                Math.Max(1, bottom - top));
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamHits);

            Player player = Main.player[Projectile.owner];

            // Heavy knockback in beam direction (8 is vanilla max; 25 was excessive)
            knockback = target.type == NPCID.TargetDummy ? 0f : 8f;
            Vector2 beamDir = CurrentAngle.ToRotationVector2();
            hitDirection = beamDir.X > 0 ? 1 : -1;

            // Apply burning debuffs
            target.buffImmune[BuffID.CursedInferno] = false;
            target.buffImmune[BuffID.Confused] = false;
            target.buffImmune[BuffID.Slow] = false;
            target.buffImmune[BuffID.ShadowFlame] = false;
            target.buffImmune[BuffID.Ichor] = false;
            target.buffImmune[BuffID.Frostburn] = false;
            target.buffImmune[BuffID.Poisoned] = false;
            target.buffImmune[BuffID.Venom] = false;
            target.buffImmune[BuffID.Electrified] = false;
            target.buffImmune[ModContent.BuffType<Burning2>()] = false;

            target.AddBuff(ModContent.BuffType<Burning2>(), 300);
            target.GetGlobalNPC<FairyGlobalNPC>().RovaBurnedHit = true;

            // XP gain
            FairyPlayer modPlayer = player.Fairy();
            if (modPlayer != null) modPlayer.AwardSariaXp(1);
        }

        internal void ApplyFireWarmth()
        {
            Vector2 beamEnd = Projectile.Center
                + CurrentAngle.ToRotationVector2() * BeamTravelLength;
            SariaFireWarmth.ApplyAlongLine(
                Projectile.Center,
                beamEnd,
                BeamCollisionWidth);
        }

        public override void OnHitNPC(NPC target, int damage, float knockback, bool crit)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamHits);

            Vector2 beamDir = CurrentAngle.ToRotationVector2();
            if (Main.netMode != NetmodeID.Server)
                TrySpawnBeamImpactGlobs(target, beamDir);

            if (target.type != NPCID.TargetDummy)
                target.velocity += beamDir * 12f;
            target.netUpdate = true;
        }

        public override void AI()
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamAI);

            Player player = Main.player[Projectile.owner];

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (!IsServerAccepted)
                {
                    Projectile.friendly = false;
                    Projectile.timeLeft = 2;
                    return;
                }

                if (RovaLifecycleNetworking.IsRetired(BeamKey))
                {
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                    return;
                }
            }

            Projectile rovaCenter = FindRovaCenter();

            // If RovaCenter is gone, kill beam
            if (rovaCenter == null)
            {
                LiquidSizzle.Stop();
                if (!Main.dedServ && BeamLoopSound.IsPlaying)
                    BeamLoopSound.StopImmediate();

                // An accepted beam can update before its center's watchdog in
                // the same tick. Keep that exact beam harmless for two server
                // ticks so the center can restore a lost pointer. Old shots,
                // old epochs, dead owners, and missing Sarias do not qualify.
                if (Main.netMode == NetmodeID.Server
                    && IsServerAccepted
                    && HasExactCurrentCenterForServerRepair())
                {
                    Projectile.friendly = false;
                    Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                    MissingParentTimer++;
                    if (MissingParentTimer
                        <= ServerTopologyMismatchGraceTicks)
                    {
                        return;
                    }
                }

                if (Main.netMode == NetmodeID.MultiplayerClient)
                {
                    Projectile.friendly = false;
                    Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                    MissingParentTimer++;
                    if (this is TestingStaffRovaBeam)
                    {
                        if (MissingParentTimer >= 120) ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                        return;
                    }
                    if (MissingParentTimer >= 15)
                        RovaLifecycleNetworking.RequestOwnerManifest(Projectile.owner);
                    return;
                }

                PendingRetireReason = RovaRetireReason.ParentMissing;
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                return;
            }

            MissingParentTimer = 0;
            Projectile.friendly = true;

            // Beam origin is at RovaCenter center
            Projectile.Center = rovaCenter.Center;
            FireUpgrade2Active = rovaCenter.ModProjectile is RovaCenter center
                && center.HasRovaSentryPersistenceUpgrade;

            int currentCenterDamage =
                rovaCenter.ModProjectile is RovaCenter centerDamageSource
                    ? centerDamageSource.SariaDamageScaleValue
                    : Math.Max(1, rovaCenter.damage);
            if (Projectile.damage != currentCenterDamage)
            {
                Projectile.damage = currentCenterDamage;
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    RovaProjectileLink.SyncState(Projectile);
            }

            if (!NormalizeServerPhaseTimers())
                return;

            if (BeamEnding)
            {
                UpdateBeamFadeState();
                if (Projectile.active)
                {
                    ApplyPlayerContactDamage();
                    ApplyFriendlyNPCContactDamage();
                }
                return;
            }

            if (Projectile.localAI[0] == 0f)
            {
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    Vector2 authoritativeInitialDirection =
                        Projectile.velocity.SafeNormalize(Vector2.UnitX);
                    CurrentAngle = authoritativeInitialDirection.ToRotation();
                    BeamLength = MaxBeamLength;
                    BeamTravelLength = 0f;
                    BeamActiveTimer = 0;
                    BeamStartupTimer = 0;
                    AutoSweepTimer = 0;
                    AutoSweepMode = Projectile.ai[1] > 0f;
                    SurfaceContactReached = false;
                    SurfaceContactDistance = MaxBeamLength;
                    SurfaceContactPosition = Projectile.Center;
                    SurfaceNormal = -authoritativeInitialDirection;
                    SurfaceContactTileX = -1;
                    SurfaceContactTileY = -1;
                }

                Vector2 visualInitialDirection =
                    CurrentAngle.ToRotationVector2();
                FirePillarProjectileIndices.Clear();
                PillarSurfaceContactActive = false;
                LastPillarTileX = int.MinValue;
                LastPillarTileY = int.MinValue;
                LastPillarSurfaceNormal = -visualInitialDirection;
                Projectile.localAI[0] = 1f;
                if (Main.netMode == NetmodeID.SinglePlayer
                    && rovaCenter?.ModProjectile is RovaCenter owningCenter)
                    ShotSequence = owningCenter.BeamShotSequenceValue;
                
                // Damage is gameplay state. The server owns it in multiplayer;
                // clients receive the synchronized value with the beam. The
                // center is the canonical source so every beam shot uses the
                // same level/XP damage value as its owner.
                if (Main.netMode != NetmodeID.MultiplayerClient)
                {
                    if (rovaCenter != null)
                    {
                        Projectile.damage =
                            rovaCenter.ModProjectile is RovaCenter damageCenter
                                ? damageCenter.SariaDamageScaleValue
                                : Math.Max(1, rovaCenter.damage);
                    }
                    else
                        Projectile.SariaBaseDamage();
                    if (Projectile.damage <= 0)
                        Projectile.damage = 1;

                    RovaProjectileLink.SyncState(Projectile);
                }

            }

            // This timer starts when the beam projectile begins firing and is
            // never reset by switching between automatic and right-hold control.
            BeamActiveTimer++;
            if (BeamActiveTimer >= MaximumActiveBeamTicks)
            {
                BeginBeamFadeOut();
                return;
            }

            EnsureBeamEndpoint();

            if (!Main.dedServ)
                TryStartBeamAudio();

            bool autoSweepComplete = UpdateAim(player);

            Vector2 direction = CurrentAngle.ToRotationVector2();
            bool hasSolidSurface = TryScanForSurfaceContact(
                Projectile.Center,
                direction,
                MaxBeamLength,
                out float contactDistance,
                out Vector2 contactPosition,
                out Vector2 contactNormal,
                out int contactTileX,
                out int contactTileY);
            BeamLength = hasSolidSurface
                ? contactDistance
                : MaxBeamLength;
            float travelSpeed = GetExtensionSpeed(BeamActiveTimer - 1);
            if (BeamStartupTimer < BeamStartupDurationTicks)
                BeamStartupTimer++;
            BeamTravelLength = Math.Min(BeamLength, BeamTravelLength + travelSpeed);
            UpdateSurfaceContactState(
                hasSolidSurface,
                contactDistance,
                contactPosition,
                contactNormal,
                contactTileX,
                contactTileY,
                direction);
            EnsureFirePillar();
            UpdateImpactPulses(player);
            UpdateMeteorShower(player);
            EmitCoreFirePulse();

            if (!Main.dedServ)
                UpdateBeamAudioSources();

            if (Main.netMode != NetmodeID.Server)
            {
                if (BeamTravelLength > BeamGlobStartDistance
                    && LavaGlobs.Count < 42
                    && Main.rand.NextBool(2))
                    RovaLavaGlobVisual.SpawnAlongBeam(
                        LavaGlobs,
                        Projectile.Center,
                        direction,
                        LiquidSafeGlobLength,
                        1,
                        BeamGlobStartDistance,
                        useFireUpgrade2Palette: FireUpgrade2Active,
                        defaultOuterColor: new Color(255, 66, 8, 220));

                RovaLavaGlobVisual.UpdateAlongBeam(LavaGlobs, Projectile.Center, direction, LiquidSafeGlobLength);
                UpdateCoreSplashGlobs(direction);
            }

            ApplyBeamHeat();
            ApplyPlayerContactDamage();
            ApplyFriendlyNPCContactDamage();

            if (autoSweepComplete)
            {
                BeginBeamFadeOut();
                return;
            }

            // Red light along beam
            for (float d = 0f; d < BeamTravelLength; d += 100f)
            {
                Vector2 lightPos = Projectile.Center + direction * d;
                Lighting.AddLight(lightPos, new Color(255, 165, 35).ToVector3() * 1.25f);
            }

            if (Projectile.timeLeft <= 1)
                BeginBeamFadeOut();

            // Keep the projectile hitbox centered on the beam source; Colliding handles the actual line.
            Projectile.position = Projectile.Center - new Vector2(Projectile.width / 2f, Projectile.height / 2f);
        }

        private bool NormalizeServerPhaseTimers()
        {
            if (Main.netMode != NetmodeID.Server)
                return true;

            bool changed = false;
            int normalizedActiveTimer = Math.Max(0, BeamActiveTimer);
            int normalizedStartupTimer = Math.Clamp(
                BeamStartupTimer,
                0,
                BeamStartupDurationTicks);
            int normalizedAutoSweepTimer = Math.Max(0, AutoSweepTimer);
            int normalizedFadeTimer = Math.Max(0, BeamFadeTimer);
            if (BeamActiveTimer != normalizedActiveTimer)
            {
                BeamActiveTimer = normalizedActiveTimer;
                changed = true;
            }
            if (BeamStartupTimer != normalizedStartupTimer)
            {
                BeamStartupTimer = normalizedStartupTimer;
                changed = true;
            }
            if (AutoSweepTimer != normalizedAutoSweepTimer)
            {
                AutoSweepTimer = normalizedAutoSweepTimer;
                changed = true;
            }
            if (BeamFadeTimer != normalizedFadeTimer)
            {
                BeamFadeTimer = normalizedFadeTimer;
                changed = true;
            }

            if (BeamEnding && BeamFadeTimer >= BeamFadeOutTicks)
            {
                PendingRetireReason = RovaRetireReason.Natural;
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                    Projectile);
                return false;
            }

            if (!BeamEnding && BeamActiveTimer >= MaximumActiveBeamTicks)
            {
                BeginBeamFadeOut();
                return Projectile.active;
            }

            if (changed)
                RovaProjectileLink.SyncState(Projectile);
            return true;
        }

        private Projectile FindRovaCenter()
        {
            Projectile centerProjectile = RovaProjectileLink.Find<RovaCenter>(
                Projectile.owner,
                (int)Projectile.ai[0],
                ref CenterProjectileIndex);
            if (centerProjectile == null
                || centerProjectile.ModProjectile is not RovaCenter center)
            {
                return null;
            }

            if (Main.netMode == NetmodeID.SinglePlayer)
                return centerProjectile;

            return center.CenterEpochValue == CenterEpoch
                && center.BeamShotSequenceValue == ShotSequence
                && center.ActiveBeamIdentityValue == Projectile.identity
                    ? centerProjectile
                    : null;
        }

        private bool HasExactCurrentCenterForServerRepair()
        {
            Projectile centerProjectile = RovaProjectileLink.Find<RovaCenter>(
                Projectile.owner,
                (int)Projectile.ai[0],
                ref CenterProjectileIndex);
            if (centerProjectile?.ModProjectile is not RovaCenter center)
                return false;

            Player owner = Main.player[Projectile.owner];
            return owner.active
                && !owner.dead
                && center.CenterKey.Equals(BeamKey.Center)
                && center.BeamShotSequenceValue == ShotSequence
                && center.HasActiveOwningSaria();
        }

        private void EnsureBeamEndpoint()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            if (EndpointProjectileIndex >= 0
                && EndpointProjectileIndex < Main.maxProjectiles
                && Main.projectile[EndpointProjectileIndex].active
                && Main.projectile[EndpointProjectileIndex].ModProjectile is RovaBeamEndpoint
                && (Main.netMode == NetmodeID.SinglePlayer
                    || ((RovaBeamEndpoint)Main.projectile[
                        EndpointProjectileIndex].ModProjectile)
                        .MatchesParent(this)))
            {
                return;
            }

            if (this is TestingStaffRovaBeam && TestingStaffUISystem.GetAvailableSpawnCount(1) == 0)
                return;

            int parentHandle = RovaProjectileLink.GetHandle(Projectile);
            EndpointProjectileIndex = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                GetBeamEndpointPosition(),
                Vector2.Zero,
                ModContent.ProjectileType<RovaBeamEndpoint>(),
                0,
                0f,
                Projectile.owner,
                parentHandle,
                ShotSequence);

            if (EndpointProjectileIndex >= 0 && EndpointProjectileIndex < Main.maxProjectiles)
            {
                if (Main.projectile[EndpointProjectileIndex].ModProjectile
                    is RovaBeamEndpoint endpoint)
                {
                    endpoint.ConfigureLocalParent(
                        Projectile.owner,
                        parentHandle,
                        CenterEpoch,
                        ShotSequence);
                }
            }
        }

        private void EnsureFirePillar()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            for (int i = FirePillarProjectileIndices.Count - 1; i >= 0; i--)
            {
                int index = FirePillarProjectileIndices[i];
                if (index < 0
                    || index >= Main.maxProjectiles
                    || !Main.projectile[index].active
                    || Main.projectile[index].ModProjectile is not RovaFirePillar
                    || !((RovaFirePillar)Main.projectile[index].ModProjectile)
                        .MatchesParent(this))
                {
                    FirePillarProjectileIndices.RemoveAt(i);
                }
            }

            if (!SurfaceContactReached)
            {
                PillarSurfaceContactActive = false;
                return;
            }

            Vector2 direction = CurrentAngle.ToRotationVector2();
            Vector2 normal = SurfaceNormal.SafeNormalize(-direction);
            Vector2 visualContactPosition = GetSurfaceContactPosition();
            int tileX = SurfaceContactTileX;
            int tileY = SurfaceContactTileY;
            if (SurfaceContactIsLiquid)
            {
                // Pillars track a visual contact cell; liquid hits still have no heatable tile.
                Vector2 contactProbe = visualContactPosition - normal;
                tileX = (int)Math.Floor(contactProbe.X / 16f);
                tileY = (int)Math.Floor(contactProbe.Y / 16f);
            }
            bool newSurfaceContact = !PillarSurfaceContactActive
                || tileX != LastPillarTileX
                || tileY != LastPillarTileY
                || Vector2.Dot(normal, LastPillarSurfaceNormal) < 0.98f;

            int activePillarCount = 0;
            foreach (int index in FirePillarProjectileIndices)
            {
                if (index >= 0
                    && index < Main.maxProjectiles
                    && Main.projectile[index].active
                    && Main.projectile[index].ModProjectile is RovaFirePillar
                    && ((RovaFirePillar)Main.projectile[index].ModProjectile)
                        .MatchesParent(this))
                {
                    activePillarCount++;
                }
            }

            // Erupted contacts still own their glob spray for up to 62 ticks.
            // Count them against the same budget so a fast surface sweep cannot
            // turn the nominal five-pillar limit into dozens of visual projectiles.
            if (!newSurfaceContact || activePillarCount >= MaxFirePillars)
                return;

            if (this is TestingStaffRovaBeam && TestingStaffUISystem.GetAvailableSpawnCount(1) == 0)
                return;

            int parentHandle = RovaProjectileLink.GetHandle(Projectile);
            int pillarIndex = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                visualContactPosition,
                normal,
                ModContent.ProjectileType<RovaFirePillar>(),
                0,
                0f,
                Projectile.owner,
                parentHandle,
                ShotSequence);

            if (pillarIndex >= 0 && pillarIndex < Main.maxProjectiles)
            {
                if (Main.projectile[pillarIndex].ModProjectile is RovaFirePillar pillar)
                    pillar.ConfigureLocalParent(
                        Projectile.owner,
                        parentHandle,
                        CenterEpoch,
                        ShotSequence,
                        SurfaceContactIsLiquid);

                FirePillarProjectileIndices.Add(pillarIndex);

                // Only mark a contact as handled after its pillar exists. If the
                // visual budget is full, the current contact remains pending and
                // is created as soon as an older pillar expires.
                PillarSurfaceContactActive = true;
                LastPillarTileX = tileX;
                LastPillarTileY = tileY;
                LastPillarSurfaceNormal = normal;
            }
        }

        private void TryStartBeamAudio()
        {
            if (Main.dedServ)
                return;

            UpdateBeamAudioSources();

            if (!RovaFirePlayed)
            {
                if (BeamActiveTimer <= 2)
                {
                    SoundEngine.PlaySound(
                        new SoundStyle("SariaMod/Sounds/RovaFire"),
                        Projectile.Center);
                }
                RovaFirePlayed = true;
            }

            if (!BeamLoopSound.IsPlaying)
            {
                BeamLoopSound.PlayManaged(
                    "SariaMod/Sounds/RovaBeamLoop",
                    () => Projectile.active
                        && ReferenceEquals(Projectile.ModProjectile, this));
            }
        }

        private void UpdateBeamAudioSources()
        {
            BeamLoopSound.SetSpatialSources(
                Projectile.Center,
                GetBeamEndpointPosition());
        }

        internal void BeginBeamFadeOut()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
                return;
            }

            if (BeamEnding)
                return;

            BeamEnding = true;
            BeamFadeTimer = 0;
            Projectile.timeLeft = Math.Max(Projectile.timeLeft, BeamFadeOutTicks + 2);
            RovaProjectileLink.SyncState(Projectile);

            if (!Main.dedServ && BeamLoopSound.IsPlaying)
            {
                // FadingSoundPlayer uses the same 24-tick duration as the
                // visual taper, so the sound and beam disappear together.
                BeamLoopSound.Stop();
            }
        }

        private void UpdateBeamFadeState()
        {
            Projectile.timeLeft = 2;
            BeamFadeTimer++;

            if (AutoSweepMode && (TryGetOwnedGuideAngle(out float cursorAngle)
                || TryGetOwnedZtargetAngle(out cursorAngle)))
            {
                AutoSweepMode = false;
                Projectile.ai[1] = 0f;
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    RovaProjectileLink.SyncState(Projectile);
                TurnToward(cursorAngle, ManualTurnSpeed);
            }
            else if (AutoSweepMode)
            {
                // Self-controlled beams keep sweeping while they taper out.
                CurrentAngle += GetAutoTurnSpeedForTick(AutoSweepTimer);
                AutoSweepTimer++;

                if (Main.netMode == NetmodeID.Server && BeamFadeTimer % 3 == 0)
                    RovaProjectileLink.SyncState(Projectile);
            }

            Vector2 direction = CurrentAngle.ToRotationVector2();
            bool hasSolidSurface = TryScanForSurfaceContact(
                Projectile.Center,
                direction,
                MaxBeamLength,
                out float contactDistance,
                out Vector2 contactPosition,
                out Vector2 contactNormal,
                out int contactTileX,
                out int contactTileY);
            BeamLength = hasSolidSurface
                ? contactDistance
                : MaxBeamLength;
            BeamTravelLength = Math.Min(BeamTravelLength, BeamLength);
            UpdateSurfaceContactState(
                hasSolidSurface,
                contactDistance,
                contactPosition,
                contactNormal,
                contactTileX,
                contactTileY,
                direction);

            if (!Main.dedServ)
                UpdateBeamAudioSources();

            if (Main.netMode != NetmodeID.Server)
            {
                UpdateCoreSplashGlobs(direction, allowSpawn: false);
                RovaLavaGlobVisual.UpdateAlongBeam(
                    LavaGlobs,
                    Projectile.Center,
                    direction,
                    LiquidSafeGlobLength);

                float visualAlpha = GetBeamVisualAlpha();
                for (float d = 0f; d < BeamTravelLength; d += 100f)
                {
                    Vector2 lightPos = Projectile.Center + direction * d;
                    Lighting.AddLight(
                        lightPos,
                        new Color(255, 165, 35).ToVector3() * (1.25f * visualAlpha));
                }

            }

            if (BeamFadeTimer >= BeamFadeOutTicks)
            {
                if (Main.netMode == NetmodeID.MultiplayerClient && this is not TestingStaffRovaBeam)
                {
                    Projectile.friendly = false;
                    Projectile.timeLeft = 2;
                    RovaLifecycleNetworking.RequestOwnerManifest(Projectile.owner);
                    return;
                }

                PendingRetireReason = RovaRetireReason.Natural;
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
            }
        }

        private bool UpdateAim(Player player)
        {
            if (this is TestingStaffRovaBeam)
            {
                CurrentAngle = -MathHelper.PiOver2; AutoSweepMode = false; Projectile.ai[1] = 0;
                return false;
            }
            bool angleChanged = false;
            bool autoSweepComplete = false;

            if (TryGetOwnedGuideAngle(out float cursorAngle)
                || TryGetOwnedZtargetAngle(out cursorAngle))
            {
                // Both cursors take over this shot's sweep. When the cursor goes
                // away, retain the last heading just like the red marker does.
                if (Projectile.ai[1] > 0f || AutoSweepMode)
                {
                    Projectile.ai[1] = 0f;
                    AutoSweepMode = false;
                    if (Main.netMode != NetmodeID.MultiplayerClient)
                        RovaProjectileLink.SyncState(Projectile);
                }

                if (BeamActiveTimer <= 1)
                {
                    // A marker already present at launch defines the initial
                    // heading. Later cursor movement keeps the normal turn rate.
                    angleChanged = Math.Abs(MathHelper.WrapAngle(cursorAngle - CurrentAngle)) > 0.001f;
                    CurrentAngle = cursorAngle;
                }
                else
                    angleChanged = TurnToward(cursorAngle, ManualTurnSpeed);
            }
            else if (Projectile.ai[1] > 0f)
            {
                float rotationSpeed = GetAutoTurnSpeedForTick(AutoSweepTimer);
                float rotationStep = Math.Min(rotationSpeed, Projectile.ai[1]);
                CurrentAngle += rotationStep;
                Projectile.ai[1] = Math.Max(0f, Projectile.ai[1] - rotationStep);
                AutoSweepTimer++;
                angleChanged = true;
                autoSweepComplete = Projectile.ai[1] <= 0f;
            }
            else if (TryGetManualTargetAngle(player, out float targetAngle))
            {
                angleChanged = TurnToward(targetAngle, ManualTurnSpeed);
            }

            if (angleChanged && Main.netMode == NetmodeID.Server)
            {
                StateSyncTimer++;
                if (StateSyncTimer >= 2)
                {
                    StateSyncTimer = 0;
                    RovaProjectileLink.SyncState(Projectile);
                }
            }

            return autoSweepComplete;
        }

        private bool TryGetManualTargetAngle(Player player, out float targetAngle)
        {
            if (player.HasMinionAttackTargetNPC)
            {
                NPC targetNpc = Main.npc[player.MinionAttackTargetNPC];
                if (targetNpc.active)
                {
                    targetAngle = (targetNpc.Center - Projectile.Center).ToRotation();
                    return true;
                }
            }

            targetAngle = CurrentAngle;
            return false;
        }

        private bool TryGetOwnedGuideAngle(out float targetAngle)
        {
            if (Projectile.TryGetOwnedZtargetRealTarget(MaxBeamLength, out Vector2 targetCenter)
                && Vector2.DistanceSquared(Projectile.Center, targetCenter) > 0.0001f)
            {
                targetAngle = (targetCenter - Projectile.Center).ToRotation();
                return true;
            }

            targetAngle = CurrentAngle;
            return false;
        }

        private bool TryGetOwnedZtargetAngle(out float targetAngle)
        {
            if (ZtargetProjectileIndex >= 0 && ZtargetProjectileIndex < Main.maxProjectiles)
            {
                Projectile cached = Main.projectile[ZtargetProjectileIndex];
                if (cached.active
                    && cached.owner == Projectile.owner
                    && cached.ModProjectile is Ztarget4)
                {
                    targetAngle = (cached.Center - Projectile.Center).ToRotation();
                    return true;
                }
            }

            ZtargetProjectileIndex = -1;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active
                    && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is Ztarget4)
                {
                    ZtargetProjectileIndex = i;
                    targetAngle = (candidate.Center - Projectile.Center).ToRotation();
                    return true;
                }
            }

            targetAngle = CurrentAngle;
            return false;
        }

        private bool TurnToward(float targetAngle, float turnSpeed)
        {
            float angleDiff = MathHelper.WrapAngle(targetAngle - CurrentAngle);
            if (Math.Abs(angleDiff) > turnSpeed)
            {
                CurrentAngle += Math.Sign(angleDiff) * turnSpeed;
                return true;
            }

            CurrentAngle = targetAngle;
            return Math.Abs(angleDiff) > 0.001f;
        }

        private void UpdateSurfaceContactState(
            bool hasSolidSurface,
            float contactDistance,
            Vector2 contactPosition,
            Vector2 contactNormal,
            int contactTileX,
            int contactTileY,
            Vector2 direction)
        {
            SurfaceContactDistance = hasSolidSurface ? contactDistance : MaxBeamLength;
            SurfaceContactPosition = hasSolidSurface
                ? contactPosition
                : Projectile.Center + direction * BeamTravelLength;
            SurfaceNormal = hasSolidSurface
                ? contactNormal.SafeNormalize(-direction)
                : -direction;
            SurfaceContactTileX = hasSolidSurface ? contactTileX : -1;
            SurfaceContactTileY = hasSolidSurface ? contactTileY : -1;
            SurfaceContactReached = hasSolidSurface
                && BeamTravelLength + 0.01f >= SurfaceContactDistance;
            UpdateLiquidContactEffects();
        }

        /// <summary>
        /// Walk every tile cell crossed by the beam ray. Unlike fixed-distance
        /// sampling, this cannot skip a tile at shallow or sharp angles.
        /// </summary>
        private static bool TryScanForTileContact(
            Vector2 origin,
            Vector2 direction,
            float maxDistance,
            out float contactDistance,
            out Vector2 contactPosition,
            out Vector2 contactNormal,
            out int contactTileX,
            out int contactTileY)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamTileScan);

            direction = direction.SafeNormalize(Vector2.UnitX);
            contactDistance = maxDistance;
            contactPosition = origin + direction * maxDistance;
            contactNormal = -direction;
            contactTileX = -1;
            contactTileY = -1;

            int tileX = (int)Math.Floor(origin.X / 16f);
            int tileY = (int)Math.Floor(origin.Y / 16f);
            if (IsSolidBeamTile(tileX, tileY))
            {
                return SetTileContact(
                    origin,
                    direction,
                    maxDistance,
                    0f,
                    tileX,
                    tileY,
                    GetCardinalImpactNormal(direction),
                    out contactDistance,
                    out contactPosition,
                    out contactNormal,
                    out contactTileX,
                    out contactTileY);
            }

            int stepX = direction.X > 0f ? 1 : direction.X < 0f ? -1 : 0;
            int stepY = direction.Y > 0f ? 1 : direction.Y < 0f ? -1 : 0;
            float tDeltaX = stepX == 0 ? float.PositiveInfinity : 16f / Math.Abs(direction.X);
            float tDeltaY = stepY == 0 ? float.PositiveInfinity : 16f / Math.Abs(direction.Y);
            float nextBoundaryX = stepX > 0 ? (tileX + 1) * 16f : tileX * 16f;
            float nextBoundaryY = stepY > 0 ? (tileY + 1) * 16f : tileY * 16f;
            float tMaxX = stepX == 0
                ? float.PositiveInfinity
                : Math.Max(0f, (nextBoundaryX - origin.X) / direction.X);
            float tMaxY = stepY == 0
                ? float.PositiveInfinity
                : Math.Max(0f, (nextBoundaryY - origin.Y) / direction.Y);

            const float cornerEpsilon = 0.0001f;
            while (Math.Min(tMaxX, tMaxY) <= maxDistance)
            {
                bool crossesX = tMaxX <= tMaxY + cornerEpsilon;
                bool crossesY = tMaxY <= tMaxX + cornerEpsilon;

                if (crossesX && crossesY)
                {
                    float distance = Math.Min(tMaxX, tMaxY);
                    int nextTileX = tileX + stepX;
                    int nextTileY = tileY + stepY;
                    Vector2 xNormal = stepX > 0 ? -Vector2.UnitX : Vector2.UnitX;
                    Vector2 yNormal = stepY > 0 ? -Vector2.UnitY : Vector2.UnitY;

                    // At an exact corner the ray touches both neighboring
                    // cells. Count either solid neighbor instead of slipping
                    // diagonally through the seam.
                    if (stepX != 0 && IsSolidBeamTile(nextTileX, tileY))
                    {
                        return SetTileContact(
                            origin, direction, maxDistance, distance,
                            nextTileX, tileY, xNormal,
                            out contactDistance, out contactPosition, out contactNormal,
                            out contactTileX, out contactTileY);
                    }

                    if (stepY != 0 && IsSolidBeamTile(tileX, nextTileY))
                    {
                        return SetTileContact(
                            origin, direction, maxDistance, distance,
                            tileX, nextTileY, yNormal,
                            out contactDistance, out contactPosition, out contactNormal,
                            out contactTileX, out contactTileY);
                    }

                    tileX = nextTileX;
                    tileY = nextTileY;
                    tMaxX += tDeltaX;
                    tMaxY += tDeltaY;

                    if (IsSolidBeamTile(tileX, tileY))
                    {
                        Vector2 cornerNormal = Math.Abs(direction.X) >= Math.Abs(direction.Y)
                            ? xNormal
                            : yNormal;
                        return SetTileContact(
                            origin, direction, maxDistance, distance,
                            tileX, tileY, cornerNormal,
                            out contactDistance, out contactPosition, out contactNormal,
                            out contactTileX, out contactTileY);
                    }
                }
                else if (crossesX)
                {
                    float distance = tMaxX;
                    tileX += stepX;
                    tMaxX += tDeltaX;
                    if (IsSolidBeamTile(tileX, tileY))
                    {
                        Vector2 normal = stepX > 0 ? -Vector2.UnitX : Vector2.UnitX;
                        return SetTileContact(
                            origin, direction, maxDistance, distance,
                            tileX, tileY, normal,
                            out contactDistance, out contactPosition, out contactNormal,
                            out contactTileX, out contactTileY);
                    }
                }
                else
                {
                    float distance = tMaxY;
                    tileY += stepY;
                    tMaxY += tDeltaY;
                    if (IsSolidBeamTile(tileX, tileY))
                    {
                        Vector2 normal = stepY > 0 ? -Vector2.UnitY : Vector2.UnitY;
                        return SetTileContact(
                            origin, direction, maxDistance, distance,
                            tileX, tileY, normal,
                            out contactDistance, out contactPosition, out contactNormal,
                            out contactTileX, out contactTileY);
                    }
                }
            }

            return false;
        }

        private static bool IsSolidBeamTile(int tileX, int tileY)
        {
            if (tileX < 0 || tileX >= Main.maxTilesX || tileY < 0 || tileY >= Main.maxTilesY)
                return false;

            Tile tile = Main.tile[tileX, tileY];
            return tile.HasTile
                && Main.tileSolid[tile.TileType]
                && !TileID.Sets.Platforms[tile.TileType];
        }

        private static Vector2 GetCardinalImpactNormal(Vector2 direction)
        {
            return Math.Abs(direction.X) >= Math.Abs(direction.Y)
                ? (direction.X > 0f ? -Vector2.UnitX : Vector2.UnitX)
                : (direction.Y > 0f ? -Vector2.UnitY : Vector2.UnitY);
        }

        private static bool SetTileContact(
            Vector2 origin,
            Vector2 direction,
            float maxDistance,
            float distance,
            int tileX,
            int tileY,
            Vector2 normal,
            out float contactDistance,
            out Vector2 contactPosition,
            out Vector2 contactNormal,
            out int contactTileX,
            out int contactTileY)
        {
            contactDistance = MathHelper.Clamp(distance, 0f, maxDistance);
            contactPosition = origin + direction * contactDistance;
            contactNormal = normal;
            contactTileX = tileX;
            contactTileY = tileY;
            return true;
        }

        /// <summary>
        /// Apply tile heat along the beam path, heating tiles it touches.
        /// </summary>
        private void ApplyBeamHeat()
        {
            if (SurfaceContactIsLiquid) return;
            int currentTick = (int)Main.GameUpdateCount;
            if (currentTick % 8 != 0) return; // throttle

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (!SurfaceContactReached)
                return;

            int tileX = SurfaceContactTileX;
            int tileY = SurfaceContactTileY;

            if (tileX < 0 || tileX >= Main.maxTilesX || tileY < 0 || tileY >= Main.maxTilesY)
                return;

            Tile tile = Main.tile[tileX, tileY];
            if (!tile.HasTile || !Main.tileSolid[tile.TileType])
                return;

            TileHeatManager.ApplyBeamImpact(tileX, tileY, TileHeatManager.DefaultHeatDuration, Projectile.owner, Projectile.damage);

            // Every application must reach clients in server order now that a
            // cold attack between impacts can undo it. Still throttled to 8 ticks.
            if (Main.netMode == NetmodeID.Server)
            {
                TileHeatNetworking.SendBeamImpactPacket(tileX, tileY, TileHeatManager.DefaultHeatDuration, Projectile.owner, Projectile.damage);
            }
        }

        private void ApplyPlayerContactDamage()
        {
            if (BeamTravelLength <= 0f) return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            Vector2 beamDir = CurrentAngle.ToRotationVector2();
            Vector2 beamEnd = Projectile.Center + beamDir * BeamTravelLength;

            for (int i = 0; i < Main.maxPlayers && i < PlayerHitCooldowns.Length; i++)
            {
                if (PlayerHitCooldowns[i] > 0)
                {
                    PlayerHitCooldowns[i]--;
                    continue;
                }

                Player target = Main.player[i];
                if (target == null || !target.active || target.dead)
                    continue;

                float collisionPoint = 0f;
                bool touchingBeam = Collision.CheckAABBvLineCollision(
                    target.Hitbox.TopLeft(),
                    target.Hitbox.Size(),
                    Projectile.Center,
                    beamEnd,
                    BeamCollisionWidth,
                    ref collisionPoint
                );

                if (!touchingBeam || IsBeyondLiquidContact(target.Hitbox))
                    continue;

                int hitDirection = beamDir.X >= 0f ? 1 : -1;
                int damage = Math.Max(1, target.statLifeMax2 / 5);

                Vector2 beamImpulse = beamDir * 12f;
                if (Main.netMode == NetmodeID.Server)
                {
                    if (!FirePlayerDamageNetworking.SendRovaBeamDamageAttempt(
                        target,
                        Projectile,
                        damage,
                        hitDirection,
                        beamImpulse))
                    {
                        continue;
                    }
                }
                else
                {
                    // Preserve the original single-player path exactly.
                    target.Hurt(PlayerDeathReason.ByProjectile(Projectile.owner, Projectile.whoAmI), damage, hitDirection, false, false, false, -1);
                    target.velocity += beamImpulse;
                    target.immune = true;
                    target.immuneNoBlink = true;
                    target.immuneTime = Math.Max(target.immuneTime, 30);
                }
                PlayerHitCooldowns[i] = 45;
            }
        }

        private void ApplyFriendlyNPCContactDamage()
        {
            if (BeamTravelLength <= 0f) return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            Vector2 beamEnd = Projectile.Center + CurrentAngle.ToRotationVector2() * BeamTravelLength;
            Vector2 beamDir = CurrentAngle.ToRotationVector2();

            for (int i = 0; i < Main.maxNPCs && i < FriendlyNPCHitCooldowns.Length; i++)
            {
                if (FriendlyNPCHitCooldowns[i] > 0)
                {
                    FriendlyNPCHitCooldowns[i]--;
                    continue;
                }

                NPC target = Main.npc[i];
                bool isTargetDummy = target != null && target.type == NPCID.TargetDummy;
                if (target == null || !target.active || target.lifeMax <= 0 || target.immortal || (!isTargetDummy && target.dontTakeDamage))
                    continue;

                if (!isTargetDummy && !target.friendly && target.catchItem <= 0)
                    continue;

                float collisionPoint = 0f;
                bool touchingBeam = Collision.CheckAABBvLineCollision(
                    target.Hitbox.TopLeft(),
                    target.Hitbox.Size(),
                    Projectile.Center,
                    beamEnd,
                    BeamCollisionWidth,
                    ref collisionPoint
                );

                if (!touchingBeam || IsBeyondLiquidContact(target.Hitbox))
                    continue;

                target.buffImmune[ModContent.BuffType<Burning2>()] = false;
                target.AddBuff(ModContent.BuffType<Burning2>(), 180);

                int hitDirection = beamDir.X >= 0f ? 1 : -1;
                int damage = Math.Max(1, target.lifeMax / 5);
                target.StrikeNPC(damage, isTargetDummy ? 0f : 8f, hitDirection);

                if (!isTargetDummy)
                    target.velocity += beamDir * 8f;

                target.netUpdate = true;
                // Lethal gore is already captured by FairyGlobalNPC.HitEffect.
                // Preserve the old nonlethal friendly-NPC shed-gore visual without
                // repeating the death scan.
                if (Main.netMode != NetmodeID.Server && target.active && target.life > 0)
                    BurnedGoreSystem.TrackGoresNearPosition(target.Center, 100f);
                FriendlyNPCHitCooldowns[i] = 25;
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            // RovaCenter draws the complete source composite in a fixed order.
            return false;
        }

        internal void DrawCoreConnectorOverCore()
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamDraw);
            float alpha = SpriteAlpha;
            if (alpha <= 0f || BeamTravelLength <= 0f) return;
            float widthScale = SpriteWidthScale;
            float length = Math.Min(NarrowBodyLength, SpriteBodyEnd(widthScale));
            DrawSpriteBodyLayers(1, 0f, length, widthScale, alpha);
            RovaBeamSpriteVisual.DrawCenter(Projectile.Center, CurrentAngle, widthScale, alpha, BeamActiveTimer, Projectile.identity);
        }

        internal void DrawEffectsOverCore()
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamDraw);

            float visualAlpha = GetBeamVisualAlpha();
            if (visualAlpha <= 0.005f)
                return;

            RovaLavaGlobVisual.RemoveLiquidGlobs(LavaGlobs);
            DrawCoreSplashGlobs(visualAlpha);
            if (FireUpgrade2Active)
            {
                RovaLavaGlobVisual.DrawStoredColors(
                    LavaGlobs,
                    Main.screenPosition,
                    new Color(255, 214, 70, 235),
                    0.95f * visualAlpha);
            }
            else
            {
                RovaLavaGlobVisual.Draw(
                    LavaGlobs,
                    Main.screenPosition,
                    new Color(255, 66, 8, 220) * visualAlpha,
                    new Color(255, 214, 70, 235) * visualAlpha,
                    0.95f);
            }
        }

        internal Vector2 GetBeamEndpointPosition()
        {
            if (HasLiquidContact)
                return LiquidImpactVisualPosition;

            // The surface head and its molten cover share this contact anchor.
            if (SurfaceContactReached)
                return SurfaceContactPosition;

            return Projectile.Center + CurrentAngle.ToRotationVector2() * BeamTravelLength;
        }

        internal Vector2 GetBeamDirection()
        {
            return CurrentAngle.ToRotationVector2();
        }

        internal Vector2 GetSurfaceContactPosition()
        {
            return GetBeamEndpointPosition();
        }

        internal Vector2 GetSurfaceNormal()
        {
            return (SurfaceContactReached ? SurfaceNormal : -CurrentAngle.ToRotationVector2())
                .SafeNormalize(-Vector2.UnitY);
        }

        internal Point GetSurfaceContactTileCoordinates()
        {
            return new Point(SurfaceContactTileX, SurfaceContactTileY);
        }

        internal bool HasSurfaceContact()
        {
            return SurfaceContactReached && !SurfaceContactIsLiquid;
        }

        internal bool HasVisualSurfaceContact() => SurfaceContactReached;

        internal float GetBeamEndpointAlpha()
        {
            return GetBeamVisualAlpha();
        }

        internal float GetBeamEndpointWidthScale()
        {
            return SpriteWidthScale;
        }

        internal bool IsBeamEnding => BeamEnding;
        internal int CoreFadeElapsedTicks => BeamEnding ? BeamFadeTimer : 0;
        internal float CoreFadeProgress => BeamEnding
            ? MathHelper.Clamp(BeamFadeTimer / (float)BeamFadeOutTicks, 0f, 1f)
            : 0f;

        private void DrawMoltenBeamBody(float visualAlpha, float widthScale,
            float from = 0f, float to = float.MaxValue)
        {
            if (visualAlpha <= 0.005f)
                return;

            float endDistance = Math.Min(SpriteBodyEnd(widthScale), to);
            DrawSpriteBodyLayers(2, Math.Max(0f, from), endDistance, widthScale, visualAlpha);
        }

        private void UpdateCoreSplashGlobs(Vector2 beamDirection, bool allowSpawn = true)
        {
            for (int i = ImpactGlobZones.Count - 1; i >= 0; i--)
            {
                RovaBeamImpactZone zone = ImpactGlobZones[i];
                zone.TimeLeft--;
                if (zone.TimeLeft <= 0)
                    ImpactGlobZones.RemoveAt(i);
                else
                    ImpactGlobZones[i] = zone;
            }

            if (allowSpawn && !InitialCoreSplashPlayed)
            {
                InitialCoreSplashPlayed = true;
                SpawnCoreSplashGlobs(beamDirection, 11);
            }

            if (allowSpawn && CoreSplashGlobs.Count < 40 && Main.rand.NextBool(3))
                SpawnCoreSplashGlobs(beamDirection, 1);

            for (int i = CoreSplashGlobs.Count - 1; i >= 0; i--)
            {
                RovaCoreSplashGlob glob = CoreSplashGlobs[i];
                glob.Age++;
                glob.Position += glob.Velocity;
                // Light drag and real gravity let the globs arc out and fall
                // instead of stopping right at the core.
                glob.Velocity *= 0.975f;
                glob.Velocity.Y += 0.07f;

                if (glob.Age >= glob.Life)
                    CoreSplashGlobs.RemoveAt(i);
                else
                    CoreSplashGlobs[i] = glob;
            }
        }

        private void TrySpawnBeamImpactGlobs(NPC target, Vector2 beamDirection)
        {
            int availableGlobSlots = MaxCoreSplashGlobs - CoreSplashGlobs.Count;
            if (availableGlobSlots <= 0)
                return;

            Vector2 direction = beamDirection.SafeNormalize(Vector2.UnitX);
            float distanceAlongBeam = Vector2.Dot(target.Center - Projectile.Center, direction);
            distanceAlongBeam = MathHelper.Clamp(distanceAlongBeam, 0f, BeamTravelLength);
            Vector2 impactPoint = Projectile.Center + direction * distanceAlongBeam;
            float mergeRangeSquared = ImpactGlobMergeRange * ImpactGlobMergeRange;

            foreach (RovaBeamImpactZone zone in ImpactGlobZones)
            {
                if (Vector2.DistanceSquared(zone.Position, impactPoint) <= mergeRangeSquared)
                    return;
            }

            ImpactGlobZones.Add(new RovaBeamImpactZone
            {
                Position = impactPoint,
                TimeLeft = ImpactGlobCooldownTicks
            });

            SpawnCoreSplashGlobs(
                direction,
                Math.Min(ImpactGlobCount, availableGlobSlots),
                impactPoint);
        }

        private void SpawnCoreSplashGlobs(
            Vector2 beamDirection,
            int count,
            Vector2? spawnPoint = null)
        {
            Vector2 direction = beamDirection.SafeNormalize(Vector2.UnitX);
            Vector2 sideways = direction.RotatedBy(MathHelper.PiOver2);
            Vector2 exitPoint = spawnPoint ?? Projectile.Center;

            for (int i = 0; i < count; i++)
            {
                float spread = Main.rand.NextFloat(-0.58f, 0.58f);
                Vector2 velocity = direction.RotatedBy(spread) * Main.rand.NextFloat(3.6f, 8.4f);
                CoreSplashGlobs.Add(new RovaCoreSplashGlob
                {
                    Position = exitPoint
                        + direction * Main.rand.NextFloat(0f, 4f)
                        + sideways * Main.rand.NextFloat(-2.5f, 2.5f),
                    Velocity = velocity,
                    Age = 0f,
                    Life = Main.rand.NextFloat(38f, 70f),
                    Size = Main.rand.NextFloat(3.4f, 7.6f),
                    Color = GetCoreSplashColor()
                });
            }
        }

        internal static Color GetCoreSplashColor()
        {
            int roll = Main.rand.Next(10);
            if (roll == 0)
                return new Color(255, 170, 22); // rare yellow-orange
            if (roll <= 3)
                return new Color(255, 253, 210); // white-hot

            return new Color(255, 229, 66); // yellow
        }

        private void DrawCoreSplashGlobs(float visualAlpha)
        {
            if (visualAlpha <= 0.005f)
                return;

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            foreach (RovaCoreSplashGlob glob in CoreSplashGlobs)
            {
                float progress = MathHelper.Clamp(glob.Age / glob.Life, 0f, 1f);
                float envelope = MathHelper.Clamp(
                    Math.Min(progress * 7f, (1f - progress) * 3.5f),
                    0f,
                    1f);
                Vector2 position = glob.Position - Main.screenPosition;
                float size = glob.Size * MathHelper.Lerp(1f, 0.62f, progress);

                if (Items.Sapphire.WaterBallLiquidSystem.IntersectsExtinguishingLiquid(
                    glob.Position - new Vector2(size), glob.Position + new Vector2(size))) continue;

                RovaLavaGlobVisual.DrawSoftGlob(pixel, position, size * 1.9f,
                    CoreSplashHaloColor * (envelope * 0.35f * visualAlpha));
                RovaLavaGlobVisual.DrawSoftGlob(pixel, position, size, glob.Color * (envelope * visualAlpha));
                RovaLavaGlobVisual.DrawSoftGlob(
                    pixel,
                    position,
                    size * 0.42f,
                    CoreSplashInnerColor * (envelope * 0.88f * visualAlpha));
            }
        }

        private float GetBeamVisualAlpha()
        {
            if (!BeamEnding)
                return 1f;

            float progress = MathHelper.Clamp(
                BeamFadeTimer / (float)BeamFadeOutTicks,
                0f,
                1f);
            float alpha = 1f - progress;

            // Keep the main fade smooth while making the final taper visibly
            // flicker instead of simply snapping off.
            if (BeamFadeTimer % 5 == 2)
                alpha *= 0.42f;
            else if (BeamFadeTimer % 5 == 4)
                alpha *= 0.18f;

            return MathHelper.Clamp(alpha, 0f, 1f);
        }

        private float GetBeamWidthScale()
        {
            if (!BeamEnding)
                return 1f;

            float progress = MathHelper.Clamp(
                BeamFadeTimer / (float)BeamFadeOutTicks,
                0f,
                1f);
            return MathHelper.Lerp(1f, 0.05f, progress);
        }

        internal void ConfigureLifecycle(
            int centerIdentity,
            int centerEpoch,
            int shotSequence,
            float remainingSweepRadians,
            bool serverAccepted,
            ulong admissionNonce)
        {
            ResetPhaseForFreshAdmission(remainingSweepRadians);

            // Projectile.NewProjectile only copies ai values when the spawning
            // machine is the projectile owner. A dedicated server is never a
            // player owner, so restore both parent fields explicitly before
            // this beam can participate in lifecycle matching.
            Projectile.ai[0] = centerIdentity;
            Projectile.ai[1] = remainingSweepRadians;
            CenterEpoch = centerEpoch;
            ShotSequence = shotSequence;
            AdmissionNonce = admissionNonce;
            IsServerAccepted = serverAccepted;
            RetirementAnnounced = false;
            PendingRetireReason = RovaRetireReason.Natural;
            SuppressLifecycleCallbacks = false;
            Projectile.friendly = serverAccepted
                || Main.netMode == NetmodeID.SinglePlayer;
        }

        private void ResetPhaseForFreshAdmission(
            float remainingSweepRadians)
        {
            BeamEnding = false;
            FireUpgrade2Active = false;
            AutoSweepMode = remainingSweepRadians > 0f;
            BeamFadeTimer = 0;
            BeamActiveTimer = 0;
            LastImpactPulseSequence = 0;
            ResetMeteorShower();
            lastCoreFirePulse = 0;
            BeamStartupTimer = 0;
            AutoSweepTimer = 0;
            StateSyncTimer = 0;
            EndpointProjectileIndex = -1;
            CenterProjectileIndex = -1;
            ZtargetProjectileIndex = -1;
            MissingParentTimer = 0;
            InitialCoreSplashPlayed = false;
            RovaFirePlayed = false;
            PillarSurfaceContactActive = false;
            LastPillarTileX = int.MinValue;
            LastPillarTileY = int.MinValue;
            LastPillarSurfaceNormal = -Vector2.UnitY;
            SurfaceContactReached = false;
            SurfaceContactDistance = MaxBeamLength;
            SurfaceContactPosition = Projectile.Center;
            SurfaceNormal = -Vector2.UnitY;
            SurfaceContactTileX = -1;
            SurfaceContactTileY = -1;
            SurfaceContactIsLiquid = false;
            LiquidSizzle.StopImmediate();
            BeamLength = 0f;
            BeamTravelLength = 0f;
            Projectile.localAI[0] = 0f;
            Projectile.timeLeft = MaximumActiveBeamTicks
                + BeamFadeOutTicks
                + 2;
            RetirementAnnounced = false;
            PendingRetireReason = RovaRetireReason.Natural;
            SuppressLifecycleCallbacks = false;
        }

        internal bool TryMarkRetirementAnnounced()
        {
            if (RetirementAnnounced)
                return false;

            RetirementAnnounced = true;
            return true;
        }

        internal void PrepareForReplicaDiscard()
        {
            SuppressLifecycleCallbacks = true;
        }

        internal void PrepareForParentCenterRetirement()
        {
            SuppressLifecycleCallbacks = true;
        }

        internal void RebuildLocalChildrenAfterReplicaCleanup()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile child = Main.projectile[i];
                if (!child.active)
                    continue;

                bool matchesEndpoint =
                    child.ModProjectile is RovaBeamEndpoint endpoint
                    && endpoint.MatchesParent(this);
                bool matchesPillar =
                    child.ModProjectile is RovaFirePillar pillar
                    && pillar.MatchesParent(this);
                if (matchesEndpoint || matchesPillar)
                {
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                        child);
                }
            }

            EndpointProjectileIndex = -1;
            FirePillarProjectileIndices.Clear();
            PillarSurfaceContactActive = false;
            LastPillarTileX = int.MinValue;
            LastPillarTileY = int.MinValue;
            LastPillarSurfaceNormal =
                -CurrentAngle.ToRotationVector2();
            EnsureBeamEndpoint();
            EnsureFirePillar();
        }

        public override bool PreKill(int timeLeft)
        {
            if (!SuppressLifecycleCallbacks)
            {
                bool removedActiveBeam = false;
                Projectile centerProjectile = RovaProjectileLink.Find<RovaCenter>(
                    Projectile.owner,
                    (int)Projectile.ai[0]);
                if (centerProjectile?.ModProjectile is RovaCenter center
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || center.CenterEpochValue == CenterEpoch))
                {
                    removedActiveBeam = center.OnBeamRetired(this);
                }

                if (Main.netMode == NetmodeID.Server)
                {
                    RovaLifecycleNetworking.NotifyBeamPreKill(
                        this,
                        PendingRetireReason,
                        removedActiveBeam);
                }
            }

            return true;
        }

        public override void Kill(int timeLeft)
        {
            LiquidSizzle.StopImmediate();
            RovaLavaGlobVisual.ClearAndRecycle(LavaGlobs);

            if (!Main.dedServ && BeamLoopSound.IsPlaying)
                BeamLoopSound.Stop();

        }
    }

}
