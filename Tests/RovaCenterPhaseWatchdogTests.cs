using System;

namespace SariaMod.Netcode
{
    internal static class RovaCenterPhaseWatchdogTests
    {
        private static int passed;

        private static void Assert(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            passed++;
        }

        private static RovaCenterWatchdogState State(
            RovaCenterKey center,
            int shot = 7,
            bool fired = false,
            bool awaiting = false,
            int active = -1,
            int cooldown = 0,
            int pendingAge = 0,
            int missingAge = 0)
        {
            return new RovaCenterWatchdogState(
                center,
                shot,
                fired,
                awaiting,
                active,
                cooldown,
                pendingAge,
                missingAge);
        }

        internal static int Run()
        {
            passed = 0;
            RovaCenterKey owner0 = new RovaCenterKey(0, 42, 5);
            RovaCenterKey owner1 = new RovaCenterKey(1, 42, 5);
            RovaCenterKey owner0NewEpoch = new RovaCenterKey(0, 42, 6);
            RovaBeamKey currentBeam = new RovaBeamKey(owner0, 7, 91);

            RovaCenterWatchdogDecision decision =
                RovaCenterPhaseWatchdog.Evaluate(
                    State(owner0),
                    RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && !decision.BeamFired
                    && !decision.AwaitingBeam
                    && decision.ActiveBeamIdentity == -1,
                "valid charge remains unchanged");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 298),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.PendingAdmissionAge == 299,
                "pending admission remains valid before timeout");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 299),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.RetryTimedOutShot
                    && decision.ShotSequence == 8
                    && decision.BeamFired
                    && decision.AwaitingBeam
                    && decision.ActiveBeamIdentity == -1
                    && decision.BeamCooldownTimer == 0
                    && decision.PendingAdmissionAge == 0
                    && decision.SuppressCooldownAdvance
                    && decision.PublishCanonicalState,
                "hard timeout advances generation and preserves pending phase");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    shot: decision.ShotSequence,
                    fired: decision.BeamFired,
                    awaiting: decision.AwaitingBeam,
                    active: decision.ActiveBeamIdentity,
                    cooldown: decision.BeamCooldownTimer,
                    pendingAge: decision.PendingAdmissionAge,
                    missingAge: decision.MissingActiveBeamAge),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.ShotSequence == 8
                    && decision.PendingAdmissionAge == 1
                    && !decision.PublishCanonicalState,
                "timeout repair does not advance the shot twice");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    shot: int.MaxValue,
                    fired: true,
                    awaiting: true,
                    pendingAge: 299),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.ShotSequence == 1,
                "hard timeout wraps maximum shot sequence safely");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 299),
                RovaBeamTopologyObservation.Unique(currentBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.AdoptExactBeam
                    && decision.ShotSequence == 7
                    && !decision.AwaitingBeam
                    && decision.ActiveBeamIdentity == 91
                    && decision.SuppressCooldownAdvance
                    && decision.PublishCanonicalState,
                "exact accepted beam wins at timeout boundary");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(owner0, fired: false, awaiting: true),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.NormalizePendingShot
                    && decision.BeamFired
                    && decision.AwaitingBeam,
                "awaiting evidence restores fired flag");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    active: 73,
                    cooldown: 44),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.NormalizePendingShot
                    && decision.ActiveBeamIdentity == -1
                    && decision.BeamCooldownTimer == 0,
                "pending phase clears stale active pointer");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: false,
                    awaiting: false,
                    active: -1,
                    cooldown: 77),
                RovaBeamTopologyObservation.Unique(currentBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.AdoptExactBeam
                    && decision.BeamFired
                    && decision.ActiveBeamIdentity == 91
                    && decision.BeamCooldownTimer == 0,
                "unique exact beam repairs a lost center link");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: false,
                    active: 91,
                    cooldown: 0,
                    pendingAge: 200,
                    missingAge: 10),
                RovaBeamTopologyObservation.Unique(currentBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && !decision.PublishCanonicalState
                    && decision.PendingAdmissionAge == 0
                    && decision.MissingActiveBeamAge == 0,
                "exact active state is idempotent");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    active: 91,
                    missingAge: 13),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.MissingActiveBeamAge == 14
                    && decision.SuppressCooldownAdvance,
                "missing active pointer receives grace without cooldown drift");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    active: 91,
                    missingAge: 14),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.EnterCooldownFromStalePointer
                    && decision.ActiveBeamIdentity == -1
                    && decision.BeamCooldownTimer == 0
                    && decision.SuppressCooldownAdvance
                    && decision.PublishCanonicalState,
                "missing active pointer enters cooldown at grace boundary");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    active: 91,
                    missingAge: 14),
                RovaBeamTopologyObservation.Unique(currentBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.ActiveBeamIdentity == 91
                    && decision.MissingActiveBeamAge == 0,
                "exact beam adoption wins at missing-pointer grace boundary");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: false,
                    awaiting: false,
                    active: 91,
                    missingAge: 0),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.EnterCooldownFromStalePointer
                    && decision.BeamFired
                    && !decision.AwaitingBeam
                    && decision.ActiveBeamIdentity == -1
                    && decision.BeamCooldownTimer == 0
                    && decision.SuppressCooldownAdvance
                    && decision.PublishCanonicalState,
                "charging phase with stale active pointer enters cooldown immediately");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    shot: decision.ShotSequence,
                    fired: decision.BeamFired,
                    awaiting: decision.AwaitingBeam,
                    active: decision.ActiveBeamIdentity,
                    cooldown: decision.BeamCooldownTimer,
                    pendingAge: decision.PendingAdmissionAge,
                    missingAge: decision.MissingActiveBeamAge),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.BeamCooldownTimer == 0
                    && !decision.SuppressCooldownAdvance
                    && !decision.PublishCanonicalState,
                "stale-pointer repair does not reset cooldown again");

            int[] validCooldowns = { 0, 371, 372, 10000 };
            foreach (int cooldown in validCooldowns)
            {
                decision = RovaCenterPhaseWatchdog.Evaluate(
                    State(
                        owner0,
                        fired: true,
                        cooldown: cooldown,
                        pendingAge: 299,
                        missingAge: 14),
                    RovaBeamTopologyObservation.NoBeam);
                Assert(
                    decision.Action == RovaCenterWatchdogAction.None
                        && decision.BeamCooldownTimer == cooldown
                        && decision.PendingAdmissionAge == 0
                        && decision.MissingActiveBeamAge == 0,
                    $"valid idle cooldown {cooldown} is never reset");
            }

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(owner0, fired: true, cooldown: -8),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.NormalizePhaseTimer
                    && decision.BeamCooldownTimer == 0,
                "negative cooldown is clamped only in cooldown phase");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(owner0, fired: false, cooldown: 18),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.NormalizePhaseTimer
                    && decision.BeamCooldownTimer == 0,
                "charging phase cannot inherit a cooldown timer");

            RovaBeamKey sameNumbersOtherOwner =
                new RovaBeamKey(owner1, 7, 91);
            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 299),
                RovaBeamTopologyObservation.Unique(
                    sameNumbersOtherOwner));
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.RetryTimedOutShot
                    && decision.ActiveBeamIdentity == -1,
                "equal numeric identities from another owner cannot be adopted");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner1,
                    fired: true,
                    awaiting: true),
                RovaBeamTopologyObservation.Unique(
                    sameNumbersOtherOwner));
            Assert(
                decision.Action == RovaCenterWatchdogAction.AdoptExactBeam
                    && decision.ActiveBeamIdentity == 91,
                "same numeric identities remain valid for their exact owner");

            RovaBeamKey oldEpochBeam =
                new RovaBeamKey(owner0NewEpoch, 7, 91);
            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 10),
                RovaBeamTopologyObservation.Unique(oldEpochBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.PendingAdmissionAge == 11,
                "old epoch beam cannot alter current pending phase");

            RovaBeamKey oldShotBeam = new RovaBeamKey(owner0, 6, 91);
            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 10),
                RovaBeamTopologyObservation.Unique(oldShotBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.PendingAdmissionAge == 11,
                "old shot beam cannot alter current pending phase");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    active: 91,
                    missingAge: 14),
                RovaBeamTopologyObservation.Unique(
                    sameNumbersOtherOwner));
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.EnterCooldownFromStalePointer
                    && decision.ActiveBeamIdentity == -1,
                "foreign-owner beam cannot rescue a stale active pointer");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    shot: 8,
                    fired: true,
                    awaiting: true),
                RovaBeamTopologyObservation.Unique(currentBeam));
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.ShotSequence == 8
                    && decision.PendingAdmissionAge == 1,
                "abandoned shot remains stale after timeout generation bump");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: 250),
                RovaBeamTopologyObservation.Ambiguous);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.AmbiguousExactBeams
                    && !decision.PublishCanonicalState
                    && decision.PendingAdmissionAge == 250,
                "ambiguous accepted beams fail closed without arbitrary adoption");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    shot: 0,
                    fired: true,
                    awaiting: true),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.NormalizePendingShot
                    && decision.ShotSequence == 1,
                "invalid pending shot zero is normalized to first generation");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    new RovaCenterKey(0, 42, 0),
                    fired: true,
                    awaiting: true,
                    pendingAge: 299),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && !decision.PublishCanonicalState,
                "noncanonical center cannot be repaired into authority");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    awaiting: true,
                    pendingAge: -50),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action == RovaCenterWatchdogAction.None
                    && decision.PendingAdmissionAge == 1,
                "negative pending age is normalized before advancing");

            decision = RovaCenterPhaseWatchdog.Evaluate(
                State(
                    owner0,
                    fired: true,
                    active: 91,
                    missingAge: int.MaxValue),
                RovaBeamTopologyObservation.NoBeam);
            Assert(
                decision.Action
                    == RovaCenterWatchdogAction.EnterCooldownFromStalePointer
                    && decision.MissingActiveBeamAge == 0,
                "saturated missing age repairs without overflow");

            Assert(
                RovaCenterPhaseWatchdog.AdvanceShotSequence(-1) == 1
                    && RovaCenterPhaseWatchdog.AdvanceShotSequence(0) == 1
                    && RovaCenterPhaseWatchdog.AdvanceShotSequence(7) == 8
                    && RovaCenterPhaseWatchdog.AdvanceShotSequence(
                        int.MaxValue) == 1,
                "shot generation advance is monotonic with explicit wrap");

            return passed;
        }
    }
}
