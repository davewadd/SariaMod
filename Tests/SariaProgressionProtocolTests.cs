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
                SariaProgressionProtocol.Sanitize(1, 5, 12345, 9, true);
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
                "progression payload has fixed eight-byte layout");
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
                        && decoded.Upgrade4,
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

            int xp = 0;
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
