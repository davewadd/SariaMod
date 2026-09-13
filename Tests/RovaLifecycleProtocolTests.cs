using System;
using System.Collections.Generic;
using System.IO;
using SariaMod.Netcode;

namespace SariaMod.Tests
{
internal static class RovaLifecycleProtocolTests
{
private static int passed;

private static void Assert(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException($"FAILED: {name}");

    passed++;
    Console.WriteLine($"PASS: {name}");
}

private static T RoundTrip<T>(
    Action<BinaryWriter> write,
    Func<BinaryReader, (bool ok, T value)> read,
    RovaLifecycleMessageKind expectedKind)
{
    using MemoryStream stream = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        write(writer);

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        (RovaLifecycleMessageKind)reader.ReadByte() == expectedKind,
        $"{expectedKind} subtype");
    (bool ok, T value) = read(reader);
    Assert(ok, $"{expectedKind} parses");
    Assert(stream.Position == stream.Length, $"{expectedKind} consumes exactly its payload");
    return value;
}

private static void AssertEveryTruncatedPayloadFails(
    Action<BinaryWriter> write,
    Func<BinaryReader, bool> tryRead,
    string name)
{
    using MemoryStream complete = new MemoryStream();
    using (BinaryWriter writer = new BinaryWriter(
        complete,
        System.Text.Encoding.UTF8,
        true))
    {
        write(writer);
    }

    byte[] packet = complete.ToArray();
    int payloadLength = packet.Length - 1;
    for (int length = 0; length < payloadLength; length++)
    {
        byte[] truncatedPayload = new byte[length];
        Array.Copy(packet, 1, truncatedPayload, 0, length);
        using MemoryStream stream = new MemoryStream(truncatedPayload);
        using BinaryReader reader = new BinaryReader(stream);
        if (tryRead(reader))
            throw new InvalidOperationException(
                $"FAILED: {name} accepted prefix length {length}");
    }

    Assert(true, name);
}

public static void Main()
{
RovaCenterKey p1Center = new RovaCenterKey(0, 42, 7);
RovaCenterKey p2Center = new RovaCenterKey(1, 42, 7);
RovaCenterKey p1NewEpoch = new RovaCenterKey(0, 42, 8);
const ulong beamAdmissionNonce = 0x23456789ABCDEF01UL;
Assert(!p1Center.Equals(p2Center), "equal numeric identities remain owner-scoped");
Assert(!p1Center.Equals(p1NewEpoch), "resummon epoch isolates a reused center identity");

RovaBeamKey p1Shot1 = new RovaBeamKey(p1Center, 1, 90);
RovaBeamKey p1Shot2 = new RovaBeamKey(p1Center, 2, 90);
RovaBeamKey p2Shot1 = new RovaBeamKey(p2Center, 1, 90);
Assert(!p1Shot1.Equals(p1Shot2), "reused beam identity is isolated by shot");
Assert(!p1Shot1.Equals(p2Shot1), "equal beam identities remain owner-scoped");

RovaRetirementIndex retirementIndex =
    new RovaRetirementIndex(2, 128);
retirementIndex.ObserveActiveCenter(p1Center);
retirementIndex.ObserveActiveBeam(p1Shot1);
Assert(
    !retirementIndex.Contains(p1Center)
        && !retirementIndex.Contains(p1Shot1),
    "active center and beam generations are not retired");
retirementIndex.RetireBeam(p1Shot1);
Assert(
    retirementIndex.Contains(p1Shot1),
    "retired beam is rejected by its fixed shot fence");
RovaBeamKey sameShotReplacement = new RovaBeamKey(p1Center, 1, 91);
Assert(
    !retirementIndex.Contains(sameShotReplacement),
    "same-shot replacement identity remains distinguishable");
retirementIndex.ObserveActiveBeam(sameShotReplacement);
Assert(
    !retirementIndex.Contains(sameShotReplacement)
        && retirementIndex.Contains(p1Shot1),
    "active same-shot replacement clears only its exact boundary identity");
RovaBeamKey p1Shot2Replacement = new RovaBeamKey(p1Center, 2, 90);
retirementIndex.ObserveActiveBeam(p1Shot2Replacement);
retirementIndex.RetireBeam(p1Shot2Replacement);
Assert(
    retirementIndex.Contains(p1Shot1)
        && retirementIndex.Contains(p1Shot2Replacement)
        && !retirementIndex.Contains(new RovaBeamKey(p1Center, 2, 91)),
    "older shots collapse while the current shot keeps exact identities");
RovaBeamKey p1Shot3Identity91 = new RovaBeamKey(p1Center, 3, 91);
retirementIndex.RetireBeam(p1Shot3Identity91);
Assert(
    !retirementIndex.Contains(new RovaBeamKey(p1Center, 3, 90))
        && retirementIndex.Contains(p1Shot3Identity91),
    "advancing a shot clears the prior boundary identities");
retirementIndex.ObserveActiveCenter(p1NewEpoch);
Assert(
    retirementIndex.Contains(p1Center)
        && !retirementIndex.Contains(p1NewEpoch)
        && retirementIndex.Contains(
            new RovaBeamKey(p1Center, 2, 91)),
    "a newer center generation retires every older center and beam key");
retirementIndex.ApplyManifest(
    new RovaManifest(0, 1, true, 42, 8, 3, 91, true));
Assert(
    !retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 3, 90))
        && !retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 3, 91)),
    "new center fence does not inherit a prior shot identity");
retirementIndex.ApplyManifest(
    new RovaManifest(0, 2, true, 42, 8, 4, -1, false));
Assert(
    retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 3, 90))
        && retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 3, 92))
        && !retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 4, 90)),
    "no-beam manifest retires every earlier identity without closing a pending shot");
retirementIndex.RetireBeam(new RovaBeamKey(p1NewEpoch, 4, 90));
Assert(
    retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 4, 90))
        && !retirementIndex.Contains(new RovaBeamKey(p1NewEpoch, 4, 91)),
    "known pending-shot retirement remains exact by beam identity");
retirementIndex.Clear();
Assert(
    !retirementIndex.Contains(p1Center)
        && !retirementIndex.Contains(p1Shot1),
    "retirement fences clear completely on world reset");

Assert(
    RovaLifecyclePacketPolicy.IsOwnerRequestAuthorized(0, 0, 255),
    "owner request accepts its actual sender");
Assert(
    !RovaLifecyclePacketPolicy.IsOwnerRequestAuthorized(1, 0, 255),
    "owner request rejects a forged different owner");
Assert(
    RovaLifecyclePacketPolicy.TryCreateManifestRoute(
        1,
        0,
        255,
        out RovaManifestRoute p1RequestsP2),
    "manifest route accepts another active owner target");
Assert(p1RequestsP2.RequestedOwner == 1, "manifest route keeps requested owner");
Assert(p1RequestsP2.Recipient == 0, "manifest response returns only to requester");
Assert(
    RovaLifecyclePacketPolicy.TryCreateManifestRoute(
        2,
        0,
        255,
        out RovaManifestRoute p1RequestsP3),
    "same requester can independently recover a second owner");
Assert(
    p1RequestsP3.RequestedOwner != p1RequestsP2.RequestedOwner
        && p1RequestsP3.Recipient == p1RequestsP2.Recipient,
    "recovery target and packet recipient cannot be confused");
Assert(
    !RovaLifecyclePacketPolicy.TryCreateManifestRoute(
        255,
        0,
        255,
        out RovaManifestRoute _),
    "manifest route rejects non-player owner sentinel");

RovaCenterAdmission centerAdmission = new RovaCenterAdmission(
    0,
    0x123456789ABCDEF0UL,
    42,
    13,
    123.5f,
    456.25f,
    true,
    913);
RovaCenterAdmission centerAdmissionRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteCenterAdmission(writer, centerAdmission),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadCenterAdmission(
            reader,
            out RovaCenterAdmission value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.CenterAdmissionRequest);
Assert(centerAdmissionRoundTrip.Owner == 0, "center admission owner round-trips");
Assert(
    centerAdmissionRoundTrip.AdmissionNonce == 0x123456789ABCDEF0UL,
    "center admission nonce round-trips");
Assert(centerAdmissionRoundTrip.CenterIdentity == 42, "center admission identity round-trips");
Assert(centerAdmissionRoundTrip.SariaIdentity == 13, "center admission Saria round-trips");
Assert(centerAdmissionRoundTrip.PositionX == 123.5f, "center admission X round-trips");
Assert(centerAdmissionRoundTrip.PositionY == 456.25f, "center admission Y round-trips");
Assert(centerAdmissionRoundTrip.PersistenceUpgrade, "center persistence snapshot round-trips");
Assert(centerAdmissionRoundTrip.DamageScale == 913, "center damage snapshot round-trips");

RovaBeamAdmission beamAdmission = new RovaBeamAdmission(
    p1Shot1,
    beamAdmissionNonce);
RovaBeamAdmission beamAdmissionRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteBeamAdmission(writer, beamAdmission),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadBeamAdmission(
            reader,
            out RovaBeamAdmission value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.BeamAdmissionRequest);
Assert(beamAdmissionRoundTrip.Key.Equals(p1Shot1), "beam admission full key round-trips");
Assert(
    beamAdmissionRoundTrip.AdmissionNonce == beamAdmissionNonce,
    "beam admission nonce round-trips");

RovaCenterKey unsummonRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteCenterUnsummon(writer, p1Center),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadCenterKey(
            reader,
            out RovaCenterKey value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.CenterUnsummonRequest);
Assert(unsummonRoundTrip.Equals(p1Center), "unsummon full center key round-trips");

int manifestRequestOwner = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteManifestRequest(writer, 1),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadManifestRequest(
            reader,
            out int value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.ManifestRequest);
Assert(manifestRequestOwner == 1, "manifest request owner round-trips");

RovaCenterRetirement centerRetirement = new RovaCenterRetirement(
    p1Center,
    RovaRetireReason.OwnerUnsummon,
    true,
    12,
    centerAdmission.AdmissionNonce);
RovaCenterRetirement centerRetirementRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteCenterRetirement(writer, centerRetirement),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadCenterRetirement(
            reader,
            out RovaCenterRetirement value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.RetireCenter);
Assert(centerRetirementRoundTrip.Key.Equals(p1Center), "center retirement key round-trips");
Assert(
    centerRetirementRoundTrip.Reason == RovaRetireReason.OwnerUnsummon,
    "center retirement reason round-trips");
Assert(centerRetirementRoundTrip.SpawnEruption, "center retirement effect permission round-trips");
Assert(
    centerRetirementRoundTrip.LifecycleRevision == 12,
    "center retirement revision round-trips");
Assert(
    centerRetirementRoundTrip.AdmissionNonce
        == centerAdmission.AdmissionNonce,
    "center retirement admission nonce round-trips");

RovaBeamRetirement beamRetirement = new RovaBeamRetirement(
    p1Shot1,
    RovaRetireReason.Natural,
    13,
    beamAdmissionNonce);
RovaBeamRetirement beamRetirementRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteBeamRetirement(writer, beamRetirement),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadBeamRetirement(
            reader,
            out RovaBeamRetirement value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.RetireBeam);
Assert(beamRetirementRoundTrip.Key.Equals(p1Shot1), "beam retirement full key round-trips");
Assert(
    beamRetirementRoundTrip.LifecycleRevision == 13,
    "beam retirement revision round-trips");
Assert(
    beamRetirementRoundTrip.AdmissionNonce == beamAdmissionNonce,
    "beam retirement admission nonce round-trips");

RovaManifest manifest = new RovaManifest(
    0,
    14,
    true,
    42,
    7,
    1,
    90,
    true);
RovaManifest manifestRoundTrip = RoundTrip(
    writer => RovaLifecyclePacketCodec.WriteManifest(writer, manifest),
    reader =>
    {
        bool ok = RovaLifecyclePacketCodec.TryReadManifest(
            reader,
            out RovaManifest value);
        return (ok, value);
    },
    RovaLifecycleMessageKind.Manifest);
Assert(manifestRoundTrip.CenterKey.Equals(p1Center), "manifest center generation round-trips");
Assert(manifestRoundTrip.BeamKey.Equals(p1Shot1), "manifest canonical beam round-trips");
Assert(
    manifestRoundTrip.LifecycleRevision == 14,
    "manifest revision round-trips");
Assert(
    manifestRoundTrip.MatchesCenterState(p1Center, 1, 90),
    "manifest recognizes an exact current center topology");
Assert(
    !manifestRoundTrip.MatchesCenterState(p1Center, 0, -1),
    "manifest detects a center snapshot with stale shot state");

AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteCenterAdmission(
        writer,
        centerAdmission),
    reader => RovaLifecyclePacketCodec.TryReadCenterAdmission(
        reader,
        out RovaCenterAdmission _),
    "every truncated center admission fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteBeamAdmission(
        writer,
        beamAdmission),
    reader => RovaLifecyclePacketCodec.TryReadBeamAdmission(
        reader,
        out RovaBeamAdmission _),
    "every beam admission prefix, including a partial nonce, fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteCenterUnsummon(
        writer,
        p1Center),
    reader => RovaLifecyclePacketCodec.TryReadCenterKey(
        reader,
        out RovaCenterKey _),
    "every truncated unsummon request fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteCenterRetirement(
        writer,
        centerRetirement),
    reader => RovaLifecyclePacketCodec.TryReadCenterRetirement(
        reader,
        out RovaCenterRetirement _),
    "every truncated center retirement fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteBeamRetirement(
        writer,
        beamRetirement),
    reader => RovaLifecyclePacketCodec.TryReadBeamRetirement(
        reader,
        out RovaBeamRetirement _),
    "every beam retirement prefix, including a partial nonce, fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteManifestRequest(writer, 1),
    reader => RovaLifecyclePacketCodec.TryReadManifestRequest(
        reader,
        out int _),
    "every truncated manifest request fails closed");
AssertEveryTruncatedPayloadFails(
    writer => RovaLifecyclePacketCodec.WriteManifest(writer, manifest),
    reader => RovaLifecyclePacketCodec.TryReadManifest(
        reader,
        out RovaManifest _),
    "every truncated manifest fails closed");

using (MemoryStream legacyBeamAdmission = new MemoryStream())
{
    using (BinaryWriter writer = new BinaryWriter(
        legacyBeamAdmission,
        System.Text.Encoding.UTF8,
        true))
    {
        writer.Write((byte)RovaLifecycleMessageKind.BeamAdmissionRequest);
        RovaLifecyclePacketCodec.WriteBeamKey(writer, p1Shot1);
    }

    legacyBeamAdmission.Position = 1;
    using BinaryReader reader = new BinaryReader(legacyBeamAdmission);
    Assert(
        !RovaLifecyclePacketCodec.TryReadBeamAdmission(
            reader,
            out RovaBeamAdmission _),
        "beam admission without its nonce fails closed");
}

using (MemoryStream legacyBeamRetirement = new MemoryStream())
{
    using (BinaryWriter writer = new BinaryWriter(
        legacyBeamRetirement,
        System.Text.Encoding.UTF8,
        true))
    {
        writer.Write((byte)RovaLifecycleMessageKind.RetireBeam);
        writer.Write(beamRetirement.LifecycleRevision);
        RovaLifecyclePacketCodec.WriteBeamKey(writer, p1Shot1);
        writer.Write((byte)beamRetirement.Reason);
    }

    legacyBeamRetirement.Position = 1;
    using BinaryReader reader = new BinaryReader(legacyBeamRetirement);
    Assert(
        !RovaLifecyclePacketCodec.TryReadBeamRetirement(
            reader,
            out RovaBeamRetirement _),
        "beam retirement without its nonce fails closed");
}

using (MemoryStream truncated = new MemoryStream(new byte[] { 0, 0, 0 }))
using (BinaryReader reader = new BinaryReader(truncated))
{
    Assert(
        !RovaLifecyclePacketCodec.TryReadBeamAdmission(
            reader,
            out RovaBeamAdmission _),
        "truncated beam admission fails closed");
}

using (MemoryStream truncated = new MemoryStream(new byte[] { 0 }))
using (BinaryReader reader = new BinaryReader(truncated))
{
    Assert(
        !RovaLifecyclePacketCodec.TryReadManifest(
            reader,
            out RovaManifest _),
        "truncated manifest fails closed");
}

using (MemoryStream truncated = new MemoryStream())
using (BinaryReader reader = new BinaryReader(truncated))
{
    Assert(
        !RovaLifecyclePacketCodec.TryReadManifestRequest(
            reader,
            out int _),
        "truncated manifest request fails closed");
}

using (MemoryStream truncated = new MemoryStream(new byte[] { 0, 0, 0 }))
using (BinaryReader reader = new BinaryReader(truncated))
{
    Assert(
        !RovaLifecyclePacketCodec.TryReadCenterAdmission(
            reader,
            out RovaCenterAdmission _),
        "truncated center admission fails closed");
}

HashSet<RovaCenterKey> acceptedCenters = new HashSet<RovaCenterKey>();
Assert(acceptedCenters.Add(p1Center), "first center admission is accepted");
Assert(!acceptedCenters.Add(p1Center), "duplicate center resend is idempotent");
Assert(acceptedCenters.Add(p2Center), "another owner may reuse the numeric center identity");
Assert(!acceptedCenters.Contains(p1NewEpoch), "stale state cannot masquerade as a new epoch");

Dictionary<int, RovaCenterAdmission> admittedCenterState =
    new Dictionary<int, RovaCenterAdmission>();
admittedCenterState.Add(centerAdmission.Owner, centerAdmission);
RovaCenterAdmission conflictingRetry = new RovaCenterAdmission(
    centerAdmission.Owner,
    centerAdmission.AdmissionNonce,
    centerAdmission.CenterIdentity,
    centerAdmission.SariaIdentity,
    centerAdmission.PositionX,
    centerAdmission.PositionY,
    false,
    1);
if (!admittedCenterState.ContainsKey(conflictingRetry.Owner))
    admittedCenterState.Add(conflictingRetry.Owner, conflictingRetry);
Assert(
    admittedCenterState[centerAdmission.Owner].PersistenceUpgrade,
    "duplicate center retry cannot remove accepted persistence");
Assert(
    admittedCenterState[centerAdmission.Owner].DamageScale == 913,
    "duplicate center retry cannot rewrite accepted damage");

HashSet<RovaBeamKey> acceptedBeams = new HashSet<RovaBeamKey>();
Assert(acceptedBeams.Add(p1Shot1), "first exact beam admission is accepted");
Assert(!acceptedBeams.Add(p1Shot1), "duplicate beam resend is idempotent");
Assert(acceptedBeams.Add(p2Shot1), "another owner may reuse the numeric beam identity");
Assert(!acceptedBeams.Contains(p1Shot2), "a later shot is not confused with the active shot");

HashSet<RovaBeamKey> clientReplicas = new HashSet<RovaBeamKey>
{
    p1Shot1,
    p2Shot1
};
clientReplicas.Remove(p1Shot1);
Assert(!clientReplicas.Contains(p1Shot1), "exact retirement removes its matching beam");
Assert(clientReplicas.Contains(p2Shot1), "exact retirement preserves another owner's beam");

clientReplicas.Add(p1Shot2);
clientReplicas.RemoveWhere(key => key.Center.Owner == 0 && !key.Equals(p1Shot2));
Assert(clientReplicas.Contains(p1Shot2), "manifest recovery preserves the current shot");
Assert(clientReplicas.Contains(p2Shot1), "manifest recovery preserves unrelated owners");

RovaCenterAdmissionReplayGuard admissionGuard =
    new RovaCenterAdmissionReplayGuard();
RovaCenterAdmissionKey firstAdmissionKey =
    new RovaCenterAdmissionKey(0, centerAdmission.AdmissionNonce);
Assert(
    admissionGuard.TryBegin(
        firstAdmissionKey,
        out RovaCenterAdmissionOutcome _),
    "unseen center admission nonce begins once");
Assert(
    admissionGuard.MarkAccepted(firstAdmissionKey, p1Center),
    "accepted center admission records its exact generation");
Assert(
    !admissionGuard.TryBegin(
        firstAdmissionKey,
        out RovaCenterAdmissionOutcome acceptedReplay)
        && acceptedReplay.Accepted
        && acceptedReplay.AcceptedKey.Equals(p1Center),
    "duplicate active admission resolves idempotently");
Assert(
    !admissionGuard.TryBegin(
        firstAdmissionKey,
        out RovaCenterAdmissionOutcome delayedRetiredReplay)
        && delayedRetiredReplay.Accepted,
    "delayed retired admission cannot begin a new epoch");

RovaCenterAdmissionKey freshAdmissionKey =
    new RovaCenterAdmissionKey(0, 0x123456789ABCDEF1UL);
Assert(
    admissionGuard.TryBegin(
        freshAdmissionKey,
        out RovaCenterAdmissionOutcome _),
    "fresh nonce may intentionally reuse a numeric identity");
Assert(
    admissionGuard.MarkAccepted(freshAdmissionKey, p1NewEpoch),
    "fresh nonce records the newer epoch");
Assert(
    admissionGuard.TryGet(
        firstAdmissionKey,
        out RovaCenterAdmissionOutcome originalOutcome)
        && !originalOutcome.Accepted
        && originalOutcome.RejectionReason
            == RovaRetireReason.AdmissionRejected,
    "higher center nonce evicts the old outcome and makes it terminal stale");
Assert(
    !admissionGuard.TryBegin(
        freshAdmissionKey,
        out RovaCenterAdmissionOutcome currentReplay)
        && currentReplay.Accepted
        && currentReplay.AcceptedKey.Equals(p1NewEpoch),
    "latest accepted center nonce still replays its exact outcome");

RovaCenterAdmissionKey rejectedAdmissionKey =
    new RovaCenterAdmissionKey(0, 0x123456789ABCDEF2UL);
Assert(
    admissionGuard.TryBegin(
        rejectedAdmissionKey,
        out RovaCenterAdmissionOutcome _),
    "unseen rejected admission is recorded");
Assert(
    admissionGuard.MarkRejected(
        rejectedAdmissionKey,
        RovaRetireReason.AdmissionIdentityUnavailable),
    "latest center rejection records its exact reason");
Assert(
    !admissionGuard.TryBegin(
        rejectedAdmissionKey,
        out RovaCenterAdmissionOutcome rejectedReplay)
        && !rejectedReplay.Accepted
        && rejectedReplay.RejectionReason
            == RovaRetireReason.AdmissionIdentityUnavailable,
    "latest center rejection remains exact on delayed retry");

RovaLifecycleRevisionTracker revisionTracker =
    new RovaLifecycleRevisionTracker(4);
Assert(
    revisionTracker.TryObserve(0, 2),
    "newer manifest revision is accepted");
Assert(
    !revisionTracker.TryObserve(0, 1),
    "old positive manifest cannot replace a newer center epoch");
Assert(
    revisionTracker.GetRevision(0) == 2,
    "stale positive manifest preserves newest revision");
Assert(
    !revisionTracker.TryObserve(0, 0),
    "stale negative manifest cannot remove a newer center");
Assert(
    revisionTracker.TryObserve(0, 2),
    "duplicate current manifest is idempotent");
Assert(
    revisionTracker.TryObserve(0, 3),
    "newer shot manifest advances the owner graph");
Assert(
    !revisionTracker.TryObserve(0, 2),
    "old no-beam shot manifest cannot remove a newer beam");
Assert(
    revisionTracker.TryObserve(1, 1)
        && revisionTracker.GetRevision(0) == 3,
    "manifest revisions remain isolated by owner");
revisionTracker.Clear();
Assert(
    !revisionTracker.HasObserved(0)
        && revisionTracker.TryObserve(0, 0),
    "world reset clears revision history and accepts baseline state");

RovaEmberSpawnMessage emberMessage = new RovaEmberSpawnMessage(
    0,
    27,
    1,
    320f,
    640f,
    2f,
    -3f,
    37_500_000);
using (MemoryStream stream = new MemoryStream())
{
    using (BinaryWriter writer = new BinaryWriter(
        stream,
        System.Text.Encoding.UTF8,
        true))
    {
        RovaEmberSpawnPacketCodec.Write(writer, emberMessage);
    }

    stream.Position = 0;
    using BinaryReader reader = new BinaryReader(stream);
    Assert(
        RovaEmberSpawnPacketCodec.TryRead(
            reader,
            out RovaEmberSpawnMessage decodedEmber),
        "ember spawn event parses");
    Assert(stream.Position == stream.Length, "ember event consumes exactly its payload");
    Assert(
        decodedEmber.Owner == emberMessage.Owner
            && decodedEmber.EventId == emberMessage.EventId
            && decodedEmber.SourceKind == emberMessage.SourceKind
            && decodedEmber.PositionX == emberMessage.PositionX
            && decodedEmber.PositionY == emberMessage.PositionY
            && decodedEmber.VelocityX == emberMessage.VelocityX
            && decodedEmber.VelocityY == emberMessage.VelocityY
            && decodedEmber.Damage == emberMessage.Damage,
        "ember event fields round-trip");
}

AssertEveryTruncatedPayloadFails(
    writer =>
    {
        writer.Write((byte)18);
        RovaEmberSpawnPacketCodec.Write(writer, emberMessage);
    },
    reader => RovaEmberSpawnPacketCodec.TryRead(
        reader,
        out RovaEmberSpawnMessage _),
    "every truncated ember event fails closed");

Assert(
    RovaEmberSpawnPacketPolicy.IsValid(
        emberMessage,
        255,
        37_500_000,
        64f,
        -2048f,
        100_000f,
        -2048f,
        100_000f),
    "maximum legitimate falling-tile ember damage is accepted");
Assert(
    !RovaEmberSpawnPacketPolicy.IsValid(
        new RovaEmberSpawnMessage(
            0,
            28,
            1,
            320f,
            640f,
            2f,
            -3f,
            37_500_001),
        255,
        37_500_000,
        64f,
        -2048f,
        100_000f,
        -2048f,
        100_000f),
    "ember damage above the legitimate maximum is rejected");
Assert(
    !RovaEmberSpawnPacketPolicy.IsValid(
        new RovaEmberSpawnMessage(
            0,
            29,
            99,
            320f,
            640f,
            2f,
            -3f,
            1),
        255,
        37_500_000,
        64f,
        -2048f,
        100_000f,
        -2048f,
        100_000f),
    "unknown ember source kind is rejected");
Assert(
    !RovaEmberSpawnPacketPolicy.IsValid(
        new RovaEmberSpawnMessage(
            0,
            30,
            2,
            float.NaN,
            640f,
            2f,
            -3f,
            1),
        255,
        37_500_000,
        64f,
        -2048f,
        100_000f,
        -2048f,
        100_000f),
    "non-finite ember position is rejected");
Assert(
    !RovaEmberSpawnPacketPolicy.IsValid(
        new RovaEmberSpawnMessage(
            0,
            31,
            2,
            320f,
            640f,
            65f,
            0f,
            1),
        255,
        37_500_000,
        64f,
        -2048f,
        100_000f,
        -2048f,
        100_000f),
    "ember velocity above the limit is rejected");
Assert(
    RovaEmberSpawnPacketPolicy.IsExactRecipient(1, 1, 255),
    "ember event accepts its exact owner recipient");
Assert(
    !RovaEmberSpawnPacketPolicy.IsExactRecipient(1, 0, 255),
    "ember event cannot be redirected to another player");

RovaEmberEventDeduplicator emberDeduplicator =
    new RovaEmberEventDeduplicator(4);
Assert(
    emberDeduplicator.TryAccept(0, 100),
    "first ember event is accepted");
Assert(
    !emberDeduplicator.TryAccept(0, 100),
    "duplicate ember event cannot spawn twice");
Assert(
    emberDeduplicator.TryAccept(0, 99),
    "nearby reordered ember event is accepted once");
Assert(
    !emberDeduplicator.TryAccept(0, 99),
    "reordered ember duplicate remains idempotent");
Assert(
    emberDeduplicator.TryAccept(0, 101),
    "new ember event reserves one spawn attempt");
emberDeduplicator.ReleaseAfterFailedSpawn(0, 101);
Assert(
    emberDeduplicator.TryAccept(0, 101),
    "failed local allocation leaves an ember event retryable");
Assert(
    !emberDeduplicator.TryAccept(0, 101),
    "successful retry remains idempotent");
Assert(
    !emberDeduplicator.TryAccept(0, 1),
    "event older than the replay window cannot respawn");
Assert(
    emberDeduplicator.TryAccept(1, 100),
    "equal ember event IDs remain owner-scoped");
emberDeduplicator.Clear();
Assert(
    emberDeduplicator.TryAccept(0, 100),
    "world reset clears ember replay history");

passed += RovaCenterPhaseWatchdogTests.Run();
passed += RovaIdentityReconciliationTests.Run();
passed += SariaProgressionProtocolTests.Run();
passed += FirePlayerDamageProtocolTests.Run();
Console.WriteLine($"Rova lifecycle protocol tests passed: {passed}");
}
}
}
