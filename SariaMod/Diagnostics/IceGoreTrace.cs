using Microsoft.Xna.Framework;
using SariaMod.Gores;
using Terraria;
using Terraria.DataStructures;

namespace SariaMod.Diagnostics
{
    /// <summary>
    /// Bounded, read-only diagnostics for the player-death chilled-gore report.
    /// This records the first few creation paths after a local player death and
    /// does not change gameplay state or suppress any effect.
    /// </summary>
    internal static class IceGoreTrace
    {
        private const ulong TraceWindowTicks = 300;
        private const int MaxEntriesPerDeath = 256;

        private static ulong traceUntilTick = ulong.MaxValue;
        private static int entries;

        internal static void RecordPlayerDeath(Player player)
        {
            if (Main.dedServ)
                return;

            traceUntilTick = Main.GameUpdateCount + TraceWindowTicks;
            entries = 0;
            SariaDebug.LogSilent(
                "IceGoreTrace",
                $"PLAYER_DEATH tick={Main.GameUpdateCount} player={player?.whoAmI ?? -1} " +
                $"netMode={Main.netMode} latch=NpcSlotStaticV1");
        }

        internal static void RecordNPCEvent(string stage, NPC npc, string details)
        {
            if (!TryBeginEntry())
                return;

            SariaDebug.LogSilent(
                "IceGoreTrace",
                $"NPC_EVENT tick={Main.GameUpdateCount} stage={stage} " +
                $"npc={npc?.whoAmI ?? -1} active={npc?.active ?? false} " +
                $"life={npc?.life ?? -1} type={npc?.type ?? -1} " +
                $"chilled={npc != null && FrozenNPCVisualManager.HasChilledGoreEffect(npc.whoAmI)} " +
                $"details={details}");
        }

        internal static void RecordSource(string stage, Vector2 position, string details)
        {
            if (!TryBeginEntry())
                return;

            SariaDebug.LogSilent(
                "IceGoreTrace",
                $"SOURCE_EVENT tick={Main.GameUpdateCount} stage={stage} " +
                $"position={position} details={details}");
        }

        internal static void RecordGoreCreation(
            string stage,
            int goreType,
            Gore gore,
            IEntitySource source)
        {
            if (!TryBeginEntry())
                return;

            SariaDebug.LogSilent(
                "IceGoreTrace",
                $"GORE_CREATED tick={Main.GameUpdateCount} stage={stage} " +
                $"goreType={goreType} position={gore?.position ?? Vector2.Zero} " +
                $"source={source?.GetType().Name ?? "<null>"}");
        }

        private static bool TryBeginEntry()
        {
            if (Main.dedServ
                || Main.GameUpdateCount >= traceUntilTick
                || entries >= MaxEntriesPerDeath)
            {
                return false;
            }

            entries++;
            return true;
        }
    }
}
