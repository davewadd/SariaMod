using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SariaMod
{
    public sealed partial class NpcFrozenController
    {
        private sealed class FrozenMotion
        {
            internal float Velocity;
            internal uint Age;
        }

        private sealed class RemnantGroup
        {
            internal uint Id;
            internal uint LastSnapshotAge;
            internal bool HasSnapshot;
            internal int ExpectedMembers;
            internal bool TopologyDirty;
            internal Vector2 Position;
            internal readonly FrozenMotion Motion = new();
            internal readonly List<State> Members = new();
        }

        private static readonly NPC[] affectedRoots = new NPC[Main.maxNPCs];
        private static readonly NPC[] chainOwners = new NPC[Main.maxNPCs];
        private static readonly NPC[] chainMembers = new NPC[Main.maxNPCs];
        private static readonly Vector2[] chainStarts = new Vector2[Main.maxNPCs];
        private static readonly byte[] chainVisits = new byte[Main.maxNPCs];
        private static readonly Dictionary<uint, RemnantGroup> remnantGroups = new();
        private static readonly List<uint> emptyGroups = new();
        private static readonly List<State> movingBody = new(Main.maxNPCs);
        private static uint nextGroupId;
        private static bool preparedMovement;

        private static void ClearMovement()
        {
            Array.Clear(affectedRoots, 0, affectedRoots.Length);
            Array.Clear(chainOwners, 0, chainOwners.Length);
            Array.Clear(chainMembers, 0, chainMembers.Length);
            remnantGroups.Clear(); emptyGroups.Clear(); movingBody.Clear();
            nextGroupId = 0; preparedMovement = false;
        }

        private static RemnantGroup CreateRemnantGroup(Vector2 position)
        {
            do { nextGroupId++; } while (nextGroupId == 0 || remnantGroups.ContainsKey(nextGroupId));
            var group = new RemnantGroup { Id = nextGroupId, Position = position };
            remnantGroups.Add(group.Id, group);
            return group;
        }

        private static void PrepareConnectedChains()
        {
            preparedMovement = true;
            Array.Clear(affectedRoots, 0, affectedRoots.Length);
            Array.Clear(chainOwners, 0, chainOwners.Length);
            Array.Clear(chainMembers, 0, chainMembers.Length);
            Array.Clear(chainVisits, 0, chainVisits.Length);
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!HasFrozenEffect(npc) || GetRemnant(npc) != null) continue;
                NPC root = FindLeader(npc);
                if (root != null && (root.aiStyle == 6 || root.aiStyle == 37)) affectedRoots[root.whoAmI] = root;
            }
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC npc = Main.npc[i];
                if (!IsLive(npc) || GetRemnant(npc) != null || (npc.aiStyle != 6 && npc.aiStyle != 37)) continue;
                NPC root = FindLeader(npc);
                if (!ReferenceEquals(affectedRoots[root.whoAmI], root)) continue;
                chainOwners[i] = root; chainMembers[i] = npc; chainStarts[i] = npc.position;
            }
            foreach (NPC root in affectedRoots)
            {
                if (root == null || !HasOwnFreeze(root)) continue;
                State rootState = GetState(root);
                if (rootState.RigidCaptured) continue;
                // A head freeze must not preserve gaps left by an earlier update
                // order. Align once, then retain that complete pose until thaw.
                for (int i = 0; i < Main.maxNPCs; i++)
                    if (ReferenceEquals(chainOwners[i], root)) ResolveChainMember(chainMembers[i], 0, preserveConnectedPose: true);
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    if (!ReferenceEquals(chainOwners[i], root)) continue;
                    State state = GetState(chainMembers[i]);
                    CapturePose(state);
                    if (!state.HasAuthorityPose)
                        state.RootOffset = ReferenceEquals(state.Npc, root) ? Vector2.Zero : state.Npc.position - root.position;
                    chainStarts[i] = state.Npc.position;
                }
                rootState.RigidCaptured = true;
            }
        }

        private static void ResolveChainMember(NPC npc, int depth, bool preserveConnectedPose = false)
        {
            if (!IsLive(npc) || depth >= Main.maxNPCs || !ReferenceEquals(chainMembers[npc.whoAmI], npc)) return;
            int slot = npc.whoAmI;
            if (chainVisits[slot] != 0) return;
            chainVisits[slot] = 1;
            NPC root = chainOwners[slot];
            if (root == null || ReferenceEquals(root, npc)) return;
            NPC previous = FindPrevious(npc);
            if (previous == null || !ReferenceEquals(chainOwners[previous.whoAmI], root)) return;
            ResolveChainMember(previous, depth + 1, preserveConnectedPose);
            npc.position = chainStarts[slot];
            Vector2 delta = previous.Center - npc.Center;
            float length = delta.Length();
            if (length <= .001f) return;
            float rotation = (float)Math.Atan2(delta.Y, delta.X) + 1.57f;
            // Only the transition may reuse an already aligned exact pose.
            // Live followers must still turn when direction changes at the same distance.
            if (preserveConnectedPose && Math.Abs(length - GetFollowSpacing(npc)) < .001f
                && Math.Abs(MathHelper.WrapAngle(rotation - npc.rotation)) < .00001f) return;
            Vector2 movement = delta * ((length - GetFollowSpacing(npc)) / length);
            npc.position += movement;
            npc.rotation = rotation;
            if (npc.aiStyle == 6 && (npc.type >= 87 && npc.type <= 92
                || npc.type >= 454 && npc.type <= 459 || npc.type >= 621 && npc.type <= 623))
            {
                if (movement.X < 0) npc.spriteDirection = 1;
                else if (movement.X > 0) npc.spriteDirection = -1;
            }
            npc.velocity = Vector2.Zero;
        }

        private static void FinishConnectedMovement()
        {
            if (!preparedMovement) return;
            Array.Clear(chainVisits, 0, chainVisits.Length);
            for (int i = 0; i < Main.maxNPCs; i++)
                if (IsLive(chainOwners[i]) && !HasOwnFreeze(chainOwners[i])) ResolveChainMember(chainMembers[i], 0);

            foreach (RemnantGroup group in remnantGroups.Values)
                if (group.Members.RemoveAll(static state => !IsLive(state.Npc)
                    || !ReferenceEquals(states[state.Npc.whoAmI], state)) > 0) group.TopologyDirty = true;
            RebuildCorpseGroups();
            emptyGroups.Clear();
            foreach (RemnantGroup group in remnantGroups.Values)
            {
                group.Members.RemoveAll(static state => !IsLive(state.Npc)
                    || !ReferenceEquals(states[state.Npc.whoAmI], state));
                if (group.Members.Count == 0) { emptyGroups.Add(group.Id); continue; }
                // A partial client snapshot has an incomplete collision shape.
                if (Main.netMode != NetmodeID.MultiplayerClient || group.Members.Count >= group.ExpectedMembers)
                    group.Position += FrozenDisplacement(group.Position, group.Motion, group.Members);
                foreach (State state in group.Members)
                {
                    state.Npc.position = group.Position + state.RootOffset;
                    state.Npc.velocity = Vector2.Zero;
                    RestorePose(state, state.FrameHeight);
                    state.Npc.netUpdate = true;
                }
            }
            foreach (uint id in emptyGroups) remnantGroups.Remove(id);
            preparedMovement = false;
        }

        private static void MoveFrozenBody(State root)
        {
            if (root.TerrainAnchored)
            {
                root.Npc.position = root.TickStart;
                root.Npc.velocity = Vector2.Zero;
                root.Motion.Velocity = 0f;
                root.Npc.netUpdate = true;
                return;
            }
            movingBody.Clear();
            movingBody.Add(root);
            foreach (State child in states)
                if (child != null && !child.Remnant && ReferenceEquals(child.Root, root.Npc) && IsLive(child.Npc)) movingBody.Add(child);
            Vector2 movement = FrozenDisplacement(root.TickStart, root.Motion, movingBody);
            root.Npc.position = root.TickStart + movement;
            root.Npc.velocity = new Vector2(0, root.Motion.Velocity);
            root.Npc.netUpdate = true;
        }

        private static bool HasTerrainAnchor(NPC npc)
        {
            // Plants and hooks retain their tether; tile-backed dummies and
            // invasion portals retain their world placement while frozen.
            return npc.aiStyle is 13 or 52 or 92 or 106
                || npc.aiStyle == 19 && npc.noGravity && npc.noTileCollide;
        }

        private static Vector2 FrozenDisplacement(Vector2 origin, FrozenMotion motion, List<State> members)
        {
            bool inLiquid = false;
            float targetY = float.PositiveInfinity;
            foreach (State state in members)
                FindLiquidSurface(origin + state.RootOffset, state.Npc.width, state.Npc.height,
                    state.RootOffset.Y, ref inLiquid, ref targetY);
            motion.Age++;
            if (float.IsFinite(targetY))
            {
                // Absolute displacement about a body-relative surface level,
                // never an accumulated sine added to last frame's position.
                targetY += 1.5f * (float)Math.Sin(motion.Age * .035);
                float desired = MathHelper.Clamp((targetY - origin.Y) * .12f, -4f, 2f);
                motion.Velocity = MathHelper.Lerp(motion.Velocity, desired, .18f);
            }
            else if (inLiquid) motion.Velocity = Math.Max(-4f, motion.Velocity - .2f);
            else motion.Velocity = 10f;
            float allowed = motion.Velocity;
            foreach (State state in members)
            {
                Vector2 resolved = Collision.TileCollision(origin + state.RootOffset, new Vector2(0, allowed),
                    state.Npc.width, state.Npc.height, false, false, 1);
                allowed = allowed >= 0 ? Math.Min(allowed, Math.Max(0, resolved.Y)) : Math.Max(allowed, Math.Min(0, resolved.Y));
            }
            bool blocked = Math.Abs(allowed - motion.Velocity) > .001f;
            if (blocked) motion.Velocity = 0;
            foreach (State state in members) { state.Npc.collideX = false; state.Npc.collideY = blocked; }
            return new Vector2(0, allowed);
        }

        private static void FindLiquidSurface(Vector2 position, int width, int height, float offsetY,
            ref bool inLiquid, ref float targetY)
        {
            Items.Sapphire.WaterBallLiquidSystem.FindBuoyantSurface(position, width, height, offsetY,
                ref inLiquid, ref targetY);
            Diagnostics.WaterBallLiquidDiagnostics.ObserveBuoyancy(position, width, height, inLiquid, targetY);
            if (Main.maxTilesX <= 0 || Main.maxTilesY <= 0) return;
            int firstY = Math.Max(0, (int)Math.Floor((position.Y - 12) / 16));
            int lastY = Math.Min(Main.maxTilesY - 1, (int)Math.Floor((position.Y + height + 12) / 16));
            int lastX = -1;
            // Three body columns, only nearby rows. No world-height surface scan.
            for (int sample = 0; sample < 3; sample++)
            {
                float sampleX = position.X + (sample == 0 ? 1 : sample == 1 ? width * .5f : width - 1);
                int x = Math.Clamp((int)Math.Floor(sampleX / 16), 0, Main.maxTilesX - 1);
                if (x == lastX) continue;
                lastX = x;
                for (int y = firstY; y <= lastY; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount == 0 || tile.LiquidType == LiquidID.Lava) continue;
                    float surface = y * 16f + 16f * (1f - tile.LiquidAmount / 255f);
                    if (position.Y + height > surface && position.Y < (y + 1) * 16f) inLiquid = true;
                    if (y > 0 && Main.tile[x, y - 1].LiquidAmount != 0) continue;
                    targetY = Math.Min(targetY, surface - height * .75f - offsetY);
                }
            }
        }
    }
}
