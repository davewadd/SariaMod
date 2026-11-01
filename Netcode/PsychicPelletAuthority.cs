using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using SariaMod.NPCs;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Netcode
{
    internal sealed class PsychicPelletGrant
    {
        internal PsychicPelletAccount Account;
        internal Vector2 Position, Velocity;
        internal float Knockback;
        internal int Identity = -1;
        internal Projectile Projectile;
        // Single player with DEBUG on: the pellet is a PsychicPelletSwarm record
        // (Items/Strange/PsychicPelletSwarm.cs) with this handle; 0 otherwise.
        internal int SwarmHandle;
        internal bool Spent;
        internal bool NeedsAcknowledgement;
        internal uint MissingSince;
    }

    internal static class PsychicPelletAuthority
    {
        internal static readonly PsychicPelletAccounts Accounts = new(Main.maxPlayers);
        private static readonly Dictionary<ulong, PsychicPelletGrant> grants = new();
        private static readonly Dictionary<long, ulong> identities = new();
        private static readonly List<ulong> removals = new(PsychicFieldRules.WorldPelletCapacity);
        private static readonly uint[] requestSequences = new uint[Main.maxPlayers];
        private static readonly uint[] requestSessions = new uint[Main.maxPlayers];
        private static PsychicPelletGrant spawning;
        private static readonly Func<ulong, byte, bool> liveField = PsychicFieldAuthority.IsLiveField;
        private static long Key(int owner, int identity) => ((long)owner << 32) | (uint)identity;
        private static uint Tick => PsychicFieldAuthority.Tick;
        internal static void Reset(ulong world)
        {
            Accounts.Reset(world); grants.Clear(); identities.Clear(); removals.Clear(); spawning = null;
            Array.Clear(requestSequences, 0, requestSequences.Length);
            Array.Clear(requestSessions, 0, requestSessions.Length);
            PsychicPelletSources.Reset(); PsychicFieldNetworking.ResetPellets();
        }

        private static bool AcceptRequest(ulong world, uint session, int owner, uint sequence)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || sequence == 0
                || !PsychicFieldAuthority.IsCurrent(world, owner, session)) return false;
            if (requestSessions[owner] != session)
            { requestSessions[owner] = session; requestSequences[owner] = 0; }
            if (sequence <= requestSequences[owner]) return false;
            requestSequences[owner] = sequence;
            return true;
        }

        internal static void RequestHit(Projectile source, NPC target)
        {
            if (!PsychicPelletSources.Eligible(source) || source.owner != Main.myPlayer || target == null) return;
            var tag = source.GetGlobalProjectile<PsychicPelletSourceGlobal>();
            if (tag.Stamp == 0) return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                PsychicFieldNetworking.SendPelletHit(source, tag.Stamp, target);
            else
                HandleHit(PsychicFieldAuthority.WorldSession, PsychicFieldAuthority.Session(source.owner), source.owner,
                    PsychicFieldNetworking.NextPelletRequest(), tag.Stamp, source.identity, source.type,
                    target.whoAmI, target.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime);
        }

        internal static void HandleHit(ulong world, uint session, int owner, uint sequence, uint stamp,
            int identity, int type, int npcIndex, uint npcLifetime)
        {
            if (!AcceptRequest(world, session, owner, sequence) || (uint)npcIndex >= Main.maxNPCs
                || !PsychicFieldSystem.HasFields
                || npcLifetime == 0 || !PsychicPelletSources.TryGet(owner, stamp, identity, type, session, out var source)) return;
            // No pellets while all 1000 projectile slots are used (the user,
            // 2026-10-31), swarm pellets included. Checked before AcceptHit, so a
            // hit that gives no pellet does not use up the source's hit.
            if (!LocatorPelletFastPath.HasFreeProjectileSlot()) return;
            // Natural pellets: the world limit and the player's extra capacity.
            // Testing Staff barriers use the staff allowance instead (below).
            bool natural = Accounts.NaturalCount < PsychicFieldRules.WorldPelletCapacity
                && Accounts.ExtraCount(owner) < PsychicFieldRules.HardExtraCapacity;
            bool staffRoom = Accounts.StaffCount < PsychicFieldRules.StaffPelletCapacity;
            if (!natural && !staffRoom) return;
            NPC target = Main.npc[npcIndex];
            if (target.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime != npcLifetime || target.friendly) return;
            var state = target.GetGlobalNPC<PsychicFieldGlobalNPC>();
            state.EnsureLifetime(target);
            PsychicFieldMarks marks = state.Marks;
            marks?.Prune(Tick, liveField);
            int team = Main.player[owner].team;
            bool marked = marks != null && marks.HasUsableMark(team);
            int ownedFields = PsychicFieldSystem.CountOwnedFields(owner);
            // Psychic keeps its bonus pellet per owned barrier on any enemy it
            // hits, inside a barrier or not (the user, 2026-11-01).
            bool psychicBonus = source.Psychic && ownedFields > 0;
            if (!marked && !psychicBonus) return;
            natural &= Accounts.ExtraCount(owner) < PsychicFieldRules.ExtraCapacity(ownedFields)
                && Accounts.NaturalCount < PsychicFieldRules.WorldPelletCapacity;
            bool staffFields = marked && staffRoom && HasUsableTestMark(marks, team);
            // Checked before AcceptHit, as before, so a hit that cannot give a
            // pellet does not use up the source's hit on this NPC.
            if (!natural && !staffFields) return;
            if (!PsychicPelletSources.AcceptHit(source, target)) return;
            using var timing = global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.MeasureFieldSpawn();
            Span<int> occupied = stackalloc int[PsychicFieldRules.TeamCount];
            Span<int> staffIssued = stackalloc int[PsychicFieldRules.TeamCount];
            int markCount = marked ? marks.Count : 0;
            for (int i = 0; i < markCount; i++)
            {
                PsychicFieldContribution field = marks[i];
                if (Accounts.HasFieldExtra(owner, session, field.FieldId)) occupied[field.Team]++;
            }
            for (int i = 0; i < markCount; i++)
            {
                PsychicFieldContribution field = marks[i];
                if (!PsychicFieldRules.CanUseTeam(team, field.Team)) continue;
                if (PsychicFieldAuthority.IsTestField(field.FieldId))
                {
                    // Testing Staff barrier: the usual one pellet per covering
                    // barrier (up to the team's usual per-hit power) on every
                    // hit. No one-at-a-time rule, no player or world cap; only
                    // the staff allowance and free projectile slots.
                    if (!staffFields || staffIssued[field.Team] >= marks.Power(field.Team)) continue;
                    if (ReserveHit(owner, session, PsychicPelletKind.FieldExtra, field.FieldId, source,
                        ownedFields, target, true)) staffIssued[field.Team]++;
                    else staffFields = false;
                    continue;
                }
                if (!natural || occupied[field.Team] >= marks.Power(field.Team)
                    || Accounts.HasFieldExtra(owner, session, field.FieldId)) continue;
                if (!ReserveHit(owner, session, PsychicPelletKind.FieldExtra, field.FieldId, source,
                    ownedFields, target)) natural = false;
                else occupied[field.Team]++;
            }
            if (source.Psychic)
                for (int i = 0; i < ownedFields; i++)
                    if (!ReserveHit(owner, session, PsychicPelletKind.PsychicBonus, 0, source, ownedFields, target)) break;
        }

        private static bool HasUsableTestMark(PsychicFieldMarks marks, int team)
        {
            for (int i = 0; i < marks.Count; i++)
            {
                PsychicFieldContribution field = marks[i];
                if (PsychicFieldRules.CanUseTeam(team, field.Team) && PsychicFieldAuthority.IsTestField(field.FieldId)) return true;
            }
            return false;
        }

        private static bool ReserveHit(int owner, uint session, PsychicPelletKind kind, ulong field,
            PsychicHitSource source, int ownedFields, NPC target, bool staffAllowance = false)
        {
            if (!Accounts.TryReserve(owner, session, kind, field, source.Damage, source.Psychic,
                ownedFields, Tick, out var account, staffAllowance)) return false;
            Vector2 position = target.Center + Main.rand.NextVector2Circular(target.width * 0.3f, target.height * 0.3f);
            Vector2 direction = (position - target.Center).SafeNormalize(Vector2.Zero);
            if (direction == Vector2.Zero) direction = Main.rand.NextVector2CircularEdge(1f, 1f);
            return Issue(new PsychicPelletGrant { Account = account, Position = position,
                Velocity = direction * 6f * (0.8f + 0.4f * Main.rand.NextFloat()) });
        }

        internal static void RequestStaff(Player owner, Vector2 position, Vector2 velocity, int damage, float knockback, int count)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                PsychicFieldNetworking.SendStaffPellets(position, velocity, damage, knockback, count);
            else
                HandleStaff(PsychicFieldAuthority.WorldSession, PsychicFieldAuthority.Session(owner.whoAmI), owner.whoAmI,
                    PsychicFieldNetworking.NextPelletRequest(), position, velocity, damage, knockback, count);
        }

        internal static void HandleStaff(ulong world, uint session, int owner, uint sequence,
            Vector2 position, Vector2 velocity, int damage, float knockback, int count)
        {
            if (!AcceptRequest(world, session, owner, sequence) || count < 1 || count > TestingStaffUISystem.MaximumSpawnCount
                || Main.player[owner].HeldItem.type != ModContent.ItemType<TestingStaff>()
                || !Finite(position) || !Finite(velocity) || velocity.LengthSquared() > 10001f
                || position.X < -2048f || position.Y < -2048f || position.X > Main.maxTilesX * 16f + 2048f
                || position.Y > Main.maxTilesY * 16f + 2048f || damage < 1
                || damage > SariaCombatExtensions.MaximumNetworkSariaDamageScale / 4
                || !float.IsFinite(knockback) || knockback < 0f || knockback > 1000f) return;
            // No pellets while all 1000 projectile slots are used (the user, 2026-10-31).
            if (!LocatorPelletFastPath.HasFreeProjectileSlot()) return;
            // Staff pellets use their own allowance, beyond the natural limit.
            count = Math.Min(count, PsychicFieldRules.StaffPelletCapacity - Accounts.StaffCount);
            for (int i = 0; i < count; i++)
            {
                if (!Accounts.TryReserve(owner, session, PsychicPelletKind.Ordinary, 0, damage, false, 0, Tick, out var account)) break;
                if (!Issue(new PsychicPelletGrant { Account = account, Position = position, Velocity = velocity, Knockback = knockback })) break;
            }
        }

        private static bool Issue(PsychicPelletGrant grant)
        {
            grants.Add(grant.Account.Ticket, grant);
            if (Main.netMode == NetmodeID.Server) { PsychicFieldNetworking.SendPelletGrant(grant); return true; }
            if (SpawnLocally(grant)) return true;
            Retire(grant, false); return false;
        }

        internal static bool SpawnLocally(PsychicPelletGrant grant)
        {
            if (Main.netMode == NetmodeID.Server || grant.Account.Owner != Main.myPlayer) return false;
            if (grant.Account.IsExtra && TrySpawnInAttackGroup(grant, out bool joined)) return joined;
            // Single player with DEBUG on: the pellet becomes a swarm record
            // instead of a projectile. Multiplayer and DEBUG off continue below.
            if (PsychicPelletSwarm.UsesSwarm) return SpawnInSwarm(grant);
            // A full projectile pool cannot take the pellet, so skip building
            // the throwaway projectile. Same outcome.
            if (!LocatorPelletFastPath.HasFreeProjectileSlot())
            {
                global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.RecordSpawn(Main.maxProjectiles);
                return false;
            }
            PsychicPelletGrant previous = spawning; spawning = grant;
            try
            {
                int index = Projectile.NewProjectile(new EntitySource_Misc("PsychicPellet"), grant.Position, grant.Velocity,
                    ModContent.ProjectileType<LocatorPellet>(), grant.Account.Damage, grant.Knockback, grant.Account.Owner);
                global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.RecordSpawn(index);
                return index >= 0 && index < Main.maxProjectiles && Main.projectile[index].active
                    && Main.projectile[index].ModProjectile is LocatorPellet pellet && pellet.PelletTicket == grant.Account.Ticket;
            }
            finally { spawning = previous; }
        }

        // With the owner's Saria in her Psychic form, a barrier or bonus pellet
        // becomes one of her attack pellets (the user, 2026-11-01): same damage
        // as the attack's own (Saria's damage / 3) and same behavior. It keeps
        // its pellet account, so it still counts toward the player's barrier
        // allowance, and an accounted pellet never makes more pellets
        // (PsychicPelletSources.Eligible). Returns false to use the normal path.
        private static bool TrySpawnInAttackGroup(PsychicPelletGrant grant, out bool spawned)
        {
            spawned = false;
            int owner = grant.Account.Owner;
            Saria saria = Saria.FindPsychicFormSaria(owner);
            PsychicPelletGroup group = saria?.GetOrCreatePsychicGroup(grant.Position);
            if (group == null || !group.HasBarrierRoom) return false;
            if (!LocatorPelletFastPath.HasFreeProjectileSlot())
            {
                global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.RecordSpawn(Main.maxProjectiles);
                return true;
            }
            int damage = Math.Max(1, SariaCombatExtensions.GetSariaDamage(Main.player[owner]) / 3);
            PsychicPelletGrant previous = spawning; spawning = grant;
            try
            {
                int index = Projectile.NewProjectile(new EntitySource_Misc("PsychicPellet"), grant.Position, grant.Velocity,
                    ModContent.ProjectileType<LocatorPellet>(), damage, grant.Knockback, owner);
                global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.RecordSpawn(index);
                if (index < 0 || index >= Main.maxProjectiles || !Main.projectile[index].active
                    || Main.projectile[index].ModProjectile is not LocatorPellet pellet
                    || pellet.PelletTicket != grant.Account.Ticket) return true;
                // Installing the account set the barrier damage; the attack pellet uses its own.
                pellet.Projectile.damage = pellet.Projectile.originalDamage = damage;
                spawned = group.AddBarrierMember(pellet);
                if (!spawned) pellet.Projectile.Kill();
                return true;
            }
            finally { spawning = previous; }
        }

        // The swarm's own capacity replaces the free projectile slot check. The
        // record commits its swarm slot and handle directly (the authority is
        // local in single player), as Register does for a projectile.
        private static bool SpawnInSwarm(PsychicPelletGrant grant)
        {
            int handle = PsychicPelletSwarm.Spawn(PsychicFieldAuthority.WorldSession, grant.Account,
                grant.Position, grant.Velocity);
            // Same counters as a projectile spawn; a full swarm counts as a full pool.
            global::SariaMod.Diagnostics.LocatorPelletCombatDiagnostics.RecordSpawn(handle != 0 ? 0 : Main.maxProjectiles);
            if (handle == 0) return false;
            if (Accounts.TryCommitSwarm(Accounts.WorldSession, grant.Account.Ticket, grant.Account.Owner,
                grant.Account.OwnerSession, PsychicPelletSwarm.SlotOf(handle), handle))
            {
                Accounts.TryGet(Accounts.WorldSession, grant.Account.Ticket, out grant.Account);
                grant.SwarmHandle = handle;
                return true;
            }
            PsychicPelletSwarm.Remove(handle);
            return false;
        }

        internal static void InitializeLocal(LocatorPellet pellet)
        {
            if (spawning == null) return;
            PsychicPelletGrant grant = spawning;
            grant.Identity = pellet.Projectile.identity;
            pellet.InstallAccount(PsychicFieldAuthority.WorldSession, grant.Account);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                PsychicFieldNetworking.BindPellet(grant.Account.Ticket, grant.Identity);
            else Register(grant, pellet);
        }

        internal static bool Bind(ulong world, uint session, ulong ticket, int owner, int identity)
        {
            if (!PsychicFieldAuthority.IsCurrent(world, owner, session) || identity < 0 || identity >= Main.maxProjectiles
                || !grants.TryGetValue(ticket, out var grant) || grant.Account.Owner != owner || grant.Account.OwnerSession != session
                || grant.Identity >= 0 || grant.Projectile != null || unchecked(Tick - grant.Account.CreatedTick) >= PsychicFieldRules.ReservationLifetime) return false;
            foreach (Projectile p in Main.projectile)
                if (p.active && p.owner == owner && p.identity == identity) return false;
            long key = Key(owner, identity);
            if (identities.ContainsKey(key)) return false;
            grant.Identity = identity; identities.Add(key, ticket); return true;
        }

        private static bool Register(PsychicPelletGrant grant, LocatorPellet pellet)
        {
            Projectile p = pellet.Projectile;
            bool first = grant.Account.Pending;
            if (!Accounts.TryCommit(Accounts.WorldSession, grant.Account.Ticket, p.owner, grant.Account.OwnerSession, p.whoAmI, p.identity)) return false;
            Accounts.TryGet(Accounts.WorldSession, grant.Account.Ticket, out grant.Account);
            grant.Projectile = p; grant.Identity = p.identity;
            identities[Key(p.owner, p.identity)] = grant.Account.Ticket;
            grant.NeedsAcknowledgement |= first;
            pellet.PelletAcknowledged = true; return true;
        }

        internal static bool ReceivePellet(LocatorPellet pellet, ulong world, uint session, ulong ticket)
        {
            Projectile p = pellet.Projectile;
            if (!PsychicFieldAuthority.IsCurrent(world, p.owner, session) || !grants.TryGetValue(ticket, out var grant)
                || grant.Account.Owner != p.owner || grant.Account.OwnerSession != session || grant.Identity != p.identity
                || (grant.Projectile != null && !ReferenceEquals(grant.Projectile, p))
                || !Finite(p.position) || !Finite(p.velocity)
                || (grant.Projectile == null && unchecked(Tick - grant.Account.CreatedTick) >= PsychicFieldRules.ReservationLifetime))
            { p.active = false; return false; }
            grant.Spent |= pellet.ExtraHit;
            pellet.InstallAccount(world, grant.Account);
            pellet.ExtraHit |= grant.Spent;
            if (!Register(grant, pellet)) { p.active = false; return false; }
            return true;
        }

        internal static void MarkSpent(ulong world, uint session, ulong ticket, int owner)
        {
            if (PsychicFieldAuthority.IsCurrent(world, owner, session) && grants.TryGetValue(ticket, out var grant)
                && grant.Account.Owner == owner && grant.Account.OwnerSession == session && !grant.Account.Pending)
                grant.Spent = true;
        }

        internal static void Finish(ulong world, uint session, ulong ticket, int owner, bool recover)
        {
            if (!PsychicFieldAuthority.IsCurrent(world, owner, session) || !grants.TryGetValue(ticket, out var grant)
                || grant.Account.Owner != owner || grant.Account.OwnerSession != session) return;
            // A swarm record answers the same recalling, not hit and distance
            // checks the recalling LocatorPellet answers.
            bool credit = recover && !grant.Account.Pending && grant.Account.CanRecover && !grant.Spent
                && unchecked(Tick - grant.Account.CreatedTick) >= 40
                && (grant.SwarmHandle != 0
                    ? PsychicPelletSwarm.CanCredit(grant.SwarmHandle, ticket, Main.player[owner].Center)
                    : grant.Projectile?.ModProjectile is LocatorPellet { ExtraRecalling: true, ExtraHit: false } pellet
                        && pellet.PelletTicket == ticket
                        && Vector2.DistanceSquared(grant.Projectile.Center, Main.player[owner].Center) <= 160f * 160f);
            Retire(grant, credit);
        }

        // A swarm grant is exact while its record is alive with this account, so
        // Update's 120-tick missing check and Retire see swarm pellets.
        private static bool Exact(PsychicPelletGrant grant)
            => grant.SwarmHandle != 0
                ? PsychicPelletSwarm.Holds(grant.SwarmHandle, Accounts.WorldSession, grant.Account)
                : grant.Projectile != null && grant.Projectile.active
                && (uint)grant.Projectile.whoAmI < Main.maxProjectiles
                && ReferenceEquals(Main.projectile[grant.Projectile.whoAmI], grant.Projectile)
                && grant.Projectile.owner == grant.Account.Owner && grant.Projectile.identity == grant.Identity
                && grant.Projectile.ModProjectile is LocatorPellet pellet && pellet.PelletTicket == grant.Account.Ticket
                && pellet.PelletWorld == Accounts.WorldSession && pellet.PelletSession == grant.Account.OwnerSession;

        internal static bool IsRegistered(LocatorPellet pellet)
            => grants.TryGetValue(pellet.PelletTicket, out var grant) && ReferenceEquals(grant.Projectile, pellet.Projectile) && Exact(grant);

        internal static bool ExpectsAccount(Projectile p) => identities.ContainsKey(Key(p.owner, p.identity));

        internal static bool IsAllowedPellet(LocatorPellet pellet)
            => pellet.IsGoverned ? IsRegistered(pellet)
                : !ExpectsAccount(pellet.Projectile)
                    && pellet.Projectile.GetGlobalProjectile<PsychicPelletSourceGlobal>().OriginalPsychicPellet;

        internal static void Flush()
        {
            if (Main.netMode != NetmodeID.Server) return;
            foreach (var pair in grants)
            {
                var grant = pair.Value;
                if (!grant.NeedsAcknowledgement || !Exact(grant)) continue;
                grant.NeedsAcknowledgement = false;
                NetMessage.SendData(MessageID.SyncProjectile, grant.Account.Owner, -1, null, grant.Projectile.whoAmI);
            }
        }

        private static void Retire(PsychicPelletGrant grant, bool credit)
        {
            var account = grant.Account;
            if (!Accounts.TryRelease(Accounts.WorldSession, account.Ticket, account.Owner, account.OwnerSession, out _)) return;
            bool exact = Exact(grant);
            grants.Remove(account.Ticket);
            if (grant.Identity >= 0) identities.Remove(Key(account.Owner, grant.Identity));
            if (exact)
            {
                if (grant.SwarmHandle != 0) PsychicPelletSwarm.Remove(grant.SwarmHandle);
                else grant.Projectile.active = false;
            }
            if (Main.netMode == NetmodeID.Server)
                PsychicFieldNetworking.SendPelletRetirement(Accounts.WorldSession, account, credit);
            else if (credit) Credit(account.Owner);
        }

        internal static void Credit(int owner)
        {
            if ((uint)owner >= Main.maxPlayers || Main.myPlayer != owner || !Main.player[owner].active || Main.player[owner].dead) return;
            var player = Main.player[owner].Fairy();
            player.StoredPower = PsychicFieldRules.AddStoredPower(player.StoredPower, 1, PsychicFieldSystem.CountOwnedFields(owner));
            global::SariaMod.Diagnostics.PsychicAttackDiagnostics.RecordRecovery(player.StoredPower);
        }

        internal static void Update()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            removals.Clear();
            foreach (var pair in grants)
            {
                var grant = pair.Value;
                if (!PsychicFieldAuthority.IsCurrent(Accounts.WorldSession, grant.Account.Owner, grant.Account.OwnerSession)
                    || (grant.Account.Pending && unchecked(Tick - grant.Account.CreatedTick) >= PsychicFieldRules.ReservationLifetime))
                    removals.Add(pair.Key);
                else if (!grant.Account.Pending && !Exact(grant))
                {
                    if (grant.MissingSince == 0) grant.MissingSince = Tick == 0 ? uint.MaxValue : Tick;
                    else if (unchecked(Tick - grant.MissingSince) >= 120) removals.Add(pair.Key);
                }
            }
            foreach (ulong ticket in removals) if (grants.TryGetValue(ticket, out var grant)) Retire(grant, false);
        }

        internal static bool BlockNativePacket(byte type, BinaryReader reader, int sender)
        {
            if (Main.netMode != NetmodeID.Server || (uint)sender >= Main.maxPlayers
                || (type != MessageID.SyncProjectile && type != MessageID.KillProjectile)) return false;
            long position = reader.BaseStream.Position;
            try
            {
                int identity = reader.ReadInt16();
                if (!identities.TryGetValue(Key(sender, identity), out ulong ticket)) return false;
                if (type == MessageID.KillProjectile) return true;
                reader.BaseStream.Position += 16; reader.ReadByte();
                int projectileType = reader.ReadInt16(); byte bits = reader.ReadByte();
                return projectileType != ModContent.ProjectileType<LocatorPellet>() || (bits & 4) == 0
                    || !grants.TryGetValue(ticket, out var grant)
                    || !PsychicFieldAuthority.IsCurrent(Accounts.WorldSession, sender, grant.Account.OwnerSession);
            }
            catch (EndOfStreamException) { return true; }
            finally { reader.BaseStream.Position = position; }
        }

        private static bool Finite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    }
}
