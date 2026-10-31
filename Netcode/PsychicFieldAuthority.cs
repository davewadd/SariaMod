using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal sealed class PsychicFieldGrant
    {
        internal ulong Id;
        internal ulong LinkGroupId;
        internal byte LinkMemberCount;
        internal byte VisualLayout = byte.MaxValue;
        internal int Owner, SariaIdentity, Damage;
        internal uint Session, CreatedTick;
        internal Vector2 Position;
        internal int Identity = -1;
        internal Projectile Field;
        internal bool Dirty;
        internal PsychicFieldTestSettings Test;
    }

    internal static partial class PsychicFieldAuthority
    {
        private static readonly Dictionary<ulong, PsychicFieldGrant> fields = new();
        private static readonly Dictionary<long, ulong> identities = new();
        private static readonly List<ulong> retiredFields = new();
        private static readonly uint[] sessions = new uint[Main.maxPlayers];
        private static readonly Player[] connectedPlayers = new Player[Main.maxPlayers];
        private static readonly object[] connections = new object[Main.maxPlayers];
        private static ulong nextFieldId;
        private static uint nextSession;
        private static PsychicFieldGrant spawning;
        internal static ulong WorldSession { get; private set; }
        internal static uint Tick => unchecked((uint)Main.GameUpdateCount);
        private static long IdentityKey(int owner, int identity) => ((long)owner << 32) | (uint)identity;

        internal static void Reset(bool createWorld)
        {
            fields.Clear(); identities.Clear(); retiredFields.Clear();
            Array.Clear(sessions, 0, sessions.Length);
            Array.Clear(connectedPlayers, 0, connectedPlayers.Length);
            Array.Clear(connections, 0, connections.Length);
            spawning = null; nextFieldId = 0; nextSession = 0;
            ResetStaffFields();
            WorldSession = createWorld ? BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) | 1UL : 0;
            PsychicFieldSystem.ResetRuntime();
            PsychicPelletAuthority.Reset(WorldSession);
        }

        internal static bool AcceptWorld(ulong world)
        {
            if (world == 0) return false;
            if (WorldSession == 0 && Main.netMode == NetmodeID.MultiplayerClient) WorldSession = world;
            return world == WorldSession;
        }

        internal static uint Session(int owner)
        {
            if ((uint)owner >= Main.maxPlayers) return 0;
            if (Main.netMode != NetmodeID.MultiplayerClient && sessions[owner] != 0)
            {
                object connection = Main.netMode == NetmodeID.Server ? Netplay.Clients[owner]?.Socket : Main.player[owner];
                if (!Main.player[owner].active || !ReferenceEquals(connectedPlayers[owner], Main.player[owner])
                    || !ReferenceEquals(connections[owner], connection))
                { sessions[owner] = 0; connectedPlayers[owner] = null; connections[owner] = null; }
            }
            if (Main.netMode != NetmodeID.MultiplayerClient && sessions[owner] == 0
                && Main.player[owner].active)
            {
                if (WorldSession == 0) Reset(true);
                sessions[owner] = ++nextSession;
                if (sessions[owner] == 0) sessions[owner] = ++nextSession;
                connectedPlayers[owner] = Main.player[owner];
                connections[owner] = Main.netMode == NetmodeID.Server ? Netplay.Clients[owner]?.Socket : Main.player[owner];
            }
            return sessions[owner];
        }

        internal static void ReceiveSession(ulong world, uint session)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && session != 0 && AcceptWorld(world)
                && (uint)Main.myPlayer < Main.maxPlayers) sessions[Main.myPlayer] = session;
        }

        internal static bool IsCurrent(ulong world, int owner, uint session)
            => world != 0 && world == WorldSession && (uint)owner < Main.maxPlayers
                && session != 0 && session == Session(owner) && Main.player[owner].active && !Main.player[owner].dead;

        internal static void Update()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            if (WorldSession == 0) Reset(true);
            for (int owner = 0; owner < Main.maxPlayers; owner++)
            {
                Player player = Main.player[owner];
                object connection = Main.netMode == NetmodeID.Server ? Netplay.Clients[owner]?.Socket : player;
                if (!player.active || (connectedPlayers[owner] != null && (!ReferenceEquals(connectedPlayers[owner], player)
                    || !ReferenceEquals(connections[owner], connection))))
                { sessions[owner] = 0; connectedPlayers[owner] = null; connections[owner] = null; }
                if (player.active && sessions[owner] == 0)
                {
                    Session(owner);
                    if (Main.netMode == NetmodeID.Server) PsychicFieldNetworking.SendSession(owner);
                }
            }
            retiredFields.Clear();
            foreach (var pair in fields)
            {
                PsychicFieldGrant field = pair.Value;
                if (!IsCurrent(WorldSession, field.Owner, field.Session)
                    || (field.Field == null ? unchecked(Tick - field.CreatedTick) >= PsychicFieldRules.ReservationLifetime
                        : !IsExactField(field))) retiredFields.Add(pair.Key);
            }
            foreach (ulong id in retiredFields) Retire(id);
        }

        private static bool IsExactField(PsychicFieldGrant grant)
            => grant.Field != null && grant.Field.active
                && (uint)grant.Field.whoAmI < Main.maxProjectiles
                && ReferenceEquals(Main.projectile[grant.Field.whoAmI], grant.Field)
                && grant.Field.owner == grant.Owner && grant.Field.identity == grant.Identity
                && grant.Field.ModProjectile is PsychicFieldProjectile field && field.FieldId == grant.Id;

        internal static bool IsLiveField(ulong id, byte team)
            => fields.TryGetValue(id, out var field) && IsExactField(field)
                && IsCurrent(WorldSession, field.Owner, field.Session) && PsychicFieldSystem.GetFieldTeam(field.Field) == team;

        internal static bool Issue(Projectile saria, Vector2 position, int maximumFields)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || maximumFields < 1
                || !float.IsFinite(position.X) || !float.IsFinite(position.Y)
                || position.X < 0f || position.Y < 0f || position.X >= Main.maxTilesX * 16f
                || position.Y >= Main.maxTilesY * 16f) return false;
            Update();
            int owner = saria.owner;
            uint session = Session(owner);
            if (session == 0) return false;
            while (CountOwned(owner) >= maximumFields)
            {
                ulong oldest = ulong.MaxValue;
                foreach (var pair in fields) if (pair.Value.Owner == owner && !pair.Value.Test.IsTest && pair.Key < oldest) oldest = pair.Key;
                if (oldest == ulong.MaxValue) return false;
                Retire(oldest);
            }
            if (fields.Count >= Main.maxProjectiles || nextFieldId == ulong.MaxValue) return false;
            var grant = new PsychicFieldGrant { Id = ++nextFieldId, Owner = owner, Session = session,
                CreatedTick = Tick, SariaIdentity = saria.identity, Damage = Math.Max(1, saria.damage), Position = position };
            fields.Add(grant.Id, grant);
            if (Main.netMode == NetmodeID.Server) PsychicFieldNetworking.SendGrant(grant);
            else if (!SpawnLocally(grant)) { Retire(grant.Id); return false; }
            return true;
        }

        private static int CountOwned(int owner)
        {
            int count = 0;
            foreach (var pair in fields) if (pair.Value.Owner == owner && !pair.Value.Test.IsTest) count++;
            return count;
        }

        internal static bool SpawnLocally(PsychicFieldGrant grant)
        {
            if (Main.netMode == NetmodeID.Server || grant.Owner != Main.myPlayer) return false;
            if (grant.Test.IsTest && TestingStaffUISystem.GetAvailableSpawnCount(1) == 0) return false;
            PsychicFieldGrant previous = spawning;
            spawning = grant;
            try
            {
                int index = Projectile.NewProjectile(new EntitySource_Misc("PsychicField"), grant.Position,
                    Vector2.Zero, ModContent.ProjectileType<PsychicFieldProjectile>(), grant.Damage, 0f, grant.Owner);
                return index >= 0 && index < Main.maxProjectiles && Main.projectile[index].active
                    && Main.projectile[index].ModProjectile is PsychicFieldProjectile field && field.FieldId == grant.Id;
            }
            finally { spawning = previous; }
        }

        internal static void InitializeLocal(PsychicFieldProjectile field)
        {
            if (spawning == null) return;
            PsychicFieldGrant grant = spawning;
            grant.Identity = field.Projectile.identity;
            field.InstallField(WorldSession, grant.Session, grant.Id, grant.Position, grant.Damage);
            field.InstallTest(grant.Test);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                PsychicFieldNetworking.SendBinding(grant.Id, grant.Identity);
            else Register(grant, field);
        }

        internal static bool Bind(ulong world, uint session, ulong id, int owner, int identity)
        {
            if (Main.netMode != NetmodeID.Server || !IsCurrent(world, owner, session)
                || identity < 0 || identity >= Main.maxProjectiles || !fields.TryGetValue(id, out var grant)
                || grant.Owner != owner || grant.Session != session || grant.Field != null || grant.Identity >= 0
                || unchecked(Tick - grant.CreatedTick) >= PsychicFieldRules.ReservationLifetime) return false;
            foreach (Projectile p in Main.projectile)
                if (p.active && p.owner == owner && p.identity == identity) return false;
            long key = IdentityKey(owner, identity);
            if (identities.ContainsKey(key)) return false;
            grant.Identity = identity;
            identities.Add(key, id);
            return true;
        }

        internal static bool ReceiveField(PsychicFieldProjectile field, ulong world, uint session, ulong id)
        {
            Projectile p = field.Projectile;
            if (!IsCurrent(world, p.owner, session) || !fields.TryGetValue(id, out var grant)
                || grant.Owner != p.owner || grant.Session != session || grant.Identity != p.identity
                || (grant.Field != null && !ReferenceEquals(grant.Field, p))
                || (grant.Field == null && unchecked(Tick - grant.CreatedTick) >= PsychicFieldRules.ReservationLifetime))
            { p.active = false; return false; }
            field.InstallField(world, session, id, grant.Position, grant.Damage);
            field.InstallTest(grant.Test);
            field.InstallVisualAge((byte)Math.Min(72u, unchecked(Tick - grant.CreatedTick)));
            field.InstallLink(grant.LinkGroupId, grant.LinkMemberCount);
            field.InstallLayout(grant.VisualLayout);
            Register(grant, field);
            return true;
        }

        private static void Register(PsychicFieldGrant grant, PsychicFieldProjectile field)
        {
            grant.Field = field.Projectile;
            grant.Identity = field.Projectile.identity;
            identities[IdentityKey(grant.Owner, grant.Identity)] = grant.Id;
            grant.Dirty = true;
            field.Acknowledged = true;
            PsychicFieldSystem.InvalidateFields();
        }

        internal static byte VisualAge(PsychicFieldProjectile field)
            => Main.netMode != NetmodeID.MultiplayerClient && field.FieldWorld == WorldSession
                && fields.TryGetValue(field.FieldId, out var grant) && ReferenceEquals(grant.Field, field.Projectile)
                ? (byte)Math.Min(72u, unchecked(Tick - grant.CreatedTick)) : field.VisualAge;

        internal static bool IsRegistered(Projectile p)
            => p?.ModProjectile is PsychicFieldProjectile field && fields.TryGetValue(field.FieldId, out var grant)
                && ReferenceEquals(grant.Field, p) && IsExactField(grant);

        internal static void MoveField(Projectile p, Vector2 position)
        {
            if (p.ModProjectile is not PsychicFieldProjectile field || !fields.TryGetValue(field.FieldId, out var grant)
                || !ReferenceEquals(grant.Field, p)) return;
            p.Center = grant.Position = position;
            grant.Dirty = true;
            PsychicFieldSystem.InvalidateFields();
        }

        internal static void SetLink(PsychicFieldProjectile field, ulong group, byte members, byte layout)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || !IsRegistered(field.Projectile)
                || !fields.TryGetValue(field.FieldId, out var grant)) return;
            if (layout >= 5) return;
            if (grant.LinkGroupId == group && grant.LinkMemberCount == members && grant.VisualLayout == layout) return;
            grant.LinkGroupId = group; grant.LinkMemberCount = members; grant.Dirty = true;
            grant.VisualLayout = layout;
            field.InstallLink(group, members);
            field.InstallLayout(layout);
        }

        internal static void Flush()
        {
            if (Main.netMode != NetmodeID.Server) return;
            foreach (var pair in fields)
            {
                PsychicFieldGrant grant = pair.Value;
                if (!grant.Dirty || !IsExactField(grant)) continue;
                grant.Dirty = false;
                NetMessage.SendData(MessageID.SyncProjectile, -1, -1, null, grant.Field.whoAmI);
            }
        }

        internal static void Dismiss(ulong world, uint session, ulong id, int owner)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient && IsCurrent(world, owner, session)
                && fields.TryGetValue(id, out var grant) && grant.Owner == owner && grant.Session == session) Retire(id);
        }

        internal static void Retire(ulong id)
        {
            if (!fields.TryGetValue(id, out var grant)) return;
            bool killExactField = IsExactField(grant);
            fields.Remove(id);
            PsychicFieldSystem.InvalidateFields();
            if (grant.Identity >= 0) identities.Remove(IdentityKey(grant.Owner, grant.Identity));
            if (killExactField)
            {
                grant.Field.Kill();
            }
            if (Main.netMode == NetmodeID.Server)
                PsychicFieldNetworking.SendRetirement(WorldSession, grant.Session, grant.Id);
        }

        internal static bool BlockNativePacket(byte type, BinaryReader reader, int sender)
        {
            if (Main.netMode != NetmodeID.Server || (uint)sender >= Main.maxPlayers
                || (type != MessageID.SyncProjectile && type != MessageID.KillProjectile)) return false;
            long position = reader.BaseStream.Position;
            try
            {
                int identity = reader.ReadInt16();
                if (type == MessageID.KillProjectile)
                {
                    reader.ReadByte();
                    return identities.ContainsKey(IdentityKey(sender, identity));
                }
                reader.BaseStream.Position += 16;
                reader.ReadByte(); // Native server code replaces the transmitted owner with sender.
                int projectileType = reader.ReadInt16();
                byte bits = reader.ReadByte();
                bool bound = identities.TryGetValue(IdentityKey(sender, identity), out ulong id);
                if (projectileType != ModContent.ProjectileType<PsychicFieldProjectile>()) return bound;
                return !bound || !fields.TryGetValue(id, out var grant) || grant.Field != null
                    || (bits & 4) == 0 || !IsCurrent(WorldSession, sender, grant.Session)
                    || unchecked(Tick - grant.CreatedTick) >= PsychicFieldRules.ReservationLifetime;
            }
            catch (EndOfStreamException) { return true; }
            finally { reader.BaseStream.Position = position; }
        }
    }

    public sealed class PsychicFieldNetworkSystem : ModSystem
    {
        public override void OnWorldLoad() => PsychicFieldAuthority.Reset(Main.netMode != NetmodeID.MultiplayerClient);
        public override void OnWorldUnload() => PsychicFieldAuthority.Reset(false);
        public override void PreUpdateProjectiles()
        {
            PsychicFieldAuthority.Update();
            PsychicFieldSystem.UpdateRuntime();
            PsychicPelletAuthority.Update();
        }
        public override void PostUpdateProjectiles()
        {
            PsychicFieldAuthority.Flush();
            PsychicPelletAuthority.Flush();
            PsychicFieldNetworking.FlushPelletHits();
        }
        public override bool HijackGetData(ref byte messageType, ref BinaryReader reader, int playerNumber)
            => PsychicFieldAuthority.BlockNativePacket(messageType, reader, playerNumber)
                || PsychicPelletAuthority.BlockNativePacket(messageType, reader, playerNumber);
        public override bool HijackSendData(int whoAmI, int msgType, int remoteClient, int ignoreClient,
            Terraria.Localization.NetworkText text, int number, float number2, float number3,
            float number4, int number5, int number6, int number7)
            => Main.netMode == NetmodeID.Server && msgType == MessageID.SyncProjectile
                && number >= 0 && number < Main.maxProjectiles
                && ((Main.projectile[number].ModProjectile is PsychicFieldProjectile
                    && !PsychicFieldAuthority.IsRegistered(Main.projectile[number]))
                    || (Main.projectile[number].ModProjectile is LocatorPellet pellet
                        && !PsychicPelletAuthority.IsAllowedPellet(pellet)));
    }

    public sealed class PsychicFieldNetworkPlayer : ModPlayer
    {
        public override void OnEnterWorld(Player player)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && player.whoAmI == Main.myPlayer)
                PsychicFieldNetworking.RequestSession();
        }
    }
}
