using System;
using Terraria;
using Terraria.ID;
using Terraria.Localization;

namespace SariaMod
{
    public sealed partial class NpcFrozenController
    {
        private static readonly NPC[] pendingFrozenSnapshots = new NPC[Main.maxNPCs];
        private static bool updatingFrozenNPCs;
        private static bool hasPendingFrozenSnapshots;
        private static int receivedSnapshotDiagnostics;

        private static void ClearFrozenSynchronization()
        {
            Array.Clear(pendingFrozenSnapshots, 0, pendingFrozenSnapshots.Length);
            updatingFrozenNPCs = false;
            hasPendingFrozenSnapshots = false;
            receivedSnapshotDiagnostics = 0;
        }

        private static void QueueFrozenSnapshot(NPC npc)
        {
            if (Main.netMode == NetmodeID.Server && IsLive(npc))
            {
                pendingFrozenSnapshots[npc.whoAmI] = npc;
                hasPendingFrozenSnapshots = true;
            }
        }

        private static void SendCompletedFrozenSnapshot(On.Terraria.NetMessage.orig_SendData original,
            int type, int remote, int ignore, NetworkText text, int number, float number2,
            float number3, float number4, int number5, int number6, int number7)
        {
            // UpdateNetworkCode runs inside each NPC update, before our final
            // whole-body physics. Delay those broadcasts, retaining vanilla's
            // update frequency, and send the finished pose to the owner as well.
            if (Main.netMode == NetmodeID.Server && updatingFrozenNPCs
                && type == MessageID.SyncNPC && remote == -1 && ignore == -1
                && (uint)number < Main.maxNPCs && IsLive(Main.npc[number])
                && (HasFrozenEffect(Main.npc[number]) || states[number] != null))
            {
                QueueFrozenSnapshot(Main.npc[number]);
                return;
            }
            original(type, remote, ignore, text, number, number2, number3, number4, number5, number6, number7);
        }

        private static void FlushFrozenSnapshots()
        {
            if (!hasPendingFrozenSnapshots) return;
            hasPendingFrozenSnapshots = false;
            for (int i = 0; i < pendingFrozenSnapshots.Length; i++)
            {
                NPC npc = pendingFrozenSnapshots[i];
                pendingFrozenSnapshots[i] = null;
                if (Main.netMode != NetmodeID.Server || !IsLive(npc)) continue;
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, i);
                npc.netUpdate = npc.netUpdate2 = false;
            }
        }

        private static void LogFrozenSnapshot(State state, RemotePose pose)
        {
            if (receivedSnapshotDiagnostics++ >= 24) return;
            ownerMod?.Logger.Info($"[FrozenSync] NPC={state.Npc.whoAmI} type={state.Type} " +
                $"lifetime={state.Npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime} " +
                $"remnant={pose.Remnant} group={pose.GroupId} members={pose.GroupMembers} " +
                $"age={pose.MotionAge} velocity={pose.MotionVelocity} position={state.Npc.position} offset={state.RootOffset}.");
        }
    }
}
