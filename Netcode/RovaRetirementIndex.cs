using System;

namespace SariaMod.Netcode
{
    /// <summary>
    /// Constant-space retirement fences for Rova's generation keys.
    ///
    /// A server can have only one accepted center per owner. Center epochs are
    /// monotonic for that owner, and beam shot sequences are monotonic within
    /// one center generation. That lets old tombstones collapse into a
    /// watermark instead of retaining one object for every historical shot.
    /// The fixed identity table keeps exact same-shot replacement behavior
    /// intact. A no-beam manifest can retire every identity for the completed
    /// boundary shot while leaving the next pending shot open.
    /// </summary>
    internal sealed class RovaRetirementIndex
    {
        private readonly RovaCenterKey[] latestCenterKeys;
        private readonly bool[] hasLatestCenter;
        private readonly int[] retiredCenterEpochThrough;
        private readonly RovaCenterKey[] activeCenterKeys;
        private readonly bool[] hasActiveCenter;

        private readonly RovaCenterKey[] beamFenceCenters;
        private readonly bool[] hasBeamFence;
        private readonly int[] retiredBeamShotThrough;
        private readonly ulong[] retiredBoundaryBeamIdentities;
        private readonly bool[] retireAllBoundaryBeamIdentities;
        private readonly RovaBeamKey[] activeBeamKeys;
        private readonly bool[] hasActiveBeam;
        private readonly int maximumBeamIdentityWords;
        private readonly int maximumBeamIdentities;

        internal RovaRetirementIndex(
            int maximumOwners,
            int maximumBeamIdentities)
        {
            if (maximumOwners <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumOwners));
            if (maximumBeamIdentities <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumBeamIdentities));
            }

            this.maximumBeamIdentities = maximumBeamIdentities;
            maximumBeamIdentityWords = (maximumBeamIdentities - 1) / 64 + 1;
            latestCenterKeys = new RovaCenterKey[maximumOwners];
            hasLatestCenter = new bool[maximumOwners];
            retiredCenterEpochThrough = new int[maximumOwners];
            activeCenterKeys = new RovaCenterKey[maximumOwners];
            hasActiveCenter = new bool[maximumOwners];
            beamFenceCenters = new RovaCenterKey[maximumOwners];
            hasBeamFence = new bool[maximumOwners];
            retiredBeamShotThrough = new int[maximumOwners];
            retiredBoundaryBeamIdentities =
                new ulong[maximumOwners * maximumBeamIdentityWords];
            retireAllBoundaryBeamIdentities = new bool[maximumOwners];
            activeBeamKeys = new RovaBeamKey[maximumOwners];
            hasActiveBeam = new bool[maximumOwners];
        }

        internal void Clear()
        {
            Array.Clear(latestCenterKeys, 0, latestCenterKeys.Length);
            Array.Clear(hasLatestCenter, 0, hasLatestCenter.Length);
            Array.Clear(
                retiredCenterEpochThrough,
                0,
                retiredCenterEpochThrough.Length);
            Array.Clear(activeCenterKeys, 0, activeCenterKeys.Length);
            Array.Clear(hasActiveCenter, 0, hasActiveCenter.Length);
            Array.Clear(beamFenceCenters, 0, beamFenceCenters.Length);
            Array.Clear(hasBeamFence, 0, hasBeamFence.Length);
            Array.Clear(
                retiredBeamShotThrough,
                0,
                retiredBeamShotThrough.Length);
            Array.Clear(
                retiredBoundaryBeamIdentities,
                0,
                retiredBoundaryBeamIdentities.Length);
            Array.Clear(
                retireAllBoundaryBeamIdentities,
                0,
                retireAllBoundaryBeamIdentities.Length);
            Array.Clear(activeBeamKeys, 0, activeBeamKeys.Length);
            Array.Clear(hasActiveBeam, 0, hasActiveBeam.Length);
        }

        internal void ObserveCenterGeneration(RovaCenterKey key)
        {
            if (!IsValidCenterKey(key))
                return;

            int owner = key.Owner;
            if (!hasLatestCenter[owner]
                || key.Epoch > latestCenterKeys[owner].Epoch)
            {
                latestCenterKeys[owner] = key;
                hasLatestCenter[owner] = true;

                int previousEpoch = key.Epoch - 1;
                if (previousEpoch > retiredCenterEpochThrough[owner])
                    retiredCenterEpochThrough[owner] = previousEpoch;

                if (hasActiveCenter[owner]
                    && activeCenterKeys[owner].Epoch < key.Epoch)
                {
                    hasActiveCenter[owner] = false;
                    ClearActiveBeam(owner);
                }
            }
        }

        internal void ObserveActiveCenter(RovaCenterKey key)
        {
            if (!IsValidCenterKey(key))
                return;

            ObserveCenterGeneration(key);
            int owner = key.Owner;
            activeCenterKeys[owner] = key;
            hasActiveCenter[owner] = true;

            if (hasActiveBeam[owner]
                && !activeBeamKeys[owner].Center.Equals(key))
            {
                hasActiveBeam[owner] = false;
            }
        }

        internal void ClearActiveCenter(int owner)
        {
            if (!IsValidOwner(owner))
                return;

            int currentEpoch = 0;
            if (hasActiveCenter[owner])
                currentEpoch = activeCenterKeys[owner].Epoch;
            else if (hasLatestCenter[owner])
                currentEpoch = latestCenterKeys[owner].Epoch;

            if (currentEpoch > retiredCenterEpochThrough[owner])
            {
                retiredCenterEpochThrough[owner] = currentEpoch;
            }

            hasActiveCenter[owner] = false;
            ClearActiveBeam(owner);
        }

        internal void RetireCenter(RovaCenterKey key)
        {
            if (!IsValidCenterKey(key))
                return;

            ObserveCenterGeneration(key);
            int owner = key.Owner;
            if (key.Epoch > retiredCenterEpochThrough[owner])
                retiredCenterEpochThrough[owner] = key.Epoch;

            if (hasActiveCenter[owner]
                && (key.Epoch > activeCenterKeys[owner].Epoch
                    || key.Equals(activeCenterKeys[owner])))
            {
                hasActiveCenter[owner] = false;
                ClearActiveBeam(owner);
            }
        }

        internal void ObserveActiveBeam(RovaBeamKey key)
        {
            if (!IsValidBeamKey(key))
                return;

            ObserveCenterGeneration(key.Center);
            if (IsRetiredCenterInternal(key.Center))
                return;

            int owner = key.Center.Owner;
            if (!EnsureBeamFence(key.Center))
                return;

            AdvanceBeamBoundary(
                key,
                retireAllBoundaryIdentities: false);
            activeBeamKeys[owner] = key;
            hasActiveBeam[owner] = true;
            ClearBoundaryIdentity(key);
        }

        internal void ClearActiveBeam(int owner)
        {
            if (IsValidOwner(owner))
                hasActiveBeam[owner] = false;
        }

        internal void RetireBeam(RovaBeamKey key)
        {
            if (!IsValidBeamKey(key))
                return;

            ObserveCenterGeneration(key.Center);
            int owner = key.Center.Owner;
            if (hasActiveBeam[owner]
                && activeBeamKeys[owner].Equals(key))
            {
                hasActiveBeam[owner] = false;
            }

            if (IsRetiredCenterInternal(key.Center)
                || !EnsureBeamFence(key.Center))
            {
                return;
            }

            AdvanceBeamBoundary(
                key,
                retireAllBoundaryIdentities: false);
        }

        internal void ApplyManifest(RovaManifest manifest)
        {
            if (!IsValidOwner(manifest.Owner))
                return;

            if (!manifest.CenterPresent)
            {
                ClearActiveCenter(manifest.Owner);
                return;
            }

            RovaCenterKey centerKey = manifest.CenterKey;
            if (!IsValidCenterKey(centerKey))
                return;

            RovaBeamKey previousActiveBeam = default;
            bool hadPreviousActiveBeam = hasActiveBeam[manifest.Owner];
            if (hadPreviousActiveBeam)
                previousActiveBeam = activeBeamKeys[manifest.Owner];

            ObserveActiveCenter(centerKey);
            EnsureBeamFence(centerKey);

            int retiredShot = manifest.BeamPresent
                ? manifest.ShotSequence
                : Math.Max(0, manifest.ShotSequence - 1);
            if (retiredShot > 0)
            {
                RovaBeamKey boundaryKey = new RovaBeamKey(
                    centerKey,
                    retiredShot,
                    manifest.BeamPresent
                        ? manifest.ActiveBeamIdentity
                        : 0);
                AdvanceBeamBoundary(
                    boundaryKey,
                    retireAllBoundaryIdentities: !manifest.BeamPresent);
            }

            if (!manifest.BeamPresent
                && hadPreviousActiveBeam
                && previousActiveBeam.Center.Equals(centerKey))
            {
                RetireBeam(previousActiveBeam);
            }

            ClearActiveBeam(manifest.Owner);
            if (manifest.BeamPresent
                && IsValidBeamKey(manifest.BeamKey)
                && manifest.BeamKey.Center.Equals(centerKey)
                && manifest.BeamKey.ShotSequence == manifest.ShotSequence)
            {
                ObserveActiveBeam(manifest.BeamKey);
            }
        }

        internal bool Contains(RovaCenterKey key)
        {
            if (!IsValidCenterKey(key))
                return false;

            int owner = key.Owner;
            if (hasActiveCenter[owner]
                && activeCenterKeys[owner].Equals(key))
            {
                return false;
            }

            if (!hasLatestCenter[owner])
                return false;

            RovaCenterKey latest = latestCenterKeys[owner];
            if (key.Epoch < latest.Epoch)
                return true;
            if (key.Epoch > latest.Epoch)
                return false;

            return retiredCenterEpochThrough[owner] >= key.Epoch
                || !latest.Equals(key);
        }

        internal bool Contains(RovaBeamKey key)
        {
            if (!IsValidBeamKey(key))
                return false;

            int owner = key.Center.Owner;
            if (hasActiveBeam[owner]
                && activeBeamKeys[owner].Equals(key))
            {
                return false;
            }

            if (Contains(key.Center))
                return true;

            if (!hasBeamFence[owner]
                || !beamFenceCenters[owner].Equals(key.Center))
            {
                return false;
            }

            int retiredShot = retiredBeamShotThrough[owner];
            if (key.ShotSequence < retiredShot)
                return true;
            if (key.ShotSequence > retiredShot)
                return false;

            return retireAllBoundaryBeamIdentities[owner]
                || IsBoundaryIdentityRetired(owner, key.BeamIdentity);
        }

        private void AdvanceBeamBoundary(
            RovaBeamKey key,
            bool retireAllBoundaryIdentities)
        {
            int owner = key.Center.Owner;
            if (key.ShotSequence > retiredBeamShotThrough[owner])
            {
                retiredBeamShotThrough[owner] = key.ShotSequence;
                ClearBoundaryIdentities(owner);
                retireAllBoundaryBeamIdentities[owner] = false;
            }

            if (key.ShotSequence == retiredBeamShotThrough[owner])
            {
                if (retireAllBoundaryIdentities)
                {
                    retireAllBoundaryBeamIdentities[owner] = true;
                }
                else
                {
                    SetBoundaryIdentityRetired(owner, key.BeamIdentity);
                }
            }
        }

        private bool EnsureBeamFence(RovaCenterKey centerKey)
        {
            int owner = centerKey.Owner;
            if (!hasBeamFence[owner]
                || centerKey.Epoch > beamFenceCenters[owner].Epoch
                || (centerKey.Epoch == beamFenceCenters[owner].Epoch
                    && !centerKey.Equals(beamFenceCenters[owner])))
            {
                beamFenceCenters[owner] = centerKey;
                hasBeamFence[owner] = true;
                retiredBeamShotThrough[owner] = 0;
                ClearBoundaryIdentities(owner);
                retireAllBoundaryBeamIdentities[owner] = false;
            }

            return beamFenceCenters[owner].Equals(centerKey);
        }

        private void ClearBoundaryIdentity(RovaBeamKey key)
        {
            int owner = key.Center.Owner;
            int wordIndex = GetBeamIdentityWordIndex(
                owner,
                key.BeamIdentity);
            retiredBoundaryBeamIdentities[wordIndex]
                &= ~GetBeamIdentityBit(key.BeamIdentity);
        }

        private void ClearBoundaryIdentities(int owner)
        {
            Array.Clear(
                retiredBoundaryBeamIdentities,
                owner * maximumBeamIdentityWords,
                maximumBeamIdentityWords);
        }

        private void SetBoundaryIdentityRetired(int owner, int beamIdentity)
        {
            int wordIndex = GetBeamIdentityWordIndex(owner, beamIdentity);
            retiredBoundaryBeamIdentities[wordIndex]
                |= GetBeamIdentityBit(beamIdentity);
        }

        private bool IsBoundaryIdentityRetired(int owner, int beamIdentity)
        {
            int wordIndex = GetBeamIdentityWordIndex(owner, beamIdentity);
            return (retiredBoundaryBeamIdentities[wordIndex]
                & GetBeamIdentityBit(beamIdentity)) != 0;
        }

        private int GetBeamIdentityWordIndex(int owner, int beamIdentity)
        {
            return owner * maximumBeamIdentityWords + beamIdentity / 64;
        }

        private static ulong GetBeamIdentityBit(int beamIdentity)
        {
            return 1UL << (beamIdentity % 64);
        }

        private bool IsRetiredCenterInternal(RovaCenterKey key)
        {
            return Contains(key);
        }

        private bool IsValidCenterKey(RovaCenterKey key)
        {
            return key.IsCanonical && IsValidOwner(key.Owner);
        }

        private bool IsValidBeamKey(RovaBeamKey key)
        {
            return key.IsCanonical
                && IsValidOwner(key.Center.Owner)
                && key.BeamIdentity < maximumBeamIdentities;
        }

        private bool IsValidOwner(int owner)
        {
            return owner >= 0 && owner < latestCenterKeys.Length;
        }
    }
}
