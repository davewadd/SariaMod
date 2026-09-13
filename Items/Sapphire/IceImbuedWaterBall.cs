using System;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Diagnostics;
using SariaMod.Items.Strange;

namespace SariaMod.Items.Sapphire
{
    public sealed class IceImbuedWaterBall : WaterBall
    {
        private const float SariaDamageMultiplier = 0.26f;
        internal const float ReleaseSpeed = 6f;
        internal const float InnerCollisionRadius = 10f;
        private const int InnerNpcTouchCooldownTicks = 20;
        private const float TargetMovementEpsilonSquared = 0.25f;
        private const float CourseCorrectionStep = 0.75f;
        private const float MaximumCourseCorrection = 2f;
        private const float TileAvoidanceStep = 1.5f;
        private readonly int[] innerNpcTouchCooldowns = new int[Main.maxNPCs];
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

        public override string Texture => "SariaMod/Items/Sapphire/WaterBall";

        protected override bool IsIceImbued => true;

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
            if (IsReleased && IsLifecycleAuthority)
            {
                UpdateInnerNpcTouchCooldowns();
                if (IsCourseCorrectionAuthority)
                    TryApplyLimitedCourseCorrection();
                TryHandleInnerTileCollision();
                TryHandleInnerNpcTouch();
            }

            base.AI();
            RecordStuckDiagnosticState("AfterBaseAI");
            if (!sariaManaged && !IsStarting)
                CommitStandaloneRelease();
            UpdateReleaseCollisionState();

            if (!IsReleased)
                return;

            Projectile.SariaBaseDamage();
            Projectile.damage = Math.Max(
                1,
                (int)(Projectile.damage * SariaDamageMultiplier));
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

            Vector2 startCenter = Projectile.Center;
            bool tileThreat = !IsInnerPathClear(
                startCenter,
                startCenter + Projectile.velocity,
                Projectile.scale);
            if (!targetMoved && !tileThreat)
                return;

            Vector2 lateralDirection = new Vector2(
                -originalLaunchDirection.Y,
                originalLaunchDirection.X);
            float forwardSpeed = originalLaunchVelocity.Length();
            float currentLateralSpeed = Vector2.Dot(
                Projectile.velocity,
                lateralDirection);
            float desiredLateralSpeed = currentLateralSpeed;
            if (targetMoved)
            {
                float targetLateralMovement = Vector2.Dot(
                    targetMovement,
                    lateralDirection);
                if (Math.Abs(targetLateralMovement) > 0.001f)
                {
                    desiredLateralSpeed = MathHelper.Clamp(
                        currentLateralSpeed
                            + Math.Sign(targetLateralMovement)
                                * CourseCorrectionStep,
                        -MaximumCourseCorrection,
                        MaximumCourseCorrection);
                }
            }

            if (!TryGetClearCourseVelocity(
                startCenter,
                lateralDirection,
                forwardSpeed,
                desiredLateralSpeed,
                currentLateralSpeed,
                out Vector2 correctedVelocity))
            {
                return;
            }

            if (Vector2.DistanceSquared(
                    correctedVelocity,
                    Projectile.velocity)
                <= 0.0001f)
            {
                return;
            }

            SetVelocity(
                correctedVelocity,
                tileThreat && !targetMoved
                    ? "InnerTileAvoidance"
                    : "AssignedTargetMoved");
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

        private bool TryGetClearCourseVelocity(
            Vector2 startCenter,
            Vector2 lateralDirection,
            float forwardSpeed,
            float desiredLateralSpeed,
            float currentLateralSpeed,
            out Vector2 correctedVelocity)
        {
            Vector2 preferredVelocity = BuildCourseVelocity(
                lateralDirection,
                forwardSpeed,
                desiredLateralSpeed);
            if (IsInnerPathClear(
                startCenter,
                startCenter + preferredVelocity,
                Projectile.scale))
            {
                correctedVelocity = preferredVelocity;
                return true;
            }

            float positiveLateralSpeed = MathHelper.Clamp(
                desiredLateralSpeed + TileAvoidanceStep,
                -MaximumCourseCorrection,
                MaximumCourseCorrection);
            Vector2 positiveVelocity = BuildCourseVelocity(
                lateralDirection,
                forwardSpeed,
                positiveLateralSpeed);
            if (Math.Abs(positiveLateralSpeed - desiredLateralSpeed)
                    > 0.001f
                && IsInnerPathClear(
                    startCenter,
                    startCenter + positiveVelocity,
                    Projectile.scale))
            {
                correctedVelocity = positiveVelocity;
                return true;
            }

            float negativeLateralSpeed = MathHelper.Clamp(
                desiredLateralSpeed - TileAvoidanceStep,
                -MaximumCourseCorrection,
                MaximumCourseCorrection);
            Vector2 negativeVelocity = BuildCourseVelocity(
                lateralDirection,
                forwardSpeed,
                negativeLateralSpeed);
            if (Math.Abs(negativeLateralSpeed - desiredLateralSpeed)
                    > 0.001f
                && IsInnerPathClear(
                    startCenter,
                    startCenter + negativeVelocity,
                    Projectile.scale))
            {
                correctedVelocity = negativeVelocity;
                return true;
            }

            // If the current path was safe before a target-only correction,
            // keep it rather than steering into a tile. If it was not safe,
            // the existing inner collision handler will perform its normal
            // burst transition.
            Vector2 currentVelocity = BuildCourseVelocity(
                lateralDirection,
                forwardSpeed,
                currentLateralSpeed);
            if (IsInnerPathClear(
                startCenter,
                startCenter + currentVelocity,
                Projectile.scale))
            {
                correctedVelocity = currentVelocity;
                return true;
            }

            correctedVelocity = default;
            return false;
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

        private void TryHandleInnerTileCollision()
        {
            Vector2 velocity = Projectile.velocity;
            float speed = velocity.Length();
            if (speed <= 0.001f)
                return;

            Vector2 startCenter = Projectile.Center;
            Vector2 endCenter = startCenter + velocity;
            if (!TryGetInnerTileCollisionCenter(
                startCenter,
                endCenter,
                Projectile.scale,
                out Vector2 collisionCenter))
            {
                return;
            }

            Projectile.Center = collisionCenter;
            SetVelocity(Vector2.Zero, "InnerTileCollide");
            Projectile.tileCollide = false;
            BeginExpiration("InnerTileCollide");
        }

        /// <summary>
        /// Tests the same swept inner circle used by the released Ice WaterBall.
        /// This is exposed only as geometry so Saria can reject an impossible
        /// shot before release. It does not inspect targets or alter projectile
        /// state.
        /// </summary>
        internal static bool IsInnerPathClear(
            Vector2 startCenter,
            Vector2 endCenter,
            float projectileScale)
        {
            return !TryGetInnerTileCollisionCenter(
                startCenter,
                endCenter,
                projectileScale,
                out _);
        }

        private static bool TryGetInnerTileCollisionCenter(
            Vector2 startCenter,
            Vector2 endCenter,
            float projectileScale,
            out Vector2 collisionCenter)
        {
            Vector2 travel = endCenter - startCenter;
            float speed = travel.Length();
            float radius = InnerCollisionRadius * projectileScale;
            int sampleCount = Math.Max(
                1,
                (int)MathF.Ceiling(
                    speed / Math.Max(1f, radius * 0.5f)));

            for (int sampleIndex = 0; sampleIndex <= sampleCount; sampleIndex++)
            {
                float progress = sampleIndex / (float)sampleCount;
                Vector2 sampleCenter = Vector2.Lerp(
                    startCenter,
                    endCenter,
                    progress);
                if (!IntersectsInnerSolidTile(sampleCenter, radius))
                    continue;

                collisionCenter = sampleCenter;
                return true;
            }

            collisionCenter = default;
            return false;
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

        private static bool IntersectsInnerSolidTile(Vector2 circleCenter, float radius)
        {
            int leftTile = (int)MathF.Floor(
                (circleCenter.X - radius) / 16f);
            int rightTile = (int)MathF.Floor(
                (circleCenter.X + radius) / 16f);
            int topTile = (int)MathF.Floor(
                (circleCenter.Y - radius) / 16f);
            int bottomTile = (int)MathF.Floor(
                (circleCenter.Y + radius) / 16f);
            Rectangle circleHitbox = new Rectangle(
                (int)(circleCenter.X - 44f),
                (int)(circleCenter.Y - 44f),
                88,
                88);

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
                    if (!IsInnerSolidTile(tile))
                        continue;

                    Rectangle tileHitbox = new Rectangle(
                        tileX * 16,
                        tileY * 16,
                        16,
                        16);
                    if (SapphireBarrierHealing.IntersectsBarrierCircle(
                        circleHitbox,
                        tileHitbox,
                        radius))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsInnerSolidTile(Tile tile)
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

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (!IsReleased)
                return false;

            SetVelocity(Vector2.Zero, "OnTileCollideFallback");
            Projectile.tileCollide = false;
            BeginExpiration("TileCollide");
            return false;
        }
    }
}
