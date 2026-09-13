using System;
using SariaMod.Netcode;

namespace SariaMod.Tests
{
    internal static class FirePlayerDamageProtocolTests
    {
        private const int MaximumPlayers = 255;
        private const int MaximumProjectiles = 1000;

        public static int Run()
        {
            int passed = 0;

            void Assert(bool condition, string name)
            {
                if (!condition)
                    throw new InvalidOperationException($"FAILED: {name}");

                passed++;
                Console.WriteLine($"PASS: {name}");
            }

            FirePlayerDamageAttemptHeader Beam(
                FirePlayerDamageKind kind = FirePlayerDamageKind.RovaBeam,
                int target = 1,
                int damage = 100,
                int hitDirection = -1,
                float impulseX = -12f,
                float impulseY = 0f,
                int sourceOwner = 2,
                int sourceHandle = 77)
            {
                return new FirePlayerDamageAttemptHeader(
                    kind,
                    target,
                    damage,
                    hitDirection,
                    impulseX,
                    impulseY,
                    sourceOwner,
                    sourceHandle);
            }

            bool IsValid(FirePlayerDamageAttemptHeader header)
            {
                return FirePlayerDamagePacketPolicy.IsValid(
                    header,
                    MaximumPlayers,
                    MaximumProjectiles);
            }

            Assert(IsValid(Beam()), "valid Rova beam attempt is accepted");
            Assert(
                FirePlayerDamagePacketPolicy.IsExactRecipient(
                    1,
                    1,
                    MaximumPlayers),
                "damage attempt accepts only its exact recipient");
            Assert(
                !FirePlayerDamagePacketPolicy.IsExactRecipient(
                    1,
                    0,
                    MaximumPlayers),
                "damage attempt cannot be redirected to another player");
            Assert(
                !IsValid(Beam(kind: (FirePlayerDamageKind)99)),
                "unknown fire damage source is rejected");
            Assert(
                !IsValid(Beam(target: MaximumPlayers)),
                "out-of-range target is rejected");
            Assert(
                !IsValid(Beam(damage: 0)),
                "non-positive damage is rejected");
            Assert(
                IsValid(Beam(damage: short.MaxValue)),
                "maximum vanilla-network damage is accepted");
            Assert(
                !IsValid(Beam(damage: short.MaxValue + 1)),
                "damage above vanilla PlayerHurt capacity is rejected");
            Assert(
                !IsValid(Beam(hitDirection: 0)),
                "Rova beam attempt requires a beam hit direction");
            Assert(
                !IsValid(Beam(impulseX: float.NaN)),
                "non-finite beam impulse is rejected");
            Assert(
                !IsValid(Beam(impulseX: 12.1f)),
                "oversized beam impulse is rejected");
            Assert(
                !IsValid(Beam(sourceOwner: MaximumPlayers)),
                "Rova beam attempt rejects an invalid source owner");
            Assert(
                !IsValid(Beam(sourceHandle: MaximumProjectiles)),
                "Rova beam attempt rejects an invalid stable source handle");

            FirePlayerDamageAttemptHeader heatedTile =
                new FirePlayerDamageAttemptHeader(
                    FirePlayerDamageKind.HeatedTile,
                    0,
                    40,
                    0,
                    0f,
                    0f,
                    -1,
                    -1);
            Assert(IsValid(heatedTile), "valid heated-tile attempt is accepted");
            Assert(
                !IsValid(new FirePlayerDamageAttemptHeader(
                    FirePlayerDamageKind.HeatedTile,
                    0,
                    40,
                    1,
                    0f,
                    0f,
                    -1,
                    -1)),
                "heated-tile attempt rejects a forged hit direction");
            Assert(
                !IsValid(new FirePlayerDamageAttemptHeader(
                    FirePlayerDamageKind.HeatedTile,
                    0,
                    40,
                    0,
                    1f,
                    0f,
                    -1,
                    -1)),
                "heated-tile attempt rejects a forged impulse");
            Assert(
                !IsValid(new FirePlayerDamageAttemptHeader(
                    FirePlayerDamageKind.HeatedTile,
                    0,
                    40,
                    0,
                    0f,
                    0f,
                    0,
                    77)),
                "heated-tile attempt rejects projectile attribution fields");

            return passed;
        }
    }
}
