using System;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Governed psychic pellets (Testing Staff, barrier hit and psychic bonus
    // pellets) kept as plain records instead of projectiles. A projectile pellet
    // runs two full vanilla updates per tick (extraUpdates = 1) with every global
    // hook, immunity loop and damage loop; here one pass per tick runs the same
    // pellet rules for all of them.
    //
    // Only in single player with DEBUG (PsychicPelletFastMode) on, decided when a
    // pellet spawns (PsychicPelletAuthority.SpawnLocally). Multiplayer and DEBUG
    // off keep the projectile pellet. Saria's attack pellets never come here.
    //
    // Files: this one (storage, handles, authority queries), .Update.cs (the
    // per-tick update), .Hits.cs (hits through a stand-in projectile),
    // Effects/Saria/PsychicPelletSwarm.Draw.cs (drawing, through
    // PsychicPelletSwarmCarrier). The stand-in mode is LocatorPellet.Swarm.cs.
    public sealed partial class PsychicPelletSwarm : ModSystem
    {
        // Every governed pellet the accounts allow (105 natural + 1000 staff).
        internal const int Capacity = PsychicFieldRules.TotalPelletCapacity;
        // LocatorPellet's TrailCacheLength: the position history, newest first.
        internal const int HistoryLength = 30;
        // LocatorPellet's hitbox.
        internal const int PelletWidth = 20, PelletHeight = 20;
        internal static readonly Vector2 PelletSize = new(PelletWidth, PelletHeight);
        private static readonly Vector2 HalfSize = PelletSize * .5f;
        private const int PelletLifetime = 600;
        private const int StartupEndTimeLeft = 500;

        // A handle is the slot plus the slot's generation, so a handle kept after
        // its pellet ended never matches the next pellet in that slot. Handles are
        // always 2048 or more, so they cannot be read as a projectile slot or
        // identity either.
        private const int SlotBits = 11, SlotMask = (1 << SlotBits) - 1, GenerationLimit = 1 << 20;

        private static readonly bool[] alive = new bool[Capacity];
        private static readonly int[] generations = new int[Capacity];
        private static readonly int[] freeSlots = new int[Capacity];
        private static int freeCount;
        // Slots ended during the update pass return to the free list after it,
        // so a slot is never reused while the pass can still see it.
        private static readonly int[] releasedSlots = new int[Capacity];
        private static int releasedCount;
        private static bool updating;
        private static int count, highWater;

        // Record fields, the same state a LocatorPellet projectile carries.
        private static readonly Vector2[] positions = new Vector2[Capacity];
        private static readonly Vector2[] velocities = new Vector2[Capacity];
        private static readonly int[] timeLeft = new int[Capacity];
        private static readonly float[] rotations = new float[Capacity];
        private static readonly float[] scales = new float[Capacity];
        private static readonly int[] alphas = new int[Capacity];
        private static readonly bool[] friendly = new bool[Capacity];
        private static readonly ulong[] worlds = new ulong[Capacity];
        private static readonly PsychicPelletAccount[] accounts = new PsychicPelletAccount[Capacity];
        private static readonly bool[] extraHit = new bool[Capacity];
        private static readonly bool[] extraRecalling = new bool[Capacity];
        private static readonly bool[] extraFinished = new bool[Capacity];
        private static readonly byte[] extraRecallFade = new byte[Capacity];
        private static readonly int[] fastTargets = new int[Capacity];
        // LocatorPellet's ai[0] (barrier orbit radius) and ai[1] (field whoAmI + 1).
        private static readonly float[] orbitRadii = new float[Capacity];
        private static readonly int[] orbitFields = new int[Capacity];
        private static readonly int[] triangleTimers = new int[Capacity];
        // Replaces oldPos: a ring of HistoryLength positions per slot.
        private static readonly Vector2[] history = new Vector2[Capacity * HistoryLength];
        private static readonly int[] historyHeads = new int[Capacity];
        private static readonly int[] historyCounts = new int[Capacity];
        // Pooled per slot, same settings as the projectile pellet's tail visuals.
        private static readonly LocatorShimmerVisuals[] visuals = new LocatorShimmerVisuals[Capacity];

        internal static int Count => count;

        // New governed pellets join the swarm in single player (permanent since
        // 2026-10-31; multiplayer keeps projectiles until Piece B).
        // Tests set this to run the projectile pellet path that multiplayer uses.
        internal static bool ForceProjectilePellets;
        internal static bool UsesSwarm => Main.netMode == NetmodeID.SinglePlayer && !ForceProjectilePellets;

        internal static int SlotOf(int handle) => handle & SlotMask;
        private static int Handle(int slot) => (generations[slot] << SlotBits) | slot;

        private static bool IsCurrent(int handle)
        {
            int slot = handle & SlotMask;
            return handle > 0 && slot < Capacity && alive[slot] && generations[slot] == handle >> SlotBits;
        }

        // Same start as Projectile.NewProjectile(position, velocity) followed by
        // InstallAccount: centred hitbox, full lifetime, no history yet.
        // Returns the handle, or 0 when the swarm is full.
        internal static int Spawn(ulong world, PsychicPelletAccount account, Vector2 center, Vector2 velocity)
        {
            if (freeCount == 0) return 0;
            int slot = freeSlots[--freeCount];
            alive[slot] = true;
            count++;
            if (slot >= highWater) highWater = slot + 1;
            positions[slot] = center - HalfSize;
            velocities[slot] = velocity;
            timeLeft[slot] = PelletLifetime;
            rotations[slot] = 0f;
            scales[slot] = 1f;
            alphas[slot] = 0;
            friendly[slot] = true;
            worlds[slot] = world;
            accounts[slot] = account;
            extraHit[slot] = extraRecalling[slot] = extraFinished[slot] = false;
            extraRecallFade[slot] = 0;
            fastTargets[slot] = LocatorPelletFastPath.NeverSearched;
            orbitRadii[slot] = 0f;
            orbitFields[slot] = 0;
            triangleTimers[slot] = 0;
            Array.Clear(history, slot * HistoryLength, HistoryLength);
            historyHeads[slot] = historyCounts[slot] = 0;
            if (visuals[slot] == null)
                visuals[slot] = new LocatorShimmerVisuals { DrawRings = false, DrawCore = false, EmitOriginalEffects = false };
            else visuals[slot].ResetForSwarm();
            return Handle(slot);
        }

        // Ends a record without the Kill effects, like setting a projectile
        // pellet inactive (authority Retire, out of world).
        internal static void Remove(int handle)
        {
            if (IsCurrent(handle)) Release(handle & SlotMask);
        }

        private static void Release(int slot)
        {
            if (!alive[slot]) return;
            alive[slot] = false;
            count--;
            generations[slot] = generations[slot] + 1 >= GenerationLimit ? 1 : generations[slot] + 1;
            if (updating) releasedSlots[releasedCount++] = slot;
            else freeSlots[freeCount++] = slot;
            if (count == 0) highWater = 0;
        }

        private static void FlushReleased()
        {
            for (int i = 0; i < releasedCount; i++) freeSlots[freeCount++] = releasedSlots[i];
            releasedCount = 0;
        }

        // PsychicPelletAuthority.Exact for a swarm grant: the record is alive and
        // still carries this account.
        internal static bool Holds(int handle, ulong world, PsychicPelletAccount account)
        {
            if (!IsCurrent(handle)) return false;
            int slot = handle & SlotMask;
            PsychicPelletAccount own = accounts[slot];
            return worlds[slot] == world && own.Ticket == account.Ticket && own.Owner == account.Owner
                && own.OwnerSession == account.OwnerSession;
        }

        // PsychicPelletAuthority.Finish credit for a swarm grant: the same checks
        // it makes on a recalling LocatorPellet (recalling, not hit, within
        // 160 px of the player). Age, spent and CanRecover stay in Finish.
        internal static bool CanCredit(int handle, ulong ticket, Vector2 playerCenter)
        {
            if (!IsCurrent(handle)) return false;
            int slot = handle & SlotMask;
            return accounts[slot].Ticket == ticket && extraRecalling[slot] && !extraHit[slot]
                && Vector2.DistanceSquared(positions[slot] + HalfSize, playerCenter) <= 160f * 160f;
        }

        // The position history as LocatorPellet.oldPos reads: index 0 is the
        // newest, and entries not written yet are zero.
        internal static Vector2 OldPosition(int slot, int index)
        {
            if ((uint)index >= (uint)historyCounts[slot]) return Vector2.Zero;
            int ring = historyHeads[slot] - index;
            if (ring < 0) ring += HistoryLength;
            return history[slot * HistoryLength + ring];
        }

        private static void PushHistory(int slot, Vector2 position)
        {
            int head = historyHeads[slot] + 1;
            if (head == HistoryLength) head = 0;
            historyHeads[slot] = head;
            history[slot * HistoryLength + head] = position;
            if (historyCounts[slot] < HistoryLength) historyCounts[slot]++;
        }

        // LocatorPelletVisualBudget: swarm pellets inside its view, and (band)
        // those outside it but inside the wider emission area around it.
        internal static int CountVisible(Vector2 viewMinimum, Vector2 viewMaximum,
            Vector2 emissionMinimum, Vector2 emissionMaximum, out int band)
        {
            int visible = 0;
            band = 0;
            for (int slot = 0; slot < highWater; slot++)
            {
                if (!alive[slot]) continue;
                Vector2 position = positions[slot];
                if (position.X > emissionMaximum.X || position.Y > emissionMaximum.Y
                    || position.X + PelletWidth < emissionMinimum.X || position.Y + PelletHeight < emissionMinimum.Y) continue;
                if (position.X <= viewMaximum.X && position.Y <= viewMaximum.Y
                    && position.X + PelletWidth >= viewMinimum.X && position.Y + PelletHeight >= viewMinimum.Y) visible++;
                else band++;
            }
            return visible;
        }

        private static void ResetStorage()
        {
            for (int slot = 0; slot < Capacity; slot++) visuals[slot]?.Clear();
            Array.Clear(alive, 0, Capacity);
            for (int slot = 0; slot < Capacity; slot++)
            {
                generations[slot] = 1;
                // Popped from the end, so the lowest slot is used first.
                freeSlots[slot] = Capacity - 1 - slot;
            }
            freeCount = Capacity;
            releasedCount = 0;
            updating = false;
            count = highWater = 0;
            Array.Clear(accounts, 0, Capacity);
            Array.Clear(history, 0, history.Length);
            Array.Clear(historyCounts, 0, Capacity);
            ClearSeparationGrid();
            carrier = null;
        }

        static PsychicPelletSwarm() => ResetStorage();

        public override void PostUpdateProjectiles() => UpdateSwarm();
        public override void OnWorldLoad() => ResetStorage();
        public override void OnWorldUnload() => ResetStorage();
        public override void Unload()
        {
            ResetStorage();
            Array.Clear(visuals, 0, Capacity);
            hitPellet = null;
            drawPellet = null;
        }

        // ---- Carrier -------------------------------------------------------
        // Swarm pellets are drawn by one local projectile (PsychicPelletSwarmCarrier)
        // so they draw inside Main.DrawProjectiles, in the batch the flight
        // renderer joins. It exists while the swarm has records.
        private static Projectile carrier;

        internal static Vector2 ScreenCenter
            => Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) * .5f;

        internal static bool KeepsCarrier(Projectile projectile)
            => count > 0 && Main.netMode == NetmodeID.SinglePlayer && ReferenceEquals(projectile, carrier);

        private static void EnsureCarrier()
        {
            int type = ModContent.ProjectileType<PsychicPelletSwarmCarrier>();
            if (carrier != null && carrier.active && carrier.type == type && (uint)carrier.whoAmI < Main.maxProjectiles
                && ReferenceEquals(Main.projectile[carrier.whoAmI], carrier)) return;
            carrier = null;
            // A full pool is tried again next tick.
            if (!LocatorPelletFastPath.HasFreeProjectileSlot()) return;
            // Owner 255 (world): the carrier is never anyone's neighbour in
            // pellet separation, which only pushes off same-owner projectiles.
            int index = Projectile.NewProjectile(new EntitySource_Misc("PsychicPelletSwarm"), ScreenCenter, Vector2.Zero,
                type, 0, 0f, 255);
            if ((uint)index < Main.maxProjectiles && Main.projectile[index].active && Main.projectile[index].type == type)
                carrier = Main.projectile[index];
        }
    }
}
