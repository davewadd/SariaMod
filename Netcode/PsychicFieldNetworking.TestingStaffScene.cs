using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;

namespace SariaMod.Netcode
{
    public static partial class PsychicFieldNetworking
    {
        internal const byte StaffSceneMessage = 18, StaffSceneCloseMessage = 19, StaffSceneRetireMessage = 20;
        internal static void RequestStaffScene(Vector2 center, int water, int psychic, int rova, int spirits, byte team, int spacing, int damage)
        {
            int owner = Main.myPlayer;
            if ((uint)owner >= Main.maxPlayers) return;
            ulong world = PsychicFieldAuthority.WorldSession; uint session = PsychicFieldAuthority.Session(owner);
            if (world == 0 || session == 0) { if (Main.netMode == NetmodeID.MultiplayerClient) RequestSession(); return; }
            uint sequence = ++staffFieldSequence;
            byte tileEffects = TestingStaffFieldOptions.TileEffects;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            { PsychicFieldAuthority.IssueScene(world, session, owner, sequence, center, water, psychic, rova, spirits, team, spacing, damage, tileEffects); return; }
            var packet = Packet(StaffSceneMessage);
            packet.Write(world); packet.Write(session); packet.Write(sequence);
            packet.Write(center.X); packet.Write(center.Y); packet.Write((ushort)water); packet.Write((ushort)psychic); packet.Write((ushort)rova);
            packet.Write((ushort)spirits); packet.Write(team); packet.Write((ushort)spacing); packet.Write(damage); packet.Write(tileEffects); packet.Send();
        }

        internal static void RequestCloseStaffScene()
        {
            int owner = Main.myPlayer;
            if ((uint)owner >= Main.maxPlayers) return;
            ulong world = PsychicFieldAuthority.WorldSession; uint session = PsychicFieldAuthority.Session(owner);
            if (world == 0 || session == 0) return;
            uint sequence = ++staffFieldSequence;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            { PsychicFieldAuthority.CloseScene(world, session, owner, sequence); return; }
            var packet = Packet(StaffSceneCloseMessage);
            packet.Write(world); packet.Write(session); packet.Write(sequence); packet.Send();
        }

        internal static void PublishStaffRetirement(Projectile p, int generation)
        {
            if (Main.netMode != NetmodeID.Server) return;
            var packet = Packet(StaffSceneRetireMessage);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write((byte)p.owner); packet.Write(p.identity);
            packet.Write(p.type); packet.Write(generation); packet.Send();
        }

        private static bool HandleStaffScenePacket(byte kind, BinaryReader reader, int sender)
        {
            if (kind is not (StaffSceneMessage or StaffSceneCloseMessage or StaffSceneRetireMessage)) return false;
            if (kind == StaffSceneRetireMessage)
            {
                if (Main.netMode != NetmodeID.MultiplayerClient) return true;
                ulong world = reader.ReadUInt64(); int owner = reader.ReadByte(), identity = reader.ReadInt32(), type = reader.ReadInt32(), generation = reader.ReadInt32();
                if (world != PsychicFieldAuthority.WorldSession || generation >= 0) return true;
                foreach (Projectile p in Main.projectile)
                    if (p.active && p.owner == owner && p.identity == identity && p.type == type
                        && p.ModProjectile is ITestingStaffSceneProjectile test && test.TestGeneration == generation)
                        ProjectileOwnershipSafetySystem.KillWithoutVanillaPacket(p);
                return true;
            }
            if (Main.netMode != NetmodeID.Server) return true;
            ulong requestedWorld = reader.ReadUInt64(); uint session = reader.ReadUInt32(), sequence = reader.ReadUInt32();
            if (kind == StaffSceneCloseMessage) PsychicFieldAuthority.CloseScene(requestedWorld, session, sender, sequence);
            else
            {
                Vector2 center = new(reader.ReadSingle(), reader.ReadSingle());
                int water = reader.ReadUInt16(), psychic = reader.ReadUInt16(), rova = reader.ReadUInt16(), spirits = reader.ReadUInt16();
                byte team = reader.ReadByte(); int spacing = reader.ReadUInt16(), damage = reader.ReadInt32();
                byte tileEffects = reader.ReadByte();
                PsychicFieldAuthority.IssueScene(requestedWorld, session, sender, sequence, center, water, psychic, rova, spirits, team, spacing, damage, tileEffects);
            }
            return true;
        }
    }
}
