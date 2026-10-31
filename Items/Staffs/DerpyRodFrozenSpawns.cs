using System.Collections.Generic;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Let the initial native update create and position every linked part before
    // the normal frozen controller captures the body and starts blocking AI.
    public sealed class DerpyRodFrozenSpawns : ModSystem
    {
        private static readonly List<(NPC Npc, int Type, int Family, int Ticks)> pending = new();

        internal static void Queue(NPC npc, int ticks)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || ticks <= 0 || NpcFrozenController.IsBossFamily(npc))
                return;
            pending.Add((npc, npc.type, npc.GetGlobalNPC<DerpyRodGlobalNPC>().FamilyId, ticks));
        }

        private static bool Matches(NPC npc, int type, int family) => npc.active && npc.life > 0
            && (uint)npc.whoAmI < Main.maxNPCs && ReferenceEquals(Main.npc[npc.whoAmI], npc)
            && npc.type == type && npc.GetGlobalNPC<DerpyRodGlobalNPC>().FamilyId == family;

        internal static int GetPendingTicks(NPC npc)
        {
            foreach (var entry in pending)
                if (ReferenceEquals(entry.Npc, npc) && Matches(npc, entry.Type, entry.Family))
                    return entry.Ticks;
            return 0;
        }

        public override void PostUpdateNPCs()
        {
            if (pending.Count == 0) return;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                int frozen = ModContent.BuffType<EnemyFrozen>();
                foreach (var entry in pending)
                {
                    NPC npc = entry.Npc;
                    if (!Matches(npc, entry.Type, entry.Family) || NpcFrozenController.IsBossFamily(npc)) continue;
                    npc.buffImmune[frozen] = false;
                    npc.AddBuff(frozen, entry.Ticks, quiet: true);
                    if (npc.TryGetGlobalNPC(out FairyGlobalNPC fairy))
                        fairy.SetFreezeInitiator(npc.GetGlobalNPC<DerpyRodGlobalNPC>().OwnerPlayerIndex);
                    npc.netUpdate = true;
                }
                // Send after all parts have their buffs so connected pose capture
                // sees the complete assembly on both sides of the connection.
                if (Main.netMode == NetmodeID.Server)
                    foreach (var entry in pending)
                        if (Matches(entry.Npc, entry.Type, entry.Family))
                            NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, entry.Npc.whoAmI);
            }
            pending.Clear();
        }

        public override void OnWorldLoad() => pending.Clear();
        public override void OnWorldUnload() => pending.Clear();
        public override void Unload() => pending.Clear();
    }
}
