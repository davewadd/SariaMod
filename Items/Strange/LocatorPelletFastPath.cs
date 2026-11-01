using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Shared, per-tick helpers that let close to the full projectile pool of
    // pellets run at once. All passes are permanent; the ones marked
    // "Aggressive mode" were behind the DEBUG switch until 2026-10-31.
    public sealed class LocatorPelletFastPath : ModSystem
    {
        // ---- View culling -------------------------------------------------
        // Tails reach 24 px past their path and expanding heads about 20 px;
        // the rest keeps pellet lighting correct just outside the screen.
        internal const float DrawMargin = 160f;
        // Shimmers, triangles and bolts drift slowly and fade quickly.
        internal const float EmissionMargin = 192f;

        // True when the pellet, its tail history or its light can reach the view.
        internal static bool NearView(Projectile projectile, float margin)
        {
            if (Main.dedServ) return false;
            Vector2 screen = new Vector2(Main.screenWidth, Main.screenHeight);
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 size = screen / new Vector2(Math.Max(.01f, zoom.X), Math.Max(.01f, zoom.Y));
            Vector2 min = Main.screenPosition + (screen - size) * .5f - new Vector2(margin);
            Vector2 max = min + size + new Vector2(margin * 2f);
            Vector2 half = projectile.Size * .5f;
            float minX = projectile.position.X + half.X, maxX = minX;
            float minY = projectile.position.Y + half.Y, maxY = minY;
            Vector2[] old = projectile.oldPos;
            for (int i = 0; i < old.Length; i++)
            {
                Vector2 point = old[i];
                if (point == Vector2.Zero) break;
                float x = point.X + half.X, y = point.Y + half.Y;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            return maxX >= min.X && minX <= max.X && maxY >= min.Y && minY <= max.Y;
        }

        // ---- Sound budget -------------------------------------------------
        // Hundreds of identical sounds in one tick are heard as a few voices;
        // playing each one costs native audio work. Keep a few per tick.
        internal const int LaunchSound = 0, HitSound = 1, RecallSound = 2;
        private const int SoundsPerTick = 4;
        private static readonly int[] soundCounts = new int[3];
        private static ulong soundTick = ulong.MaxValue;

        internal static bool AdmitSound(int kind)
        {
            if (soundTick != Main.GameUpdateCount)
            {
                soundTick = Main.GameUpdateCount;
                Array.Clear(soundCounts, 0, soundCounts.Length);
            }
            return ++soundCounts[kind] <= SoundsPerTick;
        }

        // ---- Neighbor separation grid -------------------------------------
        // Original rule: every active projectile with the same owner closer than
        // the pellet width (horizontal and Manhattan) nudges velocity by 0.04.
        // Cells are one pellet width wide, so only the 3x3 surrounding cells can
        // hold a neighbor. Built once per tick; pellets move their own entry
        // when they update, so moving pellets stay current for later ones.
        internal const int SeparationCell = 20;
        private static readonly Dictionary<long, int> cellHeads = new(2048);
        private static readonly int[] cellNext = new int[Main.maxProjectiles];
        private static readonly int[] cellPrevious = new int[Main.maxProjectiles];
        private static readonly long[] cellKeys = new long[Main.maxProjectiles];
        private static readonly bool[] inGrid = new bool[Main.maxProjectiles];
        private static ulong gridTick = ulong.MaxValue;

        private static long CellKey(int x, int y) => ((long)x << 32) | (uint)y;
        private static int Cell(float value) => (int)MathF.Floor(value / SeparationCell);

        private static void EnsureGrid()
        {
            if (gridTick == Main.GameUpdateCount) return;
            gridTick = Main.GameUpdateCount;
            cellHeads.Clear();
            Array.Clear(inGrid, 0, inGrid.Length);
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile != null && projectile.active) Insert(i, projectile.position);
            }
        }

        private static void Insert(int index, Vector2 position)
        {
            long key = CellKey(Cell(position.X), Cell(position.Y));
            cellKeys[index] = key;
            cellPrevious[index] = -1;
            if (cellHeads.TryGetValue(key, out int head)) { cellNext[index] = head; cellPrevious[head] = index; }
            else cellNext[index] = -1;
            cellHeads[key] = index;
            inGrid[index] = true;
        }

        private static void Remove(int index)
        {
            if (!inGrid[index]) return;
            int previous = cellPrevious[index], next = cellNext[index];
            if (previous >= 0) cellNext[previous] = next;
            else if (next >= 0) cellHeads[cellKeys[index]] = next;
            else cellHeads.Remove(cellKeys[index]);
            if (next >= 0) cellPrevious[next] = previous;
            inGrid[index] = false;
        }

        // Returns false when the grid cannot represent this pellet; the caller
        // then uses the original full scan.
        internal static bool TrySeparate(Projectile self, float overlapVelocity, ref Vector2 velocity)
        {
            int index = self.whoAmI, width = self.width, owner = self.owner;
            if ((uint)index >= Main.maxProjectiles || width > SeparationCell || width <= 0) return false;
            EnsureGrid();
            Vector2 position = self.position;
            int cellX = Cell(position.X), cellY = Cell(position.Y);
            long own = CellKey(cellX, cellY);
            if (!inGrid[index] || cellKeys[index] != own) { Remove(index); Insert(index, position); }
            // Aggressive mode: a pellet stops after SeparationNeighborLimit
            // neighbors. Stacks larger than that (a barrier hit volley, the
            // staff spawn point) push a little less instead of costing every
            // pellet a walk over the whole stack.
            int remaining = SeparationNeighborLimit;
            for (int x = cellX - 1; x <= cellX + 1 && remaining > 0; x++)
            for (int y = cellY - 1; y <= cellY + 1 && remaining > 0; y++)
            {
                if (!cellHeads.TryGetValue(CellKey(x, y), out int i)) continue;
                for (; i >= 0 && remaining > 0; i = cellNext[i])
                {
                    if (i == index) continue;
                    Projectile other = Main.projectile[i];
                    float horizontalDistance = Math.Abs(position.X - other.position.X);
                    if (horizontalDistance < width
                        && horizontalDistance + Math.Abs(position.Y - other.position.Y) < width
                        && other.active && other.owner == owner)
                    {
                        if (position.X < other.position.X) velocity.X -= overlapVelocity;
                        else velocity.X += overlapVelocity;
                        if (position.Y < other.position.Y) velocity.Y -= overlapVelocity;
                        else velocity.Y += overlapVelocity;
                        remaining--;
                    }
                }
            }
            return true;
        }

        internal const int SeparationNeighborLimit = 32;

        // Swarm pellets (PsychicPelletSwarm.Update.cs) push off the owner's real
        // projectiles with the same rule as TrySeparate. A swarm pellet is not in
        // this grid, so no entry is skipped as itself. remaining is shared with
        // the swarm's own neighbours.
        internal static void SeparateFromProjectiles(Vector2 position, int owner, int width, float overlapVelocity,
            ref Vector2 velocity, ref int remaining)
        {
            EnsureGrid();
            int cellX = Cell(position.X), cellY = Cell(position.Y);
            for (int x = cellX - 1; x <= cellX + 1 && remaining > 0; x++)
            for (int y = cellY - 1; y <= cellY + 1 && remaining > 0; y++)
            {
                if (!cellHeads.TryGetValue(CellKey(x, y), out int i)) continue;
                for (; i >= 0 && remaining > 0; i = cellNext[i])
                {
                    Projectile other = Main.projectile[i];
                    float horizontalDistance = Math.Abs(position.X - other.position.X);
                    if (horizontalDistance < width
                        && horizontalDistance + Math.Abs(position.Y - other.position.Y) < width
                        && other.active && other.owner == owner)
                    {
                        if (position.X < other.position.X) velocity.X -= overlapVelocity;
                        else velocity.X += overlapVelocity;
                        if (position.Y < other.position.Y) velocity.Y -= overlapVelocity;
                        else velocity.Y += overlapVelocity;
                        remaining--;
                    }
                }
            }
        }

        // ---- Barrier field lookup -----------------------------------------
        // Same ascending order and strict distance test as the original scan;
        // the list of field slots is gathered once per tick.
        private static readonly List<int> fieldSlots = new(32);
        private static ulong fieldTick = ulong.MaxValue;

        // An idle pellet keeps circling the barrier it already orbits (marker =
        // slot + 1) while that barrier is active and the pellet is within 1.5
        // field radii of it; only then does it look for the closest barrier.
        // Before 2026-10-31 it took the closest barrier every update, so among
        // many barriers it kept jumping to new orbits (the user: the free pellets
        // "went crazy"), and every update scanned every barrier.
        private const float OrbitKeepDistance = PsychicFieldSystem.FieldRadius * 1.5f;

        internal static Projectile KeepOrFindField(Vector2 center, int orbitMarker, int fieldType, out bool searched)
        {
            searched = false;
            int slot = orbitMarker - 1;
            if ((uint)slot < Main.maxProjectiles)
            {
                Projectile current = Main.projectile[slot];
                if (current.active && current.type == fieldType
                    && Vector2.DistanceSquared(center, current.Center) < OrbitKeepDistance * OrbitKeepDistance)
                    return current;
            }
            searched = true;
            return FindClosestField(center, fieldType);
        }

        // With many barriers (recording 20261031-215516: 512 barriers, a fresh
        // volley spent 6-9 ms here scanning all of them per pellet) the slots
        // are also put in a grid of FieldCell cells, and the search walks rings
        // of cells outward from the pellet. It stops once the next ring cannot
        // hold anything closer, with FieldMoveSlack for barriers that moved
        // since the grid was built this tick. Ties keep the lowest slot, as the
        // ascending scan's strict test did, so the result is the same barrier.
        private const float FieldCell = 1024f, FieldMoveSlack = 64f;
        private const int FieldGridMinimum = 24;
        private static readonly Dictionary<long, int> fieldHeads = new();
        private static readonly int[] fieldNext = new int[Main.maxProjectiles];
        private static int fieldMinX, fieldMaxX, fieldMinY, fieldMaxY;

        private static void EnsureFieldSlots(int fieldType)
        {
            if (fieldTick == Main.GameUpdateCount) return;
            fieldTick = Main.GameUpdateCount;
            fieldSlots.Clear();
            fieldHeads.Clear();
            for (int i = 0; i < Main.maxProjectiles; i++)
                if (Main.projectile[i].type == fieldType && Main.projectile[i].active) fieldSlots.Add(i);
            if (fieldSlots.Count < FieldGridMinimum) return;
            fieldMinX = fieldMinY = int.MaxValue; fieldMaxX = fieldMaxY = int.MinValue;
            for (int n = 0; n < fieldSlots.Count; n++)
            {
                Vector2 position = Main.projectile[fieldSlots[n]].Center;
                int x = (int)MathF.Floor(position.X / FieldCell), y = (int)MathF.Floor(position.Y / FieldCell);
                fieldMinX = Math.Min(fieldMinX, x); fieldMaxX = Math.Max(fieldMaxX, x);
                fieldMinY = Math.Min(fieldMinY, y); fieldMaxY = Math.Max(fieldMaxY, y);
                long key = CellKey(x, y);
                fieldNext[n] = fieldHeads.TryGetValue(key, out int head) ? head : -1;
                fieldHeads[key] = n;
            }
        }

        private static void ConsiderField(Vector2 center, int fieldType, int n, ref Projectile closest, ref float closestDistanceSquared)
        {
            Projectile field = Main.projectile[fieldSlots[n]];
            if (field.type != fieldType || !field.active) return;
            float distanceSquared = Vector2.DistanceSquared(center, field.Center);
            if (distanceSquared < closestDistanceSquared
                || distanceSquared == closestDistanceSquared && closest != null && field.whoAmI < closest.whoAmI)
            {
                closestDistanceSquared = distanceSquared;
                closest = field;
            }
        }

        internal static Projectile FindClosestField(Vector2 center, int fieldType)
        {
            EnsureFieldSlots(fieldType);
            Projectile closest = null;
            float closestDistanceSquared = float.MaxValue;
            if (fieldSlots.Count < FieldGridMinimum)
            {
                for (int n = 0; n < fieldSlots.Count; n++) ConsiderField(center, fieldType, n, ref closest, ref closestDistanceSquared);
                return closest;
            }
            int cx = (int)MathF.Floor(center.X / FieldCell), cy = (int)MathF.Floor(center.Y / FieldCell);
            int maxRing = Math.Max(Math.Max(Math.Abs(cx - fieldMinX), Math.Abs(cx - fieldMaxX)),
                Math.Max(Math.Abs(cy - fieldMinY), Math.Abs(cy - fieldMaxY)));
            for (int ring = 0; ring <= maxRing; ring++)
            {
                for (int x = cx - ring; x <= cx + ring; x++)
                for (int y = cy - ring; y <= cy + ring; y++)
                {
                    if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) != ring) continue;
                    if (!fieldHeads.TryGetValue(CellKey(x, y), out int n)) continue;
                    for (; n >= 0; n = fieldNext[n]) ConsiderField(center, fieldType, n, ref closest, ref closestDistanceSquared);
                }
                // Cells of later rings are at least ring * FieldCell away.
                float reach = ring * FieldCell - FieldMoveSlack;
                if (closest != null && reach > 0f && closestDistanceSquared < reach * reach) break;
            }
            return closest;
        }

        // ---- Enemy proximity for damage checks ----------------------------
        // Terraria tests every damaging pellet against every NPC on every update.
        // A pellet can only touch an NPC whose hitbox, grown by this reach plus
        // its own speed, overlaps the pellet's cell. Pellets far from all NPCs
        // skip the native per-NPC loop through CanDamage for that update.
        private const int NpcCell = 128;
        private const float NpcReach = 96f;
        private const int MaximumNpcCells = 4096;
        private static readonly HashSet<long> npcCells = new(1024);
        private static ulong npcTick = ulong.MaxValue;
        private static bool npcCellsOverflow;

        private static void EnsureNpcCells()
        {
            if (npcTick == Main.GameUpdateCount) return;
            npcTick = Main.GameUpdateCount;
            npcCells.Clear();
            npcCellsOverflow = false;
            for (int n = 0; n < Main.maxNPCs; n++)
            {
                NPC npc = Main.npc[n];
                if (npc == null || !npc.active) continue;
                float reach = NpcReach + npc.velocity.Length();
                int left = (int)MathF.Floor((npc.position.X - reach) / NpcCell);
                int right = (int)MathF.Floor((npc.position.X + npc.width + reach) / NpcCell);
                int top = (int)MathF.Floor((npc.position.Y - reach) / NpcCell);
                int bottom = (int)MathF.Floor((npc.position.Y + npc.height + reach) / NpcCell);
                if ((long)(right - left + 1) * (bottom - top + 1) + npcCells.Count > MaximumNpcCells)
                { npcCellsOverflow = true; return; }
                for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                    npcCells.Add(CellKey(x, y));
            }
        }

        internal static bool MayReachNpc(Projectile projectile)
        {
            EnsureNpcCells();
            if (npcCellsOverflow) return true;
            if (npcCells.Count == 0) return false;
            float speed = projectile.velocity.Length();
            int left = (int)MathF.Floor((projectile.position.X - speed) / NpcCell);
            int right = (int)MathF.Floor((projectile.position.X + projectile.width + speed) / NpcCell);
            int top = (int)MathF.Floor((projectile.position.Y - speed) / NpcCell);
            int bottom = (int)MathF.Floor((projectile.position.Y + projectile.height + speed) / NpcCell);
            if ((long)(right - left + 1) * (bottom - top + 1) > 64) return true;
            for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++)
                if (npcCells.Contains(CellKey(x, y))) return true;
            return false;
        }

        // ---- Targeting ----------------------------------------------------
        // Same rule as SariaCombatExtensions.ClosestNPCAt with ignoreTiles and
        // no boss priority: ascending NPC order, Distance < best + half size.
        // CanBeChasedBy does not depend on the asking pellet, so the chaseable
        // list is built once per tick instead of once per pellet per update.
        private static readonly int[] chaseSlots = new int[Main.maxNPCs + 1];
        private static readonly float[] chaseExtra = new float[Main.maxNPCs + 1];
        private static readonly bool[] chaseable = new bool[Main.maxNPCs + 1];
        private static readonly float[] chaseExtraByNpc = new float[Main.maxNPCs + 1];
        private static int chaseCount, activePellets;
        private static ulong chaseTick = ulong.MaxValue;

        private static void EnsureChaseList()
        {
            if (chaseTick == Main.GameUpdateCount) return;
            chaseTick = Main.GameUpdateCount;
            for (int n = 0; n < chaseCount; n++) chaseable[chaseSlots[n]] = false;
            chaseCount = 0;
            int limit = Math.Min(Main.npc.Length, chaseSlots.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.CanBeChasedBy()) continue;
                chaseSlots[chaseCount] = i;
                chaseExtra[chaseCount] = chaseExtraByNpc[i] = npc.width / 2 + npc.height / 2;
                chaseable[i] = true;
                chaseCount++;
            }
            // Swarm pellets (PsychicPelletSwarm.cs) count like projectile pellets.
            activePellets = PsychicPelletSwarm.Count;
            for (int i = 0; i < Main.maxProjectiles; i++)
                if (Main.projectile[i].active && Main.projectile[i].ModProjectile is LocatorPellet) activePellets++;
        }

        internal static NPC ClosestChaseableNpc(Vector2 origin, float maxDistanceToCheck)
        {
            EnsureChaseList();
            NPC closestTarget = null;
            float distance = maxDistanceToCheck;
            for (int n = 0; n < chaseCount; n++)
            {
                NPC npc = Main.npc[chaseSlots[n]];
                if (!npc.active) continue;
                float candidateDistance = Vector2.Distance(origin, npc.Center);
                if (candidateDistance < distance + chaseExtra[n])
                {
                    distance = candidateDistance;
                    closestTarget = npc;
                }
            }
            return closestTarget;
        }

        // ---- Target reuse -------------------------------------------------
        // Up to 150 pellets (the natural limit is 105) search every update,
        // exactly as before. Past that, each pellet searches every 2nd or 4th
        // update, staggered by slot so the work is spread evenly, and keeps its
        // target in between while it stays chaseable and in range. A target
        // that dies, stops being chaseable or leaves range is replaced at once.
        // A pellet can switch to a closer enemy up to 3 updates (2 ticks) later.
        internal static int TargetSearchInterval
        {
            get
            {
                EnsureChaseList();
                return activePellets <= 150 ? 1 : activePellets <= 400 ? 2 : 4;
            }
        }

        // cachedNpc: the pellet's last result, -1 for none, NeverSearched
        // before its first search (a new pellet always searches at once).
        internal const int NeverSearched = -2;

        internal static NPC ChaseTarget(Projectile projectile, ref int cachedNpc, float maxDistanceToCheck)
        {
            int interval = TargetSearchInterval;
            if (interval > 1 && cachedNpc != NeverSearched)
            {
                // Two updates per tick (extraUpdates 1); the slot spreads the
                // search updates evenly across pellets.
                uint update = unchecked((uint)Main.GameUpdateCount * 2u + (uint)(projectile.numUpdates & 1)
                    + (uint)projectile.whoAmI);
                if (update % (uint)interval != 0)
                {
                    if (cachedNpc < 0) return null;
                    if ((uint)cachedNpc < chaseable.Length && chaseable[cachedNpc])
                    {
                        NPC kept = Main.npc[cachedNpc];
                        if (kept.active && Vector2.Distance(projectile.Center, kept.Center)
                            < maxDistanceToCheck + chaseExtraByNpc[cachedNpc]) return kept;
                    }
                }
            }
            NPC found = ClosestChaseableNpc(projectile.Center, maxDistanceToCheck);
            cachedNpc = found?.whoAmI ?? -1;
            return found;
        }

        // Swarm pellets (PsychicPelletSwarm.Update.cs): the same rule and
        // stagger, with the swarm slot in place of whoAmI. Up to 150 pellets
        // they search every update, as projectile pellets do.
        internal static NPC ChaseSwarmTarget(Vector2 center, int stagger, int numUpdates, ref int cachedNpc, float maxDistanceToCheck)
        {
            int interval = TargetSearchInterval;
            if (interval > 1 && cachedNpc != NeverSearched)
            {
                uint update = unchecked((uint)Main.GameUpdateCount * 2u + (uint)(numUpdates & 1) + (uint)stagger);
                if (update % (uint)interval != 0)
                {
                    if (cachedNpc < 0) return null;
                    if ((uint)cachedNpc < chaseable.Length && chaseable[cachedNpc])
                    {
                        NPC kept = Main.npc[cachedNpc];
                        if (kept.active && Vector2.Distance(center, kept.Center)
                            < maxDistanceToCheck + chaseExtraByNpc[cachedNpc]) return kept;
                    }
                }
            }
            NPC found = ClosestChaseableNpc(center, maxDistanceToCheck);
            cachedNpc = found?.whoAmI ?? -1;
            return found;
        }

        // ---- NPC contact (Aggressive mode) --------------------------------
        // Terraria runs its whole per-NPC damage check for every pellet that
        // may hit, every update. A pellet can only hit an NPC whose hitbox
        // touches its own. NPC hitboxes (grown by TouchMargin) are listed by
        // 64 px cell once per tick; a pellet tests only its own cells. NPCs
        // larger than 16x16 cells, and grid overflow, always count as touching.
        private const int TouchCell = 64;
        private const float TouchMargin = 16f;
        private const int TouchEntryCapacity = 8192, TouchCellsPerNpc = 256;
        private static readonly Dictionary<long, int> touchHeads = new(1024);
        private static readonly int[] touchNpc = new int[TouchEntryCapacity];
        private static readonly int[] touchNext = new int[TouchEntryCapacity];
        private static readonly List<int> touchLarge = new(8);
        private static int touchCount;
        private static bool touchOverflow;
        private static ulong touchTick = ulong.MaxValue;

        private static void EnsureTouchCells()
        {
            if (touchTick == Main.GameUpdateCount) return;
            touchTick = Main.GameUpdateCount;
            touchHeads.Clear(); touchLarge.Clear();
            touchCount = 0; touchOverflow = false;
            for (int n = 0; n < Main.maxNPCs; n++)
            {
                NPC npc = Main.npc[n];
                if (npc == null || !npc.active) continue;
                int left = (int)MathF.Floor((npc.position.X - TouchMargin) / TouchCell);
                int right = (int)MathF.Floor((npc.position.X + npc.width + TouchMargin) / TouchCell);
                int top = (int)MathF.Floor((npc.position.Y - TouchMargin) / TouchCell);
                int bottom = (int)MathF.Floor((npc.position.Y + npc.height + TouchMargin) / TouchCell);
                long cells = (long)(right - left + 1) * (bottom - top + 1);
                if (cells > TouchCellsPerNpc) { touchLarge.Add(n); continue; }
                if (touchCount + cells > TouchEntryCapacity) { touchOverflow = true; return; }
                for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                {
                    long key = CellKey(x, y);
                    touchNpc[touchCount] = n;
                    touchNext[touchCount] = touchHeads.TryGetValue(key, out int head) ? head : -1;
                    touchHeads[key] = touchCount++;
                }
            }
        }

        internal static bool TouchesNpc(Projectile projectile)
        {
            EnsureTouchCells();
            if (touchOverflow) return true;
            float minX = projectile.position.X - TouchMargin, minY = projectile.position.Y - TouchMargin;
            float maxX = projectile.position.X + projectile.width + TouchMargin;
            float maxY = projectile.position.Y + projectile.height + TouchMargin;
            foreach (int n in touchLarge)
                if (Overlaps(Main.npc[n], minX, minY, maxX, maxY)) return true;
            int left = (int)MathF.Floor(minX / TouchCell), right = (int)MathF.Floor(maxX / TouchCell);
            int top = (int)MathF.Floor(minY / TouchCell), bottom = (int)MathF.Floor(maxY / TouchCell);
            if ((long)(right - left + 1) * (bottom - top + 1) > 16) return true;
            for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++)
            {
                if (!touchHeads.TryGetValue(CellKey(x, y), out int entry)) continue;
                for (; entry >= 0; entry = touchNext[entry])
                    if (Overlaps(Main.npc[touchNpc[entry]], minX, minY, maxX, maxY)) return true;
            }
            return false;
        }

        private static bool Overlaps(NPC npc, float minX, float minY, float maxX, float maxY)
            => npc.active && npc.position.X <= maxX && npc.position.X + npc.width >= minX
                && npc.position.Y <= maxY && npc.position.Y + npc.height >= minY;

        // Swarm pellets (PsychicPelletSwarm.Hits.cs): the NPCs whose hitboxes
        // touch the box a pellet's hitbox swept in one update, from the same
        // per-tick contact grid (no margin, so it is tighter than TouchesNpc).
        // Each NPC is listed once. Grid overflow or a box over 16 cells checks
        // every NPC. result needs Main.maxNPCs entries.
        private static readonly int[] touchSeen = new int[Main.maxNPCs + 1];
        private static int touchSeenStamp;

        internal static int CollectTouchingNpcs(float minX, float minY, float maxX, float maxY, int[] result)
        {
            EnsureTouchCells();
            int found = 0;
            int left = (int)MathF.Floor(minX / TouchCell), right = (int)MathF.Floor(maxX / TouchCell);
            int top = (int)MathF.Floor(minY / TouchCell), bottom = (int)MathF.Floor(maxY / TouchCell);
            if (touchOverflow || (long)(right - left + 1) * (bottom - top + 1) > 16)
            {
                for (int n = 0; n < Main.maxNPCs; n++)
                    if (Overlaps(Main.npc[n], minX, minY, maxX, maxY)) result[found++] = n;
                return found;
            }
            if (++touchSeenStamp == int.MaxValue)
            {
                Array.Clear(touchSeen, 0, touchSeen.Length);
                touchSeenStamp = 1;
            }
            for (int i = 0; i < touchLarge.Count; i++)
            {
                int n = touchLarge[i];
                if (touchSeen[n] == touchSeenStamp) continue;
                touchSeen[n] = touchSeenStamp;
                if (Overlaps(Main.npc[n], minX, minY, maxX, maxY)) result[found++] = n;
            }
            for (int x = left; x <= right; x++)
            for (int y = top; y <= bottom; y++)
            {
                if (!touchHeads.TryGetValue(CellKey(x, y), out int entry)) continue;
                for (; entry >= 0; entry = touchNext[entry])
                {
                    int n = touchNpc[entry];
                    if (touchSeen[n] == touchSeenStamp) continue;
                    touchSeen[n] = touchSeenStamp;
                    if (Overlaps(Main.npc[n], minX, minY, maxX, maxY)) result[found++] = n;
                }
            }
            return found;
        }

        // ---- Tail sample budget (Aggressive mode) -------------------------
        // Past 150 visible pellets, all tails together share about 24000
        // samples (each sample is 9 vertices), so each tail gets
        // 24000 / visible pellets samples, at least 10. Long, fast tails are
        // sampled more coarsely; the curve still passes through history points.
        internal const int TailSampleShare = 24000;

        internal static int TailSampleBudget(Projectile projectile)
        {
            if (projectile.ModProjectile is not LocatorPellet) return 0;
            int visible = LocatorPelletVisualBudget.VisiblePellets;
            return visible <= 150 ? 0 : Math.Max(10, TailSampleShare / visible);
        }

        // ---- Tail detail --------------------------------------------------
        // Tails are sampled every 4 px. When hundreds of pellets are on screen
        // at once (a fresh volley), sample more coarsely: 8 px from about 250
        // visible pellets, up to 28 px at 875 or more. The curve still passes
        // through the pellet's history points; straight flights look the same.
        // Up to 249 visible pellets keep the full 4 px detail.
        internal static int TailDetailDivisor(Projectile projectile)
        {
            if (projectile.ModProjectile is not LocatorPellet) return 1;
            return Math.Clamp(LocatorPelletVisualBudget.VisiblePellets / 125, 1, 7);
        }

        // ---- Projectile pool ----------------------------------------------
        // When all slots are used, a spawn attempt still builds a throwaway
        // projectile before failing. Remember a full pool for the rest of the tick.
        // The search resumes from the last free slot found (then wraps), so a
        // large volley does not rescan the filled part of the pool each time.
        private static ulong fullPoolTick = ulong.MaxValue;
        private static int freeSlotHint;

        internal static bool HasFreeProjectileSlot()
        {
            if (fullPoolTick == Main.GameUpdateCount) return false;
            int start = (uint)freeSlotHint < Main.maxProjectiles ? freeSlotHint : 0;
            for (int n = 0; n < Main.maxProjectiles; n++)
            {
                int i = start + n;
                if (i >= Main.maxProjectiles) i -= Main.maxProjectiles;
                if (!Main.projectile[i].active) { freeSlotHint = i; return true; }
            }
            fullPoolTick = Main.GameUpdateCount;
            return false;
        }

        private static void Clear()
        {
            cellHeads.Clear();
            Array.Clear(inGrid, 0, inGrid.Length);
            fieldSlots.Clear();
            fieldHeads.Clear();
            npcCells.Clear();
            Array.Clear(chaseable, 0, chaseable.Length);
            chaseCount = activePellets = 0;
            freeSlotHint = 0;
            touchHeads.Clear(); touchLarge.Clear(); touchCount = 0; touchOverflow = false;
            touchTick = ulong.MaxValue;
            Array.Clear(touchSeen, 0, touchSeen.Length);
            touchSeenStamp = 0;
            gridTick = fieldTick = npcTick = soundTick = fullPoolTick = chaseTick = ulong.MaxValue;
        }

        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload() => Clear();
    }
}
