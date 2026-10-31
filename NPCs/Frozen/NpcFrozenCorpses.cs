using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed partial class NpcFrozenController
    {
        private sealed class DeathPart
        {
            internal NPC Source;
            internal uint ParentLifetime;
            internal FrozenCorpseSnapshot Snapshot;
        }

        private static uint nextLifetime;
        private static readonly List<List<DeathPart>> pendingDeaths = new();
        private static readonly bool[] retiredSlots = new bool[Main.maxNPCs];
        private static readonly List<State> splitPending = new(Main.maxNPCs);
        private static readonly List<RemnantGroup> dirtyGroups = new();

        internal static uint NewLifetime()
        {
            do { nextLifetime++; } while (nextLifetime == 0);
            return nextLifetime;
        }

        internal static bool IsCorpse(NPC npc) => npc?.ModNPC is FrozenCorpseNPC || GetRemnant(npc) != null;

        internal static bool IsBossFamily(NPC npc)
        {
            if (npc == null || IsCorpse(npc)) return false;
            // Native Eater pieces only acquire npc.boss on the final death.
            if (IsEaterPiece(npc)) return true;
            if (npc.boss) return true;
            NPC leader = FindLeader(npc);
            return leader?.boss == true || npc.realLife >= 0 && npc.realLife < Main.maxNPCs
                && Main.npc[npc.realLife]?.active == true && Main.npc[npc.realLife].boss;
        }

        private static bool IsEaterPiece(NPC npc) => npc.type >= NPCID.EaterofWorldsHead && npc.type <= NPCID.EaterofWorldsTail;

        internal static bool SuppressCorpseDeathGore(NPC npc)
        {
            if (npc == null || IsCorpse(npc)) return false;
            NPC head = npc;
            if (!IsEaterPiece(npc))
            {
                if (npc.realLife >= 0 && npc.realLife < Main.maxNPCs) head = Main.npc[npc.realLife] ?? npc;
                else
                    for (int i = 0; i < Main.maxNPCs; i++)
                    {
                        NPC previous = DeathPrevious(head);
                        if (previous == null || previous == npc) break;
                        head = previous;
                    }
            }
            if (npc.life > 0 && head.life > 0) return false;
            bool FrozenDeath(NPC part) => part.HasBuff(ModContent.BuffType<EnemyFrozen>())
                || NpcFrozenHitContext.FreezesDeath(part)
                || part.TryGetGlobalNPC(out FairyGlobalNPC fairy) && fairy.FrozenDeathHit;
            return FrozenDeath(npc) || head != npc && FrozenDeath(head);
        }

        private static int PreserveCorpseGore(On.Terraria.Gore.orig_NewGore_IEntitySource_Vector2_Vector2_int_float original,
            IEntitySource source, Vector2 position, Vector2 velocity, int type, float scale)
        {
            NPC owner = source switch
            {
                EntitySource_Death death => death.Entity as NPC,
                EntitySource_Parent parent => parent.Entity as NPC,
                EntitySource_HitEffect hit => hit.Entity as NPC,
                _ => null
            };
            // Keep native death, loot, dust and sound callbacks. Only body gore
            // allocation is suppressed; breaking an existing statue still shatters.
            return SuppressCorpseDeathGore(owner) ? Main.maxGore : original(source, position, velocity, type, scale);
        }

        private static NPC DeathPrevious(NPC npc)
        {
            if (npc.aiStyle != 6 && npc.aiStyle != 37 || npc.ai == null) return null;
            float index = npc.ai[1];
            if (!float.IsFinite(index) || index < 0 || index >= Main.maxNPCs || index != (int)index) return null;
            NPC previous = Main.npc[(int)index];
            return previous?.active == true && previous != npc && previous.aiStyle == npc.aiStyle
                && previous.ai != null && previous.ai[0] == npc.whoAmI ? previous : null;
        }

        private static bool BelongsToDeath(NPC part, NPC head)
        {
            if (part == head) return true;
            if (part.aiStyle != 6 && part.aiStyle != 37) return part.realLife == head.whoAmI;
            NPC previous = part;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                previous = DeathPrevious(previous);
                if (previous == head) return true;
                if (previous == null || previous == part) return false;
            }
            return false;
        }

        private static List<DeathPart> CaptureDeath(NPC head)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || head == null || !head.active || head.life > 0
                || head.realLife >= 0 && head.realLife != head.whoAmI || IsCorpse(head)) return null;
            bool wholeBody = head.HasBuff(ModContent.BuffType<EnemyFrozen>()) || NpcFrozenHitContext.FreezesDeath(head);
            var parts = new List<DeathPart>();
            // Eater pieces have independent health and split into living worms.
            // A lethal freeze hit cannot consume any of those surviving pieces.
            bool independentPart = IsEaterPiece(head) || DeathPrevious(head) != null;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC part = Main.npc[i];
                if (part == null || !part.active || IsCorpse(part) || independentPart && part != head
                    || !BelongsToDeath(part, head)
                    || !wholeBody && !part.HasBuff(ModContent.BuffType<EnemyFrozen>())) continue;
                NPC previous = DeathPrevious(part);
                if (previous == null && part != head) previous = head;
                parts.Add(new DeathPart { Source = part, Snapshot = FrozenCorpseSnapshot.Capture(part),
                    ParentLifetime = previous?.GetGlobalNPC<FairyGlobalNPC>().FrozenLifetime ?? 0 });
            }
            return parts.Count > 0 ? parts : null;
        }

        private static void CompletedDeath(On.Terraria.NPC.orig_checkDead original, NPC npc)
        {
            if (GetRemnant(npc) is State corpse)
            {
                if (npc.life <= 0) KillRemnant(corpse);
                return;
            }
            List<DeathPart> snapshot = CaptureDeath(npc);
            original(npc);
            // Native multiphase death vetoes may restore life or remain active.
            // Never create a replica until that exact lifetime has truly died.
            if (snapshot == null || npc.active || npc.life > 0) return;
            pendingDeaths.Add(snapshot);
            foreach (DeathPart part in snapshot)
            {
                NPC source = part.Source;
                retiredSlots[source.whoAmI] = true;
                if (!ReferenceEquals(Main.npc[source.whoAmI], source)) continue;
                source.active = false;
                ReleasePose(source, restoreMotion: false);
                if (Main.netMode == NetmodeID.Server) NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, source.whoAmI);
            }
        }

        private static NPC SpawnCorpse(FrozenCorpseSnapshot snapshot, int availableSlot)
        {
            int slot = NPC.NewNPC(new Terraria.DataStructures.EntitySource_Misc("Frozen corpse"),
                (int)snapshot.Position.X, (int)snapshot.Position.Y, ModContent.NPCType<FrozenCorpseNPC>(), Start: availableSlot);
            if (slot >= Main.maxNPCs) return null;
            NPC npc = Main.npc[slot];
            ((FrozenCorpseNPC)npc.ModNPC).Initialize(snapshot);
            return npc;
        }

        public override void PostUpdateEverything()
        {
            if (pendingDeaths.Count == 0) return;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                foreach (List<DeathPart> death in pendingDeaths)
                {
                    RemnantGroup group = CreateRemnantGroup(death[0].Snapshot.Position);
                    group.TopologyDirty = true;
                    foreach (DeathPart part in death)
                    {
                        int slot = 0;
                        while (slot < Main.maxNPCs && (Main.npc[slot]?.active == true || retiredSlots[slot])) slot++;
                        if (slot == Main.maxNPCs) break;
                        NPC npc = SpawnCorpse(part.Snapshot, slot);
                        if (npc == null) continue;
                        State state = GetState(npc);
                        state.CorpseId = part.Snapshot.SourceLifetime;
                        state.ParentCorpseId = part.ParentLifetime;
                        DetachRemnant(state, group, npc.position - group.Position);
                        npc.AddBuff(ModContent.BuffType<EnemyFrozen>(), EnemyFrozen.MaximumBuffTime, quiet: true);
                        npc.netUpdate = true;
                    }
                }
                RebuildCorpseGroups();
                FlushFrozenSnapshots();
            }
            pendingDeaths.Clear();
            Array.Clear(retiredSlots, 0, retiredSlots.Length);
        }

        private static void RebuildCorpseGroups()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            dirtyGroups.Clear();
            foreach (RemnantGroup group in remnantGroups.Values) if (group.TopologyDirty) dirtyGroups.Add(group);
            foreach (RemnantGroup old in dirtyGroups)
            {
                old.TopologyDirty = false;
                splitPending.Clear();
                foreach (State part in old.Members) if (IsLive(part.Npc) && ReferenceEquals(states[part.Npc.whoAmI], part)) splitPending.Add(part);
                old.Members.Clear();
                while (splitPending.Count > 0)
                {
                    RemnantGroup next = CreateRemnantGroup(old.Position);
                    next.Motion.Velocity = old.Motion.Velocity; next.Motion.Age = old.Motion.Age;
                    State seed = splitPending[splitPending.Count - 1];
                    splitPending.RemoveAt(splitPending.Count - 1);
                    seed.Group = null;
                    DetachRemnant(seed, next, seed.Npc.position - next.Position);
                    for (int node = 0; node < next.Members.Count; node++)
                        for (int i = splitPending.Count - 1; i >= 0; i--)
                        {
                            State candidate = splitPending[i], member = next.Members[node];
                            if (candidate.CorpseId == 0 || member.CorpseId == 0
                                || candidate.ParentCorpseId != member.CorpseId && member.ParentCorpseId != candidate.CorpseId) continue;
                            splitPending.RemoveAt(i); candidate.Group = null;
                            DetachRemnant(candidate, next, candidate.Npc.position - next.Position);
                        }
                    foreach (State member in next.Members)
                    {
                        member.Npc.netUpdate = true;
                        QueueFrozenSnapshot(member.Npc);
                    }
                }
                remnantGroups.Remove(old.Id);
            }
        }
    }
}
