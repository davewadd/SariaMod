using System.IO;
using SariaMod.Items.Strange;
using SariaMod.NPCs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    public static partial class PsychicFieldNetworking
    {
        internal static void SendChangedMarks()
        {
            if (Main.netMode != NetmodeID.Server) return;
            int count = 0;
            for (int i = 0; i < Main.maxNPCs; i++)
                if (Main.npc[i].active && Main.npc[i].GetGlobalNPC<PsychicFieldGlobalNPC>().SummaryDirty) count++;
            if (count == 0) return;
            ModPacket packet = Packet(MarksMessage);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write((ushort)count);
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active) continue;
                var state = npc.GetGlobalNPC<PsychicFieldGlobalNPC>();
                if (!state.SummaryDirty) continue;
                packet.Write((ushort)i); packet.Write(npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime);
                state.WriteSummary(packet); state.MarkSent();
            }
            packet.Send();
        }

        private static void ReceiveMarks(BinaryReader reader)
        {
            ulong world = reader.ReadUInt64(); int count = reader.ReadUInt16();
            if (count > Main.maxNPCs || !PsychicFieldAuthority.AcceptWorld(world)) return;
            System.Span<byte> powers = stackalloc byte[PsychicFieldRules.TeamCount];
            System.Span<ushort> times = stackalloc ushort[PsychicFieldRules.TeamCount];
            for (int i = 0; i < count; i++)
            {
                int slot = reader.ReadUInt16(); uint lifetime = reader.ReadUInt32();
                if (!PsychicFieldGlobalNPC.ReadSummary(reader, powers, times)) return;
                if (slot >= Main.maxNPCs || lifetime == 0) continue;
                NPC npc = Main.npc[slot];
                if (npc.active && npc.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime == lifetime)
                    npc.GetGlobalNPC<PsychicFieldGlobalNPC>().ApplySummary(npc, lifetime, powers, times);
            }
        }
    }
}
