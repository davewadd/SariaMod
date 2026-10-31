using System;
using System.IO;
using SariaMod.Netcode;

namespace SariaMod.Tests
{
    internal static class SariaProgressionProtocolTests
    {
        private static int passed;

        private static void Assert(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException($"FAILED: {name}");

            passed++;
            Console.WriteLine($"PASS: {name}");
        }

        public static int Run()
        {
            passed = 0;

            SariaProgressionSnapshot source =
                SariaProgressionProtocol.Sanitize(1, 5, 12345, 9, true, true, true, true, true, 50);
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(
                stream,
                System.Text.Encoding.UTF8,
                leaveOpen: true))
            {
                SariaProgressionProtocol.WritePayload(writer, in source);
            }

            Assert(
                stream.Length == SariaProgressionProtocol.PayloadBytes,
                "progression payload has fixed twelve-byte layout");
            stream.Position = 0;
            using (BinaryReader reader = new BinaryReader(
                stream,
                System.Text.Encoding.UTF8,
                leaveOpen: true))
            {
                Assert(
                    SariaProgressionProtocol.TryReadPayload(
                        reader,
                        out SariaProgressionSnapshot decoded),
                    "progression payload decodes");
                Assert(
                    decoded.PlayerIndex == 1
                        && decoded.Level == 5
                        && decoded.Xp == 12345
                        && decoded.TMPointsUsed == 9
                        && decoded.Upgrade4 && decoded.Upgrade7 && decoded.Upgrade9
                        && decoded.Upgrade5 && decoded.Upgrade6 && decoded.StoredPower == 50,
                    "progression payload round-trips every field");
            }

            byte[] payload = stream.ToArray();
            for (int length = 0; length < payload.Length; length++)
            {
                using MemoryStream truncated = new MemoryStream(payload, 0, length);
                using BinaryReader truncatedReader = new BinaryReader(truncated);
                Assert(
                    !SariaProgressionProtocol.TryReadPayload(
                        truncatedReader,
                        out SariaProgressionSnapshot _),
                    $"truncated progression payload length {length} is rejected");
            }

            SariaProgressionSnapshot sanitized =
                SariaProgressionProtocol.Sanitize(999, -3, -20, 99, false);
            Assert(
                sanitized.PlayerIndex == byte.MaxValue
                    && sanitized.Level == 0
                    && sanitized.Xp == 0
                    && sanitized.TMPointsUsed
                        == SariaProgressionProtocol.MaximumTMPointsUsed,
                "progression values are sanitized to protocol bounds");
            Assert(SariaProgressionProtocol.Sanitize(0, 0, 0, 0, false, storedPower: -1).StoredPower == 0
                && SariaProgressionProtocol.Sanitize(0, 0, 0, 0, false, storedPower: 99).StoredPower == 99,
                "stored power rejects negatives and preserves existing positive overflow");
            foreach (int stored in new[] { 51, 70, 73, 80, 1000, int.MaxValue })
            {
                using var overflowStream = new MemoryStream();
                using var overflowWriter = new BinaryWriter(overflowStream, System.Text.Encoding.UTF8, true);
                var overflow = SariaProgressionProtocol.Sanitize(0, 0, 0, 0, false, storedPower: stored);
                SariaProgressionProtocol.WritePayload(overflowWriter, in overflow); overflowStream.Position = 0;
                using var overflowReader = new BinaryReader(overflowStream);
                Assert(SariaProgressionProtocol.TryReadPayload(overflowReader, out var decoded) && decoded.StoredPower == stored,
                    "stored overflow roundtrips unchanged at " + stored);
            }

            Assert(
                SariaProgressionProtocol.IsClientClaimAuthorized(1, 1, 255, true),
                "active client may author its own progression");
            Assert(
                !SariaProgressionProtocol.IsClientClaimAuthorized(0, 1, 255, true),
                "client cannot author another player's progression");
            Assert(
                !SariaProgressionProtocol.IsClientClaimAuthorized(1, -1, 255, true)
                    && !SariaProgressionProtocol.IsClientClaimAuthorized(255, 255, 255, true)
                    && !SariaProgressionProtocol.IsClientClaimAuthorized(1, 1, 255, false),
                "invalid or inactive senders are rejected");

            Assert(
                SariaProgressionProtocol.ShouldSendChange(
                    false, 0, 0, 0, false, 0, 0, 0, false, 30),
                "uninitialized progression sends immediately");
            Assert(
                SariaProgressionProtocol.ShouldSendChange(
                    true, 2, 100, 1, false, 1, 100, 1, false, 29),
                "level changes bypass XP cooldown");
            Assert(
                SariaProgressionProtocol.ShouldSendChange(
                    true, 1, 101, 1, false, 1, 100, 1, false, 0)
                    && !SariaProgressionProtocol.ShouldSendChange(
                        true, 1, 101, 1, false, 1, 100, 1, false, 1),
                "XP-only changes wait for cooldown then send");
            Assert(
                SariaProgressionProtocol.ShouldSendChange(
                    true, 1, 100, 1, true, 1, 100, 1, false, 29),
                "server-relevant Upgrade4 changes send immediately");
            Assert(SariaProgressionProtocol.ShouldSendChange(
                true, 1, 100, 1, false, 1, 100, 1, false, 29, upgrade7: true),
                "Ice Burst freeze upgrade sends immediately");
            Assert(SariaProgressionProtocol.ShouldSendChange(
                true, 1, 100, 1, false, 1, 100, 1, false, 29, upgrade9: true),
                "freeze bubble upgrade sends immediately");
            Assert(SariaProgressionProtocol.ShouldSendChange(
                true, 1, 100, 1, false, 1, 100, 1, false, 29, upgrade5: true),
                "psychic pellet-count upgrade sends immediately");
            Assert(SariaProgressionProtocol.ShouldSendChange(
                true, 1, 100, 1, false, 1, 100, 1, false, 29, upgrade6: true),
                "psychic collateral upgrade sends immediately");

            int xp = 0;
            Assert(SariaProgressionProtocol.ShouldSendChange(
                true, 1, 100, 1, false, 1, 100, 1, false, 29, storedPower: 17, lastStoredPower: 18)
                && !SariaProgressionProtocol.ShouldSendChange(
                    true, 1, 100, 1, false, 1, 100, 1, false, 29, storedPower: 17, lastStoredPower: 17),
                "stored power changes bypass the XP cooldown and unchanged reserves stay quiet");
            int lastXp = 0;
            int cooldown = 30;
            int sends = 0;
            for (int tick = 1; tick <= 120; tick++)
            {
                xp++;
                if (cooldown > 0)
                    cooldown--;
                if (SariaProgressionProtocol.ShouldSendChange(
                    true, 1, xp, 0, false, 1, lastXp, 0, false, cooldown))
                {
                    sends++;
                    lastXp = xp;
                    cooldown = 30;
                }
            }
            Assert(
                sends == 4,
                "continuous XP awards coalesce to two snapshots per second");

            return passed;
        }
    }
}
