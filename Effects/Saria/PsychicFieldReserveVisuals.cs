using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals : ModSystem
    {
        internal const int MaximumSpirits = 512;
        internal const int HistoryLength = 30;
        private const int CohortHistoryLength = 160;
        private const int OwnerSamples = PsychicFieldRules.MaximumStoredPower;
        private const int OwnerFields = PsychicFieldRules.MaximumOwnedFields;
        private const int VisualOwners = Main.maxPlayers + Main.maxProjectiles;
        private const float ReserveRadius = PsychicFieldSystem.FieldRadius + 74f;

        private struct Spirit
        {
            internal bool Active;
            internal int Owner, Ordinal, HomeSlot, HistoryCount, Cursor, Age, PathCount, PathCursor;
            internal ulong HomeId, ClusterKey, TargetId;
            internal Vector2 Position, Velocity;
            internal float Radius, Angle, OrbitBase;
            internal float RoutePhase;
            internal int RouteLoop;
            internal uint RouteVersion;
            internal uint Random, Generation;
        }

        private sealed partial class Cluster
        {
            internal readonly List<Projectile> Fields = new(8);
            internal ulong Key;
        }

        private static readonly Spirit[] spirits = new Spirit[MaximumSpirits];
        private static readonly Vector2[] histories = new Vector2[MaximumSpirits * HistoryLength];
        private static readonly float[] cohortPhases = new float[MaximumSpirits * CohortHistoryLength];
        private static readonly int[] ownerSlots = new int[VisualOwners * OwnerSamples];
        private static readonly int[] ownFields = new int[VisualOwners * OwnerFields];
        private static readonly int[] ownCounts = new int[VisualOwners];
        private static readonly int[] desired = new int[VisualOwners];
        private static readonly int[] quotas = new int[VisualOwners];
        private static readonly Player[] ownerRefs = new Player[VisualOwners];
        private static readonly uint[] ownerSessions = new uint[VisualOwners];
        private static readonly ulong[] ownerWorlds = new ulong[VisualOwners];
        private static readonly ulong[] ownerTestTokens = new ulong[VisualOwners];
        private static int ownerLimit = Main.maxPlayers;
        private static readonly int[] clusterBySlot = new int[Main.maxProjectiles];
        private static readonly Cluster[] clusters = new Cluster[Main.maxProjectiles];
        private static readonly List<Projectile> fields = new(12);
        private static readonly Comparison<Projectile> fieldOrder = (a, b) =>
            ((PsychicFieldProjectile)a.ModProjectile).FieldId.CompareTo(((PsychicFieldProjectile)b.ModProjectile).FieldId);
        private static ulong updated = ulong.MaxValue;
        private static int nextFree, clusterCount, accentCursor;
        private static uint nextGeneration;
        private static float flowOpening, flowPhase;
        internal static int ActiveCount { get; private set; }
        internal static int VisibleCount { get; private set; }
        internal static int DrawnHeads { get; private set; }
        internal static int TrailSamples { get; private set; }
        internal static int DrawBatches { get; private set; }
        internal static int HiddenSegments { get; private set; }

        static PsychicFieldReserveVisuals() => Array.Fill(ownerSlots, -1);

        public override void PostUpdateProjectiles() => UpdateVisuals();
        public override void OnWorldLoad() => Clear();
        public override void OnWorldUnload() => Clear();
        public override void Unload()
        {
            Clear();
            if (!Main.dedServ) Main.QueueMainThreadAction(DisposeRenderer);
        }

        internal static void Clear()
        {
            Array.Clear(spirits, 0, spirits.Length);
            Array.Clear(histories, 0, histories.Length);
            Array.Clear(cohortPhases, 0, cohortPhases.Length);
            Array.Fill(ownerSlots, -1);
            Array.Clear(ownCounts, 0, ownCounts.Length);
            Array.Clear(desired, 0, desired.Length);
            Array.Clear(quotas, 0, quotas.Length);
            Array.Clear(ownerRefs, 0, ownerRefs.Length);
            Array.Clear(ownerSessions, 0, ownerSessions.Length);
            Array.Clear(ownerWorlds, 0, ownerWorlds.Length);
            Array.Clear(ownerTestTokens, 0, ownerTestTokens.Length);
            ownerLimit = Main.maxPlayers;
            Array.Clear(clusters, 0, clusters.Length);
            fields.Clear();
            updated = ulong.MaxValue;
            nextFree = clusterCount = accentCursor = 0;
            nextGeneration = 0;
            ActiveCount = VisibleCount = DrawnHeads = TrailSamples = DrawBatches = HiddenSegments = 0;
            ClearAccents();
            ClearLighting();
        }

        internal static void UpdateVisuals()
        {
            if (Main.dedServ || Main.netMode == NetmodeID.Server || Main.gameMenu || updated == Main.GameUpdateCount) return;
            using var timing = PsychicReserveDiagnostics.MeasureUpdate();
            updated = Main.GameUpdateCount;
            flowOpening = .5f - .5f * MathF.Cos((float)(Main.GameUpdateCount % 1200) * MathHelper.TwoPi / 1200f);
            flowPhase = (float)((Main.GameUpdateCount * .07d) % MathHelper.TwoPi);
            PsychicFieldSystem.CopyActiveFields(fields);
            fields.Sort(fieldOrder);
            Array.Clear(ownCounts, 0, ownCounts.Length);
            Array.Clear(desired, 0, desired.Length);
            int previousOwnerLimit = ownerLimit;
            ownerLimit = Main.maxPlayers;
            Array.Fill(clusterBySlot, -1);
            int previousClusters = clusterCount;
            clusterCount = 0;
            foreach (Projectile p in fields)
            {
                int owner = p.owner;
                if ((uint)owner >= Main.maxPlayers || !Main.player[owner].active || Main.player[owner].dead
                    || (uint)PsychicFieldSystem.GetFieldTeam(p) >= PsychicFieldRules.TeamCount) continue;
                var field = (PsychicFieldProjectile)p.ModProjectile;
                Player player = Main.player[owner];
                if (field.Test.IsTest) owner = Main.maxPlayers + field.Test.Group - 1;
                ownerLimit = Math.Max(ownerLimit, owner + 1);
                if (ownCounts[owner] == 0 && (!ReferenceEquals(ownerRefs[owner], player)
                    || ownerSessions[owner] != field.OwnerSession || ownerWorlds[owner] != field.FieldWorld
                    || ownerTestTokens[owner] != field.Test.Token))
                {
                    RetireOwner(owner);
                    ownerRefs[owner] = player; ownerSessions[owner] = field.OwnerSession; ownerWorlds[owner] = field.FieldWorld;
                    ownerTestTokens[owner] = field.Test.Token;
                }
                if (field.Test.IsTest) desired[owner] = Math.Max(desired[owner], field.Test.Spirits);
                if (ownCounts[owner] < OwnerFields) ownFields[owner * OwnerFields + ownCounts[owner]++] = p.whoAmI;
                if (clusterBySlot[p.whoAmI] >= 0) continue;
                Cluster cluster = clusters[clusterCount] ??= new Cluster();
                PsychicFieldSystem.GetLinkedFieldsTouching(p, cluster.Fields);
                ulong key = 1469598103934665603UL;
                foreach (Projectile member in cluster.Fields)
                {
                    var memberField = (PsychicFieldProjectile)member.ModProjectile;
                    key += Mix(memberField.FieldId ^ memberField.FieldWorld ^ ((ulong)memberField.OwnerSession << 32)
                        ^ ((ulong)PsychicFieldSystem.GetFieldTeam(member) << 56));
                    clusterBySlot[member.whoAmI] = clusterCount;
                }
                cluster.Key = key;
                clusterCount++;
            }
            for (int i = clusterCount; i < previousClusters; i++)
            {
                clusters[i].Fields.Clear();
                clusters[i].Key = 0;
            }

            int total = 0;
            Array.Clear(quotas, 0, quotas.Length);
            for (int owner = 0; owner < Math.Max(ownerLimit, previousOwnerLimit); owner++)
            {
                if (owner < Main.maxPlayers)
                    desired[owner] = ownCounts[owner] == 0 ? 0 : Math.Min(OwnerSamples, Main.player[owner].Fairy().StoredPower);
                total += desired[owner];
                if (ownCounts[owner] == 0 && ownerRefs[owner] != null) { RetireOwner(owner); ownerRefs[owner] = null; }
            }
            int remaining = Math.Min(total, MaximumSpirits);
            for (int round = 0; round < OwnerSamples && remaining > 0; round++)
                for (int owner = 0; owner < ownerLimit && remaining > 0; owner++)
                    if (desired[owner] > round) { quotas[owner]++; remaining--; }

            for (int i = 0; i < spirits.Length; i++)
                if (spirits[i].Active && spirits[i].Ordinal >= quotas[spirits[i].Owner]) Retire(i);

            ActiveCount = 0;
            for (int owner = 0; owner < ownerLimit; owner++)
            for (int ordinal = 0; ordinal < quotas[owner]; ordinal++)
            {
                int map = owner * OwnerSamples + ordinal;
                int index = ownerSlots[map];
                if (index < 0)
                {
                    index = Allocate();
                    if (index < 0) continue;
                    ownerSlots[map] = index;
                    spirits[index] = new Spirit { Active = true, Owner = owner, Ordinal = ordinal, Generation = ++nextGeneration,
                        Random = (uint)Mix((ulong)(owner + 1) * 7919UL + (ulong)ordinal + ownerWorlds[owner]) | 1U };
                }
                ref Spirit spirit = ref spirits[index];
                int homeSlot = ownFields[owner * OwnerFields + ordinal % ownCounts[owner]];
                var home = (PsychicFieldProjectile)Main.projectile[homeSlot].ModProjectile;
                Cluster cluster = clusters[clusterBySlot[homeSlot]];
                if (cluster.Fields.Count > 1) cluster.PrepareRoute();
                if (spirit.HomeId != home.FieldId || spirit.ClusterKey != cluster.Key)
                    Initialize(ref spirit, home, cluster);
                else if (cluster.Fields.Count > 1 && spirit.RouteVersion != cluster.RouteVersion)
                {
                    if (ordinal < ownCounts[owner])
                    {
                        float previousPhase = spirit.RoutePhase;
                        cluster.FindRoute(spirit.Position, out spirit.RouteLoop, out spirit.RoutePhase);
                        float shift = spirit.RoutePhase - previousPhase;
                        for (int sample = 0; sample < CohortHistoryLength; sample++)
                        {
                            int offset = index * CohortHistoryLength + sample;
                            cohortPhases[offset] = WrapPhase(cohortPhases[offset] + shift);
                        }
                    }
                    spirit.RouteVersion = cluster.RouteVersion;
                }
                spirit.HomeSlot = homeSlot;
                for (int step = 0; step < 2; step++) Step(index, ref spirit, cluster, step);
                spirit.Age++;
                if (spirit.Age >= 180000) spirit.Age -= 150000;
                ActiveCount++;
            }
            UpdateAccents();
            UpdateLighting();
        }

        private static ulong Mix(ulong value)
        {
            value ^= value >> 30; value *= 0xbf58476d1ce4e5b9UL;
            value ^= value >> 27; value *= 0x94d049bb133111ebUL;
            return value ^ (value >> 31);
        }

        private static float Random(ref uint state)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (state & 0xFFFFFF) / 16777216f;
        }

        private static int Allocate()
        {
            for (int i = 0; i < spirits.Length; i++)
            {
                int index = nextFree;
                nextFree = (nextFree + 1) % spirits.Length;
                if (!spirits[index].Active) return index;
            }
            return -1;
        }

        private static void Retire(int index)
        {
            ref Spirit spirit = ref spirits[index];
            if (!spirit.Active) return;
            ownerSlots[spirit.Owner * OwnerSamples + spirit.Ordinal] = -1;
            spirit = default;
        }

        private static void RetireOwner(int owner)
        {
            for (int ordinal = 0; ordinal < OwnerSamples; ordinal++)
            {
                int index = ownerSlots[owner * OwnerSamples + ordinal];
                if (index >= 0) Retire(index);
            }
        }

        private static void Initialize(ref Spirit spirit, PsychicFieldProjectile home, Cluster cluster)
        {
            bool single = cluster.Fields.Count == 1;
            spirit.HomeId = home.FieldId; spirit.ClusterKey = cluster.Key; spirit.TargetId = 0;
            spirit.RouteVersion = cluster.RouteVersion;
            spirit.Cursor = spirit.HistoryCount = spirit.Age = spirit.PathCount = spirit.PathCursor = 0;
            float angle = (float)(Mix(home.FieldId ^ home.FieldWorld) & 0xFFFF) / 65536f * MathHelper.TwoPi
                + spirit.Ordinal / Math.Max(1, ownCounts[spirit.Owner]) * .043f;
            spirit.OrbitBase = angle - spirit.Ordinal / Math.Max(1, ownCounts[spirit.Owner]) * .043f;
            if (single) angle += flowPhase;
            Vector2 direction = new(MathF.Cos(angle), MathF.Sin(angle));
            float radius = ReserveRadius;
            spirit.Position = home.DrawingCenter + direction * radius;
            spirit.Velocity = new Vector2(-direction.Y, direction.X) * 22f;
            spirit.Angle = angle;
            if (!single)
            {
                cluster.FindRoute(spirit.Position, out spirit.RouteLoop, out spirit.RoutePhase);
                if (cluster.SampleRoute(spirit.RouteLoop, spirit.RoutePhase, out Vector2 position, out _, out ulong target))
                { spirit.Position = position; spirit.TargetId = target; }
            }
        }

        private static void Step(int index, ref Spirit spirit, Cluster cluster, int substep)
        {
            histories[index * HistoryLength + spirit.Cursor] = spirit.Position;
            spirit.Cursor = (spirit.Cursor + 1) % HistoryLength;
            spirit.HistoryCount = Math.Min(HistoryLength, spirit.HistoryCount + 1);
            int owned = ownCounts[spirit.Owner], rank = spirit.Ordinal / owned;
            int total = (quotas[spirit.Owner] - spirit.Ordinal % owned + owned - 1) / owned;
            float opening = flowOpening;
            float trailing = CohortOffset(rank, total, opening);
            if (cluster.Fields.Count == 1)
            {
                var field = (PsychicFieldProjectile)cluster.Fields[0].ModProjectile;
                float phase = spirit.OrbitBase + flowPhase + substep * .035f;
                float target = phase - trailing * .035f;
                float difference = MathHelper.WrapAngle(target - spirit.Angle);
                spirit.Angle = MathHelper.WrapAngle(spirit.Angle + .035f + MathHelper.Clamp(difference * .012f, -.012f, .012f));
                float lane = (rank * 7 % 17) / 16f - .5f;
                float wavePhase = (float)((Main.GameUpdateCount + substep * .5d) * .019d % MathHelper.TwoPi);
                float wave = MathF.Sin(spirit.Angle * 5f - wavePhase) * 14f
                    + MathF.Sin(spirit.Angle * 9f + wavePhase * 2f + spirit.OrbitBase) * 6f;
                float radius = ReserveRadius + lane * (18f + opening * 24f) + wave;
                Vector2 next = field.DrawingCenter + new Vector2(MathF.Cos(spirit.Angle), MathF.Sin(spirit.Angle)) * radius;
                spirit.Velocity = next - spirit.Position;
                spirit.Position = next;
                spirit.Radius = radius; spirit.TargetId = field.FieldId;
                return;
            }
            if (rank > 0)
            {
                int leaderIndex = ownerSlots[spirit.Owner * OwnerSamples + spirit.Ordinal % owned];
                ref Spirit leader = ref spirits[leaderIndex];
                float delay = Math.Min(leader.PathCount - 1, trailing + 1 - substep);
                if (delay >= 0f)
                {
                    int whole = (int)delay;
                    int a = (leader.PathCursor - 1 - whole + CohortHistoryLength) % CohortHistoryLength;
                    int b = whole + 1 < leader.PathCount ? (a - 1 + CohortHistoryLength) % CohortHistoryLength : a;
                    float phaseA = cohortPhases[leaderIndex * CohortHistoryLength + a];
                    float phaseB = cohortPhases[leaderIndex * CohortHistoryLength + b];
                    float difference = phaseB - phaseA;
                    if (difference > .5f) difference -= 1f;
                    if (difference < -.5f) difference += 1f;
                    spirit.RoutePhase = WrapPhase(phaseA + difference * (delay - whole));
                    spirit.RouteLoop = leader.RouteLoop;
                    float lane = ((rank * 7 % 17) / 16f - .5f) * (12f + opening * 12f);
                    MoveOnRoute(ref spirit, cluster, lane);
                    return;
                }
            }
            float routeLength = cluster.RouteLength(spirit.RouteLoop);
            if (routeLength <= 0f) return;
            spirit.RoutePhase = WrapPhase(spirit.RoutePhase + 22f / routeLength);
            MoveOnRoute(ref spirit, cluster, 0f);
            cohortPhases[index * CohortHistoryLength + spirit.PathCursor] = spirit.RoutePhase;
            spirit.PathCursor = (spirit.PathCursor + 1) % CohortHistoryLength;
            spirit.PathCount = Math.Min(CohortHistoryLength, spirit.PathCount + 1);
        }

        private static float WrapPhase(float phase) => phase - MathF.Floor(phase);

        private static void MoveOnRoute(ref Spirit spirit, Cluster cluster, float lane)
        {
            if (!cluster.SampleRoute(spirit.RouteLoop, spirit.RoutePhase, out Vector2 point, out Vector2 normal, out ulong target)) return;
            float phase = spirit.RoutePhase * MathHelper.TwoPi;
            float slow = (float)((Main.GameUpdateCount * .019d) % MathHelper.TwoPi);
            float fast = (float)((Main.GameUpdateCount * .011d) % MathHelper.TwoPi);
            float wave = MathF.Sin(phase * 7f - slow) * 10f + MathF.Sin(phase * 13f + fast) * 4f;
            point += normal * (wave + lane);
            spirit.Velocity = point - spirit.Position;
            spirit.Position = point;
            spirit.TargetId = target;
        }
        private static float CohortOffset(int rank, int count, float opening)
        {
            int core = Math.Max(1, (count * 4 + 4) / 5);
            float coreLength = 14f + opening * 10f;
            if (rank < core) return coreLength * rank / Math.Max(1, core - 1);
            return coreLength + (8f + opening * 88f) * (rank - core + 1) / Math.Max(1, count - core);
        }

        private static Vector2 History(int index, in Spirit spirit, int age)
            => age == 0 ? spirit.Position : histories[index * HistoryLength + (spirit.Cursor - age + HistoryLength) % HistoryLength];
    }
}
