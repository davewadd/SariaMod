using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;

namespace SariaMod.Netcode
{
    public static partial class PsychicFieldNetworking
    {
        internal const byte StaffFieldsMessage = 16, StaffFieldsCloseMessage = 17, StaffFieldsEffectsMessage = 21;
        private static uint staffFieldSequence;
        internal static void ResetStaffFields() => staffFieldSequence = 0;
        internal static void RequestStaffFields(Vector2 center, int count, int spirits, byte team, int spacing, int damage)
        {
            int owner = Main.myPlayer;
            if ((uint)owner >= Main.maxPlayers) return;
            ulong world = PsychicFieldAuthority.WorldSession; uint session = PsychicFieldAuthority.Session(owner);
            if (world == 0 || session == 0) { if (Main.netMode == NetmodeID.MultiplayerClient) RequestSession(); return; }
            uint sequence = ++staffFieldSequence;
            byte tileEffects = TestingStaffFieldOptions.TileEffects;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            { PsychicFieldAuthority.IssueTest(world, session, owner, sequence, center, damage, count, spirits, team, spacing, tileEffects); return; }
            var packet = Packet(StaffFieldsMessage);
            packet.Write(world); packet.Write(session); packet.Write(sequence);
            packet.Write(center.X); packet.Write(center.Y); packet.Write(damage);
            packet.Write((ushort)count); packet.Write((ushort)spirits); packet.Write(team); packet.Write((ushort)spacing);
            packet.Write(tileEffects); packet.Send();
        }

        // Changes the tile effects of this player's placed test barriers.
        internal static void RequestStaffFieldEffects(byte tileEffects)
        {
            int owner = Main.myPlayer;
            if ((uint)owner >= Main.maxPlayers) return;
            ulong world = PsychicFieldAuthority.WorldSession; uint session = PsychicFieldAuthority.Session(owner);
            if (world == 0 || session == 0) return;
            uint sequence = ++staffFieldSequence;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            { PsychicFieldAuthority.SetTestTileEffects(world, session, owner, sequence, tileEffects); return; }
            var packet = Packet(StaffFieldsEffectsMessage);
            packet.Write(world); packet.Write(session); packet.Write(sequence); packet.Write(tileEffects); packet.Send();
        }

        internal static void RequestCloseStaffFields(int count)
        {
            int owner = Main.myPlayer;
            if ((uint)owner >= Main.maxPlayers) return;
            ulong world = PsychicFieldAuthority.WorldSession; uint session = PsychicFieldAuthority.Session(owner);
            if (world == 0 || session == 0) return;
            uint sequence = ++staffFieldSequence;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            { PsychicFieldAuthority.CloseTest(world, session, owner, sequence, count); return; }
            var packet = Packet(StaffFieldsCloseMessage);
            packet.Write(world); packet.Write(session); packet.Write(sequence); packet.Write((ushort)count); packet.Send();
        }

        private static bool HandleStaffFieldsPacket(byte kind, BinaryReader reader, int sender)
        {
            if (kind != StaffFieldsMessage && kind != StaffFieldsCloseMessage && kind != StaffFieldsEffectsMessage) return false;
            if (Main.netMode != NetmodeID.Server) return true;
            ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(), sequence = reader.ReadUInt32();
            if (kind == StaffFieldsCloseMessage)
                PsychicFieldAuthority.CloseTest(world, session, sender, sequence, reader.ReadUInt16());
            else if (kind == StaffFieldsEffectsMessage)
                PsychicFieldAuthority.SetTestTileEffects(world, session, sender, sequence, reader.ReadByte());
            else
            {
                Vector2 center = new(reader.ReadSingle(), reader.ReadSingle()); int damage = reader.ReadInt32();
                int count = reader.ReadUInt16(), spirits = reader.ReadUInt16(); byte team = reader.ReadByte(); int spacing = reader.ReadUInt16();
                byte tileEffects = reader.ReadByte();
                PsychicFieldAuthority.IssueTest(world, session, sender, sequence, center, damage, count, spirits, team, spacing, tileEffects);
            }
            return true;
        }
    }
}
