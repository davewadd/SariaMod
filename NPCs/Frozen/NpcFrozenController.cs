using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Buffs;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod
{
    // Gate the substantive dispatcher: NPC.AI is a tiny wrapper that can already
    // be inlined into compiled update callers before a wrapper detour is added.
    // Physics and the native FindFrame wrapper still run in UpdateNPC normally.
    public sealed partial class NpcFrozenController : ModSystem
    {
        private delegate void NpcAI(NPC npc);
        private delegate void NpcAIHook(NpcAI original, NPC npc);
        private delegate void FindFrame(NPC npc, int frameHeight);
        private delegate void FindFrameHook(FindFrame original, NPC npc, int frameHeight);
        private static readonly MethodInfo aiEndpoint = typeof(NPCLoader).GetMethod("NPCAI",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly MethodInfo frameEndpoint = typeof(NPCLoader).GetMethod("FindFrame",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private readonly NpcAIHook aiHook = PauseAI;
        private readonly FindFrameHook frameHook = HoldFrame;
        private static readonly State[] states = new State[Main.maxNPCs];
        private static readonly RemotePose?[] pendingPoses = new RemotePose?[Main.maxNPCs];
        private static readonly HashSet<int> diagnosedTypes = new();
        private static readonly HashSet<int> pausedTypes = new();
        private static readonly HashSet<int> resumedTypes = new();
        private static int remnantDiagnostics;
        private static Mod ownerMod;

        private struct RemotePose
        {
            internal NPC Npc;
            internal int Type, X, Direction, SpriteDirection;
            internal float Row, Rotation;
            internal double Counter;
            internal bool Remnant;
            internal uint GroupId, MotionAge;
            internal int GroupMembers;
            internal uint CorpseId, ParentCorpseId;
            internal Vector2 GroupPosition, GroupOffset;
            internal float MotionVelocity;
            internal Vector2 Position, RootOffset;
            internal bool RootWasFrozen, TerrainAnchored;
        }

        private sealed class State
        {
            internal NPC Npc, Root, Previous;
            internal int Type, RootType, PreviousType;
            internal Rectangle Frame;
            internal int FrameHeight, Direction, SpriteDirection;
            internal double FrameCounter;
            internal float Rotation;
            internal Vector2 RootOffset, TickStart, ResumeVelocity;
            internal ulong UpdatedTick;
            internal ulong PositionCapturedTick;
            internal bool PositionCaptured;
            internal bool Updated, PositionResolved, InitializedFrame, RootWasFrozen;
            internal bool Remnant;
            internal bool RigidCaptured;
            internal bool HasAuthorityPose;
            internal bool TerrainAnchored;
            internal readonly FrozenMotion Motion = new();
            internal RemnantGroup Group;
            internal uint CorpseId, ParentCorpseId;
        }

        public override void Load()
        {
            ownerMod = Mod;
            HookEndpointManager.Add(aiEndpoint, aiHook);
            HookEndpointManager.Add(frameEndpoint, frameHook);
            On.Terraria.NPC.checkDead += CompletedDeath;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float += PreserveCorpseGore;
            On.Terraria.NetMessage.SendData += SendCompletedFrozenSnapshot;
        }

        public override void Unload()
        {
            HookEndpointManager.Remove(frameEndpoint, frameHook);
            HookEndpointManager.Remove(aiEndpoint, aiHook);
            On.Terraria.NPC.checkDead -= CompletedDeath;
            On.Terraria.Gore.NewGore_IEntitySource_Vector2_Vector2_int_float -= PreserveCorpseGore;
            On.Terraria.NetMessage.SendData -= SendCompletedFrozenSnapshot;
            Clear();
            ownerMod = null;
        }

        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();

        private static void Clear()
        {
            Array.Clear(states, 0, states.Length);
            Array.Clear(pendingPoses, 0, pendingPoses.Length);
            diagnosedTypes.Clear();
            pausedTypes.Clear();
            resumedTypes.Clear();
            remnantDiagnostics = 0;
            ClearMovement();
            pendingDeaths.Clear();
            Array.Clear(retiredSlots, 0, retiredSlots.Length);
            dirtyGroups.Clear(); splitPending.Clear();
            ClearFrozenSynchronization();
        }

        internal static void Reset(NPC npc)
        {
            if (npc == null || (uint)npc.whoAmI >= states.Length) return;
            states[npc.whoAmI] = null;
            pendingPoses[npc.whoAmI] = null;
            // SetDefaults/Transform may reuse an object. Dependent frozen poses
            // belong to the old body even when reference and type happen to match.
            for (int i = 0; i < states.Length; i++)
                if (states[i]?.Root?.whoAmI == npc.whoAmI || states[i]?.Previous?.whoAmI == npc.whoAmI)
                    states[i] = null;
        }

        private static void ReleasePose(NPC npc, bool restoreMotion = true)
        {
            if (npc == null || (uint)npc.whoAmI >= states.Length) return;
            State state = states[npc.whoAmI];
            states[npc.whoAmI] = null;
            if (state != null && ReferenceEquals(state.Npc, npc) && state.Type == npc.type
                && IsLive(npc) && !HasFrozenEffect(npc)) QueueFrozenSnapshot(npc);
            // Restore steering momentum only at an actual segmented-head thaw.
            // Death, transformation, slot reuse and received snapshots must not
            // apply an old velocity to a different lifetime or authority state.
            if (!restoreMotion || Main.netMode == NetmodeID.MultiplayerClient || state == null
                || !IsLive(npc) || !ReferenceEquals(state.Npc, npc) || state.Type != npc.type
                || state.Remnant
                || state.Root != null || (npc.aiStyle != 6 && npc.aiStyle != 37)
                || HasFrozenEffect(npc) || !ReferenceEquals(FindLeader(npc), npc)) return;
            npc.velocity = state.ResumeVelocity;
            npc.oldVelocity = state.ResumeVelocity;
            npc.collideX = npc.collideY = false;
            npc.netUpdate = true;
            if (resumedTypes.Count < 64 && resumedTypes.Add(npc.type))
                ownerMod?.Logger.Info($"[FrozenThaw] NPC={npc.whoAmI} type={npc.type}; restored segmented-head velocity={npc.velocity}.");
        }

        private static bool IsLive(NPC npc)
            => npc != null && npc.active && npc.life > 0 && (uint)npc.whoAmI < Main.maxNPCs
                && ReferenceEquals(Main.npc[npc.whoAmI], npc);

        private static bool HasOwnFreeze(NPC npc)
            => IsLive(npc) && !IsBossFamily(npc) && npc.HasBuff(ModContent.BuffType<EnemyFrozen>());

        public static bool HasFrozenEffect(NPC npc)
        {
            if (ReferenceEquals(FrozenCorpseNPC.DrawingProxy, npc) && npc != null) return true;
            if (!IsLive(npc)) return false;
            if (GetRemnant(npc) != null) return true;
            return HasOwnFreeze(npc) || HasOwnFreeze(FindLeader(npc));
        }

        private static State GetRemnant(NPC npc)
        {
            if (npc == null || (uint)npc.whoAmI >= states.Length) return null;
            State state = states[npc.whoAmI];
            return state != null && state.Remnant && ReferenceEquals(state.Npc, npc)
                && state.Type == npc.type ? state : null;
        }

        internal static NPC GetFreezeSource(NPC npc)
        {
            NPC leader = FindLeader(npc);
            return HasOwnFreeze(leader) ? leader : HasOwnFreeze(npc) ? npc : null;
        }

        // ai[1] is the predecessor for the installed worm and Destroyer AIs.
        // Its reciprocal ai[0] link prevents unrelated/reused slots being followed.
        private static NPC FindPrevious(NPC npc, NPC dyingHead = null)
        {
            if (npc.aiStyle != 6 && npc.aiStyle != 37 || npc.ai == null || npc.ai.Length < 2) return null;
            float index = npc.ai[1];
            if (!float.IsFinite(index) || index < 0 || index >= Main.maxNPCs || index != (int)index) return null;
            NPC previous = Main.npc[(int)index];
            return (IsLive(previous) || dyingHead != null && ReferenceEquals(previous, dyingHead))
                && !ReferenceEquals(previous, npc) && previous.aiStyle == npc.aiStyle
                && previous.ai != null && previous.ai.Length > 0 && previous.ai[0] == npc.whoAmI
                ? previous : null;
        }

        internal static NPC FindLeader(NPC npc)
        {
            if (!IsLive(npc)) return null;
            // Vanilla worm/Destroyer links must reach their actual head. realLife
            // alone can still name a reused slot after a predecessor has died.
            if (npc.aiStyle != 6 && npc.aiStyle != 37
                && npc.realLife >= 0 && npc.realLife < Main.maxNPCs && npc.realLife != npc.whoAmI)
            {
                NPC root = Main.npc[npc.realLife];
                if (IsLive(root) && (root.realLife < 0 || root.realLife == root.whoAmI)) return root;
            }
            NPC current = npc;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC previous = FindPrevious(current);
                if (previous == null) return current;
                if (ReferenceEquals(previous, npc)) return npc;
                current = previous;
            }
            return npc; // Malformed cycles cannot freeze an unrelated chain.
        }

        private static void DetachRemnant(State state, RemnantGroup group, Vector2 offset)
        {
            if (state.Group != group)
            {
                state.Group?.Members.Remove(state);
                state.Group = group;
                group.Members.Add(state);
            }
            state.Remnant = true;
            state.TerrainAnchored = false;
            state.Root = state.Previous = null;
            state.RootType = state.PreviousType = 0;
            state.RootWasFrozen = false;
            state.RootOffset = offset;
            state.ResumeVelocity = Vector2.Zero;
            NPC npc = state.Npc;
            npc.buffImmune[ModContent.BuffType<EnemyFrozen>()] = false;
            npc.realLife = -1;
            npc.ai[0] = npc.ai[1] = npc.ai[3] = 0;
        }

        private static void KillRemnant(State state)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            NPC npc = state.Npc;
            if (state.Group != null) { state.Group.Members.Remove(state); state.Group.TopologyDirty = true; }
            ReleasePose(npc, restoreMotion: false);
            pendingPoses[npc.whoAmI] = null;
            if (npc == null || !npc.active || !ReferenceEquals(Main.npc[npc.whoAmI], npc)) return;
            // Match native linked-body cleanup. The head already awarded its
            // death/loot callbacks; never run them again for its remains.
            bool brokenByDamage = npc.life <= 0;
            npc.life = 0;
            SariaMod.PlayFrozenHitEffect(npc.whoAmI);
            // checkDead runs before the server relays the player's hit. Without
            // this native death-effect event, SyncNPC deactivates the observer's
            // copy first and its later StrikeNPC never reaches the ice gores.
            // The existing death-gore guard prevents duplicates on the hitter.
            if (Main.netMode == NetmodeID.Server && brokenByDamage)
                NetMessage.SendData(MessageID.DamageNPC, -1, -1, null, npc.whoAmI, -1);
            npc.active = false;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
        }

        private static State GetState(NPC npc)
        {
            State state = states[npc.whoAmI];
            if (GetRemnant(npc) is State remnant) return remnant;
            NPC leader = FindLeader(npc);
            if (ReferenceEquals(leader, npc)) leader = null;
            NPC previous = FindPrevious(npc);
            if (state != null && ReferenceEquals(state.Npc, npc) && state.Type == npc.type
                && ReferenceEquals(state.Root, leader) && state.RootType == (leader?.type ?? 0)
                && ReferenceEquals(state.Previous, previous) && state.PreviousType == (previous?.type ?? 0))
            {
                bool frozenRoot = HasOwnFreeze(leader);
                if (state.RootWasFrozen != frozenRoot)
                {
                    // A separately frozen follower may have travelled around a
                    // live leader. Freeze the current shape, not its older offset.
                    if (!state.HasAuthorityPose)
                        state.RootOffset = leader == null ? Vector2.Zero : npc.position - leader.position;
                    if (frozenRoot) CapturePose(state);
                    state.RootWasFrozen = frozenRoot;
                    state.PositionResolved = false;
                }
                return state;
            }
            state = new State
            {
                Npc = npc, Type = npc.type, Root = leader, RootType = leader?.type ?? 0,
                Previous = previous, PreviousType = previous?.type ?? 0,
                RootOffset = leader == null ? Vector2.Zero : npc.position - leader.position,
                ResumeVelocity = npc.velocity,
                Frame = npc.frame, FrameHeight = Main.dedServ ? 1 : Math.Max(1, npc.frame.Height),
                FrameCounter = npc.frameCounter, Direction = npc.direction,
                SpriteDirection = npc.spriteDirection, Rotation = npc.rotation,
                InitializedFrame = npc.frame.Width > 0 && npc.frame.Height > 0,
                RootWasFrozen = HasOwnFreeze(leader), TerrainAnchored = HasTerrainAnchor(npc)
            };
            states[npc.whoAmI] = state;
            if (pendingPoses[npc.whoAmI] is RemotePose pending && ReferenceEquals(pending.Npc, npc) && pending.Type == npc.type)
            {
                ApplyRemotePose(state, pending);
                pendingPoses[npc.whoAmI] = null;
            }
            if (Main.netMode == NetmodeID.Server)
            {
                npc.netUpdate = true;
                // Starting freeze cannot wait behind the native movement throttle.
                QueueFrozenSnapshot(npc);
            }
            if (diagnosedTypes.Count < 64 && diagnosedTypes.Add(npc.type))
                ownerMod?.Logger.Info($"[FrozenPose] NPC={npc.whoAmI} type={npc.type} aiStyle={npc.aiStyle} leader={leader?.whoAmI ?? npc.whoAmI} ownBuff={HasOwnFreeze(npc)} frame={npc.frame} frameCounter={npc.frameCounter}; captured pose.");
            return state;
        }

        private static void CapturePose(State state)
        {
            // Received poses may be waiting for their leader's freeze packet.
            // First-chain alignment must not replace them with a locally animated frame.
            if (Main.netMode == NetmodeID.MultiplayerClient && state.HasAuthorityPose) return;
            NPC npc = state.Npc;
            state.Frame = npc.frame;
            state.FrameHeight = Main.dedServ ? 1 : Math.Max(1, npc.frame.Height);
            state.FrameCounter = npc.frameCounter;
            state.Direction = npc.direction;
            state.SpriteDirection = npc.spriteDirection;
            state.Rotation = npc.rotation;
            state.InitializedFrame = npc.frame.Width > 0 && npc.frame.Height > 0;
        }

        private static void PauseAI(NpcAI original, NPC npc)
        {
            if (GetRemnant(npc) is State remnant && !HasOwnFreeze(npc))
            {
                KillRemnant(remnant);
                return;
            }
            if (!HasFrozenEffect(npc))
            {
                ReleasePose(npc);
                original(npc);
                return;
            }
            FairyGlobalNPC.RestoreAggroRelocation();
            State state = GetState(npc);
            if (pausedTypes.Count < 64 && pausedTypes.Add(npc.type))
                ownerMod?.Logger.Info($"[FrozenAIGate] NPC={npc.whoAmI} type={npc.type} aiStyle={npc.aiStyle} leader={state.Root?.whoAmI ?? npc.whoAmI}; NPCLoader.NPCAI skipped before vanilla/mod AI, velocityBefore={npc.velocity}.");
            if (!state.PositionCaptured || state.PositionCapturedTick != Main.GameUpdateCount)
                state.TickStart = npc.position;
            Performance.FrozenMovementDiagnostics.Record(npc, state.TickStart);
            state.UpdatedTick = Main.GameUpdateCount;
            state.Updated = true;
            state.PositionResolved = false;
            if (npc.TryGetGlobalNPC(out FairyGlobalNPC fairy))
                fairy.UpdateFrozenState(npc);
            // Native species gravity/drag may still run after AI. Our one final
            // movement owner resolves from TickStart after that native update.
            npc.velocity = Vector2.Zero;
            RestorePose(state, state.FrameHeight);
        }

        private static void HoldFrame(FindFrame original, NPC npc, int frameHeight)
        {
            if (!HasFrozenEffect(npc))
            {
                ReleasePose(npc);
                original(npc, frameHeight);
                return;
            }
            State state = GetState(npc);
            if (!state.InitializedFrame)
            {
                // A just-spawned NPC can freeze before its first frame exists.
                // Initialize its source rectangle once, then hold that pose.
                original(npc, frameHeight);
                state.Frame.Width = npc.frame.Width;
                state.Frame.Height = npc.frame.Height;
                state.InitializedFrame = true;
            }
            else
            {
                // NPC.FindFrame adds this before dispatch. VanillaFindFrame
                // normally removes it, including on a dedicated server.
                npc.position -= npc.netOffset;
            }
            RestorePose(state, frameHeight);
        }

        private static void RestorePose(State state, int frameHeight)
        {
            NPC npc = state.Npc;
            Rectangle frame = state.Frame;
            // Dedicated servers use frameHeight=1. Send a frame row rather than
            // applying their one-pixel coordinates directly to client artwork.
            frame.Y = (int)((double)frame.Y * frameHeight / state.FrameHeight);
            if (frame.Height <= 1 || frame.Height == state.FrameHeight) frame.Height = frameHeight;
            if (frame.Width <= 0) frame.Width = npc.frame.Width;
            npc.frame = frame;
            npc.frameCounter = state.FrameCounter;
            if (state.Root == null || state.RootWasFrozen)
            {
                npc.direction = state.Direction;
                npc.spriteDirection = state.SpriteDirection;
                npc.rotation = state.Rotation;
            }
        }

        private static void ResolvePosition(State state, int depth)
        {
            if (depth >= Main.maxNPCs || state.PositionResolved || state.Root == null) return;
            NPC npc = state.Npc;
            if (!IsLive(state.Root) || state.Root.type != state.RootType) return;
            if (HasOwnFreeze(state.Root) || state.Previous == null)
                npc.position = state.Root.position + state.RootOffset;
            npc.velocity = Vector2.Zero;
            state.PositionResolved = true;
        }

        private static int GetFollowSpacing(NPC npc)
        {
            // Movement-only rules from the installed AI_006_Worms and
            // AI_037_Destroyer. Attack/spawn logic remains behind the AI gate.
            if (npc.aiStyle == 37) return (int)(44f * npc.scale);
            if (npc.type >= 87 && npc.type <= 92) return 42;
            if (npc.type >= 454 && npc.type <= 459) return 36;
            if (npc.type >= 13 && npc.type <= 15) return Main.getGoodWorld ? 62 : (int)(npc.width * npc.scale);
            if (npc.type >= 513 && npc.type <= 515) return npc.width - 6;
            if (npc.type >= 412 && npc.type <= 414) return npc.width + 6;
            if (npc.type >= 621 && npc.type <= 623) return 24;
            return npc.width;
        }

        public override void PreUpdateNPCs()
        {
            updatingFrozenNPCs = true;
            foreach (State state in states) if (state != null) state.Updated = false;
            if (Main.netMode != NetmodeID.MultiplayerClient)
                for (int i = 0; i < states.Length; i++)
                    if (states[i] is State remnant && remnant.Remnant
                        && !HasOwnFreeze(remnant.Npc)) KillRemnant(remnant);
            RebuildCorpseGroups();
            PrepareConnectedChains();
            // Capture all linked offsets before any NPC integrates its movement.
            // This also covers a head whose slot updates before its body pieces.
            for (int i = 0; i < Main.maxNPCs; i++)
                if (HasFrozenEffect(Main.npc[i]))
                {
                    State state = GetState(Main.npc[i]);
                    // Own the starting position before any per-NPC movement
                    // hooks run, including code surrounding the native AI call.
                    state.TickStart = state.Npc.position;
                    state.PositionCapturedTick = Main.GameUpdateCount;
                    state.PositionCaptured = true;
                    // Native smoothing is per NPC and tears a rigid body apart.
                    // Frozen physics already predicts the shared body translation.
                    Main.npc[i].netOffset = Vector2.Zero;
                }
        }

        public override void PostUpdateNPCs()
        {
            // All leaders have now integrated velocity/collision. Reconcile once
            // more so a lower-index child never lags behind a higher-index head.
            for (int i = 0; i < states.Length; i++)
            {
                State state = states[i];
                if (state == null) continue;
                if (!HasFrozenEffect(state.Npc) || state.Type != state.Npc.type
                    || !ReferenceEquals(FindLeader(state.Npc), state.Root ?? state.Npc))
                {
                    ReleasePose(state.Npc);
                    continue;
                }
                state.PositionResolved = false;
            }
            for (int i = 0; i < states.Length; i++)
            {
                State state = states[i];
                if (state == null || state.Root != null || !state.Updated || state.UpdatedTick != Main.GameUpdateCount) continue;
                if (!state.Remnant) MoveFrozenBody(state);
            }
            for (int i = 0; i < states.Length; i++)
                if (states[i] != null) ResolvePosition(states[i], 0);
            FinishConnectedMovement();
            foreach (State state in states) if (state != null) state.Updated = false;
            updatingFrozenNPCs = false;
            FlushFrozenSnapshots();
        }

        internal static void SendPose(NPC npc, BitWriter bits, BinaryWriter writer)
        {
            bool frozen = HasFrozenEffect(npc);
            bits.WriteBit(frozen);
            bits.WriteBit(GetRemnant(npc) != null);
            if (!frozen) return;
            State state = GetState(npc);
            bits.WriteBit(state.TerrainAnchored);
            writer.Write(state.Frame.X);
            writer.Write((float)state.Frame.Y / state.FrameHeight);
            writer.Write(state.FrameCounter);
            writer.Write(state.Rotation);
            writer.Write((sbyte)state.Direction);
            writer.Write((sbyte)state.SpriteDirection);
            writer.Write(npc.position.X); writer.Write(npc.position.Y);
            writer.Write(state.RootOffset.X); writer.Write(state.RootOffset.Y);
            writer.Write(state.RootWasFrozen);
            writer.Write(state.Motion.Velocity); writer.Write(state.Motion.Age);
            if (state.Remnant)
            {
                writer.Write(state.Group.Id);
                writer.Write(state.Group.Position.X); writer.Write(state.Group.Position.Y);
                writer.Write(state.RootOffset.X); writer.Write(state.RootOffset.Y);
                writer.Write(state.Group.Motion.Velocity); writer.Write(state.Group.Motion.Age);
                writer.Write((ushort)state.Group.Members.Count);
                writer.Write(state.CorpseId); writer.Write(state.ParentCorpseId);
            }
        }

        internal static void ReceivePose(NPC npc, BitReader bits, BinaryReader reader)
        {
            bool frozen = bits.ReadBit(), remnant = bits.ReadBit();
            if (!frozen) { ReleasePose(npc, restoreMotion: false); pendingPoses[npc.whoAmI] = null; return; }
            bool terrainAnchored = bits.ReadBit();
            int frameX = reader.ReadInt32();
            float row = reader.ReadSingle();
            double counter = reader.ReadDouble();
            float rotation = reader.ReadSingle();
            int direction = reader.ReadSByte(), spriteDirection = reader.ReadSByte();
            Vector2 position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            Vector2 rootOffset = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            bool rootWasFrozen = reader.ReadBoolean();
            float livingVelocity = reader.ReadSingle();
            uint livingAge = reader.ReadUInt32();
            uint groupId = 0, age = 0;
            int groupMembers = 0;
            uint corpseId = 0, parentCorpseId = 0;
            Vector2 groupPosition = Vector2.Zero, groupOffset = Vector2.Zero;
            float motionVelocity = 0;
            if (remnant)
            {
                groupId = reader.ReadUInt32();
                groupPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                groupOffset = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                motionVelocity = reader.ReadSingle(); age = reader.ReadUInt32();
                groupMembers = reader.ReadUInt16();
                corpseId = reader.ReadUInt32(); parentCorpseId = reader.ReadUInt32();
                if (groupId == 0 || !float.IsFinite(groupPosition.X) || !float.IsFinite(groupPosition.Y)
                    || !float.IsFinite(groupOffset.X) || !float.IsFinite(groupOffset.Y) || !float.IsFinite(motionVelocity)
                    || groupMembers < 1 || groupMembers > Main.maxNPCs) return;
            }
            if (!float.IsFinite(row) || row < 0 || row > 65535 || !double.IsFinite(counter)
                || !float.IsFinite(rotation) || frameX < 0 || frameX > 1048576
                || !float.IsFinite(position.X) || !float.IsFinite(position.Y)
                || !float.IsFinite(rootOffset.X) || !float.IsFinite(rootOffset.Y) || !float.IsFinite(livingVelocity)) return;
            var pose = new RemotePose { Npc = npc, Type = npc.type, X = frameX, Row = row,
                Counter = counter, Rotation = rotation, Direction = direction, SpriteDirection = spriteDirection, Remnant = remnant,
                GroupId = groupId, GroupPosition = groupPosition, GroupOffset = groupOffset, MotionVelocity = motionVelocity,
                MotionAge = remnant ? age : livingAge, GroupMembers = groupMembers, CorpseId = corpseId, ParentCorpseId = parentCorpseId,
                Position = position, RootOffset = rootOffset, RootWasFrozen = rootWasFrozen, TerrainAnchored = terrainAnchored };
            if (!remnant) pose.MotionVelocity = livingVelocity;
            npc.netOffset = Vector2.Zero;
            // A child snapshot can precede its leader's buff snapshot. Keep just
            // the authority pose until that link actually becomes frozen.
            if (!remnant && !HasFrozenEffect(npc)) { pendingPoses[npc.whoAmI] = pose; return; }
            State state = GetState(npc);
            ApplyRemotePose(state, pose);
            RestorePose(state, state.FrameHeight);
        }

        private static void ApplyRemotePose(State state, RemotePose pose)
        {
            bool firstAuthority = !state.HasAuthorityPose;
            state.HasAuthorityPose = true;
            if (pose.Remnant)
            {
                // Split groups get monotonically newer identities. Late packets
                // from the old connected body cannot glue broken parts together.
                if (state.Remnant && state.Group != null && pose.GroupId < state.Group.Id)
                {
                    state.Npc.position = state.Group.Position + state.RootOffset;
                    state.Npc.netOffset = Vector2.Zero;
                    return;
                }
                if (!remnantGroups.TryGetValue(pose.GroupId, out RemnantGroup group))
                {
                    group = new RemnantGroup { Id = pose.GroupId, Position = pose.GroupPosition };
                    remnantGroups.Add(group.Id, group);
                }
                // A later member packet must not rewind an already newer group.
                if (!group.HasSnapshot || pose.MotionAge > group.LastSnapshotAge)
                {
                    group.Position = pose.GroupPosition;
                    group.Motion.Velocity = pose.MotionVelocity;
                    group.Motion.Age = pose.MotionAge;
                    group.LastSnapshotAge = pose.MotionAge;
                    group.HasSnapshot = true;
                    group.ExpectedMembers = pose.GroupMembers;
                }
                DetachRemnant(state, group, pose.GroupOffset);
                state.CorpseId = pose.CorpseId; state.ParentCorpseId = pose.ParentCorpseId;
                state.Npc.position = group.Position + state.RootOffset;
            }
            else
            {
                state.RootOffset = pose.RootOffset;
                state.RootWasFrozen = pose.RootWasFrozen;
                state.TerrainAnchored = pose.TerrainAnchored;
                state.Motion.Velocity = pose.MotionVelocity;
                state.Motion.Age = pose.MotionAge;
                state.Npc.position = pose.Position;
                state.TickStart = pose.Position;
                // The server already captured this shape. Do not realign it from
                // the owner's earlier prediction or a partially received chain.
                state.RigidCaptured = state.Root == null;
            }
            state.Npc.netOffset = Vector2.Zero;
            if (firstAuthority) LogFrozenSnapshot(state, pose);
            state.Frame.X = pose.X;
            state.Frame.Y = (int)(pose.Row * state.FrameHeight);
            state.FrameCounter = pose.Counter;
            state.Rotation = pose.Rotation;
            state.Direction = pose.Direction;
            state.SpriteDirection = pose.SpriteDirection;
        }
    }
}
