using System;
using System.Collections.Generic;

namespace SariaMod.Items.Strange
{
    internal enum PsychicPelletKind : byte
    {
        Ordinary,
        FieldExtra,
        PsychicBonus
    }

    internal readonly struct PsychicPelletAccount
    {
        internal readonly ulong Ticket;
        internal readonly int Owner;
        internal readonly uint OwnerSession;
        internal readonly PsychicPelletKind Kind;
        internal readonly ulong FieldId;
        internal readonly int Damage;
        internal readonly bool CanRecover;
        internal readonly uint CreatedTick;
        internal readonly int ProjectileIdentity;
        internal readonly int ProjectileSlot;
        // Authority only, not sent: a Testing Staff barrier hit pellet. It is a
        // normal FieldExtra pellet that uses the staff allowance instead of the
        // natural limit and the player's extra capacity.
        internal readonly bool StaffAllowance;
        internal bool IsExtra => Kind == PsychicPelletKind.FieldExtra || Kind == PsychicPelletKind.PsychicBonus;
        internal bool UsesStaffAllowance => Kind == PsychicPelletKind.Ordinary || StaffAllowance;
        internal bool UsesPlayerExtra => IsExtra && !StaffAllowance;
        internal bool Pending => ProjectileSlot < 0;

        internal PsychicPelletAccount(ulong ticket, int owner, uint session,
            PsychicPelletKind kind, ulong fieldId, int damage, bool canRecover,
            uint tick, int slot = -1, int identity = -1, bool staffAllowance = false)
        {
            Ticket = ticket; Owner = owner; OwnerSession = session; Kind = kind;
            FieldId = fieldId; Damage = damage; CanRecover = canRecover;
            CreatedTick = tick; ProjectileSlot = slot; ProjectileIdentity = identity;
            StaffAllowance = staffAllowance;
        }

        internal PsychicPelletAccount Commit(int slot, int identity)
            => new PsychicPelletAccount(Ticket, Owner, OwnerSession, Kind, FieldId,
                Damage, CanRecover, CreatedTick, slot, identity, StaffAllowance);
    }

    internal sealed class PsychicPelletAccounts
    {
        private readonly PsychicPelletAccount[] entries = new PsychicPelletAccount[PsychicFieldRules.TotalPelletCapacity];
        private readonly int[] extraCounts;
        private readonly int[] extraSlots;
        // Lookups that replace full scans, so a 999 pellet volley costs about
        // the same per pellet as one pellet: ticket to entry, free entries,
        // and the committed projectile slots and identities.
        private readonly Dictionary<ulong, int> ticketEntries = new(PsychicFieldRules.TotalPelletCapacity);
        private readonly int[] freeEntries = new int[PsychicFieldRules.TotalPelletCapacity];
        private int freeCount;
        private readonly int[] slotEntries = new int[PsychicFieldRules.MaximumFieldContributors];
        private readonly HashSet<(int Owner, uint Session, int Identity)> committedIdentities
            = new(PsychicFieldRules.TotalPelletCapacity);
        // Swarm pellets (PsychicPelletSwarm.cs) commit a swarm slot and handle
        // instead of a projectile slot and identity, in their own table. The
        // committed slot is stored past every projectile slot (SwarmCommitBase +
        // swarm slot) and the identity is the handle (always 1000 or more), so a
        // swarm commit can never take or match a projectile commit.
        internal const int SwarmCommitBase = PsychicFieldRules.MaximumFieldContributors;
        private readonly int[] swarmEntries = new int[PsychicFieldRules.TotalPelletCapacity];
        private ulong nextTicket;
        internal ulong WorldSession { get; private set; }
        internal int Count { get; private set; }
        // Testing Staff pellets (Ordinary accounts, and hit pellets from Testing
        // Staff barriers) use the staff allowance; the rest are natural.
        internal int StaffCount { get; private set; }
        internal int NaturalCount => Count - StaffCount;
        internal int MaximumPlayers => extraCounts.Length;

        internal PsychicPelletAccounts(int maximumPlayers)
        {
            if (maximumPlayers < 1 || maximumPlayers > 256) throw new ArgumentOutOfRangeException(nameof(maximumPlayers));
            extraCounts = new int[maximumPlayers];
            extraSlots = new int[maximumPlayers * PsychicFieldRules.HardExtraCapacity];
            ResetLookups();
        }

        private void ResetLookups()
        {
            ticketEntries.Clear();
            committedIdentities.Clear();
            Array.Clear(slotEntries, 0, slotEntries.Length);
            Array.Clear(swarmEntries, 0, swarmEntries.Length);
            // Popped from the end, so the lowest entry is used first, as before.
            freeCount = freeEntries.Length;
            for (int i = 0; i < freeEntries.Length; i++) freeEntries[i] = freeEntries.Length - 1 - i;
        }

        internal void Reset(ulong worldSession)
        {
            Array.Clear(entries, 0, entries.Length);
            Array.Clear(extraCounts, 0, extraCounts.Length);
            Array.Clear(extraSlots, 0, extraSlots.Length);
            Count = 0;
            StaffCount = 0;
            nextTicket = 0;
            WorldSession = worldSession;
            ResetLookups();
        }

        internal int ExtraCount(int owner) => (uint)owner < extraCounts.Length ? extraCounts[owner] : 0;

        internal bool HasFieldExtra(int owner, uint session, ulong fieldId)
        {
            if ((uint)owner >= extraCounts.Length || session == 0 || fieldId == 0) return false;
            int start = owner * PsychicFieldRules.HardExtraCapacity;
            for (int i = 0; i < extraCounts[owner]; i++)
            {
                PsychicPelletAccount entry = entries[extraSlots[start + i]];
                if (entry.OwnerSession == session && entry.Kind == PsychicPelletKind.FieldExtra
                    && entry.FieldId == fieldId) return true;
            }
            return false;
        }

        // staffAllowance: a FieldExtra pellet from a Testing Staff barrier. It
        // counts toward the staff allowance only, so the natural limit, the
        // player's extra capacity and the one-per-barrier rule do not apply.
        internal bool TryReserve(int owner, uint session, PsychicPelletKind kind,
            ulong fieldId, int damage, bool canRecover, int ownedFields, uint tick,
            out PsychicPelletAccount account, bool staffAllowance = false)
        {
            account = default;
            if (WorldSession == 0 || nextTicket == ulong.MaxValue || Count >= entries.Length || freeCount == 0
                || (uint)owner >= extraCounts.Length || session == 0 || damage <= 0
                || kind > PsychicPelletKind.PsychicBonus
                || (kind == PsychicPelletKind.FieldExtra ? fieldId == 0 : fieldId != 0)
                || (kind == PsychicPelletKind.Ordinary && canRecover)
                || (staffAllowance && kind != PsychicPelletKind.FieldExtra)) return false;
            bool staff = kind == PsychicPelletKind.Ordinary || staffAllowance;
            bool playerExtra = !staff && (kind == PsychicPelletKind.FieldExtra || kind == PsychicPelletKind.PsychicBonus);
            if (staff ? StaffCount >= PsychicFieldRules.StaffPelletCapacity
                : NaturalCount >= PsychicFieldRules.WorldPelletCapacity) return false;
            if (playerExtra && (extraCounts[owner] >= PsychicFieldRules.ExtraCapacity(ownedFields)
                || HasFieldExtra(owner, session, fieldId))) return false;
            int slot = freeEntries[--freeCount];
            account = new PsychicPelletAccount(++nextTicket, owner, session, kind,
                fieldId, damage, canRecover, tick, staffAllowance: staffAllowance);
            entries[slot] = account;
            ticketEntries[account.Ticket] = slot;
            Count++;
            if (staff) StaffCount++;
            if (playerExtra)
                extraSlots[owner * PsychicFieldRules.HardExtraCapacity + extraCounts[owner]++] = slot;
            return true;
        }

        internal bool TryGet(ulong worldSession, ulong ticket, out PsychicPelletAccount account)
        {
            int index = Find(worldSession, ticket);
            account = index < 0 ? default : entries[index];
            return index >= 0;
        }

        internal bool TryCommit(ulong worldSession, ulong ticket, int owner, uint session, int slot, int identity)
        {
            int index = Find(worldSession, ticket);
            if (index < 0 || slot < 0 || slot >= PsychicFieldRules.MaximumFieldContributors || identity < 0) return false;
            PsychicPelletAccount entry = entries[index];
            if (entry.Owner != owner || entry.OwnerSession != session) return false;
            if (!entry.Pending) return entry.ProjectileSlot == slot && entry.ProjectileIdentity == identity;
            // Same rule as the former scan: no other committed account may hold
            // this projectile slot, or this owner's session and identity.
            if (slotEntries[slot] != 0 || committedIdentities.Contains((owner, session, identity))) return false;
            entries[index] = entry.Commit(slot, identity);
            slotEntries[slot] = index + 1;
            committedIdentities.Add((owner, session, identity));
            return true;
        }

        // The swarm form of TryCommit: one account per swarm slot, and one per
        // owner, session and handle.
        internal bool TryCommitSwarm(ulong worldSession, ulong ticket, int owner, uint session, int swarmSlot, int handle)
        {
            int index = Find(worldSession, ticket);
            if (index < 0 || (uint)swarmSlot >= (uint)swarmEntries.Length || handle < SwarmCommitBase) return false;
            PsychicPelletAccount entry = entries[index];
            if (entry.Owner != owner || entry.OwnerSession != session) return false;
            int slot = SwarmCommitBase + swarmSlot;
            if (!entry.Pending) return entry.ProjectileSlot == slot && entry.ProjectileIdentity == handle;
            if (swarmEntries[swarmSlot] != 0 || committedIdentities.Contains((owner, session, handle))) return false;
            entries[index] = entry.Commit(slot, handle);
            swarmEntries[swarmSlot] = index + 1;
            committedIdentities.Add((owner, session, handle));
            return true;
        }

        internal bool TryRelease(ulong worldSession, ulong ticket, int owner, uint session, out PsychicPelletAccount released)
        {
            released = default;
            int index = Find(worldSession, ticket);
            if (index < 0 || entries[index].Owner != owner || entries[index].OwnerSession != session) return false;
            released = entries[index];
            RemoveAt(index);
            return true;
        }

        internal void ExpireReservations(uint tick)
        {
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].Ticket != 0 && entries[i].Pending
                    && unchecked(tick - entries[i].CreatedTick) >= PsychicFieldRules.ReservationLifetime) RemoveAt(i);
        }

        internal void RemoveOwner(int owner)
        {
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].Ticket != 0 && entries[i].Owner == owner) RemoveAt(i);
        }

        internal PsychicPelletAccount EntryAt(int index)
            => (uint)index < entries.Length ? entries[index] : default;

        private int Find(ulong worldSession, ulong ticket)
        {
            if (WorldSession == 0 || worldSession != WorldSession || ticket == 0) return -1;
            return ticketEntries.TryGetValue(ticket, out int index) ? index : -1;
        }

        private void RemoveAt(int index)
        {
            PsychicPelletAccount entry = entries[index];
            ticketEntries.Remove(entry.Ticket);
            if (!entry.Pending)
            {
                if ((uint)entry.ProjectileSlot < slotEntries.Length && slotEntries[entry.ProjectileSlot] == index + 1)
                    slotEntries[entry.ProjectileSlot] = 0;
                int swarmSlot = entry.ProjectileSlot - SwarmCommitBase;
                if ((uint)swarmSlot < (uint)swarmEntries.Length && swarmEntries[swarmSlot] == index + 1)
                    swarmEntries[swarmSlot] = 0;
                committedIdentities.Remove((entry.Owner, entry.OwnerSession, entry.ProjectileIdentity));
            }
            freeEntries[freeCount++] = index;
            if (entry.UsesPlayerExtra)
            {
                int start = entry.Owner * PsychicFieldRules.HardExtraCapacity;
                for (int i = 0; i < extraCounts[entry.Owner]; i++)
                    if (extraSlots[start + i] == index)
                    {
                        int remaining = --extraCounts[entry.Owner];
                        extraSlots[start + i] = extraSlots[start + remaining];
                        extraSlots[start + remaining] = 0;
                        break;
                    }
            }
            if (entry.UsesStaffAllowance) StaffCount--;
            entries[index] = default;
            Count--;
        }
    }
}
