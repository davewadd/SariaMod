using System;
using System.Collections.Generic;
using System.IO;
using SariaMod.Netcode;

namespace SariaMod.Tests
{
internal static class RovaIdentityReconciliationTests
{
private const int SimulatedMaximumProjectiles = 1000;
private static int passed;

private static void Assert(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException($"FAILED: {name}");

    passed++;
    Console.WriteLine($"PASS: {name}");
}

private static bool RefersToSameBeamShot(
    RovaBeamKey requested,
    RovaBeamKey accepted)
{
    return requested.Center.Equals(accepted.Center)
        && requested.ShotSequence == accepted.ShotSequence;
}

private static int ChooseNextVanillaOwnerIdentity(
    bool[] activePhysicalSlots)
{
    for (int identity = 0;
        identity < activePhysicalSlots.Length;
        identity++)
    {
        if (!activePhysicalSlots[identity])
            return identity;
    }

    return -1;
}

private static int ReserveNextProvisionalIdentity(
    bool[] activePhysicalSlots)
{
    int identity = ChooseNextVanillaOwnerIdentity(activePhysicalSlots);
    if (identity >= 0)
        activePhysicalSlots[identity] = true;

    return identity;
}

private static int FindFreeRetryIdentity(
    bool[] activePhysicalSlots,
    HashSet<int> rejectedIdentities)
{
    for (int identity = 0;
        identity < activePhysicalSlots.Length;
        identity++)
    {
        if (!activePhysicalSlots[identity]
            && !rejectedIdentities.Contains(identity))
        {
            return identity;
        }
    }

    return -1;
}

private static int ReserveRetryIdentity(
    bool[] activePhysicalSlots,
    HashSet<int> rejectedIdentities,
    out bool resetRejectedPass)
{
    resetRejectedPass = false;
    int identity = FindFreeRetryIdentity(
        activePhysicalSlots,
        rejectedIdentities);
    if (identity < 0 && rejectedIdentities.Count > 0)
    {
        rejectedIdentities.Clear();
        resetRejectedPass = true;
        identity = FindFreeRetryIdentity(
            activePhysicalSlots,
            rejectedIdentities);
    }

    if (identity >= 0)
        activePhysicalSlots[identity] = true;

    return identity;
}

private static int ReplaceSlotRejectedAttempt(
    bool[] activePhysicalSlots,
    HashSet<int> rejectedIdentities,
    int rejectedIdentity,
    out bool resetRejectedPass)
{
    rejectedIdentities.Add(rejectedIdentity);
    int replacementIdentity = ReserveRetryIdentity(
        activePhysicalSlots,
        rejectedIdentities,
        out resetRejectedPass);
    if (replacementIdentity >= 0)
        activePhysicalSlots[rejectedIdentity] = false;

    return replacementIdentity;
}

private static int PaceAndReplaceSlotRejectedAttempt(
    bool[] activePhysicalSlots,
    HashSet<int> rejectedIdentities,
    int rejectedIdentity,
    ulong currentTick,
    ref ulong nextRetryTick,
    out bool attemptedRetry,
    out bool resetRejectedPass)
{
    rejectedIdentities.Add(rejectedIdentity);
    if (currentTick < nextRetryTick)
    {
        attemptedRetry = false;
        resetRejectedPass = false;
        return -1;
    }

    nextRetryTick = currentTick + 30;
    attemptedRetry = true;
    return ReplaceSlotRejectedAttempt(
        activePhysicalSlots,
        rejectedIdentities,
        rejectedIdentity,
        out resetRejectedPass);
}

private static bool IsSafeNetworkedProjectileIdentity(int identity)
{
    return identity >= 0
        && identity < SimulatedMaximumProjectiles;
}

private static bool CenterAdmissionResponseTargets(
    RovaCenterRetirement response,
    RovaCenterKey provisionalKey,
    ulong admissionNonce)
{
    return response.Key.Owner == provisionalKey.Owner
        && response.Key.Identity == provisionalKey.Identity
        && response.Key.Epoch == provisionalKey.Epoch
        && response.Key.Epoch == 0
        && response.AdmissionNonce == admissionNonce;
}

private static bool BeamAdmissionResponseTargets(
    RovaBeamRetirement response,
    RovaBeamKey provisionalKey,
    ulong admissionNonce,
    bool serverAccepted)
{
    return !serverAccepted
        && response.Key.Equals(provisionalKey)
        && response.AdmissionNonce == admissionNonce;
}

private static RovaManifest RoundTripManifest(RovaManifest message)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaLifecyclePacketCodec.WriteManifest(writer, message);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte()
            == RovaLifecycleMessageKind.Manifest,
        "canonical manifest subtype round-trips");
    Assert(
        RovaLifecyclePacketCodec.TryReadManifest(
            reader,
            out RovaManifest decoded),
        "canonical manifest parses");
    Assert(
        stream.Position == stream.Length,
        "canonical manifest consumes exactly its payload");
    return decoded;
}

private static RovaBeamAdmission RoundTripBeamAdmission(
    RovaBeamAdmission message)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaLifecyclePacketCodec.WriteBeamAdmission(writer, message);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte()
            == RovaLifecycleMessageKind.BeamAdmissionRequest,
        "canonical-center beam admission subtype round-trips");
    Assert(
        RovaLifecyclePacketCodec.TryReadBeamAdmission(
            reader,
            out RovaBeamAdmission decoded),
        "canonical-center beam admission parses");
    Assert(
        stream.Position == stream.Length,
        "canonical-center beam admission consumes exactly its payload");
    return decoded;
}

private static RovaCenterKey RoundTripCenterUnsummon(RovaCenterKey key)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaLifecyclePacketCodec.WriteCenterUnsummon(writer, key);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte()
            == RovaLifecycleMessageKind.CenterUnsummonRequest,
        "canonical center unsummon subtype round-trips");
    Assert(
        RovaLifecyclePacketCodec.TryReadCenterKey(
            reader,
            out RovaCenterKey decoded),
        "canonical center unsummon parses");
    Assert(
        stream.Position == stream.Length,
        "canonical center unsummon consumes exactly its payload");
    return decoded;
}

private static RovaCenterRetirement RoundTripCenterRetirement(
    RovaCenterRetirement message)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaLifecyclePacketCodec.WriteCenterRetirement(writer, message);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte()
            == RovaLifecycleMessageKind.RetireCenter,
        "canonical center retirement subtype round-trips");
    Assert(
        RovaLifecyclePacketCodec.TryReadCenterRetirement(
            reader,
            out RovaCenterRetirement decoded),
        "canonical center retirement parses");
    Assert(
        stream.Position == stream.Length,
        "canonical center retirement consumes exactly its payload");
    return decoded;
}

private static RovaBeamRetirement RoundTripBeamRetirement(
    RovaBeamRetirement message)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaLifecyclePacketCodec.WriteBeamRetirement(writer, message);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte()
            == RovaLifecycleMessageKind.RetireBeam,
        "canonical beam retirement subtype round-trips");
    Assert(
        RovaLifecyclePacketCodec.TryReadBeamRetirement(
            reader,
            out RovaBeamRetirement decoded),
        "canonical beam retirement parses");
    Assert(
        stream.Position == stream.Length,
        "canonical beam retirement consumes exactly its payload");
    return decoded;
}

internal static int Run()
{
    passed = 0;

    const int owner = 0;
    const int otherOwner = 1;
    const int provisionalCenterIdentity = 42;
    const int provisionalBeamIdentity = 90;
    const ulong firstNonce = 0xA100000000000001UL;
    const ulong secondNonce = 0xA100000000000002UL;
    const ulong rejectedNonce = 0xA100000000000003UL;
    const ulong firstBeamNonce = 0xB100000000000001UL;
    const ulong secondBeamNonce = 0xB100000000000002UL;
    const ulong rejectedBeamNonce = 0xB100000000000003UL;

    const int canonicalCenterIdentity = provisionalCenterIdentity;
    const int canonicalBeamIdentity = provisionalBeamIdentity;
    const int unsafeDistinctCenterIdentity = 731;
    RovaCenterKey canonicalCenter =
        new RovaCenterKey(owner, canonicalCenterIdentity, 7);
    RovaBeamKey requestedBeam = new RovaBeamKey(
        canonicalCenter,
        1,
        provisionalBeamIdentity);
    RovaBeamKey canonicalBeam = new RovaBeamKey(
        canonicalCenter,
        1,
        canonicalBeamIdentity);

    Assert(
        canonicalCenterIdentity == provisionalCenterIdentity
            && IsSafeNetworkedProjectileIdentity(
                canonicalCenterIdentity),
        "server center retains the bounded owner provisional identity");
    Assert(
        canonicalBeamIdentity == provisionalBeamIdentity
            && IsSafeNetworkedProjectileIdentity(
                canonicalBeamIdentity),
        "server beam retains the bounded owner provisional identity");
    Assert(
        IsSafeNetworkedProjectileIdentity(
            SimulatedMaximumProjectiles - 1),
        "highest normal projectile identity remains network-safe");
    Assert(
        !IsSafeNetworkedProjectileIdentity(
            SimulatedMaximumProjectiles),
        "sentinel projectile identity is rejected for canonical networking");
    Assert(
        !IsSafeNetworkedProjectileIdentity(
            SimulatedMaximumProjectiles + 1),
        "identity above the engine table fails closed");
    Assert(
        canonicalCenter.IsCanonical,
        "retained server center identity is canonical");
    Assert(
        canonicalBeam.IsCanonical,
        "retained server beam identity is canonical");
    Assert(
        requestedBeam.Equals(canonicalBeam),
        "accepted beam keeps the provisional transport identity");
    Assert(
        RefersToSameBeamShot(requestedBeam, canonicalBeam),
        "beam retry correlates by center generation and shot, not identity");

    bool[] retainedOwnerSlots =
        new bool[SimulatedMaximumProjectiles];
    retainedOwnerSlots[provisionalCenterIdentity] = true;
    Assert(
        ChooseNextVanillaOwnerIdentity(retainedOwnerSlots)
            != provisionalCenterIdentity,
        "retained provisional slot reserves the accepted center identity");

    bool[] centerRetrySlots =
        new bool[SimulatedMaximumProjectiles];
    for (int i = 0; i <= provisionalCenterIdentity; i++)
        centerRetrySlots[i] = true;
    int replacementCenterIdentity =
        ReserveNextProvisionalIdentity(centerRetrySlots);
    Assert(
        replacementCenterIdentity == provisionalCenterIdentity + 1
            && centerRetrySlots[provisionalCenterIdentity]
            && centerRetrySlots[replacementCenterIdentity],
        "center retry reserves a new exact physical identity before releasing the rejected one");
    RovaCenterAdmission replacementCenterAdmission =
        new RovaCenterAdmission(
            owner,
            secondNonce,
            replacementCenterIdentity,
            13,
            10f,
            20f,
            false,
            1);
    Assert(
        replacementCenterAdmission.CenterIdentity
            == replacementCenterIdentity
            && replacementCenterAdmission.AdmissionNonce == secondNonce,
        "center retry requests the exact newly retained slot with a fresh nonce");

    bool[] beamRetrySlots =
        new bool[SimulatedMaximumProjectiles];
    for (int i = 0; i <= provisionalBeamIdentity; i++)
        beamRetrySlots[i] = true;
    int replacementBeamIdentity =
        ReserveNextProvisionalIdentity(beamRetrySlots);
    RovaBeamAdmission replacementBeamAdmission =
        new RovaBeamAdmission(
            new RovaBeamKey(
                canonicalCenter,
                requestedBeam.ShotSequence,
                replacementBeamIdentity),
            secondBeamNonce);
    Assert(
        replacementBeamIdentity == provisionalBeamIdentity + 1
            && beamRetrySlots[provisionalBeamIdentity]
            && beamRetrySlots[replacementBeamIdentity]
            && replacementBeamAdmission.Key.BeamIdentity
                == replacementBeamIdentity
            && replacementBeamAdmission.AdmissionNonce
                == secondBeamNonce,
        "beam retry retains and requests its new exact physical slot");

    bool[] divergentOwnerSlots =
        new bool[SimulatedMaximumProjectiles];
    Array.Fill(divergentOwnerSlots, true);
    divergentOwnerSlots[unsafeDistinctCenterIdentity] = false;
    Assert(
        ChooseNextVanillaOwnerIdentity(divergentOwnerSlots)
            == unsafeDistinctCenterIdentity,
        "distinct server identity remains reusable on the owner peer");
    divergentOwnerSlots[unsafeDistinctCenterIdentity] = true;
    Assert(
        ChooseNextVanillaOwnerIdentity(divergentOwnerSlots) == -1,
        "physically retained identities fail closed when slots are exhausted");
    Assert(
        divergentOwnerSlots[provisionalCenterIdentity]
            && ReserveNextProvisionalIdentity(divergentOwnerSlots) == -1,
        "failed replacement allocation leaves the rejected provisional slot retained");

    bool[] consecutiveConflictSlots = new bool[3];
    consecutiveConflictSlots[0] = true;
    HashSet<int> consecutiveRejectedIdentities = new HashSet<int>();
    int afterFirstConflict = ReplaceSlotRejectedAttempt(
        consecutiveConflictSlots,
        consecutiveRejectedIdentities,
        0,
        out bool resetAfterFirstConflict);
    int afterSecondConflict = ReplaceSlotRejectedAttempt(
        consecutiveConflictSlots,
        consecutiveRejectedIdentities,
        afterFirstConflict,
        out bool resetAfterSecondConflict);
    Assert(
        afterFirstConflict == 1
            && afterSecondConflict == 2
            && !resetAfterFirstConflict
            && !resetAfterSecondConflict,
        "consecutive slot conflicts advance through a third client slot instead of alternating");
    Assert(
        consecutiveRejectedIdentities.SetEquals(new[] { 0, 1 })
            && !consecutiveConflictSlots[0]
            && !consecutiveConflictSlots[1]
            && consecutiveConflictSlots[2],
        "rejected-ID history survives successful retries for the entire candidate pass");

    int afterExhaustedPass = ReplaceSlotRejectedAttempt(
        consecutiveConflictSlots,
        consecutiveRejectedIdentities,
        afterSecondConflict,
        out bool resetAfterExhaustedPass);
    Assert(
        resetAfterExhaustedPass
            && afterExhaustedPass == 0
            && consecutiveRejectedIdentities.Count == 0,
        "rejected-ID history resets only after every candidate slot is exhausted");

    bool[] availableUnrejectedSlot = new bool[] { false, false, false };
    HashSet<int> partialRejectedPass = new HashSet<int> { 0, 1 };
    int remainingCandidate = ReserveRetryIdentity(
        availableUnrejectedSlot,
        partialRejectedPass,
        out bool resetPartialPass);
    Assert(
        remainingCandidate == 2
            && !resetPartialPass
            && partialRejectedPass.SetEquals(new[] { 0, 1 }),
        "a partial rejected-ID pass cannot reset while an untried free slot remains");

    bool[] allLocalSlotsOccupied = new bool[] { true, true, true };
    bool[] occupiedSnapshot =
        (bool[])allLocalSlotsOccupied.Clone();
    HashSet<int> noRejectedIdentities = new HashSet<int>();
    int noSlotWithoutHistory = ReserveRetryIdentity(
        allLocalSlotsOccupied,
        noRejectedIdentities,
        out bool resetWithoutHistory);
    Assert(
        noSlotWithoutHistory == -1
            && !resetWithoutHistory
            && allLocalSlotsOccupied[0] == occupiedSnapshot[0]
            && allLocalSlotsOccupied[1] == occupiedSnapshot[1]
            && allLocalSlotsOccupied[2] == occupiedSnapshot[2],
        "zero free local slots fails without evicting an existing projectile");

    HashSet<int> exhaustedRejectedPass = new HashSet<int> { 0, 1, 2 };
    int noSlotAfterReset = ReserveRetryIdentity(
        allLocalSlotsOccupied,
        exhaustedRejectedPass,
        out bool resetFullOccupiedPass);
    Assert(
        noSlotAfterReset == -1
            && resetFullOccupiedPass
            && allLocalSlotsOccupied[0]
            && allLocalSlotsOccupied[1]
            && allLocalSlotsOccupied[2],
        "an exhausted rejected-ID pass may reset but still cannot use FindOldest-style eviction");

    HashSet<int> centerRejectedIdentities = new HashSet<int> { 0 };
    HashSet<int> beamRejectedIdentities = new HashSet<int>();
    Assert(
        centerRejectedIdentities.Contains(0)
            && !beamRejectedIdentities.Contains(0),
        "center and beam retry searches keep independent rejected-ID sets");

    bool[] pacedRetrySlots = new bool[] { true, false };
    HashSet<int> pacedRejectedIdentities = new HashSet<int>();
    ulong nextRetryTick = 0;
    int firstPacedReplacement = PaceAndReplaceSlotRejectedAttempt(
        pacedRetrySlots,
        pacedRejectedIdentities,
        0,
        100,
        ref nextRetryTick,
        out bool attemptedAt100,
        out bool resetAt100);
    Assert(
        attemptedAt100
            && !resetAt100
            && firstPacedReplacement == 1
            && nextRetryTick == 130,
        "first slot-conflict retry runs immediately and starts a 30-tick wait");

    int earlyFullPassRetry = PaceAndReplaceSlotRejectedAttempt(
        pacedRetrySlots,
        pacedRejectedIdentities,
        firstPacedReplacement,
        129,
        ref nextRetryTick,
        out bool attemptedAt129,
        out bool resetAt129);
    Assert(
        earlyFullPassRetry == -1
            && !attemptedAt129
            && !resetAt129
            && pacedRetrySlots[firstPacedReplacement]
            && pacedRejectedIdentities.SetEquals(new[] { 0, 1 }),
        "full-pass exhaustion retains the current attempt until 30 ticks elapse");

    int boundaryFullPassRetry = PaceAndReplaceSlotRejectedAttempt(
        pacedRetrySlots,
        pacedRejectedIdentities,
        firstPacedReplacement,
        130,
        ref nextRetryTick,
        out bool attemptedAt130,
        out bool resetAt130);
    Assert(
        attemptedAt130
            && resetAt130
            && boundaryFullPassRetry == 0
            && nextRetryTick == 160
            && pacedRetrySlots[0]
            && !pacedRetrySlots[1],
        "full candidate pass resets exactly at the 30-tick retry boundary");

    int repeatedEarlyRetry = PaceAndReplaceSlotRejectedAttempt(
        pacedRetrySlots,
        pacedRejectedIdentities,
        boundaryFullPassRetry,
        159,
        ref nextRetryTick,
        out bool attemptedAt159,
        out bool resetAt159);
    Assert(
        repeatedEarlyRetry == -1
            && !attemptedAt159
            && !resetAt159
            && pacedRetrySlots[boundaryFullPassRetry],
        "repeated slot-conflict replies cannot spin retries before the next 30-tick boundary");

    RovaBeamAdmission decodedBeamAdmission =
        RoundTripBeamAdmission(new RovaBeamAdmission(
            requestedBeam,
            firstBeamNonce));
    Assert(
        decodedBeamAdmission.Key.Equals(requestedBeam)
            && decodedBeamAdmission.AdmissionNonce == firstBeamNonce,
        "beam admission preserves canonical center and provisional beam identities");
    RovaCenterKey decodedUnsummon =
        RoundTripCenterUnsummon(canonicalCenter);
    Assert(
        decodedUnsummon.Equals(canonicalCenter),
        "center unsummon preserves its canonical identity");

    RovaCenterAdmissionReplayGuard guard =
        new RovaCenterAdmissionReplayGuard();
    RovaCenterAdmissionKey firstKey =
        new RovaCenterAdmissionKey(owner, firstNonce);
    Assert(
        guard.TryBegin(firstKey, out RovaCenterAdmissionOutcome _),
        "new provisional center admission begins by owner and nonce");
    Assert(
        guard.MarkAccepted(firstKey, canonicalCenter),
        "center admission maps the retained identity to a canonical generation");
    Assert(
        !guard.TryBegin(firstKey, out RovaCenterAdmissionOutcome replay)
            && replay.Accepted
            && replay.AcceptedKey.Equals(canonicalCenter)
            && replay.AcceptedKey.Identity == provisionalCenterIdentity,
        "delayed center retry resolves to its server-assigned identity");

    RovaCenterAdmission conflictingRetry = new RovaCenterAdmission(
        owner,
        firstNonce,
        provisionalCenterIdentity + 1,
        13,
        10f,
        20f,
        false,
        1);
    RovaCenterAdmissionKey conflictingRetryKey =
        new RovaCenterAdmissionKey(
            conflictingRetry.Owner,
            conflictingRetry.AdmissionNonce);
    Assert(
        conflictingRetryKey.Equals(firstKey)
            && guard.TryGet(
                conflictingRetryKey,
                out RovaCenterAdmissionOutcome unchangedOutcome)
            && unchangedOutcome.AcceptedKey.Equals(canonicalCenter),
        "changed provisional identity cannot rewrite a terminal nonce mapping");

    RovaCenterKey secondCanonicalCenter = new RovaCenterKey(
        owner,
        canonicalCenterIdentity,
        8);
    RovaCenterAdmissionKey secondKey =
        new RovaCenterAdmissionKey(owner, secondNonce);
    Assert(
        guard.TryBegin(secondKey, out RovaCenterAdmissionOutcome _)
            && guard.MarkAccepted(secondKey, secondCanonicalCenter),
        "higher center nonce advances and may reuse a provisional identity");
    Assert(
        guard.TryGet(firstKey, out RovaCenterAdmissionOutcome oldOutcome)
            && !oldOutcome.Accepted
            && oldOutcome.RejectionReason
                == RovaRetireReason.AdmissionRejected
            && guard.TryGet(secondKey, out RovaCenterAdmissionOutcome newOutcome)
            && newOutcome.Accepted
            && newOutcome.AcceptedKey.Equals(secondCanonicalCenter),
        "higher center nonce evicts the old outcome and preserves only the latest");
    Assert(
        !guard.TryBegin(
            secondKey,
            out RovaCenterAdmissionOutcome secondReplay)
            && secondReplay.Accepted
            && secondReplay.AcceptedKey.Equals(secondCanonicalCenter)
            && !guard.TryBegin(
                firstKey,
                out RovaCenterAdmissionOutcome staleFirstReplay)
            && !staleFirstReplay.Accepted
            && staleFirstReplay.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "equal center nonce replays exactly while a lower nonce is terminal stale");
    Assert(
        !guard.MarkAccepted(firstKey, secondCanonicalCenter)
            && !guard.MarkRejected(
                firstKey,
                RovaRetireReason.AdmissionIdentityUnavailable),
        "evicted lower center nonce cannot mutate bounded replay state");

    RovaCenterAdmissionKey otherOwnerKey =
        new RovaCenterAdmissionKey(otherOwner, firstNonce);
    RovaCenterKey otherOwnerCanonical = new RovaCenterKey(
        otherOwner,
        canonicalCenterIdentity,
        1);
    Assert(
        guard.TryBegin(otherOwnerKey, out RovaCenterAdmissionOutcome _)
            && guard.MarkAccepted(otherOwnerKey, otherOwnerCanonical),
        "equal nonce and canonical identity remain owner-scoped");
    Assert(
        !otherOwnerCanonical.Equals(canonicalCenter),
        "owner remains part of a canonical center key");

    RovaCenterAdmissionKey rejectedKey =
        new RovaCenterAdmissionKey(owner, rejectedNonce);
    Assert(
        guard.TryBegin(rejectedKey, out RovaCenterAdmissionOutcome _),
        "new rejected nonce records a terminal admission attempt");
    Assert(
        guard.MarkRejected(
            rejectedKey,
            RovaRetireReason.AdmissionIdentityUnavailable),
        "center slot-unavailable result becomes terminal");
    Assert(
        !guard.TryBegin(rejectedKey, out RovaCenterAdmissionOutcome rejection)
            && !rejection.Accepted
            && rejection.RejectionReason
                == RovaRetireReason.AdmissionIdentityUnavailable,
        "center replay preserves its exact slot-unavailable reason");
    Assert(
        !guard.TryBegin(
            secondKey,
            out RovaCenterAdmissionOutcome staleAcceptedCenter)
            && !staleAcceptedCenter.Accepted
            && staleAcceptedCenter.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "accepted center outcome becomes terminal stale after a higher rejected nonce");
    RovaCenterAdmissionKey ordinaryRejectedKey =
        new RovaCenterAdmissionKey(owner, rejectedNonce + 1);
    Assert(
        guard.TryBegin(
            ordinaryRejectedKey,
            out RovaCenterAdmissionOutcome _)
            && guard.MarkRejected(
                ordinaryRejectedKey,
                RovaRetireReason.AdmissionRejected)
            && !guard.TryBegin(
                ordinaryRejectedKey,
                out RovaCenterAdmissionOutcome ordinaryRejection)
            && !ordinaryRejection.Accepted
            && ordinaryRejection.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "center replay preserves its exact ordinary rejection reason");
    RovaCenterAdmissionKey afterRejectionKey =
        new RovaCenterAdmissionKey(owner, rejectedNonce + 2);
    RovaCenterKey afterRejectionCenter = new RovaCenterKey(
        owner,
        canonicalCenterIdentity,
        9);
    Assert(
        guard.TryBegin(
            afterRejectionKey,
            out RovaCenterAdmissionOutcome _)
            && guard.MarkAccepted(
                afterRejectionKey,
                afterRejectionCenter),
        "higher center nonce advances beyond older rejected outcomes");
    Assert(
        !guard.TryBegin(
            new RovaCenterAdmissionKey(owner, 0),
            out RovaCenterAdmissionOutcome _),
        "zero nonce cannot become an admission mapping");

    RovaCenterAdmission sameNonceChangedCenterIdentity =
        new RovaCenterAdmission(
            owner,
            firstNonce,
            provisionalCenterIdentity + 1,
            13,
            10f,
            20f,
            false,
            1);
    RovaCenterAdmissionKey changedCenterIdentityKey =
        new RovaCenterAdmissionKey(
            sameNonceChangedCenterIdentity.Owner,
            sameNonceChangedCenterIdentity.AdmissionNonce);
    Assert(
        changedCenterIdentityKey.Equals(firstKey)
            && !guard.TryBegin(
                changedCenterIdentityKey,
                out RovaCenterAdmissionOutcome changedIdentityReplay)
            && !changedIdentityReplay.Accepted
            && changedIdentityReplay.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "changed provisional center ID on a lower nonce remains terminal stale");

    guard.ResetOwner(owner);
    RovaCenterAdmissionKey restartedCenterKey =
        new RovaCenterAdmissionKey(owner, 1);
    RovaCenterKey restartedCenter =
        new RovaCenterKey(owner, canonicalCenterIdentity, 10);
    Assert(
        guard.TryBegin(
            restartedCenterKey,
            out RovaCenterAdmissionOutcome _)
            && guard.MarkAccepted(restartedCenterKey, restartedCenter)
            && !guard.TryBegin(
                restartedCenterKey,
                out RovaCenterAdmissionOutcome restartedCenterReplay)
            && restartedCenterReplay.Accepted
            && restartedCenterReplay.AcceptedKey.Equals(restartedCenter),
        "ResetOwner permits center nonce restart at one with exact replay");
    Assert(
        !guard.TryBegin(
            otherOwnerKey,
            out RovaCenterAdmissionOutcome unaffectedOtherCenter)
            && unaffectedOtherCenter.Accepted
            && unaffectedOtherCenter.AcceptedKey.Equals(otherOwnerCanonical),
        "center ResetOwner leaves every other owner's replay state intact");

    RovaBeamAdmissionReplayGuard beamGuard =
        new RovaBeamAdmissionReplayGuard();
    RovaBeamAdmissionKey firstBeamKey =
        new RovaBeamAdmissionKey(
            canonicalCenter,
            requestedBeam.ShotSequence,
            firstBeamNonce);
    Assert(
        beamGuard.TryBegin(
            firstBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkAccepted(firstBeamKey, canonicalBeam),
        "new beam nonce maps its exact center and shot to the accepted beam");
    RovaBeamKey sameNonceChangedBeamIdentity = new RovaBeamKey(
        canonicalCenter,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity + 1);
    RovaBeamAdmissionKey changedBeamIdentityKey =
        new RovaBeamAdmissionKey(
            sameNonceChangedBeamIdentity.Center,
            sameNonceChangedBeamIdentity.ShotSequence,
            firstBeamNonce);
    Assert(
        changedBeamIdentityKey.Equals(firstBeamKey)
            && !beamGuard.TryBegin(
                changedBeamIdentityKey,
                out RovaBeamAdmissionOutcome changedBeamIdentityReplay)
            && changedBeamIdentityReplay.Accepted
            && changedBeamIdentityReplay.AcceptedKey.Equals(canonicalBeam),
        "changed provisional beam ID cannot replace a terminal nonce outcome");

    RovaBeamAdmissionKey slotRejectedBeamKey =
        new RovaBeamAdmissionKey(
            canonicalCenter,
            requestedBeam.ShotSequence,
            rejectedBeamNonce);
    Assert(
        beamGuard.TryBegin(
            slotRejectedBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkRejected(
                slotRejectedBeamKey,
                RovaRetireReason.AdmissionIdentityUnavailable)
            && !beamGuard.TryBegin(
                slotRejectedBeamKey,
                out RovaBeamAdmissionOutcome slotRejectedBeamReplay)
            && !slotRejectedBeamReplay.Accepted
            && slotRejectedBeamReplay.RejectionReason
                == RovaRetireReason.AdmissionIdentityUnavailable,
        "beam replay preserves its exact slot-unavailable reason");
    RovaBeamAdmissionKey ordinaryRejectedBeamKey =
        new RovaBeamAdmissionKey(
            canonicalCenter,
            requestedBeam.ShotSequence,
            rejectedBeamNonce + 1);
    Assert(
        beamGuard.TryBegin(
            ordinaryRejectedBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkRejected(
                ordinaryRejectedBeamKey,
                RovaRetireReason.AdmissionRejected)
            && !beamGuard.TryBegin(
                ordinaryRejectedBeamKey,
                out RovaBeamAdmissionOutcome ordinaryBeamRejection)
            && !ordinaryBeamRejection.Accepted
            && ordinaryBeamRejection.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "beam replay preserves its exact ordinary rejection reason");
    RovaBeamAdmissionKey ownerIsolatedBeamKey =
        new RovaBeamAdmissionKey(
            otherOwnerCanonical,
            requestedBeam.ShotSequence,
            firstBeamNonce);
    RovaBeamKey otherOwnerAcceptedBeam = new RovaBeamKey(
        otherOwnerCanonical,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity);
    Assert(
        beamGuard.TryBegin(
            ownerIsolatedBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkAccepted(
                ownerIsolatedBeamKey,
                otherOwnerAcceptedBeam),
        "equal beam nonce starts independently for another owner");

    RovaBeamAdmissionKey advancedCenterBeamKey =
        new RovaBeamAdmissionKey(
            secondCanonicalCenter,
            requestedBeam.ShotSequence,
            rejectedBeamNonce + 2);
    RovaBeamKey advancedAcceptedBeam = new RovaBeamKey(
        secondCanonicalCenter,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity);
    Assert(
        beamGuard.TryBegin(
            advancedCenterBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkAccepted(
                advancedCenterBeamKey,
                advancedAcceptedBeam),
        "higher beam nonce advances across center generations");

    RovaBeamAdmissionKey equalNonceDifferentShot =
        new RovaBeamAdmissionKey(
            secondCanonicalCenter,
            requestedBeam.ShotSequence + 1,
            advancedCenterBeamKey.Nonce);
    Assert(
        !beamGuard.TryBegin(
            advancedCenterBeamKey,
            out RovaBeamAdmissionOutcome advancedBeamReplay)
            && advancedBeamReplay.Accepted
            && advancedBeamReplay.AcceptedKey.Equals(advancedAcceptedBeam)
            && !beamGuard.TryBegin(
                equalNonceDifferentShot,
                out RovaBeamAdmissionOutcome equalNonceWrongShot)
            && !equalNonceWrongShot.Accepted
            && equalNonceWrongShot.RejectionReason
                == RovaRetireReason.AdmissionRejected,
        "latest beam retry stays exact and equal nonce cannot move to another shot");
    Assert(
        !beamGuard.TryBegin(
            ordinaryRejectedBeamKey,
            out RovaBeamAdmissionOutcome staleBeamOutcome)
            && !staleBeamOutcome.Accepted
            && staleBeamOutcome.RejectionReason
                == RovaRetireReason.AdmissionRejected
            && !beamGuard.MarkAccepted(
                ordinaryRejectedBeamKey,
                canonicalBeam)
            && !beamGuard.MarkRejected(
                ordinaryRejectedBeamKey,
                RovaRetireReason.AdmissionIdentityUnavailable),
        "higher beam nonce evicts lower outcomes and lower nonce cannot mutate state");

    beamGuard.ResetOwner(owner);
    RovaBeamAdmissionKey restartedBeamKey =
        new RovaBeamAdmissionKey(
            canonicalCenter,
            requestedBeam.ShotSequence,
            1);
    Assert(
        beamGuard.TryBegin(
            restartedBeamKey,
            out RovaBeamAdmissionOutcome _)
            && beamGuard.MarkAccepted(restartedBeamKey, canonicalBeam)
            && !beamGuard.TryBegin(
                restartedBeamKey,
                out RovaBeamAdmissionOutcome restartedBeamReplay)
            && restartedBeamReplay.Accepted
            && restartedBeamReplay.AcceptedKey.Equals(canonicalBeam),
        "ResetOwner permits beam nonce restart at one with exact replay");
    Assert(
        !beamGuard.TryBegin(
            ownerIsolatedBeamKey,
            out RovaBeamAdmissionOutcome unaffectedOtherBeam)
            && unaffectedOtherBeam.Accepted
            && unaffectedOtherBeam.AcceptedKey.Equals(
                otherOwnerAcceptedBeam),
        "beam ResetOwner leaves every other owner's replay state intact");
    Assert(
        !beamGuard.TryBegin(
            new RovaBeamAdmissionKey(
                canonicalCenter,
                requestedBeam.ShotSequence,
                0),
            out RovaBeamAdmissionOutcome _),
        "zero beam nonce cannot become an admission mapping");

    RovaBeamKey changedProvisionalRetry = new RovaBeamKey(
        canonicalCenter,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity + 1);
    Assert(
        RefersToSameBeamShot(changedProvisionalRetry, canonicalBeam),
        "changed provisional beam identity still recovers the accepted shot");
    RovaBeamKey nextShotReusingProvisional = new RovaBeamKey(
        canonicalCenter,
        requestedBeam.ShotSequence + 1,
        provisionalBeamIdentity);
    Assert(
        !RefersToSameBeamShot(nextShotReusingProvisional, canonicalBeam),
        "reused provisional beam identity cannot cross shot sequences");
    RovaBeamKey resummonedCenterBeam = new RovaBeamKey(
        secondCanonicalCenter,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity);
    Assert(
        !RefersToSameBeamShot(resummonedCenterBeam, canonicalBeam),
        "beam retry cannot cross center epochs");
    RovaBeamKey otherOwnerBeam = new RovaBeamKey(
        otherOwnerCanonical,
        requestedBeam.ShotSequence,
        provisionalBeamIdentity);
    Assert(
        !RefersToSameBeamShot(otherOwnerBeam, canonicalBeam),
        "beam retry cannot cross owners");

    RovaManifest canonicalManifest = new RovaManifest(
        owner,
        50,
        true,
        canonicalCenterIdentity,
        canonicalCenter.Epoch,
        canonicalBeam.ShotSequence,
        canonicalBeamIdentity,
        true);
    RovaManifest decodedManifest = RoundTripManifest(canonicalManifest);
    Assert(
        decodedManifest.CenterKey.Equals(canonicalCenter)
            && decodedManifest.BeamKey.Equals(canonicalBeam),
        "manifest preserves canonical identities without substitution");
    Assert(
        decodedManifest.CenterIdentity == provisionalCenterIdentity
            && decodedManifest.ActiveBeamIdentity
                == provisionalBeamIdentity,
        "manifest confirms the retained owner identities");

    RovaCenterRetirement oldCenterRetirement =
        new RovaCenterRetirement(
            canonicalCenter,
            RovaRetireReason.Natural,
            false,
            49,
            firstNonce);
    RovaCenterRetirement decodedCenterRetirement =
        RoundTripCenterRetirement(oldCenterRetirement);
    Assert(
        decodedCenterRetirement.Key.Equals(canonicalCenter),
        "center retirement preserves its canonical identity");

    RovaBeamRetirement oldBeamRetirement =
        new RovaBeamRetirement(
            canonicalBeam,
            RovaRetireReason.Natural,
            49,
            firstBeamNonce);
    RovaBeamRetirement decodedBeamRetirement =
        RoundTripBeamRetirement(oldBeamRetirement);
    Assert(
        decodedBeamRetirement.Key.Equals(canonicalBeam)
            && decodedBeamRetirement.AdmissionNonce == firstBeamNonce,
        "beam retirement preserves its canonical identity and admission nonce");

    RovaLifecycleRevisionTracker revisions =
        new RovaLifecycleRevisionTracker(4);
    Assert(
        revisions.TryObserve(owner, decodedManifest.LifecycleRevision),
        "new canonical manifest establishes the current graph revision");
    Assert(
        !revisions.TryObserve(
            owner,
            decodedCenterRetirement.LifecycleRevision),
        "stale center retirement cannot remove a newer canonical graph");
    Assert(
        !revisions.TryObserve(
            owner,
            decodedBeamRetirement.LifecycleRevision),
        "stale beam retirement cannot remove a newer canonical graph");

    RovaCenterRetirement staleProvisionalRejection =
        new RovaCenterRetirement(
            new RovaCenterKey(owner, provisionalCenterIdentity, 0),
            RovaRetireReason.AdmissionIdentityUnavailable,
            false,
            decodedManifest.LifecycleRevision,
            firstNonce);
    Assert(
        !staleProvisionalRejection.Key.Equals(canonicalCenter),
        "epoch-zero rejection cannot target the accepted canonical center");
    Assert(
        staleProvisionalRejection.AdmissionNonce != secondNonce,
        "old rejection nonce cannot target a reused provisional center");
    RovaCenterKey oldProvisionalCenter =
        new RovaCenterKey(owner, provisionalCenterIdentity, 0);
    RovaCenterKey sameSlotNewCenterAttempt =
        new RovaCenterKey(owner, provisionalCenterIdentity, 0);
    RovaCenterKey changedSlotNewCenterAttempt =
        new RovaCenterKey(owner, replacementCenterIdentity, 0);
    Assert(
        CenterAdmissionResponseTargets(
            staleProvisionalRejection,
            oldProvisionalCenter,
            firstNonce),
        "slot-unavailable center reply targets its exact original provisional attempt");
    Assert(
        !CenterAdmissionResponseTargets(
            staleProvisionalRejection,
            sameSlotNewCenterAttempt,
            secondNonce)
            && !CenterAdmissionResponseTargets(
                staleProvisionalRejection,
                changedSlotNewCenterAttempt,
                secondNonce),
        "delayed center slot-unavailable reply cannot kill a newer nonce in either the reused or replacement slot");
    Assert(
        !CenterAdmissionResponseTargets(
            staleProvisionalRejection,
            new RovaCenterKey(
                otherOwner,
                provisionalCenterIdentity,
                0),
            firstNonce),
        "center admission response matching remains owner-isolated");

    RovaBeamRetirement staleBeamSlotRejection =
        new RovaBeamRetirement(
            canonicalBeam,
            RovaRetireReason.AdmissionIdentityUnavailable,
            decodedManifest.LifecycleRevision,
            firstBeamNonce);
    RovaBeamKey changedSlotNewBeamAttempt =
        new RovaBeamKey(
            canonicalCenter,
            canonicalBeam.ShotSequence,
            replacementBeamIdentity);
    Assert(
        BeamAdmissionResponseTargets(
            staleBeamSlotRejection,
            canonicalBeam,
            firstBeamNonce,
            serverAccepted: false),
        "slot-unavailable beam reply targets its exact original provisional attempt");
    Assert(
        !BeamAdmissionResponseTargets(
            staleBeamSlotRejection,
            canonicalBeam,
            secondBeamNonce,
            serverAccepted: false)
            && !BeamAdmissionResponseTargets(
                staleBeamSlotRejection,
                changedSlotNewBeamAttempt,
                secondBeamNonce,
                serverAccepted: false)
            && !BeamAdmissionResponseTargets(
                staleBeamSlotRejection,
                canonicalBeam,
                firstBeamNonce,
                serverAccepted: true),
        "delayed beam slot-unavailable reply cannot kill a newer nonce, replacement slot, or accepted beam");
    Assert(
        !BeamAdmissionResponseTargets(
            staleBeamSlotRejection,
            new RovaBeamKey(
                otherOwnerCanonical,
                canonicalBeam.ShotSequence,
                canonicalBeam.BeamIdentity),
            firstBeamNonce,
            serverAccepted: false)
            && !BeamAdmissionResponseTargets(
                staleBeamSlotRejection,
                new RovaBeamKey(
                    secondCanonicalCenter,
                    canonicalBeam.ShotSequence,
                    canonicalBeam.BeamIdentity),
                firstBeamNonce,
                serverAccepted: false)
            && !BeamAdmissionResponseTargets(
                staleBeamSlotRejection,
                new RovaBeamKey(
                    canonicalCenter,
                    canonicalBeam.ShotSequence + 1,
                    canonicalBeam.BeamIdentity),
                firstBeamNonce,
                serverAccepted: false),
        "beam admission response matching is isolated by owner, center epoch, and shot");
    Assert(
        !canonicalBeam.Equals(
            new RovaBeamKey(
                secondCanonicalCenter,
                canonicalBeam.ShotSequence,
                canonicalBeam.BeamIdentity)),
        "old canonical beam retirement cannot target a resummoned center");

    return passed;
}
}
}
