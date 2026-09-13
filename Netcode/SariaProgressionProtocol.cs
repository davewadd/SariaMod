using System;
using System.IO;

namespace SariaMod.Netcode
{
    internal readonly struct SariaProgressionSnapshot
    {
        public readonly byte PlayerIndex;
        public readonly byte Level;
        public readonly int Xp;
        public readonly byte TMPointsUsed;
        public readonly bool Upgrade4;

        public SariaProgressionSnapshot(
            byte playerIndex,
            byte level,
            int xp,
            byte tmPointsUsed,
            bool upgrade4)
        {
            PlayerIndex = playerIndex;
            Level = level;
            Xp = xp;
            TMPointsUsed = tmPointsUsed;
            Upgrade4 = upgrade4;
        }
    }

    internal static class SariaProgressionProtocol
    {
        public const int PayloadBytes = 8;
        public const int MaximumLevel = 6;
        public const int MaximumTMPointsUsed = 13;

        public static SariaProgressionSnapshot Sanitize(
            int playerIndex,
            int level,
            int xp,
            int tmPointsUsed,
            bool upgrade4)
        {
            return new SariaProgressionSnapshot(
                (byte)Math.Clamp(playerIndex, byte.MinValue, byte.MaxValue),
                (byte)Math.Clamp(level, 0, MaximumLevel),
                Math.Max(0, xp),
                (byte)Math.Clamp(tmPointsUsed, 0, MaximumTMPointsUsed),
                upgrade4);
        }

        public static bool IsClientClaimAuthorized(
            int claimedPlayer,
            int sender,
            int maximumPlayers,
            bool senderIsActive)
        {
            return sender >= 0
                && sender < maximumPlayers
                && claimedPlayer == sender
                && senderIsActive;
        }

        public static bool ShouldSendChange(
            bool initialized,
            int level,
            int xp,
            int tmPointsUsed,
            bool upgrade4,
            int lastLevel,
            int lastXp,
            int lastTMPointsUsed,
            bool lastUpgrade4,
            int xpCooldown)
        {
            if (!initialized)
                return true;

            bool importantChange = level != lastLevel
                || tmPointsUsed != lastTMPointsUsed
                || upgrade4 != lastUpgrade4;
            bool xpReady = xp != lastXp && xpCooldown <= 0;
            return importantChange || xpReady;
        }

        public static void WritePayload(
            BinaryWriter writer,
            in SariaProgressionSnapshot snapshot)
        {
            writer.Write(snapshot.PlayerIndex);
            writer.Write(snapshot.Level);
            writer.Write(snapshot.Xp);
            writer.Write(snapshot.TMPointsUsed);
            writer.Write(snapshot.Upgrade4);
        }

        public static bool TryReadPayload(
            BinaryReader reader,
            out SariaProgressionSnapshot snapshot)
        {
            try
            {
                snapshot = Sanitize(
                    reader.ReadByte(),
                    reader.ReadByte(),
                    reader.ReadInt32(),
                    reader.ReadByte(),
                    reader.ReadBoolean());
                return true;
            }
            catch (EndOfStreamException)
            {
                snapshot = default;
                return false;
            }
            catch (IOException)
            {
                snapshot = default;
                return false;
            }
        }
    }
}
