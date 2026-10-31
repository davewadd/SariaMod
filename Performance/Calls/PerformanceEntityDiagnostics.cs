using System;
using System.Diagnostics;
using System.Globalization;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Performance
{
    /// <summary>
    /// Automatic slowest-entity summaries plus opt-in detailed entity records.
    /// Reusable stack slots retain category baselines during detailed recording
    /// without allocating for ordinary entity updates.
    /// Nested timings are inclusive, not additive CPU utilization measurements.
    /// </summary>
    public sealed class PerformanceEntityDiagnostics : ModSystem
    {
        internal const double SlowEntityMilliseconds = 4d;
        private const int MaximumNesting = 16;
        private static readonly long[][] Baselines = CreateBaselines();
        private static int depth;

        internal static bool Capturing => PerformanceProfiler.Enabled && PerformanceProfiler.IsCaptureEnabled;

        internal static PerformanceScope Measure(PerformanceCategory category)
        {
            return Capturing ? PerformanceProfiler.Measure(category) : default;
        }

        public override void Load()
        {
            On.Terraria.NPC.UpdateNPC += MeasureNpcUpdate;
            On.Terraria.Projectile.Update += MeasureProjectileUpdate;
            On.Terraria.NPC.AI += MeasureNpcAI;
            On.Terraria.NPC.VanillaAI += MeasureNpcVanillaAI;
            On.Terraria.Projectile.AI += MeasureProjectileAI;
            On.Terraria.Projectile.VanillaAI += MeasureProjectileVanillaAI;
            On.Terraria.NPC.HitEffect += MeasureNpcHitEffect;
            On.Terraria.NPC.checkDead += MeasureNpcDeathCheck;
            On.Terraria.Projectile.Kill += MeasureProjectileKill;
        }

        public override void Unload()
        {
            On.Terraria.NPC.UpdateNPC -= MeasureNpcUpdate;
            On.Terraria.Projectile.Update -= MeasureProjectileUpdate;
            On.Terraria.NPC.AI -= MeasureNpcAI;
            On.Terraria.NPC.VanillaAI -= MeasureNpcVanillaAI;
            On.Terraria.Projectile.AI -= MeasureProjectileAI;
            On.Terraria.Projectile.VanillaAI -= MeasureProjectileVanillaAI;
            On.Terraria.NPC.HitEffect -= MeasureNpcHitEffect;
            On.Terraria.NPC.checkDead -= MeasureNpcDeathCheck;
            On.Terraria.Projectile.Kill -= MeasureProjectileKill;
            depth = 0;
        }

        private static long[][] CreateBaselines()
        {
            var result = new long[MaximumNesting][];
            for (int i = 0; i < result.Length; i++)
                result[i] = new long[(int)PerformanceCategory.Count];
            return result;
        }

        private readonly struct EntityStart
        {
            internal EntityStart(bool projectile, int type, int slot, int identity, int owner,
                SariaFollowPerformanceState? followState = null)
            {
                Projectile = projectile;
                Type = type;
                Slot = slot;
                Identity = identity;
                Owner = owner;
                FollowState = followState;
                StackIndex = depth++;
                PerformanceProfiler.CopyUpdateCategoryTicks(Baselines[StackIndex]);
                UpdateSequence = PerformanceProfiler.CurrentUpdateSequence;
                GameTick = Main.GameUpdateCount;
                Gc0 = GC.CollectionCount(0);
                Gc1 = GC.CollectionCount(1);
                Gc2 = GC.CollectionCount(2);
                AllocatedBytes = GC.GetAllocatedBytesForCurrentThread();
                Timestamp = Stopwatch.GetTimestamp();
            }

            internal readonly bool Projectile;
            internal readonly int Type, Slot, Identity, Owner, StackIndex, Gc0, Gc1, Gc2;
            internal readonly uint GameTick;
            internal readonly long Timestamp, UpdateSequence, AllocatedBytes;
            internal readonly SariaFollowPerformanceState? FollowState;
        }

        private static void MeasureNpcUpdate(On.Terraria.NPC.orig_UpdateNPC orig, NPC npc, int index)
        {
            if (!Capturing || !npc.active || depth >= MaximumNesting)
            {
                if (!PerformanceProfiler.Enabled || !npc.active) { orig(npc, index); return; }
                int type = npc.type;
                long stamp = Stopwatch.GetTimestamp();
                bool returned = false;
                try { orig(npc, index); returned = true; }
                finally { PerformanceFrameDiagnostics.ObserveEntity(false, false, type, index, -1, -1, stamp, !returned); }
                return;
            }
            var start = new EntityStart(false, npc.type, index, -1, -1);
            bool completed = false;
            try
            {
                orig(npc, index);
                completed = true;
            }
            finally
            {
                Finish(start, npc.type, !completed);
            }
        }

        private static void MeasureProjectileUpdate(On.Terraria.Projectile.orig_Update orig, Projectile projectile, int index)
        {
            if (!Capturing || !projectile.active || depth >= MaximumNesting)
            {
                if (!PerformanceProfiler.Enabled || !projectile.active) { orig(projectile, index); return; }
                int type = projectile.type, identity = projectile.identity, owner = projectile.owner;
                long stamp = Stopwatch.GetTimestamp();
                bool returned = false;
                try { orig(projectile, index); returned = true; }
                finally { PerformanceFrameDiagnostics.ObserveEntity(false, true, type, index, identity, owner, stamp, !returned); }
                return;
            }
            var start = new EntityStart(true, projectile.type, index, projectile.identity, projectile.owner,
                (projectile.ModProjectile as Saria)?.GetFollowPerformanceState());
            bool completed = false;
            try
            {
                orig(projectile, index);
                completed = true;
            }
            finally
            {
                Finish(start, projectile.type, !completed, projectile.ModProjectile as Saria);
            }
        }

        private static void Finish(EntityStart start, int endType, bool failed, Saria saria = null)
        {
            long elapsed = Stopwatch.GetTimestamp() - start.Timestamp;
            depth = start.StackIndex;
            PerformanceFrameDiagnostics.ObserveEntity(false, start.Projectile, start.Type, start.Slot,
                start.Identity, start.Owner, start.Timestamp, failed);
            if (!Capturing || !PerformanceProfiler.IsMeasurementCurrent(start.Timestamp)
                || elapsed < Stopwatch.Frequency * SlowEntityMilliseconds / 1000d)
                return;

            // Capture memory/GC before allocating the diagnostic record itself.
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start.AllocatedBytes;
            int gc0 = GC.CollectionCount(0) - start.Gc0;
            int gc1 = GC.CollectionCount(1) - start.Gc1;
            int gc2 = GC.CollectionCount(2) - start.Gc2;
            DateTime utc = DateTime.UtcNow;
            var ticks = new long[(int)PerformanceCategory.Count];
            for (int i = 0; i < ticks.Length; i++)
                ticks[i] = Math.Max(0L, PerformanceProfiler.GetUpdateCategoryTicks((PerformanceCategory)i) - Baselines[start.StackIndex][i]);

            string content = GetContentName(start.Projectile, start.Type);
            PerformanceTelemetryWriter.EnqueueEntity(new SlowEntityRecord(
                utc, start.UpdateSequence, start.GameTick, start.Projectile ? "projectile" : "npc",
                start.Type, endType, content, start.Slot, start.Identity, start.Owner,
                elapsed, allocated, gc0, gc1, gc2, failed, ticks,
                start.FollowState, saria?.GetFollowPerformanceState()));
        }

        internal static string GetContentName(bool projectile, int type)
        {
            try
            {
                return projectile
                    ? ProjectileLoader.GetProjectile(type)?.FullName ?? "Terraria/" + ProjectileID.Search.GetName(type)
                    : NPCLoader.GetNPC(type)?.FullName ?? "Terraria/" + NPCID.Search.GetName(type);
            }
            catch (Exception)
            {
                // An invalid/unregistered content id must not replace an
                // exception from the entity or interrupt its normal update.
                return (projectile ? "Projectile/" : "NPC/") + type.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static void MeasureNpcAI(On.Terraria.NPC.orig_AI orig, NPC npc)
        {
            using var scope = Measure(PerformanceCategory.NpcAI);
            orig(npc);
        }

        private static void MeasureNpcVanillaAI(On.Terraria.NPC.orig_VanillaAI orig, NPC npc)
        {
            using var scope = Measure(PerformanceCategory.NpcVanillaAI);
            orig(npc);
        }

        private static void MeasureProjectileAI(On.Terraria.Projectile.orig_AI orig, Projectile projectile)
        {
            using var scope = Measure(PerformanceCategory.ProjectileAI);
            orig(projectile);
        }

        private static void MeasureProjectileVanillaAI(On.Terraria.Projectile.orig_VanillaAI orig, Projectile projectile)
        {
            using var scope = Measure(PerformanceCategory.ProjectileVanillaAI);
            orig(projectile);
        }

        private static void MeasureNpcHitEffect(On.Terraria.NPC.orig_HitEffect orig, NPC npc, int hitDirection, double damage)
        {
            using var scope = Measure(PerformanceCategory.NpcHitEffect);
            orig(npc, hitDirection, damage);
        }

        private static void MeasureNpcDeathCheck(On.Terraria.NPC.orig_checkDead orig, NPC npc)
        {
            using var scope = Measure(PerformanceCategory.NpcDeathCheck);
            orig(npc);
        }

        private static void MeasureProjectileKill(On.Terraria.Projectile.orig_Kill orig, Projectile projectile)
        {
            using var scope = Measure(PerformanceCategory.ProjectileKill);
            orig(projectile);
        }
    }

    internal readonly struct SlowEntityRecord
    {
        internal SlowEntityRecord(DateTime utc, long updateSequence, uint gameTick, string kind,
            int type, int endType, string content, int slot, int identity, int owner,
            long elapsedTicks, long allocatedBytes, int gc0, int gc1, int gc2, bool failed, long[] categoryTicks,
            SariaFollowPerformanceState? followStart = null, SariaFollowPerformanceState? followEnd = null)
        {
            Utc = utc; UpdateSequence = updateSequence; GameTick = gameTick; Kind = kind;
            Type = type; EndType = endType; Content = content; Slot = slot; Identity = identity; Owner = owner;
            ElapsedTicks = elapsedTicks; AllocatedBytes = allocatedBytes;
            Gc0 = gc0; Gc1 = gc1; Gc2 = gc2; Failed = failed; CategoryTicks = categoryTicks;
            FollowStart = followStart; FollowEnd = followEnd;
        }

        internal readonly DateTime Utc;
        internal readonly long UpdateSequence, ElapsedTicks, AllocatedBytes;
        internal readonly uint GameTick;
        internal readonly string Kind, Content;
        internal readonly int Type, EndType, Slot, Identity, Owner, Gc0, Gc1, Gc2;
        internal readonly bool Failed;
        internal readonly long[] CategoryTicks;
        internal readonly SariaFollowPerformanceState? FollowStart, FollowEnd;
    }
}
