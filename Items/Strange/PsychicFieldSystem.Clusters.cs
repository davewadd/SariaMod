using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Netcode;
using Terraria;
using Terraria.ID;

namespace SariaMod.Items.Strange
{
    public static partial class PsychicFieldSystem
    {
        private static readonly int[] linkRoots = new int[Main.maxProjectiles];
        private static readonly int[] linkSizes = new int[Main.maxProjectiles];
        private static readonly int[,] clusterMembers = new int[Main.maxProjectiles + 1, PsychicFieldRules.MaximumLinkedFields];
        private static readonly int[] clusterCounts = new int[Main.maxProjectiles + 1];
        private static readonly Vector2[] clusterMinimum = new Vector2[Main.maxProjectiles + 1];
        private static readonly Vector2[] clusterMaximum = new Vector2[Main.maxProjectiles + 1];
        private static readonly Comparison<int> fieldOrder = CompareFields;
        private static int clusterCount;
        private static ulong nextLinkGroup;

        private static int CompareFields(int first, int second)
            => ((PsychicFieldProjectile)Main.projectile[first].ModProjectile).FieldId.CompareTo(
                ((PsychicFieldProjectile)Main.projectile[second].ModProjectile).FieldId);

        internal static bool AreFieldsLinked(Projectile first, Projectile second)
        {
            if (!CanFieldsFuse(first, second)) return false;
            EnsureFieldClusterCache();
            int group = clusterIdByFieldIndex[first.whoAmI];
            return group > 0 && group == clusterIdByFieldIndex[second.whoAmI];
        }

        private static int LinkRoot(int index)
        {
            while (linkRoots[index] != index)
            {
                linkRoots[index] = linkRoots[linkRoots[index]];
                index = linkRoots[index];
            }
            return index;
        }

        private static void MergeLinks(int first, int second)
        {
            int a = LinkRoot(first), b = LinkRoot(second);
            if (a == b || linkSizes[a] + linkSizes[b] > PsychicFieldRules.MaximumLinkedFields) return;
            if (CompareFields(a, b) > 0) { int swap = a; a = b; b = swap; }
            linkRoots[b] = a;
            linkSizes[a] += linkSizes[b];
        }

        private static void EnsureFieldClusterCache()
        {
            if (cachedFieldUpdate == Main.GameUpdateCount) return;
            cachedFieldUpdate = Main.GameUpdateCount;
            activeFieldIndices.Clear();
            Array.Clear(clusterIdByFieldIndex, 0, clusterIdByFieldIndex.Length);
            Array.Clear(clusterSizeByFieldIndex, 0, clusterSizeByFieldIndex.Length);
            Array.Clear(clusterCounts, 0, clusterCounts.Length);
            clusterCount = 0;
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile field = Main.projectile[i];
                if (!TryGetActiveFieldOwner(field, out Player owner)) continue;
                activeFieldIndices.Add(i);
                cachedTeamByFieldIndex[i] = GetFieldTeam(field);
                linkRoots[i] = i; linkSizes[i] = 1;
            }
            activeFieldIndices.Sort(fieldOrder);
            if (Main.netMode == NetmodeID.MultiplayerClient) ReadAcceptedLinks();
            else BuildAcceptedLinks();
            foreach (int index in activeFieldIndices)
            {
                int root = LinkRoot(index);
                int cluster = clusterIdByFieldIndex[root];
                if (cluster == 0) clusterIdByFieldIndex[root] = cluster = ++clusterCount;
                clusterIdByFieldIndex[index] = cluster;
                clusterSizeByFieldIndex[index] = linkSizes[root];
                Vector2 center = Main.projectile[index].Center;
                if (clusterCounts[cluster] == 0) clusterMinimum[cluster] = clusterMaximum[cluster] = center;
                else
                {
                    clusterMinimum[cluster] = Vector2.Min(clusterMinimum[cluster], center);
                    clusterMaximum[cluster] = Vector2.Max(clusterMaximum[cluster], center);
                }
                clusterMembers[cluster, clusterCounts[cluster]++] = index;
            }
            if (Main.netMode != NetmodeID.MultiplayerClient) PublishAcceptedLinks();
            PrepareGaps();
        }

        private static void BuildAcceptedLinks()
        {
            float diameterSquared = FieldRadius * FieldRadius * 4f;
            // Only pairs that can touch, in the old every-pair order (PsychicFieldSystem.NearPairs.cs).
            FindNearFieldPairs();
            // Retain connected members before admitting any new field or merging groups.
            for (int pass = 0; pass < 2; pass++)
            for (int pair = 0; pair < nearPairCount; pair++)
            {
                int firstIndex = activeFieldIndices[(int)(nearPairs[pair] >> PairIndexBits)];
                int secondIndex = activeFieldIndices[(int)(nearPairs[pair] & PairIndexMask)];
                Projectile first = Main.projectile[firstIndex];
                Projectile second = Main.projectile[secondIndex];
                var firstField = (PsychicFieldProjectile)first.ModProjectile;
                var secondField = (PsychicFieldProjectile)second.ModProjectile;
                if (pass == 0 && (firstField.LinkGroupId == 0 || firstField.LinkGroupId != secondField.LinkGroupId)) continue;
                if (!PsychicFieldRules.CanLinkTeams(cachedTeamByFieldIndex[firstIndex], cachedTeamByFieldIndex[secondIndex])
                    || Vector2.DistanceSquared(first.Center, second.Center) > diameterSquared
                    || LinkRoot(firstIndex) == LinkRoot(secondIndex)) continue;
                MergeLinks(firstIndex, secondIndex);
            }
        }

        private static void ReadAcceptedLinks()
        {
            foreach (int index in activeFieldIndices)
            {
                var field = (PsychicFieldProjectile)Main.projectile[index].ModProjectile;
                if (field.LinkGroupId == 0 || field.LinkMemberCount < 2
                    || field.LinkMemberCount > PsychicFieldRules.MaximumLinkedFields || LinkRoot(index) != index) continue;
                int found = 0;
                ulong previousId = 0;
                bool valid = true;
                foreach (int candidate in activeFieldIndices)
                {
                    var other = (PsychicFieldProjectile)Main.projectile[candidate].ModProjectile;
                    if (other.FieldWorld != field.FieldWorld || other.LinkGroupId != field.LinkGroupId) continue;
                    found++;
                    valid &= other.LinkMemberCount == field.LinkMemberCount && other.FieldId != previousId
                        && CanFieldsFuse(field.Projectile, other.Projectile);
                    previousId = other.FieldId;
                }
                // Native projectile packets arrive separately. Wait for the complete new group.
                if (!valid || found != field.LinkMemberCount) continue;
                foreach (int candidate in activeFieldIndices)
                {
                    var other = (PsychicFieldProjectile)Main.projectile[candidate].ModProjectile;
                    if (other.FieldWorld == field.FieldWorld && other.LinkGroupId == field.LinkGroupId)
                        MergeLinks(index, candidate);
                }
            }
        }

        private static void PublishAcceptedLinks()
        {
            Span<byte> layouts = stackalloc byte[PsychicFieldRules.MaximumLinkedFields];
            for (int group = 1; group <= clusterCount; group++)
            {
                byte count = (byte)clusterCounts[group];
                var first = (PsychicFieldProjectile)Main.projectile[clusterMembers[group, 0]].ModProjectile;
                ulong token = first.LinkGroupId;
                bool unchanged = token != 0;
                for (int m = 0; m < count; m++)
                {
                    var field = (PsychicFieldProjectile)Main.projectile[clusterMembers[group, m]].ModProjectile;
                    unchanged &= field.LinkGroupId == token && field.LinkMemberCount == count;
                }
                if (unchanged) continue;
                if (nextLinkGroup == ulong.MaxValue) continue;
                token = ++nextLinkGroup;
                int used = 0;
                for (int m = 0; m < Math.Min(count, (byte)5); m++)
                {
                    byte choice = ((PsychicFieldProjectile)Main.projectile[clusterMembers[group, m]].ModProjectile).VisualLayout;
                    if (choice >= 5 || (used & (1 << choice)) != 0)
                    {
                        choice = 0;
                        while ((used & (1 << choice)) != 0) choice++;
                    }
                    layouts[m] = choice; used |= 1 << choice;
                }
                if (count == 6)
                {
                    Vector2 center = Main.projectile[clusterMembers[group, 5]].Center;
                    float farthest = -1f;
                    for (int m = 0; m < 5; m++)
                    {
                        float distance = Vector2.DistanceSquared(center, Main.projectile[clusterMembers[group, m]].Center);
                        if (distance > farthest) { farthest = distance; layouts[5] = layouts[m]; }
                    }
                }
                for (int m = 0; m < count; m++)
                    PsychicFieldAuthority.SetLink((PsychicFieldProjectile)Main.projectile[clusterMembers[group, m]].ModProjectile, token, count, layouts[m]);
            }
        }

        private static void SeparateFullGroups()
        {
            float diameter = FieldRadius * 2f;
            // Only groups with a touching pair, in the old every-pair order.
            FindNearGroupPairs();
            for (int pair = 0; pair < nearGroupPairCount; pair++)
            {
                int a = (int)(nearGroupPairs[pair] >> PairIndexBits), b = (int)(nearGroupPairs[pair] & PairIndexMask);
                if (clusterMinimum[a].X - clusterMaximum[b].X >= diameter || clusterMinimum[b].X - clusterMaximum[a].X >= diameter
                    || clusterMinimum[a].Y - clusterMaximum[b].Y >= diameter || clusterMinimum[b].Y - clusterMaximum[a].Y >= diameter) continue;
                Projectile first = Main.projectile[clusterMembers[a, 0]];
                Projectile second = Main.projectile[clusterMembers[b, 0]];
                if (!PsychicFieldRules.CanLinkTeams(cachedTeamByFieldIndex[first.whoAmI], cachedTeamByFieldIndex[second.whoAmI])) continue;
                float overlap = 0f;
                Vector2 firstCenter = Vector2.Zero, secondCenter = Vector2.Zero;
                for (int i = 0; i < clusterCounts[a]; i++)
                {
                    Vector2 point = Main.projectile[clusterMembers[a, i]].Center;
                    firstCenter += point;
                    for (int j = 0; j < clusterCounts[b]; j++)
                    {
                        float squared = Vector2.DistanceSquared(point, Main.projectile[clusterMembers[b, j]].Center);
                        if (squared < diameter * diameter) overlap = Math.Max(overlap, diameter - MathF.Sqrt(squared) + .02f);
                    }
                }
                if (overlap <= 0f) continue;
                for (int j = 0; j < clusterCounts[b]; j++) secondCenter += Main.projectile[clusterMembers[b, j]].Center;
                Vector2 delta = secondCenter / clusterCounts[b] - firstCenter / clusterCounts[a];
                if (delta.LengthSquared() < .001f)
                {
                    ulong firstId = ((PsychicFieldProjectile)first.ModProjectile).FieldId;
                    ulong secondId = ((PsychicFieldProjectile)second.ModProjectile).FieldId;
                    uint hash = unchecked((uint)(firstId * 2654435761UL ^ secondId * 2246822519UL));
                    delta = (hash * (MathHelper.TwoPi / uint.MaxValue)).ToRotationVector2();
                }
                else delta.Normalize();
                // A seventh field moves away from the established six. Larger rejected
                // groups (including 5+2 and 4+4) move equally, without deforming either group.
                float firstWeight = clusterCounts[b] == 1 && clusterCounts[a] == 6 ? 0f
                    : clusterCounts[a] == 1 && clusterCounts[b] == 6 ? 1f : .5f;
                for (int i = 0; i < clusterCounts[a]; i++) separationMoves[clusterMembers[a, i]] -= delta * overlap * firstWeight;
                for (int j = 0; j < clusterCounts[b]; j++) separationMoves[clusterMembers[b, j]] += delta * overlap * (1f - firstWeight);
            }
        }
    }
}
