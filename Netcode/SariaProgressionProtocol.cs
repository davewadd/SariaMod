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
        public readonly bool Upgrade7;
        public readonly bool Upgrade9;
        public readonly bool Upgrade5;
        public readonly bool Upgrade6;
        public readonly int StoredPower;

        public SariaProgressionSnapshot(
            byte playerIndex,
            byte level,
            int xp,
            byte tmPointsUsed,
            bool upgrade4, bool upgrade7 = false, bool upgrade9 = false, bool upgrade5 = false, bool upgrade6 = false,
            int storedPower = 0)
        {
            PlayerIndex = playerIndex;
            Level = level;
            Xp = xp;
            TMPointsUsed = tmPointsUsed;
            Upgrade4 = upgrade4;
            Upgrade7 = upgrade7;
            Upgrade9 = upgrade9;
            Upgrade5 = upgrade5;
            Upgrade6 = upgrade6;
            StoredPower = storedPower;
        }
    }

    internal static class SariaProgressionProtocol
    {
        public const int PayloadBytes = 12;
        public const int MaximumLevel = 6;
        public const int MaximumTMPointsUsed = 13;
        public const int MaximumStoredPower = 50;

        public static SariaProgressionSnapshot Sanitize(
            int playerIndex,
            int level,
            int xp,
            int tmPointsUsed,
            bool upgrade4, bool upgrade7 = false, bool upgrade9 = false, bool upgrade5 = false, bool upgrade6 = false,
            int storedPower = 0)
        {
            return new SariaProgressionSnapshot(
                (byte)Math.Clamp(playerIndex, byte.MinValue, byte.MaxValue),
                (byte)Math.Clamp(level, 0, MaximumLevel),
                Math.Max(0, xp),
                (byte)Math.Clamp(tmPointsUsed, 0, MaximumTMPointsUsed),
                upgrade4, upgrade7, upgrade9, upgrade5, upgrade6,
                Math.Max(0, storedPower));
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
            int xpCooldown, bool upgrade7 = false, bool upgrade9 = false,
            bool lastUpgrade7 = false, bool lastUpgrade9 = false,
            bool upgrade5 = false, bool upgrade6 = false, bool lastUpgrade5 = false, bool lastUpgrade6 = false,
            int storedPower = 0, int lastStoredPower = 0)
        {
            if (!initialized)
                return true;

            bool importantChange = level != lastLevel
                || tmPointsUsed != lastTMPointsUsed
                || upgrade4 != lastUpgrade4 || upgrade7 != lastUpgrade7 || upgrade9 != lastUpgrade9
                || upgrade5 != lastUpgrade5 || upgrade6 != lastUpgrade6
                || storedPower != lastStoredPower;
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
            writer.Write((byte)((snapshot.Upgrade4 ? 1 : 0) | (snapshot.Upgrade7 ? 2 : 0) | (snapshot.Upgrade9 ? 4 : 0) | (snapshot.Upgrade5 ? 8 : 0) | (snapshot.Upgrade6 ? 16 : 0)));
            writer.Write(snapshot.StoredPower);
        }

        public static bool TryReadPayload(
            BinaryReader reader,
            out SariaProgressionSnapshot snapshot)
        {
            try
            {
                int player = reader.ReadByte(), level = reader.ReadByte(), xp = reader.ReadInt32(), points = reader.ReadByte();
                byte upgrades = reader.ReadByte();
                int storedPower = reader.ReadInt32();
                snapshot = Sanitize(player, level, xp, points,
                    (upgrades & 1) != 0, (upgrades & 2) != 0, (upgrades & 4) != 0, (upgrades & 8) != 0, (upgrades & 16) != 0,
                    storedPower);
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
