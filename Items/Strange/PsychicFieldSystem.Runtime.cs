using System;
using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using SariaMod.NPCs;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public static partial class PsychicFieldSystem
    {
        internal static bool HasFields { get { EnsureFieldClusterCache(); return activeFieldIndices.Count > 0; } }
        private static readonly Vector2[] separationMoves = new Vector2[Main.maxProjectiles];
        private static readonly int[] clusterContactStamp = new int[Main.maxProjectiles + 1];
        private static readonly Func<ulong, byte, bool> liveOrigin = PsychicFieldAuthority.IsLiveField;
        private static bool hasMarkedEnemies;

        internal static void InvalidateFields()
        {
            cachedFieldUpdate = refreshedEnemyBuffsUpdate = ulong.MaxValue;
        }

        internal static void CopyActiveFields(System.Collections.Generic.List<Projectile> destination)
        {
            EnsureFieldClusterCache();
            foreach (int index in activeFieldIndices)
                if (!TryGetActiveFieldOwner(Main.projectile[index], out Player owner)
                    || cachedTeamByFieldIndex[index] != GetFieldTeam(Main.projectile[index]))
                {
                    InvalidateFields();
                    EnsureFieldClusterCache();
                    break;
                }
            destination.Clear();
            foreach (int index in activeFieldIndices)
                if (TryGetActiveFieldOwner(Main.projectile[index], out _)) destination.Add(Main.projectile[index]);
        }

        internal static void ResetRuntime()
        {
            PsychicFieldDrawSystem.ClearRetirements();
            activeFieldIndices.Clear();
            Array.Clear(gaps, 0, gaps.Length);
            Array.Clear(linkRoots, 0, linkRoots.Length);
            Array.Clear(linkSizes, 0, linkSizes.Length);
            Array.Clear(clusterMembers, 0, clusterMembers.Length);
            Array.Clear(clusterCounts, 0, clusterCounts.Length);
            clusterCount = 0; nextLinkGroup = 0;
            Array.Clear(clusterIdByFieldIndex, 0, clusterIdByFieldIndex.Length);
            Array.Clear(clusterSizeByFieldIndex, 0, clusterSizeByFieldIndex.Length);
            Array.Clear(separationMoves, 0, separationMoves.Length);
            Array.Clear(clusterContactStamp, 0, clusterContactStamp.Length);
            cachedFieldUpdate = refreshedEnemyBuffsUpdate = ulong.MaxValue;
            hasMarkedEnemies = false;
        }

        internal static void UpdateRuntime()
        {
            cachedFieldUpdate = ulong.MaxValue;
            EnsureFieldClusterCache();
            if (Main.netMode != NetmodeID.MultiplayerClient && SeparateIncompatibleFields())
            {
                cachedFieldUpdate = ulong.MaxValue;
                EnsureFieldClusterCache();
            }
            RefreshEnemyBuffs();
        }

        private static bool SeparateIncompatibleFields()
        {
            Array.Clear(separationMoves, 0, separationMoves.Length);
            float diameter = FieldRadius * 2f;
            // Only pairs that can touch, in the old every-pair order (PsychicFieldSystem.NearPairs.cs).
            FindNearFieldPairs();
            for (int pair = 0; pair < nearPairCount; pair++)
            {
                Projectile first = Main.projectile[activeFieldIndices[(int)(nearPairs[pair] >> PairIndexBits)]];
                Projectile second = Main.projectile[activeFieldIndices[(int)(nearPairs[pair] & PairIndexMask)]];
                if (PsychicFieldRules.CanLinkTeams(cachedTeamByFieldIndex[first.whoAmI], cachedTeamByFieldIndex[second.whoAmI])) continue;
                Vector2 delta = second.Center - first.Center;
                float distanceSquared = delta.LengthSquared();
                if (distanceSquared >= diameter * diameter) continue;
                float distance = MathF.Sqrt(distanceSquared);
                Vector2 direction;
                if (distance > 0.001f) direction = delta / distance;
                else
                {
                    ulong firstId = (first.ModProjectile as PsychicFieldProjectile)?.FieldId ?? (ulong)first.whoAmI;
                    ulong secondId = (second.ModProjectile as PsychicFieldProjectile)?.FieldId ?? (ulong)second.whoAmI;
                    uint hash = unchecked((uint)(firstId * 2654435761UL ^ secondId * 2246822519UL));
                    direction = (hash * (MathHelper.TwoPi / uint.MaxValue)).ToRotationVector2();
                }
                Vector2 move = direction * ((diameter - distance + 0.02f) * 0.5f);
                separationMoves[first.whoAmI] -= move;
                separationMoves[second.whoAmI] += move;
            }
            SeparateFullGroups();
            float largest = 0f;
            foreach (int index in activeFieldIndices) largest = Math.Max(largest, separationMoves[index].Length());
            if (largest <= 0.001f) return false;
            // One common scale preserves equal opposite displacements and the shared center.
            float scale = Math.Min(0.45f, 6f / largest);
            foreach (int index in activeFieldIndices)
            {
                Vector2 move = separationMoves[index] * scale;
                if (move.LengthSquared() > 0f)
                    PsychicFieldAuthority.MoveField(Main.projectile[index], Main.projectile[index].Center + move);
            }
            return true;
        }

        private static void RefreshEnemyMarksCore()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient) return;
            EnsureFieldClusterCache();
            if (activeFieldIndices.Count == 0 && !hasMarkedEnemies) return;
            using var measurement = global::SariaMod.Diagnostics.PsychicReserveDiagnostics.MeasureEnemyMarks();
            hasMarkedEnemies = false;
            Array.Clear(clusterContactStamp, 0, clusterContactStamp.Length);
            uint tick = PsychicFieldAuthority.Tick;
            for (int n = 0; n < Main.maxNPCs; n++)
            {
                NPC npc = Main.npc[n];
                if (!npc.active) continue;
                PsychicFieldGlobalNPC state = npc.GetGlobalNPC<PsychicFieldGlobalNPC>();
                state.EnsureLifetime(npc);
                state.Marks?.Prune(tick, liveOrigin);
                if (!npc.friendly && !npc.dontTakeDamage)
                {
                    for (int cluster = 1; cluster <= clusterCount; cluster++)
                    {
                        if (!ClusterContains(cluster, npc.Center)) continue;
                        for (int ordinal = 0; ordinal < clusterCounts[cluster]; ordinal++)
                        {
                            int memberIndex = clusterMembers[cluster, ordinal];
                            Projectile member = Main.projectile[memberIndex];
                            if (member.ModProjectile is PsychicFieldProjectile origin
                                && PsychicFieldAuthority.IsLiveField(origin.FieldId, (byte)GetFieldTeam(member)))
                                state.GetMarks().Touch(origin.FieldId, GetFieldTeam(member), tick);
                        }
                    }
                }
                state.RefreshSummary(npc, tick);
                hasMarkedEnemies |= state.Marks?.Count > 0;
            }
            PsychicFieldNetworking.SendChangedMarks();
        }
    }
}
