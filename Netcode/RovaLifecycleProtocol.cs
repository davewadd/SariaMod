using System;
using System.IO;

namespace SariaMod.Netcode
{
    internal enum RovaLifecycleMessageKind : byte
    {
        CenterAdmissionRequest = 1,
        BeamAdmissionRequest = 2,
        CenterUnsummonRequest = 3,
        RetireCenter = 4,
        RetireBeam = 5,
        ManifestRequest = 6,
        Manifest = 7
    }

    internal enum RovaRetireReason : byte
    {
        Natural = 1,
        OwnerUnsummon = 2,
        ParentMissing = 3,
        AdmissionRejected = 4,
        Duplicate = 5,
        ResyncCorrection = 6,
        AdmissionIdentityUnavailable = 7
    }

    internal readonly struct RovaCenterKey : IEquatable<RovaCenterKey>
    {
        internal RovaCenterKey(int owner, int identity, int epoch)
        {
            Owner = owner;
            Identity = identity;
            Epoch = epoch;
        }

        internal int Owner { get; }
        internal int Identity { get; }
        internal int Epoch { get; }
        internal bool IsCanonical => Owner >= 0 && Identity >= 0 && Epoch > 0;

        public bool Equals(RovaCenterKey other)
        {
            return Owner == other.Owner
                && Identity == other.Identity
                && Epoch == other.Epoch;
        }

        public override bool Equals(object obj)
        {
            return obj is RovaCenterKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Owner, Identity, Epoch);
        }

        public override string ToString()
        {
            return $"{Owner}:{Identity}@{Epoch}";
        }
    }

    internal readonly struct RovaBeamKey : IEquatable<RovaBeamKey>
    {
        internal RovaBeamKey(
            RovaCenterKey center,
            int shotSequence,
            int beamIdentity)
        {
            Center = center;
            ShotSequence = shotSequence;
            BeamIdentity = beamIdentity;
        }

        internal RovaCenterKey Center { get; }
        internal int ShotSequence { get; }
        internal int BeamIdentity { get; }
        internal bool IsCanonical => Center.IsCanonical
            && ShotSequence > 0
            && BeamIdentity >= 0;

        public bool Equals(RovaBeamKey other)
        {
            return Center.Equals(other.Center)
                && ShotSequence == other.ShotSequence
                && BeamIdentity == other.BeamIdentity;
        }

        public override bool Equals(object obj)
        {
            return obj is RovaBeamKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Center, ShotSequence, BeamIdentity);
        }

        public override string ToString()
        {
            return $"{Center}/shot:{ShotSequence}/beam:{BeamIdentity}";
        }
    }

    internal enum RovaBeamTopologyKind : byte
    {
        None = 0,
        Unique = 1,
        Ambiguous = 2
    }

    internal readonly struct RovaBeamTopologyObservation
    {
        private RovaBeamTopologyObservation(
            RovaBeamTopologyKind kind,
            RovaBeamKey uniqueKey)
        {
            Kind = kind;
            UniqueKey = uniqueKey;
        }

        internal RovaBeamTopologyKind Kind { get; }
        internal RovaBeamKey UniqueKey { get; }

        internal static RovaBeamTopologyObservation NoBeam =>
            new RovaBeamTopologyObservation(
                RovaBeamTopologyKind.None,
                default);

        internal static RovaBeamTopologyObservation Unique(
            RovaBeamKey key)
        {
            return new RovaBeamTopologyObservation(
                RovaBeamTopologyKind.Unique,
                key);
        }

        internal static RovaBeamTopologyObservation Ambiguous =>
            new RovaBeamTopologyObservation(
                RovaBeamTopologyKind.Ambiguous,
                default);

        internal bool TryGetExactUnique(
            RovaCenterKey center,
            int shotSequence,
            out RovaBeamKey key)
        {
            key = UniqueKey;
            return Kind == RovaBeamTopologyKind.Unique
                && key.IsCanonical
                && key.Center.Equals(center)
                && key.ShotSequence == shotSequence;
        }
    }

    internal enum RovaCenterWatchdogAction : byte
    {
        None = 0,
        AdoptExactBeam = 1,
        NormalizePendingShot = 2,
        RetryTimedOutShot = 3,
        EnterCooldownFromStalePointer = 4,
        AmbiguousExactBeams = 5,
        NormalizePhaseTimer = 6
    }

    internal readonly struct RovaCenterWatchdogState
    {
        internal RovaCenterWatchdogState(
            RovaCenterKey center,
            int shotSequence,
            bool beamFired,
            bool awaitingBeam,
            int activeBeamIdentity,
            int beamCooldownTimer,
            int pendingAdmissionAge,
            int missingActiveBeamAge)
        {
            Center = center;
            ShotSequence = shotSequence;
            BeamFired = beamFired;
            AwaitingBeam = awaitingBeam;
            ActiveBeamIdentity = activeBeamIdentity;
            BeamCooldownTimer = beamCooldownTimer;
            PendingAdmissionAge = pendingAdmissionAge;
            MissingActiveBeamAge = missingActiveBeamAge;
        }

        internal RovaCenterKey Center { get; }
        internal int ShotSequence { get; }
        internal bool BeamFired { get; }
        internal bool AwaitingBeam { get; }
        internal int ActiveBeamIdentity { get; }
        internal int BeamCooldownTimer { get; }
        internal int PendingAdmissionAge { get; }
        internal int MissingActiveBeamAge { get; }
    }

    internal readonly struct RovaCenterWatchdogDecision
    {
        internal RovaCenterWatchdogDecision(
            RovaCenterWatchdogAction action,
            int shotSequence,
            bool beamFired,
            bool awaitingBeam,
            int activeBeamIdentity,
            int beamCooldownTimer,
            int pendingAdmissionAge,
            int missingActiveBeamAge,
            bool suppressCooldownAdvance,
            bool publishCanonicalState)
        {
            Action = action;
            ShotSequence = shotSequence;
            BeamFired = beamFired;
            AwaitingBeam = awaitingBeam;
            ActiveBeamIdentity = activeBeamIdentity;
            BeamCooldownTimer = beamCooldownTimer;
            PendingAdmissionAge = pendingAdmissionAge;
            MissingActiveBeamAge = missingActiveBeamAge;
            SuppressCooldownAdvance = suppressCooldownAdvance;
            PublishCanonicalState = publishCanonicalState;
        }

        internal RovaCenterWatchdogAction Action { get; }
        internal int ShotSequence { get; }
        internal bool BeamFired { get; }
        internal bool AwaitingBeam { get; }
        internal int ActiveBeamIdentity { get; }
        internal int BeamCooldownTimer { get; }
        internal int PendingAdmissionAge { get; }
        internal int MissingActiveBeamAge { get; }
        internal bool SuppressCooldownAdvance { get; }
        internal bool PublishCanonicalState { get; }
    }

    /// <summary>
    /// Pure server phase policy for RovaCenter. Runtime topology discovery is
    /// deliberately separate so this policy can be exercised without Terraria
    /// and can never match a beam by an ownerless numeric identity.
    /// </summary>
    internal static class RovaCenterPhaseWatchdog
    {
        internal const int PendingAdmissionTimeoutTicks = 300;
        internal const int MissingActiveBeamGraceTicks = 15;

        internal static RovaCenterWatchdogDecision Evaluate(
            RovaCenterWatchdogState state,
            RovaBeamTopologyObservation topology)
        {
            int pendingAge = Math.Max(0, state.PendingAdmissionAge);
            int missingAge = Math.Max(0, state.MissingActiveBeamAge);

            if (!state.Center.IsCanonical)
            {
                return CreateDecision(
                    state,
                    RovaCenterWatchdogAction.None,
                    pendingAge,
                    missingAge,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: false);
            }

            if (topology.TryGetExactUnique(
                state.Center,
                state.ShotSequence,
                out RovaBeamKey exactBeam))
            {
                bool changed = !state.BeamFired
                    || state.AwaitingBeam
                    || state.ActiveBeamIdentity != exactBeam.BeamIdentity
                    || state.BeamCooldownTimer != 0;
                return new RovaCenterWatchdogDecision(
                    changed
                        ? RovaCenterWatchdogAction.AdoptExactBeam
                        : RovaCenterWatchdogAction.None,
                    state.ShotSequence,
                    beamFired: true,
                    awaitingBeam: false,
                    exactBeam.BeamIdentity,
                    beamCooldownTimer: 0,
                    pendingAdmissionAge: 0,
                    missingActiveBeamAge: 0,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: changed);
            }

            if (topology.Kind == RovaBeamTopologyKind.Ambiguous)
            {
                return CreateDecision(
                    state,
                    RovaCenterWatchdogAction.AmbiguousExactBeams,
                    pendingAge,
                    missingAge,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: false);
            }

            if (state.AwaitingBeam)
            {
                int normalizedShot = state.ShotSequence > 0
                    ? state.ShotSequence
                    : 1;
                int nextPendingAge = IncrementSaturating(pendingAge);
                if (nextPendingAge >= PendingAdmissionTimeoutTicks)
                {
                    int retryShot = state.ShotSequence > 0
                        ? AdvanceShotSequence(state.ShotSequence)
                        : 1;
                    return new RovaCenterWatchdogDecision(
                        RovaCenterWatchdogAction.RetryTimedOutShot,
                        retryShot,
                        beamFired: true,
                        awaitingBeam: true,
                        activeBeamIdentity: -1,
                        beamCooldownTimer: 0,
                        pendingAdmissionAge: 0,
                        missingActiveBeamAge: 0,
                        suppressCooldownAdvance: true,
                        publishCanonicalState: true);
                }

                bool changed = !state.BeamFired
                    || state.ActiveBeamIdentity >= 0
                    || state.BeamCooldownTimer != 0
                    || state.ShotSequence != normalizedShot;
                return new RovaCenterWatchdogDecision(
                    changed
                        ? RovaCenterWatchdogAction.NormalizePendingShot
                        : RovaCenterWatchdogAction.None,
                    normalizedShot,
                    beamFired: true,
                    awaitingBeam: true,
                    activeBeamIdentity: -1,
                    beamCooldownTimer: 0,
                    pendingAdmissionAge: nextPendingAge,
                    missingActiveBeamAge: 0,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: changed);
            }

            // A center cannot be in its charging phase while still pointing at
            // a beam. Repair this immediately so the normal fire threshold
            // cannot create a second shot from the stale pointer state.
            if (state.ActiveBeamIdentity >= 0 && !state.BeamFired)
            {
                return new RovaCenterWatchdogDecision(
                    RovaCenterWatchdogAction.EnterCooldownFromStalePointer,
                    state.ShotSequence,
                    beamFired: true,
                    awaitingBeam: false,
                    activeBeamIdentity: -1,
                    beamCooldownTimer: 0,
                    pendingAdmissionAge: 0,
                    missingActiveBeamAge: 0,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: true);
            }

            if (state.ActiveBeamIdentity >= 0)
            {
                int nextMissingAge = IncrementSaturating(missingAge);
                if (nextMissingAge >= MissingActiveBeamGraceTicks)
                {
                    return new RovaCenterWatchdogDecision(
                        RovaCenterWatchdogAction.EnterCooldownFromStalePointer,
                        state.ShotSequence,
                        beamFired: true,
                        awaitingBeam: false,
                        activeBeamIdentity: -1,
                        beamCooldownTimer: 0,
                        pendingAdmissionAge: 0,
                        missingActiveBeamAge: 0,
                        suppressCooldownAdvance: true,
                        publishCanonicalState: true);
                }

                return CreateDecision(
                    state,
                    RovaCenterWatchdogAction.None,
                    pendingAdmissionAge: 0,
                    missingActiveBeamAge: nextMissingAge,
                    suppressCooldownAdvance: true,
                    publishCanonicalState: false);
            }

            bool invalidPhaseTimer = state.BeamFired
                ? state.BeamCooldownTimer < 0
                : state.BeamCooldownTimer != 0;
            if (invalidPhaseTimer)
            {
                return new RovaCenterWatchdogDecision(
                    RovaCenterWatchdogAction.NormalizePhaseTimer,
                    state.ShotSequence,
                    state.BeamFired,
                    awaitingBeam: false,
                    activeBeamIdentity: -1,
                    beamCooldownTimer: 0,
                    pendingAdmissionAge: 0,
                    missingActiveBeamAge: 0,
                    suppressCooldownAdvance: state.BeamFired,
                    publishCanonicalState: true);
            }

            return CreateDecision(
                state,
                RovaCenterWatchdogAction.None,
                pendingAdmissionAge: 0,
                missingActiveBeamAge: 0,
                suppressCooldownAdvance: false,
                publishCanonicalState: false);
        }

        internal static int AdvanceShotSequence(int shotSequence)
        {
            return shotSequence >= int.MaxValue || shotSequence < 0
                ? 1
                : shotSequence + 1;
        }

        private static int IncrementSaturating(int value)
        {
            return value >= int.MaxValue ? int.MaxValue : value + 1;
        }

        private static RovaCenterWatchdogDecision CreateDecision(
            RovaCenterWatchdogState state,
            RovaCenterWatchdogAction action,
            int pendingAdmissionAge,
            int missingActiveBeamAge,
            bool suppressCooldownAdvance,
            bool publishCanonicalState)
        {
            return new RovaCenterWatchdogDecision(
                action,
                state.ShotSequence,
                state.BeamFired,
                state.AwaitingBeam,
                state.ActiveBeamIdentity,
                state.BeamCooldownTimer,
                pendingAdmissionAge,
                missingActiveBeamAge,
                suppressCooldownAdvance,
                publishCanonicalState);
        }
    }

    internal readonly struct RovaCenterAdmission
    {
        internal RovaCenterAdmission(
            int owner,
            ulong admissionNonce,
            int centerIdentity,
            int sariaIdentity,
            float positionX,
            float positionY,
            bool persistenceUpgrade,
            int damageScale)
        {
            Owner = owner;
            AdmissionNonce = admissionNonce;
            CenterIdentity = centerIdentity;
            SariaIdentity = sariaIdentity;
            PositionX = positionX;
            PositionY = positionY;
            PersistenceUpgrade = persistenceUpgrade;
            DamageScale = damageScale;
        }

        internal int Owner { get; }
        internal ulong AdmissionNonce { get; }
        internal int CenterIdentity { get; }
        internal int SariaIdentity { get; }
        internal float PositionX { get; }
        internal float PositionY { get; }
        internal bool PersistenceUpgrade { get; }
        internal int DamageScale { get; }
    }

    internal readonly struct RovaBeamAdmission
    {
        internal RovaBeamAdmission(
            RovaBeamKey key,
            ulong admissionNonce)
        {
            Key = key;
            AdmissionNonce = admissionNonce;
        }

        internal RovaBeamKey Key { get; }
        internal ulong AdmissionNonce { get; }
    }

    internal readonly struct RovaCenterRetirement
    {
        internal RovaCenterRetirement(
            RovaCenterKey key,
            RovaRetireReason reason,
            bool spawnEruption,
            ulong lifecycleRevision,
            ulong admissionNonce)
        {
            Key = key;
            Reason = reason;
            SpawnEruption = spawnEruption;
            LifecycleRevision = lifecycleRevision;
            AdmissionNonce = admissionNonce;
        }

        internal RovaCenterKey Key { get; }
        internal RovaRetireReason Reason { get; }
        internal bool SpawnEruption { get; }
        internal ulong LifecycleRevision { get; }
        internal ulong AdmissionNonce { get; }
    }

    internal readonly struct RovaBeamRetirement
    {
        internal RovaBeamRetirement(
            RovaBeamKey key,
            RovaRetireReason reason,
            ulong lifecycleRevision,
            ulong admissionNonce)
        {
            Key = key;
            Reason = reason;
            LifecycleRevision = lifecycleRevision;
            AdmissionNonce = admissionNonce;
        }

        internal RovaBeamKey Key { get; }
        internal RovaRetireReason Reason { get; }
        internal ulong LifecycleRevision { get; }
        internal ulong AdmissionNonce { get; }
    }

    internal readonly struct RovaManifest
    {
        internal RovaManifest(
            int owner,
            ulong lifecycleRevision,
            bool centerPresent,
            int centerIdentity,
            int centerEpoch,
            int shotSequence,
            int activeBeamIdentity,
            bool beamPresent)
        {
            Owner = owner;
            LifecycleRevision = lifecycleRevision;
            CenterPresent = centerPresent;
            CenterIdentity = centerIdentity;
            CenterEpoch = centerEpoch;
            ShotSequence = shotSequence;
            ActiveBeamIdentity = activeBeamIdentity;
            BeamPresent = beamPresent;
        }

        internal int Owner { get; }
        internal ulong LifecycleRevision { get; }
        internal bool CenterPresent { get; }
        internal int CenterIdentity { get; }
        internal int CenterEpoch { get; }
        internal int ShotSequence { get; }
        internal int ActiveBeamIdentity { get; }
        internal bool BeamPresent { get; }

        internal RovaCenterKey CenterKey =>
            new RovaCenterKey(Owner, CenterIdentity, CenterEpoch);

        internal RovaBeamKey BeamKey =>
            new RovaBeamKey(CenterKey, ShotSequence, ActiveBeamIdentity);

        internal bool MatchesCenterState(
            RovaCenterKey key,
            int shotSequence,
            int activeBeamIdentity)
        {
            return CenterPresent
                && CenterKey.Equals(key)
                && ShotSequence == shotSequence
                && ActiveBeamIdentity == activeBeamIdentity;
        }
    }

    internal readonly struct RovaCenterAdmissionKey
        : IEquatable<RovaCenterAdmissionKey>
    {
        internal RovaCenterAdmissionKey(int owner, ulong nonce)
        {
            Owner = owner;
            Nonce = nonce;
        }

        internal int Owner { get; }
        internal ulong Nonce { get; }
        internal bool IsValid => Owner >= 0 && Nonce != 0;

        public bool Equals(RovaCenterAdmissionKey other)
        {
            return Owner == other.Owner && Nonce == other.Nonce;
        }

        public override bool Equals(object obj)
        {
            return obj is RovaCenterAdmissionKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Owner, Nonce);
        }
    }

    internal readonly struct RovaCenterAdmissionOutcome
    {
        internal RovaCenterAdmissionOutcome(
            bool accepted,
            RovaCenterKey acceptedKey,
            RovaRetireReason rejectionReason)
        {
            Accepted = accepted;
            AcceptedKey = acceptedKey;
            RejectionReason = rejectionReason;
        }

        internal bool Accepted { get; }
        internal RovaCenterKey AcceptedKey { get; }
        internal RovaRetireReason RejectionReason { get; }
    }

    /// <summary>
    /// Records the latest terminal center admission result per connected owner.
    /// Monotonic nonces make every older request permanently stale without an
    /// unbounded replay dictionary. Owner state is reset on a new connection.
    /// </summary>
    internal sealed class RovaCenterAdmissionReplayGuard
    {
        private readonly System.Collections.Generic.Dictionary<
            RovaCenterAdmissionKey,
            RovaCenterAdmissionOutcome> outcomes =
            new System.Collections.Generic.Dictionary<
                RovaCenterAdmissionKey,
                RovaCenterAdmissionOutcome>();
        private readonly System.Collections.Generic.Dictionary<
            int,
            RovaCenterAdmissionKey> latestKeysByOwner =
            new System.Collections.Generic.Dictionary<
                int,
                RovaCenterAdmissionKey>();

        internal bool TryBegin(
            RovaCenterAdmissionKey key,
            out RovaCenterAdmissionOutcome existingOutcome)
        {
            if (!key.IsValid)
            {
                existingOutcome = default;
                return false;
            }

            if (latestKeysByOwner.TryGetValue(
                key.Owner,
                out RovaCenterAdmissionKey latestKey))
            {
                if (key.Nonce < latestKey.Nonce)
                {
                    existingOutcome = new RovaCenterAdmissionOutcome(
                        accepted: false,
                        acceptedKey: default,
                        rejectionReason:
                            RovaRetireReason.AdmissionRejected);
                    return false;
                }

                if (key.Nonce == latestKey.Nonce)
                {
                    if (!outcomes.TryGetValue(key, out existingOutcome))
                    {
                        existingOutcome = new RovaCenterAdmissionOutcome(
                            accepted: false,
                            acceptedKey: default,
                            rejectionReason:
                                RovaRetireReason.AdmissionRejected);
                    }
                    return false;
                }

                outcomes.Remove(latestKey);
            }

            outcomes.Add(
                key,
                new RovaCenterAdmissionOutcome(
                    accepted: false,
                    acceptedKey: default,
                    rejectionReason: RovaRetireReason.AdmissionRejected));
            latestKeysByOwner[key.Owner] = key;
            existingOutcome = default;
            return true;
        }

        internal bool MarkAccepted(
            RovaCenterAdmissionKey key,
            RovaCenterKey acceptedKey)
        {
            if (!acceptedKey.IsCanonical || !outcomes.ContainsKey(key))
                return false;

            outcomes[key] = new RovaCenterAdmissionOutcome(
                accepted: true,
                acceptedKey: acceptedKey,
                rejectionReason: RovaRetireReason.AdmissionRejected);
            return true;
        }

        internal bool MarkRejected(
            RovaCenterAdmissionKey key,
            RovaRetireReason rejectionReason)
        {
            if (!outcomes.TryGetValue(
                    key,
                    out RovaCenterAdmissionOutcome existing)
                || existing.Accepted
                || (rejectionReason != RovaRetireReason.AdmissionRejected
                    && rejectionReason
                        != RovaRetireReason.AdmissionIdentityUnavailable))
            {
                return false;
            }

            outcomes[key] = new RovaCenterAdmissionOutcome(
                accepted: false,
                acceptedKey: default,
                rejectionReason);
            return true;
        }

        internal bool TryGet(
            RovaCenterAdmissionKey key,
            out RovaCenterAdmissionOutcome outcome)
        {
            if (outcomes.TryGetValue(key, out outcome))
                return true;

            if (latestKeysByOwner.TryGetValue(
                    key.Owner,
                    out RovaCenterAdmissionKey latestKey)
                && key.Nonce < latestKey.Nonce)
            {
                outcome = new RovaCenterAdmissionOutcome(
                    accepted: false,
                    acceptedKey: default,
                    rejectionReason:
                        RovaRetireReason.AdmissionRejected);
                return true;
            }

            return false;
        }

        internal void Clear()
        {
            outcomes.Clear();
            latestKeysByOwner.Clear();
        }

        internal void ResetOwner(int owner)
        {
            if (latestKeysByOwner.TryGetValue(
                owner,
                out RovaCenterAdmissionKey latestKey))
            {
                outcomes.Remove(latestKey);
                latestKeysByOwner.Remove(owner);
            }
        }
    }

    internal readonly struct RovaBeamAdmissionKey
        : IEquatable<RovaBeamAdmissionKey>
    {
        internal RovaBeamAdmissionKey(
            RovaCenterKey center,
            int shotSequence,
            ulong nonce)
        {
            Center = center;
            ShotSequence = shotSequence;
            Nonce = nonce;
        }

        internal RovaCenterKey Center { get; }
        internal int ShotSequence { get; }
        internal ulong Nonce { get; }
        internal bool IsValid => Center.IsCanonical
            && ShotSequence > 0
            && Nonce != 0;

        public bool Equals(RovaBeamAdmissionKey other)
        {
            return Center.Equals(other.Center)
                && ShotSequence == other.ShotSequence
                && Nonce == other.Nonce;
        }

        public override bool Equals(object obj)
        {
            return obj is RovaBeamAdmissionKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Center, ShotSequence, Nonce);
        }
    }

    internal readonly struct RovaBeamAdmissionOutcome
    {
        internal RovaBeamAdmissionOutcome(
            bool accepted,
            RovaBeamKey acceptedKey,
            RovaRetireReason rejectionReason)
        {
            Accepted = accepted;
            AcceptedKey = acceptedKey;
            RejectionReason = rejectionReason;
        }

        internal bool Accepted { get; }
        internal RovaBeamKey AcceptedKey { get; }
        internal RovaRetireReason RejectionReason { get; }
    }

    /// <summary>
    /// Keeps the latest physical beam admission attempt terminal per connected
    /// owner. Monotonic nonces reject all older attempts with bounded memory.
    /// </summary>
    internal sealed class RovaBeamAdmissionReplayGuard
    {
        private readonly System.Collections.Generic.Dictionary<
            RovaBeamAdmissionKey,
            RovaBeamAdmissionOutcome> outcomes =
            new System.Collections.Generic.Dictionary<
                RovaBeamAdmissionKey,
                RovaBeamAdmissionOutcome>();
        private readonly System.Collections.Generic.Dictionary<
            int,
            RovaBeamAdmissionKey> latestKeysByOwner =
            new System.Collections.Generic.Dictionary<
                int,
                RovaBeamAdmissionKey>();

        internal bool TryBegin(
            RovaBeamAdmissionKey key,
            out RovaBeamAdmissionOutcome existingOutcome)
        {
            if (!key.IsValid)
            {
                existingOutcome = default;
                return false;
            }

            int owner = key.Center.Owner;
            if (latestKeysByOwner.TryGetValue(
                owner,
                out RovaBeamAdmissionKey latestKey))
            {
                if (key.Nonce < latestKey.Nonce)
                {
                    existingOutcome = new RovaBeamAdmissionOutcome(
                        accepted: false,
                        acceptedKey: default,
                        rejectionReason:
                            RovaRetireReason.AdmissionRejected);
                    return false;
                }

                if (key.Nonce == latestKey.Nonce)
                {
                    if (!outcomes.TryGetValue(key, out existingOutcome))
                    {
                        existingOutcome = new RovaBeamAdmissionOutcome(
                            accepted: false,
                            acceptedKey: default,
                            rejectionReason:
                                RovaRetireReason.AdmissionRejected);
                    }
                    return false;
                }

                outcomes.Remove(latestKey);
            }

            outcomes.Add(
                key,
                new RovaBeamAdmissionOutcome(
                    accepted: false,
                    acceptedKey: default,
                    rejectionReason: RovaRetireReason.AdmissionRejected));
            latestKeysByOwner[owner] = key;
            existingOutcome = default;
            return true;
        }

        internal bool MarkAccepted(
            RovaBeamAdmissionKey key,
            RovaBeamKey acceptedKey)
        {
            if (!acceptedKey.IsCanonical || !outcomes.ContainsKey(key))
                return false;

            outcomes[key] = new RovaBeamAdmissionOutcome(
                accepted: true,
                acceptedKey: acceptedKey,
                rejectionReason: RovaRetireReason.AdmissionRejected);
            return true;
        }

        internal bool MarkRejected(
            RovaBeamAdmissionKey key,
            RovaRetireReason rejectionReason)
        {
            if (!outcomes.TryGetValue(
                    key,
                    out RovaBeamAdmissionOutcome existing)
                || existing.Accepted
                || (rejectionReason != RovaRetireReason.AdmissionRejected
                    && rejectionReason
                        != RovaRetireReason.AdmissionIdentityUnavailable))
            {
                return false;
            }

            outcomes[key] = new RovaBeamAdmissionOutcome(
                accepted: false,
                acceptedKey: default,
                rejectionReason);
            return true;
        }

        internal void Clear()
        {
            outcomes.Clear();
            latestKeysByOwner.Clear();
        }

        internal void ResetOwner(int owner)
        {
            if (latestKeysByOwner.TryGetValue(
                owner,
                out RovaBeamAdmissionKey latestKey))
            {
                outcomes.Remove(latestKey);
                latestKeysByOwner.Remove(owner);
            }
        }
    }

    /// <summary>
    /// Tracks the newest authoritative graph revision observed for each owner.
    /// Equal revisions are idempotent; lower revisions are stale and ignored.
    /// </summary>
    internal sealed class RovaLifecycleRevisionTracker
    {
        private readonly ulong[] revisions;
        private readonly bool[] hasRevision;

        internal RovaLifecycleRevisionTracker(int maximumOwners)
        {
            if (maximumOwners <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumOwners));

            revisions = new ulong[maximumOwners];
            hasRevision = new bool[maximumOwners];
        }

        internal bool TryObserve(int owner, ulong revision)
        {
            if (owner < 0 || owner >= revisions.Length)
                return false;

            if (hasRevision[owner] && revision < revisions[owner])
                return false;

            hasRevision[owner] = true;
            if (revision > revisions[owner])
                revisions[owner] = revision;
            return true;
        }

        internal bool HasObserved(int owner)
        {
            return owner >= 0
                && owner < hasRevision.Length
                && hasRevision[owner];
        }

        internal ulong GetRevision(int owner)
        {
            return owner >= 0 && owner < revisions.Length
                ? revisions[owner]
                : 0;
        }

        internal void Clear()
        {
            Array.Clear(revisions, 0, revisions.Length);
            Array.Clear(hasRevision, 0, hasRevision.Length);
        }
    }

    internal readonly struct RovaManifestRoute
    {
        internal RovaManifestRoute(int requestedOwner, int recipient)
        {
            RequestedOwner = requestedOwner;
            Recipient = recipient;
        }

        internal int RequestedOwner { get; }
        internal int Recipient { get; }
    }

    internal static class RovaLifecyclePacketPolicy
    {
        internal static bool IsOwnerRequestAuthorized(
            int claimedOwner,
            int sender,
            int maxPlayers)
        {
            return maxPlayers > 0
                && claimedOwner >= 0
                && claimedOwner < maxPlayers
                && sender >= 0
                && sender < maxPlayers
                && claimedOwner == sender;
        }

        internal static bool TryCreateManifestRoute(
            int requestedOwner,
            int sender,
            int maxPlayers,
            out RovaManifestRoute route)
        {
            route = default;
            if (maxPlayers <= 0
                || requestedOwner < 0
                || requestedOwner >= maxPlayers
                || sender < 0
                || sender >= maxPlayers)
            {
                return false;
            }

            route = new RovaManifestRoute(requestedOwner, sender);
            return true;
        }
    }

    /// <summary>
    /// The fixed binary contract for Rova lifecycle packets. Keeping parsing
    /// here makes malformed and truncated packets fail closed before they can
    /// mutate projectile state.
    /// </summary>
    internal static class RovaLifecyclePacketCodec
    {
        internal static void WriteCenterAdmission(
            BinaryWriter writer,
            RovaCenterAdmission message)
        {
            writer.Write((byte)RovaLifecycleMessageKind.CenterAdmissionRequest);
            writer.Write((byte)message.Owner);
            writer.Write(message.AdmissionNonce);
            writer.Write(message.CenterIdentity);
            writer.Write(message.SariaIdentity);
            writer.Write(message.PositionX);
            writer.Write(message.PositionY);
            writer.Write(message.PersistenceUpgrade);
            writer.Write(message.DamageScale);
        }

        internal static bool TryReadCenterAdmission(
            BinaryReader reader,
            out RovaCenterAdmission message)
        {
            message = default;
            try
            {
                message = new RovaCenterAdmission(
                    reader.ReadByte(),
                    reader.ReadUInt64(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadBoolean(),
                    reader.ReadInt32());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteBeamAdmission(
            BinaryWriter writer,
            RovaBeamAdmission message)
        {
            writer.Write((byte)RovaLifecycleMessageKind.BeamAdmissionRequest);
            WriteBeamKey(writer, message.Key);
            writer.Write(message.AdmissionNonce);
        }

        internal static bool TryReadBeamAdmission(
            BinaryReader reader,
            out RovaBeamAdmission message)
        {
            message = default;
            if (!TryReadBeamKey(reader, out RovaBeamKey key))
                return false;

            try
            {
                message = new RovaBeamAdmission(
                    key,
                    reader.ReadUInt64());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteCenterUnsummon(
            BinaryWriter writer,
            RovaCenterKey key)
        {
            writer.Write((byte)RovaLifecycleMessageKind.CenterUnsummonRequest);
            WriteCenterKey(writer, key);
        }

        internal static void WriteCenterRetirement(
            BinaryWriter writer,
            RovaCenterRetirement message)
        {
            writer.Write((byte)RovaLifecycleMessageKind.RetireCenter);
            writer.Write(message.LifecycleRevision);
            WriteCenterKey(writer, message.Key);
            writer.Write(message.AdmissionNonce);
            writer.Write((byte)message.Reason);
            writer.Write(message.SpawnEruption);
        }

        internal static bool TryReadCenterRetirement(
            BinaryReader reader,
            out RovaCenterRetirement message)
        {
            message = default;
            try
            {
                ulong lifecycleRevision = reader.ReadUInt64();
                if (!TryReadCenterKey(reader, out RovaCenterKey key))
                    return false;

                ulong admissionNonce = reader.ReadUInt64();
                message = new RovaCenterRetirement(
                    key,
                    (RovaRetireReason)reader.ReadByte(),
                    reader.ReadBoolean(),
                    lifecycleRevision,
                    admissionNonce);
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteBeamRetirement(
            BinaryWriter writer,
            RovaBeamRetirement message)
        {
            writer.Write((byte)RovaLifecycleMessageKind.RetireBeam);
            writer.Write(message.LifecycleRevision);
            WriteBeamKey(writer, message.Key);
            writer.Write(message.AdmissionNonce);
            writer.Write((byte)message.Reason);
        }

        internal static bool TryReadBeamRetirement(
            BinaryReader reader,
            out RovaBeamRetirement message)
        {
            message = default;
            try
            {
                ulong lifecycleRevision = reader.ReadUInt64();
                if (!TryReadBeamKey(reader, out RovaBeamKey key))
                    return false;

                ulong admissionNonce = reader.ReadUInt64();
                message = new RovaBeamRetirement(
                    key,
                    (RovaRetireReason)reader.ReadByte(),
                    lifecycleRevision,
                    admissionNonce);
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteManifestRequest(BinaryWriter writer, int owner)
        {
            writer.Write((byte)RovaLifecycleMessageKind.ManifestRequest);
            writer.Write((byte)owner);
        }

        internal static bool TryReadManifestRequest(
            BinaryReader reader,
            out int owner)
        {
            owner = -1;
            try
            {
                owner = reader.ReadByte();
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteManifest(BinaryWriter writer, RovaManifest message)
        {
            writer.Write((byte)RovaLifecycleMessageKind.Manifest);
            writer.Write((byte)message.Owner);
            writer.Write(message.LifecycleRevision);
            writer.Write(message.CenterPresent);
            writer.Write(message.CenterIdentity);
            writer.Write(message.CenterEpoch);
            writer.Write(message.ShotSequence);
            writer.Write(message.ActiveBeamIdentity);
            writer.Write(message.BeamPresent);
        }

        internal static bool TryReadManifest(
            BinaryReader reader,
            out RovaManifest message)
        {
            message = default;
            try
            {
                message = new RovaManifest(
                    reader.ReadByte(),
                    reader.ReadUInt64(),
                    reader.ReadBoolean(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadBoolean());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteCenterKey(BinaryWriter writer, RovaCenterKey key)
        {
            writer.Write((byte)key.Owner);
            writer.Write(key.Identity);
            writer.Write(key.Epoch);
        }

        internal static bool TryReadCenterKey(
            BinaryReader reader,
            out RovaCenterKey key)
        {
            key = default;
            try
            {
                key = new RovaCenterKey(
                    reader.ReadByte(),
                    reader.ReadInt32(),
                    reader.ReadInt32());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal static void WriteBeamKey(BinaryWriter writer, RovaBeamKey key)
        {
            WriteCenterKey(writer, key.Center);
            writer.Write(key.ShotSequence);
            writer.Write(key.BeamIdentity);
        }

        internal static bool TryReadBeamKey(
            BinaryReader reader,
            out RovaBeamKey key)
        {
            key = default;
            if (!TryReadCenterKey(reader, out RovaCenterKey center))
                return false;

            try
            {
                key = new RovaBeamKey(
                    center,
                    reader.ReadInt32(),
                    reader.ReadInt32());
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }
}
