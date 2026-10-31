using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Strange;

namespace SariaMod.Netcode
{
    public static partial class PsychicFieldNetworking
    {
        public const byte PacketId = 253;
        internal const byte SummonMessage = 0, GrantMessage = 1, SessionMessage = 2,
            SessionRequestMessage = 3, BindMessage = 4, DismissMessage = 5, CancelMessage = 6,
            MarksMessage = 7, RetireMessage = 8;
        private static ulong lastGrantWorld, lastGrantId;

        private static ModPacket Packet(byte kind)
        {
            ModPacket packet = SariaMod.Instance.GetPacket();
            packet.Write(PacketId); packet.Write(kind);
            return packet;
        }

        public static void RequestFieldSummon(Projectile sariaProjectile, Projectile chargeProjectile, Vector2 fieldPosition)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                return;
            }

            ModPacket packet = Packet(SummonMessage);
            packet.Write(sariaProjectile.identity);
            packet.Write(chargeProjectile.identity);
            packet.Write(fieldPosition.X);
            packet.Write(fieldPosition.Y);
            packet.Send();
        }

        internal static void RequestSession() => Packet(SessionRequestMessage).Send();

        internal static void SendSession(int owner)
        {
            if (Main.netMode != NetmodeID.Server || (uint)owner >= Main.maxPlayers) return;
            uint session = PsychicFieldAuthority.Session(owner);
            if (session == 0) return;
            ModPacket packet = Packet(SessionMessage);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write(session); packet.Send(owner);
        }

        internal static void SendGrant(PsychicFieldGrant grant)
        {
            ModPacket packet = Packet(GrantMessage);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write(grant.Session);
            packet.Write(grant.Id); packet.Write(grant.SariaIdentity); packet.Write(grant.Damage);
            packet.Write(grant.Position.X); packet.Write(grant.Position.Y); grant.Test.Write(packet); packet.Send(grant.Owner);
        }

        internal static void SendBinding(ulong id, int identity)
        {
            ModPacket packet = IdentityPacket(BindMessage, id);
            packet.Write(identity); packet.Send();
        }

        private static ModPacket IdentityPacket(byte kind, ulong id)
        {
            ModPacket packet = Packet(kind);
            packet.Write(PsychicFieldAuthority.WorldSession);
            packet.Write(PsychicFieldAuthority.Session(Main.myPlayer)); packet.Write(id);
            return packet;
        }

        internal static void RequestDismiss(PsychicFieldProjectile field)
        {
            if (field.Projectile.owner != Main.myPlayer) return;
            if (Main.netMode == NetmodeID.MultiplayerClient) IdentityPacket(DismissMessage, field.FieldId).Send();
            else PsychicFieldAuthority.Dismiss(field.FieldWorld, field.OwnerSession, field.FieldId, field.Projectile.owner);
        }

        internal static void SendRetirement(ulong world, uint session, ulong id)
        {
            if (Main.netMode != NetmodeID.Server) return;
            ModPacket packet = Packet(RetireMessage);
            packet.Write(world); packet.Write(session); packet.Write(id); packet.Send();
        }

        internal static void RetireLocally(ulong world, uint session, ulong id)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || !PsychicFieldAuthority.AcceptWorld(world)) return;
            foreach (Projectile projectile in Main.projectile)
                if (projectile.active && projectile.ModProjectile is PsychicFieldProjectile field
                    && field.FieldWorld == world && field.OwnerSession == session && field.FieldId == id)
                {
                    PsychicFieldDrawSystem.CaptureRetirement(field);
                    projectile.active = false;
                    PsychicFieldSystem.InvalidateFields();
                }
        }

        public static void HandlePacket(BinaryReader reader, int whoAmI)
        {
            try
            {
                byte kind = reader.ReadByte();
                if (HandleStaffScenePacket(kind, reader, whoAmI)) return;
                if (HandleStaffFieldsPacket(kind, reader, whoAmI)) return;
                if (HandlePelletPacket(kind, reader, whoAmI)) return;
                if (Main.netMode == NetmodeID.Server)
                {
                    if ((uint)whoAmI >= Main.maxPlayers || !Main.player[whoAmI].active) return;
                    if (kind == SummonMessage)
                        PsychicFieldSystem.TrySummonFieldFromNetwork(whoAmI, reader.ReadInt32(), reader.ReadInt32(),
                            new Vector2(reader.ReadSingle(), reader.ReadSingle()));
                    else if (kind == SessionRequestMessage) SendSession(whoAmI);
                    else if (kind == BindMessage || kind == DismissMessage || kind == CancelMessage)
                    {
                        ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); ulong id = reader.ReadUInt64();
                        if (kind == BindMessage) PsychicFieldAuthority.Bind(world, session, id, whoAmI, reader.ReadInt32());
                        else PsychicFieldAuthority.Dismiss(world, session, id, whoAmI);
                    }
                    return;
                }
                if (Main.netMode != NetmodeID.MultiplayerClient) return;
                if (kind == SessionMessage)
                    PsychicFieldAuthority.ReceiveSession(reader.ReadUInt64(), reader.ReadUInt32());
                else if (kind == GrantMessage)
                {
                    ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); ulong id = reader.ReadUInt64();
                    int saria = reader.ReadInt32(), damage = reader.ReadInt32();
                    Vector2 position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    PsychicFieldTestSettings test = PsychicFieldTestSettings.Read(reader);
                    if (id == 0 || session == 0 || damage <= 0 || !float.IsFinite(position.X) || !float.IsFinite(position.Y)
                        || !test.Valid
                        || !PsychicFieldAuthority.AcceptWorld(world) || (lastGrantWorld == world && id <= lastGrantId)) return;
                    if (PsychicFieldAuthority.Session(Main.myPlayer) != 0
                        && PsychicFieldAuthority.Session(Main.myPlayer) != session) return;
                    PsychicFieldAuthority.ReceiveSession(world, session);
                    lastGrantWorld = world; lastGrantId = id;
                    var grant = new PsychicFieldGrant { Id = id, Session = session, Owner = Main.myPlayer,
                        CreatedTick = PsychicFieldAuthority.Tick, SariaIdentity = saria, Damage = damage, Position = position, Test = test };
                    if (!PsychicFieldAuthority.SpawnLocally(grant)) IdentityPacket(CancelMessage, id).Send();
                    else Terraria.Audio.SoundEngine.PlaySound(SoundID.DD2_EtherianPortalSpawnEnemy, position);
                }
                else if (kind == MarksMessage) ReceiveMarks(reader);
                else if (kind == RetireMessage) RetireLocally(reader.ReadUInt64(), reader.ReadUInt32(), reader.ReadUInt64());
            }
            catch (EndOfStreamException) { }
        }
    }
}
