using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    public static partial class PsychicFieldNetworking
    {
        internal const byte PelletHitMessage = 9, PelletGrantMessage = 10, PelletBindMessage = 11,
            PelletFinishMessage = 12, PelletSpentMessage = 13, PelletRetireMessage = 14, StaffPelletsMessage = 15;
        private static uint nextPelletRequest;
        private static ulong lastPelletGrant;
        internal const int MaximumHitBatch = 64;
        private readonly struct PelletHit
        {
            internal readonly uint Stamp, NpcLifetime;
            internal readonly int Identity, Type, NpcIndex;
            internal PelletHit(Projectile source, uint stamp, NPC target)
            {
                Stamp = stamp; Identity = source.identity; Type = source.type;
                NpcIndex = target.whoAmI; NpcLifetime = target.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime;
            }
        }
        private static readonly PelletHit[] hitBatch = new PelletHit[MaximumHitBatch];
        private static int hitBatchCount;
        private static readonly Dictionary<ulong, PsychicPelletGrant> localPellets = new();

        internal static void ResetPellets()
        { nextPelletRequest = 0; lastPelletGrant = 0; localPellets.Clear(); hitBatchCount = 0; Array.Clear(hitBatch, 0, hitBatch.Length); }
        internal static uint NextPelletRequest() { if (++nextPelletRequest == 0) ++nextPelletRequest; return nextPelletRequest; }
        private static ModPacket PelletRequest(byte kind)
        {
            ModPacket packet = Packet(kind);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write(PsychicFieldAuthority.Session(Main.myPlayer));
            packet.Write(NextPelletRequest()); return packet;
        }

        internal static void SendPelletHit(Projectile source, uint stamp, NPC target)
        {
            hitBatch[hitBatchCount++] = new PelletHit(source, stamp, target);
            if (hitBatchCount == MaximumHitBatch) FlushPelletHits();
        }

        internal static void FlushPelletHits()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || hitBatchCount == 0) return;
            ModPacket packet = Packet(PelletHitMessage);
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write(PsychicFieldAuthority.Session(Main.myPlayer));
            WritePelletHits(packet); packet.Send();
        }

        private static void WritePelletHits(BinaryWriter writer)
        {
            writer.Write((byte)hitBatchCount);
            for (int i = 0; i < hitBatchCount; i++)
            {
                PelletHit hit = hitBatch[i];
                writer.Write(NextPelletRequest()); writer.Write(hit.Stamp); writer.Write(hit.Identity); writer.Write(hit.Type);
                writer.Write((ushort)hit.NpcIndex); writer.Write(hit.NpcLifetime); hitBatch[i] = default;
            }
            hitBatchCount = 0;
        }

        internal static void SendStaffPellets(Vector2 position, Vector2 velocity, int damage, float knockback, int count)
        {
            FlushPelletHits();
            ModPacket packet = PelletRequest(StaffPelletsMessage);
            packet.Write(position.X); packet.Write(position.Y); packet.Write(velocity.X); packet.Write(velocity.Y);
            packet.Write(damage); packet.Write(knockback); packet.Write((ushort)Math.Clamp(count, 1, TestingStaffUISystem.MaximumSpawnCount)); packet.Send();
        }

        internal static void SendPelletGrant(PsychicPelletGrant grant)
        {
            ModPacket packet = Packet(PelletGrantMessage);
            var account = grant.Account;
            packet.Write(PsychicFieldAuthority.WorldSession); packet.Write(account.OwnerSession); packet.Write(account.Ticket);
            packet.Write((byte)account.Kind); packet.Write(account.FieldId); packet.Write(account.Damage); packet.Write(account.CanRecover);
            packet.Write(grant.Position.X); packet.Write(grant.Position.Y); packet.Write(grant.Velocity.X); packet.Write(grant.Velocity.Y);
            packet.Write(grant.Knockback); packet.Send(account.Owner);
        }

        internal static void BindPellet(ulong ticket, int identity)
        { ModPacket packet = IdentityPacket(PelletBindMessage, ticket); packet.Write(identity); packet.Send(); }

        internal static void SpendPellet(LocatorPellet pellet)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) IdentityPacket(PelletSpentMessage, pellet.PelletTicket).Send();
            else PsychicPelletAuthority.MarkSpent(pellet.PelletWorld, pellet.PelletSession, pellet.PelletTicket, pellet.Projectile.owner);
        }

        internal static void FinishPellet(LocatorPellet pellet, bool recover)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (localPellets.TryGetValue(pellet.PelletTicket, out var grant)) grant.Spent |= !recover;
                if (recover) NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, pellet.Projectile.whoAmI);
                ModPacket packet = IdentityPacket(PelletFinishMessage, pellet.PelletTicket); packet.Write(recover); packet.Send();
            }
            else PsychicPelletAuthority.Finish(pellet.PelletWorld, pellet.PelletSession, pellet.PelletTicket, pellet.Projectile.owner, recover);
        }

        internal static void SendPelletRetirement(ulong world, PsychicPelletAccount account, bool credit)
        {
            ModPacket packet = Packet(PelletRetireMessage);
            packet.Write(world); packet.Write(account.OwnerSession); packet.Write(account.Ticket);
            packet.Write((byte)account.Owner); packet.Write(credit); packet.Send();
        }

        private static void ReceivePelletRetirement(ulong world, uint session, ulong ticket, int owner, bool credit)
        {
            if (!PsychicFieldAuthority.AcceptWorld(world) || (uint)owner >= Main.maxPlayers) return;
            if (owner == Main.myPlayer && session == PsychicFieldAuthority.Session(owner)
                && localPellets.TryGetValue(ticket, out var grant) && grant.Account.OwnerSession == session)
            {
                localPellets.Remove(ticket);
                if (credit && grant.Account.CanRecover && !grant.Spent) PsychicPelletAuthority.Credit(owner);
            }
            foreach (Projectile p in Main.projectile)
                if (p.active && p.owner == owner && p.ModProjectile is LocatorPellet pellet
                    && pellet.PelletWorld == world && pellet.PelletSession == session && pellet.PelletTicket == ticket)
                    p.active = false;
        }

        private static void ReceivePelletGrant(BinaryReader reader)
        {
            ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); ulong ticket = reader.ReadUInt64();
            var kind = (PsychicPelletKind)reader.ReadByte(); ulong field = reader.ReadUInt64();
            int damage = reader.ReadInt32(); bool recover = reader.ReadBoolean();
            Vector2 position = new(reader.ReadSingle(), reader.ReadSingle()), velocity = new(reader.ReadSingle(), reader.ReadSingle());
            float knockback = reader.ReadSingle();
            if (!PsychicFieldAuthority.AcceptWorld(world) || session == 0 || ticket <= lastPelletGrant || damage <= 0
                || kind > PsychicPelletKind.PsychicBonus || (kind == PsychicPelletKind.FieldExtra ? field == 0 : field != 0)
                || (kind == PsychicPelletKind.Ordinary && recover)
                || !float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(velocity.X)
                || !float.IsFinite(velocity.Y) || !float.IsFinite(knockback)
                || (PsychicFieldAuthority.Session(Main.myPlayer) != 0 && session != PsychicFieldAuthority.Session(Main.myPlayer))) return;
            PsychicFieldAuthority.ReceiveSession(world, session); lastPelletGrant = ticket;
            var grant = new PsychicPelletGrant { Account = new PsychicPelletAccount(ticket, Main.myPlayer, session,
                kind, field, damage, recover, PsychicFieldAuthority.Tick), Position = position, Velocity = velocity, Knockback = knockback };
            bool room = localPellets.Count < PsychicFieldRules.TotalPelletCapacity;
            if (room) localPellets.Add(ticket, grant);
            if (!room || !PsychicPelletAuthority.SpawnLocally(grant))
            {
                ModPacket packet = IdentityPacket(PelletFinishMessage, ticket); packet.Write(false); packet.Send();
            }
        }

        private static bool HandlePelletPacket(byte kind, BinaryReader reader, int sender)
        {
            if (kind < PelletHitMessage || kind > StaffPelletsMessage) return false;
            if (Main.netMode == NetmodeID.Server)
            {
                if (kind == PelletHitMessage)
                {
                    ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); int count = reader.ReadByte();
                    if (count < 1 || count > MaximumHitBatch) return true;
                    for (int i = 0; i < count; i++)
                        PsychicPelletAuthority.HandleHit(world, session, sender, reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadInt32(),
                            reader.ReadInt32(), reader.ReadUInt16(), reader.ReadUInt32());
                }
                else if (kind == StaffPelletsMessage)
                {
                    ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(), sequence = reader.ReadUInt32();
                    PsychicPelletAuthority.HandleStaff(world, session, sender, sequence,
                        new Vector2(reader.ReadSingle(), reader.ReadSingle()), new Vector2(reader.ReadSingle(), reader.ReadSingle()),
                        reader.ReadInt32(), reader.ReadSingle(), reader.ReadUInt16());
                }
                else if (kind == PelletBindMessage || kind == PelletSpentMessage || kind == PelletFinishMessage)
                {
                    ulong world = reader.ReadUInt64(); uint session = reader.ReadUInt32(); ulong ticket = reader.ReadUInt64();
                    if (kind == PelletBindMessage) PsychicPelletAuthority.Bind(world, session, ticket, sender, reader.ReadInt32());
                    else if (kind == PelletSpentMessage) PsychicPelletAuthority.MarkSpent(world, session, ticket, sender);
                    else PsychicPelletAuthority.Finish(world, session, ticket, sender, reader.ReadBoolean());
                }
            }
            else if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (kind == PelletGrantMessage) ReceivePelletGrant(reader);
                else if (kind == PelletRetireMessage)
                    ReceivePelletRetirement(reader.ReadUInt64(), reader.ReadUInt32(), reader.ReadUInt64(), reader.ReadByte(), reader.ReadBoolean());
            }
            return true;
        }
    }
}
