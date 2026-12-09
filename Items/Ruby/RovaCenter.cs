using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Strange;
using SariaMod.Gores;
using SariaMod.TileGlow;
using SariaMod.Netcode;
using SariaMod.Performance;
using SariaMod.Diagnostics;

namespace SariaMod.Items.Ruby
{
    /// <summary>
    /// RovaCenter: the stationary fire emitter spawned after a successful charge.
    /// States:
    ///   0 = Firing (beam just spawned)
    ///   1 = Cooldown (beam expired, idle)
    ///   2 = Auto-aim (no player input for 10s, auto-targets enemy)
    ///   3 = Manual guidance (right-hold target within beam range, or red charge marker)
    /// </summary>
    [SariaSentry("Rova", MarkerColor = SariaSentryMarkerColor.Fire)]
    public partial class RovaCenter : ModProjectile
    {
        private int StateTimer;
        private int BeamCooldownTimer;
        private int AutoFireTimer;
        private float CurrentAngle;
        private float TargetAngle;
        private bool BeamFired;
        private bool InitialAimSet;
        private bool NextBeamAutoRotates;
        private int AutoTargetNpcIndex = -1;
        private ulong NextAutomaticSearchTick;
        private ulong NextAutomaticFireCheckTick;
        private bool DespawnEruptionSpawned;
        private int _idleTimer;
        private int ZtargetProjectileIndex = -1;
        private int ActiveBeamProjectileIndex = -1;

        private const float BeamRange = 2000f;
        private const float TrackTurnSpeed = 0.04f;
        private const float PortalAuraRadius = 112f;
        private const int PortalAuraBuffDuration = 4;
        internal const float AutoSweepTotalAngleValue = 6.8067847f; // 390 degrees: one full turn plus 30 degrees
        // ChargeFire1.wav is about 102 ticks long. ChargeFire2 starts after it
        // fully ends plus 1 second, then the beam waits 30 frames after
        // ChargeFire2 finishes before firing.
        private const int ChargeFire1SoundDurationTicks = 102;
        private const int DelayAfterChargeFire1Ticks = 60;
        internal const int ChargeFire2StartTicks = ChargeFire1SoundDurationTicks + DelayAfterChargeFire1Ticks;
        private const int ChargeFire2SoundDurationTicks = 36;
        private const int BeamDelayAfterChargeFire2Ticks = ChargeFire2SoundDurationTicks + 30;
        internal const int ChargeStartupTicks = ChargeFire2StartTicks + BeamDelayAfterChargeFire2Ticks;
        private const int DesiredBeamIntervalTicks = 10 * 60; // 10 seconds from one beam ending to the next beam firing
        private const int MinimumPostBeamChargeDelayTicks = 360; // 6 seconds before a new charge may begin
        internal const int NextChargeDelayTicks = DesiredBeamIntervalTicks - ChargeStartupTicks;
        private const int OverheatedScreenDurationTicks = 180;
        private bool ChargeFire2Started;
        private bool ChargeFire1PresentationStarted;
        private bool ChargeFire2SoundPlayed;
        private bool AwaitingBeamConfirmation;
        private bool HasActiveBeamThisTick;
        private int BeamShotSequence;
        private int CenterEpoch;
        private int ActiveBeamIdentity = -1;
        private int AdmissionRetryTimer;
        private int BeamSpawnRequestRetryTimer;
        private const int BeamSpawnRequestRetryTicks = 15;
        private int PendingBeamAdmissionAge;
        private int MissingActiveBeamAge;
        private int ClientPhaseMismatchAge;
        private bool ServerAmbiguousBeamTopology;
        private bool RetirementAnnounced;
        private RovaRetireReason PendingRetireReason = RovaRetireReason.Natural;
        private int RingGeneration;
        private bool AdmissionPersistenceUpgrade;
        private int AdmissionDamageScale = 1;
        private int SariaDamageScale = 1;
        private ulong AdmissionNonce;
        private bool SuppressLinkedCleanup;
        internal bool SuppressDespawnEruption;
        public bool ChargeFire2StartedValue => ChargeFire2Started;
        internal int CoreVisualChargeTimer => StateTimer;
        internal bool CoreVisualCharging => !BeamFired;
        internal bool CoreVisualForming => !BeamFired && BeamShotSequence == 0;
        internal bool CoreVisualResting => BeamFired && !AwaitingBeamConfirmation && BeamCooldownTimer > 0;
        internal int CoreVisualCooldownTicks => BeamCooldownTimer;
        internal int CoreVisualPrechargeTicks => BeamCooldownTimer - (NextChargeDelayTicks - 30);
        internal int BeamShotSequenceValue => BeamShotSequence;
        internal int CenterEpochValue => CenterEpoch;
        internal int ActiveBeamIdentityValue => ActiveBeamIdentity;
        internal int OwningSariaIdentity => (int)Projectile.ai[1];
        internal bool AwaitingBeamConfirmationValue => AwaitingBeamConfirmation;
        internal float CurrentAngleValue => CurrentAngle;
        internal bool NextBeamAutoRotatesValue => NextBeamAutoRotates;
        internal RovaCenterKey CenterKey =>
            new RovaCenterKey(Projectile.owner, Projectile.identity, CenterEpoch);
        internal bool HasActiveBeamValue => HasActiveBeamThisTick;
        internal bool HasRovaSentryPersistenceUpgrade => Projectile.ai[0] >= 0.5f;
        internal float ScreenHeatIntensity
        {
            get
            {
                if (!BeamFired)
                    return 0f;

                if (HasActiveBeamThisTick)
                    return 1f;

                if (BeamCooldownTimer <= 0 || BeamCooldownTimer >= OverheatedScreenDurationTicks)
                    return 0f;

                return 1f - BeamCooldownTimer / (float)OverheatedScreenDurationTicks;
            }
        }

        public override void SetStaticDefaults()
        {
            base.DisplayName.SetDefault("Saria");
            Main.projFrames[base.Projectile.type] = 1;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(CenterEpoch);
            writer.Write(AdmissionNonce);
            writer.Write(ActiveBeamIdentity);
            writer.Write(SariaDamageScale);
            writer.Write(Projectile.timeLeft);
            writer.Write(StateTimer);
            writer.Write(BeamCooldownTimer);
            writer.Write(AutoFireTimer);
            writer.Write(CurrentAngle);
            writer.Write(TargetAngle);
            writer.Write(BeamFired);
            writer.Write(InitialAimSet);
            writer.Write(NextBeamAutoRotates);
            writer.Write(AutoTargetNpcIndex);
            writer.Write(DespawnEruptionSpawned);
            writer.Write(_idleTimer);
            writer.Write(ChargeFire2Started);
            writer.Write(AwaitingBeamConfirmation);
            writer.Write(BeamShotSequence);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            int receivedCenterEpoch = reader.ReadInt32();
            ulong receivedAdmissionNonce = reader.ReadUInt64();
            int receivedActiveBeamIdentity = reader.ReadInt32();
            int receivedSariaDamageScale = reader.ReadInt32();
            int receivedTimeLeft = reader.ReadInt32();
            bool previousBeamFired = BeamFired;
            int receivedStateTimer = reader.ReadInt32();
            int receivedBeamCooldownTimer = reader.ReadInt32();
            int receivedAutoFireTimer = reader.ReadInt32();
            float receivedCurrentAngle = reader.ReadSingle();
            float receivedTargetAngle = reader.ReadSingle();
            bool receivedBeamFired = reader.ReadBoolean();
            bool receivedInitialAimSet = reader.ReadBoolean();
            bool receivedNextBeamAutoRotates = reader.ReadBoolean();
            int receivedAutoTargetNpcIndex = reader.ReadInt32();
            bool receivedDespawnEruptionSpawned = reader.ReadBoolean();
            int receivedIdleTimer = reader.ReadInt32();
            bool receivedChargeFire2Started = reader.ReadBoolean();
            bool receivedAwaitingBeamConfirmation = reader.ReadBoolean();
            int receivedBeamShotSequence = reader.ReadInt32();

            // Clients never author canonical center state. Reading the complete
            // payload keeps the stream aligned, but a stale or malicious client
            // snapshot cannot rewind the server's phase, timer, damage, or key.
            if (Main.netMode == NetmodeID.Server)
                return;

            CenterEpoch = receivedCenterEpoch;
            AdmissionNonce = receivedAdmissionNonce;
            ActiveBeamIdentity = receivedActiveBeamIdentity;
            SariaDamageScale = Math.Max(1, receivedSariaDamageScale);
            Projectile.timeLeft = Math.Max(1, receivedTimeLeft);
            StateTimer = receivedStateTimer;
            BeamCooldownTimer = receivedBeamCooldownTimer;
            AutoFireTimer = receivedAutoFireTimer;
            CurrentAngle = receivedCurrentAngle;
            TargetAngle = receivedTargetAngle;
            BeamFired = receivedBeamFired;
            InitialAimSet = receivedInitialAimSet;
            NextBeamAutoRotates = receivedNextBeamAutoRotates;
            AutoTargetNpcIndex = receivedAutoTargetNpcIndex;
            DespawnEruptionSpawned = receivedDespawnEruptionSpawned;
            _idleTimer = receivedIdleTimer;
            ChargeFire2Started = receivedChargeFire2Started;
            AwaitingBeamConfirmation = receivedAwaitingBeamConfirmation;
            BeamShotSequence = receivedBeamShotSequence;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (previousBeamFired && !BeamFired)
                {
                    ChargeFire1PresentationStarted = false;
                    ChargeFire2SoundPlayed = false;
                }
            }
        }

        public override void SetDefaults()
        {
            Projectile.width = 86;
            Projectile.height = 86;
            Projectile.netImportant = true;
            Projectile.alpha = 0;
            Projectile.hide = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 6000; // Base lifetime when fire upgrade 2 is inactive.
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.minionSlots = 0f;
            SuppressDespawnEruption = Main.netMode == NetmodeID.MultiplayerClient;
        }

        public override bool? CanCutTiles()
        {
            return false;
        }

        public override bool? CanHitNPC(NPC target)
        {
            return false;
        }

        public override bool MinionContactDamage()
        {
            return false;
        }

        public override void AI()
        {
            if (this is TestingStaffRovaCenter) { UpdateStaffTest(); return; }
            Player player = Main.player[Projectile.owner];
            bool isGameplayAuthority = Main.netMode != NetmodeID.MultiplayerClient;

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (CenterEpoch == 0)
                {
                    Projectile.timeLeft = 2;
                    Projectile.friendly = false;
                    AdmissionRetryTimer++;
                    if (Projectile.owner == Main.myPlayer
                        && (AdmissionRetryTimer == 1
                            || AdmissionRetryTimer >= 30))
                    {
                        AdmissionRetryTimer = 1;
                        RovaLifecycleNetworking.SendCenterAdmission(this);
                    }
                    return;
                }

                if (RovaLifecycleNetworking.IsRetired(CenterKey))
                {
                    SuppressDespawnEruption = true;
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
                    return;
                }
            }

            StateTimer++;
            Projectile.rotation += 0.025f;

            bool hasActiveOwningSaria = HasActiveOwningSaria();
            if (!hasActiveOwningSaria
                && Main.netMode == NetmodeID.MultiplayerClient)
            {
                // A joining client can receive the center before its linked
                // Saria. Keep the replica alive until the server supplies the
                // canonical parent or removes the center; clients never make
                // this parent-lifetime decision locally.
                Projectile.timeLeft = 2;
                Projectile.friendly = false;
                RovaLifecycleNetworking.RequestOwnerManifest(Projectile.owner);
                return;
            }

            Projectile owningSaria = FindOwningSaria();
            if (owningSaria != null
                && isGameplayAuthority)
            {
                int currentContactDamage = Math.Max(1, owningSaria.damage);
                int currentDamageScale = owningSaria.ModProjectile is Saria saria
                    ? saria.CurrentDamageScaleValue
                    : currentContactDamage;
                if (Projectile.damage != currentContactDamage
                    || SariaDamageScale != currentDamageScale)
                {
                    Projectile.damage = currentContactDamage;
                    SariaDamageScale = currentDamageScale;
                    RovaProjectileLink.SyncState(Projectile);
                }
            }

            // Start each local presentation once instead of depending on a
            // network packet arriving before one exact timer tick.
            if (!ChargeFire1PresentationStarted
                && StateTimer >= 1
                && Main.netMode != NetmodeID.Server)
            {
                ChargeFire1PresentationStarted = true;
                if (Main.myPlayer == Projectile.owner && StateTimer <= 2)
                {
                    SoundEngine.PlaySound(
                        new SoundStyle("SariaMod/Sounds/ChargeFire1"),
                        Projectile.Center);
                }
                RestartRovaRing();
            }

            if (isGameplayAuthority && !ChargeFire2Started && StateTimer >= ChargeFire2StartTicks)
            {
                ChargeFire2Started = true;
                RovaProjectileLink.SyncState(Projectile);
            }

            if (ChargeFire2Started && !ChargeFire2SoundPlayed && Main.myPlayer == Projectile.owner)
            {
                ChargeFire2SoundPlayed = true;
                if (StateTimer <= ChargeFire2StartTicks + 2)
                {
                    SoundEngine.PlaySound(
                        new SoundStyle("SariaMod/Sounds/ChargeFire2"),
                        Projectile.Center);
                }
            }

            // RovaCenter is a child of this player's exact Saria instance.
            // The server owns this decision in multiplayer and removes the
            // center immediately when that Saria is no longer active.
            if (isGameplayAuthority
                && (player.dead || !player.active || !hasActiveOwningSaria))
            {
                RetireCanonically(RovaRetireReason.ParentMissing);
                return;
            }

            if (TryHandleOwnerUnsummon(player))
            {
                return;
            }

            // Fire upgrade 2 removes natural expiration. Explicit owner
            // unsummoning and Saria's removal are handled above and still kill
            // the center immediately.
            if (HasRovaSentryPersistenceUpgrade)
                Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);

            RovaLavaCoreVisual.Update(Projectile);

            FairyPlayer modPlayer = player.Fairy();
            bool rightMouseBlocksCharge = modPlayer.LinkCable
                ? Main.myPlayer == Projectile.owner
                    && modPlayer.SariaRightControlDown
                : Main.netMode == NetmodeID.SinglePlayer && Main.mouseRight;
            bool playerCharging = modPlayer.SariaLeftControlDown
                && player.HeldItem.type == ModContent.ItemType<HealBall>()
                && !rightMouseBlocksCharge;
            int foundZtarget4 = FindOwnedZtarget4();
            if (!playerCharging
                && modPlayer.LinkCable
                && player.HeldItem.type == ModContent.ItemType<HealBall>()
                && foundZtarget4 >= 0)
            {
                // Link Cable uses the synchronized marker as proof of charging.
                playerCharging = true;
            }

            bool hasChargeTarget = foundZtarget4 >= 0 && playerCharging;
            bool hasRightClickTarget =
                !modPlayer.LinkCable && player.HasMinionAttackTargetNPC;
            bool hasGuideTarget = Projectile.TryGetOwnedZtargetRealTarget(
                BeamRange, out Vector2 guideTargetCenter)
                && Vector2.DistanceSquared(Projectile.Center, guideTargetCenter) > 0.0001f;

            if (!InitialAimSet)
            {
                InitialAimSet = true;
                if (hasGuideTarget)
                {
                    TargetAngle = (guideTargetCenter - Projectile.Center).ToRotation();
                }
                else if (foundZtarget4 >= 0)
                {
                    TargetAngle = (Main.projectile[foundZtarget4].Center - Projectile.Center).ToRotation();
                }
                else if (hasRightClickTarget
                    && Main.npc[player.MinionAttackTargetNPC].active)
                {
                    TargetAngle = (Main.npc[player.MinionAttackTargetNPC].Center - Projectile.Center).ToRotation();
                }
                else if (Main.myPlayer == Projectile.owner)
                {
                    TargetAngle = (Main.MouseWorld - Projectile.Center).ToRotation();
                }

                CurrentAngle = TargetAngle;
                if (isGameplayAuthority)
                {
                    RovaProjectileLink.SyncState(Projectile);
                }
            }

            RovaBeamTopologyObservation serverBeamTopology =
                RovaBeamTopologyObservation.NoBeam;
            RovaBeam uniqueServerBeam = null;
            bool suppressCooldownAdvanceThisTick = false;
            if (Main.netMode == NetmodeID.Server)
            {
                serverBeamTopology = ObserveServerBeamTopology(
                    out uniqueServerBeam);
                if (serverBeamTopology.Kind
                    == RovaBeamTopologyKind.Unique)
                {
                    RovaCenterWatchdogDecision decision =
                        EvaluateServerPhaseWatchdog(serverBeamTopology);
                    suppressCooldownAdvanceThisTick =
                        ApplyServerPhaseWatchdog(
                            decision,
                            uniqueServerBeam);
                }
            }

            // Check if a beam is currently alive. Exact accepted topology is
            // reconciled first on the server so a lost pointer cannot expire a
            // real beam or its nonpersistent center.
            RovaBeam attachedBeam = FindAttachedBeamVisual();
            bool hasActiveBeam = attachedBeam != null;
            HasActiveBeamThisTick = hasActiveBeam;

            if (hasActiveBeam)
                Projectile.timeLeft = Math.Max(Projectile.timeLeft, 2);
            else if (!HasRovaSentryPersistenceUpgrade
                && isGameplayAuthority
                && Projectile.timeLeft <= 1)
            {
                RetireCanonically(RovaRetireReason.Natural);
                return;
            }

            if (Main.netMode == NetmodeID.Server
                && serverBeamTopology.Kind
                    != RovaBeamTopologyKind.Unique)
            {
                RovaCenterWatchdogDecision decision =
                    EvaluateServerPhaseWatchdog(serverBeamTopology);
                suppressCooldownAdvanceThisTick |=
                    ApplyServerPhaseWatchdog(decision, uniqueServerBeam);
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
                UpdateClientPhaseWatchdog(hasActiveBeam);

            // Beam admission is a small idempotent request. Retrying it cannot
            // resend mutable beam timers or rewind the server's sweep state.
            if (Main.netMode == NetmodeID.MultiplayerClient
                && Main.myPlayer == Projectile.owner
                && AwaitingBeamConfirmation)
            {
                RovaBeam pendingBeam = FindBeamForCurrentShot(
                    includeUnaccepted: true);
                if (pendingBeam == null)
                {
                    FireBeam();
                    BeamSpawnRequestRetryTimer = 0;
                }
                else
                {
                    BeamSpawnRequestRetryTimer++;
                    if (BeamSpawnRequestRetryTimer
                        >= RovaLifecycleNetworking.BeamAdmissionRetryTicks)
                    {
                        BeamSpawnRequestRetryTimer = 0;
                        RovaLifecycleNetworking.SendBeamAdmission(pendingBeam);
                    }
                }
            }
            else if (isGameplayAuthority && AwaitingBeamConfirmation)
            {
                BeamSpawnRequestRetryTimer++;
                if (Main.netMode == NetmodeID.Server
                    && BeamSpawnRequestRetryTimer >= BeamSpawnRequestRetryTicks)
                {
                    BeamSpawnRequestRetryTimer = 0;
                    RovaProjectileLink.SyncState(Projectile);
                }

                if (Main.netMode == NetmodeID.Server
                    && PendingBeamAdmissionAge > 0
                    && PendingBeamAdmissionAge % 60 == 0)
                {
                    RovaLifecycleNetworking.SendOwnerManifestToClient(
                        Projectile.owner,
                        Projectile.owner,
                        includeSnapshots: true);
                }
            }

            // A beam has to finish before its cooldown can advance. This timer is
            // intentionally measured from the end of the last beam, so holding
            // the red charge marker cannot immediately fire another beam.
            if (BeamFired
                && !hasActiveBeam
                && !AwaitingBeamConfirmation
                && !suppressCooldownAdvanceThisTick)
            {
                BeamCooldownTimer++;
            }

            // Start the next charge at 10 seconds minus the charge sequence.
            // The resulting 372-tick delay is also later than the six-second
            // minimum requested after a beam ends.
            bool manualAttackRequested = hasGuideTarget || hasChargeTarget;
            bool canBeginNextCharge = isGameplayAuthority
                && BeamFired
                && !AwaitingBeamConfirmation
                && !hasActiveBeam
                && BeamCooldownTimer >= MinimumPostBeamChargeDelayTicks
                && BeamCooldownTimer >= NextChargeDelayTicks;
            NPC visibleAutoTarget = canBeginNextCharge && !manualAttackRequested
                ? FindVisibleAutoTarget()
                : null;
            bool hasVisibleAutoTarget = visibleAutoTarget != null;
            bool autoAttackRequested = !manualAttackRequested && hasVisibleAutoTarget;
            if (canBeginNextCharge
                && (manualAttackRequested || autoAttackRequested))
            {
                BeginChargeSequence();

                if (autoAttackRequested)
                {
                    AutoTargetNpcIndex = visibleAutoTarget.whoAmI;
                    UpdateAutomaticSweepAim(visibleAutoTarget);
                    NextBeamAutoRotates = true;
                }

                RovaProjectileLink.SyncState(Projectile);
            }

            // Auto-fire can only sweep clockwise. Keep its starting angle
            // counterclockwise of the predicted enemy, allowing the beam to
            // reach past its hitbox before the sweep crosses it.
            if (isGameplayAuthority && !BeamFired && !hasActiveBeam)
            {
                if (hasGuideTarget || foundZtarget4 >= 0)
                {
                    Vector2 cursorCenter = hasGuideTarget ? guideTargetCenter : Main.projectile[foundZtarget4].Center;
                    SetManualLaunchAim(cursorCenter);
                }
                else if (NextBeamAutoRotates)
                {
                    NPC automaticTarget = GetTrackedAutomaticTarget();
                    if (automaticTarget != null)
                        UpdateAutomaticSweepAim(automaticTarget);
                }
            }

            // STATE: FIRING (State 0)
            // Both inner sprite layers settle before the existing charge delay expires.
            if (isGameplayAuthority
                && ChargeFire2Started
                && StateTimer > ChargeStartupTicks
                && !BeamFired
                && !hasActiveBeam)
            {
                // Charging commits this shot. Refresh automatic aim if a
                // reachable enemy remains; otherwise sweep from the last aim
                // instead of waiting indefinitely for another target.
                if (!hasGuideTarget && foundZtarget4 < 0)
                {
                    TryPrepareAutomaticShot();
                    NextBeamAutoRotates = true;
                }

                BeamShotSequence =
                    RovaCenterPhaseWatchdog.AdvanceShotSequence(
                        BeamShotSequence);
                BeamFired = true;
                AwaitingBeamConfirmation = Main.netMode == NetmodeID.Server;
                ActiveBeamIdentity = -1;
                BeamSpawnRequestRetryTimer = 0;
                PendingBeamAdmissionAge = 0;
                MissingActiveBeamAge = 0;

                if (Main.netMode == NetmodeID.SinglePlayer)
                    FireBeam();

                if (Main.netMode == NetmodeID.Server)
                    RovaLifecycleNetworking.NotifyCenterShotArmed(this);
                else
                    RovaProjectileLink.SyncState(Projectile);
            }

            // STATE: AUTO-ROTATE (while auto-fire beam is active)
            if (isGameplayAuthority && BeamFired && hasActiveBeam && NextBeamAutoRotates)
            {
                AutoFireTimer++;

                if (AutoFireTimer > 260)
                {
                    NextBeamAutoRotates = false;
                    AutoFireTimer = 0;
                }
            }

            // Right-hold guidance takes priority; the red marker still aims normally.
            if (hasGuideTarget || hasChargeTarget)
            {
                Vector2 targetCenter = hasGuideTarget
                    ? guideTargetCenter
                    : Main.projectile[foundZtarget4].Center;
                Vector2 toTarget = targetCenter - Projectile.Center;
                TargetAngle = toTarget.ToRotation();

                // Continuously rotate toward target so next beam starts at correct angle
                float diff = MathHelper.WrapAngle(TargetAngle - CurrentAngle);
                if (Math.Abs(diff) > TrackTurnSpeed)
                    CurrentAngle += Math.Sign(diff) * TrackTurnSpeed;
                else
                    CurrentAngle = TargetAngle;

                // The shared charge sequence fires the beam when it completes.
            }
            // Preserve the selected-NPC fallback when no guide is in range.
            else if (hasRightClickTarget && !playerCharging && !NextBeamAutoRotates)
            {
                NPC targetNpc = Main.npc[player.MinionAttackTargetNPC];
                if (targetNpc.active)
                {
                    Vector2 toTarget = targetNpc.Center - Projectile.Center;
                    TargetAngle = toTarget.ToRotation();

                    // Continuously rotate toward target so next beam starts at correct angle
                    float diff = MathHelper.WrapAngle(TargetAngle - CurrentAngle);
                    if (Math.Abs(diff) > TrackTurnSpeed)
                        CurrentAngle += Math.Sign(diff) * TrackTurnSpeed;
                    else
                        CurrentAngle = TargetAngle;

                }
            }


            // RovaCenter remains until the owner clicks it with the HealBall.
            _idleTimer = 0;
            // Keep the nearby terrain superheated for the center's entire
            // lifetime, including its initial charge and idle periods.
            if (StateTimer % 15 == 0)
            {
                if (Main.netMode == NetmodeID.Server)
                {
                    TileHeatNetworking.SendRadiusHeatPacket(
                        Projectile.Center,
                        100f,
                        TileHeatManager.DefaultHeatDuration,
                        Projectile.owner,
                        Projectile.damage);
                }
                else if (Main.netMode == NetmodeID.SinglePlayer)
                {
                    TileHeatManager.ApplyHeatInRadius(
                        Projectile.Center,
                        100f,
                        TileHeatManager.DefaultHeatDuration,
                        Projectile.owner,
                        Projectile.damage);
                }
            }

            if (StateTimer % 4 == 0)
            {
                ApplyPortalAura();
            }

            if (Main.netMode == NetmodeID.Server && StateTimer % 120 == 0)
                RovaProjectileLink.SyncState(Projectile);

            if (Main.netMode == NetmodeID.MultiplayerClient
                && Projectile.timeLeft <= 1)
            {
                Projectile.timeLeft = 2;
                RovaLifecycleNetworking.RequestOwnerManifest(Projectile.owner);
            }
        }

        private bool FireBeam()
        {
            int beamDamage = SariaDamageScaleValue;
            Vector2 beamVelocity = CurrentAngle.ToRotationVector2();

            if (Main.netMode != NetmodeID.SinglePlayer
                && (Main.netMode != NetmodeID.MultiplayerClient || Main.myPlayer != Projectile.owner))
            {
                return false;
            }

            RovaBeam existing = FindBeamForCurrentShot(includeUnaccepted: true);
            if (existing != null)
            {
                if (!existing.ServerAccepted)
                    RovaLifecycleNetworking.SendBeamAdmission(existing);
                return true;
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                return RovaLifecycleNetworking.SpawnProvisionalBeam(
                    this,
                    beamVelocity * 2f,
                    NextBeamAutoRotates
                        ? AutoSweepTotalAngleValue
                        : 0f) >= 0;
            }

            int beamIndex = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                beamVelocity * 2f,
                ModContent.ProjectileType<RovaBeam>(),
                beamDamage,
                Projectile.knockBack,
                Projectile.owner,
                RovaProjectileLink.GetHandle(Projectile), // ai[0] = RovaCenter network handle
                NextBeamAutoRotates ? AutoSweepTotalAngleValue : 0f // ai[1] = remaining auto-sweep radians
            );

            if (beamIndex < 0 || beamIndex >= Main.maxProjectiles)
                return false;

            if (Main.projectile[beamIndex].ModProjectile is RovaBeam beam)
                beam.ShotSequence = BeamShotSequence;

            return true;
        }

        internal bool HasActiveOwningSaria()
        {
            return FindOwningSaria() != null;
        }

        private Projectile FindOwningSaria()
        {
            int sariaHandle = (int)Projectile.ai[1];
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (candidate.active
                    && candidate.owner == Projectile.owner
                    && candidate.ModProjectile is Saria
                    && RovaProjectileLink.Matches<Saria>(
                        candidate,
                        Projectile.owner,
                        sariaHandle))
                {
                    return candidate;
                }
            }

            return null;
        }

        private void ApplyPortalAura()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            for (int i = 0; i < Main.maxPlayers; i++)
            {
                Player target = Main.player[i];
                if (target == null || !target.active || target.dead)
                    continue;

                if (Vector2.DistanceSquared(target.Center, Projectile.Center)
                    > PortalAuraRadius * PortalAuraRadius)
                    continue;

                if (!TileHeatManager.IsPlayerFireProtected(target))
                {
                    target.buffImmune[ModContent.BuffType<Burning2>()] = false;
                    target.AddBuff(ModContent.BuffType<Burning2>(), PortalAuraBuffDuration, quiet: false);
                }
            }

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC target = Main.npc[i];
                if (target == null || !target.active || target.friendly || target.lifeMax <= 0 || target.dontTakeDamage)
                    continue;

                if (Vector2.DistanceSquared(target.Center, Projectile.Center)
                    > PortalAuraRadius * PortalAuraRadius)
                    continue;

                if (!target.buffImmune[ModContent.BuffType<Burning2>()])
                {
                    target.AddBuff(ModContent.BuffType<Burning2>(), PortalAuraBuffDuration);
                }
            }
        }

        private NPC FindVisibleAutoTarget()
        {
            if (Main.GameUpdateCount < NextAutomaticSearchTick) return null;
            NextAutomaticSearchTick = Main.GameUpdateCount + 12;
            return FindReachableAutomaticTarget();
        }

        private NPC FindReachableAutomaticTarget(int excludedNpc = -1)
        {
            Span<(float DistanceSquared, int Index)> candidates = stackalloc (float, int)[Main.maxNPCs];
            int count = 0;

            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || i == excludedNpc)
                    continue;

                bool isTargetDummy = npc.type == NPCID.TargetDummy;
                if (!isTargetDummy && (npc.friendly || npc.lifeMax <= 0 || npc.dontTakeDamage))
                    continue;

                float distanceSquared = Vector2.DistanceSquared(Projectile.Center, npc.Center);
                if (distanceSquared >= BeamRange * BeamRange)
                    continue;
                candidates[count++] = (distanceSquared, i);
            }
            candidates = candidates.Slice(0, count);
            candidates.Sort();
            // Check nearest first, so a reachable enemy avoids simulating all
            // the farther candidates that happened to occupy earlier NPC slots.
            foreach (var candidate in candidates)
            {
                NPC npc = Main.npc[candidate.Index];
                if (Collision.CanHitLine(Projectile.Center, 1, 1, npc.Center, 1, 1)
                    && RovaBeam.CanAutomaticallySweepTarget(Projectile.Center, npc)) return npc;
            }
            return null;
        }

        private bool TryPrepareAutomaticShot()
        {
            if (Main.GameUpdateCount < NextAutomaticFireCheckTick) return false;
            NPC target = AutomaticSweepTarget;
            if (!IsValidAutomaticTarget(target) || !RovaBeam.CanAutomaticallySweepTarget(Projectile.Center, target))
                target = FindReachableAutomaticTarget(target?.whoAmI ?? -1);
            if (target == null)
            {
                AutoTargetNpcIndex = -1;
                NextAutomaticFireCheckTick = Main.GameUpdateCount + 12;
                return false;
            }
            AutoTargetNpcIndex = target.whoAmI;
            UpdateAutomaticSweepAim(target);
            NextBeamAutoRotates = true;
            return true;
        }

        private NPC GetTrackedAutomaticTarget()
        {
            if (AutoTargetNpcIndex >= 0 && AutoTargetNpcIndex < Main.maxNPCs)
            {
                NPC trackedTarget = Main.npc[AutoTargetNpcIndex];
                if (IsValidAutomaticTarget(trackedTarget))
                    return trackedTarget;
            }

            NPC fallbackTarget = FindVisibleAutoTarget();
            if (fallbackTarget != null)
            {
                AutoTargetNpcIndex = fallbackTarget.whoAmI;
                return fallbackTarget;
            }

            AutoTargetNpcIndex = -1;
            return null;
        }

        private bool IsValidAutomaticTarget(NPC npc)
        {
            if (npc == null || !npc.active)
                return false;

            bool isTargetDummy = npc.type == NPCID.TargetDummy;
            if (!isTargetDummy && (npc.friendly || npc.lifeMax <= 0 || npc.dontTakeDamage))
                return false;

            if (Vector2.DistanceSquared(Projectile.Center, npc.Center) > BeamRange * BeamRange)
                return false;

            return Collision.CanHitLine(Projectile.Center, 1, 1, npc.Center, 1, 1);
        }

        internal NPC AutomaticSweepTarget => AutoTargetNpcIndex >= 0 && AutoTargetNpcIndex < Main.maxNPCs
            && Main.npc[AutoTargetNpcIndex].active ? Main.npc[AutoTargetNpcIndex] : null;

        private void SetManualLaunchAim(Vector2 targetCenter)
        {
            Vector2 direction = targetCenter - Projectile.Center;
            if (direction.LengthSquared() <= 0.0001f) return;
            bool wasAutomatic = NextBeamAutoRotates;
            CurrentAngle = TargetAngle = direction.ToRotation();
            NextBeamAutoRotates = false;
            AutoTargetNpcIndex = -1;
            if (wasAutomatic) RovaProjectileLink.SyncState(Projectile);
        }

        private void UpdateAutomaticSweepAim(NPC target)
        {
            RovaBeam.FindAutomaticIntercept(Projectile.Center, target.Center, target.velocity,
                Math.Max(target.width, target.height) * 0.5f,
                out Vector2 predictedPosition, out int interceptTick, out float clockwiseLead);
            Vector2 toPredictedTarget = predictedPosition - Projectile.Center;
            if (toPredictedTarget.LengthSquared() <= 0.000001f)
                return;

            float enemyAngle = toPredictedTarget.ToRotation();
            CurrentAngle = enemyAngle - clockwiseLead;
            TargetAngle = enemyAngle;
        }

        private bool TryHandleOwnerUnsummon(Player player)
        {
            if (Main.myPlayer != Projectile.owner)
                return false;

            if (player.HeldItem.type != ModContent.ItemType<HealBall>()
                || player.Fairy().HealBallMouseInputBlocked
                || player.Fairy().SariaLeftControlDown)
                return false;

            if (!Main.mouseLeft || !Main.mouseLeftRelease)
                return false;

            if (!Projectile.Hitbox.Contains(Main.MouseWorld.ToPoint()))
                return false;

            Main.mouseLeftRelease = false;
            if (Main.netMode == NetmodeID.SinglePlayer)
                RetireCanonically(RovaRetireReason.OwnerUnsummon);
            else
                RovaLifecycleNetworking.RequestCenterUnsummon(this);
            return true;
        }

        public override void ModifyHitNPC(NPC target, ref int damage, ref float knockback, ref bool crit, ref int hitDirection)
        {
            // Should never hit since CanHitNPC returns false
        }

        public override void DrawBehind(
            int index,
            List<int> behindNPCsAndTiles,
            List<int> behindNPCs,
            List<int> behindProjectiles,
            List<int> overPlayers,
            List<int> overWiresUI)
        {
            behindProjectiles.Add(index);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            using var performanceScope = PerformanceProfiler.Measure(PerformanceCategory.RovaBeamDraw);

            RovaBeam beam = FindAttachedBeamVisual();
            RovaLavaCoreVisual.Draw(Projectile, beam);
            beam?.DrawCoreConnectorOverCore();
            beam?.DrawEffectsOverCore();
            return false;
        }

        private RovaBeamTopologyObservation ObserveServerBeamTopology(
            out RovaBeam uniqueBeam)
        {
            uniqueBeam = null;
            int exactBeamCount = 0;
            RovaCenterKey centerKey = CenterKey;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (!candidate.active
                    || candidate.owner != Projectile.owner
                    || candidate.ModProjectile is not RovaBeam beam
                    || !beam.ServerAccepted)
                {
                    continue;
                }

                RovaBeamKey beamKey = beam.BeamKey;
                if (!beamKey.Center.Equals(centerKey)
                    || beamKey.ShotSequence != BeamShotSequence
                    || RovaLifecycleNetworking.IsRetired(beamKey))
                {
                    continue;
                }

                exactBeamCount++;
                if (exactBeamCount == 1)
                {
                    uniqueBeam = beam;
                    continue;
                }

                uniqueBeam = null;
                return RovaBeamTopologyObservation.Ambiguous;
            }

            return uniqueBeam == null
                ? RovaBeamTopologyObservation.NoBeam
                : RovaBeamTopologyObservation.Unique(uniqueBeam.BeamKey);
        }

        private RovaCenterWatchdogDecision EvaluateServerPhaseWatchdog(
            RovaBeamTopologyObservation topology)
        {
            return RovaCenterPhaseWatchdog.Evaluate(
                new RovaCenterWatchdogState(
                    CenterKey,
                    BeamShotSequence,
                    BeamFired,
                    AwaitingBeamConfirmation,
                    ActiveBeamIdentity,
                    BeamCooldownTimer,
                    PendingBeamAdmissionAge,
                    MissingActiveBeamAge),
                topology);
        }

        private bool ApplyServerPhaseWatchdog(
            RovaCenterWatchdogDecision decision,
            RovaBeam uniqueBeam)
        {
            int previousShotSequence = BeamShotSequence;
            int previousActiveBeamIdentity = ActiveBeamIdentity;
            bool phaseChanged = BeamShotSequence != decision.ShotSequence
                || BeamFired != decision.BeamFired
                || AwaitingBeamConfirmation != decision.AwaitingBeam
                || ActiveBeamIdentity != decision.ActiveBeamIdentity
                || BeamCooldownTimer != decision.BeamCooldownTimer;

            PendingBeamAdmissionAge = decision.PendingAdmissionAge;
            MissingActiveBeamAge = decision.MissingActiveBeamAge;

            if (decision.Action
                == RovaCenterWatchdogAction.AmbiguousExactBeams)
            {
                if (!ServerAmbiguousBeamTopology)
                {
                    ServerAmbiguousBeamTopology = true;
                    SariaDebug.LogSilent(
                        "RovaWatchdog",
                        $"ambiguous exact beams for {CenterKey}, "
                        + $"shot={BeamShotSequence}; preserving phase and "
                        + "broadcasting canonical topology");
                    RovaLifecycleNetworking.SendOwnerManifestToClient(
                        Projectile.owner,
                        -1,
                        includeSnapshots: true);
                }

                return decision.SuppressCooldownAdvance;
            }

            ServerAmbiguousBeamTopology = false;
            BeamShotSequence = decision.ShotSequence;
            BeamFired = decision.BeamFired;
            AwaitingBeamConfirmation = decision.AwaitingBeam;
            ActiveBeamIdentity = decision.ActiveBeamIdentity;
            BeamCooldownTimer = decision.BeamCooldownTimer;

            bool phaseClockChanged = false;
            if (BeamFired)
            {
                if (BeamShotSequence <= 0)
                {
                    BeamShotSequence = 1;
                    phaseClockChanged = true;
                }
                if (!ChargeFire2Started)
                {
                    ChargeFire2Started = true;
                    phaseClockChanged = true;
                }
                if (StateTimer <= ChargeStartupTicks)
                {
                    StateTimer = ChargeStartupTicks + 1;
                    phaseClockChanged = true;
                }
            }
            else
            {
                if (StateTimer < 0)
                {
                    StateTimer = 0;
                    phaseClockChanged = true;
                }
                if (StateTimer < ChargeFire2StartTicks
                    && ChargeFire2Started)
                {
                    ChargeFire2Started = false;
                    phaseClockChanged = true;
                }
            }

            switch (decision.Action)
            {
                case RovaCenterWatchdogAction.AdoptExactBeam:
                    ActiveBeamProjectileIndex = uniqueBeam?.Projectile.whoAmI
                        ?? -1;
                    BeamSpawnRequestRetryTimer = 0;
                    break;
                case RovaCenterWatchdogAction.NormalizePendingShot:
                case RovaCenterWatchdogAction.RetryTimedOutShot:
                    ActiveBeamProjectileIndex = -1;
                    BeamSpawnRequestRetryTimer = 0;
                    break;
                case RovaCenterWatchdogAction.EnterCooldownFromStalePointer:
                    ActiveBeamProjectileIndex = -1;
                    BeamSpawnRequestRetryTimer = 0;
                    break;
            }

            bool shouldPublish = decision.PublishCanonicalState
                || phaseChanged
                || phaseClockChanged;
            if (shouldPublish)
            {
                RovaBeamKey? staleBeamKey = null;
                bool oldBeamKeyWasCanonical = previousShotSequence > 0
                    && previousActiveBeamIdentity >= 0;
                bool oldPointerWasReplaced =
                    decision.Action
                        == RovaCenterWatchdogAction.EnterCooldownFromStalePointer
                    || decision.Action
                        == RovaCenterWatchdogAction.RetryTimedOutShot
                    || (decision.Action
                            == RovaCenterWatchdogAction.AdoptExactBeam
                        && previousActiveBeamIdentity >= 0
                        && previousActiveBeamIdentity
                            != ActiveBeamIdentity);
                if (oldBeamKeyWasCanonical && oldPointerWasReplaced)
                {
                    staleBeamKey = new RovaBeamKey(
                        CenterKey,
                        previousShotSequence,
                        previousActiveBeamIdentity);
                }

                RovaLifecycleNetworking.NotifyCenterWatchdogRepair(
                    this,
                    staleBeamKey);
                SariaDebug.LogSilent(
                    "RovaWatchdog",
                    $"repaired {CenterKey}, action={decision.Action}, "
                    + $"shot={previousShotSequence}->{BeamShotSequence}, "
                    + $"active={previousActiveBeamIdentity}"
                    + $"->{ActiveBeamIdentity}");
            }

            return decision.SuppressCooldownAdvance;
        }

        private void UpdateClientPhaseWatchdog(bool hasActiveBeam)
        {
            bool impossibleReplicaPhase =
                (AwaitingBeamConfirmation
                    && (!BeamFired || ActiveBeamIdentity >= 0))
                || (!AwaitingBeamConfirmation
                    && ActiveBeamIdentity >= 0
                    && !hasActiveBeam)
                || (!BeamFired && ActiveBeamIdentity >= 0);
            if (!impossibleReplicaPhase)
            {
                ClientPhaseMismatchAge = 0;
                return;
            }

            ClientPhaseMismatchAge = ClientPhaseMismatchAge >= int.MaxValue
                ? int.MaxValue
                : ClientPhaseMismatchAge + 1;
            if (ClientPhaseMismatchAge >= 15)
            {
                ClientPhaseMismatchAge = 0;
                RovaLifecycleNetworking.RequestOwnerManifest(
                    Projectile.owner);
            }
        }

        private RovaBeam FindAttachedBeamVisual()
        {
            if (Main.netMode != NetmodeID.SinglePlayer
                && (ActiveBeamIdentity < 0 || CenterEpoch <= 0 && this is not TestingStaffRovaCenter))
            {
                ActiveBeamProjectileIndex = -1;
                return null;
            }

            if (ActiveBeamProjectileIndex >= 0
                && ActiveBeamProjectileIndex < Main.maxProjectiles)
            {
                Projectile cached = Main.projectile[ActiveBeamProjectileIndex];
                if (cached.active
                    && cached.owner == Projectile.owner
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || cached.identity == ActiveBeamIdentity)
                    && cached.ModProjectile is RovaBeam cachedBeam
                    && RovaProjectileLink.Matches<RovaCenter>(
                        Projectile,
                        cached.owner,
                        (int)cached.ai[0])
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || (cachedBeam.ServerAccepted
                            && cachedBeam.CenterEpochValue == CenterEpoch
                            && cachedBeam.ShotSequence == BeamShotSequence)))
                {
                    return cachedBeam;
                }
            }

            ActiveBeamProjectileIndex = -1;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == Projectile.owner
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || projectile.identity == ActiveBeamIdentity)
                    && projectile.ModProjectile is RovaBeam beam
                    && RovaProjectileLink.Matches<RovaCenter>(
                        Projectile,
                        projectile.owner,
                        (int)projectile.ai[0])
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || (beam.ServerAccepted
                            && beam.CenterEpochValue == CenterEpoch
                            && beam.ShotSequence == BeamShotSequence)))
                {
                    ActiveBeamProjectileIndex = i;
                    return beam;
                }
            }

            return null;
        }

        private RovaBeam FindBeamForCurrentShot(bool includeUnaccepted)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active
                    || projectile.owner != Projectile.owner
                    || projectile.ModProjectile is not RovaBeam beam
                    || !RovaProjectileLink.Matches<RovaCenter>(
                        Projectile,
                        projectile.owner,
                        (int)projectile.ai[0]))
                {
                    continue;
                }

                if (Main.netMode == NetmodeID.SinglePlayer)
                    return beam;

                if (beam.CenterEpochValue == CenterEpoch
                    && beam.ShotSequence == BeamShotSequence
                    && (includeUnaccepted || beam.ServerAccepted))
                {
                    return beam;
                }
            }

            return null;
        }

        private int FindOwnedZtarget4()
        {
            if (ZtargetProjectileIndex >= 0 && ZtargetProjectileIndex < Main.maxProjectiles)
            {
                Projectile cached = Main.projectile[ZtargetProjectileIndex];
                if (cached.active
                    && cached.owner == Projectile.owner
                    && cached.ModProjectile is Ztarget4)
                {
                    return ZtargetProjectileIndex;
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
                    return i;
                }
            }

            return -1;
        }

        private void KillAllBeams()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile beamProjectile = Main.projectile[i];
                if (beamProjectile.active
                    && beamProjectile.ModProjectile is RovaBeam beam
                    && beamProjectile.owner == Projectile.owner
                    && RovaProjectileLink.Matches<RovaCenter>(
                        Projectile,
                        beamProjectile.owner,
                        (int)beamProjectile.ai[0])
                    && (Main.netMode == NetmodeID.SinglePlayer
                        || beam.CenterEpochValue == CenterEpoch))
                {
                    beam.PrepareForParentCenterRetirement();
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                        beamProjectile);
                }

                if (Main.projectile[i].active
                    && Main.projectile[i].ModProjectile is RovaRing ring
                    && ring.MatchesParent(this))
                {
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                        Main.projectile[i]);
                }
            }
        }

        private void BeginChargeSequence()
        {
            NextAutomaticSearchTick = NextAutomaticFireCheckTick = 0;
            StateTimer = 0;
            BeamCooldownTimer = 0;
            ChargeFire2Started = false;
            BeamFired = false;
            AutoFireTimer = 0;
            NextBeamAutoRotates = false;
            AutoTargetNpcIndex = -1;
            ChargeFire1PresentationStarted = false;
            ChargeFire2SoundPlayed = false;
            AwaitingBeamConfirmation = false;
            ActiveBeamIdentity = -1;
            BeamSpawnRequestRetryTimer = 0;
            PendingBeamAdmissionAge = 0;
            MissingActiveBeamAge = 0;
            ClientPhaseMismatchAge = 0;
            ServerAmbiguousBeamTopology = false;
        }

        private void ResetPhaseForFreshAdmission()
        {
            NextAutomaticSearchTick = NextAutomaticFireCheckTick = 0;
            CenterEpoch = 0;
            StateTimer = 0;
            BeamCooldownTimer = 0;
            AutoFireTimer = 0;
            CurrentAngle = 0f;
            TargetAngle = 0f;
            BeamFired = false;
            InitialAimSet = false;
            NextBeamAutoRotates = false;
            AutoTargetNpcIndex = -1;
            DespawnEruptionSpawned = false;
            _idleTimer = 0;
            ZtargetProjectileIndex = -1;
            ActiveBeamProjectileIndex = -1;
            ChargeFire2Started = false;
            ChargeFire1PresentationStarted = false;
            ChargeFire2SoundPlayed = false;
            AwaitingBeamConfirmation = false;
            HasActiveBeamThisTick = false;
            BeamShotSequence = 0;
            ActiveBeamIdentity = -1;
            AdmissionRetryTimer = 0;
            BeamSpawnRequestRetryTimer = 0;
            PendingBeamAdmissionAge = 0;
            MissingActiveBeamAge = 0;
            ClientPhaseMismatchAge = 0;
            ServerAmbiguousBeamTopology = false;
            RingGeneration = 0;
            AdmissionPersistenceUpgrade = false;
            AdmissionDamageScale = 1;
            SariaDamageScale = 1;
            AdmissionNonce = 0;
            RetirementAnnounced = false;
            PendingRetireReason = RovaRetireReason.Natural;
            SuppressLinkedCleanup = false;
        }

        private void RestartRovaRing()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            RingGeneration = RingGeneration == int.MaxValue
                ? 1
                : RingGeneration + 1;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (Main.projectile[i].active
                    && Main.projectile[i].ModProjectile is RovaRing ring
                    && ring.MatchesParent(this))
                {
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                        Main.projectile[i]);
                }
            }

            if (this is TestingStaffRovaCenter && TestingStaffUISystem.GetAvailableSpawnCount(1) == 0)
                return;

            int parentHandle = RovaProjectileLink.GetHandle(Projectile);
            int ringIndex = Projectile.NewProjectile(
                Projectile.GetSource_FromThis(),
                Projectile.Center,
                Vector2.Zero,
                ModContent.ProjectileType<RovaRing>(),
                0,
                0f,
                Projectile.owner,
                parentHandle);

            if (Main.projectile.IndexInRange(ringIndex)
                && Main.projectile[ringIndex].ModProjectile is RovaRing newRing)
            {
                newRing.ConfigureLocalVisual(
                    Projectile.owner,
                    parentHandle,
                    CenterEpoch,
                    RingGeneration,
                    StateTimer,
                    ChargeFire2Started);
            }
        }

        internal void ConfigureProvisional(
            int sariaIdentity,
            bool persistenceUpgrade,
            int damageScale,
            ulong admissionNonce)
        {
            ResetPhaseForFreshAdmission();
            CenterEpoch = 0;
            Projectile.ai[0] = 0f;
            Projectile.ai[1] = sariaIdentity;
            AdmissionPersistenceUpgrade = persistenceUpgrade;
            AdmissionDamageScale = Math.Max(1, damageScale);
            AdmissionNonce = admissionNonce;
            AdmissionRetryTimer = 0;
            RetirementAnnounced = false;
            SuppressLinkedCleanup = false;
            SuppressDespawnEruption = true;
        }

        internal void AcceptServerAdmission(
            int centerEpoch,
            int sariaIdentity,
            bool persistent,
            int damageScale,
            ulong admissionNonce)
        {
            ResetPhaseForFreshAdmission();
            CenterEpoch = Math.Max(1, centerEpoch);
            AdmissionPersistenceUpgrade = persistent;
            AdmissionDamageScale = Math.Max(1, damageScale);
            AdmissionNonce = admissionNonce;
            SariaDamageScale = AdmissionDamageScale;
            Projectile.ai[0] = persistent ? 1f : 0f;
            Projectile.ai[1] = sariaIdentity;
            Projectile.timeLeft = persistent
                ? Math.Max(Projectile.timeLeft, 2)
                : 6000;
            RetirementAnnounced = false;
            SuppressLinkedCleanup = false;
            PendingRetireReason = RovaRetireReason.Natural;
            SuppressDespawnEruption = false;
        }

        internal bool AdmissionPersistenceUpgradeValue =>
            AdmissionPersistenceUpgrade;

        internal int AdmissionDamageScaleValue =>
            Math.Max(1, AdmissionDamageScale);

        internal ulong AdmissionNonceValue => AdmissionNonce;

        internal int SariaDamageScaleValue =>
            Math.Max(1, SariaDamageScale);

        internal void AcceptBeam(int beamIdentity)
        {
            if (Main.netMode != NetmodeID.Server || beamIdentity < 0)
                return;

            ActiveBeamIdentity = beamIdentity;
            AwaitingBeamConfirmation = false;
            BeamSpawnRequestRetryTimer = 0;
            PendingBeamAdmissionAge = 0;
            MissingActiveBeamAge = 0;
            ActiveBeamProjectileIndex = -1;
        }

        internal bool OnBeamRetired(RovaBeam beam)
        {
            if (beam == null
                || beam.CenterEpochValue != CenterEpoch
                || beam.ShotSequence != BeamShotSequence)
            {
                return false;
            }

            if (Main.netMode == NetmodeID.SinglePlayer
                || ActiveBeamIdentity == beam.Projectile.identity)
            {
                bool removedActiveBeam =
                    ActiveBeamIdentity == beam.Projectile.identity;
                ActiveBeamIdentity = -1;
                AwaitingBeamConfirmation = false;
                PendingBeamAdmissionAge = 0;
                MissingActiveBeamAge = 0;
                ActiveBeamProjectileIndex = -1;
                if (Main.netMode == NetmodeID.Server && !RetirementAnnounced)
                    RovaProjectileLink.SyncState(Projectile);
                return removedActiveBeam;
            }

            return false;
        }

        internal void RetireCanonically(RovaRetireReason reason)
        {
            if (!Projectile.active)
                return;

            PendingRetireReason = reason;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(Projectile);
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
            SuppressLinkedCleanup = true;
            SuppressDespawnEruption = true;
        }

        internal void RebuildLocalRingAfterReplicaCleanup()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            RestartRovaRing();
        }

        public override bool PreKill(int timeLeft)
        {
            if (Main.netMode == NetmodeID.Server)
            {
                RovaLifecycleNetworking.NotifyCenterPreKill(
                    this,
                    PendingRetireReason,
                    spawnEruption: true);
            }

            return true;
        }

        public override void Kill(int timeLeft)
        {
            RovaLavaCoreVisual.Remove(Projectile.whoAmI);
            if (!SuppressLinkedCleanup)
                KillAllBeams();

            bool canSpawnEruption = Main.netMode == NetmodeID.SinglePlayer
                || (Main.netMode == NetmodeID.MultiplayerClient && Main.myPlayer == Projectile.owner);
            int eruptionType = ModContent.ProjectileType<Explosion2>();
            if (!DespawnEruptionSpawned
                && !SuppressDespawnEruption
                && canSpawnEruption
                && EruptionProjectileLimitGlobal.CanSpawn(Projectile.owner, eruptionType))
            {
                DespawnEruptionSpawned = true;
                Projectile.NewProjectile(
                    Projectile.GetSource_FromThis(),
                    Projectile.Center.X,
                    Projectile.Center.Y,
                    0f,
                    0f,
                    eruptionType,
                    Math.Max(1, SariaDamageScaleValue / 5),
                    Projectile.knockBack,
                    Projectile.owner,
                    -1f, // ai[0] = RovaCenter eruption lock sentinel
                    RovaProjectileLink.GetHandle(Projectile));
            }

            // Heated tiles fade naturally so other players' heat fields are not cleared.
        }
    }
}
