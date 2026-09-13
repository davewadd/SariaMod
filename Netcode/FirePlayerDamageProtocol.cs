using System;

namespace SariaMod.Netcode
{
    public enum FirePlayerDamageKind : byte
    {
        RovaBeam = 1,
        HeatedTile = 2,
    }

    public readonly struct FirePlayerDamageAttemptHeader
    {
        public readonly FirePlayerDamageKind Kind;
        public readonly int TargetPlayer;
        public readonly int Damage;
        public readonly int HitDirection;
        public readonly float ImpulseX;
        public readonly float ImpulseY;
        public readonly int SourceOwner;
        public readonly int SourceProjectileHandle;

        public FirePlayerDamageAttemptHeader(
            FirePlayerDamageKind kind,
            int targetPlayer,
            int damage,
            int hitDirection,
            float impulseX,
            float impulseY,
            int sourceOwner,
            int sourceProjectileHandle)
        {
            Kind = kind;
            TargetPlayer = targetPlayer;
            Damage = damage;
            HitDirection = hitDirection;
            ImpulseX = impulseX;
            ImpulseY = impulseY;
            SourceOwner = sourceOwner;
            SourceProjectileHandle = sourceProjectileHandle;
        }
    }

    public static class FirePlayerDamagePacketPolicy
    {
        private const float MaximumBeamImpulse = 12.01f;

        public static bool IsValid(
            FirePlayerDamageAttemptHeader header,
            int maximumPlayers,
            int maximumProjectiles)
        {
            if (maximumPlayers <= 0
                || header.TargetPlayer < 0
                || header.TargetPlayer >= maximumPlayers
                || header.Damage <= 0
                || header.Damage > short.MaxValue
                || header.HitDirection < -1
                || header.HitDirection > 1
                || !IsFinite(header.ImpulseX)
                || !IsFinite(header.ImpulseY))
            {
                return false;
            }

            switch (header.Kind)
            {
                case FirePlayerDamageKind.RovaBeam:
                    if (header.HitDirection == 0)
                        return false;

                    if (maximumProjectiles <= 0
                        || header.SourceOwner < 0
                        || header.SourceOwner >= maximumPlayers
                        || header.SourceProjectileHandle < 0
                        || header.SourceProjectileHandle >= maximumProjectiles)
                    {
                        return false;
                    }

                    float impulseLengthSquared =
                        header.ImpulseX * header.ImpulseX
                        + header.ImpulseY * header.ImpulseY;
                    return impulseLengthSquared
                        <= MaximumBeamImpulse * MaximumBeamImpulse;

                case FirePlayerDamageKind.HeatedTile:
                    return header.HitDirection == 0
                        && header.ImpulseX == 0f
                        && header.ImpulseY == 0f
                        && header.SourceOwner == -1
                        && header.SourceProjectileHandle == -1;

                default:
                    return false;
            }
        }

        public static bool IsExactRecipient(
            int targetPlayer,
            int localPlayer,
            int maximumPlayers)
        {
            return maximumPlayers > 0
                && targetPlayer >= 0
                && targetPlayer < maximumPlayers
                && localPlayer >= 0
                && localPlayer < maximumPlayers
                && targetPlayer == localPlayer;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
