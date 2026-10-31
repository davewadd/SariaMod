using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Dusts;
using SariaMod.Items.Strange;
using SariaMod.TileGlow;

namespace SariaMod.Items.Sapphire
{
    public sealed partial class IceImbuedWaterBall : WaterBall
    {
        internal const int ChilledLifetimeTicks = 2 * 60 - 12;
        private const float SariaDamageMultiplier = 0.26f;
        internal const float ReleaseSpeed = 6f;
        internal const float InnerCollisionRadius = 10f;
        private const int InnerNpcTouchCooldownTicks = 20;
        private const int ChilledSnowDustAttemptInterval = 1;
        private const int FlightSnowDustAttemptsPerTick = 2;
        private const int FlightIceShimmerInterval = 5;
        private const int FlightIceShimmerDustPerWave = 3;
        private const int FlightIceShimmerMaximum = 120;
        private const float BallShimmerMinimumRadiusMultiplier = 1.05f;
        private const float BallShimmerMaximumRadiusMultiplier = 1.55f;
        private const float BallShimmerMinimumScale = 0.45f;
        private const float BallShimmerMaximumScale = 1.2f;
        private const int FrozenTileShimmerInterval = 8;
        private const int FrozenTileShimmerNeighborhood = 2;
        private const int FrozenTileShimmerPerWave = 2;
        private const float FrozenTileShimmerMinimumScale = 0.3f;
        private const float FrozenTileShimmerMaximumScale = 0.55f;
        private const float TargetMovementEpsilonSquared = 0.25f;
        private const float CourseCorrectionStep = 0.75f;
        private const float MaximumCourseCorrection = 2f;
        private readonly int[] innerNpcTouchCooldowns = new int[Main.maxNPCs];
        private enum ChilledVisualPhase
        {
            None,
            Startup,
            Active,
            Expiration
        }

        private ChilledVisualPhase chilledVisualPhase;
        private int chilledSnowDustAttemptTimer;
        private bool lifecycleInitialized;
        private bool sariaManaged;
        private bool releaseCommitted;
        private bool releaseSplashTriggered;
        private bool iceBurstSpawned;
        private int releaseSplashSequence;
        private bool hasTargetAssignment;
        private int assignedTargetNpcIndex = -1;
        private int assignedTargetNpcType = -1;
        private Vector2 assignedTargetCenter;
        private bool assignedTargetLost;
        private bool fixedPointShot;
        private bool hasReleaseVector;
        private Vector2 originalLaunchVelocity;
        private Vector2 originalLaunchDirection;
        private Vector2 lastObservedTargetCenter;
        private bool hasLastObservedTargetCenter;
        private int stuckDiagnosticCooldown;
        private bool stuckDiagnosticStateInitialized;
        private bool stuckDiagnosticLastFollowing;
        private bool stuckDiagnosticLastReleaseCommitted;
        private bool stuckDiagnosticLastStarting;
        private bool stuckDiagnosticLastExpiring;
        private int flightSnowDustsSpawned;
        private int flightSnowDustRolls;
        private int flightSnowDustSpawnFailures;
        private ulong lastFlightSnowDustAttemptTick = ulong.MaxValue;
        private int flightIceShimmersSpawned;
        private int frozenTileShimmersSpawned;
        private int flightIceShimmerTimer;
        private int frozenTileShimmerTimer;
        private bool lifetimeDiagnosticLogged;
        private bool flightVisualDiagnosticLogged;
        private bool activeFlightTileContactDiagnosticLogged;
        private bool finalPhaseTileContactStopped;
        private bool frozenTileDiagnosticLogged;

        public override string Texture => "SariaMod/Items/Sapphire/WaterBall";

        protected override bool IsIceImbued => true;

        protected override Color FullyLitTint => new Color(180, 230, 255);

        protected override int ActiveLifetimeTicks => ChilledLifetimeTicks;

        internal bool HasReleaseBeenCommitted => releaseCommitted;

        public override void SetStaticDefaults()
        {
            DisplayName.SetDefault("Ice-Imbued Water Ball");
            Main.projFrames[Projectile.type] = 4;
            ProjectileID.Sets.MinionShot[Projectile.type] = true;
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = 0;
            Projectile.DamageType = DamageClass.Summon;
        }

        protected override void OnExpirationBurstStarted()
        {
            bool canSpawnIceBurst = Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient
                    && Main.myPlayer == Projectile.owner);
            if (iceBurstSpawned || !canSpawnIceBurst)
                return;

            iceBurstSpawned = true;
            int iceBurstType = ModContent.ProjectileType<IceBurst>();
            int burstIndex = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                iceBurstType,
                IceBurst.FixedDamage,
                0f,
                Projectile.owner,
                Projectile.owner,
                0f);
            if (Main.projectile.IndexInRange(burstIndex))
            {
                Main.projectile[burstIndex].originalDamage =
                    IceBurst.FixedDamage;
            }

            SariaDebug.LogSilent(
                "IceWaterBallBurst",
                $"Spawned IceBurst index={burstIndex}, "
                    + $"waterBall={Projectile.whoAmI}, "
                    + $"center={Projectile.Center}, trigger=SplashGlobLaunch, "
                    + $"burstTick={WaterBallExpirationVisual.BurstStartTick}, "
                    + $"netMode={Main.netMode}.");
        }

        public override void AI()
        {
            EnsureLifecycleState();
            RecordStuckDiagnosticState("BeforeAI");
            if (!sariaManaged && !IsStarting)
                CommitStandaloneRelease();

            UpdateReleaseCollisionState();
            UpdatePlannedDestination();
            if (IsReleased && IsLifecycleAuthority)
            {
                UpdateInnerNpcTouchCooldowns();
                if (IsCourseCorrectionAuthority && !hasPlannedDestination)
                    TryApplyLimitedCourseCorrection();
                bool activeFlightTileContact =
                    TryHandleActiveFlightTileContact();
                if (!activeFlightTileContact)
                    TryHandleInnerNpcTouch();
            }

            base.AI();
            RecordStuckDiagnosticState("AfterBaseAI");
            if (!sariaManaged && !IsStarting)
                CommitStandaloneRelease();
            UpdateReleaseCollisionState();

            if (base.IsExpirationFinalPhase && IsLifecycleAuthority)
                TryStopAtFinalPhaseTileContact();

            UpdateChilledVisuals();
            RecordLifetimeDiagnostic();
            if (!IsReleased)
            {
                if (IsExpiring)
                    LogFlightVisualDiagnostics();
                return;
            }

            Projectile.SariaBaseDamage();
            Projectile.damage = Math.Max(
                1,
                (int)(Projectile.damage * SariaDamageMultiplier));
        }

        private void UpdateChilledVisuals()
        {
            if (Main.dedServ || !Projectile.active)
                return;

            ChilledVisualPhase currentPhase = GetChilledVisualPhase();
            if (currentPhase == ChilledVisualPhase.None)
                return;

            if (currentPhase != chilledVisualPhase)
            {
                chilledVisualPhase = currentPhase;
                chilledSnowDustAttemptTimer = 0;
                flightIceShimmerTimer = 0;
                frozenTileShimmerTimer = 0;
            }

            chilledSnowDustAttemptTimer++;
            if (chilledSnowDustAttemptTimer >= ChilledSnowDustAttemptInterval)
            {
                chilledSnowDustAttemptTimer = 0;
                SpawnFlightSnowDust();
            }

            flightIceShimmerTimer++;
            if (flightIceShimmerTimer >= FlightIceShimmerInterval)
            {
                flightIceShimmerTimer = 0;
                SpawnFlightIceShimmerWave();
            }

            frozenTileShimmerTimer++;
            if (frozenTileShimmerTimer >= FrozenTileShimmerInterval)
            {
                frozenTileShimmerTimer = 0;
                SpawnFrozenTileShimmerWave();
            }
        }

        private float GetChilledVisualScale()
        {
            if (IsExpiring)
                return ExpirationVisualScale;
            if (IsStarting)
                return VisualScale;
            return Projectile.scale;
        }

        private ChilledVisualPhase GetChilledVisualPhase()
        {
            if (IsExpiring)
                return ChilledVisualPhase.Expiration;
            if (IsStarting)
                return ChilledVisualPhase.Startup;
            if (IsReleased)
                return ChilledVisualPhase.Active;
            return ChilledVisualPhase.None;
        }

        private void RecordLifetimeDiagnostic()
        {
            if (lifetimeDiagnosticLogged || Main.dedServ || !IsReleased)
                return;

            lifetimeDiagnosticLogged = true;
            bool retainedChilledLifetime = Projectile.timeLeft <= ChilledLifetimeTicks
                && Projectile.timeLeft >= ChilledLifetimeTicks - 2;
            SariaDebug.LogSilent(
                "IceWaterBallLifetime",
                $"Released projectile={Projectile.whoAmI}, expected={ChilledLifetimeTicks}, "
                    + $"observedTimeLeft={Projectile.timeLeft}, "
                    + $"retainedChilledLifetime={retainedChilledLifetime}.");
        }

        private void UpdateFlyingIceVisuals()
        {
            if (Main.dedServ
                || !IsReleased
                || Projectile.velocity.LengthSquared() <= 0.001f)
            {
                return;
            }

            SpawnFlightSnowDust();

            flightIceShimmerTimer++;
            if (flightIceShimmerTimer >= FlightIceShimmerInterval)
            {
                flightIceShimmerTimer = 0;
                SpawnFlightIceShimmerWave();
            }

            frozenTileShimmerTimer++;
            if (frozenTileShimmerTimer >= FrozenTileShimmerInterval)
            {
                frozenTileShimmerTimer = 0;
                SpawnFrozenTileShimmerWave();
            }
        }

        private void SpawnFlightSnowDust()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server)
                return;

            ulong currentTick = Main.GameUpdateCount;
            if (lastFlightSnowDustAttemptTick == currentTick)
                return;
            lastFlightSnowDustAttemptTick = currentTick;

            if (flightSnowDustRolls == 0)
            {
                SariaDebug.LogSilent(
                    "IceWaterBallSnowDustEmission",
                    $"First eligible tick={currentTick}, projectile={Projectile.whoAmI}, "
                        + $"numUpdates={Projectile.numUpdates}, extraUpdates={Projectile.extraUpdates}, "
                        + $"phase={chilledVisualPhase}, rollsPerTick={FlightSnowDustAttemptsPerTick}.");
            }

            // ColdWaveCenter rolls once per AI update with extraUpdates = 1.
            // Use the game tick, not numUpdates: legacy tML reaches AI at -1.
            for (int attempt = 0; attempt < FlightSnowDustAttemptsPerTick; attempt++)
            {
                flightSnowDustRolls++;
                if (!Main.rand.NextBool(7))
                    continue;

                if (!SnowfallDust.TrySpawn(Projectile.Center, out Dust snow, spreadRadius: 32f))
                {
                    flightSnowDustSpawnFailures++;
                    if (flightSnowDustSpawnFailures == 1)
                    {
                        SariaDebug.LogSilent(
                            "IceWaterBallSnowDustEmission",
                            $"First rejected spawn tick={currentTick}, projectile={Projectile.whoAmI}, "
                                + $"rolls={flightSnowDustRolls}, origin={Projectile.Center}, "
                                + $"possibleCause=CapacityOrTerrain, requestedDustSlots={SnowfallDust.SlotsPerFlake}, "
                                + $"activeDustSlots={SnowfallDust.CountActiveSlots()}, "
                                + $"spawnLimit={SnowfallDust.SpawnLimit}, "
                                + $"effectiveDustCapacity={SnowfallDust.EffectiveDustCapacity}.");
                    }
                    continue;
                }

                flightSnowDustsSpawned++;
                if (flightSnowDustsSpawned == 1)
                {
                    SariaDebug.LogSilent(
                        "IceWaterBallSnowDustEmission",
                        $"First live snow dust tick={currentTick}, projectile={Projectile.whoAmI}, "
                            + $"rolls={flightSnowDustRolls}, dustType={snow.type}, dustSlots={SnowfallDust.SlotsPerFlake}, "
                            + $"velocity={snow.velocity}, scale={snow.scale}, alpha={snow.alpha}.");
                }
            }
        }

        private void SpawnFlightIceShimmerWave()
        {
            if (flightIceShimmersSpawned >= FlightIceShimmerMaximum)
                return;

            int remaining = FlightIceShimmerMaximum - flightIceShimmersSpawned;
            int spawnCount = Math.Min(FlightIceShimmerDustPerWave, remaining);
            int dustType = ModContent.DustType<IceShimmerDust>();
            float phaseScale = GetChilledVisualScale();
            float minimumRadius = Math.Max(
                2f,
                ImageRadius
                    * phaseScale
                    * BallShimmerMinimumRadiusMultiplier);
            float maximumRadius = Math.Max(
                minimumRadius,
                ImageRadius
                    * phaseScale
                    * BallShimmerMaximumRadiusMultiplier);
            for (int i = 0; i < spawnCount; i++)
            {
                if (!VisualDustLimiter.TryReserveChilledWaterBallDustSlot())
                    break;

                float distance = MathF.Sqrt(MathHelper.Lerp(
                    minimumRadius * minimumRadius,
                    maximumRadius * maximumRadius,
                    Main.rand.NextFloat()));
                float angle = Main.rand.NextFloat(MathHelper.TwoPi);
                Dust shimmer = Dust.NewDustPerfect(
                    Projectile.Center + angle.ToRotationVector2() * distance,
                    dustType,
                    Vector2.Zero,
                    Scale: Main.rand.NextFloat(
                        BallShimmerMinimumScale,
                        BallShimmerMaximumScale));
                shimmer.noGravity = true;
                shimmer.velocity = Vector2.Zero;
                shimmer.fadeIn = Math.Max(0.1f, shimmer.scale);
                flightIceShimmersSpawned++;
            }
        }

        private void SpawnFrozenTileShimmerWave()
        {
            int centerTileX = (int)(Projectile.Center.X / 16f);
            int centerTileY = (int)(Projectile.Center.Y / 16f);
            int activeTileCount = 0;
            int spawnedCount = 0;
            int dustType = ModContent.DustType<IceShimmerDust>();

            for (int offsetX = -FrozenTileShimmerNeighborhood;
                offsetX <= FrozenTileShimmerNeighborhood;
                offsetX++)
            {
                for (int offsetY = -FrozenTileShimmerNeighborhood;
                    offsetY <= FrozenTileShimmerNeighborhood;
                    offsetY++)
                {
                    if (spawnedCount >= FrozenTileShimmerPerWave)
                        break;

                    int tileX = centerTileX + offsetX;
                    int tileY = centerTileY + offsetY;
                    if (!WorldGen.InWorld(tileX, tileY, 1)
                        || !TileGlowManager.TryGetActiveGlowTile(
                            tileX,
                            tileY,
                            out int buriedDepth)
                        || buriedDepth > 1)
                    {
                        continue;
                    }

                    activeTileCount++;
                    if (!Main.rand.NextBool(3)
                        || !VisualDustLimiter.TryReserveChilledWaterBallDustSlot())
                    {
                        continue;
                    }

                    Vector2 tileCenter = new Vector2(
                        tileX * 16f + 8f,
                        tileY * 16f + 8f);
                    Dust shimmer = Dust.NewDustPerfect(
                        tileCenter + Main.rand.NextVector2Circular(5f, 5f),
                        dustType,
                        Vector2.Zero,
                        Scale: Main.rand.NextFloat(
                            FrozenTileShimmerMinimumScale,
                            FrozenTileShimmerMaximumScale));
                    shimmer.noGravity = true;
                    shimmer.velocity = Vector2.Zero;
                    shimmer.fadeIn = Math.Max(0.1f, shimmer.scale);
                    spawnedCount++;
                    frozenTileShimmersSpawned++;
                }
            }

            if (!frozenTileDiagnosticLogged)
            {
                frozenTileDiagnosticLogged = true;
                SariaDebug.LogSilent(
                    "IceWaterBallVisuals",
                    $"Frozen-tile shimmer sample projectile={Projectile.whoAmI}, "
                        + $"activeDepth01Tiles={activeTileCount}, "
                        + $"spawnedThisWave={spawnedCount}, "
                        + $"neighborhood={FrozenTileShimmerNeighborhood * 2 + 1}x"
                        + $"{FrozenTileShimmerNeighborhood * 2 + 1}.");
            }
        }

        private void LogFlightVisualDiagnostics()
        {
            if (flightVisualDiagnosticLogged || Main.dedServ)
                return;

            flightVisualDiagnosticLogged = true;
            SariaDebug.LogSilent(
                "IceWaterBallVisuals",
                $"Flight visuals ended projectile={Projectile.whoAmI}, "
                    + $"snowDusts={flightSnowDustsSpawned}, "
                    + $"snowDustRolls={flightSnowDustRolls}, snowDustSpawnFailures={flightSnowDustSpawnFailures}, "
                    + $"ballShimmers={flightIceShimmersSpawned}/{FlightIceShimmerMaximum}, "
                    + $"tileShimmers={frozenTileShimmersSpawned}.");
        }

        internal void ReleaseAtVelocity(Vector2 launchVelocity)
        {
            IceWaterBallStuckDiagnostics.LogReleaseCommand(
                Projectile,
                "ReleaseAtVelocity",
                launchVelocity,
                releaseCommitted,
                IsExpiring);
            if (IsExpiring || releaseCommitted)
                return;

            releaseCommitted = true;
            CaptureReleaseVector(launchVelocity);
            SetVelocity(launchVelocity, "SariaRelease");
            Projectile.friendly = true;
            Projectile.tileCollide = false;
            releaseSplashSequence++;
            TriggerReleaseSplash();
            Projectile.netUpdate = true;

            SariaDebug.LogSilent(
                "WaterBall",
                $"Ice WaterBall released projectile={Projectile.whoAmI}, "
                    + $"center={Projectile.Center}, velocity={Projectile.velocity}, "
                    + $"speed={Projectile.velocity.Length()}, "
                    + $"releaseSpeedLimit={ReleaseSpeed}.");
        }

        internal void AssignTarget(
            int npcIndex,
            int npcType,
            Vector2 targetCenter,
            bool isFixedPointShot)
        {
            if (releaseCommitted
                || hasTargetAssignment
                || npcIndex < 0
                || npcType < 0)
            {
                return;
            }

            hasTargetAssignment = true;
            assignedTargetNpcIndex = npcIndex;
            assignedTargetNpcType = npcType;
            assignedTargetCenter = targetCenter;
            assignedTargetLost = false;
            fixedPointShot = isFixedPointShot;
            lastObservedTargetCenter = targetCenter;
            hasLastObservedTargetCenter = true;
            Projectile.netUpdate = true;

            SariaDebug.LogSilent(
                "IceWaterBallTargeting",
                $"Assigned target projectile={Projectile.whoAmI}, "
                    + $"npc={assignedTargetNpcIndex}, "
                    + $"type={assignedTargetNpcType}, "
                    + $"center={assignedTargetCenter}, "
                    + $"fixedPoint={fixedPointShot}, "
                    + $"netMode={Main.netMode}.");
        }

        private void CaptureReleaseVector(Vector2 launchVelocity)
        {
            originalLaunchVelocity = launchVelocity;
            if (!IsFinite(launchVelocity)
                || launchVelocity.LengthSquared() <= 0.0001f)
            {
                hasReleaseVector = false;
                originalLaunchDirection = Vector2.Zero;
                return;
            }

            originalLaunchDirection = launchVelocity;
            originalLaunchDirection.Normalize();
            hasReleaseVector = true;
        }

        private bool IsHeldBySaria =>
            IsStarting
                || SariaAttackAttachmentGlobalProjectile.IsFollowingHand(Projectile)
                || (sariaManaged && !releaseCommitted);

        private bool IsReleased =>
            releaseCommitted
                && !IsHeldBySaria
                && !IsExpiring;

        private bool IsLifecycleAuthority =>
            Main.netMode == Terraria.ID.NetmodeID.SinglePlayer
                || Main.netMode == Terraria.ID.NetmodeID.Server
                || (Main.netMode == Terraria.ID.NetmodeID.MultiplayerClient
                    && Main.myPlayer == Projectile.owner);

        private bool IsCourseCorrectionAuthority =>
            Main.netMode == Terraria.ID.NetmodeID.SinglePlayer
                || (Main.netMode == Terraria.ID.NetmodeID.MultiplayerClient
                    && Main.myPlayer == Projectile.owner);

        private void EnsureLifecycleState()
        {
            if (lifecycleInitialized)
                return;

            lifecycleInitialized = true;
            sariaManaged = Projectile.ai[0] >= 0f;
        }

        private void CommitStandaloneRelease()
        {
            if (releaseCommitted || IsExpiring)
                return;

            IceWaterBallStuckDiagnostics.LogReleaseCommand(
                Projectile,
                "CommitStandaloneRelease",
                Projectile.velocity,
                releaseCommitted,
                IsExpiring);
            releaseCommitted = true;
            CaptureReleaseVector(Projectile.velocity);
            releaseSplashSequence++;
            TriggerReleaseSplash();
            Projectile.netUpdate = true;
            SariaDebug.LogSilent(
                "WaterBall",
                $"Standalone Ice WaterBall released projectile={Projectile.whoAmI}, "
                    + $"center={Projectile.Center}, velocity={Projectile.velocity}, "
                    + $"speed={Projectile.velocity.Length()}.");
        }

        private void RecordStuckDiagnosticState(string checkpoint)
        {
            bool attachmentFollowing =
                SariaAttackAttachmentGlobalProjectile.IsFollowingHand(
                    Projectile);
            bool stateChanged = !stuckDiagnosticStateInitialized
                || stuckDiagnosticLastFollowing != attachmentFollowing
                || stuckDiagnosticLastReleaseCommitted != releaseCommitted
                || stuckDiagnosticLastStarting != IsStarting
                || stuckDiagnosticLastExpiring != IsExpiring;
            bool pendingSariaProjectile = sariaManaged && !releaseCommitted;
            bool shouldSamplePending = pendingSariaProjectile
                && (attachmentFollowing || !IsStarting);

            if (stateChanged
                || (shouldSamplePending && stuckDiagnosticCooldown <= 0))
            {
                IceWaterBallStuckDiagnostics.LogProjectileState(
                    Projectile,
                    checkpoint,
                    sariaManaged,
                    attachmentFollowing,
                    releaseCommitted,
                    IsStarting,
                    IsExpiring,
                    stuckDiagnosticCooldown);
                stuckDiagnosticCooldown =
                    IceWaterBallStuckDiagnostics.StationarySampleIntervalTicks;
            }

            if (stuckDiagnosticCooldown > 0)
                stuckDiagnosticCooldown--;

            stuckDiagnosticStateInitialized = true;
            stuckDiagnosticLastFollowing = attachmentFollowing;
            stuckDiagnosticLastReleaseCommitted = releaseCommitted;
            stuckDiagnosticLastStarting = IsStarting;
            stuckDiagnosticLastExpiring = IsExpiring;
        }

        private void UpdateReleaseCollisionState()
        {
            bool cannotInteract = !IsReleased;
            Projectile.friendly = !cannotInteract;
            Projectile.tileCollide = false;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            base.SendExtraAI(writer);
            writer.Write(releaseCommitted);
            writer.Write(releaseSplashSequence);
            writer.Write(hasTargetAssignment);
            writer.Write(assignedTargetNpcIndex);
            writer.Write(assignedTargetNpcType);
            writer.Write(assignedTargetCenter.X);
            writer.Write(assignedTargetCenter.Y);
            writer.Write(fixedPointShot);
            writer.Write(hasReleaseVector);
            writer.Write(originalLaunchVelocity.X);
            writer.Write(originalLaunchVelocity.Y);
            SendPlannedShot(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            base.ReceiveExtraAI(reader);

            bool previousReleaseCommitted = releaseCommitted;
            int previousSplashSequence = releaseSplashSequence;
            bool remoteReleaseCommitted = reader.ReadBoolean();
            int remoteReleaseSplashSequence = Math.Max(0, reader.ReadInt32());
            bool remoteHasTargetAssignment = reader.ReadBoolean();
            int remoteTargetNpcIndex = reader.ReadInt32();
            int remoteTargetNpcType = reader.ReadInt32();
            Vector2 remoteTargetCenter = new Vector2(
                reader.ReadSingle(),
                reader.ReadSingle());
            bool remoteFixedPointShot = reader.ReadBoolean();
            bool remoteHasReleaseVector = reader.ReadBoolean();
            Vector2 remoteOriginalLaunchVelocity = new Vector2(
                reader.ReadSingle(),
                reader.ReadSingle());
            ReceivePlannedShot(reader);
            if (remoteReleaseCommitted)
                releaseCommitted = true;

            hasTargetAssignment = remoteHasTargetAssignment;
            assignedTargetNpcIndex = remoteHasTargetAssignment
                ? remoteTargetNpcIndex
                : -1;
            assignedTargetNpcType = remoteHasTargetAssignment
                ? remoteTargetNpcType
                : -1;
            assignedTargetCenter = remoteTargetCenter;
            assignedTargetLost = false;
            fixedPointShot = remoteFixedPointShot;
            hasReleaseVector = remoteHasReleaseVector;
            originalLaunchVelocity = remoteOriginalLaunchVelocity;
            if (hasReleaseVector
                && originalLaunchVelocity.LengthSquared() > 0.0001f)
            {
                originalLaunchDirection = originalLaunchVelocity;
                originalLaunchDirection.Normalize();
            }

            if (hasTargetAssignment && !hasLastObservedTargetCenter)
            {
                lastObservedTargetCenter = assignedTargetCenter;
                hasLastObservedTargetCenter = true;
            }

            if (remoteReleaseSplashSequence > releaseSplashSequence)
            {
                releaseSplashSequence = remoteReleaseSplashSequence;
                TriggerReleaseSplash();
            }

            if (previousReleaseCommitted != releaseCommitted
                || previousSplashSequence != releaseSplashSequence)
            {
                IceWaterBallStuckDiagnostics.LogReceiveExtraAI(
                    Projectile,
                    previousReleaseCommitted,
                    releaseCommitted,
                    remoteReleaseCommitted,
                    previousSplashSequence,
                    releaseSplashSequence,
                    remoteReleaseSplashSequence,
                    SariaAttackAttachmentGlobalProjectile.IsFollowingHand(
                        Projectile),
                    sariaManaged,
                    IsStarting,
                    IsExpiring);
            }
        }

        private void UpdateInnerNpcTouchCooldowns()
        {
            for (int i = 0; i < innerNpcTouchCooldowns.Length; i++)
            {
                if (innerNpcTouchCooldowns[i] > 0)
                    innerNpcTouchCooldowns[i]--;
            }
        }

        private void TryApplyLimitedCourseCorrection()
        {
            if (!hasTargetAssignment
                || fixedPointShot
                || !hasReleaseVector)
            {
                return;
            }

            bool targetMoved = false;
            Vector2 targetMovement = Vector2.Zero;
            if (TryGetAssignedTargetCenter(out Vector2 currentTargetCenter))
            {
                if (!hasLastObservedTargetCenter)
                {
                    lastObservedTargetCenter = currentTargetCenter;
                    hasLastObservedTargetCenter = true;
                }
                else
                {
                    targetMovement = currentTargetCenter
                        - lastObservedTargetCenter;
                    targetMoved = targetMovement.LengthSquared()
                        > TargetMovementEpsilonSquared;
                    if (targetMoved)
                        lastObservedTargetCenter = currentTargetCenter;
                }
            }

            if (!targetMoved)
                return;

            Vector2 lateralDirection = new Vector2(
                -originalLaunchDirection.Y,
                originalLaunchDirection.X);
            float targetLateralMovement = Vector2.Dot(
                targetMovement,
                lateralDirection);
            if (Math.Abs(targetLateralMovement) <= 0.001f)
                return;

            float forwardSpeed = originalLaunchVelocity.Length();
            float currentLateralSpeed = Vector2.Dot(
                Projectile.velocity,
                lateralDirection);
            float desiredLateralSpeed = MathHelper.Clamp(
                currentLateralSpeed
                    + Math.Sign(targetLateralMovement)
                        * CourseCorrectionStep,
                -MaximumCourseCorrection,
                MaximumCourseCorrection);
            Vector2 correctedVelocity = BuildCourseVelocity(
                lateralDirection,
                forwardSpeed,
                desiredLateralSpeed);
            if (!IsFinite(correctedVelocity)
                || Vector2.DistanceSquared(
                    correctedVelocity,
                    Projectile.velocity)
                    <= 0.0001f)
            {
                return;
            }

            SetVelocity(correctedVelocity, "AssignedTargetMoved");
            Projectile.netUpdate = true;
        }

        private bool TryGetAssignedTargetCenter(out Vector2 targetCenter)
        {
            targetCenter = default;
            if (assignedTargetLost
                || !Main.npc.IndexInRange(assignedTargetNpcIndex))
            {
                if (!Main.npc.IndexInRange(assignedTargetNpcIndex))
                    assignedTargetLost = true;
                return false;
            }

            NPC target = Main.npc[assignedTargetNpcIndex];
            if (!target.active || target.type != assignedTargetNpcType)
            {
                assignedTargetLost = true;
                return false;
            }

            if (!target.CanBeChasedBy(Projectile))
            {
                return false;
            }

            targetCenter = target.Center;
            return true;
        }

        private Vector2 BuildCourseVelocity(
            Vector2 lateralDirection,
            float forwardSpeed,
            float lateralSpeed)
        {
            return originalLaunchDirection * forwardSpeed
                + lateralDirection * lateralSpeed;
        }

        private static bool IsFinite(Vector2 value)
        {
            return !float.IsNaN(value.X)
                && !float.IsNaN(value.Y)
                && !float.IsInfinity(value.X)
                && !float.IsInfinity(value.Y);
        }

        private bool TryHandleActiveFlightTileContact()
        {
            if (!IsReleased || base.IsExpirationFinalPhase)
                return false;

            float radius = InnerCollisionRadius * Projectile.scale;
            Vector2 currentCenter = Projectile.Center;
            Vector2 velocity = Projectile.velocity;
            bool currentContact = IntersectsSolidTileCircle(
                currentCenter,
                radius);
            bool nextContact = !currentContact
                && velocity.LengthSquared() > 0.0001f
                && IntersectsSolidTileCircle(
                    currentCenter + velocity,
                    radius);
            if (!currentContact && !nextContact)
                return false;

            SetVelocity(Vector2.Zero, "ActiveFlightCircularTileContact");
            BeginExpiration("ActiveFlightCircularTileContact");
            Projectile.netUpdate = true;

            if (!activeFlightTileContactDiagnosticLogged)
            {
                activeFlightTileContactDiagnosticLogged = true;
                SariaDebug.LogSilent(
                    "IceWaterBallCollision",
                    $"Stopped active-flight chilled projectile={Projectile.whoAmI} "
                        + "at its current position after the circular inner hitbox "
                        + $"touched a non-passable tile; radius={radius:0.0}px, "
                        + $"currentContact={currentContact}, "
                        + $"nextContact={nextContact}, "
                        + $"velocityBeforeStop={velocity}.");
            }

            return true;
        }

        private void TryStopAtFinalPhaseTileContact()
        {
            if (finalPhaseTileContactStopped)
                return;

            float radius = HitboxRadius * Projectile.scale;
            if (!IntersectsSolidTileCircle(Projectile.Center, radius))
                return;

            finalPhaseTileContactStopped = true;
            SetVelocity(Vector2.Zero, "FinalPhaseCircularTileContact");
            Projectile.netUpdate = true;
            SariaDebug.LogSilent(
                "IceWaterBallCollision",
                $"Stopped final-phase chilled projectile={Projectile.whoAmI} "
                    + "after its circular hitbox touched a non-passable tile; "
                    + $"radius={radius:0.0}px, center={Projectile.Center}.");
        }

        private void TryHandleInnerNpcTouch()
        {
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC target = Main.npc[i];
                if (!target.active
                    || !target.CanBeChasedBy(Projectile)
                    || innerNpcTouchCooldowns[i] > 0
                    || !SapphireBarrierHealing.IntersectsBarrierCircle(
                        Projectile.Hitbox,
                        target.Hitbox,
                        InnerCollisionRadius * Projectile.scale))
                {
                    continue;
                }

                innerNpcTouchCooldowns[i] = InnerNpcTouchCooldownTicks;
                SetVelocity(Vector2.Zero, "InnerNpcTouch");
                Projectile.tileCollide = false;
                BeginExpiration("InnerNpcTouch");
                return;
            }
        }

        internal static bool IntersectsSolidTileCircle(Vector2 circleCenter, float radius)
        {
            int leftTile = (int)MathF.Floor(
                (circleCenter.X - radius) / 16f);
            int rightTile = (int)MathF.Floor(
                (circleCenter.X + radius) / 16f);
            int topTile = (int)MathF.Floor(
                (circleCenter.Y - radius) / 16f);
            int bottomTile = (int)MathF.Floor(
                (circleCenter.Y + radius) / 16f);

            for (int tileX = leftTile; tileX <= rightTile; tileX++)
            {
                for (int tileY = topTile; tileY <= bottomTile; tileY++)
                {
                    if (tileX < 0
                        || tileY < 0
                        || tileX >= Main.maxTilesX
                        || tileY >= Main.maxTilesY)
                    {
                        return true;
                    }

                    Tile tile = Main.tile[tileX, tileY];
                    if (!IsNonPassableSolidTile(tile))
                        continue;

                    Rectangle tileHitbox = new Rectangle(
                        tileX * 16,
                        tileY * 16,
                        16,
                        16);
                    if (CircularHitboxUtility.Intersects(
                        circleCenter,
                        tileHitbox,
                        radius))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsNonPassableSolidTile(Tile tile)
        {
            if (!tile.HasTile || tile.IsActuated)
                return false;

            ushort tileType = tile.TileType;
            return Main.tileSolid[tileType]
                && !Main.tileSolidTop[tileType];
        }

        public override bool? CanDamage()
        {
            return IsReleased;
        }

        public override bool MinionContactDamage()
        {
            return IsReleased;
        }

        public override bool? Colliding(
            Rectangle projHitbox,
            Rectangle targetHitbox)
        {
            if (!IsReleased)
                return false;

            return base.Colliding(projHitbox, targetHitbox);
        }

        public override bool? CanHitNPC(NPC target)
        {
            if (!IsReleased)
                return false;

            return target.CanBeChasedBy(Projectile);
        }

        private void TriggerReleaseSplash()
        {
            if (releaseSplashTriggered)
                return;

            releaseSplashTriggered = true;
            SpawnReleaseSplash();
        }

        private void SetVelocity(Vector2 newVelocity, string reason)
        {
            Vector2 oldVelocity = Projectile.velocity;
            Projectile.velocity = newVelocity;
            SariaDebug.LogSilent(
                "WaterBall",
                $"Ice WaterBall velocity write reason={reason}, "
                    + $"projectile={Projectile.whoAmI}, owner={Projectile.owner}, "
                    + $"old={oldVelocity}, new={newVelocity}, "
                    + $"released={releaseCommitted}, starting={IsStarting}, "
                    + $"expiring={IsExpiring}, netMode={Main.netMode}.");
        }

    }
}
