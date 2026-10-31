using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    /// <summary>
    /// Server-authoritative admission, retirement, and recovery for the two
    /// gameplay-bearing Rova projectiles. Vanilla projectile synchronization is
    /// used only after the server accepts an exact generation key.
    /// </summary>
    internal static class RovaLifecycleNetworking
    {
        internal const byte PacketId = 19;

        private const int AdmissionRetryTicks = 15;
        private const int ManifestRequestIntervalTicks = 30;
        private const int ManifestHeartbeatTicks = 300;
        private const int MaximumAcceptedDamageScale =
            SariaCombatExtensions.MaximumNetworkSariaDamageScale;

        private static readonly int[] NextEpochByOwner = new int[Main.maxPlayers];
        private static readonly ulong[] NextAdmissionNonceByOwner =
            new ulong[Main.maxPlayers];
        private static readonly ulong[] LifecycleRevisionByOwner =
            new ulong[Main.maxPlayers];
        private static readonly ulong[] LastClientManifestRequestTick = new ulong[Main.maxPlayers];
        private static readonly ulong[,] LastServerManifestRequestTick =
            new ulong[Main.maxPlayers, Main.maxPlayers];
        private static readonly bool[] HasClientManifestRequestTick = new bool[Main.maxPlayers];
        private static readonly bool[,] HasServerManifestRequestTick =
            new bool[Main.maxPlayers, Main.maxPlayers];
        private static readonly RovaRetirementIndex RetirementIndex =
            new RovaRetirementIndex(Main.maxPlayers, Main.maxProjectiles);
        private static readonly RovaCenterAdmissionReplayGuard
            CenterAdmissionReplayGuard = new RovaCenterAdmissionReplayGuard();
        private static readonly RovaBeamAdmissionReplayGuard
            BeamAdmissionReplayGuard = new RovaBeamAdmissionReplayGuard();
        private static readonly RovaLifecycleRevisionTracker
            ClientRevisionTracker =
                new RovaLifecycleRevisionTracker(Main.maxPlayers);
        private static readonly HashSet<int>[]
            RejectedCenterTransportIdentities = CreateIdentitySetArray();
        private static readonly HashSet<int>[]
            RejectedBeamTransportIdentities = CreateIdentitySetArray();
        private static readonly RovaCenterKey[] BeamIdentitySearchCenters =
            new RovaCenterKey[Main.maxPlayers];
        private static readonly int[] BeamIdentitySearchShots =
            new int[Main.maxPlayers];
        private static readonly ulong[] NextCenterIdentityRetryTick =
            new ulong[Main.maxPlayers];
        private static readonly ulong[] NextBeamIdentityRetryTick =
            new ulong[Main.maxPlayers];
        private static readonly bool[] WasServerPlayerActive =
            new bool[Main.maxPlayers];

        internal static int BeamAdmissionRetryTicks => AdmissionRetryTicks;

        internal static void Reset()
        {
            Array.Clear(NextEpochByOwner, 0, NextEpochByOwner.Length);
            Array.Clear(
                NextAdmissionNonceByOwner,
                0,
                NextAdmissionNonceByOwner.Length);
            Array.Clear(
                LifecycleRevisionByOwner,
                0,
                LifecycleRevisionByOwner.Length);
            Array.Clear(LastClientManifestRequestTick, 0, LastClientManifestRequestTick.Length);
            Array.Clear(LastServerManifestRequestTick, 0, LastServerManifestRequestTick.Length);
            Array.Clear(HasClientManifestRequestTick, 0, HasClientManifestRequestTick.Length);
            Array.Clear(HasServerManifestRequestTick, 0, HasServerManifestRequestTick.Length);
            RetirementIndex.Clear();
            CenterAdmissionReplayGuard.Clear();
            BeamAdmissionReplayGuard.Clear();
            ClientRevisionTracker.Clear();
            Array.Clear(
                BeamIdentitySearchCenters,
                0,
                BeamIdentitySearchCenters.Length);
            Array.Clear(
                BeamIdentitySearchShots,
                0,
                BeamIdentitySearchShots.Length);
            Array.Clear(
                NextCenterIdentityRetryTick,
                0,
                NextCenterIdentityRetryTick.Length);
            Array.Clear(
                NextBeamIdentityRetryTick,
                0,
                NextBeamIdentityRetryTick.Length);
            Array.Clear(
                WasServerPlayerActive,
                0,
                WasServerPlayerActive.Length);
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                RejectedCenterTransportIdentities[owner].Clear();
                RejectedBeamTransportIdentities[owner].Clear();
            }
        }

        internal static int SpawnProvisionalCenter(
            IEntitySource source,
            Vector2 position,
            int damage,
            int owner,
            int sariaIdentity,
            bool persistenceUpgrade,
            bool continueIdentitySearch = false)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || owner != Main.myPlayer
                || !IsValidOwner(owner)
                || !IsValidIdentity(sariaIdentity))
            {
                return -1;
            }

            HashSet<int> rejectedIdentities =
                RejectedCenterTransportIdentities[owner];
            if (!continueIdentitySearch)
            {
                rejectedIdentities.Clear();
                NextCenterIdentityRetryTick[owner] = 0;
            }

            int centerIndex = SpawnClientProvisionalSkippingRejectedIdentities(
                source,
                position,
                Vector2.Zero,
                ModContent.ProjectileType<RovaCenter>(),
                Math.Max(1, damage),
                0f,
                owner,
                rejectedIdentities,
                0f,
                sariaIdentity);

            if (!Main.projectile.IndexInRange(centerIndex)
                || Main.projectile[centerIndex].ModProjectile is not RovaCenter center)
            {
                return -1;
            }

            Projectile projectile = Main.projectile[centerIndex];
            if (!HasUniqueProvisionalIdentity(projectile))
            {
                center.SuppressDespawnEruption = true;
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
                return -1;
            }

            ulong admissionNonce = CreateAdmissionNonce(owner);
            center.ConfigureProvisional(
                sariaIdentity,
                persistenceUpgrade,
                damage,
                admissionNonce);
            SendCenterAdmission(center);
            return centerIndex;
        }

        internal static int SpawnProvisionalBeam(
            RovaCenter center,
            Vector2 velocity,
            float remainingSweepRadians,
            bool continueIdentitySearch = false)
        {
            if (center == null
                || Main.netMode != NetmodeID.MultiplayerClient
                || center.Projectile.owner != Main.myPlayer
                || !center.CenterKey.IsCanonical
                || center.BeamShotSequenceValue <= 0)
            {
                return -1;
            }

            Projectile centerProjectile = center.Projectile;
            int owner = centerProjectile.owner;
            HashSet<int> rejectedIdentities =
                RejectedBeamTransportIdentities[owner];
            if (!continueIdentitySearch
                || !BeamIdentitySearchCenters[owner].Equals(center.CenterKey)
                || BeamIdentitySearchShots[owner]
                    != center.BeamShotSequenceValue)
            {
                rejectedIdentities.Clear();
                BeamIdentitySearchCenters[owner] = center.CenterKey;
                BeamIdentitySearchShots[owner] =
                    center.BeamShotSequenceValue;
                NextBeamIdentityRetryTick[owner] = 0;
            }

            int beamIndex = SpawnClientProvisionalSkippingRejectedIdentities(
                centerProjectile.GetSource_FromThis(),
                centerProjectile.Center,
                velocity,
                ModContent.ProjectileType<RovaBeam>(),
                center.SariaDamageScaleValue,
                centerProjectile.knockBack,
                owner,
                rejectedIdentities,
                centerProjectile.identity,
                remainingSweepRadians);

            if (!Main.projectile.IndexInRange(beamIndex)
                || Main.projectile[beamIndex].ModProjectile is not RovaBeam beam)
            {
                return -1;
            }

            Projectile projectile = Main.projectile[beamIndex];
            if (!HasUniqueProvisionalIdentity(projectile))
            {
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
                return -1;
            }

            beam.ConfigureLifecycle(
                center.CenterKey.Identity,
                center.CenterEpochValue,
                center.BeamShotSequenceValue,
                remainingSweepRadians,
                serverAccepted: false,
                CreateAdmissionNonce(owner));

            RovaBeamKey expectedKey = new RovaBeamKey(
                center.CenterKey,
                center.BeamShotSequenceValue,
                projectile.identity);
            if (!beam.BeamKey.Equals(expectedKey))
            {
                beam.PrepareForReplicaDiscard();
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                    projectile);
                return -1;
            }

            SendBeamAdmission(beam);
            return beamIndex;
        }

        internal static void SendCenterAdmission(RovaCenter center)
        {
            if (center == null
                || Main.netMode != NetmodeID.MultiplayerClient
                || center.Projectile.owner != Main.myPlayer
                || center.CenterEpochValue != 0)
            {
                return;
            }

            Projectile projectile = center.Projectile;
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteCenterAdmission(
                packet,
                new RovaCenterAdmission(
                    projectile.owner,
                    center.AdmissionNonceValue,
                    projectile.identity,
                    center.OwningSariaIdentity,
                    projectile.Center.X,
                    projectile.Center.Y,
                    center.AdmissionPersistenceUpgradeValue,
                    center.AdmissionDamageScaleValue));
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void SendBeamAdmission(RovaBeam beam)
        {
            if (beam == null
                || Main.netMode != NetmodeID.MultiplayerClient
                || beam.Projectile.owner != Main.myPlayer
                || beam.ServerAccepted
                || !beam.BeamKey.IsCanonical)
            {
                return;
            }

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteBeamAdmission(
                packet,
                new RovaBeamAdmission(
                    beam.BeamKey,
                    beam.AdmissionNonceValue));
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void RequestCenterUnsummon(RovaCenter center)
        {
            if (center == null
                || Main.netMode != NetmodeID.MultiplayerClient
                || center.Projectile.owner != Main.myPlayer
                || !center.CenterKey.IsCanonical)
            {
                return;
            }

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteCenterUnsummon(packet, center.CenterKey);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void RequestOwnerManifest(int owner, bool force = false)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || !IsValidOwner(owner))
                return;

            ulong now = Main.GameUpdateCount;
            if (!force
                && HasClientManifestRequestTick[owner]
                && now - LastClientManifestRequestTick[owner]
                    < ManifestRequestIntervalTicks)
            {
                return;
            }

            HasClientManifestRequestTick[owner] = true;
            LastClientManifestRequestTick[owner] = now;

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteManifestRequest(packet, owner);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send();
        }

        internal static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            RovaLifecycleMessageKind kind;
            try
            {
                kind = (RovaLifecycleMessageKind)reader.ReadByte();
            }
            catch (EndOfStreamException)
            {
                return;
            }
            catch (IOException)
            {
                return;
            }

            switch (kind)
            {
                case RovaLifecycleMessageKind.CenterAdmissionRequest:
                    if (RovaLifecyclePacketCodec.TryReadCenterAdmission(
                        reader,
                        out RovaCenterAdmission centerAdmission))
                    {
                        HandleCenterAdmission(centerAdmission, whoAmI);
                    }
                    break;

                case RovaLifecycleMessageKind.BeamAdmissionRequest:
                    if (RovaLifecyclePacketCodec.TryReadBeamAdmission(
                        reader,
                        out RovaBeamAdmission beamAdmission))
                    {
                        HandleBeamAdmission(beamAdmission, whoAmI);
                    }
                    break;

                case RovaLifecycleMessageKind.CenterUnsummonRequest:
                    if (RovaLifecyclePacketCodec.TryReadCenterKey(
                        reader,
                        out RovaCenterKey unsummonKey))
                    {
                        HandleCenterUnsummon(unsummonKey, whoAmI);
                    }
                    break;

                case RovaLifecycleMessageKind.RetireCenter:
                    if (RovaLifecyclePacketCodec.TryReadCenterRetirement(
                        reader,
                        out RovaCenterRetirement centerRetirement))
                    {
                        ApplyCenterRetirement(centerRetirement);
                    }
                    break;

                case RovaLifecycleMessageKind.RetireBeam:
                    if (RovaLifecyclePacketCodec.TryReadBeamRetirement(
                        reader,
                        out RovaBeamRetirement beamRetirement))
                    {
                        ApplyBeamRetirement(beamRetirement);
                    }
                    break;

                case RovaLifecycleMessageKind.ManifestRequest:
                    if (RovaLifecyclePacketCodec.TryReadManifestRequest(
                        reader,
                        out int requestedManifestOwner))
                    {
                        HandleManifestRequest(
                            requestedManifestOwner,
                            whoAmI);
                    }
                    break;

                case RovaLifecycleMessageKind.Manifest:
                    if (RovaLifecyclePacketCodec.TryReadManifest(
                        reader,
                        out RovaManifest manifest))
                    {
                        ApplyManifest(manifest);
                    }
                    break;
            }
        }

        private static void HandleCenterAdmission(
            RovaCenterAdmission message,
            int sender)
        {
            if (Main.netMode != NetmodeID.Server
                || !RovaLifecyclePacketPolicy.IsOwnerRequestAuthorized(
                    message.Owner,
                    sender,
                    Main.maxPlayers))
            {
                return;
            }

            EnsureServerOwnerSession(message.Owner);

            if (!IsValidIdentity(message.CenterIdentity))
                return;

            RovaCenterAdmissionKey admissionKey =
                new RovaCenterAdmissionKey(
                    message.Owner,
                    message.AdmissionNonce);
            if (!admissionKey.IsValid)
                return;

            if (!CenterAdmissionReplayGuard.TryBegin(
                admissionKey,
                out RovaCenterAdmissionOutcome priorOutcome))
            {
                if (priorOutcome.Accepted
                    && FindAcceptedCenter(priorOutcome.AcceptedKey) != null)
                {
                    SendOwnerManifestToClient(
                        message.Owner,
                        sender,
                        includeSnapshots: true);
                }
                else
                {
                    RejectCenterAdmission(
                        message,
                        sender,
                        priorOutcome.Accepted
                            ? RovaRetireReason.AdmissionRejected
                            : priorOutcome.RejectionReason);
                }
                return;
            }

            if (!IsValidIdentity(message.SariaIdentity)
                || message.DamageScale <= 0
                || message.DamageScale > MaximumAcceptedDamageScale
                || !IsFiniteVector(
                    new Vector2(message.PositionX, message.PositionY)))
            {
                RejectCenterAdmission(message, sender);
                return;
            }

            Player owner = Main.player[message.Owner];
            if (!owner.active || owner.dead)
            {
                RejectCenterAdmission(message, sender);
                return;
            }

            RovaCenter acceptedCenter = FindAcceptedCenter(message.Owner);
            if (acceptedCenter != null)
            {
                RejectCenterAdmission(message, sender);
                return;
            }

            Projectile sariaProjectile = RovaProjectileLink.Find<Saria>(
                message.Owner,
                message.SariaIdentity);
            if (sariaProjectile == null
                || sariaProjectile.ModProjectile is not Saria saria
                || saria.Transform != 2)
            {
                RejectCenterAdmission(message, sender);
                return;
            }

            Vector2 requestedPosition = new Vector2(
                message.PositionX,
                message.PositionY);
            if (SariaCursorNetworking.TryGetCursor(
                message.Owner,
                out Vector2 acceptedCursor)
                && IsFiniteVector(acceptedCursor))
            {
                requestedPosition = acceptedCursor;
            }
            requestedPosition = ClampToWorld(requestedPosition);

            int synchronizedDamageScale = Math.Clamp(
                saria.CurrentDamageScaleValue,
                1,
                MaximumAcceptedDamageScale);
            int acceptedDamageScale = synchronizedDamageScale > 1
                ? synchronizedDamageScale
                : message.DamageScale;

            int centerIndex = SpawnCanonicalProjectileAtReservedIdentity(
                sariaProjectile.GetSource_FromThis(),
                requestedPosition,
                Vector2.Zero,
                ModContent.ProjectileType<RovaCenter>(),
                Math.Max(1, sariaProjectile.damage),
                0f,
                message.Owner,
                message.CenterIdentity,
                0f,
                message.SariaIdentity);

            if (!Main.projectile.IndexInRange(centerIndex)
                || Main.projectile[centerIndex].ModProjectile is not RovaCenter center)
            {
                RejectCenterAdmission(
                    message,
                    sender,
                    RovaRetireReason.AdmissionIdentityUnavailable);
                return;
            }

            Projectile projectile = Main.projectile[centerIndex];
            bool persistent = message.PersistenceUpgrade;
            int centerEpoch = NextCenterEpoch(message.Owner);
            center.AcceptServerAdmission(
                centerEpoch,
                message.SariaIdentity,
                persistent,
                acceptedDamageScale,
                message.AdmissionNonce);
            RetirementIndex.ObserveActiveCenter(center.CenterKey);
            projectile.damage = Math.Max(1, sariaProjectile.damage);
            projectile.originalDamage = projectile.damage;
            CenterAdmissionReplayGuard.MarkAccepted(
                admissionKey,
                center.CenterKey);
            AdvanceLifecycleRevision(message.Owner);

            SariaDebug.LogSilent(
                "RovaLifecycle",
                $"accepted center {center.CenterKey}, saria={message.SariaIdentity}, "
                + $"persistent={persistent}, centerDamage={projectile.damage}, "
                + $"beamDamage={acceptedDamageScale}");

            RovaProjectileLink.SyncState(projectile);
            SendManifestSummary(-1, message.Owner);
        }

        private static void HandleBeamAdmission(
            RovaBeamAdmission message,
            int sender)
        {
            RovaBeamKey requestedKey = message.Key;
            if (Main.netMode != NetmodeID.Server
                || !RovaLifecyclePacketPolicy.IsOwnerRequestAuthorized(
                    requestedKey.Center.Owner,
                    sender,
                    Main.maxPlayers)
                || !requestedKey.IsCanonical
                || !IsValidIdentity(requestedKey.Center.Identity)
                || !IsValidIdentity(requestedKey.BeamIdentity)
                || message.AdmissionNonce == 0)
            {
                return;
            }

            EnsureServerOwnerSession(requestedKey.Center.Owner);

            RovaBeamAdmissionKey admissionKey =
                new RovaBeamAdmissionKey(
                    requestedKey.Center,
                    requestedKey.ShotSequence,
                    message.AdmissionNonce);
            if (!BeamAdmissionReplayGuard.TryBegin(
                admissionKey,
                out RovaBeamAdmissionOutcome priorOutcome))
            {
                if (priorOutcome.Accepted
                    && FindAcceptedBeam(
                        priorOutcome.AcceptedKey.Center,
                        priorOutcome.AcceptedKey.ShotSequence,
                        priorOutcome.AcceptedKey.BeamIdentity) != null)
                {
                    SendOwnerManifestToClient(
                        requestedKey.Center.Owner,
                        sender,
                        includeSnapshots: true);
                }
                else
                {
                    SendBeamRejection(
                        requestedKey,
                        message.AdmissionNonce,
                        sender,
                        priorOutcome.Accepted
                            ? RovaRetireReason.AdmissionRejected
                            : priorOutcome.RejectionReason);
                    SendOwnerManifestToClient(
                        requestedKey.Center.Owner,
                        sender,
                        includeSnapshots: true);
                }
                return;
            }

            if (!Main.player[requestedKey.Center.Owner].active)
            {
                RejectBeamAdmission(
                    requestedKey,
                    admissionKey,
                    sender,
                    RovaRetireReason.AdmissionRejected);
                return;
            }

            RovaCenter center = FindAcceptedCenter(requestedKey.Center);
            if (center == null)
            {
                RejectBeamAdmission(
                    requestedKey,
                    admissionKey,
                    sender,
                    RovaRetireReason.AdmissionRejected);
                return;
            }

            if (center.ActiveBeamIdentityValue >= 0)
            {
                RovaBeam existing = FindAcceptedBeam(
                    requestedKey.Center,
                    center.BeamShotSequenceValue,
                    center.ActiveBeamIdentityValue);
                if (existing != null
                    && existing.ShotSequence == requestedKey.ShotSequence)
                {
                    BeamAdmissionReplayGuard.MarkAccepted(
                        admissionKey,
                        existing.BeamKey);
                    SendOwnerManifestToClient(
                        requestedKey.Center.Owner,
                        sender,
                        includeSnapshots: true);
                }
                else
                {
                    RejectBeamAdmission(
                        requestedKey,
                        admissionKey,
                        sender,
                        RovaRetireReason.AdmissionRejected);
                }
                return;
            }

            if (!center.AwaitingBeamConfirmationValue
                || center.BeamShotSequenceValue != requestedKey.ShotSequence)
            {
                RejectBeamAdmission(
                    requestedKey,
                    admissionKey,
                    sender,
                    RovaRetireReason.AdmissionRejected);
                return;
            }

            Vector2 beamVelocity =
                center.CurrentAngleValue.ToRotationVector2() * 2f;
            float remainingSweep = center.NextBeamAutoRotatesValue
                ? RovaCenter.AutoSweepTotalAngleValue
                : 0f;
            Projectile centerProjectile = center.Projectile;
            int beamIndex = SpawnCanonicalProjectileAtReservedIdentity(
                centerProjectile.GetSource_FromThis(),
                centerProjectile.Center,
                beamVelocity,
                ModContent.ProjectileType<RovaBeam>(),
                center.SariaDamageScaleValue,
                centerProjectile.knockBack,
                requestedKey.Center.Owner,
                requestedKey.BeamIdentity,
                centerProjectile.identity,
                remainingSweep);

            if (!Main.projectile.IndexInRange(beamIndex)
                || Main.projectile[beamIndex].ModProjectile is not RovaBeam beam)
            {
                RejectBeamAdmission(
                    requestedKey,
                    admissionKey,
                    sender,
                    RovaRetireReason.AdmissionIdentityUnavailable);
                return;
            }

            Projectile beamProjectile = Main.projectile[beamIndex];
            beam.ConfigureLifecycle(
                requestedKey.Center.Identity,
                requestedKey.Center.Epoch,
                requestedKey.ShotSequence,
                remainingSweep,
                serverAccepted: true,
                message.AdmissionNonce);

            // Fail closed if engine initialization or a future refactor ever
            // changes an owner, parent, generation, shot, or beam identity.
            // Nothing is admitted until the spawned projectile exactly matches
            // the authenticated request.
            if (!beam.BeamKey.Equals(requestedKey))
            {
                beam.PrepareForReplicaDiscard();
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                    beamProjectile);
                RejectBeamAdmission(
                    requestedKey,
                    admissionKey,
                    sender,
                    RovaRetireReason.AdmissionIdentityUnavailable);
                return;
            }

            beamProjectile.damage = center.SariaDamageScaleValue;
            beamProjectile.originalDamage = beamProjectile.damage;
            center.AcceptBeam(requestedKey.BeamIdentity);
            RetirementIndex.ObserveActiveBeam(beam.BeamKey);
            BeamAdmissionReplayGuard.MarkAccepted(
                admissionKey,
                beam.BeamKey);
            AdvanceLifecycleRevision(requestedKey.Center.Owner);

            SariaDebug.LogSilent(
                "RovaLifecycle",
                $"accepted beam {beam.BeamKey}, damage={beamProjectile.damage}");

            RovaProjectileLink.SyncState(centerProjectile);
            RovaProjectileLink.SyncState(beamProjectile);
            SendManifestSummary(-1, requestedKey.Center.Owner);
        }

        private static void HandleCenterUnsummon(RovaCenterKey key, int sender)
        {
            if (Main.netMode != NetmodeID.Server
                || !RovaLifecyclePacketPolicy.IsOwnerRequestAuthorized(
                    key.Owner,
                    sender,
                    Main.maxPlayers)
                || !key.IsCanonical)
            {
                return;
            }

            RovaCenter center = FindAcceptedCenter(key);
            if (center != null)
                center.RetireCanonically(RovaRetireReason.OwnerUnsummon);
            else
                SendOwnerManifestToClient(sender, sender, includeSnapshots: true);
        }

        private static void HandleManifestRequest(int owner, int sender)
        {
            if (Main.netMode != NetmodeID.Server
                || !RovaLifecyclePacketPolicy.TryCreateManifestRoute(
                    owner,
                    sender,
                    Main.maxPlayers,
                    out RovaManifestRoute route))
            {
                return;
            }

            ulong now = Main.GameUpdateCount;
            if (HasServerManifestRequestTick[sender, owner]
                && now - LastServerManifestRequestTick[sender, owner]
                    < ManifestRequestIntervalTicks)
            {
                return;
            }

            HasServerManifestRequestTick[sender, owner] = true;
            LastServerManifestRequestTick[sender, owner] = now;
            SendOwnerManifestToClient(
                route.RequestedOwner,
                route.Recipient,
                includeSnapshots: true);
        }

        internal static void NotifyCenterPreKill(
            RovaCenter center,
            RovaRetireReason reason,
            bool spawnEruption)
        {
            if (center == null
                || Main.netMode != NetmodeID.Server
                || !center.CenterKey.IsCanonical
                || !center.TryMarkRetirementAnnounced())
            {
                return;
            }

            ulong lifecycleRevision =
                AdvanceLifecycleRevision(center.Projectile.owner);
            RovaCenterRetirement retirement =
                new RovaCenterRetirement(
                    center.CenterKey,
                    reason,
                    spawnEruption,
                    lifecycleRevision,
                    center.AdmissionNonceValue);
            RetirementIndex.RetireCenter(center.CenterKey);
            SendCenterRetirement(retirement, -1);
            SendManifestSummary(-1, center.Projectile.owner, centerOverride: null);
            SariaDebug.LogSilent(
                "RovaLifecycle",
                $"retired center {center.CenterKey}, reason={reason}");
        }

        internal static void NotifyBeamPreKill(
            RovaBeam beam,
            RovaRetireReason reason,
            bool removedActiveBeam)
        {
            if (beam == null
                || Main.netMode != NetmodeID.Server
                || !beam.BeamKey.IsCanonical
                || !beam.TryMarkRetirementAnnounced())
            {
                return;
            }

            ulong lifecycleRevision = removedActiveBeam
                ? AdvanceLifecycleRevision(beam.Projectile.owner)
                : GetLifecycleRevision(beam.Projectile.owner);
            RovaBeamRetirement retirement =
                new RovaBeamRetirement(
                    beam.BeamKey,
                    reason,
                    lifecycleRevision,
                    beam.AdmissionNonceValue);
            RetirementIndex.RetireBeam(beam.BeamKey);
            SendBeamRetirement(retirement, -1);
            if (removedActiveBeam)
                SendManifestSummary(-1, beam.Projectile.owner);
            SariaDebug.LogSilent(
                "RovaLifecycle",
                $"retired beam {beam.BeamKey}, reason={reason}");
        }

        internal static void NotifyCenterShotArmed(RovaCenter center)
        {
            if (center == null
                || Main.netMode != NetmodeID.Server
                || !center.CenterKey.IsCanonical
                || !ReferenceEquals(
                    FindAcceptedCenter(center.CenterKey),
                    center))
            {
                return;
            }

            RetirementIndex.ObserveCenterGeneration(center.CenterKey);
            RetirementIndex.ClearActiveBeam(center.Projectile.owner);
            AdvanceLifecycleRevision(center.Projectile.owner);
            RovaProjectileLink.SyncState(center.Projectile);
            SendManifestSummary(-1, center.Projectile.owner, center);
        }

        internal static void NotifyCenterWatchdogRepair(
            RovaCenter center,
            RovaBeamKey? staleBeamKey)
        {
            if (center == null
                || Main.netMode != NetmodeID.Server
                || !center.CenterKey.IsCanonical
                || !ReferenceEquals(
                    FindAcceptedCenter(center.CenterKey),
                    center))
            {
                return;
            }

            ulong lifecycleRevision =
                AdvanceLifecycleRevision(center.Projectile.owner);

            // Publish the repaired parent first. Beam damage and audio fail
            // closed against this exact state before any stale replica is
            // retired, and the manifest below is the final topology fence.
            RovaProjectileLink.SyncState(center.Projectile);

            RovaBeam activeBeam = FindAcceptedBeamForCenter(center);
            if (activeBeam != null)
            {
                RetirementIndex.ObserveActiveBeam(activeBeam.BeamKey);
                RovaProjectileLink.SyncState(activeBeam.Projectile);
            }

            if (staleBeamKey.HasValue
                && staleBeamKey.Value.IsCanonical
                && staleBeamKey.Value.Center.Equals(center.CenterKey)
                && (activeBeam == null
                    || !activeBeam.BeamKey.Equals(staleBeamKey.Value)))
            {
                RetirementIndex.RetireBeam(staleBeamKey.Value);
                SendBeamRetirement(
                    new RovaBeamRetirement(
                        staleBeamKey.Value,
                        RovaRetireReason.ResyncCorrection,
                        lifecycleRevision,
                        admissionNonce: 0),
                    -1);
            }

            SendManifestSummary(
                -1,
                center.Projectile.owner,
                center);
        }

        private static void RejectCenterAdmission(
            RovaCenterAdmission message,
            int toClient,
            RovaRetireReason reason =
                RovaRetireReason.AdmissionRejected)
        {
            CenterAdmissionReplayGuard.MarkRejected(
                new RovaCenterAdmissionKey(
                    message.Owner,
                    message.AdmissionNonce),
                reason);
            SendCenterRejection(
                message.Owner,
                message.CenterIdentity,
                message.AdmissionNonce,
                toClient,
                reason);
            SendOwnerManifestToClient(
                message.Owner,
                toClient,
                includeSnapshots: true);
        }

        private static void SendCenterRejection(
            int owner,
            int centerIdentity,
            ulong admissionNonce,
            int toClient,
            RovaRetireReason reason)
        {
            SendCenterRetirement(
                new RovaCenterRetirement(
                    new RovaCenterKey(owner, centerIdentity, 0),
                    reason,
                    spawnEruption: false,
                    GetLifecycleRevision(owner),
                    admissionNonce),
                toClient);
        }

        private static void RejectBeamAdmission(
            RovaBeamKey key,
            RovaBeamAdmissionKey admissionKey,
            int toClient,
            RovaRetireReason reason)
        {
            BeamAdmissionReplayGuard.MarkRejected(
                admissionKey,
                reason);
            SendBeamRejection(
                key,
                admissionKey.Nonce,
                toClient,
                reason);
            SendOwnerManifestToClient(
                key.Center.Owner,
                toClient,
                includeSnapshots: true);
        }

        private static void SendBeamRejection(
            RovaBeamKey key,
            ulong admissionNonce,
            int toClient,
            RovaRetireReason reason)
        {
            SendBeamRetirement(
                new RovaBeamRetirement(
                    key,
                    reason,
                    GetLifecycleRevision(key.Center.Owner),
                    admissionNonce),
                toClient);
        }

        private static void SendCenterRetirement(
            RovaCenterRetirement retirement,
            int toClient)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteCenterRetirement(packet, retirement);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(toClient);
        }

        private static void SendBeamRetirement(
            RovaBeamRetirement retirement,
            int toClient)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteBeamRetirement(packet, retirement);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(toClient);
        }

        private static void ApplyCenterRetirement(
            RovaCenterRetirement retirement)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !IsValidOwner(retirement.Key.Owner)
                || !ClientRevisionTracker.TryObserve(
                    retirement.Key.Owner,
                    retirement.LifecycleRevision))
            {
                return;
            }

            RetirementIndex.RetireCenter(retirement.Key);

            bool eruptionPending = retirement.SpawnEruption;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active
                    || projectile.owner != retirement.Key.Owner
                    || projectile.identity != retirement.Key.Identity
                    || projectile.ModProjectile is not RovaCenter center
                    || center.CenterEpochValue != retirement.Key.Epoch
                    || (retirement.Key.Epoch == 0
                        && center.AdmissionNonceValue
                            != retirement.AdmissionNonce))
                {
                    continue;
                }

                if (retirement.Key.Epoch == 0
                    && retirement.Reason
                        == RovaRetireReason.AdmissionIdentityUnavailable)
                {
                    RejectedCenterTransportIdentities[
                        projectile.owner].Add(projectile.identity);
                    ulong now = Main.GameUpdateCount;
                    if (now < NextCenterIdentityRetryTick[
                        projectile.owner])
                    {
                        continue;
                    }

                    NextCenterIdentityRetryTick[projectile.owner] =
                        now + 30;
                    int retryIndex = SpawnProvisionalCenter(
                        projectile.GetSource_FromThis(),
                        projectile.Center,
                        center.AdmissionDamageScaleValue,
                        projectile.owner,
                        center.OwningSariaIdentity,
                        center.AdmissionPersistenceUpgradeValue,
                        continueIdentitySearch: true);
                    if (!Main.projectile.IndexInRange(retryIndex))
                    {
                        // Keep the exact rejected provisional alive so its
                        // idempotent request can retry when a local slot frees.
                        continue;
                    }

                    center.PrepareForReplicaDiscard();
                }
                else if (retirement.Key.Epoch == 0)
                {
                    RejectedCenterTransportIdentities[
                        projectile.owner].Clear();
                    NextCenterIdentityRetryTick[projectile.owner] = 0;
                }

                center.SuppressDespawnEruption = !eruptionPending;
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
                eruptionPending = false;
            }
        }

        private static void ApplyBeamRetirement(RovaBeamRetirement retirement)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !retirement.Key.IsCanonical
                || !ClientRevisionTracker.TryObserve(
                    retirement.Key.Center.Owner,
                    retirement.LifecycleRevision))
            {
                return;
            }

            bool isAdmissionResponse =
                retirement.Reason == RovaRetireReason.AdmissionRejected
                || retirement.Reason
                    == RovaRetireReason.AdmissionIdentityUnavailable;
            if (!isAdmissionResponse)
                RetirementIndex.RetireBeam(retirement.Key);

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == retirement.Key.Center.Owner
                    && projectile.identity == retirement.Key.BeamIdentity
                    && projectile.ModProjectile is RovaBeam beam
                    && beam.BeamKey.Equals(retirement.Key)
                    && (!isAdmissionResponse
                        || (!beam.ServerAccepted
                            && beam.AdmissionNonceValue
                                == retirement.AdmissionNonce)))
                {
                    if (retirement.Reason
                        == RovaRetireReason.AdmissionIdentityUnavailable)
                    {
                        RejectedBeamTransportIdentities[
                            projectile.owner].Add(projectile.identity);
                        ulong now = Main.GameUpdateCount;
                        if (now < NextBeamIdentityRetryTick[
                            projectile.owner])
                        {
                            continue;
                        }

                        NextBeamIdentityRetryTick[projectile.owner] =
                            now + 30;
                        RovaCenter center = FindAcceptedCenter(
                            retirement.Key.Center);
                        int retryIndex = center == null
                            ? -1
                            : SpawnProvisionalBeam(
                                center,
                                projectile.velocity,
                                projectile.ai[1],
                                continueIdentitySearch: true);
                        if (!Main.projectile.IndexInRange(retryIndex))
                        {
                            // Preserve this exact attempt until either a local
                            // slot frees or the canonical manifest supersedes it.
                            continue;
                        }
                    }
                    else if (isAdmissionResponse)
                    {
                        RejectedBeamTransportIdentities[
                            projectile.owner].Clear();
                        NextBeamIdentityRetryTick[projectile.owner] = 0;
                    }

                    beam.PrepareForReplicaDiscard();
                    ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
                }
            }
        }

        private static void ApplyManifest(RovaManifest manifest)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !IsValidOwner(manifest.Owner)
                || (manifest.CenterPresent && !manifest.CenterKey.IsCanonical)
                || (manifest.BeamPresent && !manifest.BeamKey.IsCanonical)
                || !ClientRevisionTracker.TryObserve(
                    manifest.Owner,
                    manifest.LifecycleRevision))
            {
                return;
            }

            RetirementIndex.ApplyManifest(manifest);

            if (manifest.CenterPresent)
            {
                if (manifest.Owner == Main.myPlayer)
                {
                    RejectedCenterTransportIdentities[manifest.Owner].Clear();
                    NextCenterIdentityRetryTick[manifest.Owner] = 0;
                }
            }
            if (manifest.BeamPresent)
            {
                if (manifest.Owner == Main.myPlayer)
                {
                    RejectedBeamTransportIdentities[manifest.Owner].Clear();
                    NextBeamIdentityRetryTick[manifest.Owner] = 0;
                }
            }

            bool foundPendingCenter = false;
            bool foundPendingBeam = false;
            bool discardedDuplicateCenter = false;
            bool discardedDuplicateBeam = false;
            int preferredCenterIndex = -1;
            int preferredBeamIndex = -1;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile candidate = Main.projectile[i];
                if (!candidate.active || candidate.owner != manifest.Owner)
                    continue;

                if (preferredCenterIndex < 0
                    && manifest.CenterPresent
                    && candidate.ModProjectile is RovaCenter candidateCenter
                    && candidateCenter.CenterKey.Equals(manifest.CenterKey))
                {
                    preferredCenterIndex = i;
                }

                if (preferredBeamIndex < 0
                    && manifest.BeamPresent
                    && candidate.ModProjectile is RovaBeam candidateBeam
                    && candidateBeam.ServerAccepted
                    && candidateBeam.BeamKey.Equals(manifest.BeamKey))
                {
                    preferredBeamIndex = i;
                }
            }

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active || projectile.owner != manifest.Owner)
                    continue;
                if (projectile.ModProjectile is TestingStaffRovaCenter or TestingStaffRovaBeam) continue;

                if (projectile.ModProjectile is RovaCenter center)
                {
                    bool keep = i == preferredCenterIndex;
                    bool keepPendingCenterRequest =
                        preferredCenterIndex < 0
                        && !foundPendingCenter
                        && center.CenterEpochValue == 0
                        && projectile.owner == Main.myPlayer;
                    if (keep || keepPendingCenterRequest)
                    {
                        foundPendingCenter |= keepPendingCenterRequest;
                    }
                    else
                    {
                        discardedDuplicateCenter |= manifest.CenterPresent
                            && center.CenterKey.Equals(manifest.CenterKey);
                        if (center.CenterKey.IsCanonical
                            && (!manifest.CenterPresent
                                || !center.CenterKey.Equals(
                                    manifest.CenterKey)))
                            RetirementIndex.RetireCenter(center.CenterKey);
                        center.PrepareForReplicaDiscard();
                        ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
                    }
                    continue;
                }

                if (projectile.ModProjectile is not RovaBeam beam)
                    continue;

                bool keepCanonical = manifest.BeamPresent
                    && i == preferredBeamIndex;
                bool keepPendingBeamRequest = !beam.ServerAccepted
                    && !foundPendingBeam
                    && preferredBeamIndex < 0
                    && projectile.owner == Main.myPlayer
                    && manifest.CenterPresent
                    && beam.BeamKey.Center.Equals(manifest.CenterKey)
                    && beam.ShotSequence == manifest.ShotSequence;
                if (keepCanonical || keepPendingBeamRequest)
                {
                    foundPendingBeam |= keepPendingBeamRequest;
                    continue;
                }

                if (beam.ServerAccepted
                    && beam.BeamKey.IsCanonical
                    && (!manifest.BeamPresent
                        || !beam.BeamKey.Equals(manifest.BeamKey)))
                    RetirementIndex.RetireBeam(beam.BeamKey);
                discardedDuplicateBeam |= manifest.BeamPresent
                    && beam.ServerAccepted
                    && beam.BeamKey.Equals(manifest.BeamKey);
                beam.PrepareForReplicaDiscard();
                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(projectile);
            }

            if (preferredCenterIndex >= 0
                && Main.projectile[preferredCenterIndex].active)
            {
                ProjectileOwnershipSafetySystem.RestoreIdentityMapping(
                    Main.projectile[preferredCenterIndex]);
            }

            if (preferredBeamIndex >= 0
                && Main.projectile[preferredBeamIndex].active)
            {
                ProjectileOwnershipSafetySystem.RestoreIdentityMapping(
                    Main.projectile[preferredBeamIndex]);
            }

            if (discardedDuplicateCenter
                && preferredCenterIndex >= 0
                && Main.projectile[preferredCenterIndex].active
                && Main.projectile[preferredCenterIndex].ModProjectile
                    is RovaCenter preferredCenter)
            {
                preferredCenter.RebuildLocalRingAfterReplicaCleanup();
            }

            if (discardedDuplicateBeam
                && preferredBeamIndex >= 0
                && Main.projectile[preferredBeamIndex].active
                && Main.projectile[preferredBeamIndex].ModProjectile
                    is RovaBeam preferredBeam)
            {
                preferredBeam.RebuildLocalChildrenAfterReplicaCleanup();
            }

            bool foundCenter = !manifest.CenterPresent
                || HasExactCenterReplica(manifest);
            bool foundBeam = !manifest.BeamPresent
                || HasExactBeamReplica(manifest.BeamKey);
            if (!foundCenter || !foundBeam)
            {
                RequestOwnerManifest(manifest.Owner);
            }
        }

        private static bool HasExactCenterReplica(RovaManifest manifest)
        {
            RovaCenterKey key = manifest.CenterKey;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == key.Owner
                    && projectile.identity == key.Identity
                    && projectile.ModProjectile is RovaCenter center
                    && manifest.MatchesCenterState(
                        center.CenterKey,
                        center.BeamShotSequenceValue,
                        center.ActiveBeamIdentityValue))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasExactBeamReplica(RovaBeamKey key)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == key.Center.Owner
                    && projectile.identity == key.BeamIdentity
                    && projectile.ModProjectile is RovaBeam beam
                    && beam.ServerAccepted
                    && beam.BeamKey.Equals(key))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool IsRetired(RovaCenterKey key)
        {
            return RetirementIndex.Contains(key);
        }

        internal static bool IsRetired(RovaBeamKey key)
        {
            return RetirementIndex.Contains(key);
        }

        internal static void SendOwnerManifestToClient(
            int owner,
            int toClient,
            bool includeSnapshots)
        {
            if (Main.netMode != NetmodeID.Server
                || !IsValidOwner(owner)
                || (toClient >= 0 && !IsValidOwner(toClient)))
            {
                return;
            }

            RovaCenter center = FindAcceptedCenter(owner);
            if (includeSnapshots && center != null)
            {
                Projectile saria = RovaProjectileLink.Find<Saria>(
                    owner,
                    center.OwningSariaIdentity);
                if (saria != null)
                    SendProjectileSnapshot(saria, toClient);

                SendProjectileSnapshot(center.Projectile, toClient);
                RovaBeam beam = FindAcceptedBeamForCenter(center);
                if (beam != null)
                    SendProjectileSnapshot(beam.Projectile, toClient);
            }

            SendManifestSummary(toClient, owner, center);
        }

        private static void SendManifestSummary(
            int toClient,
            int owner,
            RovaCenter centerOverride = null)
        {
            if (Main.netMode != NetmodeID.Server || !IsValidOwner(owner))
                return;

            RovaCenter center = centerOverride ?? FindAcceptedCenter(owner);
            bool centerPresent = center != null
                && center.Projectile.active
                && center.CenterKey.IsCanonical;
            RovaBeam beam = centerPresent
                ? FindAcceptedBeamForCenter(center)
                : null;
            RovaManifest manifest = new RovaManifest(
                owner,
                GetLifecycleRevision(owner),
                centerPresent,
                centerPresent ? center.Projectile.identity : -1,
                centerPresent ? center.CenterEpochValue : 0,
                centerPresent ? center.BeamShotSequenceValue : 0,
                centerPresent ? center.ActiveBeamIdentityValue : -1,
                beam != null);

            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId);
            RovaLifecyclePacketCodec.WriteManifest(packet, manifest);
            NetworkProfiler.RecordSend(PacketId, packet);
            packet.Send(toClient);
        }

        private static void SendProjectileSnapshot(
            Projectile projectile,
            int toClient)
        {
            if (projectile == null || !projectile.active)
                return;

            NetMessage.SendData(
                MessageID.SyncProjectile,
                toClient,
                -1,
                null,
                projectile.whoAmI);
        }

        internal static void BroadcastHeartbeatManifests()
        {
            if (Main.netMode != NetmodeID.Server
                || Main.GameUpdateCount % ManifestHeartbeatTicks != 0)
            {
                return;
            }

            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                if (Main.player[owner].active
                    || LifecycleRevisionByOwner[owner] > 0)
                {
                    SendManifestSummary(-1, owner);
                }
            }
        }

        internal static void UpdateServerPlayerSessions()
        {
            if (Main.netMode != NetmodeID.Server)
                return;

            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                bool isActive = Main.player[owner].active;
                if (isActive == WasServerPlayerActive[owner])
                    continue;

                ResetServerOwnerAdmissionSession(owner);
                WasServerPlayerActive[owner] = isActive;
            }
        }

        private static void EnsureServerOwnerSession(int owner)
        {
            if (Main.netMode != NetmodeID.Server
                || !IsValidOwner(owner)
                || WasServerPlayerActive[owner]
                || !Main.player[owner].active)
            {
                return;
            }

            ResetServerOwnerAdmissionSession(owner);
            WasServerPlayerActive[owner] = true;
        }

        private static void ResetServerOwnerAdmissionSession(int owner)
        {
            CenterAdmissionReplayGuard.ResetOwner(owner);
            BeamAdmissionReplayGuard.ResetOwner(owner);
        }

        internal static RovaCenter FindAcceptedCenter(int owner)
        {
            if (!IsValidOwner(owner))
                return null;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == owner
                    && projectile.ModProjectile is RovaCenter center
                    && center.CenterKey.IsCanonical
                    && !RetirementIndex.Contains(center.CenterKey))
                {
                    return center;
                }
            }

            return null;
        }

        internal static RovaCenter FindAcceptedCenter(RovaCenterKey key)
        {
            if (!key.IsCanonical || RetirementIndex.Contains(key))
                return null;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == key.Owner
                    && projectile.identity == key.Identity
                    && projectile.ModProjectile is RovaCenter center
                    && center.CenterKey.Equals(key))
                {
                    return center;
                }
            }

            return null;
        }

        internal static RovaBeam FindAcceptedBeamForCenter(RovaCenter center)
        {
            if (center == null || center.ActiveBeamIdentityValue < 0)
                return null;

            return FindAcceptedBeam(
                center.CenterKey,
                center.BeamShotSequenceValue,
                center.ActiveBeamIdentityValue);
        }

        internal static RovaBeam FindAcceptedBeam(
            RovaCenterKey centerKey,
            int shotSequence,
            int beamIdentity)
        {
            RovaBeamKey key =
                new RovaBeamKey(centerKey, shotSequence, beamIdentity);
            if (!key.IsCanonical || RetirementIndex.Contains(key))
                return null;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == centerKey.Owner
                    && projectile.identity == beamIdentity
                    && projectile.ModProjectile is RovaBeam beam
                    && beam.ServerAccepted
                    && beam.BeamKey.Equals(key))
                {
                    return beam;
                }
            }

            return null;
        }

        internal static Projectile FindAnyProjectile(int owner, int identity)
        {
            if (!IsValidOwner(owner) || !IsValidIdentity(identity))
                return null;

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active
                    && projectile.owner == owner
                    && projectile.identity == identity)
                {
                    return projectile;
                }
            }

            return null;
        }

        private static int SpawnClientProvisionalSkippingRejectedIdentities(
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int type,
            int damage,
            float knockBack,
            int owner,
            HashSet<int> rejectedIdentities,
            float ai0,
            float ai1)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient
                || !IsValidOwner(owner)
                || rejectedIdentities == null)
            {
                return -1;
            }

            int targetSlot = FindFreeClientSlot(
                owner,
                rejectedIdentities);
            if (targetSlot < 0 && rejectedIdentities.Count > 0)
            {
                // Every currently free slot has already conflicted with the
                // server. Start another full pass so a slot that has since
                // become available can be reconsidered after the caller's
                // retry backoff, rather than immediately starting a storm.
                rejectedIdentities.Clear();
                return -1;
            }

            if (targetSlot < 0)
            {
                // Never let NewProjectile fall back to FindOldestProjectile;
                // an admission retry must not evict unrelated gameplay.
                return -1;
            }

            List<int> temporarilyReservedSlots = new List<int>();
            for (int i = 0; i < targetSlot; i++)
            {
                if (!Main.projectile[i].active)
                {
                    Main.projectile[i].active = true;
                    temporarilyReservedSlots.Add(i);
                }
            }

            int projectileIndex;
            try
            {
                projectileIndex = Projectile.NewProjectile(
                    source,
                    position,
                    velocity,
                    type,
                    damage,
                    knockBack,
                    owner,
                    ai0,
                    ai1);
            }
            finally
            {
                for (int i = 0; i < temporarilyReservedSlots.Count; i++)
                    Main.projectile[temporarilyReservedSlots[i]].active = false;
            }

            if (projectileIndex == targetSlot
                && Main.projectile.IndexInRange(projectileIndex)
                && Main.projectile[projectileIndex].active
                && Main.projectile[projectileIndex].owner == owner
                && Main.projectile[projectileIndex].identity == targetSlot)
            {
                return projectileIndex;
            }

            if (Main.projectile.IndexInRange(projectileIndex)
                && Main.projectile[projectileIndex].active)
            {
                if (Main.projectile[projectileIndex].ModProjectile
                    is RovaCenter center)
                {
                    center.PrepareForReplicaDiscard();
                }
                else if (Main.projectile[projectileIndex].ModProjectile
                    is RovaBeam beam)
                {
                    beam.PrepareForReplicaDiscard();
                }

                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                    Main.projectile[projectileIndex]);
            }

            return -1;
        }

        private static int FindFreeClientSlot(
            int owner,
            HashSet<int> rejectedIdentities)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                if (!Main.projectile[i].active
                    && !rejectedIdentities.Contains(i)
                    && FindAnyProjectile(owner, i) == null)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Creates an authoritative Rova projectile in the exact physical slot
        /// reserved by its owner-client provisional. Keeping slot and identity
        /// equal on both authorities prevents any later vanilla projectile
        /// allocation from reusing the same owner-scoped transport identity.
        /// </summary>
        private static int SpawnCanonicalProjectileAtReservedIdentity(
            IEntitySource source,
            Vector2 position,
            Vector2 velocity,
            int type,
            int damage,
            float knockBack,
            int owner,
            int reservedIdentity,
            float ai0,
            float ai1)
        {
            if (Main.netMode != NetmodeID.Server
                || !IsValidOwner(owner)
                || !IsValidIdentity(reservedIdentity)
                || Main.projectile[reservedIdentity].active
                || FindAnyProjectile(owner, reservedIdentity) != null)
            {
                return -1;
            }

            List<int> temporarilyReservedSlots = new List<int>();
            for (int i = 0; i < reservedIdentity; i++)
            {
                if (!Main.projectile[i].active)
                {
                    Main.projectile[i].active = true;
                    temporarilyReservedSlots.Add(i);
                }
            }

            int projectileIndex;
            try
            {
                projectileIndex = Projectile.NewProjectile(
                    source,
                    position,
                    velocity,
                    type,
                    damage,
                    knockBack,
                    owner,
                    ai0,
                    ai1);
            }
            finally
            {
                for (int i = 0; i < temporarilyReservedSlots.Count; i++)
                    Main.projectile[temporarilyReservedSlots[i]].active = false;
            }

            if (projectileIndex == reservedIdentity
                && Main.projectile.IndexInRange(projectileIndex)
                && Main.projectile[projectileIndex].active
                && Main.projectile[projectileIndex].owner == owner
                && Main.projectile[projectileIndex].identity
                    == reservedIdentity)
            {
                return projectileIndex;
            }

            if (Main.projectile.IndexInRange(projectileIndex)
                && Main.projectile[projectileIndex].active)
            {
                if (Main.projectile[projectileIndex].ModProjectile
                    is RovaCenter center)
                {
                    center.PrepareForReplicaDiscard();
                }
                else if (Main.projectile[projectileIndex].ModProjectile
                    is RovaBeam beam)
                {
                    beam.PrepareForReplicaDiscard();
                }

                ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(
                    Main.projectile[projectileIndex]);
            }

            return -1;
        }

        private static bool HasUniqueProvisionalIdentity(
            Projectile projectile)
        {
            if (projectile == null
                || !projectile.active
                || !IsValidOwner(projectile.owner)
                || !IsValidIdentity(projectile.identity)
                || projectile.identity != projectile.whoAmI)
            {
                return false;
            }

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile other = Main.projectile[i];
                if (i != projectile.whoAmI
                    && other.active
                    && other.owner == projectile.owner
                    && other.identity == projectile.identity)
                {
                    return false;
                }
            }

            // This tModLoader version allocates owner identity from whoAmI.
            // The owner keeps this exact physical slot occupied, and server
            // admission mirrors the canonical projectile into the same slot.
            // That reserves the transport identity against ordinary spawns on
            // both authorities for the complete Rova lifetime.
            return Main.projectileIdentity[
                projectile.owner,
                projectile.identity] == projectile.whoAmI;
        }

        private static int NextCenterEpoch(int owner)
        {
            int next = NextEpochByOwner[owner] + 1;
            if (next <= 0)
                next = 1;

            NextEpochByOwner[owner] = next;
            return next;
        }

        private static ulong AdvanceLifecycleRevision(int owner)
        {
            if (!IsValidOwner(owner))
                return 0;

            ulong next = LifecycleRevisionByOwner[owner] + 1;
            if (next == 0)
                next = 1;

            LifecycleRevisionByOwner[owner] = next;
            return next;
        }

        private static ulong GetLifecycleRevision(int owner)
        {
            return IsValidOwner(owner)
                ? LifecycleRevisionByOwner[owner]
                : 0;
        }

        private static ulong CreateAdmissionNonce(int owner)
        {
            if (!IsValidOwner(owner))
                return 0;

            ulong next = NextAdmissionNonceByOwner[owner] + 1;
            if (next == 0)
                next = 1;

            NextAdmissionNonceByOwner[owner] = next;
            return next;
        }

        private static HashSet<int>[] CreateIdentitySetArray()
        {
            HashSet<int>[] sets = new HashSet<int>[Main.maxPlayers];
            for (int i = 0; i < sets.Length; i++)
                sets[i] = new HashSet<int>();

            return sets;
        }

        private static bool IsValidOwner(int owner)
        {
            return owner >= 0 && owner < Main.maxPlayers;
        }

        private static bool IsValidIdentity(int identity)
        {
            return identity >= 0 && identity < Main.maxProjectiles;
        }

        private static bool IsFiniteVector(Vector2 position)
        {
            return float.IsFinite(position.X)
                && float.IsFinite(position.Y);
        }

        private static Vector2 ClampToWorld(Vector2 position)
        {
            return new Vector2(
                MathHelper.Clamp(position.X, 0f, Main.maxTilesX * 16f - 1f),
                MathHelper.Clamp(position.Y, 0f, Main.maxTilesY * 16f - 1f));
        }
    }

    public sealed class RovaLifecycleSystem : ModSystem
    {
        public override void OnWorldLoad()
        {
            RovaLifecycleNetworking.Reset();
        }

        public override void OnWorldUnload()
        {
            RovaLifecycleNetworking.Reset();
        }

        public override void PostUpdateEverything()
        {
            RovaLifecycleNetworking.UpdateServerPlayerSessions();
            RovaLifecycleNetworking.BroadcastHeartbeatManifests();
        }
    }
}
